"""Synthetic health-gate regressions; no Docker, sockets, secrets or live services."""
from contextlib import redirect_stdout
import importlib.util
import io
import json
from pathlib import Path
import ssl
import subprocess
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location('health_gate', Path(__file__).with_name('verify_deployment_health.py'))
gate = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(gate)
SHA = 'a' * 40
CID = 'b' * 64


class FakeProbe:
    def __init__(self):
        """Bütün xarici çağırışları sabit sintetik cavabla əvəz edir."""
        self.marker = {'commit': SHA, 'builtOnRunner': True}
        self.metadata = {'Id': CID, 'State': {'Status': 'running'}, 'Config': {'Env':
            ['Frontend__BaseUrl=https://public.example.test', 'Jwt__Key=SECRET_MUST_NOT_APPEAR']}}
        self.internal_body = b'{"status":"Healthy"}'
        self.public_body = b'{"status":"Healthy"}'
        self.calls = []
        self.changed_after_probe = False
        self.inspections = 0

    def inspect(self):
        """İkinci oxumada konteyner dəyişməsini modelləşdirir."""
        self.inspections += 1
        return {**self.metadata, 'Id': 'c' * 64} if self.changed_after_probe and self.inspections > 1 else self.metadata

    def release(self, container_id):
        """Release markerini şəbəkəsiz qaytarır."""
        return self.marker

    def internal(self, container_id, host, path):
        """Daxili health çağırışının sabit ID və Host istifadə etdiyini qeyd edir."""
        self.calls.append(('internal', container_id, host, path))
        return self.internal_body

    def public(self, base, path):
        """Public HTTPS yoxlamasını real sorğu göndərmədən qeyd edir."""
        self.calls.append(('public', base, path))
        return self.public_body

    def dependencies(self, env):
        """Redis/MinIO nəqliyyatını saxta uğurla əvəz edir; ayrıca failure testləri var."""
        return None


