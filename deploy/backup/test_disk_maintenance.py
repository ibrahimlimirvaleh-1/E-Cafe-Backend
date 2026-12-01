"""Synthetic disk/cache/SMTP/cron tests; never prunes a real Docker daemon."""

import contextlib
from datetime import datetime, timedelta, timezone
import json
import os
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import MagicMock, patch

import daily_backup as shared
import disk_maintenance as disk
import install_daily_schedule as installer

NOW = datetime(2026, 12, 1, 12, tzinfo=timezone.utc)


class CommandTests(unittest.TestCase):
    # Yalniz exact age/space flag-li build-cache prune write-a icaze verilir.
    def test_only_cache_prune_is_allowed(self):
        with patch.object(disk.subprocess, "run", return_value=SimpleNamespace(returncode=0, stdout=b"")) as run, patch.dict(os.environ, {}, clear=True):
            for command in (disk.PRUNE_BUILDX, disk.PRUNE_LEGACY):
                disk.docker_call(command)
                args = run.call_args.args[0]
                self.assertEqual(args[:3], list(disk.DOCKER))
                self.assertIn("until=168h", args)
                self.assertIn("8GB", args)
                self.assertNotIn("--all", args)
            before = run.call_count
            for command in (("system", "prune"), ("image", "prune"), ("volume", "prune"),
                            ("container", "prune"), ("builder", "prune", "--all"),
                            ("builder", "prune", "--force", "--filter", "until=24h"), ("rm", "anything")):
                with self.subTest(command=command), self.assertRaises(ValueError): disk.docker_call(command)
            self.assertEqual(run.call_count, before)

    # Env ile remote host/context/builder secimi cleanupdan evvel baglanir.
    def test_remote_overrides_rejected(self):
        for variable in ("DOCKER_HOST", "DOCKER_CONTEXT", "BUILDX_BUILDER", "BUILDKIT_HOST"):
            with patch.dict(os.environ, {variable: "untrusted"}), patch.object(disk.subprocess, "run") as run:
                with self.assertRaises(ValueError): disk.docker_call(disk.PRUNE_BUILDX)
                run.assert_not_called()

    # Helpden yalniz taninan min-space variant secilir; remote builder hec vaxt fallback almir.
    def test_builder_and_legacy_selection(self):
        local = json.dumps([{"Endpoints": {"docker": {"Host": "unix:///var/run/docker.sock"}}}]).encode()
        modern = b"--filter --force --builder --reserved-space"
        with patch.object(disk, "docker_call", side_effect=[local, modern, b"Driver: docker\nEndpoint: default\n"]):
            self.assertEqual(disk.approved_prune_command(), disk.PRUNE_BUILDX)
        with patch.object(disk, "docker_call", side_effect=[local, b"--filter --force --keep-storage"]):
            self.assertEqual(disk.approved_prune_command(), disk.PRUNE_LEGACY)
        with patch.object(disk, "docker_call", side_effect=[local, modern, b"Driver: docker-container\nEndpoint: remote\n"]):
            with self.assertRaises(ValueError): disk.approved_prune_command()
        remote = json.dumps([{"Endpoints": {"docker": {"Host": "ssh://remote"}}}]).encode()
        with patch.object(disk, "docker_call", return_value=remote) as call:
            with self.assertRaises(ValueError): disk.approved_prune_command()
            self.assertEqual(call.call_count, 1)

    # Inventar inspect-i secret env ve health loglarini deyil, yalniz uc saheni oxuyur.
    def test_inventory_inspect_is_narrow(self):
        identifier = "a" * 64
        replies = [(identifier + "\n").encode(), json.dumps({"id": identifier, "started_at": "time", "running": True}).encode(), b"sha256:abc\n", b"volume-one\n"]
        with patch.object(disk, "docker_call", side_effect=replies) as call:
            result = disk.inventory_snapshot()
        self.assertEqual(len(result["containers"]), 1)
        template = call.call_args_list[1].args[0][2]
        self.assertNotIn("Env", template); self.assertNotIn("Health", template)


