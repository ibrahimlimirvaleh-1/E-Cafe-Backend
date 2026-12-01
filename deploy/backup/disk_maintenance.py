"""Local-only, age-scoped Docker build-cache GC and independent disk alerts."""

import argparse
import contextlib
from datetime import datetime, timedelta, timezone
import json
import os
from pathlib import Path
import re
import shutil
import subprocess

import backup_crypto as crypto
import daily_backup as shared

UTC = timezone.utc
GIB = 1024**3
WARNING, CRITICAL, RECOVERY = 9 * GIB, 7 * GIB, 10 * GIB
STATE = "disk-maintenance-state.json"
DOCKER = ("/usr/bin/docker", "--host", "unix:///var/run/docker.sock")
PRUNE_LEGACY = ("builder", "prune", "--force", "--filter", "until=168h", "--keep-storage", "8GB")
PRUNE_BUILDX = ("builder", "prune", "--builder", "default", "--force", "--filter", "until=168h", "--reserved-space", "8GB")
INSPECT = '{"id":{{json .Id}},"started_at":{{json .State.StartedAt}},"running":{{json .State.Running}}}'


# UTC 23:50 Baki 03:50-dir; vaxti kecmis son slot rebootdan sonra bir defe icra oluna biler.
def cleanup_slot(now):
    now = now.astimezone(UTC)
    candidate = now.replace(hour=23, minute=50, second=0, microsecond=0)
    return candidate if now >= candidate else candidate - timedelta(days=1)


# CLI write emri iki exact cache-prune variantindan biri olmalidir; user arqumenti/shell yoxdur.
def docker_call(arguments, timeout=30):
    args = tuple(arguments)
    reads = {("builder", "prune", "--help"), ("buildx", "inspect", "default"), ("context", "inspect", "default"),
             ("ps", "-aq", "--no-trunc"), ("image", "ls", "-q", "--no-trunc"), ("volume", "ls", "-q")}
    inspect_read = len(args) == 4 and args[:3] == ("inspect", "--format", INSPECT) and re.fullmatch(r"[0-9a-f]{64}", args[3])
    if args not in reads and args not in {PRUNE_LEGACY, PRUNE_BUILDX} and not inspect_read:
        raise ValueError("unapproved_docker_command")
    if any(os.environ.get(key) for key in ("DOCKER_HOST", "DOCKER_CONTEXT", "BUILDX_BUILDER", "BUILDKIT_HOST")):
        raise ValueError("docker_override_not_allowed")
    result = subprocess.run([*DOCKER, *args], stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
                            timeout=timeout, check=False)
    if result.returncode or len(result.stdout) > 4 * 1024**2: raise ValueError("local_docker_operation_failed")
    return result.stdout


# Hem daemon, hem default buildx builder lokal olmalidir; remote builder ve --all fallback yoxdur.
def approved_prune_command():
    context = json.loads(docker_call(["context", "inspect", "default"]))
    if len(context) != 1 or context[0]["Endpoints"]["docker"]["Host"] != "unix:///var/run/docker.sock":
        raise ValueError("local_default_context_required")
    help_text = docker_call(["builder", "prune", "--help"]).decode()
    if "--filter" not in help_text or "--force" not in help_text: raise ValueError("unsupported_prune_flags")
    if "--reserved-space" in help_text and "--builder" in help_text:
        # Qurasdirilmis buildx inspect JSON format vermir; yalniz iki public metadata setri secilir.
        metadata = docker_call(["buildx", "inspect", "default"]).decode().splitlines()
        drivers = [line.split(":", 1)[1].strip() for line in metadata if line.strip().startswith("Driver:")]
        endpoints = [line.split(":", 1)[1].strip() for line in metadata if line.strip().startswith("Endpoint:")]
        if drivers != ["docker"] or endpoints != ["default"]: raise ValueError("local_default_builder_required")
        return PRUNE_BUILDX
    if "--keep-storage" in help_text and "--builder" not in help_text: return PRUNE_LEGACY
    raise ValueError("unsupported_prune_flags")


# Yalniz ID/start/running ve inventory adlari oxunur; env, volume contents ve backup fayllari oxunmur.
def inventory_snapshot():
    identifiers = docker_call(["ps", "-aq", "--no-trunc"]).decode().split()
    if len(identifiers) > 256: raise ValueError("inventory_budget")
    containers = {}
    for identifier in identifiers:
        if not re.fullmatch(r"[0-9a-f]{64}", identifier): raise ValueError("invalid_container_id")
        containers[identifier] = json.loads(docker_call(["inspect", "--format", INSPECT, identifier]))
    return {"containers": containers,
            "images": sorted(set(docker_call(["image", "ls", "-q", "--no-trunc"]).decode().split())),
            "volumes": sorted(set(docker_call(["volume", "ls", "-q"]).decode().split()))}


# Backup staging ile eyni filesystem-in saylarini alir; runs/ veya DB fayllarina baxmir.
def disk_sample(root):
    usage = shutil.disk_usage(root)
    return {"free_bytes": usage.free, "total_bytes": usage.total}


# Hysteresis 9/7 GiB warning/critical ve 10 GiB recovery ile dalgalanmada mail spamini azaldir.
def disk_level(free, previous="normal"):
    if free < CRITICAL: return "critical"
    if free < WARNING or (previous != "normal" and free < RECOVERY): return "warning"
    return "normal"


# Alert-e yalniz fixed numeric disk sahesi gedir; path, exception ve credential daxil edilmir.
def alert_details(sample):
    return {**sample, "warning_bytes": WARNING, "critical_bytes": CRITICAL, "recovery_bytes": RECOVERY}


