"""Validate an authenticated backup stream; never execute archived config or SQL."""

import hashlib
import json
from pathlib import Path
import re
import subprocess
import tarfile
import threading

from backup_approval import BackupApproval, RECIPIENT_SHA256
import recovery_console

BACKUP_SHA256 = "567626e226c1640c6c78ab75972d6a5ca59833cfee20b3ad1d6f447a9af65780"
BACKUP_BYTES = 444049794
BACKUP_RUN = "20261130T123845Z-18554ffe"
STATIC_FILES = {"manifest.json", "database.dump", "objects.json", "roles.sql", "runtime-private.json",
    "private-releases.tar", "data-protection-keys.tar", "redis-acl.tar",
    "config/api.env", "config/docker-compose.yml", "config/docker-compose.override.yml",
    "config/Caddyfile", "config/frontend-nginx-private.conf"}
DIRECTORIES = {"objects", "config"}


# Backup adi deyil, evvel tesdiqlenmis butov ciphertext hash/olcu yoxlanir.
def verify_ciphertext(path, approval=None):
    approval = approval or BackupApproval(BACKUP_RUN, BACKUP_SHA256, BACKUP_BYTES, RECIPIENT_SHA256)
    path = Path(path)
    if path.is_symlink() or not path.is_file() or path.stat().st_size != approval.ciphertext_bytes:
        raise ValueError("wrong_backup_file")
    value = hashlib.sha256()
    with path.open("rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""): value.update(block)
    if value.hexdigest() != approval.sha256:
        raise ValueError("ciphertext_hash_mismatch")


# Hech bir tar linki, absolute/device yolu ve ya gozlenilmez script fayli qebul edilmir.
def validate_member(member):
    name = member.name
    if member.isdir() and name.rstrip("/") in DIRECTORIES:
        return name.rstrip("/")
    if not member.isfile() or member.size < 0 or member.size > 2 * 1024**3:
        raise ValueError("unsafe_archive_member")
    if name not in STATIC_FILES and not re.fullmatch(r"objects/[0-9a-f]{64}\.bin", name):
        raise ValueError("unexpected_archive_member")
    if name.startswith("objects/") and member.size > 64 * 1024**2:
        raise ValueError("object_too_large")
    return name


# Butun component hashlerini axinla yoxlayir; yalniz DB ve object byte-lari private work qovluguna yazilir.
def validate_stream(stream, payload, approval=None):
    approval = approval or BackupApproval(BACKUP_RUN, BACKUP_SHA256, BACKUP_BYTES, RECIPIENT_SHA256)
    payload = Path(payload)
    if any(payload.iterdir()): raise ValueError("payload_not_empty")
    (payload / "objects").mkdir(mode=0o700)
    observed, seen, small = {}, set(), {}
    total = 0
    with tarfile.open(fileobj=stream, mode="r|gz") as archive:
        for member in archive:
            name = validate_member(member)
            if name in seen: raise ValueError("duplicate_archive_member")
            seen.add(name)
            if member.isdir(): continue
            total += member.size
            if total > 3 * 1024**3 or len(seen) > 10000: raise ValueError("archive_budget_exceeded")
            keep_json = name in {"manifest.json", "objects.json"}
            if keep_json and member.size > 2 * 1024**2: raise ValueError("metadata_too_large")
            write = name == "database.dump" or name.startswith("objects/")
            target = (payload / name).open("xb") if write else None
            raw, size, value = bytearray(), 0, hashlib.sha256()
            try:
                with archive.extractfile(member) as source:
                    for block in iter(lambda: source.read(1024 * 1024), b""):
                        size += len(block)
                        if size > member.size: raise ValueError("archive_size_mismatch")
                        value.update(block)
                        if target: target.write(block)
                        if keep_json: raw.extend(block)
            finally:
                if target: target.close()
            if size != member.size: raise ValueError("archive_size_mismatch")
            observed[name] = {"bytes": size, "sha256": value.hexdigest()}
            if keep_json: small[name] = json.loads(raw)
    manifest = small.get("manifest.json", {})
    if manifest.get("version") != 1 or manifest.get("run_id") != approval.run_id or manifest.get("recipient_sha256") != approval.recipient_sha256:
        raise ValueError("unexpected_manifest")
    if ((approval.object_count is not None and manifest.get("object_count") != approval.object_count) or
        (approval.active_file_references is not None and manifest.get("active_file_references") != approval.active_file_references)):
        raise ValueError("approved_manifest_count_mismatch")
    expected = {}
    for entry in manifest.get("files", []):
        name = entry.get("path")
        if not isinstance(name, str) or name in expected or name == "manifest.json": raise ValueError("invalid_manifest")
        expected[name] = {"bytes": entry.get("bytes"), "sha256": entry.get("sha256")}
    if expected != {name: data for name, data in observed.items() if name != "manifest.json"}:
        raise ValueError("manifest_checksum_mismatch")
    if not STATIC_FILES <= set(observed): raise ValueError("missing_required_component")
    objects = small.get("objects.json", {}).get("objects")
    if not isinstance(objects, list) or len(objects) != manifest.get("object_count"):
        raise ValueError("object_inventory_mismatch")
    keys, paths = set(), set()
    for item in objects:
        key, relative = item.get("key"), item.get("path")
        if not isinstance(key, str) or not re.fullmatch(r"[0-9a-fA-F]{8}(?:-[0-9a-fA-F]{4}){3}-[0-9a-fA-F]{12}", key):
            raise ValueError("unsupported_object_key")
        if key in keys or relative in paths: raise ValueError("duplicate_object")
        if relative != "objects/" + hashlib.sha256(key.encode()).hexdigest() + ".bin": raise ValueError("object_path_mismatch")
        if relative not in observed or item.get("size") != observed[relative]["bytes"]: raise ValueError("object_size_mismatch")
        keys.add(key)
        paths.add(relative)
    if paths != {name for name in observed if name.startswith("objects/")}:
        raise ValueError("extra_object_data")
    with (payload / "database.dump").open("rb") as source:
        if source.read(5) != b"PGDMP": raise ValueError("invalid_postgres_dump")
    return {"manifest": manifest, "objects": objects, "files": observed}


# Parolu age oz konsolunda sorusur; decrypted tar stderr/terminala ve ya tam tar faylina yazilmir.
def decrypt_and_validate(age, identity, backup, payload, approval=None):
    with recovery_console.stderr_sink(subprocess.DEVNULL) as owner_errors:
        process = subprocess.Popen([str(age), "--decrypt", "--identity", str(identity), str(backup)],
            stdout=subprocess.PIPE, stderr=owner_errors)
        timer = threading.Timer(900, process.kill)
        timer.daemon = True
        timer.start()
        try:
            result = validate_stream(process.stdout, payload, approval)
            tail_bytes = 0
            for tail in iter(lambda: process.stdout.read(65536), b""):
                tail_bytes += len(tail)
                if tail_bytes > 1024 * 1024: raise ValueError("unexpected_archive_tail")
            if process.wait(timeout=30) != 0: raise ValueError("decryption_not_authenticated")
            return result
        except BaseException:
            process.kill()
            process.wait(timeout=30)
            raise
        finally:
            timer.cancel()
            process.stdout.close()


# Yalniz bu prosesin yeni payload qovlugundaki mehdud fayllari silir; rekursiv delete/prune yoxdur.
def cleanup_payload(payload, work):
    payload, work = Path(payload), Path(work)
    if payload.is_symlink() or payload.resolve().parent != work.resolve() or not re.fullmatch(r"payload-[0-9a-f]{32}", payload.name):
        raise ValueError("unsafe_cleanup_path")
    allowed = [payload / "database.dump"]
    objects = payload / "objects"
    if objects.is_symlink(): raise ValueError("unsafe_cleanup_directory")
    if objects.exists():
        for child in objects.iterdir():
            if not child.is_file() or child.is_symlink() or not re.fullmatch(r"[0-9a-f]{64}\.bin", child.name):
                raise ValueError("unexpected_cleanup_file")
            allowed.append(child)
    for path in allowed:
        if path.exists():
            if path.is_symlink() or not path.is_file(): raise ValueError("unsafe_cleanup_file")
            path.unlink()
    if objects.exists(): objects.rmdir()
    payload.rmdir()