class DiskTests(unittest.TestCase):
    # Her testin private temp root-u var; real SMTP ve backup fayllari hec oxunmur.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-disk-test-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        if os.name == "posix": self.root.chmod(0o700)
        self.sender = MagicMock()
        self.normal = {"free_bytes": 11 * disk.GIB, "total_bytes": 40 * disk.GIB}

    # 9/7/10 GiB serhedleri ve hysteresis yanlis recovery/spam yaratmir.
    def test_thresholds(self):
        self.assertEqual(disk.disk_level(9 * disk.GIB), "normal")
        self.assertEqual(disk.disk_level(9 * disk.GIB, "warning"), "warning")
        self.assertEqual(disk.disk_level(10 * disk.GIB, "warning"), "normal")
        self.assertEqual(disk.disk_level(7 * disk.GIB), "warning")
        self.assertEqual(disk.disk_level(7 * disk.GIB - 1), "critical")

    # UTC 23:50 (Baki 03:50) slotu bir saniye evvel/sonra ayrilir.
    def test_daily_cleanup_slot(self):
        due = NOW.replace(hour=23, minute=50, second=0)
        self.assertEqual(disk.cleanup_slot(due), due)
        self.assertEqual(disk.cleanup_slot(due - timedelta(seconds=1)), due - timedelta(days=1))

    # Normal halda gunde bir, az yerde ise en cox 6 saatdan bir dar filterli cehd var.
    def test_cleanup_cadence(self):
        self.assertTrue(disk.cleanup_due({}, self.normal, NOW))
        state = {"cleanup_slot": disk.cleanup_slot(NOW).isoformat(), "cleanup_attempted_at": NOW.isoformat()}
        self.assertFalse(disk.cleanup_due(state, self.normal, NOW + timedelta(hours=1)))
        low = {**self.normal, "free_bytes": 8 * disk.GIB}
        self.assertFalse(disk.cleanup_due(state, low, NOW + timedelta(hours=5)))
        self.assertTrue(disk.cleanup_due(state, low, NOW + timedelta(hours=6)))
        self.assertTrue(disk.cleanup_due(state, self.normal, NOW + timedelta(days=1)))

    # Warning, escalation ve recovery bir incidentde yalniz bir defe gonderilir.
    def test_warning_critical_recovery_dedupe(self):
        state = {}
        for i, free in enumerate([8, 8, 6, 9, 11, 11]):
            disk.observe_space({}, state, {**self.normal, "free_bytes": free * disk.GIB}, NOW + timedelta(minutes=i * 15), self.sender)
        self.assertEqual([call.args[1] for call in self.sender.call_args_list],
                         ["disk_space_warning", "disk_space_critical", "disk_space_recovered"])
        self.assertEqual(state["disk_level"], "normal")

    # SMTP xetasi state-e sirr salmir; recovery gonderilmezse saatliq retry mumkundur.
    def test_mail_failure_and_recovery_retry(self):
        state = {}
        disk.observe_space({}, state, {**self.normal, "free_bytes": 8 * disk.GIB}, NOW, self.sender)
        self.sender.side_effect = RuntimeError("synthetic-private-password")
        disk.observe_space({}, state, self.normal, NOW + timedelta(minutes=15), self.sender)
        self.assertIn("pending_recovery", state)
        self.sender.side_effect = None
        disk.observe_space({}, state, self.normal, NOW + timedelta(hours=2), self.sender)
        self.assertNotIn("pending_recovery", state)
        self.assertNotIn("synthetic-private-password", json.dumps(state))

    # Check emri hec prune, mail, backup ve ya state yazisi etmir.
    def test_check_never_prunes(self):
        with patch.object(disk, "disk_sample", return_value=self.normal), patch.object(disk, "approved_prune_command"), patch.object(disk, "prune_old_cache") as prune, patch.object(shared, "save_state") as save, patch.object(shared.backup, "execute") as backup:
            result = disk.perform(self.root, {}, {}, NOW, "check", self.sender)
        self.assertEqual(result["status"], "checked_no_cleanup")
        prune.assert_not_called(); save.assert_not_called(); backup.assert_not_called(); self.sender.assert_not_called()

    # Positive cleanup yalniz bir exact prune cagirir; backup marker, image/volume/container eyni qalir.
    def test_cleanup_does_not_touch_backup(self):
        sentinel = self.root / "manual-backup.age"; sentinel.write_bytes(b"untouched")
        state = {}; inventory = {"containers": {"id": "same"}, "images": ["same"], "volumes": ["same"]}
        with patch.object(disk, "backup_idle", return_value=contextlib.nullcontext()), patch.object(disk, "approved_prune_command", return_value=disk.PRUNE_BUILDX), patch.object(disk, "inventory_snapshot", return_value=inventory), patch.object(disk, "docker_call", return_value=b"") as command:
            disk.prune_old_cache(self.root, state, NOW)
        command.assert_called_once_with(disk.PRUNE_BUILDX, timeout=180)
        self.assertEqual(state["cleanup_status"], "completed")
        self.assertTrue(state["inventory_unchanged"])
        self.assertEqual(sentinel.read_bytes(), b"untouched")

    # Cleanup xetasi ve eyni vaxtdaki runtime deyisikliyi false success olmur, raw error saxlanmir.
    def test_cleanup_failure_and_concurrent_inventory_change(self):
        state = {}
        with patch.object(disk, "backup_idle", return_value=contextlib.nullcontext()), patch.object(disk, "approved_prune_command", side_effect=RuntimeError("synthetic-secret")):
            disk.prune_old_cache(self.root, state, NOW)
        self.assertEqual(state["cleanup_status"], "cleanup_not_confirmed")
        self.assertNotIn("synthetic-secret", json.dumps(state))
        with patch.object(disk, "backup_idle", return_value=contextlib.nullcontext()), patch.object(disk, "approved_prune_command", return_value=disk.PRUNE_BUILDX), patch.object(disk, "inventory_snapshot", side_effect=[{"id": "before"}, {"id": "after"}]), patch.object(disk, "docker_call", return_value=b""):
            disk.prune_old_cache(self.root, state, NOW)
        self.assertEqual(state["cleanup_status"], "inventory_changed_during_cleanup")

    # Tick disk monitoringidir, biznes backup/retention isini hec vaxt baslatmir.
    def test_tick_does_not_run_business_jobs(self):
        state = {"cleanup_slot": disk.cleanup_slot(NOW).isoformat(), "cleanup_attempted_at": NOW.isoformat()}
        with patch.object(disk, "disk_sample", return_value=self.normal), patch.object(shared.backup, "execute") as backup, patch.object(shared.retention, "collect_expired") as retention:
            result = disk.perform(self.root, {}, state, NOW, "tick", self.sender)
        backup.assert_not_called(); retention.assert_not_called()
        self.assertFalse(result["backup_started"])

    # Whitelist state/lock adi ile credential ve ya directory traversal overwrite-i yoxdur.
    def test_private_file_names_are_scoped(self):
        for name in ("../outside", "upload.json", "monthly-retention.json", "schedule-config.json"):
            with self.assertRaises(ValueError): shared.save_state(self.root, {}, name)
            with self.assertRaises(ValueError):
                with shared.schedule_lock(self.root, name): pass

    # Manual/cron backup lock-lari mesgul olarsa Docker cleanup emri verilmir.
    @unittest.skipUnless(os.name == "posix", "POSIX locking")
    def test_active_backup_defers_pruning(self):
        for name in ("schedule.lock", "backup.lock"):
            state = {}
            with shared.schedule_lock(self.root, name), patch.object(disk, "approved_prune_command") as approved:
                disk.prune_old_cache(self.root, state, NOW)
                approved.assert_not_called()
            self.assertEqual(state["cleanup_status"], "deferred_backup_busy")

    # Disk maintenance lock ikinci istekde ikinci prosesin baslamasini baglayir.
    @unittest.skipUnless(os.name == "posix", "POSIX locking")
    def test_maintenance_lock(self):
        with shared.schedule_lock(self.root, "disk-maintenance.lock"):
            with self.assertRaises(BlockingIOError):
                with shared.schedule_lock(self.root, "disk-maintenance.lock"): pass


