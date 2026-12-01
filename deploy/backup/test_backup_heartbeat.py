"""Synthetic heartbeat tests: no live requests, real keys, B2, backups or cron changes."""

from datetime import datetime, timedelta, timezone
import contextlib
import io
import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import MagicMock, patch

import backup_heartbeat as heartbeat
import daily_backup as daily
import install_daily_schedule as installer

NOW = datetime(2026, 12, 1, 1, 0, tzinfo=timezone.utc)
URL = "https://sm.hetrixtools.net/hb/?s=" + "a" * 32


class HeartbeatTests(unittest.TestCase):
    # Her test yalniz sintetik, POSIX-da 0700/0600 fayllar yaratir; live qovluq oxunmur.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-heartbeat-test-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        if os.name == "posix": self.root.chmod(0o700)
        self.config = {"version": 1, "url": URL, "enabled_at": (NOW - timedelta(minutes=5)).isoformat()}
        daily.crypto.write_new(self.root / heartbeat.CONFIG_NAME, json.dumps(self.config).encode())
        run = "20261201T005900Z-12345678"
        finished = (NOW - timedelta(minutes=1)).isoformat()
        self.receipt = {"run_id": run, "status": "uploaded_readback_pending", "bucket": daily.backup.b2.BUCKET,
            "scheduled": True, "plaintext_staging_removed": True, "finished_at_utc": finished,
            "object_name": "ecafe/daily/" + run + "/backup.tar.gz.age", "sha256": "b" * 64, "ciphertext_bytes": 9}
        self.folder = self.root / "runs" / run
        self.folder.mkdir(parents=True)
        if os.name == "posix": self.folder.chmod(0o700); self.folder.parent.chmod(0o700)
        daily.crypto.write_new(self.folder / "receipt.json", json.dumps(self.receipt).encode())
        self.state = {"status": "uploaded", "run_id": run, "last_success_at": finished,
            "success_slot": daily.due_slot(NOW).isoformat(), "sha256": "b" * 64, "ciphertext_bytes": 9}

    # Xarici host, HTTP, redirect-ucun query, username, port, traversal ve whitespace redd edilir.
    def test_url_allowlist(self):
        self.assertEqual(heartbeat.validate_url(URL), URL)
        for bad in (None, "", URL + "&redirect=https://evil.example", URL + "#fragment", URL + "\n",
                    URL.replace("https:", "http:"), URL.replace(".net/", ".net:443/"),
                    URL.replace("sm.hetrixtools.net", "sm.hetrixtools.net.evil.example"),
                    URL.replace("sm.hetrixtools.net", "user:secret@sm.hetrixtools.net"),
                    URL.replace("/hb/", "/../hb/"), URL.replace("a" * 32, "a" * 31)):
            with self.subTest(bad=type(bad).__name__), self.assertRaises(ValueError): heartbeat.validate_url(bad)

    # TLS yoxlanir, redirect yoxdur, proxy/netrc deaktivdir ve cavab govdesi oxunmur.
    def test_network_security_and_non_success_codes(self):
        opener = MagicMock()
        response = MagicMock(); response.__enter__.return_value = response
        opener.open.return_value = response
        for code in (200, 204, 301, 302, 400, 429, 500):
            response.status = code
            with patch.object(heartbeat.urllib.request, "build_opener", return_value=opener) as build:
                if code < 300: heartbeat.send_success(URL)
                else:
                    with self.assertRaises(ValueError): heartbeat.send_success(URL)
        proxy, redirect, https = build.call_args.args
        self.assertEqual(proxy.proxies, {})
        self.assertIsNone(redirect.redirect_request(None, None, 302, None, None, "https://evil.example"))
        self.assertTrue(https._context.check_hostname)
        self.assertEqual(https._context.verify_mode, heartbeat.ssl.CERT_REQUIRED)
        request = opener.open.call_args.args[0]
        self.assertEqual(request.full_url, URL)
        self.assertEqual(request.get_method(), "GET")
        self.assertIsNone(request.data)
        self.assertEqual(dict(request.header_items()), {"User-agent": "ECafe-BackupHeartbeat/1.0"})
        self.assertEqual(opener.open.call_args.kwargs, {"timeout": 10})
        response.read.assert_not_called()

    # Standart urllib adi provider-de 403 alir; yalniz aciq sabit proqram adi ugurlu sorgu yaradir.
    def test_provider_requires_explicit_user_agent(self):
        opener = MagicMock()
        response = MagicMock(); response.__enter__.return_value = response; response.status = 200
        # Sintetik provider standart client adini redd edir, sirrsiz sabit proqram adini qebul edir.
        def provider_reply(request, **kwargs):
            if request.get_header("User-agent") != heartbeat.USER_AGENT:
                raise ValueError("http_403")
            return response
        opener.open.side_effect = provider_reply
        with patch.object(heartbeat.urllib.request, "build_opener", return_value=opener):
            heartbeat.send_success(URL)
        self.assertNotIn("Python-urllib", str(opener.open.call_args.args[0].header_items()))

    # Konfiqurasiya yoxdursa yeni davranis yoxdur; hec bir sirr/URL CLI-a verilmeye ehtiyac yoxdur.
    def test_disabled_by_default(self):
        (self.root / heartbeat.CONFIG_NAME).unlink()
        sender = MagicMock()
        self.assertEqual(heartbeat.deliver_latest(self.root, self.state, NOW, sender)["status"], "not_configured")
        sender.assert_not_called()

    # Eyni run ikinci defe heartbeat yaratmir ve backup restore/readback iddiasi elave edilmir.
    def test_confirmed_upload_is_sent_once(self):
        sender = MagicMock()
        self.assertEqual(heartbeat.deliver_latest(self.root, self.state, NOW, sender)["status"], "accepted")
        self.assertEqual(heartbeat.deliver_latest(self.root, self.state, NOW, sender)["status"], "already_accepted")
        sender.assert_called_once_with(URL)
        saved = daily.private_json(self.root / "schedule-state.json")
        self.assertEqual(saved["status"], "uploaded")
        self.assertNotIn(URL, json.dumps(saved))
        self.assertNotIn("restore_verified", saved)

    # Ucuncu teref xetasi URL-ni capa/state-e vermir; cooldown-dan sonra yalniz eyni teze run retry olunur.
    def test_failed_request_retry_and_redaction(self):
        sender = MagicMock(side_effect=RuntimeError(URL))
        output = io.StringIO()
        with contextlib.redirect_stdout(output), contextlib.redirect_stderr(output):
            result = heartbeat.deliver_latest(self.root, self.state, NOW, sender)
        self.assertEqual(result["status"], "delivery_failed")
        self.assertEqual(self.state["status"], "uploaded")
        self.assertNotIn(URL, output.getvalue() + json.dumps(self.state))
        self.assertEqual(heartbeat.deliver_latest(self.root, self.state, NOW + timedelta(minutes=5), sender)["status"], "retry_deferred")
        sender.side_effect = None
        self.assertEqual(heartbeat.deliver_latest(self.root, self.state, NOW + timedelta(minutes=15), sender)["status"], "accepted")
        self.assertEqual(sender.call_count, 2)

    # Yesterday/gelecek saat, basqa slot, ugursuz run ve qurasdirmadan onceki nuxse monitoru yalandan yasatmIr.
    def test_stale_failed_future_and_preinstall_receipts_never_ping(self):
        for change in ({"status": "failed"}, {"status": "running"}, {"success_slot": "other"},
                       {"last_success_at": (NOW + timedelta(minutes=1)).isoformat()},
                       {"last_success_at": (NOW - timedelta(hours=2)).isoformat()},
                       {"last_success_at": (NOW - timedelta(days=1)).isoformat()}):
            sender = MagicMock()
            heartbeat.deliver_latest(self.root, {**self.state, **change}, NOW, sender)
            sender.assert_not_called()
        self.config["enabled_at"] = NOW.isoformat()
        (self.root / heartbeat.CONFIG_NAME).write_text(json.dumps(self.config))
        sender = MagicMock()
        heartbeat.deliver_latest(self.root, self.state, NOW, sender)
        sender.assert_not_called()

    # State tek basina kifayet deyil; receipt bucket/prefix/status/hash/size ile tam uygun gelmelidir.
    def test_invalid_or_mismatching_receipts_never_ping(self):
        for change in ({"object_name": "ecafe/manual/test"}, {"bucket": "other"}, {"scheduled": False},
                       {"plaintext_staging_removed": False}, {"sha256": "c" * 64}, {"ciphertext_bytes": 10}):
            (self.folder / "receipt.json").write_text(json.dumps({**self.receipt, **change}))
            sender = MagicMock()
            self.assertEqual(heartbeat.deliver_latest(self.root, self.state, NOW, sender)["status"], "delivery_failed")
            sender.assert_not_called()
        (self.folder / "receipt.json").unlink()
        sender = MagicMock()
        heartbeat.deliver_latest(self.root, self.state, NOW, sender)
        sender.assert_not_called()

    # Eyni tokeni bilmeyen yeni konfiqurasiya kohne accepted state ile sehv tesdiqlenmir.
    def test_changed_configuration_has_separate_deduplication(self):
        heartbeat.deliver_latest(self.root, self.state, NOW, MagicMock())
        self.config["url"] = URL.replace("a" * 32, "c" * 32)
        (self.root / heartbeat.CONFIG_NAME).write_text(json.dumps(self.config))
        sender = MagicMock()
        heartbeat.deliver_latest(self.root, self.state, NOW, sender)
        sender.assert_called_once_with(self.config["url"])

    # Qorunan fayl xetasi ve symlink hec bir kenar sorgu ve fayl yazisi yaratmir.
    @unittest.skipUnless(os.name == "posix", "POSIX filesystem")
    def test_private_permissions_and_symlinks(self):
        config = self.root / heartbeat.CONFIG_NAME
        config.chmod(0o644)
        sender = MagicMock()
        heartbeat.deliver_latest(self.root, self.state, NOW, sender)
        sender.assert_not_called()
        config.chmod(0o600)
        outside = self.root / "outside"
        outside.write_text(json.dumps(self.config)); outside.chmod(0o600)
        config.unlink(); config.symlink_to(outside)
        heartbeat.deliver_latest(self.root, self.state, NOW, sender)
        sender.assert_not_called()

    # Heartbeat xetasi tick-in upload statusunu, backup cagrisi ve movcud alert qorumalarini deyismir.
    def test_tick_heartbeat_failure_does_not_rerun_backup(self):
        self.state["attempted_slot"] = daily.due_slot(NOW).isoformat()
        config = {"enabled_at": (NOW - timedelta(days=1)).isoformat()}
        with patch.object(daily, "run_slot") as run, patch.object(heartbeat, "send_success", side_effect=RuntimeError(URL)), \
                patch.object(daily, "datetime", wraps=datetime) as clock, \
                patch.object(daily.backup.b2, "read_private_record", return_value=({"expires_at_utc": (NOW + timedelta(days=90)).isoformat()}, "hash")), \
                patch.object(daily.retention, "collect_expired", return_value={"status": "applied", "deleted": 0, "key_expiring": False}):
            clock.now.return_value = NOW
            result = daily.tick(self.root, config, self.state, NOW)
        run.assert_not_called()
        self.assertEqual(result["status"], "uploaded")
        self.assertEqual(result["heartbeat_status"], "delivery_failed")


