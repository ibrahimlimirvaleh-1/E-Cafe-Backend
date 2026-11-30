"""Owner-only encrypted recovery kit and public server encryption setup."""

import base64
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import subprocess
import sys
import uuid

import backup_crypto as crypto
import rotate_upload_key as b2

READ_CAPABILITIES = ["listFiles", "readFiles"]


# Kit yalniz yeni, reparse/symlink olmayan qovluqda saxlanir; Windows DACL-ni PS wrapper qurur.
def check_kit(root):
    root = Path(root)
    crypto.private_directory(root)
    info = root.lstat()
    if getattr(info, "st_file_attributes", 0) & 0x400:
        raise ValueError("reparse_directory_not_allowed")
    return root


# Secret keygen stdout yaddasdan birbasa age parol sifrelemesine gedir, diskde plaintext identity yoxdur.
def prepare_identity(root):
    root = check_kit(root)
    if any((root / name).exists() for name in ["recovery-identity.age", "recipient.txt"]):
        raise ValueError("identity_exists")
    age, keygen = crypto.ensure_tools(root / ("age-" + crypto.VERSION))
    secret, recipient = crypto.generate_identity(keygen)
    try:
        protected = crypto.protect_identity(age, secret)
        crypto.write_new(root / "recovery-identity.age", protected)
        crypto.write_new(root / "recipient.txt", (recipient + "\n").encode("ascii"))
        return {"status": "identity_prepared", "backup_started": False}
    finally:
        secret = None


# SSH stdin yalniz oxuna bilen proqram kodu ve public recipient dasiyir, hec bir gizli acar yox.
def configure_remote(recipient):
    crypto.validate_recipient(recipient)
    source = Path(crypto.__file__).read_text(encoding="utf-8")
    bootstrap = "import json,sys;p=json.load(sys.stdin);g={'__name__':'public_receiver'};exec(p['source'],g);print(json.dumps(g['configure_server'](p['payload'])))"
    ssh = Path(os.environ["WINDIR"]) / "System32" / "OpenSSH" / "ssh.exe"
    identity = Path.home() / ".ssh" / "ecafe_github_actions"
    command = "python3 -c 'import base64;exec(base64.b64decode(\"" + base64.b64encode(bootstrap.encode()).decode() + "\"))'"
    result = subprocess.run([str(ssh), "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
        "-o", "UpdateHostKeys=no", "-o", "ConnectTimeout=10", "-o", "ServerAliveInterval=10",
        "-o", "ServerAliveCountMax=2", "-o", "RequestTTY=no", "-o", "LogLevel=ERROR",
        "-i", str(identity), "deploy@2.28.52.34", command],
        input=json.dumps({"source": source, "payload": {"recipient": recipient}}).encode("ascii"),
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=180, check=False)
    if result.returncode or len(result.stdout) > 16384:
        raise ValueError("public_setup_result_unknown")
    answer = json.loads(result.stdout)
    if answer.get("status") != "configured" or answer.get("backup_started") is not False:
        raise ValueError("invalid_public_setup_receipt")
    return base64.b64decode(answer["probe"], validate=True)


# Server ve admin eyni B2 hesabinda olmalidir; yeni acar yalniz listFiles/readFiles alir.
def create_read_key(admin, expected_account):
    auth = b2.authorize(admin["key_id"], admin["application_key"])
    storage = auth["apiInfo"]["storageApi"]
    if auth["accountId"] != expected_account or "writeKeys" not in storage["allowed"]["capabilities"]:
        raise ValueError("wrong_admin")
    name = "ecafe-backup-recovery-" + datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ-") + uuid.uuid4().hex[:6]
    created = b2.api_request(storage["apiUrl"] + "/b2api/v4/b2_create_key", auth["authorizationToken"], {
        "accountId": expected_account, "keyName": name, "capabilities": READ_CAPABILITIES,
        "bucketIds": [b2.BUCKET_ID], "namePrefix": b2.PREFIX, "validDurationInSeconds": 7776000})
    key_id, key = created["applicationKeyId"], created["applicationKey"]
    if key_id == admin["key_id"]: raise ValueError("unexpected_key_id")
    new_auth = b2.authorize(key_id, key)
    if b2.verify_storage_authority(new_auth, READ_CAPABILITIES) != expected_account:
        raise ValueError("recovery_account_mismatch")
    return {"version": 1, "bucket": b2.BUCKET, "bucket_id": b2.BUCKET_ID,
            "endpoint": b2.ENDPOINT, "prefix": b2.PREFIX, "key_id": key_id,
            "application_key": key, "capabilities": READ_CAPABILITIES,
            "key_name": name,
            "expires_at_utc": datetime.fromtimestamp(new_auth["applicationKeyExpirationTimestamp"] / 1000, timezone.utc).isoformat()}


