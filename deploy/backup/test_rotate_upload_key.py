"""Synthetic-only rotation tests; B2 and SSH calls are mocked."""

import copy
from datetime import datetime, timezone
import io
import json
import os
from pathlib import Path
import stat
import tempfile
import unittest
from unittest.mock import patch

import rotate_upload_key as rotation

OLD = "synthetic-old-key-id"
NEW = "synthetic-new-key-id"
SECRET = "synthetic-secret-not-for-live-use"
ADMIN = {"key_id": "synthetic-admin-key-id", "application_key": SECRET}


# Canli hesaba aid olmayan, yoxlana bilen icaze cavabi hazirlayir.
def authority(caps=None):
    return {"accountId": "synthetic-account", "authorizationToken": "synthetic-token",
            "apiInfo": {"storageApi": {"apiUrl": "https://api005.backblazeb2.com",
                "s3ApiUrl": rotation.ENDPOINT, "allowed": {
                    "buckets": [{"id": rotation.BUCKET_ID, "name": rotation.BUCKET}],
                    "namePrefix": rotation.PREFIX, "capabilities": caps or ["writeFiles"]}}},
            "applicationKeyExpirationTimestamp": int((datetime.now(timezone.utc).timestamp() + 90 * 86400) * 1000)}


class PolicyTests(unittest.TestCase):
    # Her test ucun yeni saxta API cavabi qaytarir.
    def setUp(self):
        self.auth = authority()

    # Duzgun icazeni qebul edir, bir artiq icazeni bele redd edir.
    def test_exact_capability(self):
        rotation.verify_upload_authority(self.auth)
        for capability in ["deleteFiles", "readFiles", "listFiles", "writeKeys", "writeBucketEncryption", "bypassGovernance"]:
            with self.subTest(capability=capability):
                auth = authority(["writeFiles", capability])
                with self.assertRaises(ValueError):
                    rotation.verify_upload_authority(auth)

    # Yanlis bucket adi/id-si ve genis bucket siyahisi qebul olunmur.
    def test_bucket_boundaries(self):
        for buckets in [None, [], [{"id": rotation.BUCKET_ID, "name": "other"}],
                        [{"id": "other", "name": rotation.BUCKET}],
                        [{"id": rotation.BUCKET_ID, "name": rotation.BUCKET}] * 2]:
            with self.subTest(buckets=buckets):
                auth = copy.deepcopy(self.auth)
                auth["apiInfo"]["storageApi"]["allowed"]["buckets"] = buckets
                with self.assertRaises(ValueError):
                    rotation.verify_upload_authority(auth)

    # Prefiks, region, diger API ve bitmeyen/kohne acarlar qurasdirilmir.
    def test_other_boundaries(self):
        for variant in ["prefix", "endpoint", "other_api", "no_expiry", "expired", "too_long"]:
            with self.subTest(variant=variant):
                auth = copy.deepcopy(self.auth)
                storage = auth["apiInfo"]["storageApi"]
                if variant == "prefix": storage["allowed"]["namePrefix"] = ""
                elif variant == "endpoint": storage["s3ApiUrl"] = "https://example.com"
                elif variant == "other_api": auth["apiInfo"]["groupsApi"] = {"capabilities": ["all"]}
                elif variant == "no_expiry": auth["applicationKeyExpirationTimestamp"] = None
                elif variant == "expired": auth["applicationKeyExpirationTimestamp"] = 1
                else: auth["applicationKeyExpirationTimestamp"] += 100 * 86400000
                with self.assertRaises(ValueError):
                    rotation.verify_upload_authority(auth)

    # Hostname oxsarligi ve redirect vasitesile tokenin yayilmasini bloklayir.
    def test_http_guards(self):
        for url in ["http://api005.backblazeb2.com/b2api/v4/b2_create_key",
                    "https://api005.backblazeb2.com.evil.example/b2api/v4/b2_create_key",
                    "https://api005.backblazeb2.com@evil.example/b2api/v4/b2_create_key"]:
            with self.assertRaises(ValueError):
                rotation.api_request(url, SECRET)
        self.assertIsNone(rotation.NoRedirect().redirect_request(None, None, 302, None, None, "https://example.com"))

    # Xetali giris ve JSON olcusu acarlari capa vermeden redd edilir.
    def test_input_limits(self):
        with self.assertRaises(ValueError):
            rotation.validate_pair("bad\nkey", SECRET)
        fake_stdin = type("Input", (), {"buffer": io.BytesIO(b" " * 8193)})()
        with patch.object(rotation.sys, "stdin", fake_stdin), self.assertRaises(ValueError):
            rotation.read_input()


