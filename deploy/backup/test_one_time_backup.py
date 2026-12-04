"""One-time backup guards tested without production writes or B2 uploads."""

import io
import json
from pathlib import Path
import tarfile
import tempfile
import types
import ssl
import urllib.error
import unittest
from unittest.mock import MagicMock, patch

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
                headers = {}
                raw = types.SimpleNamespace(read=lambda limit, **kw: json.dumps(result).encode())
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


class UploadRetryTests(unittest.TestCase):
    # Lokal saxta ciphertext ve requests modulu ile hec bir B2/socket cagrisi olmur.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-upload-test-")
        self.addCleanup(self.temp.cleanup)
        self.path = Path(self.temp.name) / "synthetic.age"
        self.cipher = b"synthetic encrypted archive"
        self.path.write_bytes(self.cipher)
        self.name = "ecafe/daily/synthetic/backup.tar.gz.age"
        self.secret = "SYNTHETIC-PRIVATE-KEY-TOKEN-URL"
        self.auth = {"apiInfo": {"storageApi": {"apiUrl": "https://api005.backblazeb2.com"}}, "authorizationToken": self.secret}
        self.target = {"bucketId": backup.b2.BUCKET_ID, "uploadUrl": "https://pod-050.backblaze.com/b2api/v4/b2_upload_file/a",
                       "authorizationToken": self.secret}
        self.valid = {"bucketId": backup.b2.BUCKET_ID, "fileName": self.name, "contentLength": len(self.cipher),
                      "contentSha1": backup.digest(self.path, "sha1"), "fileId": "synthetic-id"}
        self.session = MagicMock()
        self.session.__enter__.return_value = self.session
        # Yalniz requests-in istisna iyerarxiyasini modeller; kitabxana/network teleb etmir.
        request_error = type("RequestException", (Exception,), {})
        exceptions = types.SimpleNamespace(RequestException=request_error,
            SSLError=type("SSLError", (request_error,), {}), ConnectTimeout=type("ConnectTimeout", (request_error,), {}),
            ReadTimeout=type("ReadTimeout", (request_error,), {}), ConnectionError=type("ConnectionError", (request_error,), {}))
        self.requests = types.SimpleNamespace(Session=MagicMock(return_value=self.session), exceptions=exceptions)
        for mocked in (patch.dict("sys.modules", {"requests": self.requests}),
                       patch.object(backup.b2, "api_request", return_value=self.target),
                       patch.object(backup.time, "sleep"), patch("socket.create_connection", side_effect=AssertionError("network forbidden"))):
            started = mocked.start(); self.addCleanup(mocked.stop)
        stdout = patch("sys.stdout", new_callable=io.StringIO)
        self.stdout = stdout.start(); self.addCleanup(stdout.stop)

    # HTTP cavabi memory stream-dir; limitli oxunma ve cavabin baglanmasi yoxlana bilir.
    def response(self, status=200, payload=None, headers=None, raw=None):
        response = MagicMock()
        response.__enter__.return_value = response
        response.status_code = status
        response.headers = headers or {}
        response.raw.read.return_value = raw if raw is not None else json.dumps(self.valid if payload is None else payload).encode()
        return response

    # Butun testler eyni public upload girisini istifade edir, backup.execute hec cagirilmir.
    def upload(self):
        return backup.upload_ciphertext(self.path, self.name, self.auth)

    # 503-den sonra yeni URL/token alinir, stream sifirdan acilir; backup ve hash/ad eyni qalir.
    def test_transient_failure_then_success_reopens_same_ciphertext(self):
        responses = [self.response(503, {"code": "service_unavailable", "message": self.secret}), self.response()]
        bodies = []
        # Hec bir gonderis yoxdur; headerler ve saxta source lokal oxunur.
        def post(url, data, headers, **kwargs):
            bodies.append(data.read())
            self.assertEqual(headers["X-Bz-Content-Sha1"], self.valid["contentSha1"])
            self.assertFalse(kwargs["allow_redirects"])
            self.assertTrue(kwargs["stream"])
            self.assertLessEqual(kwargs["timeout"][1], 300)
            return responses[len(bodies) - 1]
        self.session.post.side_effect = post
        receipt = self.upload()
        self.assertEqual(receipt["upload_attempts"], 2)
        self.assertEqual(bodies, [self.cipher, self.cipher])
        self.assertEqual(backup.b2.api_request.call_count, 2)
        backup.time.sleep.assert_called_once_with(2)
        self.assertFalse(self.session.trust_env)
        self.assertEqual(self.path.read_bytes(), self.cipher)
        self.assertNotIn(self.secret, json.dumps(receipt) + self.stdout.getvalue())

    # Muveqqeti HTTP xetalari hec vaxt uc cehdden artiq gonderilmir; raw mesaj loga dusmur.
    def test_transient_statuses_stop_after_three(self):
        for status in (408, 429, 500, 502, 503, 504):
            with self.subTest(status=status):
                self.session.post.reset_mock(); backup.time.sleep.reset_mock(); backup.b2.api_request.reset_mock()
                response = self.response(status, {"code": "service_unavailable", "message": self.secret})
                self.session.post.return_value = response
                with self.assertRaises(backup.BackupFailure) as raised: self.upload()
                details = backup.failure_details(raised.exception)
                self.assertEqual(details["attempt"], 3)
                self.assertEqual(details["http_status"], status)
                self.assertEqual(self.session.post.call_count, 3)
                self.assertEqual([call.args[0] for call in backup.time.sleep.call_args_list], [2, 4])
                response.raw.read.assert_called_with(65537, decode_content=True)
                self.assertNotIn(self.secret, json.dumps(details) + str(raised.exception) + self.stdout.getvalue())

    # Limit/icaze/redirect/certificate ve unknown receipt yeniden yuklenmir.
    def test_permanent_http_failures_not_retried(self):
        for status, code in ((400, "bad_request"), (401, "unauthorized"), (403, "cap_exceeded"),
                             (403, "storage_cap_exceeded"), (403, "transaction_cap_exceeded"), (302, "unknown"),
                             (503, "cap_exceeded")):
            with self.subTest(status=status, code=code):
                self.session.post.reset_mock(); backup.time.sleep.reset_mock()
                self.session.post.return_value = self.response(status, {"code": code, "message": self.secret})
                with self.assertRaises(backup.BackupFailure) as raised: self.upload()
                self.assertFalse(backup.failure_details(raised.exception)["retryable"])
                self.session.post.assert_called_once(); backup.time.sleep.assert_not_called()

    # B2-nin Retry-After muddeti gozlenir; boyuk/yanlis header erkenden retry yaratmir.
    def test_retry_after_is_bounded_and_respected(self):
        self.session.post.side_effect = [self.response(429, {}, {"Retry-After": "7"}), self.response()]
        self.assertEqual(self.upload()["upload_attempts"], 2)
        backup.time.sleep.assert_called_once_with(7)
        self.session.post.side_effect = None
        for value in ("61", "9999999999", self.secret, "-1", "Thu, 01 Jan 2099 00:00:00 GMT"):
            with self.subTest(value=value):
                self.session.post.reset_mock(); backup.time.sleep.reset_mock()
                self.session.post.return_value = self.response(429, {}, {"Retry-After": value})
                with self.assertRaises(backup.BackupFailure): self.upload()
                self.session.post.assert_called_once(); backup.time.sleep.assert_not_called()

    # ConnectTimeout upload baslamazdan evveldir; read timeout/reset neticesi ise bilinmir ve tekrarlanmir.
    def test_connection_and_ambiguous_failures(self):
        self.session.post.side_effect = [self.requests.exceptions.ConnectTimeout(self.secret), self.response()]
        self.assertEqual(self.upload()["upload_attempts"], 2)
        for kind in (self.requests.exceptions.ReadTimeout, self.requests.exceptions.ConnectionError, self.requests.exceptions.SSLError):
            with self.subTest(kind=kind.__name__):
                self.session.post.reset_mock(); backup.time.sleep.reset_mock()
                self.session.post.side_effect = kind(self.secret)
                with self.assertRaises(backup.BackupFailure) as raised: self.upload()
                details = backup.failure_details(raised.exception)
                self.assertFalse(details["retryable"])
                self.assertEqual(details["outcome_unknown"], kind != self.requests.exceptions.SSLError)
                self.assertNotIn(self.secret, json.dumps(details) + str(raised.exception))
                self.session.post.assert_called_once(); backup.time.sleep.assert_not_called()

    # Upload URL API-si 503/timeout-dan berpa olur; data yalniz URL tesdiqinden sonra istifade olunur.
    def test_get_url_failures_are_sanitized_and_bounded(self):
        error = urllib.error.HTTPError("https://secret.invalid/" + self.secret, 503, self.secret, {},
                                       io.BytesIO(json.dumps({"code": "service_unavailable", "message": self.secret}).encode()))
        backup.b2.api_request.side_effect = [error, self.target]
        self.session.post.return_value = self.response()
        self.assertEqual(self.upload()["upload_attempts"], 2)
        self.session.post.assert_called_once()
        self.session.post.reset_mock(); backup.time.sleep.reset_mock()
        backup.b2.api_request.side_effect = urllib.error.URLError(self.secret)
        with self.assertRaises(backup.BackupFailure) as raised: self.upload()
        details = backup.failure_details(raised.exception)
        self.assertEqual(details["phase"], "get_upload_url")
        self.assertEqual(details["attempt"], 3)
        self.assertNotIn(self.secret, json.dumps(details) + str(raised.exception))
        self.session.post.assert_not_called()

    # Bitmis upload tokeni yeni target ile yenilenir; account icazesi avtomatik genislenmir.
    def test_expired_upload_token_gets_fresh_target(self):
        self.session.post.side_effect = [self.response(401, {"code": "expired_auth_token"}), self.response()]
        backup.b2.api_request.side_effect = [self.target, {**self.target, "authorizationToken": "synthetic-new-token"}]
        self.assertEqual(self.upload()["upload_attempts"], 2)
        self.assertEqual(self.session.post.call_args_list[1].kwargs["headers"]["Authorization"], "synthetic-new-token")
        self.assertEqual(backup.b2.api_request.call_count, 2)

    # Saxta host/bucket, parse xetasi, boyuk cavab ve receipt/hash xetasi success yaratmir.
    def test_destination_and_receipt_guards(self):
        for target in ({**self.target, "bucketId": "other"}, {**self.target, "uploadUrl": "https://evil.invalid/" + self.secret}):
            backup.b2.api_request.return_value = target
            with self.assertRaises(backup.BackupFailure): self.upload()
            self.session.post.assert_not_called()
        backup.b2.api_request.return_value = self.target
        for response in (self.response(raw=b"invalid " + self.secret.encode()), self.response(raw=b"x" * 65537),
                         self.response(payload=[]), self.response(payload={**self.valid, "contentSha1": "wrong"}),
                         self.response(payload={**self.valid, "fileId": None})):
            self.session.post.reset_mock(); backup.time.sleep.reset_mock()
            self.session.post.return_value = response
            with self.assertRaises(backup.BackupFailure) as raised: self.upload()
            self.assertTrue(backup.failure_details(raised.exception)["outcome_unknown"])
            self.session.post.assert_called_once(); backup.time.sleep.assert_not_called()
            self.assertEqual(self.path.read_bytes(), self.cipher)

    # Vaxt budcesi bitdikde yeni cehd yoxdur, butun backup tekrar baslamir.
    def test_retry_budget_stops_before_next_attempt(self):
        self.session.post.return_value = self.response(503, {})
        with patch.object(backup.time, "monotonic", side_effect=[0, 0, backup.UPLOAD_BUDGET_SECONDS]):
            with self.assertRaises(backup.BackupFailure): self.upload()
        self.session.post.assert_called_once(); backup.time.sleep.assert_not_called()

    # Butun job ucun movcud SIGALRM limiti hec vaxt adi network timeout kimi retry olunmur.
    def test_whole_job_timeout_is_not_retried(self):
        backup.b2.api_request.side_effect = TimeoutError("backup_time_limit")
        with self.assertRaisesRegex(TimeoutError, "backup_time_limit"): self.upload()
        self.session.post.assert_not_called(); backup.time.sleep.assert_not_called()
        backup.b2.api_request.side_effect = None
        self.session.post.side_effect = TimeoutError("backup_time_limit")
        with self.assertRaisesRegex(TimeoutError, "backup_time_limit"): self.upload()
        self.session.post.assert_called_once(); backup.time.sleep.assert_not_called()

    # Upload unvaninin alinmasinda TLS ve icaze xetasi data gondermeden dayanir.
    def test_get_url_tls_and_cap_failures_do_not_upload(self):
        failures = [urllib.error.URLError(ssl.SSLError(self.secret)),
                    urllib.error.HTTPError("https://secret.invalid/" + self.secret, 403, self.secret, {},
                                          io.BytesIO(json.dumps({"code": "cap_exceeded", "message": self.secret}).encode()))]
        for error in failures:
            backup.b2.api_request.reset_mock(); backup.time.sleep.reset_mock()
            backup.b2.api_request.side_effect = error
            with self.assertRaises(backup.BackupFailure) as raised: self.upload()
            self.assertFalse(backup.failure_details(raised.exception)["retryable"])
            self.assertNotIn(self.secret, json.dumps(backup.failure_details(raised.exception)))
            backup.b2.api_request.assert_called_once()
            self.session.post.assert_not_called(); backup.time.sleep.assert_not_called()

    # Exception metni, URL, body, unknown/list kodlari sanitizer-den hec vaxt kecmir.
    def test_failure_allowlist_and_phase_wrapper(self):
        details = backup.failure_details(RuntimeError(self.secret))
        self.assertEqual(details["code"], "backup_failed")
        unsafe = {"code": [], "phase": self.secret, "b2_code": {}, "attempt": True, "http_status": self.secret,
                  "message": self.secret, "url": self.secret, "Authorization": self.secret}
        self.assertNotIn(self.secret, json.dumps(backup.sanitize_failure(unsafe)))
        # Sifreleme merhelesi mock edilir; Docker/SSH/acarlara giris yoxdur.
        def fail(kind, progress):
            progress("encrypting")
            raise RuntimeError(self.secret)
        with patch.object(backup, "_execute", side_effect=fail), self.assertRaises(backup.BackupFailure) as raised:
            backup.execute()
        self.assertEqual(backup.failure_details(raised.exception)["phase"], "encrypting")
        self.assertNotIn(self.secret, str(raised.exception) + self.stdout.getvalue())


if __name__ == "__main__":
    unittest.main()