# Sifrelenmis kitin acilmasini yoxlayir, sonra servere yalniz public acar qurur; real melumata toxunmur.
def finish_setup(root, admin, remote_inspect=None, public_setup=None):
    phase = "local_preflight"
    try:
        root = check_kit(root)
        if (root / "b2-read-credentials.age").exists() or (root / "ready.json").exists():
            raise ValueError("recovery_artifact_exists")
        age, _ = crypto.ensure_tools(root / ("age-" + crypto.VERSION))
        recipient = (root / "recipient.txt").read_text(encoding="ascii").strip()
        crypto.validate_recipient(recipient)
        identity = root / "recovery-identity.age"
        if identity.is_symlink() or not identity.is_file(): raise ValueError("invalid_identity_path")
        if identity.stat().st_size > 16384:
            raise ValueError("oversized_identity")
        with identity.open("rb") as source:
            if not source.read(64).startswith(b"age-encryption.org/v1\n-> scrypt "):
                raise ValueError("passphrase_protected_identity_required")
        probe = crypto.encrypt_bytes(age, recipient, crypto.PROBE)
        if crypto.decrypt_local(age, identity, probe) != crypto.PROBE:
            raise ValueError("identity_recovery_failed")
        phase = "server_preflight"
        inspect = (remote_inspect or b2.remote_operation)("--inspect")
        if inspect.get("status") != "inspected": raise ValueError("invalid_server")
        phase = "read_key_creation_or_verification"
        read_key = create_read_key(admin, inspect["account_id"])
        phase = "read_key_encrypted_storage"
        ciphertext = crypto.encrypt_bytes(age, recipient, json.dumps(read_key).encode("ascii"))
        credential_path = root / "b2-read-credentials.age"
        crypto.write_new(credential_path, ciphertext)
        phase = "read_key_recovery_check"
        recovered = json.loads(crypto.decrypt_local(age, identity, credential_path.read_bytes()))
        auth = b2.authorize(recovered["key_id"], recovered["application_key"])
        if b2.verify_storage_authority(auth, READ_CAPABILITIES) != inspect["account_id"]:
            raise ValueError("recovered_key_invalid")
        phase = "public_server_configuration"
        server_probe = (public_setup or configure_remote)(recipient)
        phase = "server_ciphertext_recovery_check"
        if crypto.decrypt_local(age, identity, server_probe) != crypto.PROBE:
            raise ValueError("server_probe_recovery_failed")
        receipt = {"status": "verified", "tool": "age", "tool_version": crypto.VERSION,
            "recipient_sha256": hashlib.sha256(recipient.encode()).hexdigest(),
            "read_capabilities": READ_CAPABILITIES, "expires_at_utc": read_key["expires_at_utc"],
            "private_identity_on_server": False, "read_key_on_server": False,
            "offline_copy_verified": False, "production_restore_tested": False, "backup_started": False}
        crypto.write_new(root / "ready.json", (json.dumps(receipt) + "\n").encode("ascii"))
        return receipt
    except Exception:
        # Netice qeyri-mueyyendir: yaradilmis acari ve movcud kit fayllarini silmir, tekrar yaratmir.
        return {"status": "needs_review", "phase": phase, "backup_started": False}


# Yalniz sabit receipt/status cixir, secretler ve traceback hech vaxt cixmir.
def main():
    try:
        if len(sys.argv) != 3: raise ValueError("invalid_arguments")
        mode, root = sys.argv[1:]
        if mode == "--identity":
            result = prepare_identity(root)
        elif mode == "--finish":
            result = finish_setup(root, b2.read_input())
        else:
            raise ValueError("invalid_mode")
        print(json.dumps(result))
        return 0 if result["status"] in {"identity_prepared", "verified"} else 1
    except Exception:
        print(json.dumps({"status": "failed", "backup_started": False}))
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