class HealthGateTests(unittest.TestCase):
    def test_exact_release_both_internal_checks_and_public_https_are_required(self):
        probe = FakeProbe()
        result = gate.verify_once(probe, SHA)
        self.assertEqual('healthy', result['status'])
        self.assertEqual([('internal', CID, 'public.example.test', '/health/live'),
                          ('internal', CID, 'public.example.test', '/health/ready'),
                          ('public', 'https://public.example.test', '/'),
                          ('public', 'https://public.example.test', '/health/live'),
                          ('public', 'https://public.example.test', '/health/ready')], probe.calls)

    def test_wrong_release_cannot_pass_with_an_old_healthy_api(self):
        probe = FakeProbe()
        probe.marker['commit'] = 'd' * 40
        with self.assertRaisesRegex(gate.HealthFailure, 'release_mismatch'):
            gate.verify_once(probe, SHA)
        self.assertEqual([], probe.calls)

    def test_release_must_have_runner_provenance(self):
        probe = FakeProbe()
        probe.marker['builtOnRunner'] = False
        with self.assertRaises(gate.HealthFailure):
            gate.verify_once(probe, SHA)

    def test_container_replacement_during_probe_fails(self):
        probe = FakeProbe()
        probe.changed_after_probe = True
        with self.assertRaisesRegex(gate.HealthFailure, 'container_changed'):
            gate.verify_once(probe, SHA)

    def test_not_running_fails_before_release_or_network(self):
        probe = FakeProbe()
        probe.metadata['State']['Status'] = 'restarting'
        with self.assertRaisesRegex(gate.HealthFailure, 'container_not_running'):
            gate.verify_once(probe, SHA)

    def test_nonhealthy_invalid_and_oversized_bodies_fail(self):
        for body in (b'{"status":"Degraded"}', b'<html>login</html>', b'[]', b'x' * 8193):
            with self.subTest(body=body[:30]):
                probe = FakeProbe()
                probe.internal_body = body
                with self.assertRaises(gate.HealthFailure):
                    gate.verify_once(probe, SHA)

    def test_public_health_must_be_healthy_too(self):
        probe = FakeProbe()
        probe.public_body = b'{"status":"Unhealthy"}'
        with self.assertRaises(gate.HealthFailure):
            gate.verify_once(probe, SHA)

    def test_dependency_failure_prevents_a_false_success(self):
        for reason in ('redis_not_ready', 'storage_not_ready'):
            probe = FakeProbe()
            probe.dependencies = unittest.mock.Mock(side_effect=gate.HealthFailure(reason))
            with self.assertRaisesRegex(gate.HealthFailure, reason):
                gate.verify_once(probe, SHA)

    def test_redis_password_is_supplied_on_stdin_not_in_arguments(self):
        with patch.object(gate.LiveProbe, 'docker', return_value=b'PONG') as docker, patch.object(gate.urllib.request, 'build_opener') as build:
            build.return_value.open.return_value.__enter__.return_value.status = 200
            with patch.object(gate.time, 'monotonic', return_value=0):
                gate.LiveProbe(10).dependencies({'Redis__Connection':'redis:6379,user=ecafe_cache,password=SYNTHETIC_SECRET!@#$%^&*;=+'})
            self.assertNotIn('SYNTHETIC_SECRET', repr(docker.call_args.args))
            self.assertEqual(b'SYNTHETIC_SECRET!@#$%^&*;=+\n', docker.call_args.kwargs['input_bytes'])

    def test_untrusted_public_configuration_is_rejected(self):
        for value in ('http://public.example.test', 'https://user:SECRET@public.example.test',
                      'https://public.example.test/path', 'https://public.example.test?q=SECRET',
                      'https://public.example.test#fragment', 'https://localhost', 'https://public.example.test:bad', None):
            with self.subTest(value=value):
                with self.assertRaisesRegex(gate.HealthFailure, '^public_origin_invalid$'):
                    gate.public_base(value)

    def test_operator_can_set_a_distinct_public_health_origin(self):
        probe = FakeProbe()
        probe.metadata['Config']['Env'].append('HealthChecks__PublicBaseUrl=https://api.example.test')
        gate.verify_once(probe, SHA)
        self.assertEqual('api.example.test', probe.calls[0][2])

    def test_retry_is_bounded_and_does_not_emit_environment_secrets(self):
        now = [0]
        messages = []
        probe = FakeProbe()
        probe.internal_body = b'{"status":"Unhealthy"}'
        def sleep(seconds):
            """Həqiqi gözləmə əvəzinə yalnız test saatını irəli aparır."""
            now[0] += seconds
        with self.assertRaisesRegex(gate.HealthFailure, 'deployment_health_timeout'):
            gate.wait_for_health(SHA, 10, probe=probe, clock=lambda: now[0], sleep=sleep, emit=messages.append)
        self.assertEqual(10, now[0])
        self.assertEqual(5, len(messages))
        self.assertNotIn('SECRET', '\n'.join(messages))

    def test_retry_can_recover_without_sleeping_after_success(self):
        probe = FakeProbe()
        probe.inspect = unittest.mock.Mock(side_effect=[gate.HealthFailure('docker_probe_failed'), probe.metadata, probe.metadata])
        now = [0]
        def sleep(seconds):
            """Retry fasiləsini real gecikmə olmadan modelləşdirir."""
            now[0] += seconds
        result = gate.wait_for_health(SHA, 10, probe=probe, clock=lambda: now[0], sleep=sleep, emit=lambda _: None)
        self.assertEqual('healthy', result['status'])
        self.assertEqual(2, now[0])

    def test_invalid_arguments_fail_closed(self):
        for sha, timeout in (('bad', 120), (SHA, 0), (SHA, 601)):
            with self.assertRaises(gate.HealthFailure):
                gate.wait_for_health(sha, timeout, probe=FakeProbe())

    def test_live_transport_has_tls_validation_no_proxy_and_no_redirect(self):
        with patch.object(gate.urllib.request, 'build_opener') as build:
            response = build.return_value.open.return_value.__enter__.return_value
            response.status = 200
            response.read.return_value = b'{"status":"Healthy"}'
            with patch.object(gate.time, 'monotonic', return_value=0):
                gate.LiveProbe(10).public('https://public.example.test', '/health/ready')
            handlers = build.call_args.args
            self.assertEqual({}, handlers[0].proxies)
            self.assertIsInstance(handlers[1], gate.NoRedirect)
            self.assertTrue(handlers[2]._context.check_hostname)
            self.assertEqual(ssl.CERT_REQUIRED, handlers[2]._context.verify_mode)

    def test_redirect_is_not_followed(self):
        self.assertIsNone(gate.NoRedirect().redirect_request(None, None, 302, '', {}, 'https://other.test'))

    def test_docker_failure_does_not_leak_stderr(self):
        with patch.object(gate.subprocess, 'run', return_value=subprocess.CompletedProcess([], 1, b'', b'SECRET')):
            with patch.object(gate.time, 'monotonic', return_value=0):
                with self.assertRaisesRegex(gate.HealthFailure, '^docker_probe_failed$'):
                    gate.LiveProbe(10).docker('inspect', 'ecafe-api')

    def test_unexpected_cli_failure_is_redacted_and_exits_nonzero(self):
        output = io.StringIO()
        with patch.object(gate, 'wait_for_health', side_effect=RuntimeError('SECRET')), patch('sys.argv',
                ['gate', '--expected-commit', SHA]), redirect_stdout(output):
            self.assertEqual(1, gate.main())
        self.assertNotIn('SECRET', output.getvalue())
        self.assertEqual('failed', json.loads(output.getvalue())['status'])


if __name__ == '__main__':
    unittest.main()
