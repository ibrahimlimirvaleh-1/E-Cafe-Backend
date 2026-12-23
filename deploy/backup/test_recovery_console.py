"""Prompt yönləndirməsi və secret stdout sərhədi; heç bir real key/password istifadə olunmur."""
import subprocess
import unittest
from unittest.mock import MagicMock, patch
import recovery_console as subject


class RecoveryConsoleTests(unittest.TestCase):
    def test_default_noninteractive_behavior_is_preserved(self):
        """Headless server/test axını konsol açmır və əvvəlki private decrypt yolunda qalır."""
        with patch.object(subject,'owner_mode',return_value=False),patch.object(subject.crypto,'decrypt_local',return_value=b'synthetic') as decrypt,patch('builtins.open') as opened:
            self.assertEqual(b'synthetic',subject.decrypt_credential('age','identity.age',b'cipher'))
            with subject.stderr_sink(subprocess.DEVNULL) as sink:self.assertEqual(subprocess.DEVNULL,sink)
            opened.assert_not_called();decrypt.assert_called_once()

    def test_owner_console_is_write_only_and_plaintext_stays_in_pipe(self):
        """Yalnız prompt/stderr owner konsoluna gedir, çıxan credential terminala yazılmır."""
        console=MagicMock()
        result=MagicMock(returncode=0,stdout=b'synthetic-private-credential')
        with patch.object(subject,'owner_mode',return_value=True),patch('builtins.open',return_value=console) as opened,patch.object(subject.subprocess,'run',return_value=result) as run:
            self.assertEqual(b'synthetic-private-credential',subject.decrypt_credential('age','identity.age',b'cipher'))
        opened.assert_called_once_with('CONOUT$','wb',buffering=0)
        self.assertEqual(subprocess.PIPE,run.call_args.kwargs['stdout'])
        self.assertIs(console,run.call_args.kwargs['stderr'])
        console.read.assert_not_called();console.write.assert_not_called();console.close.assert_called_once()

    def test_absent_console_fails_instead_of_hiding_prompt(self):
        """İnteraktiv rejimdə konsol yoxdursa parol sorğusu səssiz fon rejiminə keçmir."""
        with patch.object(subject,'owner_mode',return_value=True),patch('builtins.open',side_effect=OSError('synthetic')):
            with self.assertRaisesRegex(ValueError,'private_owner_console_required'):
                with subject.stderr_sink(subprocess.PIPE):pass


if __name__=='__main__':unittest.main()
