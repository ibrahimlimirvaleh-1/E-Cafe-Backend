import contextlib
import io
import json
import os
from pathlib import Path
import stat
import tempfile
import types
import unittest
from unittest.mock import patch

import install_upload_credentials as installer


def fake_payload():
    """Yalniz saxta acar qaytarir; testde canli B2 hesabi istifade olunmur."""
    return {"version": 1, "bucket": installer.BUCKET, "endpoint": installer.ENDPOINT,
            "prefix": installer.PREFIX, "key_id": "test-key-id-1234",
            "application_key": "synthetic-secret-not-for-live-use"}


class PayloadTests(unittest.TestCase):
    def test_expected_destination_and_keys_only(self):
        payload = fake_payload()
        self.assertEqual(payload, installer.validate_payload(payload))
        self.assertIsNot(payload, installer.validate_payload(payload))

    def test_wrong_destination_is_rejected(self):
        for field, value in [("bucket", "other-bucket"), ("endpoint", "http://untrusted.test"), ("prefix", "")]:
            with self.subTest(field=field), self.assertRaises(ValueError):
                installer.validate_payload({**fake_payload(), field: value})

    def test_unknown_or_missing_fields_are_rejected(self):
        with self.assertRaises(ValueError):
            installer.validate_payload({**fake_payload(), "path": "/tmp/untrusted"})
        payload = fake_payload()
        del payload["key_id"]
        with self.assertRaises(ValueError):
            installer.validate_payload(payload)

    def test_version_types_are_strict(self):
        for value in [True, "1", 0, None]:
            with self.subTest(value=value), self.assertRaises(ValueError):
                installer.validate_payload({**fake_payload(), "version": value})

    def test_bad_credentials_do_not_enter_error_messages(self):
        for field, value in [("key_id", "bad\nkey"), ("application_key", "private\ninvalid"),
                             ("application_key", "x" * 513), ("key_id", None)]:
            with self.subTest(field=field):
                with self.assertRaises(ValueError) as error:
                    installer.validate_payload({**fake_payload(), field: value})
                self.assertNotIn(str(value), str(error.exception))

    def test_main_never_echoes_invalid_payload(self):
        raw = json.dumps({**fake_payload(), "bucket": "wrong"}).encode()
        output = io.StringIO()
        with patch.object(installer.sys, "stdin", types.SimpleNamespace(buffer=io.BytesIO(raw))), contextlib.redirect_stdout(output):
            self.assertEqual(1, installer.main())
        result = json.loads(output.getvalue())
        self.assertEqual("error", result["status"])
        self.assertNotIn(fake_payload()["application_key"], output.getvalue())
        self.assertNotIn(fake_payload()["key_id"], output.getvalue())

    def test_main_rejects_oversized_input(self):
        output = io.StringIO()
        with patch.object(installer.sys, "stdin", types.SimpleNamespace(buffer=io.BytesIO(b"x" * 9000))), contextlib.redirect_stdout(output):
            self.assertEqual(1, installer.main())
        self.assertEqual({"status": "error", "code": "invalid_input_or_private_path"}, json.loads(output.getvalue()))

    def test_main_redacts_unexpected_errors(self):
        raw = json.dumps(fake_payload()).encode()
        output = io.StringIO()
        with patch.object(installer.sys, "stdin", types.SimpleNamespace(buffer=io.BytesIO(raw))), \
                patch.object(installer, "install_credentials", side_effect=RuntimeError(fake_payload()["application_key"])), \
                contextlib.redirect_stdout(output):
            self.assertEqual(1, installer.main())
        self.assertEqual({"status": "error", "code": "installation_failed"}, json.loads(output.getvalue()))


@unittest.skipUnless(os.name == "posix", "Actual Linux permission checks run in the isolated remote test directory")
class PrivateFileTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-credential-test-")
        self.addCleanup(self.temp.cleanup)
        self.base = Path(self.temp.name)
        self.root = self.base / "config" / "ecafe-backup"
        self.root.parent.mkdir(mode=0o700)

    def test_private_file_and_nonsecret_receipt(self):
        receipt = installer.install_credentials(fake_payload(), self.root)
        target = self.root / "upload.json"
        self.assertEqual(0o700, stat.S_IMODE(self.root.stat().st_mode))
        self.assertEqual(0o600, stat.S_IMODE(target.stat().st_mode))
        self.assertEqual(os.geteuid(), target.stat().st_uid)
        record = json.loads(target.read_text())
        self.assertEqual(fake_payload()["application_key"], record["application_key"])
        self.assertEqual("pending", record["access_verification"])
        self.assertEqual({"status": "stored", "mode": "0600", "directory_mode": "0700", "backup_started": False}, receipt)

    def test_existing_file_is_not_overwritten(self):
        installer.install_credentials(fake_payload(), self.root)
        original = (self.root / "upload.json").read_bytes()
        with self.assertRaises(FileExistsError):
            installer.install_credentials({**fake_payload(), "application_key": "another-synthetic-secret"}, self.root)
        self.assertEqual(original, (self.root / "upload.json").read_bytes())

    def test_existing_symlink_file_is_not_followed(self):
        self.root.mkdir(mode=0o700)
        outside = self.base / "outside"
        outside.write_text("keep")
        (self.root / "upload.json").symlink_to(outside)
        with self.assertRaises(FileExistsError):
            installer.install_credentials(fake_payload(), self.root)
        self.assertEqual("keep", outside.read_text())

    def test_symlink_directory_is_rejected(self):
        outside = self.base / "outside"
        outside.mkdir(mode=0o700)
        self.root.symlink_to(outside, target_is_directory=True)
        with self.assertRaises(ValueError):
            installer.install_credentials(fake_payload(), self.root)
        self.assertFalse((outside / "upload.json").exists())

    def test_shared_directory_is_not_silently_chmodded(self):
        self.root.mkdir(mode=0o700)
        self.root.chmod(0o755)
        with self.assertRaises(ValueError):
            installer.install_credentials(fake_payload(), self.root)
        self.assertEqual(0o755, stat.S_IMODE(self.root.stat().st_mode))

    def test_writable_parent_is_rejected(self):
        self.root.parent.chmod(0o777)
        with self.assertRaises(ValueError):
            installer.install_credentials(fake_payload(), self.root)
        self.assertFalse((self.root / "upload.json").exists())

    def test_wrong_owner_is_rejected(self):
        self.root.mkdir(mode=0o700)
        with patch.object(installer.os, "geteuid", return_value=os.geteuid() + 1), self.assertRaises(ValueError):
            installer.install_credentials(fake_payload(), self.root)
        self.assertFalse((self.root / "upload.json").exists())

    def test_symlink_parent_is_rejected(self):
        self.root.parent.rmdir()
        outside = self.base / "outside"
        outside.mkdir(mode=0o700)
        self.root.parent.symlink_to(outside, target_is_directory=True)
        with self.assertRaises(ValueError):
            installer.install_credentials(fake_payload(), self.root)
        self.assertFalse((outside / "ecafe-backup" / "upload.json").exists())

    def test_write_failure_leaves_no_partial_secret(self):
        with patch.object(installer.os, "fsync", side_effect=OSError("synthetic failure")), self.assertRaises(OSError):
            installer.install_credentials(fake_payload(), self.root)
        self.assertFalse((self.root / "upload.json").exists())


if __name__ == "__main__":
    unittest.main()
