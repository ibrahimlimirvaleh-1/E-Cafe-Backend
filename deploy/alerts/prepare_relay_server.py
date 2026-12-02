"""Staging only: public source verification, Linux tests, Caddy validation, Docker build."""

import hashlib
import io
import json
import os
from pathlib import Path, PurePosixPath
import re
import shutil
import subprocess
import sys
import tarfile
import tempfile


# Arxiv uzvleri exact allowlist ile acilir: link, traversal, cox boyuk fayl qebul edilmir.
def extract_public(raw, target):
    fixed = {"global.json", "deploy/alerts/Dockerfile"}
    fixed.update("deploy/alerts/" + name for name in ["install_relay.py", "provision_relay.py",
        "verify_telegram_bot.py", "test_install_relay.py", "test_verify_telegram_bot.py",
        "prepare_relay.py", "prepare_relay_server.py"])
    seen = set()
    total = 0
    with tarfile.open(fileobj=io.BytesIO(raw), mode="r:") as archive:
        for item in archive:
            name = item.name
            source = re.fullmatch(r"src/ECafe\.AlertRelay/[A-Za-z0-9]+\.cs", name) or name == "src/ECafe.AlertRelay/ECafe.AlertRelay.csproj"
            if (name in seen or not item.isfile() or item.size > 250000 or name not in fixed and not source
                or PurePosixPath(name).is_absolute() or ".." in PurePosixPath(name).parts):
                raise ValueError("unsafe_public_archive")
            total += item.size
            if total > 2_000_000 or len(seen) > 50:
                raise ValueError("source_limit")
            seen.add(name)
            path = target / name
            path.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
            with path.open("xb") as stream:
                stream.write(archive.extractfile(item).read(item.size))
    if not fixed.issubset(seen) or "src/ECafe.AlertRelay/ECafe.AlertRelay.csproj" not in seen:
        raise ValueError("incomplete_archive")


# Script sirr saxlamir; command output-u memory-de qalir ve sabit phase verilerek gizledilir.
def main():
    phase = "linux_tests"
    folder = None
    try:
        expected = sys.argv[2]
        if not re.fullmatch(r"[0-9a-f]{64}", expected) or os.getuid() != 1000 or Path.home() != Path("/home/deploy"):
            raise ValueError("invalid_staging_identity")
        raw = sys.stdin.buffer.read(3_000_001)
        if len(raw) > 3_000_000 or hashlib.sha256(raw).hexdigest() != expected:
            raise ValueError("invalid_staging_archive")
        if shutil.disk_usage("/").free < 8 * 2**30:
            raise ValueError("insufficient_disk")
        runtime = Path.home() / ".local/lib/ecafe-alerts"
        if runtime.exists() or runtime.is_symlink():
            raise ValueError("existing_staging_requires_review")
        folder = Path(tempfile.mkdtemp(prefix="ecafe-alert-build-", dir="/home/deploy"))
        extract_public(raw, folder)
        checked = subprocess.run([sys.executable, "-B", "-m", "unittest", "discover", "-s", "deploy/alerts", "-p", "test_*.py"],
            cwd=folder, capture_output=True, timeout=60)
        if checked.returncode:
            raise ValueError("linux_tests_failed")
        print(json.dumps({"phase": phase, "passed": True}), flush=True)
        sys.path.insert(0, str(folder / "deploy/alerts"))
        import install_relay
        candidate = install_relay.caddy_candidate(install_relay.CADDY.read_text()).encode()
        install_relay.command(["docker", "exec", "-i", "ecafe-caddy", "caddy", "adapt", "--config", "/dev/stdin",
                              "--adapter", "caddyfile", "--validate"], candidate)
        print(json.dumps({"phase": "proxy_validated", "live_proxy_changed": False}), flush=True)
        phase = "image_build"
        print(json.dumps({"phase": phase, "started": True}), flush=True)
        image = "ecafe-alert-relay:prepared-" + expected[:16]
        built = subprocess.run(["docker", "build", "--pull", "--label", "ecafe.alert-relay.source=" + expected,
            "-t", image, "-f", "deploy/alerts/Dockerfile", "."], cwd=folder, capture_output=True, timeout=1500)
        if built.returncode:
            raise ValueError("image_build_failed")
        image_id = json.loads(install_relay.command(["docker", "image", "inspect", image]))[0]["Id"]
        runtime.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
        install_relay.private_directory(runtime)
        install_relay.new_private_file(runtime / "install_relay.py", (folder / "deploy/alerts/install_relay.py").read_bytes())
        install_relay.new_private_file(runtime / "prepared.json", json.dumps({"image": image, "image_id": image_id,
            "source_sha256": expected}).encode())
        print(json.dumps({"phase": "prepared", "container_started": False, "live_proxy_changed": False,
                          "secrets_installed": False}), flush=True)
        return 0
    except Exception:
        print(json.dumps({"phase": "preparation_failed", "stage": phase, "details_withheld": True}), flush=True)
        return 1
    finally:
        # Yalniz bu prosesin yaratdigi /home/deploy/ecafe-alert-build-* scope-u temizlenir.
        if folder is not None and folder.parent == Path("/home/deploy") and folder.name.startswith("ecafe-alert-build-") and not folder.is_symlink():
            shutil.rmtree(folder)


if __name__ == "__main__":
    raise SystemExit(main())
