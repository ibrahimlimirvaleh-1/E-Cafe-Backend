"""Upload only allowlisted public sources; build/test relay without activating it."""

import base64
import hashlib
import io
import json
import os
from pathlib import Path
import subprocess
import sys
import tarfile

ROOT = Path(__file__).resolve().parents[2]


# Arxive ancaq yeni servisin source fayllari girir; bin/obj/env/secret/app kodu daxil olmur.
def public_sources(root=ROOT):
    names = ["global.json", "deploy/alerts/Dockerfile"]
    names.extend("deploy/alerts/" + name for name in ["install_relay.py", "provision_relay.py",
        "verify_telegram_bot.py", "test_install_relay.py", "test_verify_telegram_bot.py",
        "prepare_relay.py", "prepare_relay_server.py"])
    names.extend(path.relative_to(root).as_posix() for pattern in ("*.cs", "*.csproj")
                 for path in (root / "src/ECafe.AlertRelay").glob(pattern))
    result = {}
    for name in sorted(names):
        path = root / name
        if path.is_symlink() or not path.is_file():
            raise ValueError("public_source_required")
        result[name] = path.read_bytes()
    if sum(map(len, result.values())) > 2_000_000:
        raise ValueError("source_limit")
    return result


# Deyismeyen source deyerlerinden image etiketi qurulur, sirr veya repository tarball-i yaranmir.
def archive_sources(sources):
    buffer = io.BytesIO()
    with tarfile.open(fileobj=buffer, mode="w") as archive:
        for name, value in sorted(sources.items()):
            item = tarfile.TarInfo(name)
            item.size = len(value)
            item.mode = 0o600
            archive.addfile(item, io.BytesIO(value))
    return buffer.getvalue()


# Uzaq builder-e yalniz sabit komanda ve sirrsiz source stdin-i gedir; host fingerprint telebi saxlanir.
def main():
    try:
        sources = public_sources()
        archive = archive_sources(sources)
        digest = hashlib.sha256(archive).hexdigest()
        server_source = (Path(__file__).parent / "prepare_relay_server.py").read_bytes()
        encoded = base64.b64encode(server_source).decode()
        command = "python3 -B -c 'import base64,sys;exec(base64.b64decode(sys.argv[1]))' " + encoded + " " + digest
        ssh = Path(os.environ["WINDIR"]) / "System32/OpenSSH/ssh.exe"
        result = subprocess.run([str(ssh), "-i", str(Path.home() / ".ssh/ecafe_github_actions"),
            "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes", "-o", "UpdateHostKeys=no",
            "-o", "ConnectTimeout=12", "-o", "ServerAliveInterval=15", "-o", "ServerAliveCountMax=3",
            "deploy@2.28.52.34", command], input=archive, capture_output=True, timeout=1800)
        # Server cavabi yalniz sabit phase/status-lardan ibaretdir; stderr hec vaxt gosterilmir.
        if len(result.stdout) > 8192:
            raise ValueError("unexpected_receipt")
        allowed = {"linux_tests", "proxy_validated", "image_build", "prepared", "preparation_failed"}
        for line in result.stdout.decode().splitlines():
            value = json.loads(line)
            if value.get("phase") not in allowed:
                raise ValueError("unexpected_receipt")
            print(json.dumps(value), flush=True)
        return result.returncode
    except Exception:
        print(json.dumps({"phase": "preparation_failed", "details_withheld": True}), flush=True)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
