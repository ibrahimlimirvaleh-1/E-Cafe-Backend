"""Owner-run B2 key rotation. No uploads, backups, or scheduler operations."""

import base64
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import ssl
import stat
import subprocess
import sys
import tempfile
import urllib.request
import uuid

BUCKET = "ecafe-backups-2026-1130"
BUCKET_ID = "352603df1a152ac6ae220c11"
PREFIX = "ecafe/"
ENDPOINT = "https://s3.us-east-005.backblazeb2.com"
CAPABILITIES = ["writeFiles"]
MAX_INPUT = 8192
AUTH_URL = "https://api.backblazeb2.com/b2api/v4/b2_authorize_account"


class NoRedirect(urllib.request.HTTPRedirectHandler):
    # Authorization basligini basqa unvana yonlendirmir.
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


# Yalniz resmi HTTPS API unvanina, proxiesiz ve mehdud cavabla muraciet edir.
def api_request(url, authorization, body=None):
    if not re.fullmatch(r"https://api[0-9]*\.backblazeb2\.com/b2api/v4/b2_[a-z_]+", url):
        raise ValueError("invalid_api_url")
    opener = urllib.request.build_opener(
        urllib.request.ProxyHandler({}), NoRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context()))
    request = urllib.request.Request(url, headers={
        "Authorization": authorization, "Content-Type": "application/json"},
        data=json.dumps(body).encode("utf-8") if body is not None else None)
    with opener.open(request, timeout=20) as response:
        raw = response.read(65537)
    if len(raw) > 65536:
        raise ValueError("oversized_response")
    return json.loads(raw)


# Format xetasina mexfi deyer elave etmeden iki acar sahesini yoxlayir.
def validate_pair(key_id, application_key):
    if not isinstance(key_id, str) or not re.fullmatch(r"[A-Za-z0-9_-]{8,256}", key_id):
        raise ValueError("invalid_key_id")
    if not isinstance(application_key, str) or not re.fullmatch(r"[A-Za-z0-9_+/=-]{16,512}", application_key):
        raise ValueError("invalid_key")


# Acarin ozunu deyil, API-nin verdiyi real icazeleri yaddasda alir.
def authorize(key_id, application_key):
    validate_pair(key_id, application_key)
    encoded = base64.b64encode((key_id + ":" + application_key).encode()).decode("ascii")
    return api_request(AUTH_URL, "Basic " + encoded)


# Diger bucket, prefiks, hesab API-si ve ya artiq icaze varsa qurasdirmir.
def verify_storage_authority(auth, capabilities, exact=True):
    info = auth["apiInfo"]
    storage = info["storageApi"]
    allowed = storage["allowed"]
    if allowed.get("buckets") != [{"id": BUCKET_ID, "name": BUCKET}]:
        raise ValueError("bucket_mismatch")
    if allowed.get("namePrefix") != PREFIX or storage.get("s3ApiUrl") != ENDPOINT:
        raise ValueError("destination_mismatch")
    if set(info) != {"storageApi"}:
        raise ValueError("unexpected_api_access")
    if exact:
        actual = allowed.get("capabilities", [])
        if set(actual) != set(capabilities) or len(actual) != len(capabilities):
            raise ValueError("excessive_capabilities")
        expiration = auth.get("applicationKeyExpirationTimestamp")
        if type(expiration) is not int:
            raise ValueError("expiry_required")
        days = (expiration / 1000 - datetime.now(timezone.utc).timestamp()) / 86400
        if not 7 <= days <= 91:
            raise ValueError("expiry_out_of_range")
    return auth["accountId"]


# Kohne upload axinini eyni dar writeFiles siyaseti ile saxlayir.
def verify_upload_authority(auth, exact=True):
    return verify_storage_authority(auth, CAPABILITIES, exact)


# JSON-ni stdin-den oxuyur; acar komanda arqumentine ve ya xetaya daxil olmur.
def read_input():
    raw = sys.stdin.buffer.read(MAX_INPUT + 1)
    if len(raw) > MAX_INPUT:
        raise ValueError("oversized_input")
    return json.loads(raw)


