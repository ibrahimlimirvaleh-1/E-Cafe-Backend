"""Calendar expiry and B2 policy tests with synthetic metadata and mocked network."""

from datetime import datetime, timedelta, timezone
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import backup_retention as monthly
import retention_policy as policy

UTC = timezone.utc
NOW = datetime(2027, 1, 31, 12, tzinfo=UTC)


# Sintetik immutable version metadatasi yaradir; hec bir obyekt veya secret oxunmur.
def item(uploaded, file_id="synthetic-id"):
    run = uploaded.strftime("%Y%m%dT%H%M%SZ") + "-12345678"
    period = uploaded.astimezone(monthly.BAKU).strftime("%Y-%m")
    return {"fileName": "ecafe/monthly/" + period + "/" + run + "/backup.tar.gz.age", "fileId": file_id,
        "action": "upload", "uploadTimestamp": int(uploaded.timestamp() * 1000),
        "contentLength": 20, "contentSha1": "a" * 40, "fileInfo": {"sha256": "b" * 64}}


class CalendarTests(unittest.TestCase):
    # Qisa/uzun aylar, leap il ve eyni gunun deqiq saniye serhedi yoxlanir.
    def test_exact_six_calendar_months(self):
        self.assertEqual(monthly.expires_at(datetime(2026, 8, 31, 12, tzinfo=UTC)), datetime(2027, 2, 28, 12, tzinfo=UTC))
        self.assertEqual(monthly.expires_at(datetime(2027, 8, 31, 12, tzinfo=UTC)), datetime(2028, 2, 29, 12, tzinfo=UTC))
        self.assertEqual(monthly.expires_at(datetime(2026, 12, 1, 0, 15, tzinfo=UTC)), datetime(2027, 6, 1, 0, 15, tzinfo=UTC))
        # UTC 30 noyabr, Baki 1 dekabr: teqvim hesabi Baki tarixinden baslayir.
        self.assertEqual(monthly.expires_at(datetime(2026, 11, 30, 22, tzinfo=UTC)), datetime(2027, 5, 31, 22, tzinfo=UTC))

    # Expiry-den bir millisaniye evvel saxlanir, tam o anda eligible olur; yeni checkpoint qorunur.
    def test_boundary_and_freshness(self):
        old = item(datetime(2026, 7, 31, 12, tzinfo=UTC), "old")
        fresh = item(NOW - timedelta(days=1), "fresh")
        self.assertEqual(monthly.deletion_plan([old, fresh], NOW - timedelta(milliseconds=1)), [])
        self.assertEqual(monthly.deletion_plan([old, fresh], NOW), [old])
        with self.assertRaises(ValueError): monthly.deletion_plan([old], NOW)

    # Manual/daily ve gozlenilmez adlarla delete plan hec yaranmir.
    def test_manual_daily_and_malformed_never_deleted(self):
        for name in ("ecafe/manual/backup.tar.gz.age", "ecafe/daily/backup.tar.gz.age", "ecafe/monthly/../manual/backup", "ecafe/monthly/unknown"):
            wrong = item(NOW); wrong["fileName"] = name
            with self.subTest(name=name), self.assertRaises(ValueError): monthly.deletion_plan([wrong], NOW)

    # Yanlis hash, future time ve 12-den artiq versiya silinmesi fail-closed olur.
    def test_metadata_and_delete_budget(self):
        wrong = item(NOW); wrong["fileInfo"]["sha256"] = "not-a-hash"
        with self.assertRaises(ValueError): monthly.deletion_plan([wrong], NOW)
        with self.assertRaises(ValueError): monthly.deletion_plan([item(NOW + timedelta(days=1))], NOW)
        old = [item(datetime(2026, 7, 1, tzinfo=UTC), "old-" + str(i)) for i in range(13)]
        with self.assertRaises(ValueError): monthly.deletion_plan([*old, item(NOW, "fresh")], NOW)


