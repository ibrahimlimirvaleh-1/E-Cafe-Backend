"""Explicit operator-approved receipt; never trusts a downloaded archive to identify itself."""

from dataclasses import dataclass
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import stat

from rotate_upload_key import BUCKET

RECIPIENT_SHA256 = "3d373d60f448646259e72165d9099fbec69b2816844d964dc5e372d3ed5db87a"
FIELDS = {"version", "run_id", "sha256", "sha1", "ciphertext_bytes", "bucket", "object_name", "file_id",
          "recipient_sha256", "finished_at_utc", "object_count", "active_file_references"}


@dataclass(frozen=True)
class BackupApproval:
    run_id: str
    sha256: str
    ciphertext_bytes: int
    recipient_sha256: str = RECIPIENT_SHA256
    sha1: str = ""
    bucket: str = ""
    object_name: str = ""
    file_id: str = ""
    object_count: int | None = None
    active_file_references: int | None = None


# Duplicate JSON acari sonradan evvelki tesdiqi eze bilmir.
def unique_fields(pairs):
    result = {}
    for key, value in pairs:
        if key in result: raise ValueError("duplicate_receipt_field")
        result[key] = value
    return result


# Yalniz sabit bucket/prefix/recipient, mehdud olcu ve exact versiya ID-si qebul edilir.
def validate_receipt(value, recipient_sha256=RECIPIENT_SHA256):
    # Yeni recipient yalnız operatorun ayrıca etibarlı kit pin-indən gəlir.
    if not isinstance(recipient_sha256,str) or not re.fullmatch("[0-9a-f]{64}",recipient_sha256):
        raise ValueError("invalid_recipient_pin")
    if not isinstance(value, dict) or set(value) != FIELDS or type(value["version"]) is not int or value["version"] != 1:
        raise ValueError("invalid_approved_receipt")
    if any(not isinstance(value[key], str) for key in ("run_id", "sha256", "sha1", "bucket", "object_name",
                                                       "file_id", "recipient_sha256", "finished_at_utc")):
        raise ValueError("invalid_approved_receipt")
    run = value["run_id"]
    if not isinstance(run, str) or not re.fullmatch(r"[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}", run):
        raise ValueError("invalid_approved_receipt")
    started = datetime.strptime(run.split("-")[0], "%Y%m%dT%H%M%SZ").replace(tzinfo=timezone.utc)
    finished = datetime.fromisoformat(value["finished_at_utc"])
    if finished.tzinfo is None or not 0 <= (finished - started).total_seconds() <= 3600:
        raise ValueError("invalid_approved_receipt")
    for field, length in (("sha256", 64), ("sha1", 40)):
        if not isinstance(value[field], str) or not re.fullmatch(r"[0-9a-f]{" + str(length) + "}", value[field]):
            raise ValueError("invalid_approved_receipt")
    if (value["bucket"] != BUCKET or value["recipient_sha256"] != recipient_sha256 or
        value["object_name"] not in {"ecafe/" + kind + "/" + run + "/backup.tar.gz.age" for kind in ("manual", "daily")} or
        not isinstance(value["file_id"], str) or not re.fullmatch(r"[A-Za-z0-9_-]{10,256}", value["file_id"]) or
        type(value["ciphertext_bytes"]) is not int or not 0 < value["ciphertext_bytes"] <= 2 * 1024**3):
        raise ValueError("invalid_approved_receipt")
    if any(type(value[key]) is not int or not 0 <= value[key] <= 10000 for key in ("object_count", "active_file_references")):
        raise ValueError("invalid_approved_receipt")
    if value["active_file_references"] > value["object_count"]: raise ValueError("invalid_approved_receipt")
    return BackupApproval(**{key: value[key] for key in BackupApproval.__dataclass_fields__})


# Receipt xaricden etibarli kanalla tesdiqlenmis hash olmadan yeni backup secile bilmir.
def load_receipt(path, expected_sha256, recipient_sha256=RECIPIENT_SHA256):
    if not path and not expected_sha256:
        if recipient_sha256 != RECIPIENT_SHA256: raise ValueError("approved_receipt_pin_required")
        return None
    if not path or not isinstance(expected_sha256, str) or not re.fullmatch(r"[0-9a-f]{64}", expected_sha256):
        raise ValueError("approved_receipt_pin_required")
    path = Path(path)
    if not path.is_absolute() or path.is_symlink(): raise ValueError("invalid_approved_receipt")
    fd = os.open(path, os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0))
    with os.fdopen(fd, "rb") as source:
        info = os.fstat(source.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or getattr(info, "st_file_attributes", 0) & 0x400:
            raise ValueError("invalid_approved_receipt")
        raw = source.read(8193)
    if len(raw) > 8192 or hashlib.sha256(raw).hexdigest() != expected_sha256:
        raise ValueError("approved_receipt_hash_mismatch")
    return validate_receipt(json.loads(raw, object_pairs_hook=unique_fields), recipient_sha256)
