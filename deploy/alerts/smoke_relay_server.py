"""Disposable Docker smoke test with synthetic secrets and delivery disabled."""

import hashlib
import hmac
import json
import os
from pathlib import Path
import secrets
import shutil
import subprocess
import tempfile
import time
import urllib.request
import urllib.error


# Output ve xetalar sirr/path/log saxlamir; komandalar ancaq bu test konteynerine yonelir.
def command(args):
    result = subprocess.run(args, capture_output=True, timeout=60)
    if result.returncode:
        raise ValueError("smoke_command_failed")
    return result.stdout


# Yalniz canli app identity-si muqayise edilir; env/config/DB oxunmur.
def app_inventory():
    items = json.loads(command(["docker", "inspect", "ecafe-api", "ecafe-frontend", "ecafe-caddy"]))
    return [(x["Id"], x["Image"], x["State"]["StartedAt"]) for x in items]


# Ancaq host-loopback test portuna sorugu gonderir; xarici Telegram/Sentry request-i yoxdur.
def request(port, path, body=None, signature=None, resource="event_alert"):
    headers = {"Content-Type": "application/json", "Sentry-Hook-Resource": resource}
    if signature:
        headers["Sentry-Hook-Signature"] = signature
    request = urllib.request.Request(f"http://127.0.0.1:{port}" + path, data=body, headers=headers)
    try:
        with urllib.request.build_opener(urllib.request.ProxyHandler({})).open(request, timeout=5) as result:
            return result.status
    except urllib.error.HTTPError as error:
        return error.code


# Teste aid random name/id, private temp scope ve saxta secret ile heqiqi image-i yoxlayir.
def main():
    folder = None
    name = "ecafe-alert-smoke-" + secrets.token_hex(8)
    container_id = None
    before = None
    try:
        if os.getuid() != 1000:
            raise ValueError("expected_deploy_user")
        before = app_inventory()
        receipt = json.loads((Path.home() / ".local/lib/ecafe-alerts/prepared.json").read_bytes())
        if json.loads(command(["docker", "image", "inspect", receipt["image"]]))[0]["Id"] != receipt["image_id"]:
            raise ValueError("image_changed")
        folder = Path(tempfile.mkdtemp(prefix="ecafe-alert-smoke-", dir="/home/deploy"))
        data = folder / "data"
        data.mkdir(mode=0o700)
        config = {"SigningSecret": "synthetic-smoke-not-production-" + "x" * 32,
            "TelegramToken": "123456789:" + "A" * 35, "ChatId": 123, "ProjectId": "4511864314527744",
            "Organization": "ecafe-yr", "Environment": "Production", "DataDirectory": "/data",
            "ListenUrl": "http://0.0.0.0:8080", "EnableDelivery": False}
        config_path = folder / "relay.json"
        with os.fdopen(os.open(config_path, os.O_WRONLY | os.O_CREAT | os.O_EXCL, 0o600), "w") as stream:
            json.dump(config, stream)
        container_id = command(["docker", "create", "--name", name, "--read-only", "--user", "1000:1000",
            "--network", "bridge", "--cap-drop", "ALL", "--security-opt", "no-new-privileges:true",
            "--pids-limit", "64", "--memory", "192m", "--cpus", "0.5",
            "--publish", "127.0.0.1::8080", "--env", "ECAFE_ALERT_CONFIG=/run/secrets/relay.json",
            "--env", "DOTNET_EnableDiagnostics=0", "--tmpfs", "/tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777",
            "--mount", f"type=bind,src={config_path},dst=/run/secrets/relay.json,readonly",
            "--mount", f"type=bind,src={data},dst=/data", receipt["image"]]).decode().strip()
        command(["docker", "start", name])
        item = json.loads(command(["docker", "inspect", name]))[0]
        port = int(item["NetworkSettings"]["Ports"]["8080/tcp"][0]["HostPort"])
        for _ in range(30):
            try:
                if request(port, "/health/ready") == 200:
                    break
            except Exception:
                pass
            time.sleep(1)
        else:
            raise ValueError("smoke_not_ready")
        body = json.dumps({"action": "triggered", "data": {"event": {"project": config["ProjectId"],
            "issue_id": "1", "event_id": "a" * 32, "level": "error", "environment": "Production",
            "timestamp": int(time.time())}}}).encode()
        signature = hmac.new(config["SigningSecret"].encode(), body, hashlib.sha256).hexdigest()
        assert request(port, "/hooks/sentry", body) == 401
        assert request(port, "/hooks/sentry", body, "0" * 64) == 401
        assert request(port, "/hooks/sentry", body, signature) == 202
        assert request(port, "/hooks/sentry", body, signature) == 202
        assert request(port, "/hooks/sentry", b"x" * 140000) == 413
        assert request(port, "/not-a-route") == 404
        assert request(port, "/health/ready") == 200
        assert (data / "alerts.db").stat().st_mode & 0o777 == 0o600
        assert app_inventory() == before
        print(json.dumps({"status": "smoke_passed", "signed_webhook": "accepted",
            "unsigned_webhook": "rejected", "sqlite_private": True, "telegram_delivery_enabled": False,
            "existing_app_unchanged": True}))
        return 0
    except Exception:
        print(json.dumps({"status": "smoke_not_confirmed", "details_withheld": True}))
        return 1
    finally:
        if container_id and len(container_id) == 64 and all(c in "0123456789abcdef" for c in container_id):
            found = json.loads(command(["docker", "inspect", name]))[0]
            if found["Id"] != container_id or found["Name"] != "/" + name:
                raise ValueError("unexpected_test_container")
            command(["docker", "rm", "-f", container_id])
        # Yalniz bu prosesin yaratdigi temp scope-u temizlenir; hec bir volume ve live fayl silinmir.
        if folder is not None and folder.parent == Path("/home/deploy") and folder.name.startswith("ecafe-alert-smoke-") and not folder.is_symlink():
            shutil.rmtree(folder)


if __name__ == "__main__":
    raise SystemExit(main())
