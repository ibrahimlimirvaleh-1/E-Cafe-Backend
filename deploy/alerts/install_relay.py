"""First activation only. Private stdin; no app/DB restart, no raw logs or secrets."""

import hashlib
import json
import os
from pathlib import Path
import re
import subprocess
import sys
import time
import urllib.request
import urllib.error

HOST = "2-28-52-34.sslip.io"
CONTAINER = "ecafe-alert-relay"
NETWORK = "ecafe_ecafe"
HOME = Path("/home/deploy")
PRIVATE = HOME / ".config/ecafe-alerts"
RUNTIME = HOME / ".local/lib/ecafe-alerts"
CADDY = Path("/opt/ecafe/Caddyfile")
MARKER = "# ECafe isolated alert relay v1"
ROUTE = """
    # ECafe isolated alert relay v1
    handle_path /ops-alerts/* {
        request_body {
            max_size 128KB
        }
        @alertWebhook {
            method POST
            path /hooks/sentry
        }
        @alertReady {
            method GET
            path /health/ready
        }
        route {
            reverse_proxy @alertWebhook ecafe-alert-relay:8080 {
                transport http {
                    dial_timeout 2s
                    response_header_timeout 5s
                }
            }
            reverse_proxy @alertReady ecafe-alert-relay:8080
            respond 404
        }
    }
"""


# Yalniz tesdiqlenmis layihe ve sexsi chat ucun mehdud konfigurasiya qebul edilir.
def validate_config(value):
    expected = {"SigningSecret", "TelegramToken", "ChatId", "ProjectId", "Organization",
                "Environment", "DataDirectory", "ListenUrl", "EnableDelivery"}
    if not isinstance(value, dict) or set(value) != expected:
        raise ValueError("invalid_configuration")
    secret = value["SigningSecret"]
    if (not isinstance(secret, str) or not 32 <= len(secret) <= 512 or any(c.isspace() for c in secret)
        or not isinstance(value["TelegramToken"], str)
        or not re.fullmatch(r"[0-9]{6,16}:[A-Za-z0-9_-]{25,100}", value["TelegramToken"])
        or type(value["ChatId"]) is not int or not 0 < value["ChatId"] < 2**63
        or value["ProjectId"] != "4511864314527744" or value["Organization"] != "ecafe-yr"
        or value["Environment"] != "Production" or value["DataDirectory"] != "/data"
        or value["ListenUrl"] != "http://0.0.0.0:8080" or value["EnableDelivery"] is not True):
        raise ValueError("invalid_configuration")
    return value


# Diger hostlari deyismeden yalniz bir ECafe site blokuna ayrica route elave edir.
def caddy_candidate(source):
    if MARKER in source or "/ops-alerts/" in source:
        raise ValueError("existing_alert_route_requires_review")
    pattern = re.compile(r"^" + re.escape(HOST) + r"[ \t]*\{[ \t]*$", re.M)
    if len(pattern.findall(source)) != 1:
        raise ValueError("unexpected_proxy_layout")
    # Global privacy filter signature/request headerlerinin loga dusmesinin qarsisini alir.
    for field in ("request delete", "uri delete", "headers delete"):
        if field not in source:
            raise ValueError("proxy_privacy_filter_required")
    return pattern.sub(lambda m: m.group() + "\n" + ROUTE, source, count=1)


# Komanda stdout/stderr-i terminala verilmir: Docker inspect/log fayllari sirr saxlaya biler.
def command(args, data=None, timeout=60):
    result = subprocess.run(args, input=data, capture_output=True, timeout=timeout)
    if result.returncode:
        raise RuntimeError("command_not_confirmed")
    return result.stdout


# Yalniz deploy sahibinin 0700 qovlugunu qebul edir; movcud symlink ve genis icazede dayanir.
def private_directory(path):
    if not path.exists():
        path.mkdir(mode=0o700)
    info = path.lstat()
    if path.is_symlink() or not path.is_dir() or info.st_uid != os.getuid() or info.st_mode & 0o777 != 0o700:
        raise ValueError("private_directory_required")


# Yeni fayli exclusive 0600 yaradir; movcud konfigurasiya hec vaxt ezilmir.
def new_private_file(path, data):
    fd = os.open(path, os.O_WRONLY | os.O_CREAT | os.O_EXCL | os.O_NOFOLLOW, 0o600)
    with os.fdopen(fd, "wb") as stream:
        stream.write(data)
        stream.flush()
        os.fsync(stream.fileno())


# URL/response metni qaytarilmir; HTTPS sertifikati, redirect ve proxy limiti qorunur.
def http_status(url):
    class NoRedirect(urllib.request.HTTPRedirectHandler):
        # Yoxlama basqa unvana kecmir.
        def redirect_request(self, req, fp, code, msg, headers, newurl):
            return None
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    request = urllib.request.Request(url, headers={"User-Agent": "ECafe-AlertReadiness/1.0"})
    try:
        with opener.open(request, timeout=8) as response:
            return response.status
    except urllib.error.HTTPError as error:
        return error.code


# Basqa konteynerlerin identity/image/start vaxtlarini yoxlayir; env ve mount sirrlerini qaytarmir.
def inventory():
    ids = command(["docker", "ps", "-aq"]).decode().split()
    containers = json.loads(command(["docker", "inspect", *ids])) if ids else []
    return {item["Name"]: (item["Id"], item["Image"], item["State"]["StartedAt"], item["State"]["Running"])
            for item in containers if item["Name"] != "/" + CONTAINER}


