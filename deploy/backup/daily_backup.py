"""Daily encrypted backup and independent SMTP alerts; no application writes/restarts."""

import argparse
import contextlib
from datetime import datetime, timedelta, timezone
from email.message import EmailMessage
import hashlib
import json
import os
from pathlib import Path
import re
import signal
import smtplib
import ssl
import stat
import tempfile

import backup_crypto as crypto
import one_time_backup as backup
import backup_retention as retention
import backup_heartbeat as heartbeat

UTC = timezone.utc
HOUR, MINUTE = 0, 15  # 04:15 Asia/Baku; UTC avoids host/DST ambiguity.
RUN_ID = re.compile(r"[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}")
EVENTS = {"backup_failed", "backup_interrupted", "backup_stale", "upload_key_expiring", "backup_recovered", "alert_test",
          "monthly_backup_failed", "monthly_retention_failed", "monthly_key_expiring"}
EVENTS.update({"disk_space_warning", "disk_space_critical", "disk_space_recovered",
               "docker_cache_cleanup_failed", "disk_maintenance_test"})


# Vaxtlar yalniz timezone-li UTC formatinda oxunur; yanlis state fail-closed olur.
def timestamp(value):
    parsed = datetime.fromisoformat(value)
    if parsed.tzinfo is None: raise ValueError("timezone_required")
    return parsed.astimezone(UTC)


# Son catmis 04:15 Baki slotunu tapir; rebootdan sonra buraxilmis gunun isi bir defe icra olunur.
def due_slot(now):
    now = now.astimezone(UTC)
    due = now.replace(hour=HOUR, minute=MINUTE, second=0, microsecond=0)
    return due if now >= due else due - timedelta(days=1)


