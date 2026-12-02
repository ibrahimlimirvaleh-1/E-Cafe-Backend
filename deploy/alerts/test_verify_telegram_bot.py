"""Synthetic pairing tests: no real bot token, Telegram requests, file or server changes."""

import contextlib
import io
import json
import time
import unittest
from unittest.mock import MagicMock, patch

import verify_telegram_bot as bot

TOKEN = "123456789:" + "A" * 35


class BotTests(unittest.TestCase):
    # Group, bot, basqa sender ve kohne mesajlari private owner kimi qebul etmir.
    def test_pairing_requires_exact_fresh_private_challenge(self):
        now = int(time.time())
        good = {"message": {"text": "challenge", "date": now, "chat": {"id": 42, "type": "private"}, "from": {"id": 42, "is_bot": False}}}
        self.assertEqual(bot.paired_chat([good], "challenge", now), 42)
        for change in ({"text": "wrong"}, {"date": now - 60}, {"chat": {"id": 42, "type": "group"}},
                       {"from": {"id": 43, "is_bot": False}}, {"from": {"id": 42, "is_bot": True}}):
            data = {"message": {**good["message"], **change}}
            self.assertIsNone(bot.paired_chat([data], "challenge", now))
        other = {"message": {**good["message"], "chat": {"id": 43, "type": "private"}, "from": {"id": 43, "is_bot": False}}}
        with self.assertRaises(ValueError): bot.paired_chat([good, other], "challenge", now)

    # Ilk /start ve ya ilk chat deyil, yalniz lokal challenge sahibine fixed TEST mesaji gedir.
    def test_only_paired_owner_receives_fixed_test(self):
        events, sends = [], []
        # Her cavab sintetikdir; provider melumatlari terminala cixmir.
        def transport(token, method, data):
            if method == "getMe": return {"is_bot": True, "username": bot.EXPECTED_BOT}
            if method == "getWebhookInfo": return {"url": ""}
            if method == "getUpdates":
                return [{"message": {"text": events[-1]["code"], "date": int(time.time()),
                    "chat": {"id": 42, "type": "private"}, "from": {"id": 42, "is_bot": False}}}]
            sends.append(data)
            return {"message_id": 1, "chat": {"id": 42}}
        result = bot.verify(TOKEN, events.append, transport, lambda seconds: None)
        self.assertEqual(result["status"], "verified_test_message_sent")
        self.assertFalse(result["credentials_saved"])
        self.assertEqual(sends[0]["chat_id"], 42)
        self.assertTrue(sends[0]["text"].startswith("[TEST]"))
        self.assertNotIn(TOKEN, json.dumps(events) + json.dumps(result) + json.dumps(sends))

    # Basqa bot ve aktiv webhook hec vaxt avtomatik deyisdirilmir.
    def test_existing_webhook_or_wrong_bot_is_refused(self):
        for replies in ([{"is_bot": True, "username": "wrong_bot"}],
                        [{"is_bot": True, "username": bot.EXPECTED_BOT}, {"url": "https://existing.example"}]):
            transport = MagicMock(side_effect=replies)
            with self.assertRaises(ValueError): bot.verify(TOKEN, lambda item: None, transport)
            self.assertLessEqual(transport.call_count, 2)

    # Raw exception token ehtiva etse de stdout-a sirr getmir.
    def test_error_output_never_contains_token(self):
        stdin = MagicMock(); stdin.buffer = io.BytesIO(json.dumps({"token": TOKEN}).encode())
        output = io.StringIO()
        with patch.object(bot.sys, "stdin", stdin), patch.object(bot, "verify", side_effect=RuntimeError(TOKEN)), contextlib.redirect_stdout(output):
            self.assertEqual(bot.main(), 1)
        self.assertNotIn(TOKEN, output.getvalue())
        self.assertTrue(json.loads(output.getvalue())["details_withheld"])

    # API URL-si sabitdir, sirr argv-da deyil, TLS/redirect/proxy qorumalari qalir.
    def test_api_security(self):
        response = MagicMock(); response.__enter__.return_value = response
        response.status = 200; response.read.return_value = b'{"ok":true,"result":{}}'
        opener = MagicMock(); opener.open.return_value = response
        with patch.object(bot.urllib.request, "build_opener", return_value=opener) as build:
            bot.api(TOKEN, "getMe", {})
        proxy, redirect, tls = build.call_args.args
        self.assertEqual(proxy.proxies, {})
        self.assertIsNone(redirect.redirect_request(None, None, 302, None, None, "https://evil.example"))
        self.assertTrue(tls._context.check_hostname)
        self.assertEqual(opener.open.call_args.args[0].get_method(), "POST")
        self.assertEqual(opener.open.call_args.kwargs, {"timeout": 15})
        with self.assertRaises(ValueError): bot.api(TOKEN, "deleteWebhook", {})


if __name__ == "__main__": unittest.main()
