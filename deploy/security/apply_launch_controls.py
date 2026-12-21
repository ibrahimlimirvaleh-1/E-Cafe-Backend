"""Opt-in runtime hardening: prepared-admin MFA, API health/capabilities, bounded service logs."""
import argparse
import copy
from datetime import datetime, timezone
import hashlib
import importlib.util
import json
import os
from pathlib import Path
import re
import stat
import subprocess
import tempfile
import time
import urllib.request

LOGGING = {'driver': 'json-file', 'options': {'max-size': '10m', 'max-file': '3'}}
MFA_KEY = 'Authentication__Mfa__RequireForSuperAdmins'
HOST_KEY = 'HealthChecks__Host'


class ControlFailure(ValueError):
    """Yalnız bu utilitin sabit və sirrsiz xəta kodlarını saxlayır."""


def command(*args, cwd=None, input_text=None, timeout=30):
    """Əmri shell olmadan işlədir; stdout yaddaşda qalır, stderr və sirrlər çap edilmir."""
    p = subprocess.run(args, cwd=cwd, input=input_text, text=True, capture_output=True, timeout=timeout)
    if p.returncode:
        raise RuntimeError('command_failed')
    return p.stdout


def private_write(path, raw):
    """Eyni qovluqda 0600 müvəqqəti fayl və atomic replace ilə öz sahiblik sərhədində yazır."""
    fd, temporary = tempfile.mkstemp(prefix='.launch-control-', dir=path.parent)
    try:
        with os.fdopen(fd, 'wb') as stream:
            os.fchmod(stream.fileno(), 0o600)
            stream.write(raw); stream.flush(); os.fsync(stream.fileno())
        os.replace(temporary, path)
    finally:
        Path(temporary).unlink(missing_ok=True)


def plan(compose, env_text, host, admins, enrolled):
    """MFA hazır olmadıqda dayanır; şəkil, port, volume, resurs və biznes ayarlarına toxunmur."""
    if admins < 1 or enrolled != admins:
        raise ControlFailure('all_active_admins_must_enroll_mfa_first')
    if not re.fullmatch('[A-Za-z0-9.-]+(?::[0-9]{1,5})?', host):
        raise ControlFailure('health_host_invalid')
    updated = copy.deepcopy(compose)
    services = updated['services']
    if not {'api', 'migrator', 'redis', 'minio', 'postgres'} <= services.keys():
        raise ControlFailure('expected_services_missing')
    for name in ('api', 'migrator'):
        service = services[name]
        if service.get('privileged'):
            raise ControlFailure('privileged_service_requires_review')
        service['cap_drop'] = sorted(set(service.get('cap_drop', []) + ['ALL']))
        service['security_opt'] = sorted(set(service.get('security_opt', []) + ['no-new-privileges:true']))
    services['api']['healthcheck'] = {
        'test': ['CMD-SHELL', 'curl -fsS --max-time 5 -H "Host: $${HealthChecks__Host}" '
                 '-H "X-Forwarded-Proto: https" http://127.0.0.1:8080/health/ready >/dev/null'],
        'interval': '30s', 'timeout': '6s', 'retries': 3, 'start_period': '30s'}
    for name in ('redis', 'minio', 'postgres'):
        old = services[name].get('logging', {})
        if old.get('driver', 'json-file') != 'json-file':
            raise ControlFailure('non_json_logger_requires_review')
        services[name]['logging'] = {'driver': 'json-file', 'options': {**old.get('options', {}), **LOGGING['options']}}
    api_env = services['api'].setdefault('environment', {})
    if not isinstance(api_env, dict):
        raise ControlFailure('mapping_environment_required')
    for key in api_env:
        if key.lower() in (MFA_KEY.lower(), HOST_KEY.lower()) and key not in (MFA_KEY, HOST_KEY):
            raise ControlFailure('duplicate_security_setting')
    api_env.update({MFA_KEY: 'true', HOST_KEY: host})
    return updated, env_text


def mfa_counts():
    """Yalnız aktiv admin və MFA qoşulma sayını READ ONLY transaction-da oxuyur; PII və açarlar çıxmır."""
    sql = '''BEGIN READ ONLY; SET LOCAL statement_timeout='5s';
SELECT json_build_array(count(*),count(*) FILTER (WHERE m."EnabledAt" IS NOT NULL AND NOT m."IsDeleted"))
FROM auth.users u LEFT JOIN auth.user_mfa m ON m."UserId"=u.id
WHERE u.role_id=1 AND u.is_active AND NOT u."IsDeleted"; ROLLBACK;'''
    raw = command('docker', 'exec', '-i', 'ecafe-postgres', 'sh', '-c',
        'exec psql --no-psqlrc -qAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"', input_text=sql)
    values = json.loads(raw)
    if len(values) != 2 or any(type(v) is not int for v in values):
        raise ControlFailure('mfa_readiness_unknown')
    return values


