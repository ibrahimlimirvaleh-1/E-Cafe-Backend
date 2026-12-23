"""Install a versioned deploy-user backup job; never prints SMTP/B2 credentials."""

from datetime import datetime, timedelta, timezone
import hashlib
import importlib
import json
import os
from pathlib import Path
import re
import shutil
import subprocess
import sys

import backup_crypto as crypto
import daily_backup as daily

BEGIN = "# BEGIN ECAFE DAILY BACKUP v1"
END = "# END ECAFE DAILY BACKUP v1"
DISK_BEGIN = "# BEGIN ECAFE DISK MAINTENANCE v1"
DISK_END = "# END ECAFE DISK MAINTENANCE v1"
RUNTIME = {"recovery_generation.py", "test_recovery_generation.py", "backup_crypto.py", "rotate_upload_key.py", "one_time_backup.py", "daily_backup.py",
           "backup_retention.py", "install_daily_schedule.py", "test_daily_backup.py", "test_one_time_backup.py",
           "test_backup_retention.py", "retention_policy.py", "disk_maintenance.py", "test_disk_maintenance.py",
           "backup_heartbeat.py", "test_backup_heartbeat.py"}


# Email bashliga/cron-a daxil edilmir; sadelik ucun bir normal mailbox qebul edilir.
def validate_recipient(value):
    if not isinstance(value, str) or not re.fullmatch(r"[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+", value) or len(value) > 254:
        raise ValueError("invalid_email_recipient")


# Movcud crontab tam qorunur; yalniz bir exact marker bloku evezlenir ve ya silinir.
def _managed_cron_text(original, command, begin, end, schedule):
    lines = original.splitlines(keepends=True)
    starts = [i for i, line in enumerate(lines) if line.rstrip("\r\n") == begin]
    ends = [i for i, line in enumerate(lines) if line.rstrip("\r\n") == end]
    if len(starts) != len(ends) or len(starts) > 1 or (starts and starts[0] >= ends[0]):
        raise ValueError("ambiguous_crontab_markers")
    block = begin + "\n" + schedule + " " + command + "\n" + end + "\n" if command else ""
    if starts: return "".join(lines[:starts[0]]) + block + "".join(lines[ends[0] + 1:])
    return original + ("\n" if original and not original.endswith("\n") else "") + block


# Movcud backup cron-unu eyni marker/periodla saxlayir; disk bloku hec deyismir.
def crontab_text(original, command=None):
    return _managed_cron_text(original, command, BEGIN, END, "*/15 * * * *")


# Disk monitoru ayri marker ve offset alir; backup ve diger cron setirleri byte-for-byte qalir.
def disk_crontab_text(original, command=None):
    return _managed_cron_text(original, command, DISK_BEGIN, DISK_END, "5,20,35,50 * * * *")


# Crontab oxuma xetasi bos cedvel kimi yozulmur; raw setirler hec vaxt capa verilmir.
def read_crontab():
    result = subprocess.run(["/usr/bin/crontab", "-l"], capture_output=True, timeout=15,
                            env={**os.environ, "LC_ALL": "C"})
    if result.returncode == 0: return result.stdout.decode()
    if result.returncode == 1 and b"no crontab for" in result.stderr.lower(): return ""
    raise ValueError("cannot_read_crontab")


# Hazirlanma ile yazilma arasinda administrator deyisikliyi olsa ezmir.
def replace_crontab(original, updated):
    if read_crontab() != original: raise ValueError("crontab_changed")
    subprocess.run(["/usr/bin/crontab", "-"], input=updated.encode(), stdout=subprocess.DEVNULL,
                   stderr=subprocess.DEVNULL, timeout=15, check=True)
    if read_crontab() != updated: raise ValueError("crontab_verification_failed")


# SMTP sirrlerini yalniz server prosesinde oxuyur; hec bir API/baza sorgusu ve restart yoxdur.
def smtp_configuration(recipient):
    validate_recipient(recipient)
    data = subprocess.run(["/usr/bin/docker", "inspect", "ecafe-api"], capture_output=True, timeout=20, check=True)
    env = {k.lower(): v for k, v in (entry.split("=", 1) for entry in json.loads(data.stdout)[0]["Config"]["Env"])}
    settings = {"host": env["email__smtphost"], "port": int(env["email__smtpport"]),
        "username": env["email__username"], "password": env["email__password"],
        "from": env["email__from"], "tls": env["email__securesocketoption"]}
    validate_recipient(settings["from"])
    if settings["tls"] not in {"StartTls", "SslOnConnect"} or settings["port"] not in {465, 587}:
        raise ValueError("secure_smtp_required")
    if not all(settings[key] for key in ("host", "username", "password")): raise ValueError("smtp_missing")
    return {"version": 1, "recipient": recipient, "smtp": settings, "enabled_at": datetime.now(timezone.utc).isoformat()}


