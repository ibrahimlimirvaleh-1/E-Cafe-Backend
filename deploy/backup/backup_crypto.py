"""Pinned age tools and encryption primitives; never schedules or starts backups."""

import hashlib
import io
import json
import os
from pathlib import Path
import platform
import re
import ssl
import stat
import subprocess
import tarfile
import tempfile
import urllib.parse
import urllib.request
import zipfile

VERSION = "1.3.2"
ASSETS = {
    "windows": ("age-v1.3.2-windows-amd64.zip", "f48d8f8f9ebe903ab5027ed067652f2cc1db94bc206976430133b905dcd8e8c7"),
    "linux": ("age-v1.3.2-linux-amd64.tar.gz", "cbe24006683f8eb669266162894b9a522a1af52f2665fbc63a4bb032ed26ac10"),
}
PROBE = b"ECafe synthetic encryption readiness check; no production data.\n"


class ReleaseRedirect(urllib.request.HTTPRedirectHandler):
    # Yalniz resmi GitHub release fayl domenine HTTPS kecidine icaze verir.
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        parsed = urllib.parse.urlsplit(newurl)
        if parsed.scheme != "https" or parsed.hostname not in {"github.com", "release-assets.githubusercontent.com"} or parsed.username or parsed.port not in {None, 443}:
            raise ValueError("unsafe_download_redirect")
        return super().redirect_request(req, fp, code, msg, headers, newurl)


# Qovluq sahibini ve icazesini yoxlayir; symlink ve basqa hesabin qovlugunu qebul etmir.
def private_directory(path):
    info = Path(path).lstat()
    if not stat.S_ISDIR(info.st_mode) or Path(path).is_symlink():
        raise ValueError("unsafe_directory")
    if os.name == "posix" and (info.st_uid != os.geteuid() or stat.S_IMODE(info.st_mode) != 0o700):
        raise ValueError("private_directory_required")


# Yeni fayli exclusive yaradir; kohne fayli hec vaxt ezmir.
def write_new(path, content, mode=0o600):
    flags = os.O_WRONLY | os.O_CREAT | os.O_EXCL | getattr(os, "O_NOFOLLOW", 0)
    fd = os.open(path, flags, mode)
    try:
        with os.fdopen(fd, "wb") as target:
            if os.name == "posix": os.fchmod(target.fileno(), mode)
            target.write(content)
            target.flush()
            os.fsync(target.fileno())
    except BaseException:
        Path(path).unlink(missing_ok=True)
        raise


# TLS ve pinned SHA-256 ile resmi buraxilisi alir; mutable latest ve ucuncu teref mirror yoxdur.
def download_release(system):
    name, expected = ASSETS[system]
    url = "https://github.com/FiloSottile/age/releases/download/v" + VERSION + "/" + name
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), ReleaseRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context()))
    with opener.open(url, timeout=60) as response:
        raw = response.read(25 * 1024 * 1024 + 1)
    if len(raw) > 25 * 1024 * 1024 or hashlib.sha256(raw).hexdigest() != expected:
        raise ValueError("release_checksum_mismatch")
    return raw


# Archive-i extractall etmir; yalniz iki gozlenilen normal fayli yaddasda secir.
def executable_bytes(raw, system):
    if hashlib.sha256(raw).hexdigest() != ASSETS[system][1]:
        raise ValueError("release_checksum_mismatch")
    suffix = ".exe" if system == "windows" else ""
    names = ["age/age" + suffix, "age/age-keygen" + suffix]
    result = {}
    if system == "windows":
        with zipfile.ZipFile(io.BytesIO(raw)) as archive:
            for name in names:
                matches = [item for item in archive.infolist() if item.filename == name]
                if len(matches) != 1 or matches[0].is_dir() or matches[0].file_size > 20 * 1024 * 1024:
                    raise ValueError("unsafe_archive_member")
                result[Path(name).name] = archive.read(matches[0])
    else:
        with tarfile.open(fileobj=io.BytesIO(raw), mode="r:gz") as archive:
            for name in names:
                matches = [item for item in archive.getmembers() if item.name == name]
                if len(matches) != 1 or not matches[0].isreg() or matches[0].size > 20 * 1024 * 1024:
                    raise ValueError("unsafe_archive_member")
                result[Path(name).name] = archive.extractfile(matches[0]).read()
    return result