class IntegrationBoundaryTests(unittest.TestCase):
    # Ugurlu cleanup ve SMTP testi olmadan aktivlesdirme qapisi acilmir.
    def test_enable_gate(self):
        state = {"cleanup_status": "completed", "inventory_unchanged": True,
            "cleanup_attempted_at": NOW.isoformat(), "last_disk_alert_test_at": NOW.isoformat()}
        installer.ensure_disk_ready(state, NOW)
        for key, value in (("cleanup_status", "cleanup_not_confirmed"), ("inventory_unchanged", False),
                           ("last_disk_alert_test_at", None), ("cleanup_attempted_at", (NOW - timedelta(hours=3)).isoformat())):
            with self.subTest(key=key), self.assertRaises(ValueError): installer.ensure_disk_ready({**state, key: value}, NOW)

    # Backup ve diger cron setirleri byte-for-byte qalir; disk bloku tek ve idempotentdir.
    def test_crontab_preserves_backup_block(self):
        original = installer.crontab_text('MAILTO="owner@example.com"\n0 1 * * * /other-job\n', "original-backup")
        updated = installer.disk_crontab_text(original, "disk-command")
        self.assertTrue(updated.startswith(original))
        self.assertEqual(installer.disk_crontab_text(updated, "disk-command"), updated)
        self.assertEqual(installer.disk_crontab_text(updated), original)
        self.assertIn("5,20,35,50 * * * * disk-command", updated)
        command = installer.disk_cron_command(Path("/home/deploy/.local/lib/ecafe-backup/" + "a" * 64))
        self.assertIn("disk_maintenance.py tick", command)
        self.assertNotIn("daily_backup.py", command)
        self.assertNotIn("password", command)

    # Alert detallarina arbitrary text/key/secret daxil etmek mumkun deyil; test etiketi aciqdir.
    def test_numeric_details_and_labelled_test_mail(self):
        config = {"recipient": "owner@example.com", "smtp": {"from": "backup@example.com", "host": "smtp.example.com",
            "port": 587, "tls": "StartTls", "username": "synthetic", "password": "synthetic-password"}}
        client = MagicMock(); client.__enter__.return_value = client; client.send_message.return_value = {}
        with patch.object(shared.smtplib, "SMTP", return_value=client):
            shared.send_alert(config, "disk_maintenance_test", NOW, details={"free_bytes": 11 * disk.GIB})
        message = client.send_message.call_args.args[0].as_string()
        self.assertIn("deliberate notification test", message)
        self.assertIn("11.00 GiB", message)
        self.assertNotIn("synthetic-password", message)
        for details in ({"password": 1}, {"free_bytes": "synthetic-secret"}, {"free_bytes": -1}):
            with patch.object(shared.smtplib, "SMTP") as smtp, self.assertRaises(ValueError):
                shared.send_alert(config, "disk_space_warning", NOW, details=details)
            smtp.assert_not_called()


if __name__ == "__main__": unittest.main()
