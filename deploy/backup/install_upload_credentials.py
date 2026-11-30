"""Receive a B2 key on stdin, never argv; do not authenticate or start backups."""

import datetime
import json
import os
from pathlib import Path
import re
import stat
import sys

MAX_INPUT_BYTES = 8192
BUCKET = "ecafe-backups-2026-1130"
ENDPOINT = "https://s3.us-east-005.backblazeb2.com"
PREFIX = "ecafe/"


def validate_payload(payload):
    """Yalniz gozlenilen bucket ve acarlari qebul edir; xetalara mexfi deyer qatmir."""
    fields = {"version", "bucket", "endpoint", "prefix", "key_id", "application_key"}
    if not isinstance(payload, dict) or set(payload) != fields:
        raise ValueError("invalid_fields")
    if type(payload["version"]) is not int or payload["version"] != 1:
        raise ValueError("invalid_version")
    for name, expected in [("bucket", BUCKET), ("endpoint", ENDPOINT), ("prefix", PREFIX)]:
        if payload[name] != expected:
            raise ValueError("invalid_destination")
    if not isinstance(payload["key_id"], str) or not re.fullmatch(r"[A-Za-z0-9_-]{8,256}", payload["key_id"]):
        raise ValueError("invalid_key_id")
    if not isinstance(payload["application_key"], str) or not re.fullmatch(r"[A-Za-z0-9_+/=-]{16,512}", payload["application_key"]):
        raise ValueError("invalid_application_key")
    return dict(payload)


def _check_directory(path, private):
    """Symlink, basqa sahib ve yazila bilen ortaq qovlugu redd edir; movcud icazeni deyismir."""
    info = path.lstat()
    mode = stat.S_IMODE(info.st_mode)
    if not stat.S_ISDIR(info.st_mode) or info.st_uid != os.geteuid():
        raise ValueError("unsafe_directory")
    if (private and mode != 0o700) or (not private and mode & 0o022):
        raise ValueError("unsafe_directory_mode")


def install_credentials(payload, root):
    """Linux-da yeni 0600 fayl yaradir; kohne fayla, servislere ve buluda toxunmur."""
    record = validate_payload(payload)
    if os.name != "posix":
        raise ValueError("linux_required")
    root = Path(root)
    root.parent.mkdir(mode=0o700, exist_ok=True)
    _check_directory(root.parent, private=False)
    root.mkdir(mode=0o700, exist_ok=True)
    _check_directory(root, private=True)
    record["access_verification"] = "pending"
    record["stored_at_utc"] = datetime.datetime.now(datetime.timezone.utc).isoformat()
    content = (json.dumps(record, ensure_ascii=True) + "\n").encode("ascii")
    target = root / "upload.json"
    flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW
    fd = os.open(target, flags, 0o600)
    try:
        with os.fdopen(fd, "wb") as output:
            os.fchmod(output.fileno(), 0o600)
            output.write(content)
            output.flush()
            os.fsync(output.fileno())
    except BaseException:
        target.unlink(missing_ok=True)
        raise
    return {"status": "stored", "mode": "0600", "directory_mode": "0700", "backup_started": False}


def main():
    """Standart girisden mehdud JSON oxuyur; yalniz sirrsiz netice ve ya xeta kodu cixarir."""
    try:
        raw = sys.stdin.buffer.read(MAX_INPUT_BYTES + 1)
        if len(raw) > MAX_INPUT_BYTES:
            raise ValueError("input_too_large")
        payload = json.loads(raw)
        result = install_credentials(payload, Path.home() / ".config" / "ecafe-backup")
    except FileExistsError:
        result = {"status": "error", "code": "already_exists"}
    except (ValueError, OSError, UnicodeError):
        result = {"status": "error", "code": "invalid_input_or_private_path"}
    except Exception:
        result = {"status": "error", "code": "installation_failed"}
    print(json.dumps(result))
    return 0 if result["status"] == "stored" else 1


if __name__ == "__main__":
    raise SystemExit(main())
