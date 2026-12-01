"""Optional HetrixTools success signal; never sends archives, metadata or credentials."""

from datetime import datetime, timedelta, timezone
import hashlib
import re
import ssl
import urllib.request

CONFIG_NAME = "backup-heartbeat.json"
RETRY_DELAY = timedelta(minutes=10)
MAX_RECEIPT_AGE = timedelta(hours=1)
USER_AGENT = "ECafe-BackupHeartbeat/1.0"


class NoRedirect(urllib.request.HTTPRedirectHandler):
    # Heartbeat tokeni redirect ile basqa hosta gonderilmir; 3xx cavabi ugur sayilmir.
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


# Yalniz resmi HTTPS heartbeat yolu qebul edilir; redirect, port ve elave query sirri siza bilmez.
def validate_url(value):
    if not isinstance(value, str) or not re.fullmatch(r"https://sm\.hetrixtools\.net/hb/\?s=[0-9a-f]{32}", value):
        raise ValueError("invalid_heartbeat_url")
    return value


# Sabit proqram adi provider-in Python blokunu asir; TLS/proxy/redirect qorumalari deyismir.
def send_success(url):
    validate_url(url)
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context()))
    request = urllib.request.Request(url, headers={"User-Agent": USER_AGENT}, method="GET")
    with opener.open(request, timeout=10) as response:
        if not 200 <= response.status < 300:
            raise ValueError("heartbeat_not_accepted")


# Yeni daily receipt-in cari slot ve yerli qorunan faylla uygunlugunu tesdiqleyir; manual saxta ugur deyil.
def confirmed_receipt(root, state, config, now):
    import daily_backup as daily
    if state.get("status") != "uploaded" or not daily.RUN_ID.fullmatch(state.get("run_id", "")):
        return None
    finished = daily.timestamp(state["last_success_at"])
    if (finished < daily.timestamp(config["enabled_at"]) or not daily.due_slot(now) <= finished <= now or
            now - finished > MAX_RECEIPT_AGE or state.get("success_slot") != daily.due_slot(finished).isoformat()):
        return None
    runs = root / "runs"
    folder = runs / state["run_id"]
    daily.crypto.private_directory(runs)
    daily.crypto.private_directory(folder)
    receipt = daily.private_json(folder / "receipt.json")
    daily.validate_receipt(receipt)
    if any(receipt[key] != state[state_key] for key, state_key in (
            ("run_id", "run_id"), ("finished_at_utc", "last_success_at"),
            ("sha256", "sha256"), ("ciphertext_bytes", "ciphertext_bytes"))):
        raise ValueError("heartbeat_receipt_mismatch")
    return receipt


# Schedule lock altinda bir run bir defe bildirilir; xeta backup statusuna toxunmur ve sirr saxlamir.
def deliver_latest(root, state, now, sender=None):
    import daily_backup as daily
    path = root / CONFIG_NAME
    try:
        if not path.exists() and not path.is_symlink():
            return {"status": "not_configured"}
        config = daily.private_json(path)
        if config.get("version") != 1:
            raise ValueError("invalid_heartbeat_config")
        url = validate_url(config["url"])
        config_id = hashlib.sha256(url.encode()).hexdigest()
        receipt = confirmed_receipt(root, state, config, now)
        if receipt is None:
            return {"status": "waiting_for_fresh_daily_upload"}
        previous = state.get("heartbeat", {})
        same = previous.get("config_id") == config_id and previous.get("run_id") == receipt["run_id"]
        if same and previous.get("status") == "accepted":
            return {"status": "already_accepted"}
        if same and previous.get("attempted_at"):
            elapsed = now - daily.timestamp(previous["attempted_at"])
            if elapsed < RETRY_DELAY:
                return {"status": "retry_deferred"}
        record = {"config_id": config_id, "run_id": receipt["run_id"],
                  "attempted_at": now.isoformat(), "status": "delivery_failed"}
        state["heartbeat"] = record
        # Attempt fsync gondermeden evveldir; restartdan sonra kor-korane spam edilmir.
        daily.save_state(root, state)
        (sender or send_success)(url)
        record.update(status="accepted", accepted_at=datetime.now(timezone.utc).isoformat())
        daily.save_state(root, state)
        return {"status": "accepted"}
    except Exception:
        # Request exception-u URL tokenini ehtiva ede biler; hec vaxt serialize edilmir.
        return {"status": "delivery_failed"}