class IntegrationTests(unittest.TestCase):
    # Yeni modul release hashine/testlerine daxildir; trusted bootstrap onu daily-den evvel yukleyir.
    def test_runtime_includes_heartbeat(self):
        self.assertIn("backup_heartbeat.py", installer.RUNTIME)
        self.assertIn("test_backup_heartbeat.py", installer.RUNTIME)
        with patch.object(installer.importlib, "import_module"), patch.object(installer.subprocess, "run") as run:
            run.return_value.returncode = 0
            installer.test_release(Path("/synthetic/release"))
        self.assertIn("test_backup_heartbeat", run.call_args.args[0])

    # Cron runtime yenilenerken disk ve diger cron setirleri tam qorunur; URL command-a daxil edilmir.
    def test_cron_upgrade_preserves_disk_and_other_jobs(self):
        original = installer.disk_crontab_text("0 2 * * * /existing-job\n", "existing-disk")
        original = installer.crontab_text(original, "old-backup-runtime")
        command = installer.cron_command(Path("/home/deploy/.local/lib/ecafe-backup/" + "a" * 64))
        updated = installer.crontab_text(original, command)
        self.assertIn("existing-disk", updated)
        self.assertIn("0 2 * * * /existing-job\n", updated)
        self.assertEqual(updated.count(installer.BEGIN), 1)
        self.assertNotIn(URL, updated)