class RotationTests(unittest.TestCase):
    # Butun xarici emeliyyatlari mock edir; heqiqi SSH/API islemir.
    def setUp(self):
        self.remote_calls = []
        self.api_calls = []
        self.fail_install = False
        self.fail_delete = False
        self.bad_new = False
        self.admin = authority(["writeKeys", "deleteKeys"])

    # Admin ve yeni mehdud acarin saxta icazelerini ayri qaytarir.
    def auth(self, key_id, secret):
        if key_id == ADMIN["key_id"]:
            return self.admin
        return authority(["writeFiles", "deleteFiles"] if self.bad_new else None)

    # Sirrlerin yalniz install stdin-indeki mehdud acardan ibaret oldugunu qeyde alir.
    def remote(self, mode, payload=None):
        self.remote_calls.append((mode, payload))
        if mode == "--inspect":
            return {"status": "inspected", "old_key_id": OLD, "expected_digest": "synthetic-digest", "account_id": "synthetic-account"}
        if self.fail_install:
            raise TimeoutError(SECRET)
        return {"status": "installed", "backup_started": False, "expires_at_utc": "2027-02-28T00:00:00+00:00"}

    # Acar yaradilmasi/legvi cavablarini verir; fayl ve backup emri yoxdur.
    def api(self, url, token, body):
        self.api_calls.append((url, body))
        if url.endswith("b2_create_key"):
            return {"applicationKeyId": NEW, "applicationKey": SECRET}
        if self.fail_delete:
            raise TimeoutError(SECRET)
        return {"applicationKeyId": OLD}

    # Mock-lar altinda axini isledir ve terminal neticesinde sirr olmadigini yoxlayir.
    def run_rotation(self):
        with patch.object(rotation, "authorize", self.auth), patch.object(rotation, "api_request", self.api):
            result = rotation.rotate(ADMIN, self.remote)
        text = json.dumps(result)
        for private in [SECRET, OLD, NEW, ADMIN["key_id"], "synthetic-token", "synthetic-account"]:
            self.assertNotIn(private, text)
        self.assertFalse(result["backup_started"])
        return result

    # Duzgun ardicilliq: inspect, create, verify/install, delete, final verify.
    def test_success(self):
        result = self.run_rotation()
        self.assertEqual(result["status"], "verified")
        self.assertTrue(result["old_key_revoked"])
        body = self.api_calls[0][1]
        self.assertEqual(body["capabilities"], ["writeFiles"])
        self.assertEqual(body["bucketIds"], [rotation.BUCKET_ID])
        self.assertEqual(body["namePrefix"], "ecafe/")
        self.assertEqual(body["validDurationInSeconds"], 7776000)
        self.assertEqual(self.remote_calls[1][1]["key_id"], NEW)
        self.assertNotIn(ADMIN["key_id"], json.dumps(self.remote_calls))
        self.assertEqual(self.api_calls[1][1], {"applicationKeyId": OLD})

    # SSH cavabi itende kohne/yeni acarlari kor-korane silmir.
    def test_install_unknown_preserves_keys(self):
        self.fail_install = True
        result = self.run_rotation()
        self.assertEqual(result["phase"], "installation_result_unknown")
        self.assertEqual(len(self.api_calls), 1)

    # Kohne acar silinmeyibse ugur demir, yeni acar serverde qala bilir.
    def test_revocation_failure_is_not_success(self):
        self.fail_delete = True
        result = self.run_rotation()
        self.assertEqual(result["phase"], "installed_old_revocation_pending")

    # Artiq icazeli yeni acar servere hec gonderilmir ve kohne acar legv edilmir.
    def test_bad_new_key_not_installed(self):
        self.bad_new = True
        result = self.run_rotation()
        self.assertEqual(result["phase"], "created_not_installed")
        self.assertEqual(len(self.remote_calls), 1)
        self.assertEqual(len(self.api_calls), 1)

    # Basqa hesabin admini ile hec bir acar yaradilmadan dayanir.
    def test_wrong_admin_account(self):
        self.admin["accountId"] = "other-account"
        self.assertEqual(self.run_rotation()["phase"], "preflight")
        self.assertEqual(self.api_calls, [])

    # Selahiyyetsiz admin hec bir acar yarada bilmir.
    def test_admin_permissions(self):
        self.admin["apiInfo"]["storageApi"]["allowed"]["capabilities"] = ["writeFiles"]
        self.assertEqual(self.run_rotation()["phase"], "preflight")
        self.assertEqual(self.api_calls, [])


