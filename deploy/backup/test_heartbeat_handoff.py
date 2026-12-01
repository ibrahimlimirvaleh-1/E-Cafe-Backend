"""Owner-side secret handoff tests; no SSH connection or real URL is used."""

import contextlib
import io
import json
import unittest
from unittest.mock import MagicMock, patch

import configure_daily_backup as controller
import set_backup_heartbeat as handoff

URL = "https://sm.hetrixtools.net/hb/?s=" + "a" * 32


class HandoffTests(unittest.TestCase):
    # Bootstrap daily modulunu yuklemezden evvel onun heartbeat asililigini hazirlayir.
    def test_bootstrap_order(self):
        self.assertLess(controller.BOOTSTRAP.index('"backup_heartbeat"'), controller.BOOTSTRAP.index('"daily_backup"'))

    # URL stdin ile oturulur; ugursuz remote exception sirrleri ve traceback capa cixmir.
    def test_handoff_errors_are_redacted(self):
        output = io.StringIO()
        stream = MagicMock(); stream.buffer = io.BytesIO(json.dumps({"url": URL}).encode())
        with patch.object(handoff.sys, "stdin", stream), contextlib.redirect_stdout(output), \
                patch.object(handoff, "remote_result", side_effect=RuntimeError(URL)):
            self.assertEqual(handoff.main(), 1)
        self.assertNotIn(URL, output.getvalue())
        self.assertEqual(json.loads(output.getvalue())["status"], "heartbeat_setup_not_confirmed")

    # Duzelemis ve icazesiz URL ucun SSH hec baslamir.
    def test_invalid_url_never_reaches_ssh(self):
        stream = MagicMock(); stream.buffer = io.BytesIO(json.dumps({"url": "http://127.0.0.1/private"}).encode())
        with patch.object(handoff.sys, "stdin", stream), contextlib.redirect_stdout(io.StringIO()), \
                patch.object(handoff, "remote_result") as remote:
            self.assertEqual(handoff.main(), 1)
        remote.assert_not_called()

    # Yalniz sabit receipt gosterilir; token ne success cavabina, ne process argumentine yazilir.
    def test_success_uses_private_payload(self):
        stream = MagicMock(); stream.buffer = io.BytesIO(json.dumps({"url": URL}).encode())
        reply = {"status": "heartbeat_installed_waiting_for_fresh_upload", "signal_sent": False, "backup_started": False}
        output = io.StringIO()
        with patch.object(handoff.sys, "stdin", stream), contextlib.redirect_stdout(output), \
                patch.object(handoff, "remote_result", return_value=reply) as remote:
            self.assertEqual(handoff.main(), 0)
        remote.assert_called_once_with("heartbeat-install", credentials={"url": URL})
        self.assertNotIn(URL, output.getvalue())


if __name__ == "__main__": unittest.main()