# Eyni incident ucun gunde bir warning, severity deyisende critical ve sonra bir recovery gonderir.
def observe_space(config, state, sample, now, sender=None):
    previous = state.get("disk_level", "normal")
    level = disk_level(sample["free_bytes"], previous)
    state.update(disk_level=level, sample=sample, last_sample_at=now.isoformat())
    send = sender or (lambda cfg, event, at: shared.send_alert(cfg, event, at, details=alert_details(sample)))
    if level != "normal":
        if not state.get("disk_incident"): state["disk_incident"] = now.isoformat()
        shared.notify(config, state, "disk_space_" + level, state["disk_incident"] + ":" + now.date().isoformat(), now, send)
    else:
        if previous != "normal" and state.get("disk_incident"):
            state["pending_recovery"] = state["disk_incident"]
            state.pop("disk_incident", None)
        if state.get("pending_recovery") and shared.notify(config, state, "disk_space_recovered", state["pending_recovery"], now, send):
            state.pop("pending_recovery", None)


# Schedule lock sonra backup lock alinmalidir; manual/cron backup mesguldursa temizleme skip edilir.
@contextlib.contextmanager
def backup_idle(root):
    with shared.schedule_lock(root):
        with shared.schedule_lock(root, "backup.lock"):
            yield


# Her gun bir cleanup; disk azdirsa en cox 6 saatdan bir eyni dar filterle elave cehd edilir.
def cleanup_due(state, sample, now):
    attempted = state.get("cleanup_attempted_at")
    if state.get("cleanup_slot") != cleanup_slot(now).isoformat(): return True
    return (sample["free_bytes"] < WARNING and attempted is not None and
            now - shared.timestamp(attempted) >= timedelta(hours=6))


# Yalniz engine cache prune cagirir; before/after inventory deyiserse bunu ayri qeyri-mueyyen status edir.
def prune_old_cache(root, state, now):
    state["inventory_unchanged"] = None
    try:
        with backup_idle(root):
            command = approved_prune_command()
            before = inventory_snapshot()
            state.update(cleanup_status="running", cleanup_attempted_at=now.isoformat(),
                         cleanup_slot=cleanup_slot(now).isoformat())
            shared.save_state(root, state, STATE)
            docker_call(command, timeout=180)
            after = inventory_snapshot()
            state["inventory_unchanged"] = before == after
            state["cleanup_status"] = "completed" if before == after else "inventory_changed_during_cleanup"
            state["cleanup_finished_at"] = datetime.now(UTC).isoformat()
    except BlockingIOError:
        state["cleanup_status"] = "deferred_backup_busy"
    except Exception:
        state.update(cleanup_status="cleanup_not_confirmed", cleanup_attempted_at=now.isoformat(),
                     cleanup_slot=cleanup_slot(now).isoformat())


# Check readonly disk no-prune-dir; tick/clean-now-dan basqa hec bir komanda cleanup etmir.
def perform(root, config, state, now, command="tick", sender=None):
    sample = disk_sample(root)
    if command == "alert-test":
        (sender or (lambda cfg, event, at: shared.send_alert(cfg, event, at, details=alert_details(sample))))(config, "disk_maintenance_test", now)
        state["last_disk_alert_test_at"] = now.isoformat()
        shared.save_state(root, state, STATE)
        return {"status": "test_message_accepted_by_smtp", "cleanup_started": False}
    if command == "check":
        approved_prune_command()
        return {"status": "checked_no_cleanup", "disk_level": disk_level(sample["free_bytes"]),
                "free_gib": round(sample["free_bytes"] / GIB, 2), "cleanup_due": cleanup_due(state, sample, now)}
    if command not in {"tick", "clean-now"}: raise ValueError("invalid_disk_operation")
    observe_space(config, state, sample, now, sender)
    if state.get("cleanup_status") == "running": state["cleanup_status"] = "cleanup_not_confirmed"
    if command == "clean-now" or cleanup_due(state, sample, now):
        prune_old_cache(root, state, now)
        observe_space(config, state, disk_sample(root), now, sender)
    if state.get("cleanup_status") in {"cleanup_not_confirmed", "inventory_changed_during_cleanup"}:
        shared.notify(config, state, "docker_cache_cleanup_failed", state.get("cleanup_slot", now.date().isoformat()), now, sender)
    shared.save_state(root, state, STATE)
    return {"status": "monitored", "disk_level": state["disk_level"], "free_gib": round(state["sample"]["free_bytes"] / GIB, 2),
            "cleanup_status": state.get("cleanup_status"), "inventory_unchanged": state.get("inventory_unchanged"),
            "backup_started": False, "backup_files_deleted": False}


# Private state ve SMTP ayari xaricinde secret oxumur; disk state lock backup lock-dan ayridir.
def main(command):
    if os.name != "posix": raise ValueError("linux_required")
    os.umask(0o077)
    root = Path.home() / ".config/ecafe-backup"; crypto.private_directory(root)
    with shared.schedule_lock(root, "disk-maintenance.lock"):
        config = shared.private_json(root / "schedule-config.json")
        state = shared.private_json(root / STATE) if (root / STATE).exists() else {}
        return perform(root, config, state, datetime.now(UTC), command)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=("tick", "check", "clean-now", "alert-test"))
    args = parser.parse_args()
    try: print(json.dumps(main(args.command)))
    except BlockingIOError: print(json.dumps({"status": "busy_existing_disk_job", "cleanup_started": False}))
    except Exception:
        print(json.dumps({"status": "disk_maintenance_failed", "details_withheld": True}))
        raise SystemExit(1)
