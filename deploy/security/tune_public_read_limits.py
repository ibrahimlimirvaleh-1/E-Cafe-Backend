"""Ortaq Wi-Fi üçün yalnız public GET büdcəsini məhdud artıran opt-in runtime utiliti."""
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

import apply_launch_controls as base

SETTINGS = {'RateLimiting__PublicRead__PermitLimit': '300',
            'RateLimiting__PublicRead__AggregateIpPermitLimit': '300',
            'RateLimiting__PublicRead__WindowSeconds': '60'}


def plan(compose):
    """Yalnız public-read limitlərini dəyişir; auth, write, digər servis və biznes ayarları saxlanır."""
    updated = copy.deepcopy(compose)
    api = updated.get('services', {}).get('api')
    if not isinstance(api, dict):
        raise base.ControlFailure('api_service_missing')
    env = api.setdefault('environment', {})
    if not isinstance(env, dict):
        raise base.ControlFailure('mapping_environment_required')
    for key in env:
        if key.lower() in {value.lower() for value in SETTINGS} and key not in SETTINGS:
            raise base.ControlFailure('duplicate_public_read_setting')
    env.update(SETTINGS)
    return updated


def protected_effective(config):
    """Yalnız icazəli üç public-read sahəsini kənarlaşdırır; qalan effective model exact müqayisə olunur."""
    value = copy.deepcopy(config)
    env = value['services']['api'].get('environment', {})
    for key in SETTINGS:
        env.pop(key, None)
    return value


def apply(root, expected_commit, execute=False):
    """Eyni image ilə yalnız API-ni yeniləyir; drift və health xətasında qorunan rollback edir."""
    import fcntl
    import yaml
    root = root.resolve(strict=True)
    if root != Path('/opt/ecafe') or not re.fullmatch('[0-9a-f]{40}', expected_commit):
        raise base.ControlFailure('unexpected_runtime_target')
    path = Path(__file__).resolve().parents[1] / 'api/verify_deployment_health.py'
    spec = importlib.util.spec_from_file_location('public_read_health', path)
    health = importlib.util.module_from_spec(spec); spec.loader.exec_module(health)
    health.wait_for_health(expected_commit, 30)
    lock_fd = os.open(root / '.launch-security.lock', os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    with os.fdopen(lock_fd, 'w') as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        compose_path, env_path = root / 'docker-compose.yml', root / 'api.env'
        for target in (compose_path, env_path):
            info = target.lstat()
            if target.is_symlink() or not stat.S_ISREG(info.st_mode) or info.st_uid != os.getuid():
                raise base.ControlFailure('unexpected_runtime_file')
        original, original_env = compose_path.read_bytes(), env_path.read_bytes()
        override = root / 'docker-compose.override.yml'
        override_digest = hashlib.sha256(override.read_bytes()).hexdigest() if override.exists() else None
        before = base.effective_configuration(root)
        planned = plan(yaml.safe_load(original))
        receipt = {'status': 'planned', 'newPublicReadPermitsPerMinute': 300,
                   'newAggregateIpPermitsPerMinute': 300, 'windowSeconds': 60,
                   'scope': 'PublicRead only; login/upload/payment/write policies unchanged'}
        if not execute:
            return receipt
        container = json.loads(base.command('docker', 'inspect', 'ecafe-api'))[0]
        image = json.loads(base.command('docker', 'image', 'inspect', base.image_reference(before['services']['api'], container)))[0]
        if image['Id'] != container['Image']:
            raise base.ControlFailure('local_image_drift')
        backup = root / ('public-read-tuning-' + datetime.now(timezone.utc).strftime('%Y%m%dT%H%M%S%fZ'))
        backup.mkdir(mode=0o700)
        base.private_write(backup / 'docker-compose.yml', original)
        candidate = yaml.safe_dump(planned, sort_keys=False).encode()
        restarted = False
        try:
            if compose_path.read_bytes() != original or env_path.read_bytes() != original_env:
                raise base.ControlFailure('runtime_config_drift')
            if (hashlib.sha256(override.read_bytes()).hexdigest() if override.exists() else None) != override_digest:
                raise base.ControlFailure('runtime_override_drift')
            base.private_write(compose_path, candidate)
            after = base.effective_configuration(root)
            if protected_effective(before) != protected_effective(after):
                raise base.ControlFailure('protected_setting_drift')
            if any(after['services']['api']['environment'].get(key) != value for key, value in SETTINGS.items()):
                raise base.ControlFailure('public_read_setting_overridden')
            restarted = True
            base.command('docker', 'compose', 'up', '-d', '--no-build', '--pull', 'never', '--no-deps', 'api', cwd=root, timeout=90)
            health.wait_for_health(expected_commit, 90)
            current = json.loads(base.command('docker', 'inspect', 'ecafe-api'))[0]
            if current['Image'] != container['Image'] or env_path.read_bytes() != original_env:
                raise base.ControlFailure('image_or_shared_environment_drift')
            actual_env = dict(item.split('=', 1) for item in current['Config']['Env'] if '=' in item)
            if any(actual_env.get(key) != value for key, value in SETTINGS.items()):
                raise base.ControlFailure('runtime_limit_not_applied')
            old_env = dict(item.split('=', 1) for item in container['Config']['Env'] if '=' in item)
            if {key:value for key,value in actual_env.items() if key not in SETTINGS} != {key:value for key,value in old_env.items() if key not in SETTINGS}:
                raise base.ControlFailure('runtime_other_environment_drift')
            receipt.update(status='applied', atUtc=datetime.now(timezone.utc).isoformat(), release=expected_commit,
                           sameImage=True, otherRuntimeEnvironmentPreserved=True, sharedEnvFileUnchanged=True,
                           rollbackDirectory=str(backup), servicesRecreated=['api'])
            base.private_write(backup / 'receipt.json', json.dumps(receipt).encode())
            return receipt
        except Exception:
            if compose_path.read_bytes() not in (original, candidate) or env_path.read_bytes() != original_env:
                raise base.ControlFailure('rollback_blocked_by_concurrent_config_change') from None
            base.private_write(compose_path, original)
            if restarted:
                base.command('docker', 'compose', 'up', '-d', '--no-build', '--pull', 'never', '--no-deps', 'api', cwd=root, timeout=90)
                health.wait_for_health(expected_commit, 90)
            raise base.ControlFailure('public_read_tuning_failed_original_restored') from None


def main():
    """Açıq --apply olmadan yalnız nəzərdən keçirilən plan qaytarır."""
    parser = argparse.ArgumentParser()
    parser.add_argument('--expected-commit', required=True)
    parser.add_argument('--apply', action='store_true')
    args = parser.parse_args()
    try:
        print(json.dumps(apply(Path('/opt/ecafe'), args.expected_commit, args.apply)))
        return 0
    except Exception as error:
        print(json.dumps({'status':'failed', 'reason':str(error) if isinstance(error,base.ControlFailure) else 'details_withheld'}))
        return 1


if __name__ == '__main__':
    raise SystemExit(main())