# Kod release adini butun fayllarin hashinden yaradir; deploy-un backend qovlugundan asililiq yoxdur.
def bundle_digest(files):
    if set(files) != RUNTIME: raise ValueError("unexpected_runtime_files")
    digest = hashlib.sha256()
    for name in sorted(files):
        content = files[name]
        if not isinstance(content, str) or len(content.encode()) > 200000: raise ValueError("runtime_budget_exceeded")
        compile(content, name, "exec")
        digest.update(name.encode() + b"\0" + hashlib.sha256(content.encode()).digest())
    return digest.hexdigest()


# Yalniz yeni, qorunan backup kod qovluguna yazir; movcud release-in eyni byte oldugunu yoxlayir.
def prepare_release(files):
    digest = bundle_digest(files)
    home = Path.home()
    for path in (home / ".local", home / ".local/lib"):
        if not path.exists(): path.mkdir(mode=0o700)
        if path.is_symlink() or not path.is_dir() or path.stat().st_uid != os.geteuid() or path.stat().st_mode & 0o022:
            raise ValueError("unsafe_runtime_parent")
    root = home / ".local/lib/ecafe-backup"
    root.mkdir(mode=0o700, exist_ok=True); crypto.private_directory(root)
    release = root / digest
    release.mkdir(mode=0o700, exist_ok=True); crypto.private_directory(release)
    for name, content in files.items():
        path = release / name
        if not path.exists(): crypto.write_new(path, content.encode())
        # Kod fayllari JSON deyil; exact content, link, owner/mode ayri yoxlanir.
        info = path.lstat()
        if path.is_symlink() or not path.is_file() or info.st_uid != os.geteuid() or info.st_mode & 0o077 or path.read_bytes() != content.encode():
            raise ValueError("runtime_content_mismatch")
    return release


# Cron baslatmadan modul ve sintetik unit testleri yeni release qovlugunda yoxlanir.
def test_release(release):
    for name in ("boto3", "requests"): importlib.import_module(name)
    result = subprocess.run(["/usr/bin/python3", "-B", "-m", "unittest", "test_daily_backup", "test_one_time_backup", "test_backup_retention", "test_disk_maintenance", "test_backup_heartbeat"],
        cwd=release, capture_output=True, timeout=90)
    if result.returncode: raise ValueError("runtime_tests_failed")


# Cron emrinde yalniz sabit executable ve hashli kod yolu olur; secret/recipient yoxdur.
def cron_command(release):
    if not re.fullmatch(r"/home/deploy/\.local/lib/ecafe-backup/[0-9a-f]{64}", release.as_posix()):
        raise ValueError("unexpected_runtime_path")
    return ("PATH=/usr/local/bin:/usr/bin:/bin /usr/bin/nice -n 10 /usr/bin/timeout --signal=TERM --kill-after=60s 1950s "
            "/usr/bin/python3 -B " + (release / "daily_backup.py").as_posix() + " tick >/dev/null 2>&1")


# Ayri disk komandasi hard timeout ve nice ile isleyir; backup prosesi/cron-u restart edilmir.
def disk_cron_command(release):
    if not re.fullmatch(r"/home/deploy/\.local/lib/ecafe-backup/[0-9a-f]{64}", release.as_posix()):
        raise ValueError("unexpected_runtime_path")
    return ("PATH=/usr/local/bin:/usr/bin:/bin /usr/bin/nice -n 10 /usr/bin/timeout --signal=TERM --kill-after=30s 360s "
            "/usr/bin/python3 -B " + (release / "disk_maintenance.py").as_posix() + " tick >/dev/null 2>&1")


