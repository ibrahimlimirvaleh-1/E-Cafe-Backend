"""Owner-only masked stdin -> nonce pairing -> strict SSH stdin. No local secrets."""

import json
import os
from pathlib import Path
import subprocess
import sys

from install_relay import validate_config
from verify_telegram_bot import verify


# Yoxlanmis sexsi chat secildikden sonra sirrler ancaq pinned SSH hostuna stdin ile gedir.
def provision(token, signing_secret, emit, pair=verify, run=subprocess.run):
    result = None

    # Callback sirrleri return/log etmir; SSH cavabindan yalniz sabit statuslari qebul edir.
    def install(chat_id):
        nonlocal result
        value = validate_config({"SigningSecret": signing_secret, "TelegramToken": token, "ChatId": chat_id,
            "ProjectId": "4511864314527744", "Organization": "ecafe-yr", "Environment": "Production",
            "DataDirectory": "/data", "ListenUrl": "http://0.0.0.0:8080", "EnableDelivery": True})
        ssh = Path(os.environ["WINDIR"]) / "System32/OpenSSH/ssh.exe"
        identity = Path.home() / ".ssh/ecafe_github_actions"
        response = run([str(ssh), "-i", str(identity), "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
            "-o", "UpdateHostKeys=no", "-o", "ConnectTimeout=12", "-o", "ServerAliveInterval=10",
            "-o", "ServerAliveCountMax=2", "-o", "RequestTTY=no", "-o", "LogLevel=ERROR",
            "deploy@2.28.52.34", "python3 -B /home/deploy/.local/lib/ecafe-alerts/install_relay.py"],
            input=json.dumps(value).encode(), capture_output=True, timeout=180)
        if response.returncode or len(response.stdout) > 4096:
            raise ValueError("server_activation_not_confirmed")
        receipt = json.loads(response.stdout)
        if (receipt != {"status": "relay_ready", "mode": "0600", "directory_mode": "0700",
                       "existing_containers_unchanged": True, "sentry_rule_configured": False}):
            raise ValueError("unexpected_receipt")
        result = {"kind": "result", "status": "relay_ready", "existing_containers_unchanged": True,
                  "sentry_rule_configured": False}

    pair(token, emit, on_verified=install)
    if result is None:
        raise ValueError("pairing_not_confirmed")
    return result


# Giris ve xeta loglari gosterilmir, yalniz merhele ve tesdiq cixisa verilir.
def main():
    try:
        raw = sys.stdin.buffer.read(4097)
        if len(raw) > 4096:
            raise ValueError("oversized_input")
        value = json.loads(raw)
        # Istifadeci yanlis secret daxil edibse Telegram testinden evvel dayanir.
        validate_config({"SigningSecret": value["secret"], "TelegramToken": value["token"], "ChatId": 1,
            "ProjectId": "4511864314527744", "Organization": "ecafe-yr", "Environment": "Production",
            "DataDirectory": "/data", "ListenUrl": "http://0.0.0.0:8080", "EnableDelivery": True})
        print(json.dumps(provision(value["token"], value["secret"], lambda item: print(json.dumps(item), flush=True))), flush=True)
        return 0
    except Exception:
        print(json.dumps({"kind": "result", "status": "activation_not_confirmed", "details_withheld": True}), flush=True)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