class PromotionTests(unittest.TestCase):
    # Ayliq yukleme yalniz gunluk receipt-i tesdiqli eyni ciphertext-i goturur; manual fayla toxunmur.
    def test_promotion_is_same_ciphertext_and_idempotent(self):
        import daily_backup as daily
        import one_time_backup as backup
        with tempfile.TemporaryDirectory(prefix="ecafe-monthly-test-") as folder:
            root = Path(folder)
            run = "20261130T220000Z-12345678"
            source = root / "runs" / run; source.mkdir(parents=True)
            if os.name == "posix":
                for directory in (root, source.parent, source): directory.chmod(0o700)
            cipher = source / "backup.tar.gz.age"; cipher.write_bytes(b"synthetic-ciphertext")
            receipt = {"status": "uploaded_readback_pending", "bucket": monthly.b2.BUCKET, "run_id": run,
                "scheduled": True, "plaintext_staging_removed": True, "started_at_utc": "2026-11-30T22:00:00+00:00",
                "finished_at_utc": "2026-11-30T22:01:00+00:00", "ciphertext_bytes": cipher.stat().st_size,
                "sha256": backup.digest(cipher), "object_name": "ecafe/daily/" + run + "/backup.tar.gz.age"}
            daily.crypto.write_new(source / "receipt.json", json.dumps(receipt).encode())
            target = "ecafe/monthly/2026-12/" + run + "/backup.tar.gz.age"
            upload = {"bucket": monthly.b2.BUCKET, "object_name": target, "sha256": receipt["sha256"], "ciphertext_bytes": receipt["ciphertext_bytes"]}
            with patch.object(monthly.b2, "read_private_record", return_value=({"key_id": "synthetic", "application_key": "synthetic"}, "hash")), patch.object(monthly.b2, "authorize", return_value={}), patch.object(monthly.b2, "verify_upload_authority"), patch.object(backup, "upload_ciphertext", return_value=upload) as send:
                first = monthly.promote_monthly(root, receipt)
                again = monthly.promote_monthly(root, receipt)
            self.assertEqual(first, again); send.assert_called_once()
            self.assertEqual(send.call_args.args[0], cipher)
            self.assertEqual(send.call_args.args[1], target)
            self.assertTrue(cipher.exists())
            receipt["scheduled"] = False
            with self.assertRaises(ValueError): monthly.promote_monthly(root, receipt)


class ScopeTests(unittest.TestCase):
    # Dar server hesabini sintetik auth cavabi ile modeller, heqiqi B2 autentifikasiya yoxdur.
    def auth(self):
        return {"accountId": "synthetic-account", "authorizationToken": "synthetic-token",
            "applicationKeyExpirationTimestamp": int((NOW + timedelta(days=80)).timestamp() * 1000),
            "apiInfo": {"storageApi": {"apiUrl": "https://api005.backblazeb2.com", "s3ApiUrl": monthly.b2.ENDPOINT,
                "allowed": {"buckets": [{"id": monthly.b2.BUCKET_ID, "name": monthly.b2.BUCKET}],
                    "namePrefix": monthly.MONTHLY_PREFIX, "capabilities": sorted(monthly.CAPABILITIES)}}}}

    # Root prefix/delete admin artigi ve bitmis acar hec vaxt delete icrasi ala bilmir.
    def test_exact_account_scope(self):
        auth = self.auth(); monthly.verify_authority(auth, NOW)
        for key, value in (("namePrefix", "ecafe/"), ("capabilities", ["listFiles", "deleteFiles", "writeFiles"]), ("buckets", [])):
            auth = self.auth(); auth["apiInfo"]["storageApi"]["allowed"][key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): monthly.verify_authority(auth, NOW)
        auth = self.auth(); auth["applicationKeyExpirationTimestamp"] = int(NOW.timestamp() * 1000)
        with self.assertRaises(ValueError): monthly.verify_authority(auth, NOW)

    # Pagination eyni cursor-a donerse ve ya manual prefixe cixarsa dayanir.
    def test_listing_cursor_guard(self):
        with patch.object(monthly.b2, "api_request", return_value={"files": [], "nextFileName": "ecafe/manual/x", "nextFileId": "id"}):
            with self.assertRaises(ValueError): monthly.list_versions(self.auth())

    # API delete ancaq planin exact monthly fileName+immutable ID-sini alir; dry-run API-ni cagirmir.
    def test_delete_exact_version_and_dry_run(self):
        old = item(datetime(2026, 7, 31, 12, tzinfo=UTC), "old"); fresh = item(NOW, "fresh")
        from pathlib import Path
        with patch("daily_backup.private_json", return_value={"key_id": "synthetic", "application_key": "synthetic"}), patch.object(monthly.b2, "authorize", return_value=self.auth()), patch.object(monthly, "list_versions", return_value=[old, fresh]), patch.object(monthly.b2, "api_request") as api:
            result = monthly.collect_expired(Path("unused"), NOW, apply=False)
            self.assertEqual(result["expired_monthly_objects"], 1); api.assert_not_called()
        with patch("daily_backup.private_json", return_value={"key_id": "synthetic", "application_key": "synthetic"}), patch.object(monthly.b2, "authorize", return_value=self.auth()), patch.object(monthly, "list_versions", side_effect=[[old, fresh], [fresh]]), patch.object(monthly.b2, "api_request", return_value={"fileName": old["fileName"], "fileId": "old"}) as api:
            result = monthly.collect_expired(Path("unused"), NOW, apply=True)
            self.assertEqual(result["deleted"], 1)
            self.assertEqual(api.call_args.args[2], {"fileName": old["fileName"], "fileId": "old"})
            self.assertTrue(api.call_args.args[0].endswith("b2_delete_file_version"))