@unittest.skipUnless(os.name == "posix", "Linux file permissions required")
class InstallTests(unittest.TestCase):
    # Canli home yerine avtomatik temizlenen sintetik 0700 qovlugu yaradir.
    def setUp(self):
        self.temporary = tempfile.TemporaryDirectory(prefix="ecafe-rotation-test-")
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name) / "private"
        self.root.mkdir(mode=0o700)
        self.path = self.root / "upload.json"
        self.original = (json.dumps({"bucket": rotation.BUCKET, "prefix": rotation.PREFIX,
            "endpoint": rotation.ENDPOINT, "key_id": OLD, "application_key": SECRET}) + "\n").encode()
        self.path.write_bytes(self.original)
        self.path.chmod(0o600)
        self.payload = {"key_id": NEW, "application_key": SECRET, "account_id": "synthetic-account",
                        "expected_digest": rotation.hashlib.sha256(self.original).hexdigest()}
        self.patcher = patch.object(rotation, "authorize", return_value=authority())
        self.patcher.start()
        self.addCleanup(self.patcher.stop)

    # Atomik evezlemeden sonra hem fayl hem qovluq icazeleri qorunur.
    def test_install(self):
        self.assertEqual(rotation.replace_record(self.root, self.payload)["status"], "installed")
        self.assertEqual(json.loads(self.path.read_text())["key_id"], NEW)
        self.assertEqual(stat.S_IMODE(self.path.stat().st_mode), 0o600)
        self.assertEqual(stat.S_IMODE(self.root.stat().st_mode), 0o700)
        self.assertEqual(list(self.root.glob(".rotation-*")), [])

    # Iki paralel hazirliqdan kohne digest ile gelen ikinci yazini redd edir.
    def test_stale_compare_and_swap(self):
        self.payload["expected_digest"] = "stale"
        with self.assertRaises(ValueError):
            rotation.replace_record(self.root, self.payload)
        self.assertEqual(self.path.read_bytes(), self.original)

    # Symlink vasitesile basqa faylin uzerine yazmaga icaze vermir.
    def test_symlink_file(self):
        self.path.rename(self.root / "other")
        self.path.symlink_to(self.root / "other")
        with self.assertRaises(OSError):
            rotation.replace_record(self.root, self.payload)
        self.assertEqual((self.root / "other").read_bytes(), self.original)

    # Umumi oxuna bilen fayl ve qovlugu ozbasina duzeltmeyib redd edir.
    def test_unsafe_modes(self):
        for target, mode in [(self.path, 0o644), (self.root, 0o755)]:
            with self.subTest(target=target.name):
                original_mode = stat.S_IMODE(target.stat().st_mode)
                target.chmod(mode)
                with self.assertRaises(ValueError):
                    rotation.replace_record(self.root, self.payload)
                target.chmod(original_mode)
        self.assertEqual(self.path.read_bytes(), self.original)

    # API icazesi sehvdirse diskdeki kohne acar ve digest deyismir.
    def test_wrong_authority_preserves_file(self):
        with patch.object(rotation, "authorize", return_value=authority(["writeFiles", "deleteFiles"])):
            with self.assertRaises(ValueError):
                rotation.replace_record(self.root, self.payload)
        self.assertEqual(self.path.read_bytes(), self.original)

    # Rename xetasinda kohne acar saxlanir, muveqqeti fayl temizlenir.
    def test_replace_failure_preserves_file(self):
        with patch.object(rotation.os, "replace", side_effect=OSError(SECRET)):
            with self.assertRaises(OSError):
                rotation.replace_record(self.root, self.payload)
        self.assertEqual(self.path.read_bytes(), self.original)
        self.assertEqual(list(self.root.glob(".rotation-*")), [])


if __name__ == "__main__":
    unittest.main()
