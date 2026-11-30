"""Docker commands are mocked; no real database, daemon or production call."""

import copy
import json
import os
from pathlib import Path
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

import restore_local as subject


class FakeDocker:
    # Minimal Docker API modeli yalniz test scope/ownership davranisini saxlayir.
    def __init__(self):
        self.calls, self.volumes, self.containers = [], {}, {}
        self.context = "desktop-linux"

    # Label, mount ve network metadatasini mock edir; hec bir proqram baslatmir.
    def call(self, args, **kwargs):
        self.calls.append(args)
        if args[:2] == ["volume", "inspect"]:
            if args[2] not in self.volumes: raise ValueError("not_found")
            return json.dumps([self.volumes[args[2]]]).encode()
        if args[:2] == ["volume", "create"]:
            labels = dict(args[i + 1].split("=", 1) for i, v in enumerate(args) if v == "--label")
            self.volumes[args[-1]] = {"Name": args[-1], "Labels": labels}
            return args[-1].encode()
        if args[0] == "create":
            labels = dict(args[i + 1].split("=", 1) for i, v in enumerate(args) if v == "--label")
            mount = dict(v.split("=", 1) for v in args[args.index("--mount") + 1].split(","))
            identifier = ("a" if args[args.index("--name") + 1].endswith("-pg") else "b") * 64
            self.containers[identifier] = {"Id": identifier, "Name": "/" + args[args.index("--name") + 1],
                "Config": {"Labels": labels}, "HostConfig": {"NetworkMode": "none", "Privileged": False, "ReadonlyRootfs": True, "PortBindings": {}},
                "Mounts": [{"Type": "volume", "Name": mount["src"], "Destination": mount["dst"]}]}
            return identifier.encode()
        if args[0] == "inspect": return json.dumps([self.containers[args[1]]]).encode()
        return b""


