"""Pure configuration safety tests; no server, Docker or credentials."""
import copy
import importlib.util
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import json

SPEC = importlib.util.spec_from_file_location('launch_controls', Path(__file__).with_name('apply_launch_controls.py'))
controls = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(controls)


class LaunchControlTests(unittest.TestCase):
    def setUp(self):
        """Yalnız sintetik, mövcud tətbiq/biznes ayarları olan Compose nümunəsi yaradır."""
        self.compose = {'services': {name: {'image': name + ':fixed', 'volumes': ['persistent:/data']}
            for name in ('api', 'migrator', 'redis', 'postgres', 'minio')}}
        self.compose['services']['api']['environment'] = {'Payments__Mode': 'existing-value', 'Jwt__Key': 'SYNTHETIC', 'MobileApp__Enabled': 'true'}
        self.compose['services']['api']['ports'] = []
        self.env = 'Payments__Mode=existing-value\nJwt__Key=SYNTHETIC\nEmail__Password=a=b\n'

    def test_plan_changes_only_the_intended_controls(self):
        before = copy.deepcopy(self.compose)
        updated, env = controls.plan(self.compose, self.env, 'site.example.test', 1, 1)
        self.assertEqual(before, self.compose)
        self.assertEqual(controls.protected_effective(before), controls.protected_effective(updated))
        self.assertEqual(self.env, env)
        self.assertEqual('true', updated['services']['api']['environment'][controls.MFA_KEY])
        self.assertEqual('site.example.test', updated['services']['api']['environment'][controls.HOST_KEY])
        for name in ('api', 'migrator'):
            self.assertIn('ALL', updated['services'][name]['cap_drop'])
            self.assertIn('no-new-privileges:true', updated['services'][name]['security_opt'])
        self.assertIn('healthcheck', updated['services']['api'])
        for name in ('redis', 'postgres', 'minio'):
            self.assertEqual(controls.LOGGING, updated['services'][name]['logging'])

    def test_unprepared_or_absent_admins_block_mfa_enforcement(self):
        for admins, enrolled in ((0, 0), (2, 1), (1, 0)):
            with self.assertRaisesRegex(ValueError, 'all_active_admins'):
                controls.plan(self.compose, self.env, 'site.example.test', admins, enrolled)

    def test_image_volume_ports_and_financial_setting_drift_are_detectable(self):
        for field, value in (('image', 'other:new'), ('volumes', ['different:/data']), ('ports', ['8080:8080'])):
            changed = copy.deepcopy(self.compose)
            changed['services']['api'][field] = value
            self.assertNotEqual(controls.protected_effective(self.compose), controls.protected_effective(changed))
        changed = copy.deepcopy(self.compose)
        changed['services']['api']['environment']['Payments__Mode'] = 'modified'
        self.assertNotEqual(controls.protected_effective(self.compose), controls.protected_effective(changed))

    def test_unknown_logger_and_privileged_container_require_review(self):
        changed = copy.deepcopy(self.compose)
        changed['services']['redis']['logging'] = {'driver': 'syslog'}
        with self.assertRaisesRegex(ValueError, 'logger'):
            controls.plan(changed, self.env, 'site.example.test', 1, 1)
        changed = copy.deepcopy(self.compose)
        changed['services']['api']['privileged'] = True
        with self.assertRaisesRegex(ValueError, 'privileged'):
            controls.plan(changed, self.env, 'site.example.test', 1, 1)

    def test_duplicate_flags_and_invalid_host_fail_before_any_apply(self):
        changed = copy.deepcopy(self.compose)
        changed['services']['api']['environment']['authentication__mfa__requireforsuperadmins'] = 'false'
        with self.assertRaisesRegex(ValueError, 'duplicate_security_setting'):
            controls.plan(changed, self.env, 'site.example.test', 1, 1)
        for host in ('site.example.test; command', 'https://site.example.test', 'user@site.example.test'):
            with self.assertRaisesRegex(ValueError, 'health_host_invalid'):
                controls.plan(self.compose, self.env, host, 1, 1)

    def test_environment_update_preserves_all_unrelated_bytes(self):
        raw = '# comment\r\nEmail__Password=a=b\r\n' + controls.MFA_KEY + '=false\r\n'
        compose, updated = controls.plan(self.compose, raw, 'site.example.test', 1, 1)
        self.assertEqual(raw, updated)
        self.assertEqual('true', compose['services']['api']['environment'][controls.MFA_KEY])

    def test_build_only_service_uses_its_existing_image_name(self):
        container = {'Config': {'Image': 'ecafe-api'}}
        self.assertEqual('ecafe-api', controls.image_reference({'build': './backend'}, container))
        self.assertEqual('pinned:image', controls.image_reference({'image': 'pinned:image'}, container))
        with self.assertRaises(controls.ControlFailure):
            controls.image_reference({}, {})

    def test_effective_configuration_includes_migrator_profile_without_running_it(self):
        with patch.object(controls, 'command', return_value=json.dumps(self.compose)) as command:
            value = controls.effective_configuration(Path('/synthetic'))
        self.assertIn('migrator', value['services'])
        command.assert_called_once_with('docker', 'compose', '--profile', 'migrate', 'config', '--format', 'json', cwd=Path('/synthetic'))
        without_profile = copy.deepcopy(self.compose)
        del without_profile['services']['migrator']
        with self.assertRaisesRegex(controls.ControlFailure, 'migrator_profile'):
            controls.protected_effective(without_profile)

    @unittest.skipUnless(os.name == 'posix', 'POSIX permissions require Linux')
    def test_private_atomic_write_is_restricted_and_complete(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / 'private.json'
            controls.private_write(path, b'synthetic')
            self.assertEqual(b'synthetic', path.read_bytes())
            self.assertEqual([path], list(Path(folder).iterdir()))


if __name__ == '__main__':
    unittest.main()
