"""Yeni recovery importunun yalnız sintetik key/crypto ilə təhlükəsizlik yoxlamaları."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
import protect_recovery_read_key as subject
from test_backup_recovery import read_authority


class ProtectRecoveryKeyTests(unittest.TestCase):
    def setUp(self):
        """Hər sınaqda canlı məlumatı olmayan ayrıca test kit-i yaradır."""
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.recipient = 'age1pq1' + 'a' * 120
        (self.root / 'recipient.txt').write_text(self.recipient)
        (self.root / 'identity-proof.json').write_text(json.dumps({'status':'new_identity_verified',
            'recipient_sha256':hashlib.sha256(self.recipient.encode()).hexdigest()}))
        self.key = {'key_id':'synthetic-id', 'application_key':'synthetic-secret-not-real'}

    def test_extra_write_or_delete_capabilities_never_get_saved(self):
        """Oxuma adı altında upload/delete/admin key saxlanmır."""
        for capability in ['writeFiles','deleteFiles','writeKeys','listAllBucketNames']:
            with self.subTest(capability=capability), patch.object(subject.b2,'authorize',return_value=read_authority(['listFiles','readFiles',capability])):
                result = subject.protect(self.root, self.key)
                self.assertEqual('not_verified',result['status'])
                self.assertFalse((self.root/'b2-read-credentials.age').exists())

    def test_other_bucket_or_prefix_is_rejected(self):
        """Düzgün capability olsa da başqa məlumat sərhədi qəbul olunmur."""
        for field,value in [('namePrefix','other/'),('buckets',[])]:
            auth = read_authority(); auth['apiInfo']['storageApi']['allowed'][field] = value
            with patch.object(subject.b2,'authorize',return_value=auth):
                self.assertEqual('not_verified',subject.protect(self.root,self.key)['status'])
                self.assertFalse((self.root/'ready.json').exists())

    def test_private_key_is_encrypted_and_recovery_checked_before_ready(self):
        """Hazır statusu yalnız şifrəli yazma və owner-parolu ilə açılma yoxlanandan sonra yaranır."""
        with patch.object(subject.b2,'authorize',return_value=read_authority()), \
             patch.object(subject.crypto,'ensure_tools',return_value=(Path('age'),Path('keygen'))), \
             patch.object(subject.crypto,'encrypt_bytes',return_value=b'synthetic-encrypted-only'), \
             patch.object(subject.crypto,'decrypt_local',return_value=json.dumps(self.key).encode()):
            result = subject.protect(self.root,self.key)
        self.assertEqual('verified',result['status'])
        self.assertEqual(b'synthetic-encrypted-only',(self.root/'b2-read-credentials.age').read_bytes())
        self.assertNotIn(self.key['application_key'],(self.root/'ready.json').read_text())
        self.assertFalse(result['read_key_on_server'])

    def test_existing_artifacts_are_never_overwritten(self):
        """Qismən və ya hazır kit-in recovery faylı yeni key ilə səssiz əvəz edilmir."""
        (self.root/'ready.json').write_text('original')
        with patch.object(subject.b2,'authorize') as authorize:
            self.assertEqual('not_verified',subject.protect(self.root,self.key)['status'])
            authorize.assert_not_called()
        self.assertEqual('original',(self.root/'ready.json').read_text())


if __name__ == '__main__':
    unittest.main()