class InstallationTests(unittest.TestCase):
    # Installer testleri de yalniz sintetik root ve mock cron istifade edir; hec bir host deyismir.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-heartbeat-install-")
        self.addCleanup(self.temp.cleanup)
        self.root = Path(self.temp.name)
        if os.name == "posix": self.root.chmod(0o700)
        self.release = Path("/home/deploy/.local/lib/ecafe-backup/" + "b" * 64)
        self.original = installer.crontab_text(installer.disk_crontab_text("0 1 * * * /other\n", "disk-job"), "old-daily")
        for target in ("test_release", "verify_cron_daemon", "replace_crontab"):
            mocked = patch.object(installer, target)
            setattr(self, target, mocked.start()); self.addCleanup(mocked.stop)
        locked = patch.object(daily, "schedule_lock", side_effect=lambda root: contextlib.nullcontext())
        locked.start(); self.addCleanup(locked.stop)
        cron = patch.object(installer, "read_crontab", side_effect=lambda: self.original)
        cron.start(); self.addCleanup(cron.stop)
        network = patch.object(heartbeat, "send_success")
        self.network = network.start(); self.addCleanup(network.stop)

    # Ilk install 0600 config yaradir, yalniz managed runtime deyisir; fake ping ve backup yoxdur.
    def test_install_private_config_and_preserve_cron(self):
        result = installer.install_heartbeat(self.root, self.release, URL)
        self.assertFalse(result["signal_sent"])
        self.assertFalse(result["backup_started"])
        self.test_release.assert_called_once_with(self.release)
        original, updated = self.replace_crontab.call_args.args
        self.assertEqual(original, self.original)
        self.assertIn("disk-job", updated)
        self.assertIn("0 1 * * * /other\n", updated)
        self.assertIn(installer.cron_command(self.release), updated)
        path = self.root / heartbeat.CONFIG_NAME
        self.assertEqual(daily.private_json(path)["url"], URL)
        if os.name == "posix": self.assertEqual(path.stat().st_mode & 0o777, 0o600)
        self.assertNotIn(URL, json.dumps(result) + updated)
        self.network.assert_not_called()

    # Eyni URL tekrar verilende enabled_at reset edilmir; yeni receipt qapisi oldugu kimi qalir.
    def test_identical_install_is_idempotent(self):
        installer.install_heartbeat(self.root, self.release, URL)
        before = (self.root / heartbeat.CONFIG_NAME).read_bytes()
        installer.install_heartbeat(self.root, self.release, URL)
        self.assertEqual(before, (self.root / heartbeat.CONFIG_NAME).read_bytes())
        self.network.assert_not_called()

    # Runtime upgrade movcud URL-ni lokal stdin-e cixarmir ve config/backup state-i eyni saxlayir.
    def test_upgrade_preserves_private_config_and_does_not_ping(self):
        installer.install_heartbeat(self.root, self.release, URL)
        before = (self.root / heartbeat.CONFIG_NAME).read_bytes()
        result = installer.upgrade_heartbeat(self.root, self.release)
        self.assertEqual(result["status"], "heartbeat_runtime_upgraded")
        self.assertFalse(result["signal_sent"])
        self.assertFalse(result["backup_started"])
        self.assertEqual(before, (self.root / heartbeat.CONFIG_NAME).read_bytes())
        self.assertNotIn(URL, json.dumps(result))
        self.network.assert_not_called()

    # Konfiqurasiya yoxdursa upgrade sirri texmin etmir ve yeni cron yaratmir.
    def test_upgrade_without_configuration_is_refused(self):
        with self.assertRaises(FileNotFoundError): installer.upgrade_heartbeat(self.root, self.release)
        self.replace_crontab.assert_not_called()

    # Movcud sirr basqa linkle ezilmir; ayrica rotasiya raziligi lazimdir.
    def test_different_url_is_refused(self):
        installer.install_heartbeat(self.root, self.release, URL)
        self.replace_crontab.reset_mock()
        with self.assertRaises(ValueError):
            installer.install_heartbeat(self.root, self.release, URL.replace("a" * 32, "c" * 32))
        self.assertEqual(daily.private_json(self.root / heartbeat.CONFIG_NAME)["url"], URL)
        self.replace_crontab.assert_not_called()

    # Dayanmis cron/test xetasi ve ya bitmemis marker ucun hec bir gizli fayl yazilmir.
    def test_failed_preconditions_do_not_write(self):
        self.test_release.side_effect = ValueError("synthetic-test-failure")
        with self.assertRaises(ValueError): installer.install_heartbeat(self.root, self.release, URL)
        self.test_release.side_effect = None
        self.verify_cron_daemon.side_effect = ValueError("cron-inactive")
        with self.assertRaises(ValueError): installer.install_heartbeat(self.root, self.release, URL)
        self.verify_cron_daemon.side_effect = None
        for bad in ("", installer.BEGIN + "\n"):
            self.original = bad
            with self.assertRaises(ValueError): installer.install_heartbeat(self.root, self.release, URL)
        self.assertFalse((self.root / heartbeat.CONFIG_NAME).exists())
        self.replace_crontab.assert_not_called()

    # Aktiv backup schedule lock-unu saxlayirsa, qurasdirma gonderme/config/cron yazisini etmir.
    def test_busy_scheduler_refuses_install(self):
        with patch.object(daily, "schedule_lock", side_effect=BlockingIOError):
            with self.assertRaises(BlockingIOError): installer.install_heartbeat(self.root, self.release, URL)
        self.assertFalse((self.root / heartbeat.CONFIG_NAME).exists())
        self.replace_crontab.assert_not_called()
        self.network.assert_not_called()


if __name__ == "__main__": unittest.main()