class LocalRestoreTests(unittest.TestCase):
    # Qorunan test konfiqurasiyasi ucun yalniz temporary qovluq yaradir.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ecafe-lab-test-")
        self.addCleanup(self.temp.cleanup)
        self.work = Path(self.temp.name)
        self.docker = FakeDocker()
        self.lab = subject.Lab(self.docker, self.work, "c" * 32)

    # TCP, SSH ve remote socket/override her halda redd edilir.
    def test_local_endpoint_only(self):
        for local in subject.LOCAL_PIPES: subject.validate_endpoint(local, {})
        for remote in ["ssh://deploy@production", "tcp://127.0.0.1:2375", "tcp://remote:2376", "unix:///other.sock"]:
            with self.assertRaises(ValueError): subject.validate_endpoint(remote, {})
        for key in ["DOCKER_HOST", "DOCKER_CONTEXT"]:
            with self.assertRaises(ValueError): subject.validate_endpoint(next(iter(subject.LOCAL_PIPES)), {key: "override"})

    # Canli ad/resource suffixi ile testden kenara cixmaq olmur.
    def test_foreign_resource_names(self):
        with self.assertRaises(ValueError): self.lab.name("ecafe-postgres")
        with self.assertRaises(ValueError): self.lab.guard("ecafe-postgres")
        with self.assertRaises(ValueError): self.lab.guard_volume("ecafe_postgres_data")
        self.assertEqual(self.docker.calls, [])

    # Iki resource network none, readonly rootfs ve yalniz named test volume ile qurulur.
    def test_container_creation_guards(self):
        for kind in ["pg", "minio"]:
            self.lab.create(kind, "sha256:" + "d" * 64)
        creates = [args for args in self.docker.calls if args[0] == "create"]
        self.assertEqual(len(creates), 2)
        for args in creates:
            self.assertEqual(args[args.index("--network") + 1], "none")
            for flag in ["--read-only", "--cap-drop", "--security-opt", "--pids-limit", "--memory", "--cpus", "--no-healthcheck"]: self.assertIn(flag, args)
            for unsafe in ["--privileged", "--publish", "-p", "--net=host"]: self.assertNotIn(unsafe, args)
            self.assertNotIn("type=bind", " ".join(args))
        self.assertNotIn("MINIO_ROOT_PASSWORD=", " ".join(" ".join(v) for v in self.docker.calls))
        pg_capabilities = [creates[0][i + 1] for i, value in enumerate(creates[0]) if value == "--cap-add"]
        self.assertEqual(set(pg_capabilities), {"CHOWN", "FOWNER", "DAC_OVERRIDE", "SETUID", "SETGID"})
        self.assertIn("unix_socket_directories=/var/run/postgresql", creates[0])
        self.assertNotIn("--cap-add", creates[1])

    # MC_HOST_lab kimi case-sensitive env qebul edilir, amma newline injection redd edilir.
    def test_test_password_not_in_argv(self):
        path = self.lab.environment("synthetic", {"MC_HOST_lab": "http://synthetic-test-secret@127.0.0.1:9000"})
        self.assertIn(b"MC_HOST_lab=", path.read_bytes())
        with self.assertRaises(ValueError): self.lab.environment("bad", {"OK": "value\nOTHER=bad"})

    # Ownership label deyisibse hec bir stop/rm emri verilmir.
    def test_wrong_label_blocks_cleanup(self):
        container = self.lab.create("pg", "sha256:" + "d" * 64)
        self.docker.containers[container]["Config"]["Labels"][subject.LABEL + ".run"] = "foreign"
        self.docker.calls.clear()
        self.assertFalse(self.lab.stop(True))
        self.assertFalse(any(args[0] in {"stop", "rm"} for args in self.docker.calls))

    # Network, published port, privileged ve host mount execden evvel yoxlanir.
    def test_tampered_isolation_blocks_exec(self):
        container = self.lab.create("pg", "sha256:" + "d" * 64)
        original = copy.deepcopy(self.docker.containers[container])
        for case in ["network", "ports", "privileged", "bind"]:
            data = copy.deepcopy(original)
            if case == "network": data["HostConfig"]["NetworkMode"] = "bridge"
            elif case == "ports": data["HostConfig"]["PortBindings"] = {"5432/tcp": []}
            elif case == "privileged": data["HostConfig"]["Privileged"] = True
            else: data["Mounts"] = [{"Type": "bind", "Source": "/", "Destination": "/host"}]
            self.docker.containers[container] = data
            with self.subTest(case=case), self.assertRaises(ValueError): self.lab.execute(container, ["psql"])

    # Cleanup opt-in deyilse yalniz stop edilir, rm ve volume rm yoxdur.
    def test_default_stops_without_deleting(self):
        self.lab.create("pg", "sha256:" + "d" * 64)
        self.assertTrue(self.lab.stop(False))
        self.assertTrue(any(args[0] == "stop" for args in self.docker.calls))
        self.assertFalse(any(args[0] == "rm" or args[:2] == ["volume", "rm"] for args in self.docker.calls))

    # Opt-in cleanup exact iki created ID-ni ve iki label-verified volume-ni silir; prune yoxdur.
    def test_opt_in_cleanup(self):
        ids = [self.lab.create(kind, "sha256:" + "d" * 64) for kind in ["pg", "minio"]]
        self.assertTrue(self.lab.stop(True))
        self.assertEqual({args[1] for args in self.docker.calls if args[0] == "rm"}, set(ids))
        self.assertEqual(len([args for args in self.docker.calls if args[:2] == ["volume", "rm"]]), 2)
        self.assertFalse(any("prune" in args for args in self.docker.calls))
        self.assertFalse(any(self.work.glob("*-test.env")))

    # Metadata shell arqumenti deyil; control/semicolon injection qebul edilmir.
    def test_object_metadata_guard(self):
        self.assertEqual(subject.metadata_argument({"content_type": "image/png", "metadata": {}}), "Content-Type=image/png")
        for value in ["bad;second=value", "bad\nvalue"]:
            with self.assertRaises(ValueError): subject.metadata_argument({"content_type": value})

    # Hazirliq, pg_restore ve say yoxlamasi entrypoint ile eyni socketden istifade edir.
    def test_database_commands_use_entrypoint_socket(self):
        from unittest.mock import MagicMock
        (self.work / "database.dump").write_bytes(b"synthetic-dump")
        lab = MagicMock()
        lab.execute.side_effect = [b"", json.dumps({"table_count": 1, "total_rows": 1,
            "unvalidated_constraints": 0, "active_file_keys": []}).encode()]
        with patch.object(subject, "wait_ready") as ready:
            subject.restore_database(lab, "synthetic-container", self.work)
        commands = [ready.call_args.args[2], *(call.args[1] for call in lab.execute.call_args_list)]
        for command in commands:
            self.assertEqual(command[command.index("-h") + 1], "/var/run/postgresql")

    # Sonraki emrlerin global host/context override formasini da redd edir.
    def test_command_target_override(self):
        docker = subject.Docker.__new__(subject.Docker)
        docker.context = "desktop-linux"
        with patch.object(docker, "call_raw") as call:
            for value in ["--host=ssh://production", "--context=remote", "-Htcp://remote", "--context"]:
                with self.assertRaises(ValueError): docker.call([value, "info"])
            call.assert_not_called()

    # Credential helper ucun PATH yalniz child prosesde tamamlanir; global env toxunulmur.
    def test_credential_helper_path_process_only(self):
        from types import SimpleNamespace
        docker = subject.Docker.__new__(subject.Docker)
        docker.executable = str(self.work / "docker.exe")
        before = os.environ.get("PATH", "")
        with patch.object(subject.subprocess, "run", return_value=SimpleNamespace(returncode=0, stdout=b"ok")) as run:
            self.assertEqual(docker.call_raw(["version"]), b"ok")
        self.assertEqual(os.environ.get("PATH", ""), before)
        self.assertTrue(run.call_args.kwargs["env"]["PATH"].startswith(str(self.work) + os.pathsep))

    # Latest tag yox, konkret digest ve release/platform uygunlugu sertdir.
    def test_images_are_pinned(self):
        self.assertRegex(subject.MINIO_IMAGE, r"^minio/minio@sha256:[0-9a-f]{64}$")
        self.assertNotIn("latest", subject.MINIO_IMAGE)
        docker = subject.Docker.__new__(subject.Docker)
        image = {"Id": "sha256:" + "d" * 64, "Os": "linux", "Architecture": "amd64",
                 "Config": {"Labels": {"version": subject.MINIO_VERSION}}}
        with patch.object(docker, "call", return_value=json.dumps([image]).encode()):
            self.assertEqual(docker.image(subject.MINIO_IMAGE), image["Id"])
            image["Config"]["Labels"]["version"] = "wrong"
        with patch.object(docker, "call", return_value=json.dumps([image]).encode()):
            with self.assertRaises(ValueError): docker.image(subject.MINIO_IMAGE)
        with self.assertRaises(ValueError): docker.image("minio/minio:latest")


