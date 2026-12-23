"""Owner-run, version-specific B2 readback. Keys stay encrypted at rest and out of output."""

import argparse
import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import ssl
import stat
import time
import urllib.parse
import urllib.request

import backup_crypto as crypto
from backup_approval import load_receipt, RECIPIENT_SHA256
import restore_archive as archive
import recovery_read_policy
import recovery_console
import rotate_upload_key as b2


class NoRedirect(urllib.request.HTTPRedirectHandler):
    # B2 tokeni basqa hosta yonlendirilmir, 3xx ugurlu readback sayilmir.
    def redirect_request(self, *args, **kwargs):
        return None


# Acarlar acilmazdan evvel yalniz normal, mehdud ve sifrelenmis age fayli qebul edilir.
def encrypted_input(path, identity=False):
    path = Path(path)
    if not path.is_absolute() or path.is_symlink(): raise ValueError("invalid_encrypted_input")
    fd = os.open(path, os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0))
    with os.fdopen(fd, "rb") as source:
        info = os.fstat(source.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_nlink != 1 or getattr(info, "st_file_attributes", 0) & 0x400:
            raise ValueError("invalid_encrypted_input")
        raw = source.read(65537)
    prefix = b"age-encryption.org/v1\n-> scrypt " if identity else b"age-encryption.org/v1\n"
    if len(raw) > 65536 or not raw.startswith(prefix): raise ValueError("invalid_encrypted_input")
    return raw


# Provider-in verdiyi downloadUrl yalniz resmi HTTPS fayl hostu ola biler.
def download_url(base, file_id):
    if not isinstance(base, str) or not re.fullmatch(r"https://f[0-9]+\.backblazeb2\.com", base):
        raise ValueError("unsafe_download_destination")
    return base + "/b2api/v4/b2_download_file_by_id?" + urllib.parse.urlencode({"fileId": file_id})


# Exact versiya, ad, olcu ve iki hash uygun gelmeden tamamlanmis arxiv yaranmir.
def download(approval, auth, output, opener=None):
    output = Path(output)
    crypto.private_directory(output.parent)
    if getattr(output.parent.lstat(), "st_file_attributes", 0) & 0x400: raise ValueError("unsafe_output_directory")
    partial = output.with_name(output.name + ".partial")
    if output.exists() or output.is_symlink() or partial.exists() or partial.is_symlink():
        raise ValueError("output_already_exists")
    if shutil.disk_usage(output.parent).free < approval.ciphertext_bytes + 4 * 1024**3:
        raise ValueError("insufficient_local_disk_space")
    url = download_url(auth["apiInfo"]["storageApi"]["downloadUrl"], approval.file_id)
    request = urllib.request.Request(url, method="GET", headers={"Authorization": auth["authorizationToken"],
        "User-Agent": "ECafe-BackupRestore/1.0", "Accept-Encoding": "identity"})
    opener = opener or urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context()))
    deadline = time.monotonic() + 900
    with opener.open(request, timeout=60) as response:
        headers = response.headers
        if (response.status != 200 or headers.get("Content-Length") != str(approval.ciphertext_bytes) or
            headers.get("X-Bz-File-Id") != approval.file_id or
            urllib.parse.unquote(headers.get("X-Bz-File-Name", "")) != approval.object_name or
            headers.get("X-Bz-Content-Sha1") != approval.sha1 or
            headers.get("X-Bz-Info-sha256") != approval.sha256 or headers.get("Content-Encoding", "identity") != "identity"):
            raise ValueError("download_receipt_mismatch")
        fd = os.open(partial, os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_NOFOLLOW", 0), 0o600)
        size, sha256, sha1 = 0, hashlib.sha256(), hashlib.sha1()
        with os.fdopen(fd, "wb") as target:
            while True:
                if time.monotonic() > deadline: raise TimeoutError("download_timeout")
                block = response.read(1024 * 1024)
                if not block: break
                size += len(block)
                if size > approval.ciphertext_bytes: raise ValueError("download_size_mismatch")
                sha256.update(block); sha1.update(block); target.write(block)
            target.flush(); os.fsync(target.fileno())
    if size != approval.ciphertext_bytes or sha256.hexdigest() != approval.sha256 or sha1.hexdigest() != approval.sha1:
        raise ValueError("download_checksum_mismatch")
    # Link movcud fayli eze bilmir; yalniz bu funksiyanin yaratdigi partial adi goturulur.
    os.link(partial, output)
    partial.unlink()


# Parol yalniz age konsolunda sorusulur; readFiles/listFiles-dan artiq acar qebul olunmur.
def perform(args):
    phase = "local_preflight"
    record = None
    try:
        approval = load_receipt(args.receipt, args.receipt_sha256, getattr(args,"recipient_sha256",RECIPIENT_SHA256))
        if approval is None: raise ValueError("approved_receipt_pin_required")
        encrypted_input(args.identity, identity=True)
        ciphertext = encrypted_input(args.credentials)
        if getattr(args, "docker", None):
            from restore_local import Docker, POSTGRES_IMAGE, MINIO_IMAGE
            docker = Docker(args.docker)
            docker.image(POSTGRES_IMAGE)
            docker.image(MINIO_IMAGE)
        if args.preflight:
            return {"status": "download_preflight_verified", "password_requested": False, "network_used": False}
        output = Path(args.output)
        if output.exists():
            archive.verify_ciphertext(output, approval)
            return {"status": "download_verified", "cached_copy": True, "b2_write_used": False}
        age, _ = crypto.ensure_tools(Path(__file__).parent / ".tools")
        phase = "decrypting_read_credential"
        raw = recovery_console.decrypt_credential(age, args.identity, ciphertext)
        if len(raw) > 8192: raise ValueError("invalid_read_credential")
        record = json.loads(raw); raw = None
        if (record.get("bucket"), record.get("bucket_id"), record.get("prefix"), record.get("endpoint")) != (b2.BUCKET, b2.BUCKET_ID, b2.PREFIX, b2.ENDPOINT):
            raise ValueError("invalid_read_credential")
        phase = "verify_read_only_authority"
        auth = b2.authorize(record["key_id"], record["application_key"])
        recovery_read_policy.verify(auth, record.get("credential_policy", "native-minimal-v1"))
        record = None
        phase = "downloading_exact_version"
        download(approval, auth, output)
        archive.verify_ciphertext(output, approval)
        return {"status": "download_verified", "cached_copy": False, "b2_write_used": False,
                "sha256_verified": True, "ciphertext_bytes": approval.ciphertext_bytes}
    except Exception:
        return {"status": "download_not_verified", "phase": phase, "details_withheld": True, "b2_write_used": False}
    finally:
        record = None


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--receipt", required=True)
    parser.add_argument("--recipient-sha256", default=RECIPIENT_SHA256)
    parser.add_argument("--receipt-sha256", required=True)
    parser.add_argument("--identity", required=True)
    parser.add_argument("--credentials", required=True)
    parser.add_argument("--output")
    parser.add_argument("--docker")
    parser.add_argument("--preflight", action="store_true")
    arguments = parser.parse_args()
    result = perform(arguments)
    print(json.dumps(result))
    raise SystemExit(0 if result["status"] in {"download_verified", "download_preflight_verified"} else 1)