# Bind-mount inode-u saxlanir; paralel deploy deyisibse fayla ve rollback-e toxunulmur.
def replace_caddy(expected, replacement):
    if CADDY.is_symlink() or CADDY.read_bytes() != expected:
        raise ValueError("proxy_changed_concurrently")
    with CADDY.open("r+b") as stream:
        try:
            stream.write(replacement)
            stream.truncate()
            stream.flush()
            os.fsync(stream.fileno())
        except Exception:
            # Qismen yazilma olarsa eyni bind-mount inode-unda evvelki fayl berpa edilir.
            stream.seek(0)
            stream.write(expected)
            stream.truncate()
            stream.flush()
            os.fsync(stream.fileno())
            raise


# Ayrica container basladir, readiness yoxlayir, Caddy-ni restart deyil reload edir; xetada scope-lu rollback edir.
def activate(config):
    import fcntl
    if os.getuid() != 1000 or HOME != Path.home():
        raise ValueError("expected_deploy_user")
    private_directory(PRIVATE)
    lock_fd = os.open(PRIVATE / "install.lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600)
    with os.fdopen(lock_fd, "a") as lock:
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        config_path = PRIVATE / "relay.json"
        data_path = PRIVATE / "data"
        receipt = json.loads((RUNTIME / "prepared.json").read_bytes())
        image = receipt["image"]
        if not re.fullmatch(r"ecafe-alert-relay:prepared-[0-9a-f]{16}", image):
            raise ValueError("invalid_prepared_image")
        inspected = json.loads(command(["docker", "image", "inspect", image]))[0]
        if inspected["Id"] != receipt["image_id"]:
            raise ValueError("prepared_image_changed")
        exists = subprocess.run(["docker", "inspect", CONTAINER], capture_output=True).returncode == 0
        if exists or config_path.exists() or config_path.is_symlink() or data_path.exists() or data_path.is_symlink():
            raise ValueError("existing_installation_requires_review")
        original = CADDY.read_bytes()
        candidate = caddy_candidate(original.decode()).encode()
        before = inventory()
        if http_status("https://" + HOST + "/health/ready") != 200 or http_status("https://" + HOST + "/") != 200:
            raise ValueError("existing_app_not_ready")
        command(["docker", "exec", "-i", "ecafe-caddy", "caddy", "adapt", "--config", "/dev/stdin",
                 "--adapter", "caddyfile", "--validate"], candidate)
        private_directory(data_path)
        new_private_file(PRIVATE / ("Caddyfile.before-" + hashlib.sha256(original).hexdigest()[:16]), original)
        new_private_file(config_path, json.dumps(config).encode())
        started = False
        changed = False
        try:
            command(["docker", "create", "--name", CONTAINER, "--label", "ecafe.alert-relay.managed=v1",
                "--user", f"{os.getuid()}:{os.getgid()}", "--restart", "unless-stopped", "--read-only",
                "--cap-drop", "ALL", "--security-opt", "no-new-privileges:true", "--pids-limit", "64",
                "--memory", "192m", "--cpus", "0.5", "--publish", "127.0.0.1:8095:8080", "--network", NETWORK,
                "--mount", f"type=bind,src={config_path},dst=/run/secrets/relay.json,readonly",
                "--mount", f"type=bind,src={data_path},dst=/data",
                "--tmpfs", "/tmp:rw,noexec,nosuid,nodev,size=8m,mode=1777",
                "--env", "ECAFE_ALERT_CONFIG=/run/secrets/relay.json", "--env", "DOTNET_EnableDiagnostics=0",
                "--log-driver", "json-file", "--log-opt", "max-size=10m", "--log-opt", "max-file=3", image])
            started = True
            command(["docker", "start", CONTAINER])
            ready = False
            for _ in range(30):
                try:
                    if http_status("http://127.0.0.1:8095/health/ready") == 200:
                        ready = True
                        break
                except Exception:
                    pass
                time.sleep(1)
            if not ready:
                raise ValueError("relay_not_ready")
            replace_caddy(original, candidate)
            changed = True
            command(["docker", "exec", "ecafe-caddy", "caddy", "reload", "--config", "/etc/caddy/Caddyfile",
                     "--adapter", "caddyfile"])
            if (http_status("https://" + HOST + "/ops-alerts/health/ready") != 200
                or http_status("https://" + HOST + "/health/ready") != 200
                or http_status("https://" + HOST + "/") != 200 or inventory() != before):
                raise ValueError("post_activation_check_failed")
            return {"status": "relay_ready", "mode": "0600", "directory_mode": "0700",
                    "existing_containers_unchanged": True, "sentry_rule_configured": False}
        except Exception:
            rollback = True
            if changed:
                try:
                    replace_caddy(candidate, original)
                    command(["docker", "exec", "ecafe-caddy", "caddy", "reload", "--config", "/etc/caddy/Caddyfile",
                             "--adapter", "caddyfile"])
                except Exception:
                    rollback = False
            if started:
                try:
                    command(["docker", "stop", "--time", "15", CONTAINER])
                except Exception:
                    rollback = False
            # State/config istintaq ucun qorunur; data/volume/backup silinmir.
            return {"status": "activation_failed", "rollback_confirmed": rollback, "details_withheld": True}


# Raw exception ve SSH daxilindeki sirrler hec vaxt cixisa verilmir.
def main():
    try:
        raw = sys.stdin.buffer.read(16385)
        if len(raw) > 16384:
            raise ValueError("oversized_input")
        result = activate(validate_config(json.loads(raw)))
        print(json.dumps(result))
        return 0 if result["status"] == "relay_ready" else 1
    except Exception:
        print(json.dumps({"status": "activation_not_confirmed", "details_withheld": True}))
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
