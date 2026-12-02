import json
import os
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch
from contextlib import ExitStack
from types import SimpleNamespace

import install_relay as installer
import provision_relay
import prepare_relay
import prepare_relay_server
import io
import tarfile


# Sintetik melumatlar real acarlara oxsar olsa da hec bir xarici servise gonderilmir.
def config():
    return {"SigningSecret": "synthetic-secret-" + "x" * 32, "TelegramToken": "123456789:" + "a" * 35,
            "ChatId": 123, "ProjectId": "4511864314527744", "Organization": "ecafe-yr",
            "Environment": "Production", "DataDirectory": "/data", "ListenUrl": "http://0.0.0.0:8080", "EnableDelivery": True}


SOURCE = """{
 log default {
  format filter {
   fields {
    request delete
    uri delete
    headers delete
   }
  }
 }
}
2-28-52-34.sslip.io {
 handle {
  reverse_proxy frontend:80
 }
}
portfolio.example.test {
 reverse_proxy portfolio:80
}
"""


class InstallerTests(unittest.TestCase):
    # Format ve tenant/env/routing sabitleri ayrica qorunur.
    def test_configuration_rejects_scope_changes(self):
        self.assertEqual(installer.validate_config(config()), config())
        for field, value in [("ChatId", -100), ("ChatId", True), ("ChatId", 2**64),
                ("SigningSecret", "short"), ("SigningSecret", "x" * 40 + "\n"), ("TelegramToken", "invalid"),
                ("ProjectId", "42"), ("Organization", "another"), ("Environment", "Development"),
                ("DataDirectory", "/opt/ecafe"), ("ListenUrl", "http://0.0.0.0:80"), ("EnableDelivery", False)]:
            item = config()
            item[field] = value
            with self.subTest(field=field), self.assertRaises(ValueError):
                installer.validate_config(item)

    # Son respond yalniz route daxilinde olur: Caddy directive siralamasi webhook-u 404 etmir.
    def test_candidate_is_scoped_and_ordered(self):
        result = installer.caddy_candidate(SOURCE)
        self.assertEqual(result.replace("\n" + installer.ROUTE, ""), SOURCE)
        self.assertIn("route {\n            reverse_proxy", result)
        self.assertEqual(result.count("respond 404"), 1)
        for source in [SOURCE + installer.MARKER, SOURCE.replace("headers delete", ""),
                SOURCE.replace(installer.HOST, "other.example"), SOURCE + SOURCE]:
            with self.assertRaises(ValueError):
                installer.caddy_candidate(source)

    # SSH argv-da credential yoxdur, stdine mehdud JSON gedir; raw stderr cixisa dusmur.
    def test_provision_uses_paired_chat_and_stdin_only(self):
        calls = []
        receipt = {"status": "relay_ready", "mode": "0600", "directory_mode": "0700",
                   "existing_containers_unchanged": True, "sentry_rule_configured": False}
        def pair(token, emit, on_verified):
            on_verified(123)
        def run(args, **kwargs):
            calls.append((args, kwargs))
            return SimpleNamespace(returncode=0, stdout=json.dumps(receipt).encode(), stderr=b"private")
        with patch.dict(os.environ, {"WINDIR": "C:/Windows"}):
            result = provision_relay.provision(config()["TelegramToken"], config()["SigningSecret"], lambda _: None, pair, run)
        self.assertEqual(result["status"], "relay_ready")
        args, options = calls[0]
        self.assertNotIn(config()["TelegramToken"], " ".join(args))
        self.assertNotIn(config()["SigningSecret"], " ".join(args))
        self.assertIn("StrictHostKeyChecking=yes", args)
        self.assertTrue(options["capture_output"])
        self.assertEqual(json.loads(options["input"])["ChatId"], 123)

    # Chat tesdiqlenmeyibse hec bir SSH emeliyyati olmur.
    def test_unpaired_owner_cannot_install(self):
        with self.assertRaises(ValueError):
            provision_relay.provision(config()["TelegramToken"], config()["SigningSecret"], lambda _: None,
                lambda *args, **kwargs: None, lambda *args, **kwargs: self.fail("SSH must not run"))

    # Paket yalniz exact source allowlist-i dasiyir; secret/bin/obj olmur.
    def test_public_archive_roundtrip(self):
        sources = prepare_relay.public_sources()
        self.assertFalse(any("bin/" in name or "obj/" in name or name.endswith(".json") and name != "global.json" for name in sources))
        with tempfile.TemporaryDirectory() as folder:
            prepare_relay_server.extract_public(prepare_relay.archive_sources(sources), Path(folder))
            for name, value in sources.items():
                self.assertEqual((Path(folder) / name).read_bytes(), value)

    # Tar traversal/link ve icazesiz konfiqurasiya fayllari extract olunmadan redd edilir.
    def test_archive_rejects_path_traversal_symlink_and_secret(self):
        for name, linked in [("../escape", False), ("deploy/alerts/relay.json", False), ("global.json", True)]:
            buffer = io.BytesIO()
            with tarfile.open(fileobj=buffer, mode="w") as archive:
                item = tarfile.TarInfo(name)
                item.size = 1
                if linked:
                    item.type = tarfile.SYMTYPE
                    item.linkname = "/etc/passwd"
                    item.size = 0
                archive.addfile(item, io.BytesIO(b"x"))
            with tempfile.TemporaryDirectory() as folder, self.assertRaises(ValueError):
                prepare_relay_server.extract_public(buffer.getvalue(), Path(folder))