# Yalniz cari sahibin normal 0600 faylini ve tehlukesiz qovluqlarini qebul edir.
def read_private_record(root):
    for directory, private in [(root.parent, False), (root, True)]:
        info = directory.lstat()
        mode = stat.S_IMODE(info.st_mode)
        if not stat.S_ISDIR(info.st_mode) or info.st_uid != os.geteuid():
            raise ValueError("unsafe_directory")
        if (private and mode != 0o700) or (not private and mode & 0o022):
            raise ValueError("unsafe_directory_mode")
    fd = os.open(root / "upload.json", os.O_RDONLY | os.O_NOFOLLOW)
    with os.fdopen(fd, "rb") as source:
        info = os.fstat(source.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.geteuid() or info.st_nlink != 1 or stat.S_IMODE(info.st_mode) != 0o600:
            raise ValueError("unsafe_file")
        raw = source.read(MAX_INPUT + 1)
    if len(raw) > MAX_INPUT:
        raise ValueError("oversized_record")
    record = json.loads(raw)
    if (record.get("bucket"), record.get("prefix"), record.get("endpoint")) != (BUCKET, PREFIX, ENDPOINT):
        raise ValueError("unexpected_record")
    validate_pair(record["key_id"], record["application_key"])
    return record, hashlib.sha256(raw).hexdigest()


# Yoxlanmis acar ucun 0600 muveqqeti fayli atomik evezleyir; kohne fayl xetada qalir.
def replace_record(root, payload):
    import fcntl
    if set(payload) != {"key_id", "application_key", "expected_digest", "account_id"}:
        raise ValueError("invalid_install_fields")
    auth = authorize(payload["key_id"], payload["application_key"])
    if verify_upload_authority(auth) != payload["account_id"]:
        raise ValueError("account_mismatch")
    read_private_record(root)
    lock_fd = os.open(root / "rotation.lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    with os.fdopen(lock_fd, "wb") as lock:
        info = os.fstat(lock.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.geteuid() or info.st_nlink != 1 or stat.S_IMODE(info.st_mode) != 0o600:
            raise ValueError("unsafe_lock")
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        old, digest = read_private_record(root)
        if digest != payload["expected_digest"] or old["key_id"] == payload["key_id"]:
            raise ValueError("record_changed")
        record = {"version": 1, "bucket": BUCKET, "prefix": PREFIX, "endpoint": ENDPOINT,
                  "key_id": payload["key_id"], "application_key": payload["application_key"],
                  "access_verification": "verified", "capabilities": CAPABILITIES,
                  "expires_at_utc": datetime.fromtimestamp(auth["applicationKeyExpirationTimestamp"] / 1000, timezone.utc).isoformat(),
                  "stored_at_utc": datetime.now(timezone.utc).isoformat()}
        fd, temporary = tempfile.mkstemp(prefix=".rotation-", dir=root)
        try:
            with os.fdopen(fd, "wb") as target:
                os.fchmod(target.fileno(), 0o600)
                target.write((json.dumps(record) + "\n").encode("ascii"))
                target.flush()
                os.fsync(target.fileno())
            if read_private_record(root)[1] != digest:
                raise ValueError("record_changed")
            os.replace(temporary, root / "upload.json")
            directory_fd = os.open(root, os.O_RDONLY | os.O_DIRECTORY)
            try:
                os.fsync(directory_fd)
            finally:
                os.close(directory_fd)
        finally:
            Path(temporary).unlink(missing_ok=True)
        return {"status": "installed", "expires_at_utc": record["expires_at_utc"], "backup_started": False}


# Eyni modul serverde yalniz oxuma/yoxlama/evezleme ucun isleyir; admin acarini almir.
def server_operation(mode):
    root = Path.home() / ".config" / "ecafe-backup"
    if mode == "--inspect":
        record, digest = read_private_record(root)
        auth = authorize(record["key_id"], record["application_key"])
        account = verify_upload_authority(auth, exact=False)
        return {"status": "inspected", "old_key_id": record["key_id"],
                "expected_digest": digest, "account_id": account}
    if mode == "--install":
        return replace_record(root, read_input())
    raise ValueError("invalid_server_mode")


# SSH cavabini yaddasda saxlayir; uzaq stderr ve secret JSON terminala cixmir.
def remote_operation(mode, payload=None):
    ssh = Path(os.environ["WINDIR"]) / "System32" / "OpenSSH" / "ssh.exe"
    identity = Path.home() / ".ssh" / "ecafe_github_actions"
    if not ssh.is_file() or not identity.is_file():
        raise ValueError("ssh_missing")
    source = base64.b64encode(Path(__file__).read_bytes()).decode("ascii")
    command = "python3 -c 'import base64,sys;exec(base64.b64decode(sys.argv[1]))' " + source + " " + mode
    result = subprocess.run([str(ssh), "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
        "-o", "UpdateHostKeys=no", "-o", "ConnectTimeout=10", "-o", "ServerAliveInterval=10",
        "-o", "ServerAliveCountMax=2", "-o", "RequestTTY=no", "-o", "LogLevel=ERROR",
        "-i", str(identity), "deploy@2.28.52.34", command],
        input=json.dumps(payload).encode() if payload is not None else b"",
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=100, check=False)
    if result.returncode or len(result.stdout) > MAX_INPUT:
        raise ValueError("ssh_operation_failed")
    return json.loads(result.stdout)


# Admin yalniz lokal yaddasdadir: yeni mehdud acari yaradir, server tesdiqinden sonra kohneni legv edir.
def rotate(admin, remote=remote_operation):
    phase = "preflight"
    key_name = None
    try:
        old = remote("--inspect")
        if old.get("status") != "inspected":
            raise ValueError("invalid_preflight")
        auth = authorize(admin["key_id"], admin["application_key"])
        if auth["accountId"] != old["account_id"] or admin["key_id"] == old["old_key_id"]:
            raise ValueError("wrong_admin")
        storage = auth["apiInfo"]["storageApi"]
        if not {"writeKeys", "deleteKeys"} <= set(storage["allowed"]["capabilities"]):
            raise ValueError("admin_permissions_required")
        base = storage["apiUrl"]
        key_name = "ecafe-backup-upload-" + datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ-") + uuid.uuid4().hex[:6]
        phase = "creation_result_unknown"
        created = api_request(base + "/b2api/v4/b2_create_key", auth["authorizationToken"], {
            "accountId": auth["accountId"], "keyName": key_name, "capabilities": CAPABILITIES,
            "bucketIds": [BUCKET_ID], "namePrefix": PREFIX, "validDurationInSeconds": 7776000})
        phase = "created_not_installed"
        new_id, new_key = created["applicationKeyId"], created["applicationKey"]
        if new_id in {admin["key_id"], old["old_key_id"]}:
            raise ValueError("unexpected_new_id")
        new_auth = authorize(new_id, new_key)
        if verify_upload_authority(new_auth) != old["account_id"]:
            raise ValueError("wrong_account")
        phase = "installation_result_unknown"
        result = remote("--install", {"key_id": new_id, "application_key": new_key,
            "expected_digest": old["expected_digest"], "account_id": old["account_id"]})
        if result.get("status") != "installed" or result.get("backup_started") is not False:
            raise ValueError("invalid_install_receipt")
        phase = "installed_old_revocation_pending"
        deleted = api_request(base + "/b2api/v4/b2_delete_key", auth["authorizationToken"],
                              {"applicationKeyId": old["old_key_id"]})
        if deleted.get("applicationKeyId") != old["old_key_id"]:
            raise ValueError("invalid_delete_receipt")
        phase = "old_revoked_final_check_pending"
        verify_upload_authority(authorize(new_id, new_key))
        return {"status": "verified", "capabilities": CAPABILITIES, "old_key_revoked": True,
                "expires_at_utc": result["expires_at_utc"], "backup_started": False}
    except Exception:
        # Qeyri-mueyyen SSH/netice halinda yeni acari silmir: o artiq serverde ola biler.
        return {"status": "needs_review", "phase": phase, "created_key_name": key_name,
                "backup_started": False}


# Terminala yalniz sabit status yazir; traceback, admin, token ve ham API cavabi cixmir.
def main():
    try:
        mode = sys.argv[-1] if len(sys.argv) > 1 else "--owner"
        result = server_operation(mode) if mode in {"--inspect", "--install"} else rotate(read_input())
        print(json.dumps(result))
        return 0 if result["status"] in {"verified", "inspected", "installed"} else 1
    except Exception:
        print(json.dumps({"status": "failed", "backup_started": False}))
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
