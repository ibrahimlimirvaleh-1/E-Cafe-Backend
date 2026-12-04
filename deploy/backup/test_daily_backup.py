"""Synthetic scheduler/SMTP/filesystem tests; no real SMTP, Docker, B2 or backups."""

from datetime import datetime, timedelta, timezone
import hashlib
import json
import os
from pathlib import Path
import tempfile
import types
import unittest
from unittest.mock import MagicMock, patch

import daily_backup as daily
import install_daily_schedule as installer

UTC = timezone.utc
NOW = datetime(2026, 12, 1, 1, 0, tzinfo=UTC)


class ScheduleTests(unittest.TestCase):
    # Her test oz sintetik 0700 qovlugundan istifade edir; live root hec oxunmur.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-daily-test-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        if os.name == "posix": self.root.chmod(0o700)
        self.config = {"enabled_at": (NOW - timedelta(days=1)).isoformat(), "recipient": "owner@example.com",
            "smtp": {"host": "smtp.example.com", "port": 587, "username": "synthetic-user",
                     "password": "synthetic-private-password", "from": "backup@example.com", "tls": "StartTls"}}
        clean = patch.object(daily.retention, "collect_expired", return_value={"status": "applied", "deleted": 0, "key_expiring": False})
        clean.start(); self.addCleanup(clean.stop)
        promote = patch.object(daily.retention, "promote_monthly", side_effect=lambda root, receipt: {"source_run": receipt["run_id"]})
        promote.start(); self.addCleanup(promote.stop)

    # UTC ve Baki eyni due slot-a cevrilir; gunden evvelki slot da yoxlanir.
    def test_due_slot_boundary_and_timezone(self):
        before = datetime(2026, 12, 1, 0, 14, tzinfo=UTC)
        after = before + timedelta(minutes=1)
        self.assertEqual(daily.due_slot(before).date().isoformat(), "2026-11-30")
        self.assertEqual(daily.due_slot(after), after)
        self.assertEqual(daily.due_slot(after.astimezone(timezone(timedelta(hours=4)))), after)

    # Alert gonderilmesi real sender mock-u ile, her saat bir cehd ve bir ugurlu mesajla mehdudlasir.
    def test_alert_dedupe_retry_and_no_secret(self):
        state = {}; sender = MagicMock(side_effect=RuntimeError("synthetic-private-password"))
        self.assertFalse(daily.notify(self.config, state, "backup_failed", "slot", NOW, sender))
        daily.notify(self.config, state, "backup_failed", "slot", NOW + timedelta(minutes=15), sender)
        self.assertEqual(sender.call_count, 1)
        sender.side_effect = None
        self.assertTrue(daily.notify(self.config, state, "backup_failed", "slot", NOW + timedelta(hours=1), sender))
        daily.notify(self.config, state, "backup_failed", "slot", NOW + timedelta(hours=2), sender)
        self.assertEqual(sender.call_count, 2)
        self.assertNotIn("synthetic-private-password", json.dumps(state))

    # TLS login-den evveldir; plaintext login ve SMTP debug aktiv deyil.
    def test_smtp_requires_tls_before_login(self):
        client = MagicMock(); client.send_message.return_value = {}; client.__enter__.return_value = client
        with patch.object(daily.smtplib, "SMTP", return_value=client), patch.object(daily.ssl, "create_default_context"):
            daily.send_alert(self.config, "alert_test", NOW)
        names = [call[0] for call in client.method_calls]
        self.assertLess(names.index("starttls"), names.index("login"))
        text = client.send_message.call_args.args[0].as_string()
        self.assertIn("deliberate notification test", text)
        self.assertNotIn("synthetic-private-password", text)
        self.assertNotIn("set_debuglevel", names)

    # Sertifikat/TLS xetasi olarsa credential gonderilmir.
    def test_tls_failure_never_logs_in(self):
        client = MagicMock(); client.__enter__.return_value = client
        client.starttls.side_effect = RuntimeError("TLS failed")
        with patch.object(daily.smtplib, "SMTP", return_value=client), self.assertRaises(RuntimeError):
            daily.send_alert(self.config, "alert_test", NOW)
        client.login.assert_not_called()

    # Saxta backup xetasi ugur tarixi yaratmir ve error metni saxlanmir.
    def test_failed_backup_alert_and_atomic_state(self):
        state = {}; executor = MagicMock(side_effect=RuntimeError("synthetic-private-password"))
        with patch.object(daily, "send_alert") as sender:
            daily.run_slot(self.root, self.config, state, daily.due_slot(NOW).isoformat(), NOW, executor)
        self.assertEqual(state["status"], "failed")
        self.assertNotIn("last_success_at", state)
        self.assertNotIn("synthetic-private-password", (self.root / "schedule-state.json").read_text())
        sender.assert_called_once()

    # Struktur xeta atomik state-e dusur; raw HTTP metni/acari/URL-si ve ugur siqnali yoxdur.
    def test_safe_upload_failure_is_persisted_without_cleanup(self):
        error = daily.backup.BackupFailure("b2_http_error", "uploading_encrypted_archive", 3, 503, "service_unavailable", True)
        error.details["message"] = "synthetic-private-password"
        state = {}
        with patch.object(daily, "send_alert"), patch.object(daily, "cleanup_uploaded") as cleanup, \
             patch.object(daily.heartbeat, "send_success") as heartbeat:
            daily.run_slot(self.root, self.config, state, "slot", NOW, MagicMock(side_effect=error))
        stored = daily.private_json(self.root / "schedule-state.json")
        self.assertEqual(stored["status"], "failed")
        self.assertEqual(stored["failure"]["http_status"], 503)
        self.assertEqual(stored["failure"]["attempt"], 3)
        self.assertEqual(stored["failure"]["phase"], "uploading_encrypted_archive")
        self.assertNotIn("last_success_at", stored)
        self.assertNotIn("synthetic-private-password", json.dumps(stored))
        cleanup.assert_not_called(); heartbeat.assert_not_called()

    # Sonraki ugur kohne xeta statusunu temizleyir; yalniz duzgun cehd sayi saxlanir.
    def test_recovered_backup_clears_stale_diagnostics(self):
        state = {"status": "failed", "error_code": "backup_not_confirmed", "failed_at": NOW.isoformat(),
                 "failure": {"code": "b2_http_error"}, "upload_attempts": 3}
        receipt = {**self.receipt(), "upload_attempts": 2}
        with patch.object(daily, "send_alert"), patch.object(daily, "cleanup_uploaded"):
            daily.run_slot(self.root, self.config, state, "slot", NOW, MagicMock(return_value=receipt))
        self.assertEqual(state["status"], "uploaded")
        self.assertEqual(state["upload_attempts"], 2)
        for key in ("failure", "error_code", "failed_at"): self.assertNotIn(key, state)

    # Eyni slot ucun ikinci tick backup-i tekrarlamir, amma yeni gunun slotunu acir.
    def test_tick_once_per_slot(self):
        state = {"attempted_slot": daily.due_slot(NOW).isoformat(), "status": "uploaded", "last_success_at": NOW.isoformat()}
        with patch.object(daily, "run_slot") as run, patch.object(daily.backup.b2, "read_private_record", return_value=({"expires_at_utc": (NOW + timedelta(days=90)).isoformat()}, "hash")):
            daily.tick(self.root, self.config, state, NOW)
            run.assert_not_called()
            daily.tick(self.root, self.config, state, NOW + timedelta(days=1))
            run.assert_called_once()

    # Ilk qurasdirma kechmis slot-a gore istifadeciden xeber siz backup baslatmir.
    def test_wait_until_first_due_after_install(self):
        self.config["enabled_at"] = NOW.isoformat()
        with patch.object(daily, "run_slot") as run, patch.object(daily.backup.b2, "read_private_record", return_value=({"expires_at_utc": (NOW + timedelta(days=90)).isoformat()}, "hash")):
            daily.tick(self.root, self.config, {}, NOW)
            run.assert_not_called()

    # Kesilmis run ve 30 saatliq kohne nuxse ayri hadiselerle bildirilir; check backup baslatmir.
    def test_interrupted_and_stale_monitor(self):
        state = {"status": "running", "attempted_slot": "previous-slot", "last_success_at": (NOW - timedelta(hours=31)).isoformat()}
        with patch.object(daily, "send_alert") as sender, patch.object(daily, "run_slot") as run, patch.object(daily.backup.b2, "read_private_record", return_value=({"expires_at_utc": (NOW + timedelta(days=5)).isoformat()}, "hash")):
            daily.tick(self.root, self.config, state, NOW, check_only=True)
        events = {call.args[1] for call in sender.call_args_list}
        self.assertEqual(events, {"backup_interrupted", "backup_stale", "upload_key_expiring"})
        run.assert_not_called()

    # Receipt-in bucket/kind/hash/status serhedleri manual ve natamam nuxseni redd edir.
    def receipt(self):
        run = "20261201T010000Z-12345678"
        return {"run_id": run, "status": "uploaded_readback_pending", "bucket": daily.backup.b2.BUCKET,
            "scheduled": True, "plaintext_staging_removed": True, "finished_at_utc": NOW.isoformat(), "started_at_utc": NOW.isoformat(),
            "object_name": "ecafe/daily/" + run + "/backup.tar.gz.age", "sha256": hashlib.sha256(b"synthetic").hexdigest(), "ciphertext_bytes": 9}

    # Ugurlu upload false restore iddiasina cevrilmir; yalniz cari yeni ciphertext temizlenir.
    def test_success_receipt_and_cleanup(self):
        receipt = self.receipt(); state = {}
        folder = self.root / "runs" / receipt["run_id"]; folder.mkdir(parents=True)
        if os.name == "posix": folder.chmod(0o700); folder.parent.chmod(0o700)
        (folder / "backup.tar.gz.age").write_bytes(b"synthetic")
        if os.name == "posix": (folder / "backup.tar.gz.age").chmod(0o600)
        daily.crypto.write_new(folder / "receipt.json", json.dumps(receipt).encode())
        daily.run_slot(self.root, self.config, state, daily.due_slot(NOW).isoformat(), NOW, lambda **kw: receipt)
        self.assertEqual(state["status"], "uploaded")
        self.assertFalse(state["restore_verified"])
        self.assertFalse(state["readback_verified"])
        self.assertTrue(state["local_ciphertext_removed"])
        self.assertFalse((folder / "backup.tar.gz.age").exists())
        self.assertTrue((folder / "receipt.json").exists())

    # Manual prefiksi, yanlis bucket ve saxta success hec vaxt silinmir/ugurlu sayilmir.
    def test_invalid_receipts(self):
        for key, value in (("bucket", "other"), ("scheduled", False), ("object_name", "ecafe/manual/file"), ("plaintext_staging_removed", False), ("sha256", "bad")):
            data = self.receipt(); data[key] = value
            with self.subTest(key=key), self.assertRaises(ValueError): daily.validate_receipt(data)

    # Ayliq upload xetasi gunluk upload ugurunu legv etmir, retry ucun ciphertext saxlanir.
    def test_monthly_failure_preserves_daily(self):
        receipt = self.receipt(); state = {}
        with patch.object(daily.retention, "promote_monthly", side_effect=ValueError("synthetic-secret")), patch.object(daily, "send_alert") as sender, patch.object(daily, "cleanup_uploaded") as cleanup:
            daily.run_slot(self.root, self.config, state, "slot", NOW, lambda **kw: receipt)
        self.assertEqual(state["status"], "uploaded")
        self.assertEqual(state["monthly_status"], "failed_ciphertext_retained")
        self.assertFalse(state["local_ciphertext_removed"])
        self.assertEqual(state["monthly_failure"]["code"], "backup_failed")
        self.assertNotIn("synthetic-secret", json.dumps(state))
        cleanup.assert_not_called(); sender.assert_called_once()

    # Lock birinci prosesde qalanda ikinci proses yeni isi acmir.
    @unittest.skipUnless(os.name == "posix", "POSIX locking")
    def test_concurrent_lock_refuses_second_holder(self):
        with daily.schedule_lock(self.root):
            with self.assertRaises(BlockingIOError):
                with daily.schedule_lock(self.root): pass

    # Symlink-e state yazilmir ve kenar fayl deyismir.
    @unittest.skipUnless(os.name == "posix", "POSIX symlink")
    def test_state_symlink_rejected(self):
        outside = self.root / "outside"; outside.write_text("untouched")
        (self.root / "schedule-state.json").symlink_to(outside)
        with self.assertRaises(OSError): daily.save_state(self.root, {})
        self.assertEqual(outside.read_text(), "untouched")