# Her istifadede pinned archive ile binary-ni tutusdurur; sistem PATH-ine ve root-a ehtiyac yoxdur.
def ensure_tools(root):
    system = platform.system().lower()
    if system not in ASSETS or platform.machine().lower() not in {"amd64", "x86_64"}:
        raise ValueError("unsupported_platform")
    root = Path(root)
    root.mkdir(mode=0o700, exist_ok=True)
    private_directory(root)
    cache = root / ASSETS[system][0]
    if not cache.exists(): write_new(cache, download_release(system))
    if cache.is_symlink() or not cache.is_file(): raise ValueError("unsafe_archive_path")
    binaries = executable_bytes(cache.read_bytes(), system)
    for name, expected in binaries.items():
        target = root / name
        if target.is_symlink(): raise ValueError("unsafe_tool_path")
        if not target.exists(): write_new(target, expected, 0o700)
        info = target.stat()
        if not stat.S_ISREG(info.st_mode) or target.read_bytes() != expected:
            raise ValueError("tool_checksum_mismatch")
        if os.name == "posix" and (info.st_uid != os.geteuid() or stat.S_IMODE(info.st_mode) != 0o700):
            raise ValueError("unsafe_tool_permissions")
    suffix = ".exe" if system == "windows" else ""
    return root / ("age" + suffix), root / ("age-keygen" + suffix)


# Native age1pq public acarini mehdudlasdirir; plugin ve SSH tipli gizli acar girisi yoxdur.
def validate_recipient(recipient):
    if not isinstance(recipient, str) or not re.fullmatch(r"age1pq1[a-z0-9]{100,4000}", recipient):
        raise ValueError("invalid_recipient")


# Alati sabit timeout ile isledir; stderr ve secret stdout xetalara qatilmir.
def run_tool(executable, arguments, content=None, timeout=60):
    result = subprocess.run([str(executable), *arguments], input=content,
        stdout=subprocess.PIPE, stderr=subprocess.PIPE, timeout=timeout, check=False)
    if result.returncode: raise ValueError("crypto_operation_failed")
    return result.stdout


# Yeni PQ gizli acari yalniz lokal proses yaddasinda yaradir; stdout terminala oturulmur.
def generate_identity(keygen):
    secret = run_tool(keygen, ["-pq"])
    recipient = run_tool(keygen, ["-y"], secret).decode("ascii").strip()
    validate_recipient(recipient)
    return secret, recipient


# Parolu age oz terminalinda sorusur; parametr, env ve ya log ile parol oturulmur.
def protect_identity(age, secret):
    result = subprocess.run([str(age), "--passphrase"], input=secret,
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, timeout=300, check=False)
    if result.returncode or not result.stdout.startswith(b"age-encryption.org/v1\n-> scrypt "):
        raise ValueError("identity_protection_failed")
    return result.stdout


# Sifrelenmis identity parolunu yalniz age sorusur; acilan meqsedli melumat prosesde qalir.
def decrypt_local(age, identity_path, ciphertext):
    return run_tool(age, ["--decrypt", "--identity", str(identity_path)], ciphertext, timeout=300)


# Yalniz public aliciya sifreleyir; hec bir B2 ve ya backup emeliyyati yoxdur.
def encrypt_bytes(age, recipient, plaintext):
    validate_recipient(recipient)
    return run_tool(age, ["--encrypt", "--recipient", recipient], plaintext)


# Boyuk backup faylini yaddasa yigmadan sifreleyir; ugursuz neticeni hazir fayl kimi yaymir.
def encrypt_file(age, recipient, source_path, output_path, timeout=3600):
    validate_recipient(recipient)
    output_path = Path(output_path)
    private_directory(output_path.parent)
    if output_path.exists() or output_path.is_symlink(): raise ValueError("output_exists")
    fd = os.open(source_path, os.O_RDONLY | getattr(os, "O_NOFOLLOW", 0))
    with os.fdopen(fd, "rb") as source:
        if not stat.S_ISREG(os.fstat(source.fileno()).st_mode): raise ValueError("regular_input_required")
        out_fd, temporary = tempfile.mkstemp(prefix=".encrypt-", dir=output_path.parent)
        try:
            with os.fdopen(out_fd, "wb") as target:
                result = subprocess.run([str(age), "--encrypt", "--recipient", recipient],
                    stdin=source, stdout=target, stderr=subprocess.DEVNULL, timeout=timeout, check=False)
                if result.returncode: raise ValueError("encryption_failed")
                target.flush()
                os.fsync(target.fileno())
            os.link(temporary, output_path)
        finally:
            Path(temporary).unlink(missing_ok=True)


# Servere yalniz public recipient yerlesdirir, sintetik numuneni sifreleyir; gizli acar qebul etmir.
def configure_server(payload):
    if not isinstance(payload, dict) or set(payload) != {"recipient"}:
        raise ValueError("public_input_only")
    recipient = payload["recipient"]
    validate_recipient(recipient)
    root = Path.home() / ".config" / "ecafe-backup"
    private_directory(root)
    config = root / "encryption.json"
    if config.exists() or config.is_symlink(): raise ValueError("configuration_exists")
    age, _ = ensure_tools(root / ("age-" + VERSION))
    encrypted = encrypt_bytes(age, recipient, PROBE)
    write_new(config, (json.dumps({"version": 1, "tool": "age", "tool_version": VERSION,
        "recipient": recipient, "recipient_sha256": hashlib.sha256(recipient.encode()).hexdigest()}) + "\n").encode("ascii"))
    return {"status": "configured", "probe": __import__("base64").b64encode(encrypted).decode("ascii"),
            "backup_started": False}