def protected_effective(config):
    """İcazəli sərtləşdirmə sahələrini çıxarıb qalan bütün effective ayarların dəyişmədiyini yoxlamağa imkan verir."""
    value = copy.deepcopy(config)
    if 'migrator' not in value.get('services', {}):
        raise ControlFailure('migrator_profile_not_resolved')
    for name in ('api', 'migrator'):
        service = value['services'][name]
        for key in ('cap_drop', 'security_opt'):
            service.pop(key, None)
    value['services']['api'].pop('healthcheck', None)
    environment = value['services']['api'].get('environment', {})
    for key in list(environment):
        if key.lower() in (MFA_KEY.lower(), HOST_KEY.lower()):
            environment.pop(key)
    for name in ('redis', 'minio', 'postgres'):
        value['services'][name].pop('logging', None)
    return value


def effective_configuration(root):
    """Config oxunarkən migrate profilini də açır; xidmətin özü işə salınmır."""
    return json.loads(command('docker', 'compose', '--profile', 'migrate', 'config', '--format', 'json', cwd=root))


def service_ready(name):
    """Yenidən yaradılmış stateful xidmətin yalnız hazırlığını oxuyur; biznes məlumatı yazmır."""
    if name == 'postgres':
        command('docker', 'exec', 'ecafe-postgres', 'sh', '-c',
            'exec pg_isready -q -U "$POSTGRES_USER" -d "$POSTGRES_DB"')
    elif name == 'minio':
        with urllib.request.urlopen('http://127.0.0.1:9000/minio/health/ready', timeout=5) as response:
            if response.status != 200: raise RuntimeError('minio_not_ready')
    else:
        raw = json.loads(command('docker', 'inspect', 'ecafe-api'))[0]
        env = dict(v.split('=', 1) for v in raw['Config']['Env'] if '=' in v)
        connection = env['Redis__Connection']
        user = re.search(r'(?:^|,)\s*user=([A-Za-z0-9_]+)', connection, re.I)
        password = re.search(r'(?:^|,)\s*password=([^,\r\n]+)(?:,|$)', connection, re.I)
        if not user or not password: raise ControlFailure('redis_account_missing')
        pong = command('docker', 'exec', '-i', 'ecafe-redis', 'sh', '-c',
            'IFS= read -r REDISCLI_AUTH; export REDISCLI_AUTH; exec redis-cli --user "$1" ping',
            'sh', user.group(1), input_text=password.group(1) + '\n')
        if pong.strip() != 'PONG': raise RuntimeError('redis_not_ready')


def image_reference(service, container):
    """Build-only Compose xidmətində mövcud konteynerin image adını götürür; yeni image seçmir."""
    value = service.get('image') or container.get('Config', {}).get('Image')
    if not isinstance(value, str) or not value:
        raise ControlFailure('image_reference_unknown')
    return value