class RestoreFlowTests(unittest.TestCase):
    # Tam axin ucun sadece sintetik identity fayli yaradir; heqiqi backup acilmir.
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="ECafe-RestoreTest-")
        self.addCleanup(self.temp.cleanup)
        self.work = Path(self.temp.name)
        self.identity = self.work / "synthetic-identity.age"
        self.identity.write_bytes(b"synthetic-encrypted-identity")
        self.args = SimpleNamespace(docker="unused", backup="unused", identity=str(self.identity),
            work=str(self.work), preflight=False, pull_images=False, cleanup=True)

    # Docker baglidirsa age ve restore hec baslamir, error sirr vermir.
    def test_preflight_fail_before_decryption(self):
        self.args.preflight = True
        with patch.object(subject, "Docker", side_effect=ValueError("local_docker_command_failed")), patch.object(subject.archive, "decrypt_and_validate") as decrypt:
            result = subject.perform(self.args)
        self.assertEqual(result["error_code"], "local_docker_command_failed")
        self.assertFalse(result["production_touched"])
        decrypt.assert_not_called()

    # Mock real restore merhelelerinin ardicilligini ve finally cleanup-i yoxlayir.
    def run_flow(self, fail_database=False):
        from unittest.mock import MagicMock
        docker = MagicMock()
        docker.context = "desktop-linux"
        lab = MagicMock()
        lab.create.side_effect = ["test-pg", "test-minio"]
        lab.stop.return_value = True
        inventory = {"objects": [{"key": "synthetic-key"}], "manifest": {"active_file_references": 1}}
        database = {"table_count": 2, "total_rows": 3, "unvalidated_constraints": 0, "active_file_keys": ["synthetic-key"]}
        with patch.object(subject, "Docker", return_value=docker), patch.object(subject, "Lab", return_value=lab), \
             patch.object(subject.archive, "verify_ciphertext"), patch.object(subject.crypto, "ensure_tools", return_value=("unused", "unused")), \
             patch.object(subject.archive, "decrypt_and_validate", return_value=inventory), \
             patch.object(subject, "restore_database", return_value=database, side_effect=ValueError("synthetic-private-secret") if fail_database else None), \
             patch.object(subject, "restore_objects", return_value=1) as objects:
            result = subject.perform(self.args)
        lab.stop.assert_called_once_with(True)
        self.assertFalse(any(self.work.glob("payload-*")))
        self.assertNotIn("synthetic-private-secret", json.dumps(result))
        return result, objects

    # Ugur receipt-i app/canli config icra edilmediyini ve aggregate saylari saxlayir.
    def test_verified_flow(self):
        result, _ = self.run_flow()
        self.assertEqual(result["status"], "restore_verified")
        self.assertEqual(result["object_checksums_verified"], 1)
        self.assertFalse(result["application_started"])
        self.assertFalse(result["original_config_executed"])
        self.assertTrue(result["cleanup_completed"])

    # DB fail olsa MinIO ve ugur receipt-i yoxdur, cleanup yine isleyir.
    def test_failed_database_flow(self):
        result, objects = self.run_flow(True)
        self.assertEqual(result["status"], "restore_not_verified")
        self.assertEqual(result["phase"], "restoring_isolated_postgres")
        objects.assert_not_called()


if __name__ == "__main__":
    unittest.main()
