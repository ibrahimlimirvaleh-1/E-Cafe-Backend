"""Receipt trust and legacy-pinning guards; synthetic inputs only."""

import hashlib
import json
from pathlib import Path
import tempfile
import unittest

import backup_approval as subject
import restore_archive as archive
from test_restore_archive import fixture


# Acar ve real backup metadatasi olmayan, hashli operator tesdiqi modeli yaradir.
def receipt(payload=b"synthetic ciphertext"):
    run = "20261204T082603Z-12345678"
    return {"version": 1, "run_id": run, "sha256": hashlib.sha256(payload).hexdigest(),
            "sha1": hashlib.sha1(payload).hexdigest(), "ciphertext_bytes": len(payload),
            "recipient_sha256": subject.RECIPIENT_SHA256, "bucket": subject.BUCKET,
            "object_name": "ecafe/daily/" + run + "/backup.tar.gz.age", "file_id": "synthetic-file-id",
            "finished_at_utc": "2026-12-04T08:27:05.810130+00:00", "object_count": 1, "active_file_references": 1}


class ApprovalTests(unittest.TestCase):
    # Yeni receipt fayli yalniz hemin testin muveqqeti qovlugunda yaranir.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-approval-test-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        self.path = self.root / "approval.json"
        self.raw = json.dumps(receipt()).encode()
        self.path.write_bytes(self.raw)
        self.pin = hashlib.sha256(self.raw).hexdigest()

    # Etibarli receipt hash-i ve backup hash-i bir-birinden ayridir; ikisi de mecburidir.
    def test_pin_and_ciphertext(self):
        approved = subject.load_receipt(self.path, self.pin)
        cipher = self.root / "synthetic.age"; cipher.write_bytes(b"synthetic ciphertext")
        archive.verify_ciphertext(cipher, approved)
        cipher.write_bytes(b"different ciphertext")
        with self.assertRaises(ValueError): archive.verify_ciphertext(cipher, approved)
        self.path.write_bytes(self.raw + b"\n")
        with self.assertRaisesRegex(ValueError, "approved_receipt_hash_mismatch"):
            subject.load_receipt(self.path, self.pin)

    # Receipt veya pin-den biri yoxdursa qorumalar otomatik yumsalmir; default kohne backup qalir.
    def test_explicit_pair_required_and_legacy_unchanged(self):
        self.assertIsNone(subject.load_receipt(None, None))
        for path, pin in ((self.path, None), (None, self.pin), (self.path, "bad"), ("relative.json", self.pin)):
            with self.subTest(path=path), self.assertRaises(ValueError): subject.load_receipt(path, pin)
        cipher = self.root / "synthetic.age"; cipher.write_bytes(b"synthetic ciphertext")
        with self.assertRaises(ValueError): archive.verify_ciphertext(cipher)
        self.assertEqual(archive.BACKUP_RUN, "20261130T123845Z-18554ffe")

    # Wrong bucket/prefix/recipient, boyuk olcu, bool say ve yararsiz vaxt redd edilir.
    def test_invalid_approval_fields(self):
        changes = {"bucket": "other", "object_name": "https://untrusted.invalid/file", "recipient_sha256": "f" * 64,
                   "file_id": "../escape", "run_id": "../../escape", "sha1": "bad", "sha256": "bad",
                   "ciphertext_bytes": True, "object_count": 10001, "active_file_references": 2,
                   "finished_at_utc": [], "version": True}
        for field, value in changes.items():
            with self.subTest(field=field), self.assertRaises(ValueError):
                subject.validate_receipt({**receipt(), field: value})
        with self.assertRaises(ValueError): subject.validate_receipt({**receipt(), "Authorization": "synthetic-private"})

    # Iki eyni acar ve mehdudiyyetden boyuk JSON tesdiq kimi oxunmur.
    def test_duplicate_and_oversized_receipt(self):
        for raw in (b'{"version":1,"version":1}', b" " * 8193):
            self.path.write_bytes(raw)
            with self.assertRaises(ValueError): subject.load_receipt(self.path, hashlib.sha256(raw).hexdigest())

    # Yeni manifest yalniz tesdiqlenmis run/count ile qebul edilir; default pin deyismir.
    def test_new_manifest_matches_approval_only(self):
        approved = subject.validate_receipt(receipt())
        # fixture yalniz saxta DB/obyekt byte-larindan ibaretdir.
        def update(manifest): manifest.update(run_id=approved.run_id)
        with tempfile.TemporaryDirectory() as folder:
            with self.assertRaises(ValueError): archive.validate_stream(fixture(manifest_change=update), Path(folder))
        for expected_count in (1, 2):
            with tempfile.TemporaryDirectory() as folder:
                data = receipt(); data["object_count"] = expected_count
                target = subject.validate_receipt(data)
                if expected_count == 1:
                    self.assertEqual(len(archive.validate_stream(fixture(manifest_change=update), Path(folder), target)["objects"]), 1)
                else:
                    with self.assertRaises(ValueError): archive.validate_stream(fixture(manifest_change=update), Path(folder), target)


if __name__ == "__main__": unittest.main()
