"""Deployment packaging regressions; fake Docker only, no server or DB access."""

import importlib.util
import json
from pathlib import Path
import subprocess
import shutil
import textwrap
import tempfile
import unittest
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location("runtime_package", Path(__file__).with_name("prepare_runtime_package.py"))
package = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(package)
REVISION = "a" * 40


class RuntimePackageTests(unittest.TestCase):
    def setUp(self):
        """Her test ucun yalniz oz muveqqeti repo ve sintetik Docker cavablarini yaradir."""
        self.temporary = tempfile.TemporaryDirectory()
        self.addCleanup(self.temporary.cleanup)
        self.root = Path(self.temporary.name)
        self.original = "FROM synthetic-sdk AS build\n"
        (self.root / "Dockerfile").write_text(self.original)
        target = self.root / "deploy/api/Dockerfile.prebuilt"
        target.parent.mkdir(parents=True)
        target.write_text("FROM synthetic-runtime AS api\n")
        self.calls = []

    def fake_docker(self, *arguments, **options):
        """Build/export neticelerini sabit fayllarla evez edir, real Docker isletmir."""
        self.calls.append(arguments)
        if arguments[0] == "create":
            return ("1" if "-api:" in arguments[1] else "2") * 64
        if arguments[0] == "cp":
            assembly = "ECafe.Api" if arguments[1].startswith("1") else "ECafe.Migrator"
            destination = Path(arguments[2])
            for extension in (".dll", ".deps.json", ".runtimeconfig.json"):
                (destination / (assembly + extension)).write_text("synthetic")

    def test_both_complete_exports_precede_runtime_dockerfile_replacement(self):
        with patch.object(package, "docker", self.fake_docker):
            package.prepare(self.root, REVISION)
        self.assertNotEqual(self.original, (self.root / "Dockerfile").read_text())
        for service in ("api", "migrator"):
            release = json.loads((self.root / ".deploy-publish" / service / "ECafe.Release.json").read_text())
            self.assertEqual({"commit": REVISION, "builtOnRunner": True}, release)
        self.assertEqual(2, sum(call[0] == "build" for call in self.calls))
        self.assertEqual([("rm", "1" * 64), ("rm", "2" * 64)], [call for call in self.calls if call[0] == "rm"])
        self.assertFalse(any(call[0] in ("run", "start", "prune", "stop") for call in self.calls))

    def test_invalid_commit_never_runs_docker_or_changes_package(self):
        for revision in ("", "main", "a" * 39, "A" * 40, "a" * 40 + ";touch bad"):
            with self.subTest(revision=revision), patch.object(package, "docker") as docker:
                with self.assertRaises(ValueError):
                    package.prepare(self.root, revision)
                docker.assert_not_called()
        self.assertEqual(self.original, (self.root / "Dockerfile").read_text())

    def test_stale_staging_is_not_overwritten_or_deleted(self):
        staging = self.root / ".deploy-publish"
        staging.mkdir()
        sentinel = staging / "keep"
        sentinel.write_text("previous")
        with patch.object(package, "docker") as docker, self.assertRaises(ValueError):
            package.prepare(self.root, REVISION)
        docker.assert_not_called()
        self.assertEqual("previous", sentinel.read_text())

    def test_failed_build_does_not_replace_sdk_dockerfile(self):
        with patch.object(package, "docker", side_effect=subprocess.CalledProcessError(1, "docker")):
            with self.assertRaises(subprocess.CalledProcessError):
                package.prepare(self.root, REVISION)
        self.assertEqual(self.original, (self.root / "Dockerfile").read_text())
        self.assertFalse((self.root / ".deploy-publish").exists())

    def test_incomplete_migrator_does_not_publish_half_release(self):
        def incomplete(*arguments, **options):
            # Tam API olsa da yarimciq migrator paketin ugurlu sayilmasina imkan vermir.
            result = self.fake_docker(*arguments, **options)
            if arguments[0] == "cp" and arguments[1].startswith("2"):
                (Path(arguments[2]) / "ECafe.Migrator.runtimeconfig.json").unlink()
            return result
        with patch.object(package, "docker", incomplete), self.assertRaises(ValueError):
            package.prepare(self.root, REVISION)
        self.assertEqual(self.original, (self.root / "Dockerfile").read_text())
        self.assertFalse((self.root / ".deploy-publish").exists())
        self.assertIn(("rm", "2" * 64), self.calls)

    def test_copy_failure_removes_only_its_stopped_export_container(self):
        def failing_copy(*arguments, **options):
            # Export xetasi yalniz oz konteynerinin temizlenmesinden sonra qaytarilir.
            if arguments[0] == "cp":
                raise subprocess.CalledProcessError(1, "docker cp")
            return self.fake_docker(*arguments, **options)
        with patch.object(package, "docker", failing_copy), self.assertRaises(subprocess.CalledProcessError):
            package.prepare(self.root, REVISION)
        self.assertEqual([("rm", "1" * 64)], [call for call in self.calls if call[0] == "rm"])
        self.assertEqual(self.original, (self.root / "Dockerfile").read_text())

    def test_untrusted_container_identifier_is_not_used_as_command_arguments(self):
        with patch.object(package, "docker", return_value="bad-id; arbitrary") as docker:
            with self.assertRaises(ValueError):
                package.export_application("image", self.root / "output")
        self.assertEqual(1, docker.call_count)

    def test_empty_runtime_artifact_is_rejected(self):
        directory = self.root / "empty"
        directory.mkdir()
        (directory / "ECafe.Api.dll").touch()
        with self.assertRaises(ValueError):
            package.validate_application(directory, "ECafe.Api")

    def test_runner_builds_pin_the_native_artifact_platform(self):
        """Her iki native export-un SSH-de yoxlanan amd64 hedefinde quruldugunu tesdiqleyir."""
        with patch.object(package, "docker", self.fake_docker):
            package.prepare(self.root, REVISION)
        builds = [call for call in self.calls if call[0] == "build"]
        self.assertEqual(2, len(builds))
        for build in builds:
            self.assertIn("--platform", build)
            self.assertEqual("linux/amd64", build[build.index("--platform") + 1])

    def test_ssh_rejects_incompatible_host_before_source_or_container_changes(self):
        """Workflow-un real shell qorumasi yalniz x86_64 hostu kecirir, digerlerinde yazidan evvel dayanir."""
        workflow = (Path(__file__).resolve().parents[2] / ".github/workflows/deploy-dev.yml").read_text()
        guard = textwrap.dedent(workflow.split("          script: |\n", 1)[1].split("            APP_PATH=", 1)[0])
        self.assertIn('case "$(uname -m)" in', guard)
        self.assertLess(workflow.index('case "$(uname -m)" in'), workflow.index('rm -rf "$APP_PATH/backend"'))
        shell = shutil.which("bash")
        if not shell:
            self.skipTest("Bash is required to execute the workflow architecture guard")
        for architecture, allowed in (("x86_64", True), ("aarch64", False), ("arm64", False), ("", False)):
            with self.subTest(architecture=architecture):
                fake_uname = "uname() { printf '%s\\n' '" + architecture + "'; }\n"
                result = subprocess.run([shell, "-c", fake_uname + guard + "\nprintf 'SOURCE_TOUCH_SENTINEL\\n'\n"],
                                        capture_output=True, text=True, timeout=30)
                self.assertEqual(allowed, result.returncode == 0)
                self.assertEqual(allowed, "SOURCE_TOUCH_SENTINEL" in result.stdout)
                if not allowed:
                    self.assertIn("requires an x86_64 host", result.stderr)

    def test_runtime_stages_keep_versions_users_libraries_and_have_no_compiler(self):
        root = Path(__file__).resolve().parents[2]
        runtime = (root / "deploy/api/Dockerfile.prebuilt").read_text()
        original = (root / "Dockerfile").read_text()
        for target in ("api", "migrator"):
            stage = original.split(" AS " + target + "\n", 1)[1].split("\nFROM ", 1)[0]
            runtime_stage = runtime.split(" AS " + target + "\n", 1)[1].split("\nFROM ", 1)[0]
            expected = stage.replace("COPY --from=build /app/" + target + " .", "COPY .deploy-publish/" + target + "/ .")
            self.assertEqual(expected.strip(), runtime_stage.strip())
        self.assertNotIn("dotnet/sdk", runtime)
        self.assertNotIn("dotnet publish", runtime)
        self.assertNotIn("dotnet restore", runtime)
        self.assertEqual(2, runtime.count("mcr.microsoft.com/dotnet/aspnet:10.0.16-noble"))


if __name__ == "__main__":
    unittest.main()
