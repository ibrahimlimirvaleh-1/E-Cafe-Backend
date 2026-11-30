"""Synthetic-only B2 policy tests and real pinned-age crypto round trips."""

import base64
from datetime import datetime, timezone
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest
from unittest.mock import patch

import backup_crypto as crypto
import prepare_recovery as recovery
import rotate_upload_key as b2


# Canli B2 hesabi olmayan dar oxuma siyaseti hazirlayir.
def read_authority(capabilities=None):
    return {"accountId": "synthetic-account", "authorizationToken": "synthetic-token",
        "apiInfo": {"storageApi": {"apiUrl": "https://api005.backblazeb2.com", "s3ApiUrl": b2.ENDPOINT,
            "allowed": {"buckets": [{"id": b2.BUCKET_ID, "name": b2.BUCKET}], "namePrefix": b2.PREFIX,
                        "capabilities": capabilities if capabilities is not None else recovery.READ_CAPABILITIES}}},
        "applicationKeyExpirationTimestamp": int((datetime.now(timezone.utc).timestamp() + 90 * 86400) * 1000)}


class RecoveryPolicyTests(unittest.TestCase):
    # Tertibden asili olmadan yalniz iki oxuma icazesini qebul edir.
    def test_read_capabilities_exact(self):
        for caps in [["listFiles", "readFiles"], ["readFiles", "listFiles"]]:
            b2.verify_storage_authority(read_authority(caps), recovery.READ_CAPABILITIES)
        for extra in ["writeFiles", "deleteFiles", "writeKeys", "listBuckets", "writeBucketEncryption"]:
            with self.assertRaises(ValueError):
                b2.verify_storage_authority(read_authority(recovery.READ_CAPABILITIES + [extra]), recovery.READ_CAPABILITIES)
        with self.assertRaises(ValueError):
            b2.verify_storage_authority(read_authority(["readFiles"]), recovery.READ_CAPABILITIES)

    # Upload siyaseti read key ile evez edilmir.
    def test_upload_and_read_not_interchangeable(self):
        with self.assertRaises(ValueError): b2.verify_upload_authority(read_authority())
        with self.assertRaises(ValueError):
            b2.verify_storage_authority(read_authority(["writeFiles"]), recovery.READ_CAPABILITIES)

    # Yeni read key eyni hesab, bucket, prefiks ve 90 gun ile yaranir.
    def test_create_read_key(self):
        admin = read_authority(["writeKeys"])
        created = {"applicationKeyId": "synthetic-read-id", "applicationKey": "synthetic-read-secret-not-real"}
        with patch.object(b2, "authorize", side_effect=[admin, read_authority()]), patch.object(b2, "api_request", return_value=created) as api:
            result = recovery.create_read_key({"key_id": "synthetic-admin-id", "application_key": "synthetic-admin-secret"}, "synthetic-account")
        body = api.call_args.args[2]
        self.assertEqual(body["capabilities"], ["listFiles", "readFiles"])
        self.assertEqual(body["bucketIds"], [b2.BUCKET_ID])
        self.assertEqual(body["namePrefix"], "ecafe/")
        self.assertEqual(body["validDurationInSeconds"], 7776000)
        self.assertEqual(result["key_id"], created["applicationKeyId"])

    # Basqa hesaba aid master ile acar yaratmadan dayanir.
    def test_wrong_admin_rejected_before_create(self):
        with patch.object(b2, "authorize", return_value=read_authority(["writeKeys"])), patch.object(b2, "api_request") as api:
            with self.assertRaises(ValueError): recovery.create_read_key({"key_id": "admin", "application_key": "secret"}, "other-account")
        api.assert_not_called()

    # Plugin/private key metninin servere recipient kimi gonderilmesini redd edir.
    def test_public_input_only(self):
        for value in ["AGE-SECRET-KEY-PQ-1SYNTHETIC", "age-plugin-test", "ssh-ed25519 test", "age1pq1" + "a" * 120 + "\n"]:
            with self.assertRaises(ValueError): crypto.validate_recipient(value)
        with self.assertRaises(ValueError): crypto.configure_server({"recipient": "test", "application_key": "synthetic"})

    # Pinned hash yoxlanmadan archive ve binary isledilmir.
    def test_modified_archive_rejected(self):
        for system in ["windows", "linux"]:
            with self.assertRaises(ValueError): crypto.executable_bytes(b"untrusted", system)

    # Download redirect-i basqa domen, HTTP ve userinfo qebul etmir.
    def test_download_redirect_guard(self):
        for url in ["http://release-assets.githubusercontent.com/x", "https://evil.example/x", "https://user@github.com/x"]:
            with self.assertRaises(ValueError): crypto.ReleaseRedirect().redirect_request(None, None, 302, None, None, url)

    # Qeyri-mueyyen setup neticesinde xeta secret ve traceback vermir.
    def test_failure_receipt_redacted(self):
        with patch.object(recovery, "check_kit", side_effect=ValueError("synthetic-secret-marker")):
            result = recovery.finish_setup(Path("unused"), {})
        self.assertNotIn("synthetic-secret-marker", json.dumps(result))
        self.assertEqual(result["phase"], "local_preflight")
        self.assertFalse(result["backup_started"])

    # Yeni private faylin uzerine ikinci defe yazilmir.
    def test_exclusive_write(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "synthetic.age"
            crypto.write_new(path, b"first")
            with self.assertRaises(FileExistsError): crypto.write_new(path, b"second")
            self.assertEqual(path.read_bytes(), b"first")


class SetupFlowTests(unittest.TestCase):
    # Canli kit yerine saxta protected identity ve mock xarici servisler yaradir.
    def setUp(self):
        self.folder = tempfile.TemporaryDirectory(prefix="ecafe-recovery-flow-test-")
        self.addCleanup(self.folder.cleanup)
        self.root = Path(self.folder.name)
        self.recipient = "age1pq1" + "a" * 120
        (self.root / "recipient.txt").write_text(self.recipient + "\n")
        (self.root / "recovery-identity.age").write_bytes(b"age-encryption.org/v1\n-> scrypt synthetic-test-only\n")
        self.read_key = {"key_id": "synthetic-read-id", "application_key": "synthetic-read-secret",
            "expires_at_utc": "2027-02-28T00:00:00+00:00"}
        self.admin = {"key_id": "synthetic-admin-id", "application_key": "synthetic-admin-secret"}
        self.public_calls = []

    # Test double public konfiqurasiya addiminda hec bir secret gonderilmediyini saxlayir.
    def public_setup(self, recipient):
        self.public_calls.append(recipient)
        return b"test-cipher:" + base64.b64encode(crypto.PROBE)

    # Kripto alqoritmini burada yox, integration testde yoxlayir; bu test yalniz axin/sirr serhedidir.
    def run_flow(self, public_setup=None):
        with patch.object(crypto, "ensure_tools", return_value=("unused-age", "unused-keygen")), \
             patch.object(crypto, "encrypt_bytes", side_effect=lambda age, recipient, raw: b"test-cipher:" + base64.b64encode(raw)), \
             patch.object(crypto, "decrypt_local", side_effect=lambda age, identity, raw: base64.b64decode(raw[len(b"test-cipher:"):])), \
             patch.object(recovery, "create_read_key", return_value=self.read_key), \
             patch.object(b2, "authorize", return_value=read_authority()):
            result = recovery.finish_setup(self.root, self.admin,
                remote_inspect=lambda mode: {"status": "inspected", "account_id": "synthetic-account"},
                public_setup=public_setup or self.public_setup)
        self.assertFalse(result["backup_started"])
        for secret in [*self.admin.values(), "synthetic-read-secret", "synthetic-read-id"]:
            self.assertNotIn(secret, json.dumps(result))
        return result

    # Master saxlanmir, read key sifreli artefaktdadir ve servere yalniz public acar gedir.
    def test_complete_flow(self):
        result = self.run_flow()
        self.assertEqual(result["status"], "verified")
        self.assertEqual(self.public_calls, [self.recipient])
        self.assertFalse(result["private_identity_on_server"])
        self.assertFalse(result["read_key_on_server"])
        ciphertext = (self.root / "b2-read-credentials.age").read_bytes()
        self.assertNotIn(b"synthetic-read-secret", ciphertext)
        self.assertNotIn(b"synthetic-admin-secret", ciphertext)
        self.assertTrue((self.root / "ready.json").is_file())

    # Server qurulmasi alinmasa encrypted read key saxlanir, saxta ready receipt yaranmir.
    def test_public_failure_keeps_recovery_artifact(self):
        with patch.object(self, "public_setup", side_effect=TimeoutError("synthetic-secret")):
            result = self.run_flow()
        self.assertEqual(result["phase"], "public_server_configuration")
        self.assertTrue((self.root / "b2-read-credentials.age").exists())
        self.assertFalse((self.root / "ready.json").exists())

    # Movcud kitin tekrar isledilmesi yeni B2 acari yaratmadan dayanir.
    def test_existing_kit_not_recreated(self):
        (self.root / "b2-read-credentials.age").write_bytes(b"existing")
        with patch.object(recovery, "create_read_key") as create:
            self.assertEqual(self.run_flow()["phase"], "local_preflight")
        create.assert_not_called()


class AgeIntegrationTests(unittest.TestCase):
    # Yalniz pinned lokal alata istinad edir; test ozunden internet sorgusu etmir.
    @classmethod
    def setUpClass(cls):
        root = Path(os.environ.get("ECAFE_TEST_AGE_TOOLS", str(Path(__file__).parent / ".tools")))
        if not root.exists(): raise unittest.SkipTest("Provision pinned age test tools explicitly first")
        cls.age, cls.keygen = crypto.ensure_tools(root)
        cls.secret, cls.recipient = crypto.generate_identity(cls.keygen)

    # Test ucun yaranmis private acar hec bir loga cixmir ve class-dan sonra saxlanmir.
    @classmethod
    def tearDownClass(cls):
        cls.secret = None

    # Ciphertext-i secret stdin ile acir; secret key fayli ve ya arqumenti yaranmir.
    def decrypt(self, ciphertext, secret=None):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "synthetic.age"
            path.write_bytes(ciphertext)
            return crypto.run_tool(self.age, ["--decrypt", "--identity", "-", str(path)], secret or self.secret)

    # Yeni PQ acari ile byte-byte geri acilma eynidir.
    def test_roundtrip(self):
        encrypted = crypto.encrypt_bytes(self.age, self.recipient, crypto.PROBE)
        self.assertNotIn(crypto.PROBE, encrypted)
        self.assertEqual(self.decrypt(encrypted), crypto.PROBE)

    # Eyni melumatin iki sifrelenmesi eyni ciphertext yaratmir.
    def test_randomized_ciphertext(self):
        self.assertNotEqual(crypto.encrypt_bytes(self.age, self.recipient, crypto.PROBE), crypto.encrypt_bytes(self.age, self.recipient, crypto.PROBE))

    # Deyisdirilmis ve kesilmis ciphertext hec vaxt ugurlu acilma vermir.
    def test_tamper_and_truncation(self):
        encrypted = crypto.encrypt_bytes(self.age, self.recipient, crypto.PROBE)
        for broken in [encrypted[:-1], encrypted[:-1] + bytes([encrypted[-1] ^ 1])]:
            with self.assertRaises(ValueError): self.decrypt(broken)

    # Basqa gizli acar bu backup-i aca bilmir.
    def test_wrong_identity(self):
        other, _ = crypto.generate_identity(self.keygen)
        with self.assertRaises(ValueError): self.decrypt(crypto.encrypt_bytes(self.age, self.recipient, crypto.PROBE), other)

    # Public recipient tekbasina decryption ucun istifade edile bilmir.
    def test_public_key_cannot_decrypt(self):
        with self.assertRaises(ValueError): self.decrypt(crypto.encrypt_bytes(self.age, self.recipient, crypto.PROBE), (self.recipient + "\n").encode())

    # Axinla sifreleme meqsedli fayli deyismir ve movcud cixisi ezmir.
    def test_stream_file(self):
        with tempfile.TemporaryDirectory(prefix="ecafe-age-test-") as folder:
            root = Path(folder)
            source, output = root / "synthetic", root / "synthetic.age"
            source.write_bytes(crypto.PROBE * 10000)
            crypto.encrypt_file(self.age, self.recipient, source, output)
            self.assertEqual(self.decrypt(output.read_bytes()), source.read_bytes())
            original = output.read_bytes()
            with self.assertRaises(ValueError): crypto.encrypt_file(self.age, self.recipient, source, output)
            self.assertEqual(output.read_bytes(), original)
            self.assertEqual(list(root.glob(".encrypt-*")), [])

    # Alat xetasinda yariq ciphertext hazir backup kimi yayilmir.
    def test_failed_stream_not_published(self):
        with tempfile.TemporaryDirectory(prefix="ecafe-age-test-") as folder:
            root = Path(folder)
            source, output = root / "synthetic", root / "synthetic.age"
            source.write_bytes(crypto.PROBE)
            with patch.object(crypto.subprocess, "run", return_value=subprocess.CompletedProcess([], 1)):
                with self.assertRaises(ValueError): crypto.encrypt_file(self.age, self.recipient, source, output)
            self.assertFalse(output.exists())
            self.assertEqual(list(root.glob(".encrypt-*")), [])

    # Server konfiqurasiyasinda public acar olur, sintetik ciphertext lokal identity ile acilir.
    def test_public_server_setup(self):
        with tempfile.TemporaryDirectory(prefix="ecafe-public-config-test-") as directory:
            home = Path(directory)
            root = home / ".config" / "ecafe-backup"
            root.mkdir(parents=True, mode=0o700)
            with patch.object(crypto.Path, "home", return_value=home), patch.object(crypto, "ensure_tools", return_value=(self.age, self.keygen)):
                result = crypto.configure_server({"recipient": self.recipient})
                before = (root / "encryption.json").read_bytes()
                with self.assertRaises(ValueError): crypto.configure_server({"recipient": self.recipient})
            self.assertFalse(result["backup_started"])
            self.assertEqual(self.decrypt(base64.b64decode(result["probe"])), crypto.PROBE)
            self.assertEqual((root / "encryption.json").read_bytes(), before)
            self.assertNotIn(b"AGE-SECRET-KEY", before)
            self.assertEqual(set(json.loads(before)), {"version", "tool", "tool_version", "recipient", "recipient_sha256"})
            if os.name == "posix": self.assertEqual((root / "encryption.json").stat().st_mode & 0o777, 0o600)


if __name__ == "__main__":
    unittest.main()
