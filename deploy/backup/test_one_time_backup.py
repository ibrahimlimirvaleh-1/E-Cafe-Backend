"""One-time backup guards tested without production writes or B2 uploads."""

import io
import json
from pathlib import Path
import tarfile
import tempfile
import types
import unittest
from unittest.mock import patch

import one_time_backup as backup


class BackupGuardTests(unittest.TestCase):
    # Online nuxse muddetinde konfiqurasiya ve container deyisikliyi signature-da tutulur.
    def test_source_signature_detects_config_and_restart(self):
        with tempfile.TemporaryDirectory() as folder:
            root = Path(folder)
            for name in backup.CONFIG_FILES: (root / name).write_bytes(b"synthetic-config")
            item = {"Id": "synthetic-id", "State": {"Running": True, "StartedAt": "synthetic-start"}}
            with patch.object(backup, "Path", return_value=root), patch.object(backup, "inspect", return_value=item):
                first = backup.source_stamp()
                (root / backup.CONFIG_FILES[0]).write_bytes(b"synthetic-changed")
                self.assertNotEqual(backup.source_stamp(), first)
                second = backup.source_stamp()
                item["State"]["StartedAt"] = "synthetic-restart"
                self.assertNotEqual(backup.source_stamp(), second)
                item["State"]["Running"] = False
                with self.assertRaises(ValueError): backup.source_stamp()

    # Resmi HTTPS endpoint qebul edilir, tokeni basqa hosta dasiyan URL redd edilir.
    def test_upload_urls(self):
        backup.validate_upload_url("https://pod-050-001.backblazeb2.com/b2api/v4/b2_upload_file/a/b?bucket=test")
        backup.validate_upload_url("https://pod-050-001.backblaze.com/b2api/v2/b2_upload_file/a/b")
        for url in ["http://pod-050.backblaze.com/b2api/v4/b2_upload_file", "https://evil.example/b2api/v4/b2_upload_file",
                    "https://pod-050.backblaze.com.evil.example/b2api/v4/b2_upload_file",
                    "https://user@pod-050.backblaze.com/b2api/v4/b2_upload_file",
                    "https://pod-050.backblaze.com/other", "https://pod-050.backblaze.com/b2api/v4/b2_upload_file#bad"]:
            with self.subTest(url=url), self.assertRaises(ValueError): backup.validate_upload_url(url)

    # Required fayllardan biri yoxdursa tam backup kimi qebul etmir.
    def test_reference_coverage(self):
        backup.ensure_references({"one"}, {"one": {}, "extra": {}})
        with self.assertRaises(ValueError): backup.ensure_references({"one", "missing"}, {"one": {}})

    # ACL directory/file formalarini taniyir, ambiguous ve esas data volume-ni redd edir.
    def test_redis_acl_mount_scope(self):
        self.assertEqual(backup.redis_acl_source([{"Destination": "/etc/redis-acl", "Type": "bind"}, {"Destination": "/data", "Type": "volume"}]), "ecafe-redis:/etc/redis-acl/.")
        self.assertEqual(backup.redis_acl_source([{"Destination": "/etc/users.acl", "Type": "bind"}]), "ecafe-redis:/etc/users.acl")
        with self.assertRaises(ValueError): backup.redis_acl_source([{"Destination": "/data", "Type": "volume"}])
        with self.assertRaises(ValueError): backup.redis_acl_source([{"Destination": "/etc/redis-acl", "Type": "bind"}, {"Destination": "/etc/users.acl", "Type": "bind"}])

    # Tar-da link ve path traversal restore ucun qebul edilmir.
    def test_component_tar_guards(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "test.tar"
            for name, kind in [("safe/key", tarfile.REGTYPE), ("../escape", tarfile.REGTYPE), ("/absolute", tarfile.REGTYPE), ("link", tarfile.SYMTYPE)]:
                with tarfile.open(path, "w") as archive:
                    info = tarfile.TarInfo(name)
                    info.type = kind
                    info.size = 1 if kind == tarfile.REGTYPE else 0
                    info.linkname = "outside" if kind == tarfile.SYMTYPE else ""
                    archive.addfile(info, io.BytesIO(b"x") if info.size else None)
                if name == "safe/key": self.assertEqual(backup.validate_tar(path), 1)
                else:
                    with self.assertRaises(ValueError): backup.validate_tar(path)

    # Yeni snapshot backup id yoxlamasi komanda injection-ina imkan vermir.
    def test_snapshot_command_has_no_password(self):
        self.assertNotIn("PASSWORD", backup.PG_COMMAND)
        self.assertIn("$POSTGRES_USER", backup.PG_COMMAND)
        self.assertIn("$POSTGRES_DB", backup.PG_COMMAND)

    # Ciphertext hashleri sabit vektorla yoxlanir.
    def test_digest(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "test.age"
            path.write_bytes(b"abc")
            self.assertEqual(backup.digest(path), "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")

    # B2 upload cavabi exact bucket/ad/olcu/hash ile tutusdurulur; yalniz ciphertext gedir.
    def test_upload_receipt_and_scope(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "synthetic.age"
            path.write_bytes(b"synthetic ciphertext only")
            name = "ecafe/manual/synthetic/backup.age"
            result = {"bucketId": backup.b2.BUCKET_ID, "fileName": name, "contentLength": path.stat().st_size,
                "contentSha1": backup.digest(path, "sha1"), "fileId": "synthetic-file-id"}
            class Response:
                status_code = 200
                content = b"{}"
                # Context manager yalniz mock HTTP cavabidir.
                def __enter__(self): return self
                # Mock-da xarici resurs yoxdur.
                def __exit__(self, *args): pass
                # Sirr olmayan saxta upload receipt qaytarir.
                def json(self): return result
            class Session:
                # Test request headerlerini yoxlayir, hec bir network yoxdur.
                def post(self, url, data, headers, **kwargs):
                    if data.read() != b"synthetic ciphertext only": raise AssertionError()
                    if kwargs["allow_redirects"] is not False: raise AssertionError()
                    if headers["Content-Length"] != str(path.stat().st_size): raise AssertionError()
                    return Response()
                # Mock session qaytarir.
                def __enter__(self): return self
                # Mock-da xarici resurs yoxdur.
                def __exit__(self, *args): pass
            target = {"bucketId": backup.b2.BUCKET_ID, "uploadUrl": "https://pod-050.backblaze.com/b2api/v4/b2_upload_file/a", "authorizationToken": "synthetic-secret-token"}
            auth = {"apiInfo": {"storageApi": {"apiUrl": "https://api005.backblazeb2.com"}}, "authorizationToken": "synthetic-account-token"}
            with patch.object(backup.b2, "api_request", return_value=target), patch.dict("sys.modules", {"requests": types.SimpleNamespace(Session=Session)}):
                receipt = backup.upload_ciphertext(path, name, auth)
                self.assertNotIn("synthetic-secret-token", json.dumps(receipt))
                self.assertEqual(receipt["sha256"], backup.digest(path))
                result["contentSha1"] = "mismatched"
                with self.assertRaises(ValueError): backup.upload_ciphertext(path, name, auth)
                with self.assertRaises(ValueError): backup.upload_ciphertext(path, "outside/file", auth)


if __name__ == "__main__":
    unittest.main()
