"""Owner-only masked-input handoff. No heartbeat ping or new backup is started."""

import json
import sys

from backup_heartbeat import validate_url
from configure_daily_backup import remote_result


# Sirr yalniz stdin/yaddas/tesdiqli SSH ile gedir; raw subprocess xetasi ve URL gosterilmir.
def main():
    try:
        raw = sys.stdin.buffer.read(8193)
        if len(raw) > 8192:
            raise ValueError("oversized_input")
        url = validate_url(json.loads(raw)["url"])
        outcome = remote_result("heartbeat-install", credentials={"url": url})
        if outcome.get("status") != "heartbeat_installed_waiting_for_fresh_upload":
            raise ValueError("installation_not_confirmed")
        print(json.dumps(outcome))
        return 0
    except Exception:
        print(json.dumps({"status": "heartbeat_setup_not_confirmed", "details_withheld": True}))
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
