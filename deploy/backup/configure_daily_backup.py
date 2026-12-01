"""Owner controller: source/config via verified SSH stdin, never secrets in argv/output."""

import argparse
import base64
import json
import os
from pathlib import Path
import subprocess

from install_daily_schedule import RUNTIME, validate_recipient

BOOTSTRAP = '''import json,sys,types
try:
 raw=sys.stdin.buffer.read(2097153)
 if len(raw)>2097152: raise ValueError()
 payload=json.loads(raw)
 for name in ("backup_crypto","rotate_upload_key","one_time_backup","backup_retention","backup_heartbeat","daily_backup","install_daily_schedule"):
  module=types.ModuleType(name);module.__file__="<trusted-ssh-source>/"+name+".py"
  sys.modules[name]=module
  exec(compile(payload["files"][name+".py"],module.__file__,"exec"),module.__dict__)
 print(json.dumps(sys.modules["install_daily_schedule"].execute(payload)))
except Exception as error:
 print(json.dumps({"status":"setup_failed","error_type":type(error).__name__}))
 sys.exit(1)
'''


# Remote komandanin icinde yalniz public kod var; private acar fayli oxunmadan ssh-e path kimi verilir.
def remote_result(operation, recipient=None, credentials=None):
    if recipient: validate_recipient(recipient)
    ssh = Path(os.environ["WINDIR"]) / "System32/OpenSSH/ssh.exe"
    identity = Path.home() / ".ssh/ecafe_github_actions"
    if not ssh.is_file() or not identity.is_file(): raise ValueError("ssh_missing")
    folder = Path(__file__).parent
    payload = {"operation": operation, "recipient": recipient,
        "files": {name: (folder / name).read_text(encoding="utf-8") for name in RUNTIME}}
    if credentials is not None: payload["credentials"] = credentials
    encoded = base64.b64encode(BOOTSTRAP.encode()).decode()
    command = "python3 -c 'import base64;exec(base64.b64decode(\"" + encoded + "\"))'"
    result = subprocess.run([str(ssh), "-i", str(identity), "-o", "BatchMode=yes", "-o", "StrictHostKeyChecking=yes",
        "-o", "ConnectTimeout=15", "deploy@2.28.52.34", command], input=json.dumps(payload).encode(),
        stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
        timeout=2100 if operation == "run-now" else (420 if operation.startswith("disk-") else 180))
    if len(result.stdout) > 8192: raise ValueError("oversized_setup_response")
    safe = json.loads(result.stdout)
    if result.returncode: raise ValueError("remote_operation_not_confirmed")
    return safe


# Son istifadeciye yalniz secret-siz sabit receipt verilir; daxili account RPC-si capa getmir.
def invoke(operation, recipient):
    print(json.dumps(remote_result(operation, recipient)))
    return 0


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("operation", choices=("prepare", "alert-test", "run-now", "check", "enable", "disable", "status",
        "disk-prepare", "disk-check", "disk-clean-now", "disk-alert-test", "disk-enable", "disk-disable", "disk-status",
        "heartbeat-prepare", "heartbeat-status", "heartbeat-check", "heartbeat-upgrade"))
    parser.add_argument("--recipient")
    args = parser.parse_args()
    try: raise SystemExit(invoke(args.operation, args.recipient))
    except Exception:
        print(json.dumps({"status": "controller_failed", "details_withheld": True}))
        raise SystemExit(1)