# Disk cron ilk real dar-scope cleanup ve test SMTP tesdiqinden sonra acilir; backup sinagi istemir.
def ensure_disk_ready(state, now):
    if (state.get("cleanup_status") != "completed" or state.get("inventory_unchanged") is not True or
        not state.get("cleanup_attempted_at") or now - daily.timestamp(state["cleanup_attempted_at"]) > timedelta(hours=2)):
        raise ValueError("recent_safe_cleanup_required")
    if not state.get("last_disk_alert_test_at") or now - daily.timestamp(state["last_disk_alert_test_at"]) > timedelta(hours=2):
        raise ValueError("recent_disk_alert_test_required")


# Ilk real upload ve test-mail yaxin vaxtda ugurlu olmayibsa avtomatika acilmir.
def ensure_ready_to_enable(state, now):
    if state.get("status") != "uploaded" or not state.get("last_success_at") or now - daily.timestamp(state["last_success_at"]) > timedelta(hours=2):
        raise ValueError("successful_first_backup_required")
    if not state.get("last_alert_test_at") or now - daily.timestamp(state["last_alert_test_at"]) > timedelta(hours=2):
        raise ValueError("recent_alert_test_required")


# Cron daemon-u aktiv/bootda enabled olmadan fayl yazilmasi islek cedvel sayilmir.
def verify_cron_daemon():
    for condition in ("is-active", "is-enabled"):
        result = subprocess.run(["/usr/bin/systemctl", condition, "cron"], capture_output=True, timeout=15)
        if result.returncode: raise ValueError("cron_daemon_not_ready")


# Gizli URL-ni testlerden sonra yazir; schedule lock altinda yalniz backup runtime-i yenilenir.
def install_heartbeat(root, release, url):
    daily.heartbeat.validate_url(url)
    test_release(release)
    verify_cron_daemon()
    with daily.schedule_lock(root):
        original = read_crontab()
        if BEGIN not in original:
            raise ValueError("active_daily_schedule_required")
        updated = crontab_text(original, cron_command(release))
        path = root / daily.heartbeat.CONFIG_NAME
        config = {"version": 1, "url": url, "enabled_at": datetime.now(timezone.utc).isoformat()}
        if path.exists() or path.is_symlink():
            previous = daily.private_json(path)
            if previous.get("url") != url or previous.get("version") != 1:
                raise ValueError("existing_heartbeat_requires_review")
            daily.timestamp(previous["enabled_at"])
        else:
            crypto.write_new(path, (json.dumps(config) + "\n").encode())
        replace_crontab(original, updated)
    return {"status": "heartbeat_installed_waiting_for_fresh_upload", "backup_started": False,
            "signal_sent": False, "runtime_tests_passed": True, "application_restarted": False}


# Movcud 0600 URL-ni server daxilinde tekrar istifade edir; sirr ve ilk enabled_at deyismir.
def upgrade_heartbeat(root, release):
    config = daily.private_json(root / daily.heartbeat.CONFIG_NAME)
    if config.get("version") != 1:
        raise ValueError("invalid_heartbeat_config")
    result = install_heartbeat(root, release, config["url"])
    result["status"] = "heartbeat_runtime_upgraded"
    return result


