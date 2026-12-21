"""Fail the deployment unless the intended release is ready internally and over public HTTPS."""
import argparse
import json
import re
import ssl
import subprocess
import time
import urllib.error
import urllib.request
from urllib.parse import urlsplit


class HealthFailure(Exception):
    """Yalnız sabit, sirrsiz səbəb kodu saxlayır."""


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        """Başqa ünvana yönləndirməni uğurlu health cavabı saymır."""
        return None


def public_base(value):
    """Yalnız konfiqurasiyadakı HTTPS origin-i qəbul edir; userinfo/query/fragment/path və localhost rədd edilir."""
    try:
        u = urlsplit(value or '')
        if (u.scheme != 'https' or not u.hostname or u.username is not None or u.password is not None
                or u.path not in ('', '/') or u.query or u.fragment or u.hostname in ('localhost', '127.0.0.1', '::1')
                or not re.fullmatch(r'[A-Za-z0-9.-]+', u.hostname)):
            raise HealthFailure('public_origin_invalid')
        host = u.hostname + (':' + str(u.port) if u.port else '')
        return 'https://' + host, host
    except ValueError:
        raise HealthFailure('public_origin_invalid') from None


def healthy(raw):
    """Kiçik JSON health cavabında yalnız Healthy statusunu uğurlu sayır."""
    if len(raw) > 8192:
        raise HealthFailure('health_response_oversized')
    try:
        value = json.loads(raw)
        if not isinstance(value, dict) or value.get('status') != 'Healthy':
            raise HealthFailure('health_not_ready')
    except (ValueError, UnicodeError):
        raise HealthFailure('health_response_invalid') from None


class LiveProbe:
    def __init__(self, deadline):
        """Bütün alt əməliyyatları eyni son vaxt büdcəsinə bağlayır."""
        self.deadline = deadline

    def budget(self):
        """Bir Docker/HTTP əməliyyatının vaxtını ümumi deadline-dan artıq vermir."""
        remaining = self.deadline - time.monotonic()
        if remaining <= 0:
            raise HealthFailure('deadline_exceeded')
        return min(5, remaining)

    def docker(self, *args, input_bytes=None):
        """Docker çıxışını yaddaşda saxlayır; stderr, env və sərbəst xəta mətni loga getmir."""
        try:
            p = subprocess.run(['docker', *args], input=input_bytes, capture_output=True, timeout=self.budget())
        except (OSError, subprocess.TimeoutExpired):
            raise HealthFailure('docker_unavailable') from None
        if p.returncode:
            raise HealthFailure('docker_probe_failed')
        return p.stdout

    def inspect(self):
        """Yalnız sabit API konteynerini oxuyur; tam inspect məlumatını çap etmir."""
        try:
            items = json.loads(self.docker('inspect', 'ecafe-api'))
            if len(items) != 1:
                raise HealthFailure('container_missing')
            return items[0]
        except (ValueError, TypeError, KeyError):
            raise HealthFailure('container_metadata_invalid') from None

    def release(self, container_id):
        """Runner-in yaratdığı kiçik release markerini konkret konteyner ID-sindən oxuyur."""
        try:
            raw = self.docker('exec', container_id, 'cat', '/app/ECafe.Release.json')
            if len(raw) > 4096:
                raise HealthFailure('release_marker_invalid')
            return json.loads(raw)
        except (ValueError, UnicodeError):
            raise HealthFailure('release_marker_invalid') from None

    def internal(self, container_id, host, path):
        """Konteynerin localhost health ünvanını yoxlayır; TLS proksi başlığını yalnız daxildə verir."""
        return self.docker('exec', container_id, 'curl', '--fail', '--silent', '--show-error',
            '--connect-timeout', '2', '--max-time', '4', '--max-filesize', '8192',
            '-H', 'Host: ' + host, '-H', 'X-Forwarded-Proto: https', 'http://127.0.0.1:8080' + path)

    def public(self, base, path):
        """HTTPS sertifikatını yoxlayır; proxy, redirect və 200-dən fərqli cavabı qəbul etmir."""
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect(),
            urllib.request.HTTPSHandler(context=ssl.create_default_context()))
        try:
            request = urllib.request.Request(base + path, headers={'User-Agent': 'ECafe-DeployHealth/1.0'})
            with opener.open(request, timeout=self.budget()) as response:
                if response.status != 200:
                    raise HealthFailure('public_http_not_ok')
                return response.read(8193) if path != '/' else b''
        except (OSError, urllib.error.URLError, ValueError):
            raise HealthFailure('public_https_failed') from None

    def dependencies(self, env):
        """Cari named Redis hesabı ilə PING və lokal MinIO readiness yoxlayır; parol yalnız stdin-dən keçir."""
        connection = env.get('Redis__Connection', '')
        user = re.search(r'(?:^|,)\s*user=([A-Za-z0-9_]+)(?:,|$)', connection, re.I)
        password = re.search(r'(?:^|,)\s*password=([^,\r\n]+)(?:,|$)', connection, re.I)
        if not user or not password:
            raise HealthFailure('redis_health_credentials_unsupported')
        pong = self.docker('exec', '-i', 'ecafe-redis', 'sh', '-c',
            'IFS= read -r REDISCLI_AUTH; export REDISCLI_AUTH; exec redis-cli --user "$1" ping',
            'sh', user.group(1), input_bytes=(password.group(1) + '\n').encode())
        if pong.strip() != b'PONG':
            raise HealthFailure('redis_not_ready')
        opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
        try:
            with opener.open('http://127.0.0.1:9000/minio/health/ready', timeout=self.budget()) as response:
                if response.status != 200:
                    raise HealthFailure('storage_not_ready')
        except (OSError, urllib.error.URLError):
            raise HealthFailure('storage_not_ready') from None


