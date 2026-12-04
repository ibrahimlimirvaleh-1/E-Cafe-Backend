"""B2 readback safety tests, all HTTP/crypto mocked; no real keys or network."""

import hashlib
import io
import json
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import MagicMock, patch
import urllib.parse

import backup_approval
import download_approved_backup as subject
from test_backup_approval import receipt


class ReadbackTests(unittest.TestCase):
    # Her test yeni sintetik ciphertext ve private output ile isleyir, real qovluqlara toxunmur.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-readback-test-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.output = self.root / "backup.age"
        self.data = b"synthetic ciphertext"
        self.approval = backup_approval.validate_receipt(receipt(self.data))
        self.secret = "synthetic-private-token-never-print"
        self.auth = {"authorizationToken": self.secret, "apiInfo": {"storageApi": {"downloadUrl": "https://f005.backblazeb2.com"}}}
        self.headers = {"Content-Length": str(len(self.data)), "X-Bz-File-Id": self.approval.file_id,
            "X-Bz-File-Name": urllib.parse.quote(self.approval.object_name), "X-Bz-Content-Sha1": self.approval.sha1,
            "X-Bz-Info-sha256": self.approval.sha256}
        self.response = MagicMock(status=200, headers=self.headers)
        self.response.__enter__.return_value = self.response
        self.response.read.side_effect = [self.data, b""]
        self.opener = MagicMock(); self.opener.open.return_value = self.response
        disk = patch.object(subject.shutil, "disk_usage", return_value=SimpleNamespace(free=100 * 1024**3))
        disk.start(); self.addCleanup(disk.stop)

    # Native GET, token basligi, exact version ve iki hash yoxlanir; sirr fayla yazilmir.
    def test_exact_get_and_verified_bytes(self):
        subject.download(self.approval, self.auth, self.output, self.opener)
        request = self.opener.open.call_args.args[0]
        self.assertEqual(request.get_method(), "GET")
        self.assertEqual(request.get_header("Authorization"), self.secret)
        self.assertEqual(request.full_url, "https://f005.backblazeb2.com/b2api/v4/b2_download_file_by_id?fileId=synthetic-file-id")
        self.assertNotIn(self.secret, request.full_url)
        self.assertEqual(self.output.read_bytes(), self.data)
        self.assertFalse(self.output.with_name(self.output.name + ".partial").exists())

    # Yanlis status/versiya/ad/olcu/hash basliqlarinda body oxunmur, fayl yaranmir.
    def test_wrong_response_headers_fail_before_writing(self):
        for key in self.headers:
            with self.subTest(key=key):
                self.response.headers = {**self.headers, key: "wrong"}
                with self.assertRaises(ValueError): subject.download(self.approval, self.auth, self.output, self.opener)
                self.response.read.assert_not_called()
                self.assertFalse(self.output.exists())
        self.response.headers = self.headers; self.response.status = 206
        with self.assertRaises(ValueError): subject.download(self.approval, self.auth, self.output, self.opener)

    # Qisa, artiq veya deymis byte-lar tesdiqli fayl kimi yayilmir; partial sifrelidir.
    def test_body_tampering_fails_hash_and_length(self):
        for data in (b"short", b"x" * len(self.data), self.data + b"extra"):
            with self.subTest(size=len(data)), tempfile.TemporaryDirectory() as folder:
                self.response.read.side_effect = [data, b""]
                output = Path(folder) / "new.age"
                with self.assertRaises(ValueError): subject.download(self.approval, self.auth, output, self.opener)
                self.assertFalse(output.exists())

    # Basqa HTTPS hostu, port, query ve redirect ile token gonderilmir.
    def test_destination_and_redirect_guards(self):
        for base in ("http://f005.backblazeb2.com", "https://evil.invalid", "https://f005.backblazeb2.com.evil.invalid",
                     "https://user@f005.backblazeb2.com", "https://f005.backblazeb2.com:444", "https://f005.backblazeb2.com/path"):
            with self.subTest(base=base), self.assertRaises(ValueError): subject.download_url(base, self.approval.file_id)
        self.assertIsNone(subject.NoRedirect().redirect_request(None, None, 302, "", {}, "https://evil.invalid"))

    # Movcud encrypted backup ve yarim download evezlenmir/silinmir.
    def test_existing_output_and_partial_not_overwritten(self):
        self.output.write_bytes(b"preserve")
        with self.assertRaises(ValueError): subject.download(self.approval, self.auth, self.output, self.opener)
        self.assertEqual(self.output.read_bytes(), b"preserve")
        other = self.root / "other.age"; partial = self.root / "other.age.partial"; partial.write_bytes(b"preserve partial")
        with self.assertRaises(ValueError): subject.download(self.approval, self.auth, other, self.opener)
        self.assertEqual(partial.read_bytes(), b"preserve partial")
        self.opener.open.assert_not_called()

    # Local preflight hec bir parol, key decryption veya B2 cagrisi etmir.
    def test_preflight_and_read_key_scope(self):
        path = self.root / "receipt.json"; raw = json.dumps(receipt()).encode(); path.write_bytes(raw)
        identity = self.root / "identity.age"; identity.write_bytes(b"age-encryption.org/v1\n-> scrypt synthetic")
        credentials = self.root / "read.age"; credentials.write_bytes(b"age-encryption.org/v1\nsynthetic")
        args = SimpleNamespace(receipt=str(path), receipt_sha256=hashlib.sha256(raw).hexdigest(),
            identity=str(identity), credentials=str(credentials), output=str(self.output), preflight=True)
        record = {"bucket": subject.b2.BUCKET, "bucket_id": subject.b2.BUCKET_ID, "prefix": subject.b2.PREFIX,
                  "endpoint": subject.b2.ENDPOINT, "key_id": self.secret, "application_key": self.secret}
        with patch.object(subject.crypto, "decrypt_local", return_value=json.dumps(record).encode()) as decrypt, \
             patch.object(subject.crypto, "ensure_tools", return_value=("synthetic-age", "synthetic-keygen")), \
             patch.object(subject.b2, "authorize", return_value=self.auth) as authorize, \
             patch.object(subject.b2, "verify_storage_authority") as authority, patch.object(subject, "download") as download, \
             patch.object(subject.archive, "verify_ciphertext"):
            self.assertEqual(subject.perform(args)["status"], "download_preflight_verified")
            decrypt.assert_not_called(); authorize.assert_not_called(); download.assert_not_called()
            args.preflight = False
            result = subject.perform(args)
            self.assertEqual(result["status"], "download_verified")
            authority.assert_called_once_with(self.auth, ["listFiles", "readFiles"])
            self.assertNotIn(self.secret, json.dumps(result))
            download.reset_mock(); authority.side_effect = ValueError(self.secret)
            result = subject.perform(args)
            self.assertEqual(result["status"], "download_not_verified")
            self.assertNotIn(self.secret, json.dumps(result)); download.assert_not_called()


if __name__ == "__main__": unittest.main()
