"""Rotasiya planının əvvəlki public pin-i və ayrıca lokal sübutu qorumasını yoxlayır."""
from datetime import datetime, timezone
import hashlib
import unittest
import json
import os
from pathlib import Path
import tempfile
from unittest.mock import patch
import rotate_recovery_generation as subject


class RotationPlanTests(unittest.TestCase):
    def setUp(self):
        """Yalnız saxta public recipient və onun fingerprint-i ilə plan yaradır."""
        recipient='age1pq1'+'a'*120
        self.payload={'recipient':recipient,'recipient_sha256':hashlib.sha256(recipient.encode()).hexdigest(),
            'expected_previous_sha256':'b'*64,'generation_id':'20261221T083423Z-abcdef',
            'verified_local_at_utc':'2026-12-21T08:00:00+00:00'}
        self.now=datetime(2026,12,21,9,tzinfo=timezone.utc)

    def test_exact_public_key_and_previous_pin_are_required(self):
        """Başqa əvvəlki nəsil və ya recipient-in saxta fingerprint-i planı bloklayır."""
        value=subject.build_profile('b'*64,self.payload,self.now)
        self.assertEqual('b'*64,value['previous_recipient_sha256'])
        for key,data in [('recipient_sha256','c'*64),('expected_previous_sha256','c'*64),('recipient','AGE-SECRET-KEY-SYNTHETIC')]:
            with self.subTest(key=key),self.assertRaises(ValueError):subject.build_profile('b'*64,{**self.payload,key:data},self.now)

    def test_local_verification_must_precede_activation(self):
        """Yoxlanmamış və gələcək tarixli nəsil aktivləşdirilmir."""
        with self.assertRaises(ValueError):subject.build_profile('b'*64,{**self.payload,'verified_local_at_utc':'2026-12-21T10:00:00+00:00'},self.now)
        with self.assertRaises(ValueError):subject.build_profile('b'*64,{**self.payload,'private_identity':'synthetic'},self.now)


@unittest.skipUnless(os.name=='posix','POSIX lock/permission integration')
class RotationFilesystemTests(unittest.TestCase):
    def setUp(self):
        """Yalnız testə məxsus home/config və saxta crontab ilə real filesystem sərhədləri yaradır."""
        self.temp=tempfile.TemporaryDirectory();self.addCleanup(self.temp.cleanup)
        self.home=Path(self.temp.name);self.root=self.home/'.config/ecafe-backup';self.root.mkdir(parents=True,mode=0o700)
        self.old='age1pq1'+'b'*120;self.old_digest=hashlib.sha256(self.old.encode()).hexdigest()
        self.new='age1pq1'+'c'*120;self.new_digest=hashlib.sha256(self.new.encode()).hexdigest()
        self.config=self.root/'encryption.json'
        self.original=json.dumps({'version':1,'tool':'age','tool_version':'1.3.2','recipient':self.old,'recipient_sha256':self.old_digest}).encode()
        self.config.write_bytes(self.original);self.config.chmod(0o600)
        self.cron='# unrelated\n'+subject.installer.BEGIN+'\n*/15 * * * * old-backup\n'+subject.installer.END+'\n# existing disk job unchanged\n'
        self.current_cron=self.cron
        self.release=Path('/home/deploy/.local/lib/ecafe-backup')/('a'*64)
        self.payload={'recipient':self.new,'recipient_sha256':self.new_digest,'expected_previous_sha256':self.old_digest,
            'generation_id':'20261221T083423Z-abcdef','verified_local_at_utc':'2020-01-01T00:00:00+00:00'}
        for item in [patch.object(subject.Path,'home',return_value=self.home),
                     patch.object(subject.backup,'EXPECTED_RECIPIENT_DIGEST',self.old_digest),
                     patch.object(subject.installer,'test_release'),patch.object(subject.installer,'verify_cron_daemon'),
                     patch.object(subject.installer,'read_crontab',side_effect=lambda:self.current_cron)]:
            item.start();self.addCleanup(item.stop)

    def replace_cron(self, before, after):
        """Yalnız saxta crontab yaddaşında compare-and-swap edir; sistem crontab-ına toxunmur."""
        if self.current_cron!=before:raise ValueError('synthetic_cron_drift')
        self.current_cron=after

    def test_real_files_activation_preserves_originals_and_other_cron(self):
        """Yeni nəsil aktiv olur; private rollback və əlaqəsiz cron hissələri qorunur."""
        with patch.object(subject.installer,'replace_crontab',side_effect=self.replace_cron):
            result=subject.rotate(self.root,self.payload,self.release,True)
        self.assertEqual('activated',result['status'])
        self.assertEqual(self.new_digest,subject.generation.active_digest(self.root,self.old_digest))
        self.assertEqual(self.original,(Path(result['rollbackDirectory'])/'encryption-before.json').read_bytes())
        self.assertIn('# existing disk job unchanged',self.current_cron)
        self.assertIn(subject.installer.cron_command(self.release),self.current_cron)

    def test_cron_failure_rolls_back_both_config_and_generation(self):
        """Cron yenilənməzsə köhnə config/pin/cron tam bərpa edilir."""
        with patch.object(subject.installer,'replace_crontab',side_effect=ValueError('synthetic_cron_failure')):
            with self.assertRaisesRegex(ValueError,'original_restored'):
                subject.rotate(self.root,self.payload,self.release,True)
        self.assertEqual(self.original,self.config.read_bytes())
        self.assertFalse((self.root/'recovery-generation.json').exists())
        self.assertEqual(self.cron,self.current_cron)

    def test_dry_plan_does_not_modify_configs_or_cron(self):
        """Plan mərhələsi activation və rollback qovluğu yaratmır."""
        result=subject.rotate(self.root,self.payload,self.release,False)
        self.assertEqual('planned',result['status']);self.assertEqual(self.original,self.config.read_bytes())
        self.assertFalse((self.root/'recovery-rotations').exists());self.assertEqual(self.cron,self.current_cron)


if __name__=='__main__':unittest.main()