def verify_once(probe, expected_commit):
    """Dəqiq release, daxili/public health və yoxlama boyu dəyişməyən konteyner tələb edir."""
    current = probe.inspect()
    container_id = current.get('Id', '')
    if not re.fullmatch('[0-9a-f]{64}', container_id) or current.get('State', {}).get('Status') != 'running':
        raise HealthFailure('container_not_running')
    marker = probe.release(container_id)
    if not isinstance(marker, dict) or marker.get('commit') != expected_commit or marker.get('builtOnRunner') is not True:
        raise HealthFailure('release_mismatch')
    env = dict(item.split('=', 1) for item in current.get('Config', {}).get('Env', []) if '=' in item)
    base, host = public_base(env.get('HealthChecks__PublicBaseUrl') or env.get('Frontend__BaseUrl'))
    for path in ('/health/live', '/health/ready'):
        healthy(probe.internal(container_id, host, path))
    probe.dependencies(env)
    probe.public(base, '/')
    for path in ('/health/live', '/health/ready'):
        healthy(probe.public(base, path))
    after = probe.inspect()
    if after.get('Id') != container_id or after.get('State', {}).get('Status') != 'running':
        raise HealthFailure('container_changed')
    return {'status': 'healthy', 'release': expected_commit, 'internal': True, 'publicHttps': True,
            'redis': True, 'storage': True}


def wait_for_health(expected_commit, timeout=120, probe=None, clock=time.monotonic, sleep=time.sleep, emit=print):
    """Məhdud retry edir; uğursuzluğun yalnız sabit kodunu yazır, heç bir tətbiq/baza dəyişikliyi etmir."""
    if not re.fullmatch('[0-9a-f]{40}', expected_commit) or not 10 <= timeout <= 600:
        raise HealthFailure('arguments_invalid')
    deadline = clock() + timeout
    probe = probe or LiveProbe(deadline)
    reason = 'not_checked'
    while clock() < deadline:
        try:
            result = verify_once(probe, expected_commit)
            if clock() >= deadline:
                raise HealthFailure('deadline_exceeded')
            emit(json.dumps(result))
            return result
        except HealthFailure as exc:
            reason = str(exc)
            emit(json.dumps({'status': 'waiting', 'reason': reason}))
            remaining = deadline - clock()
            if remaining > 0:
                sleep(min(2, remaining))
    raise HealthFailure('deployment_health_timeout:' + reason)


def main():
    """CLI yalnız yoxlama nəticəsini verir; uğursuz hazırlıq deploy üçün qeyri-sıfır exit kodudur."""
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--expected-commit', required=True)
    parser.add_argument('--timeout-seconds', type=int, default=120)
    args = parser.parse_args()
    try:
        wait_for_health(args.expected_commit, args.timeout_seconds)
        return 0
    except HealthFailure as exc:
        print(json.dumps({'status': 'failed', 'reason': str(exc)}))
        return 1
    except Exception:
        print(json.dumps({'status': 'failed', 'reason': 'unexpected_probe_failure'}))
        return 1


if __name__ == '__main__':
    raise SystemExit(main())