@unittest.skipIf(os.name != "posix", "Linux permission/rollback tests run in isolated server temp directory")
class LinuxActivationTests(unittest.TestCase):
    # Fake Docker/HTTP ile heqiqi private fayl ve rollback davranisi yoxlanilir; canli servis istifade olunmur.
    def exercise(self, fail=False):
        with tempfile.TemporaryDirectory(prefix="ecafe-relay-unit-") as folder, ExitStack() as stack:
            home = Path(folder)
            (home / ".config").mkdir()
            runtime = home / "runtime"
            runtime.mkdir()
            (runtime / "prepared.json").write_text(json.dumps({"image": "ecafe-alert-relay:prepared-" + "a" * 16, "image_id": "image-id"}))
            caddy = home / "Caddyfile"
            caddy.write_text(SOURCE)
            commands = []
            def command(args, data=None, timeout=60):
                commands.append(args)
                if args[:3] == ["docker", "image", "inspect"]:
                    return b'[{"Id":"image-id"}]'
                return b""
            for name, value in {"HOME": home, "RUNTIME": runtime, "PRIVATE": home / ".config/ecafe-alerts", "CADDY": caddy}.items():
                stack.enter_context(patch.object(installer, name, value))
            stack.enter_context(patch.object(Path, "home", return_value=home))
            stack.enter_context(patch.object(os, "getuid", return_value=1000))
            # Test sahibinin uid-si deploy olmaya biler; qovluq qaydasi ayrica asagida yoxlanir.
            def private_dir(path):
                path.mkdir(mode=0o700, exist_ok=True)
            stack.enter_context(patch.object(installer, "private_directory", side_effect=private_dir))
            stack.enter_context(patch.object(installer, "command", side_effect=command))
            stack.enter_context(patch.object(installer, "inventory", return_value={"/api": ("same",)}))
            stack.enter_context(patch.object(installer.subprocess, "run", return_value=SimpleNamespace(returncode=1)))
            stack.enter_context(patch.object(installer, "http_status", side_effect=lambda url: 503 if fail and "/ops-alerts/" in url else 200))
            result = installer.activate(config())
            secret_file = home / ".config/ecafe-alerts/relay.json"
            self.assertEqual(secret_file.stat().st_mode & 0o777, 0o600)
            self.assertEqual(secret_file.parent.stat().st_mode & 0o777, 0o700)
            self.assertFalse(any(args[:2] in (["docker", "rm"], ["docker", "restart"]) for args in commands))
            if fail:
                self.assertTrue(result["rollback_confirmed"])
                self.assertEqual(caddy.read_text(), SOURCE)
                self.assertIn(["docker", "stop", "--time", "15", installer.CONTAINER], commands)
            else:
                self.assertEqual(result["status"], "relay_ready")
                self.assertIn(installer.MARKER, caddy.read_text())
            return result

    def test_activation(self):
        self.exercise()

    def test_failed_public_check_rolls_back_only_relay(self):
        self.exercise(fail=True)

    def test_private_directory_refuses_symlink_and_broad_permissions(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "private"
            installer.private_directory(path)
            path.chmod(0o755)
            with self.assertRaises(ValueError):
                installer.private_directory(path)
            link = Path(folder) / "link"
            link.symlink_to(path)
            with self.assertRaises(ValueError):
                installer.private_directory(link)

    def test_proxy_concurrent_change_is_not_overwritten(self):
        with tempfile.TemporaryDirectory() as folder:
            path = Path(folder) / "Caddyfile"
            path.write_bytes(b"other-deploy")
            with patch.object(installer, "CADDY", path), self.assertRaises(ValueError):
                installer.replace_caddy(b"expected", b"replacement")
            self.assertEqual(path.read_bytes(), b"other-deploy")


if __name__ == "__main__":
    unittest.main()