class LifecycleTests(unittest.TestCase):
    # Plan-only admin ile de hec bir qayda/acar yaratmir; sirr remote RPC-ye daxil edilmir.
    def test_plan_only_does_not_mutate(self):
        auth = ScopeTests().auth()
        auth["apiInfo"]["storageApi"]["allowed"]["capabilities"] = ["listBuckets", "writeBuckets", "listFiles", "writeKeys"]
        calls = []
        def remote(operation, **kwargs):
            calls.append((operation, kwargs)); return {"account_id": auth["accountId"]}
        with patch.object(policy.b2, "authorize", return_value=auth), patch.object(policy, "get_bucket", return_value={"lifecycleRules": []}), patch.object(policy.b2, "api_request") as api:
            result = policy.configure({"key_id": "synthetic-admin", "application_key": "synthetic-admin-secret"}, apply=False, remote=remote)
        self.assertEqual(result["status"], "plan_only"); api.assert_not_called()
        self.assertEqual(calls, [("retention-account", {})])
        self.assertNotIn("synthetic-admin-secret", json.dumps(result))

    # Daily qaydasi 29 gun gorunur + 1 gun hidden/readable = minimum 30 gun saxlanma verir.
    def test_daily_rule_and_other_prefix_preservation(self):
        other = {"fileNamePrefix": "unrelated/", "daysFromHidingToDeleting": 7}
        rules = policy.rules_plan([other])
        self.assertEqual(rules[0], other)
        rule = rules[1]
        self.assertEqual(rule["fileNamePrefix"], "ecafe/daily/")
        self.assertEqual(rule["daysFromUploadingToHiding"] + rule["daysFromHidingToDeleting"], 30)
        self.assertEqual(policy.rules_plan(rules), rules)

    # Bos, manual/monthly ve ust-uste dusen qaydalar sessiz deyisdirilmir.
    def test_overlapping_or_protected_rules_rejected(self):
        for prefix in ("", "ecafe/", "ecafe/manual/", "ecafe/monthly/", "ecafe/daily/sub/"):
            with self.subTest(prefix=prefix), self.assertRaises(ValueError): policy.rules_plan([{"fileNamePrefix": prefix}])

    # Revision ve lifecycle xaricinde bucket yazma sahesi yoxdur, manual inventory eynidir.
    def test_policy_revision_and_manual_invariance(self):
        auth = ScopeTests().auth()
        before = {"bucketId": monthly.b2.BUCKET_ID, "bucketName": monthly.b2.BUCKET,
            "bucketType": "allPrivate", "revision": 4, "lifecycleRules": [], "bucketInfo": {"keep": "value"}}
        after = {**before, "revision": 5, "lifecycleRules": policy.rules_plan([])}
        with patch.object(policy, "manual_fingerprint", return_value=(1, "synthetic-hash")), patch.object(policy, "get_bucket", return_value=after), patch.object(policy.b2, "api_request") as api:
            result = policy.apply_rules(auth, before)
        body = api.call_args.args[2]
        self.assertEqual(body["ifRevisionIs"], 4)
        self.assertEqual(set(body), {"accountId", "bucketId", "ifRevisionIs", "lifecycleRules"})
        self.assertEqual(result["manual_versions_unchanged"], 1)


if __name__ == "__main__": unittest.main()