# Hazirlama, test, yoxlama ve aktivlesdirme ayridir; ilk iki test kecmeden cron acilmir.
def execute(payload):
    if os.name != "posix" or Path.home() != Path("/home/deploy"): raise ValueError("deploy_linux_required")
    os.umask(0o077)
    root = Path.home() / ".config/ecafe-backup"; crypto.private_directory(root)
    release = prepare_release(payload["files"])
    operation = payload["operation"]
    if operation == "heartbeat-prepare":
        test_release(release)
        return {"status": "heartbeat_prepared_not_enabled", "runtime_tests_passed": True,
                "backup_started": False, "signal_sent": False, "cron_changed": False}
    if operation == "heartbeat-install":
        return install_heartbeat(root, release, payload["credentials"]["url"])
    if operation == "heartbeat-upgrade":
        return upgrade_heartbeat(root, release)
    if operation == "heartbeat-status":
        with daily.schedule_lock(root):
            path = root / daily.heartbeat.CONFIG_NAME
            configured = path.exists()
            if configured:
                daily.heartbeat.validate_url(daily.private_json(path)["url"])
            state = daily.private_json(root / "schedule-state.json") if (root / "schedule-state.json").exists() else {}
            record = state.get("heartbeat", {})
            cron = read_crontab()
            return {"configured": configured, "runtime_active": cron_command(release) in cron,
                    "last_signal_status": record.get("status"), "last_signal_at": record.get("accepted_at"),
                    "backup_started": False}
    if operation == "heartbeat-check":
        result = subprocess.run(["/usr/bin/python3", "-B", str(release / "daily_backup.py"), operation],
                                capture_output=True, timeout=30)
        if result.returncode:
            raise ValueError("heartbeat_check_not_confirmed")
        safe = json.loads(result.stdout)
        if safe.get("status") not in {"not_configured", "waiting_for_fresh_daily_upload", "accepted",
                                      "already_accepted", "retry_deferred", "delivery_failed", "busy_existing_job"}:
            raise ValueError("invalid_heartbeat_receipt")
        return safe
    if operation in {"disk-check", "disk-clean-now", "disk-alert-test"}:
        mode = operation.removeprefix("disk-")
        result = subprocess.run(["/usr/bin/python3", "-B", str(release / "disk_maintenance.py"), mode],
            capture_output=True, timeout=330)
        try: safe = json.loads(result.stdout)
        except Exception: raise ValueError("invalid_disk_receipt") from None
        if result.returncode: raise ValueError("disk_operation_not_confirmed")
        return safe
    if operation in {"disk-prepare", "disk-enable", "disk-disable", "disk-status"}:
        original = read_crontab()
        if operation == "disk-status":
            state = daily.private_json(root / "disk-maintenance-state.json") if (root / "disk-maintenance-state.json").exists() else {}
            return {"enabled": DISK_BEGIN in original, "last_sample_at": state.get("last_sample_at"),
                "disk_level": state.get("disk_level"), "cleanup_status": state.get("cleanup_status"),
                "free_gib": round(state["sample"]["free_bytes"] / 1024**3, 2) if state.get("sample") else None,
                "last_alert_status": state.get("last_alert_status"),
                "last_disk_alert_test_at": state.get("last_disk_alert_test_at"),
                "inventory_unchanged": state.get("inventory_unchanged"),
                "monitor_interval_minutes": 15, "cleanup_time": "03:50 Asia/Baku"}
        if operation == "disk-disable":
            replace_crontab(original, disk_crontab_text(original))
            return {"status": "disk_monitor_disabled", "backup_schedule_unchanged": True}
        test_release(release); verify_cron_daemon()
        checked = subprocess.run(["/usr/bin/python3", "-B", str(release / "disk_maintenance.py"), "check"],
            capture_output=True, timeout=60)
        if checked.returncode or json.loads(checked.stdout).get("status") != "checked_no_cleanup":
            raise ValueError("disk_preflight_failed")
        if operation == "disk-prepare":
            return {"status": "disk_prepared_not_enabled", "linux_tests_passed": True,
                    "backup_schedule_unchanged": True, "cleanup_started": False}
        ensure_disk_ready(daily.private_json(root / "disk-maintenance-state.json"), datetime.now(timezone.utc))
        replace_crontab(original, disk_crontab_text(original, disk_cron_command(release)))
        return {"status": "disk_monitor_enabled", "backup_schedule_unchanged": True,
            "monitor_interval_minutes": 15, "cleanup_time": "03:50 Asia/Baku", "minimum_cache_age_hours": 168}
    if operation == "retention-account":
        credentials, _ = daily.backup.b2.read_private_record(root)
        auth = daily.backup.b2.authorize(credentials["key_id"], credentials["application_key"])
        daily.backup.b2.verify_upload_authority(auth)
        installed = root / "monthly-retention.json"
        verified = False
        if installed.exists():
            import backup_retention as retention
            record = daily.private_json(installed)
            monthly_auth = daily.backup.b2.authorize(record["key_id"], record["application_key"])
            if retention.verify_authority(monthly_auth) != auth["accountId"]: raise ValueError("monthly_account_mismatch")
            verified = True
        return {"status": "verified", "account_id": auth["accountId"], "retention_verified": verified}
    if operation == "retention-install":
        import backup_retention as retention
        # Yalniz dar yeni acar SSH-den gelir; admin/master bu operasiyaya gonderilmir.
        credentials = payload["credentials"]
        auth = daily.backup.b2.authorize(credentials["key_id"], credentials["application_key"])
        account = retention.verify_authority(auth)
        upload, _ = daily.backup.b2.read_private_record(root)
        upload_auth = daily.backup.b2.authorize(upload["key_id"], upload["application_key"])
        daily.backup.b2.verify_upload_authority(upload_auth)
        if account != upload_auth["accountId"]: raise ValueError("retention_account_mismatch")
        path = root / "monthly-retention.json"
        record = {"key_id": credentials["key_id"], "application_key": credentials["application_key"],
            "expires_at_utc": datetime.fromtimestamp(auth["applicationKeyExpirationTimestamp"] / 1000, timezone.utc).isoformat()}
        if path.exists():
            old = daily.private_json(path)
            if old["key_id"] != record["key_id"]: raise ValueError("existing_retention_key_requires_rotation")
        else: crypto.write_new(path, (json.dumps(record) + "\n").encode())
        return {"status": "retention_key_installed", "capabilities": sorted(retention.CAPABILITIES),
                "prefix": retention.MONTHLY_PREFIX, "master_stored": False}
    if operation == "prepare":
        validate_recipient(payload["recipient"])
        backup_record, _ = daily.backup.b2.read_private_record(root)
        if daily.timestamp(backup_record["expires_at_utc"]) <= datetime.now(timezone.utc) + timedelta(days=7):
            raise ValueError("renew_upload_key_first")
        if shutil.disk_usage(root).free < 7 * 1024**3: raise ValueError("insufficient_disk_space")
        test_release(release)
        config_path = root / "schedule-config.json"
        if config_path.exists():
            config = daily.private_json(config_path)
            if config["recipient"] != payload["recipient"]: raise ValueError("recipient_changed_requires_review")
        else: crypto.write_new(config_path, (json.dumps(smtp_configuration(payload["recipient"])) + "\n").encode())
        # Aktivlesdirmeden evvel crontab oxuma icazesi de tesdiqlenir.
        read_crontab()
        verify_cron_daemon()
        return {"status": "prepared_not_enabled", "schedule": "04:15 Asia/Baku", "runtime_tested": True}
    if operation in {"alert-test", "run-now", "check"}:
        result = subprocess.run(["/usr/bin/python3", "-B", str(release / "daily_backup.py"), operation],
            capture_output=True, timeout=1950 if operation == "run-now" else 60)
        try: safe = json.loads(result.stdout)
        except Exception: raise ValueError("invalid_scheduler_receipt") from None
        if result.returncode: raise ValueError("scheduler_operation_failed")
        return safe
    original = read_crontab()
    if operation == "enable":
        state = daily.private_json(root / "schedule-state.json")
        now = datetime.now(timezone.utc)
        ensure_ready_to_enable(state, now)
        test_release(release)
        verify_cron_daemon()
        updated = crontab_text(original, cron_command(release))
        replace_crontab(original, updated)
        return {"status": "enabled", "schedule": "04:15 Asia/Baku", "monitor_interval_minutes": 15,
                "application_restarted": False, "unrelated_cron_preserved": True}
    if operation == "disable":
        replace_crontab(original, crontab_text(original))
        return {"status": "disabled", "backups_deleted": False}
    if operation == "status":
        state = daily.private_json(root / "schedule-state.json") if (root / "schedule-state.json").exists() else {}
        return {"enabled": BEGIN in original, "status": state.get("status", "not_run"),
            "last_success_at": state.get("last_success_at"), "last_alert_test_at": state.get("last_alert_test_at"),
            "local_ciphertext_removed": state.get("local_ciphertext_removed"),
            "monthly_status": state.get("monthly_status"), "monthly_month": state.get("monthly_month"),
            "retention_status": state.get("retention_status"),
            "failure": daily.backup.sanitize_failure(state["failure"]) if isinstance(state.get("failure"), dict) else None,
            "monthly_failure": daily.backup.sanitize_failure(state["monthly_failure"]) if isinstance(state.get("monthly_failure"), dict) else None,
            "upload_attempts": state.get("upload_attempts") if type(state.get("upload_attempts")) is int and 1 <= state["upload_attempts"] <= daily.backup.UPLOAD_ATTEMPTS else None,
            "schedule": "04:15 Asia/Baku", "monitor_interval_minutes": 15}
    raise ValueError("unsupported_operation")


if __name__ == "__main__":
    try:
        raw = sys.stdin.buffer.read(2 * 1024**2 + 1)
        if len(raw) > 2 * 1024**2: raise ValueError("payload_too_large")
        print(json.dumps(execute(json.loads(raw))))
    except Exception as error:
        # Hech bir exception metni, raw SMTP cavabi ve ya traceback terminala verilmir.
        print(json.dumps({"status": "setup_failed", "error_type": type(error).__name__}))
        raise SystemExit(1)
