"""Legacy/new-recipient və B2 UI Read Only profillərinin dar client müqavilələri."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
import backup_approval as approval
import recovery_read_policy as policy
from test_backup_approval import receipt
from test_backup_recovery import read_authority


class RotationClientTests(unittest.TestCase):
    def test_new_recipient_requires_separate_trusted_pin(self):
        """Yeni arxiv fingerprint-i özünü təsdiqləyə bilməz; ayrıca operator pin-i tələb olunur."""
        value={**receipt(),'recipient_sha256':'b'*64}
        with self.assertRaises(ValueError):approval.validate_receipt(value)
        self.assertEqual('b'*64,approval.validate_receipt(value,'b'*64).recipient_sha256)
        with self.assertRaises(ValueError):approval.load_receipt(None,None,'b'*64)

    def test_new_recipient_still_requires_receipt_hash(self):
        """Recipient rotasiyası etibarlı receipt/hash cütünü və exact backup kimliyini əvəz etmir."""
        with tempfile.TemporaryDirectory() as directory:
            path=Path(directory)/'receipt.json';raw=json.dumps({**receipt(),'recipient_sha256':'b'*64}).encode();path.write_bytes(raw)
            pin=hashlib.sha256(raw).hexdigest()
            self.assertEqual('b'*64,approval.load_receipt(path,pin,'b'*64).recipient_sha256)
            with self.assertRaises(ValueError):approval.load_receipt(path,'c'*64,'b'*64)
            with self.assertRaises(ValueError):approval.load_receipt(path,pin)

    def test_exact_web_read_only_and_native_profiles(self):
        """Yalnız faktiki UI profili və əvvəlki minimal iki icazə qəbul olunur."""
        for name,caps in policy.PROFILES.items():
            account,selected,actual=policy.verify(read_authority(caps))
            self.assertEqual(name,selected);self.assertEqual(set(caps),set(actual))
            self.assertEqual(name,policy.verify(read_authority(caps),name)[1])

    def test_write_delete_admin_and_cross_bucket_access_are_rejected(self):
        """Read Only adı artıq yazma/silmə/admin və başqa bucket/prefiksə giriş vermir."""
        for name,caps in policy.PROFILES.items():
            for extra in ['writeFiles','deleteFiles','writeKeys','listAllBucketNames']:
                with self.subTest(name=name,extra=extra),self.assertRaises(ValueError):policy.verify(read_authority(caps+[extra]),name)
            for key,value in [('namePrefix','other/'),('buckets',[])]:
                auth=read_authority(caps);auth['apiInfo']['storageApi']['allowed'][key]=value
                with self.assertRaises(ValueError):policy.verify(auth,name)


if __name__=='__main__':unittest.main()
