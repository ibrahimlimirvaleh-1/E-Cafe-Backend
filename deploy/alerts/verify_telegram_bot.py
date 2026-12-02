"""Owner-side bot pairing and labelled test. No files, SSH, Sentry or server changes."""

import json
import re
import secrets
import ssl
import sys
import time
import urllib.request

EXPECTED_BOT = "ecafe_ops_alerts_bot"
TOKEN = re.compile(r"[0-9]{6,16}:[A-Za-z0-9_-]{25,100}")


class NoRedirect(urllib.request.HTTPRedirectHandler):
    # Bot tokenli request yolu basqa hosta yonlendirilmir.
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        return None


# Sirr yalniz resmi TLS API request yolundadir; proxy, redirect ve HTTP debug yoxdur.
def api(token, method, data):
    if not TOKEN.fullmatch(token) or method not in {"getMe", "getWebhookInfo", "getUpdates", "sendMessage"}:
        raise ValueError("invalid_bot_request")
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect(),
        urllib.request.HTTPSHandler(context=ssl.create_default_context()))
    request = urllib.request.Request("https://api.telegram.org/bot" + token + "/" + method,
        data=json.dumps(data).encode(), headers={"Content-Type": "application/json", "User-Agent": "ECafe-AlertBotCheck/1.0"}, method="POST")
    with opener.open(request, timeout=15) as response:
        raw = response.read(262145)
        if response.status != 200 or len(raw) > 262144: raise ValueError("bot_response_not_confirmed")
    value = json.loads(raw)
    if value.get("ok") is not True: raise ValueError("bot_request_not_confirmed")
    return value["result"]


# Yalniz lokal gosterilen random challenge-ni gonderen sexsi chat secilir; ilk /start-a etibar edilmir.
def paired_chat(updates, code, started):
    matches = set()
    for update in updates:
        message = update.get("message", {})
        chat, sender = message.get("chat", {}), message.get("from", {})
        date = message.get("date")
        if (message.get("text") == code and chat.get("type") == "private" and sender.get("is_bot") is False
            and type(chat.get("id")) is int and chat["id"] > 0 and sender.get("id") == chat["id"]
            and type(date) is int and started - 30 <= date <= time.time() + 30):
            matches.add(chat["id"])
    if len(matches) > 1: raise ValueError("ambiguous_pairing")
    return next(iter(matches)) if matches else None


# GetMe username-ni tesdiqleyir, movcud webhook-u legv etmir; yalniz challenge sahibine test gonderir.
def verify(token, emit, transport=api, wait=time.sleep, on_verified=None):
    bot = transport(token, "getMe", {})
    if bot.get("is_bot") is not True or bot.get("username") != EXPECTED_BOT:
        raise ValueError("unexpected_bot")
    if transport(token, "getWebhookInfo", {}).get("url"):
        raise ValueError("existing_webhook_requires_review")
    code = "ecafe-pair-" + secrets.token_urlsafe(24)
    started = int(time.time())
    deadline = time.monotonic() + 300
    emit({"kind": "pairing", "code": code, "bot": EXPECTED_BOT})
    for _ in range(38):
        if time.monotonic() >= deadline: break
        updates = transport(token, "getUpdates", {"limit": 100, "timeout": 0, "allowed_updates": ["message"]})
        if not isinstance(updates, list) or len(updates) > 100: raise ValueError("invalid_updates")
        chat_id = paired_chat(updates, code, started)
        if chat_id is not None:
            result = transport(token, "sendMessage", {"chat_id": chat_id,
                "text": "[TEST] ECafe Alerts connection verified. No production error occurred.",
                "protect_content": True, "link_preview_options": {"is_disabled": True}})
            if (type(result.get("message_id")) is not int or result["message_id"] <= 0
                or result.get("chat", {}).get("id") != chat_id): raise ValueError("test_delivery_not_confirmed")
            if on_verified is not None:
                on_verified(chat_id)
            return {"kind": "result", "status": "verified_test_message_sent", "credentials_saved": False}
        wait(8)
    raise ValueError("pairing_timed_out")


# Xeta cavabinda exception metni/URL, token ve Telegram profil melumatlari hec vaxt olmur.
def main():
    try:
        raw = sys.stdin.buffer.read(4097)
        if len(raw) > 4096: raise ValueError("oversized_input")
        token = json.loads(raw)["token"]
        if not isinstance(token, str) or not TOKEN.fullmatch(token): raise ValueError("invalid_token")
        result = verify(token, lambda item: print(json.dumps(item), flush=True))
        print(json.dumps(result), flush=True)
        return 0
    except Exception:
        print(json.dumps({"kind": "result", "status": "bot_check_not_confirmed", "details_withheld": True}), flush=True)
        return 1


if __name__ == "__main__": raise SystemExit(main())