class InstallerTests(unittest.TestCase):
    # Controller status-u namelum/metn sahelerini qaytarmir; real runtime/cron/fayl yazilmir.
    def test_status_projects_only_safe_diagnostics(self):
        secret = "synthetic-private-password"
        failure = {"code": "b2_http_error", "phase": "get_upload_url", "attempt": 3, "http_status": 403,
                   "b2_code": "cap_exceeded", "message": secret, "url": secret, "Authorization": secret}
        state = {"status": "failed", "failure": failure, "monthly_failure": failure, "upload_attempts": secret}
        with patch.object(installer, "os", types.SimpleNamespace(name="posix", umask=MagicMock())), \
             patch.object(installer.Path, "home", return_value=Path("/home/deploy")), \
             patch.object(installer.Path, "exists", return_value=True), patch.object(installer.crypto, "private_directory"), \
             patch.object(installer, "prepare_release"), patch.object(installer, "read_crontab", return_value=installer.BEGIN), \
             patch.object(daily, "private_json", return_value=state):
            result = installer.execute({"operation": "status", "files": {}})
        self.assertEqual(result["failure"]["b2_code"], "cap_exceeded")
        self.assertEqual(result["monthly_failure"]["http_status"], 403)
        self.assertIsNone(result["upload_attempts"])
        self.assertNotIn(secret, json.dumps(result))

    # Test-mail ve real backup olmadan cedvel acilmir; kohne netice de kifayet deyil.
    def test_enable_gate(self):
        valid = {"status": "uploaded", "last_success_at": NOW.isoformat(), "last_alert_test_at": NOW.isoformat()}
        installer.ensure_ready_to_enable(valid, NOW)
        for key, value in (("status", "failed"), ("last_success_at", None), ("last_alert_test_at", None),
                           ("last_success_at", (NOW - timedelta(hours=3)).isoformat())):
            state = {**valid, key: value}
            with self.subTest(key=key), self.assertRaises(ValueError): installer.ensure_ready_to_enable(state, NOW)

    # Cron daemon dayanibsa hec bir cedvelin islediyini iddia etmir.
    def test_cron_daemon_gate(self):
        with patch.object(installer.subprocess, "run", return_value=type("Reply", (), {"returncode": 1})()):
            with self.assertRaises(ValueError): installer.verify_cron_daemon()

    # Diger cron setirleri ve mail ayari eyni saxlanir; tekrar install ikinci blok yaratmir.
    def test_crontab_preserves_existing_and_is_idempotent(self):
        original = 'MAILTO="owner@example.com"\n1 2 * * * /existing-job\n'
        once = installer.crontab_text(original, "safe-command")
        self.assertTrue(once.startswith(original))
        self.assertEqual(installer.crontab_text(once, "safe-command"), once)
        self.assertEqual(installer.crontab_text(once), original)
        for bad in (installer.BEGIN + "\n", installer.END + "\n", once + once):
            with self.assertRaises(ValueError): installer.crontab_text(bad, "safe")

    # Paralel admin deyisikliyi olan crontab ezilmir.
    def test_crontab_compare_before_write(self):
        with patch.object(installer, "read_crontab", return_value="changed"), patch.object(installer.subprocess, "run") as run:
            with self.assertRaises(ValueError): installer.replace_crontab("original", "updated")
            run.assert_not_called()

    # Yalniz bir normal mailbox ve hashli kod yolu; cron injection ve ucuncu kod redd edilir.
    def test_recipient_and_runtime_guards(self):
        installer.validate_recipient("owner@example.com")
        for bad in ("a@example.com\nBcc:x@example.com", "a@example.com,b@example.com", "not-an-email"):
            with self.assertRaises(ValueError): installer.validate_recipient(bad)
        with self.assertRaises(ValueError): installer.bundle_digest({"evil.py": "pass"})
        with self.assertRaises(ValueError): installer.cron_command(Path("/tmp/unsafe;command"))
        cmd = installer.cron_command(Path("/home/deploy/.local/lib/ecafe-backup/" + "a" * 64))
        self.assertNotIn("password", cmd)
        self.assertIn("--kill-after=60s", cmd)


if __name__ == "__main__": unittest.main()