def apply(root, expected_commit, execute=False):
    """Private rollback nüsxəsi və dəyişməz image/volume ayarları ilə məhdud, ardıcıl restart edir."""
    import yaml
    import fcntl
    root = root.resolve(strict=True)
    if root != Path('/opt/ecafe') or not re.fullmatch('[0-9a-f]{40}', expected_commit):
        raise ControlFailure('unexpected_runtime_target')
    health_path = Path(__file__).resolve().parents[1] / 'api/verify_deployment_health.py'
    spec = importlib.util.spec_from_file_location('launch_health', health_path)
    health = importlib.util.module_from_spec(spec); spec.loader.exec_module(health)
    health.wait_for_health(expected_commit, 30)
    lock_path = root / '.launch-security.lock'
    lock_fd = os.open(lock_path, os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    with os.fdopen(lock_fd, 'w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        paths = [root / 'docker-compose.yml', root / 'api.env']
        for path in paths:
            info = path.lstat()
            if path.is_symlink() or not stat.S_ISREG(info.st_mode) or info.st_uid != os.getuid():
                raise ControlFailure('unexpected_runtime_file')
        original = {p: p.read_bytes() for p in paths}
        override = root / 'docker-compose.override.yml'
        override_hash = hashlib.sha256(override.read_bytes()).hexdigest() if override.exists() else None
        before = effective_configuration(root)
        env = before['services']['api']['environment']
        _, host = health.public_base(env.get('HealthChecks__PublicBaseUrl') or env.get('Frontend__BaseUrl'))
        counts = mfa_counts()
        compose, env_text = plan(yaml.safe_load(original[paths[0]]), original[paths[1]].decode(), host, *counts)
        if not execute:
            return {'status': 'planned', 'mfaAdmins': counts[0], 'mfaEnrolled': counts[1],
                    'changes': ['required_admin_mfa', 'api_healthcheck', 'api_migrator_capabilities', 'bounded_service_logs']}
        # Image etiketinin özü kənarda dəyişibsə, təhlükəsizlik işi adı ilə tətbiqi/DB versiyasını yeniləmir.
        identities = {}
        for name in ('api', 'redis', 'minio', 'postgres'):
            container = json.loads(command('docker', 'inspect', 'ecafe-' + name))[0]
            image = json.loads(command('docker', 'image', 'inspect', image_reference(before['services'][name], container)))[0]
            if image['Id'] != container['Image']:
                raise ControlFailure('local_image_drift')
            identities[name] = container['Image']
        backup = root / ('security-launch-' + datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
        backup.mkdir(mode=0o700)
        for path, raw in original.items(): private_write(backup / path.name, raw)
        changed = []
        try:
            if any(p.read_bytes() != raw for p, raw in original.items()): raise ControlFailure('runtime_config_drift')
            if (hashlib.sha256(override.read_bytes()).hexdigest() if override.exists() else None) != override_hash:
                raise ControlFailure('runtime_override_drift')
            private_write(paths[0], yaml.safe_dump(compose, sort_keys=False).encode())
            after = effective_configuration(root)
            if protected_effective(before) != protected_effective(after): raise ControlFailure('protected_setting_drift')
            effective_env = after['services']['api']['environment']
            if effective_env.get(MFA_KEY) != 'true' or effective_env.get(HOST_KEY) != host:
                raise ControlFailure('security_setting_overridden')
            if mfa_counts() != counts: raise ControlFailure('admin_readiness_changed')
            changed.append('api')
            command('docker', 'compose', 'up', '-d', '--no-build', '--pull', 'never', '--no-deps', 'api', cwd=root, timeout=90)
            health.wait_for_health(expected_commit, 90)
            for name in ('redis', 'minio', 'postgres'):
                changed.append(name)
                command('docker', 'compose', 'up', '-d', '--no-build', '--pull', 'never', '--no-deps', name, cwd=root, timeout=90)
                deadline = time.monotonic() + 45
                while True:
                    try: service_ready(name); break
                    except Exception:
                        if time.monotonic() >= deadline: raise RuntimeError('service_readiness_timeout') from None
                        time.sleep(2)
                health.wait_for_health(expected_commit, 60)
            for name, identity in identities.items():
                actual = json.loads(command('docker', 'inspect', 'ecafe-' + name))[0]
                if actual['Image'] != identity: raise ControlFailure('unexpected_image_changed')
            receipt = {'status': 'applied', 'atUtc': datetime.now(timezone.utc).isoformat(),
                       'release': expected_commit, 'mfaAdmins': counts[0], 'servicesRecreated': changed,
                       'backupDirectory': str(backup), 'businessSettingsPreserved': True}
            private_write(backup / 'receipt.json', json.dumps(receipt).encode())
            return receipt
        except Exception as error:
            failure_reason = str(error) if isinstance(error, ControlFailure) else type(error).__name__
            candidate_files = {paths[0]: yaml.safe_dump(compose, sort_keys=False).encode(), paths[1]: env_text.encode()}
            for path, raw in original.items():
                if path.read_bytes() not in (candidate_files[path], raw):
                    raise ControlFailure('rollback_blocked_by_concurrent_config_change') from None
            for path, raw in original.items(): private_write(path, raw)
            for name in reversed(changed):
                try: command('docker', 'compose', 'up', '-d', '--no-build', '--pull', 'never', '--no-deps', name, cwd=root, timeout=90)
                except Exception: pass
            raise ControlFailure('runtime_hardening_failed_rollback_attempted:' + failure_reason) from None


def main():
    """Açıq --apply olmadan yalnız plan verir; sıravi çıxışda sirr və konfiqurasiya məzmunu yoxdur."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--expected-commit', required=True)
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    try:
        print(json.dumps(apply(Path('/opt/ecafe'), args.expected_commit, args.apply)))
        return 0
    except Exception as error:
        print(json.dumps({'status': 'failed', 'errorType': type(error).__name__,
                          'reason': str(error) if isinstance(error, ControlFailure) else 'details_withheld'}))
        return 1


if __name__ == '__main__':
    raise SystemExit(main())