# Qorunan JSON faylini link izlemeyen FD ile oxuyur; xetalara deyerleri daxil etmir.
def private_json(path):
    fd = os.open(path, os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0))
    with os.fdopen(fd, "rb") as source:
        info = os.fstat(source.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1: raise ValueError("unsafe_private_file")
        if os.name == "posix" and (info.st_uid != os.geteuid() or stat.S_IMODE(info.st_mode) != 0o600):
            raise ValueError("unsafe_private_permissions")
        raw = source.read(1024 * 1024 + 1)
    if len(raw) > 1024 * 1024: raise ValueError("private_file_too_large")
    return json.loads(raw)


# State-i atomik 0600 yazir; yarim fayl, symlink ve basqa hesabin qovluguna yazmir.
def save_state(root, state, name="schedule-state.json"):
    if name not in {"schedule-state.json", "disk-maintenance-state.json"}: raise ValueError("invalid_state_name")
    crypto.private_directory(root)
    target = root / name
    if target.exists() or target.is_symlink(): private_json(target)
    fd, temporary = tempfile.mkstemp(prefix=".schedule-", dir=root)
    try:
        with os.fdopen(fd, "wb") as output:
            if os.name == "posix": os.fchmod(output.fileno(), 0o600)
            output.write((json.dumps(state) + "\n").encode())
            output.flush(); os.fsync(output.fileno())
        os.replace(temporary, target)
        if os.name == "posix":
            directory = os.open(root, os.O_RDONLY | os.O_DIRECTORY)
            try: os.fsync(directory)
            finally: os.close(directory)
    finally:
        Path(temporary).unlink(missing_ok=True)


# Saatbasina bir gonderme cehdi ve ugurlu hadiseye bir mesaj limiti spam-i azaldir.
def notify(config, state, event, slot, now, sender=None):
    if event not in EVENTS: raise ValueError("invalid_alert_event")
    event_id = event + ":" + slot
    alerts = state.setdefault("alerts", {})
    record = alerts.get(event_id, {})
    if record.get("sent"): return True
    if record.get("attempted_at") and now - timestamp(record["attempted_at"]) < timedelta(hours=1): return False
    record = {"attempted_at": now.isoformat(), "sent": False}
    alerts[event_id] = record
    try:
        (sender or send_alert)(config, event, now)
        record["sent"] = True
        state["last_alert_status"] = "accepted_by_smtp"
        return True
    except Exception:
        # SMTP response, username ve parol state/log/email-e daxil edilmir.
        state["last_alert_status"] = "delivery_failed"
        return False


# TLS mecburidir; login yalniz sertifikat yoxlanisindan sonra, proqramdan ayri SMTP ile edilir.
def send_alert(config, event, now, details=None):
    if event not in EVENTS: raise ValueError("invalid_alert_event")
    detail_text = ""
    if details is not None:
        allowed = {"free_bytes", "total_bytes", "warning_bytes", "critical_bytes", "recovery_bytes"}
        if set(details) - allowed or any(type(value) is not int or not 0 <= value < 2**63 for value in details.values()):
            raise ValueError("invalid_alert_details")
        detail_text = "\n" + "\n".join(key + ": " + format(value / 1024**3, ".2f") + " GiB" for key, value in details.items()) + "\n"
    smtp = config["smtp"]
    message = EmailMessage()
    message["From"] = smtp["from"]
    message["To"] = config["recipient"]
    message["Subject"] = "[ECafe backup] " + event.replace("_", " ")
    message.set_content("Event: " + event + "\nTime (UTC): " + now.isoformat() +
        "\nDaily schedule: 04:15 Asia/Baku.\n" +
        "No passwords, database rows or private configuration are included.\n" +
        ("This is a deliberate notification test; no backup failure occurred.\n" if event in {"alert_test", "disk_maintenance_test"} else
         "Review the private server backup status. Upload acknowledgement is not a restore test.\n") + detail_text)
    context = ssl.create_default_context()
    if smtp["tls"] == "SslOnConnect":
        client = smtplib.SMTP_SSL(smtp["host"], smtp["port"], timeout=20, context=context)
    elif smtp["tls"] == "StartTls":
        client = smtplib.SMTP(smtp["host"], smtp["port"], timeout=20)
    else: raise ValueError("tls_required")
    with client:
        client.ehlo()
        if smtp["tls"] == "StartTls":
            client.starttls(context=context); client.ehlo()
        client.login(smtp["username"], smtp["password"])
        if client.send_message(message): raise ValueError("recipient_refused")


# JSON receipt ve exact daily prefiksi tam tesdiqlenmedikce ugur hesab edilmir.
def validate_receipt(receipt):
    run = receipt.get("run_id", "")
    if not isinstance(run, str) or not RUN_ID.fullmatch(run): raise ValueError("invalid_daily_receipt")
    if (receipt.get("status") != "uploaded_readback_pending" or receipt.get("bucket") != backup.b2.BUCKET or
        receipt.get("scheduled") is not True or receipt.get("plaintext_staging_removed") is not True or
        receipt.get("object_name") != backup.b2.PREFIX + "daily/" + run + "/backup.tar.gz.age" or
        type(receipt.get("ciphertext_bytes")) is not int or not 0 < receipt["ciphertext_bytes"] <= backup.MAX_ARCHIVE or
        not re.fullmatch(r"[0-9a-f]{64}", receipt.get("sha256", ""))):
        raise ValueError("invalid_daily_receipt")
    timestamp(receipt["finished_at_utc"])
    return run


# Yalniz bu ugurlu daily run-in ciphertext-ini temizleyir; manual/offsite/kohne nuxseler silinmir.
def cleanup_uploaded(root, receipt):
    run = validate_receipt(receipt)
    runs = root / "runs"; destination = runs / run
    crypto.private_directory(runs); crypto.private_directory(destination)
    stored = private_json(destination / "receipt.json")
    if stored != receipt: raise ValueError("receipt_changed")
    cipher = destination / "backup.tar.gz.age"
    info = cipher.lstat()
    if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or info.st_size != receipt["ciphertext_bytes"]:
        raise ValueError("ciphertext_changed")
    if os.name == "posix" and (info.st_uid != os.geteuid() or stat.S_IMODE(info.st_mode) != 0o600):
        raise ValueError("unsafe_ciphertext_permissions")
    if backup.digest(cipher) != receipt["sha256"]: raise ValueError("ciphertext_changed")
    cipher.unlink()


# Backup yalniz bir gunluk slot ucun bir defe baslayir; vaxt limiti ve error sirr vermeden saxlanir.
def run_slot(root, config, state, slot, now, executor=None):
    old_failure = state.get("status") in {"failed", "running"}
    for key in ("failure", "error_code", "failed_at", "upload_attempts"): state.pop(key, None)
    state.update(status="running", attempted_slot=slot, started_at=now.isoformat())
    save_state(root, state)
    try:
        with open(os.devnull, "w") as sink, contextlib.redirect_stdout(sink), contextlib.redirect_stderr(sink):
            receipt = (executor or backup.execute)(kind="daily")
        validate_receipt(receipt)
        state.update(status="uploaded", success_slot=slot, last_success_at=receipt["finished_at_utc"],
            run_id=receipt["run_id"], sha256=receipt["sha256"], ciphertext_bytes=receipt["ciphertext_bytes"],
            readback_verified=False, restore_verified=False)
        attempts = receipt.get("upload_attempts")
        if type(attempts) is int and 1 <= attempts <= backup.UPLOAD_ATTEMPTS: state["upload_attempts"] = attempts
        # Ugur state-i cleanupdan evvel fsync edilir; cleanup xetasi offsite ugurunu gizletmir.
        save_state(root, state)
        month = retention.checkpoint_month(receipt)
        monthly_ready = state.get("monthly_month") == month
        if not monthly_ready:
            try:
                monthly = retention.promote_monthly(root, receipt)
                state.update(monthly_month=month, monthly_status="uploaded", monthly_run=monthly["source_run"])
                state.pop("monthly_failure", None)
                monthly_ready = True
                save_state(root, state)
            except Exception as error:
                state["monthly_status"] = "failed_ciphertext_retained"
                state["monthly_failure"] = backup.failure_details(error)
                notify(config, state, "monthly_backup_failed", month, now)
        try:
            if monthly_ready: cleanup_uploaded(root, receipt)
            state["local_ciphertext_removed"] = monthly_ready
        except Exception:
            state["local_ciphertext_removed"] = False
        if old_failure: notify(config, state, "backup_recovered", slot, now)
    except Exception as error:
        state.update(status="failed", error_code="backup_not_confirmed", failure=backup.failure_details(error),
                     failed_at=datetime.now(UTC).isoformat())
        save_state(root, state)
        notify(config, state, "backup_failed", slot, now)
    save_state(root, state)


# Eyni hostda manual backup ve cron paralelliyini ayri schedule lock ve backup-in oz lock-u qoruyur.
def tick(root, config, state, now, force=False, check_only=False, executor=None):
    slot_time = due_slot(now); slot = slot_time.isoformat()
    if state.get("status") == "running":
        state.update(status="failed", error_code="previous_run_interrupted")
        notify(config, state, "backup_interrupted", state["attempted_slot"], now)
    if force or (not check_only and slot_time >= timestamp(config["enabled_at"]) and state.get("attempted_slot") != slot):
        run_slot(root, config, state, slot, now, executor)
    # Backup uzun cekende yeni real vaxtdan istifade olunur; failed/manual/kohne run siqnal yaratmir.
    heartbeat_result = heartbeat.deliver_latest(root, state, datetime.now(UTC))
    if state.get("status") == "failed":
        event = "backup_interrupted" if state.get("error_code") == "previous_run_interrupted" else "backup_failed"
        notify(config, state, event, state["attempted_slot"], now)
    baseline = timestamp(state.get("last_success_at") or config["enabled_at"])
    if now - baseline > timedelta(hours=30): notify(config, state, "backup_stale", baseline.date().isoformat(), now)
    # Upload acari 7 gunden az qalanda movcud security policy backup-i dayandirir; 14 gun once xeber verilir.
    credentials, _ = backup.b2.read_private_record(root)
    if timestamp(credentials["expires_at_utc"]) - now < timedelta(days=14):
        notify(config, state, "upload_key_expiring", timestamp(credentials["expires_at_utc"]).date().isoformat(), now)
    # Tam 6 ayin expiry-si saatbasina yoxlanir; yalniz check emri delete etmir.
    previous = state.get("retention_checked_at")
    if check_only or not previous or now - timestamp(previous) >= timedelta(hours=1):
        attempted = state.get("retention_attempted_at")
        if check_only or not attempted or now - timestamp(attempted) >= timedelta(hours=1):
            state["retention_attempted_at"] = now.isoformat()
            try:
                outcome = retention.collect_expired(root, now, apply=not check_only)
                state["retention_status"] = outcome["status"]
                if not check_only: state["retention_checked_at"] = now.isoformat()
                state["retention_deleted"] = outcome["deleted"]
                if outcome["key_expiring"]: notify(config, state, "monthly_key_expiring", now.strftime("%Y-%m"), now)
            except Exception:
                state["retention_status"] = "failed_no_manual_access"
                notify(config, state, "monthly_retention_failed", now.date().isoformat(), now)
    save_state(root, state)
    return {"status": state.get("status", "waiting"), "last_alert_status": state.get("last_alert_status", "ok"),
            "monthly_status": state.get("monthly_status"), "retention_status": state.get("retention_status"),
            "heartbeat_status": heartbeat_result["status"],
            "scheduled_time": "04:15 Asia/Baku", "production_restarted": False}


# POSIX lock faylinin sahibi/tipi/icazesi yoxlanir; basqa proses isleyirse yeni backup baslamir.
@contextlib.contextmanager
def schedule_lock(root, name="schedule.lock"):
    if name not in {"schedule.lock", "backup.lock", "disk-maintenance.lock"}: raise ValueError("invalid_lock_name")
    import fcntl
    fd = os.open(root / name, os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    with os.fdopen(fd, "wb") as lock:
        info = os.fstat(lock.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or info.st_uid != os.geteuid() or stat.S_IMODE(info.st_mode) != 0o600:
            raise ValueError("unsafe_schedule_lock")
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        yield


# CLI hech bir secret qebul etmir; config yalniz serverin 0600 faylindan gelir.
def main(command):
    root = Path.home() / ".config/ecafe-backup"
    crypto.private_directory(root)
    with schedule_lock(root):
        config = private_json(root / "schedule-config.json")
        state = private_json(root / "schedule-state.json") if (root / "schedule-state.json").exists() else {}
        now = datetime.now(UTC)
        if command == "heartbeat-check":
            outcome = heartbeat.deliver_latest(root, state, now)
            return {"status": outcome["status"], "backup_started": False}
        if command == "alert-test":
            send_alert(config, "alert_test", now)
            state["last_alert_test_at"] = now.isoformat()
            save_state(root, state)
            return {"status": "test_message_accepted_by_smtp", "backup_started": False}
        signal.signal(signal.SIGALRM, backup.time_limit)
        signal.signal(signal.SIGTERM, backup.time_limit)
        signal.alarm(1800)
        try: return tick(root, config, state, now, force=command == "run-now", check_only=command == "check")
        finally: signal.alarm(0)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=("tick", "check", "run-now", "alert-test", "heartbeat-check"))
    args = parser.parse_args()
    os.umask(0o077)
    try:
        outcome = main(args.command)
        print(json.dumps(outcome))
        raise SystemExit(0 if outcome["status"] not in {"failed", "running"} else 1)
    except BlockingIOError:
        print(json.dumps({"status": "busy_existing_job", "backup_started": False}))
    except Exception:
        print(json.dumps({"status": "scheduler_failed", "error_code": "private_details_withheld"}))
        raise SystemExit(1)
