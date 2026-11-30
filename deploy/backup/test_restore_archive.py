"""Synthetic archive validation; never opens the owner's real identity or backup."""

import hashlib
import io
import json
from pathlib import Path
import tarfile
import tempfile
import unittest
from unittest.mock import patch

import restore_archive as subject


# Saxta, tam manifestli arxiv yaradir; hec bir canli DB ve ya secret yoxdur.
def fixture(changes=None, extra=None, manifest_change=None):
    key = "12345678-1234-1234-1234-123456789abc"
    object_path = "objects/" + hashlib.sha256(key.encode()).hexdigest() + ".bin"
    files = {name: b"synthetic-private-component" for name in subject.STATIC_FILES - {"manifest.json"}}
    files["database.dump"] = b"PGDMPsynthetic-not-an-actual-database"
    files[object_path] = b"synthetic-object"
    inventory = {"objects": [{"key": key, "path": object_path, "size": len(files[object_path]), "content_type": "image/png", "metadata": {}}]}
    files["objects.json"] = json.dumps(inventory).encode()
    manifest = {"version": 1, "run_id": subject.BACKUP_RUN, "recipient_sha256": subject.RECIPIENT_SHA256,
        "object_count": 1, "active_file_references": 1,
        "files": [{"path": name, "bytes": len(raw), "sha256": hashlib.sha256(raw).hexdigest()} for name, raw in files.items()]}
    if manifest_change: manifest_change(manifest)
    files["manifest.json"] = json.dumps(manifest).encode()
    if changes: files.update(changes)
    output = io.BytesIO()
    with tarfile.open(fileobj=output, mode="w:gz") as archive:
        for name, raw in files.items():
            entry = tarfile.TarInfo(name)
            entry.size = len(raw)
            archive.addfile(entry, io.BytesIO(raw))
        if extra:
            archive.addfile(extra, io.BytesIO(b"x" * extra.size) if extra.isfile() else None)
    output.seek(0)
    return output


class ArchiveTests(unittest.TestCase):
    # Her test ucun yeni test payload yaradir, canli qovluqlara toxunmur.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix=".rt-", dir=Path(__file__).parent)
        self.addCleanup(self.temp.cleanup)
        self.work = Path(self.temp.name)
        self.payload = self.work / ("payload-" + "a" * 32)
        self.payload.mkdir()

    # Butun componentler hashlenir, amma yalniz DB/objects diskde qalir.
    def test_only_required_data_materialized(self):
        result = subject.validate_stream(fixture(), self.payload)
        self.assertEqual(len(result["objects"]), 1)
        self.assertEqual({p.name for p in self.payload.iterdir()}, {"objects", "database.dump"})
        for name in ["roles.sql", "runtime-private.json", "data-protection-keys.tar", "config"]:
            self.assertFalse((self.payload / name).exists())

    # Daxili hashden ferqli melumat hec vaxt restored kimi islenmir.
    def test_checksum_mismatch(self):
        with self.assertRaises(ValueError): subject.validate_stream(fixture(changes={"database.dump": b"PGDMPtampered"}), self.payload)

    # Basqa run/recipient ile manifest qebul edilmir.
    def test_wrong_manifest_identity(self):
        for field in ["run_id", "recipient_sha256"]:
            with self.subTest(field=field), tempfile.TemporaryDirectory() as folder:
                with self.assertRaises(ValueError): subject.validate_stream(fixture(manifest_change=lambda m: m.update({field: "wrong"})), Path(folder))

    # Link, device, traversal ve absolute adlar yazilmazdan evvel redd edilir.
    def test_unsafe_entries(self):
        for name, kind in [("../x", tarfile.REGTYPE), ("/x", tarfile.REGTYPE), ("C:/x", tarfile.REGTYPE),
                           ("objects\\x", tarfile.REGTYPE), ("database.dump", tarfile.SYMTYPE), ("fifo", tarfile.FIFOTYPE)]:
            entry = tarfile.TarInfo(name)
            entry.type = kind
            with self.subTest(name=name), self.assertRaises(ValueError): subject.validate_member(entry)

    # Duplicate fayl arxivde sonradan evvelki melumati eze bilmir.
    def test_duplicate_member(self):
        extra = tarfile.TarInfo("database.dump")
        extra.size = 1
        with self.assertRaises(ValueError): subject.validate_stream(fixture(extra=extra), self.payload)

    # Tek obyektin olcusu memory budgetinden cixa bilmir.
    def test_object_limit(self):
        entry = tarfile.TarInfo("objects/" + "a" * 64 + ".bin")
        entry.size = 64 * 1024**2 + 1
        with self.assertRaises(ValueError): subject.validate_member(entry)

    # Cleanup yalniz scriptin own payload fayllarini temizleyir; esas qovluq qalir.
    def test_scoped_cleanup(self):
        subject.validate_stream(fixture(), self.payload)
        sentinel = self.work / "do-not-delete"
        sentinel.write_bytes(b"preserve")
        subject.cleanup_payload(self.payload, self.work)
        self.assertFalse(self.payload.exists())
        self.assertEqual(sentinel.read_bytes(), b"preserve")

    # Tesadufi veya basqa run-in qovlugu recursive silinmir.
    def test_foreign_cleanup_rejected(self):
        foreign = self.work / "not-payload"
        foreign.mkdir()
        with self.assertRaises(ValueError): subject.cleanup_payload(foreign, self.work)
        self.assertTrue(foreign.exists())

    # Manifest duz olsa bele age authentication ugursuzdursa berpa baslamir.
    def test_failed_age_authentication(self):
        class Process:
            stdout = fixture()
            # Saxta age fail cavabi qaytarir.
            def wait(self, timeout): return 1
            # Heqiqi proses yaranmayib.
            def kill(self): pass
        with patch.object(subject.subprocess, "Popen", return_value=Process()):
            with self.assertRaises(ValueError): subject.decrypt_and_validate("unused", "unused", "unused", self.payload)

    # Yalnis ciphertext olcusu acar acilmazdan evvel redd edilir.
    def test_wrong_ciphertext_before_decryption(self):
        path = self.work / "synthetic.age"
        path.write_bytes(b"not-backup")
        with self.assertRaises(ValueError): subject.verify_ciphertext(path)


if __name__ == "__main__":
    unittest.main()
