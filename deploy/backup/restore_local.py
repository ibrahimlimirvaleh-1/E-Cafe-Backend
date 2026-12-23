"""Local-only PostgreSQL/MinIO restore drill. Never reads a production endpoint."""

import argparse
from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import secrets
import shutil
import subprocess
import time
import uuid

import backup_crypto as crypto
from backup_approval import load_receipt, RECIPIENT_SHA256
import restore_archive as archive

POSTGRES_IMAGE = "postgres@sha256:4717f90960a225c2d1c5dac50508c401230f693ff626e06e84e6db0a68ded508"
MINIO_IMAGE = "minio/minio@sha256:14cea493d9a34af32f524e538b8346cf79f3321eff8e708c1e2960462bd8936e"
MINIO_VERSION = "RELEASE.2025-09-07T16-13-09Z"
POSTGRES_SOCKET = "/var/run/postgresql"
LABEL = "com.ecafe.restore-test"
LOCAL_PIPES = {"npipe:////./pipe/docker_engine", "npipe:////./pipe/dockerDesktopLinuxEngine"}


# Yalniz lokal pipe/socket qebul edilir; SSH/TCP ve env override ile canli servere kecid baglanir.
def validate_endpoint(endpoint, environment):
    if environment.get("DOCKER_HOST") or environment.get("DOCKER_CONTEXT"):
        raise ValueError("docker_environment_override_not_allowed")
    if endpoint not in LOCAL_PIPES and endpoint != "unix:///var/run/docker.sock":
        raise ValueError("local_docker_required")


class Docker:
    # CLI context evvel yoxlanir, her sonraki emr eyni context ile sabitlenir.
    def __init__(self, executable):
        self.executable = str(executable)
        if not Path(executable).is_absolute() or not Path(executable).is_file(): raise ValueError("docker_executable_missing")
        if os.environ.get("DOCKER_HOST") or os.environ.get("DOCKER_CONTEXT"):
            raise ValueError("docker_environment_override_not_allowed")
        context = self.call_raw(["context", "show"]).decode().strip()
        if not re.fullmatch(r"[A-Za-z0-9][A-Za-z0-9_.-]{0,100}", context): raise ValueError("invalid_context")
        data = json.loads(self.call_raw(["context", "inspect", context]))
        validate_endpoint(data[0]["Endpoints"]["docker"]["Host"], os.environ)
        self.context = context
        info = json.loads(self.call(["info", "--format", "{{json .}}"], timeout=20))
        if info.get("OSType") != "linux" or info.get("Architecture") not in {"x86_64", "amd64"}:
            raise ValueError("local_linux_amd64_engine_required")

    # Ham Docker stderr/stdout terminala yayilmir; error yalniz sabit statusa cevrilir.
    def call_raw(self, args, stdin=None, timeout=90, output=True):
        input_options = {"input": stdin} if isinstance(stdin, bytes) else {"stdin": stdin}
        environment = os.environ.copy()
        # Docker-in oz credential helper-i tapilsin; yalniz bu child prosesin PATH-i deyisir.
        environment["PATH"] = str(Path(self.executable).parent) + os.pathsep + environment.get("PATH", "")
        result = subprocess.run([self.executable, *args], **input_options,
            stdout=subprocess.PIPE if output else subprocess.DEVNULL,
            stderr=subprocess.DEVNULL, timeout=timeout, check=False, env=environment)
        if result.returncode: raise ValueError("local_docker_command_failed")
        return result.stdout if output else b""

    # Caller Docker host/context parametrini deyise bilmir.
    def call(self, args, **kwargs):
        if any(v in {"--context", "--host", "-H"} or v.startswith(("--context=", "--host=", "-H")) for v in args):
            raise ValueError("docker_target_override")
        return self.call_raw(["--context", self.context, *args], **kwargs)

    # Image tagi run vaxti deyil, preflightde immutable lokal image ID-sine cevrilir.
    def image(self, reference, pull=False):
        if reference not in {POSTGRES_IMAGE, MINIO_IMAGE}: raise ValueError("unapproved_image")
        data = None
        # Lokal image-store ilk oxunuşda keçici 404 verə bilər; yalnız eyni pinned ref təkrar oxunur.
        for attempt in range(4):
            try:
                data = json.loads(self.call(["image", "inspect", reference]))[0]
                break
            except ValueError:
                if attempt < 3: time.sleep(0.25 * (2 ** attempt))
        if data is None:
            if not pull: raise ValueError("approved_image_not_cached")
            self.call(["pull", reference], timeout=900, output=False)
            data = json.loads(self.call(["image", "inspect", reference]))[0]
        image_id = data["Id"]
        if not re.fullmatch(r"sha256:[0-9a-f]{64}", image_id): raise ValueError("invalid_image_id")
        if data.get("Os") != "linux" or data.get("Architecture") != "amd64": raise ValueError("wrong_image_platform")
        if reference == MINIO_IMAGE and data.get("Config", {}).get("Labels", {}).get("version") != MINIO_VERSION:
            raise ValueError("wrong_minio_version")
        return image_id


class Lab:
    # Her resource yeni random run labeli ile yaranir; canli adlar ve volume-lar qebul olunmur.
    def __init__(self, docker, work, token=None):
        self.docker, self.work = docker, Path(work)
        self.token = token or uuid.uuid4().hex
        if not re.fullmatch(r"[0-9a-f]{32}", self.token): raise ValueError("invalid_run_token")
        self.prefix = "ecafe-restoretest-" + self.token
        self.containers, self.volumes, self.env_files = [], [], []

    # Resource adinin cari run-a aid oldugunu sert yoxlayir.
    def name(self, suffix):
        if suffix not in {"pg", "minio", "pgdata", "miniodata"}: raise ValueError("invalid_resource_suffix")
        return self.prefix + "-" + suffix

    # Label-ler volume cleanup ve exec ucun eyni ownership meyaridir.
    def labels(self):
        return ["--label", LABEL + ".run=" + self.token, "--label", LABEL + ".purpose=isolated-restore"]

    # Movcud volume istifade edilmir; yeni volume-nin labeli tesdiq edilir.
    def volume(self, suffix):
        name = self.name(suffix)
        try:
            self.docker.call(["volume", "inspect", name])
        except ValueError:
            pass
        else:
            raise ValueError("restore_volume_already_exists")
        self.docker.call(["volume", "create", *self.labels(), name])
        self.volumes.append(name)
        self.guard_volume(name)
        return name

    # Test parollari argv-da deyil, yalniz qorunan lokal env faylinda yaranir.
    def environment(self, suffix, values):
        path = self.work / (suffix + "-test.env")
        if any(not re.fullmatch(r"[A-Za-z_][A-Za-z0-9_]*", key) or "\n" in value or "\r" in value for key, value in values.items()):
            raise ValueError("invalid_test_environment")
        crypto.write_new(path, ("\n".join(key + "=" + value for key, value in values.items()) + "\n").encode("ascii"))
        self.env_files.append(path)
        return path

    # No-network/read-only/rootfs/resource limits ile yalniz yeni test konteyneri yaradir.
    def create(self, kind, image_id):
        if kind not in {"pg", "minio"}: raise ValueError("invalid_container_kind")
        volume = self.volume("pgdata" if kind == "pg" else "miniodata")
        password = secrets.token_hex(24)
        if kind == "pg":
            values = {"POSTGRES_USER": "restore_admin", "POSTGRES_DB": "ecafe_restore", "POSTGRES_PASSWORD": password,
                      "PGPASSWORD": password, "PGDATA": "/var/lib/postgresql/data"}
            target = "/var/lib/postgresql/data"
            command = ["postgres", "-c", "listen_addresses=", "-c", "unix_socket_directories=" + POSTGRES_SOCKET]
            # Entrypoint root olaraq postgres-e mexsus 0700 qovlugu hazirlayir, sonra postgres UID-sine kecir.
            extra = ["--cap-add", "CHOWN", "--cap-add", "FOWNER", "--cap-add", "DAC_OVERRIDE",
                     "--cap-add", "SETUID", "--cap-add", "SETGID",
                     "--tmpfs", "/var/run/postgresql:rw,noexec,nosuid,size=16m,mode=1777"]
        elif kind == "minio":
            values = {"MINIO_ROOT_USER": "restore_admin", "MINIO_ROOT_PASSWORD": password,
                "MC_HOST_lab": "http://restore_admin:" + password + "@127.0.0.1:9000",
                "MINIO_BROWSER": "off", "MINIO_UPDATE": "off", "MC_CONFIG_DIR": "/tmp/mc"}
            target = "/data"
            command = ["server", "/data", "--address", "127.0.0.1:9000"]
            extra = ["--entrypoint", "/usr/bin/minio"]
        else: raise ValueError("invalid_container_kind")
        env_file = self.environment(kind, values)
        name = self.name(kind)
        args = ["create", "--name", name, *self.labels(), "--network", "none", "--read-only",
            "--cap-drop", "ALL", "--security-opt", "no-new-privileges:true", "--pids-limit", "128",
            "--memory", "768m" if kind == "minio" else "512m", "--cpus", "1", "--log-driver", "none",
            "--no-healthcheck", "--tmpfs", "/tmp:rw,noexec,nosuid,size=128m,mode=1777",
            "--mount", "type=volume,src=" + volume + ",dst=" + target,
            "--env-file", str(env_file), *extra, image_id, *command]
        container = self.docker.call(args).decode().strip()
        if not re.fullmatch(r"[0-9a-f]{64}", container): raise ValueError("invalid_container_id")
        self.containers.append(container)
        self.guard(container)
        self.docker.call(["start", container], output=False)
        self.guard(container)
        return container

    # Exec/stop/rm-dan evvel exact ID, label, izolasiya ve mount serhedleri yoxlanir.
    def guard(self, container):
        if container not in self.containers: raise ValueError("foreign_container")
        data = json.loads(self.docker.call(["inspect", container]))[0]
        labels = data.get("Config", {}).get("Labels", {})
        host = data["HostConfig"]
        if data.get("Id") != container or not data.get("Name", "").startswith("/" + self.prefix + "-"):
            raise ValueError("wrong_container_identity")
        if labels.get(LABEL + ".run") != self.token or labels.get(LABEL + ".purpose") != "isolated-restore":
            raise ValueError("wrong_container_owner")
        if host.get("NetworkMode") != "none" or host.get("Privileged") or not host.get("ReadonlyRootfs") or host.get("PortBindings") or host.get("PublishAllPorts"):
            raise ValueError("container_isolation_failed")
        for mount in data.get("Mounts", []):
            if mount.get("Type") == "tmpfs" and mount.get("Destination") in {"/tmp", "/var/run/postgresql"}: continue
            if mount.get("Type") != "volume" or mount.get("Name") not in self.volumes:
                raise ValueError("unexpected_container_mount")
        return data

    # Volume-ni silmek ucun prefix tekbasina kifayet deyil: exact ad ve ownership label lazimdir.
    def guard_volume(self, name):
        if name not in self.volumes or not name.startswith(self.prefix + "-"): raise ValueError("foreign_volume")
        data = json.loads(self.docker.call(["volume", "inspect", name]))[0]
        labels = data.get("Labels", {})
        if data.get("Name") != name or labels.get(LABEL + ".run") != self.token or labels.get(LABEL + ".purpose") != "isolated-restore":
            raise ValueError("wrong_volume_owner")

    # Input file veya SQL yalniz cari run-in konteynerine stdin ile gedir.
    def execute(self, container, command, stdin=None, output=True, timeout=90):
        self.guard(container)
        return self.docker.call(["exec", *( ["-i"] if stdin is not None else []), container, *command],
            stdin=stdin, output=output, timeout=timeout)

    # Yalniz created resource-lar stop edilir; cleanup aciq istende hemin ID/label-ler silinir.
    def stop(self, cleanup):
        okay = True
        for container in reversed(self.containers):
            try:
                self.guard(container)
                self.docker.call(["stop", "--time", "10", container], output=False)
                if cleanup:
                    self.guard(container)
                    self.docker.call(["rm", container], output=False)
            except Exception: okay = False
        if cleanup:
            for name in reversed(self.volumes):
                try:
                    self.guard_volume(name)
                    self.docker.call(["volume", "rm", name], output=False)
                except Exception: okay = False
            for path in self.env_files:
                try:
                    if path.parent.resolve() != self.work.resolve() or path.is_symlink(): raise ValueError("unsafe_env_cleanup")
                    path.unlink(missing_ok=True)
                except Exception: okay = False
        return okay


# Hazirliq yalniz lokal pg_isready/mc ready emrleri ile yoxlanir; HTTP canli URL yoxdur.
def wait_ready(lab, container, command):
    deadline = time.monotonic() + 90
    while time.monotonic() < deadline:
        try:
            lab.execute(container, command, output=False, timeout=10)
            return
        except ValueError: time.sleep(1)
    raise ValueError("test_container_not_ready")


# pg_restore eyni transaction-da ancaq test DB-ye gedir; roles.sql ve runtime ayarlari icra edilmir.
def restore_database(lab, container, payload):
    wait_ready(lab, container, ["pg_isready", "-h", POSTGRES_SOCKET, "-U", "restore_admin", "-d", "ecafe_restore"])
    with (payload / "database.dump").open("rb") as source:
        lab.execute(container, ["pg_restore", "--exit-on-error", "--single-transaction", "--no-owner", "--no-acl",
            "-h", POSTGRES_SOCKET, "-U", "restore_admin", "-d", "ecafe_restore"], stdin=source, timeout=300, output=False)
    sql = '''CREATE TEMP TABLE restore_counts(name text, rows bigint);
DO $$ DECLARE r record; BEGIN
FOR r IN SELECT schemaname,tablename FROM pg_tables WHERE schemaname <> 'information_schema' AND schemaname !~ '^pg_' LOOP
EXECUTE format('INSERT INTO restore_counts SELECT %L,count(*) FROM %I.%I',r.schemaname||'.'||r.tablename,r.schemaname,r.tablename);
END LOOP; END $$;
SELECT json_build_object('table_count',(SELECT count(*) FROM restore_counts),'total_rows',(SELECT coalesce(sum(rows),0) FROM restore_counts),
'unvalidated_constraints',(SELECT count(*) FROM pg_constraint WHERE NOT convalidated),
'active_file_keys',(SELECT coalesce(json_agg(token ORDER BY token),'[]'::json) FROM common.files WHERE NOT "IsDeleted"));'''
    raw = lab.execute(container, ["psql", "-XqAt", "-v", "ON_ERROR_STOP=1", "-h", POSTGRES_SOCKET, "-U", "restore_admin", "-d", "ecafe_restore"], stdin=sql.encode())
    data = json.loads(raw)
    if data["table_count"] < 1 or data["total_rows"] < 1 or data["unvalidated_constraints"]:
        raise ValueError("restored_database_validation_failed")
    return data


# Metadata CLI-ye ayrica arqumentdir; shell interpolation, production URL ve credential istifade olunmur.
def metadata_argument(item):
    pairs = {"Content-Type": item.get("content_type") or "application/octet-stream"}
    for key, value in item.get("metadata", {}).items(): pairs["X-Amz-Meta-" + key] = value
    if any(not re.fullmatch(r"[A-Za-z0-9-]+", key) or not isinstance(value, str) or any(c in value for c in ";\r\n") for key, value in pairs.items()):
        raise ValueError("unsupported_object_metadata")
    return ";".join(key + "=" + value for key, value in pairs.items())


# Obyektleri mc/S3 ile yukleyir, sonra butun byte-lari geri oxuyub SHA-256 ile yoxlayir.
def restore_objects(lab, container, payload, inventory):
    wait_ready(lab, container, ["/usr/bin/mc", "ready", "lab"])
    lab.execute(container, ["/usr/bin/mc", "mb", "lab/ecafe-restore"], output=False)
    for item in inventory["objects"]:
        target = "lab/ecafe-restore/" + item["key"]
        with (payload / item["path"]).open("rb") as source:
            lab.execute(container, ["/usr/bin/mc", "pipe", "--attr", metadata_argument(item), target], stdin=source, output=False)
        # Max 64 MiB input per object is enforced by the archive budget; capture is not terminal output.
        restored = lab.execute(container, ["/usr/bin/mc", "cat", target])
        expected = inventory["files"][item["path"]]
        if len(restored) != expected["bytes"] or hashlib.sha256(restored).hexdigest() != expected["sha256"]:
            raise ValueError("restored_object_checksum_mismatch")
    return len(inventory["objects"])


# Parolu CLI-da sorusmur: age terminalinda sorusur; receipt yalniz aggregate say ve status verir.
def perform(args):
    phase = "local_preflight"
    lab, payload, success, cleanup_ok = None, None, False, True
    result = {"status": "failed", "phase": phase, "production_touched": False}
    try:
        approval = load_receipt(getattr(args, "receipt", None), getattr(args, "receipt_sha256", None), getattr(args,"recipient_sha256",RECIPIENT_SHA256))
        docker = Docker(args.docker)
        archive.verify_ciphertext(args.backup, approval)
        if not Path(args.identity).is_file() or Path(args.identity).is_symlink(): raise ValueError("identity_missing")
        images = {"pg": docker.image(POSTGRES_IMAGE, args.pull_images and not args.preflight),
                  "minio": docker.image(MINIO_IMAGE, args.pull_images and not args.preflight)}
        if args.preflight:
            return {"status": "preflight_verified", "production_touched": False, "resources_created": False}
        work = Path(args.work)
        crypto.private_directory(work)
        if not work.name.startswith("ECafe-RestoreTest-") or getattr(work.lstat(), "st_file_attributes", 0) & 0x400:
            raise ValueError("private_restore_work_directory_required")
        if shutil.disk_usage(work).free < 4 * 1024**3: raise ValueError("insufficient_local_disk_space")
        payload = work / ("payload-" + uuid.uuid4().hex)
        payload.mkdir(mode=0o700)
        age, _ = crypto.ensure_tools(Path(__file__).parent / ".tools")
        phase = "decrypting_and_validating_archive"
        inventory = archive.decrypt_and_validate(age, args.identity, args.backup, payload, approval)
        lab = Lab(docker, work)
        phase = "restoring_isolated_postgres"
        postgres = lab.create("pg", images["pg"])
        database = restore_database(lab, postgres, payload)
        keys = set(database.pop("active_file_keys"))
        object_keys = {item["key"] for item in inventory["objects"]}
        if not keys <= object_keys or len(keys) != inventory["manifest"]["active_file_references"]:
            raise ValueError("restored_file_reference_mismatch")
        phase = "restoring_isolated_minio"
        minio = lab.create("minio", images["minio"])
        count = restore_objects(lab, minio, payload, inventory)
        success = True
        result = {"status": "restore_verified", "source_run": approval.run_id if approval else archive.BACKUP_RUN,
            "source_sha256": approval.sha256 if approval else archive.BACKUP_SHA256,
            "database": database, "active_file_references": len(keys), "object_checksums_verified": count,
            "production_touched": False, "application_started": False, "original_config_executed": False,
            "docker_context": docker.context, "finished_at_utc": datetime.now(timezone.utc).isoformat()}
    except Exception as error:
        safe_codes = {"local_docker_command_failed", "approved_image_not_cached", "local_docker_required",
            "docker_environment_override_not_allowed", "ciphertext_hash_mismatch", "wrong_backup_file",
            "local_linux_amd64_engine_required", "wrong_minio_version", "identity_missing",
            "approved_receipt_hash_mismatch", "approved_receipt_pin_required", "invalid_approved_receipt"}
        code = str(error) if type(error) is ValueError and str(error) in safe_codes else "restore_step_failed"
        result = {"status": "restore_not_verified", "phase": phase, "error_code": code, "production_touched": False}
    finally:
        if lab: cleanup_ok = lab.stop(args.cleanup)
        if args.cleanup and payload:
            try: archive.cleanup_payload(payload, Path(args.work))
            except Exception: cleanup_ok = False
        if not args.preflight:
            result["cleanup_requested"] = args.cleanup
            result["cleanup_completed"] = bool(args.cleanup and cleanup_ok)
            result["test_resources_stopped"] = cleanup_ok
            if success and not cleanup_ok: result["status"] = "restore_verified_cleanup_incomplete"
            if args.work and Path(args.work).is_dir():
                try: crypto.write_new(Path(args.work) / "restore-result.json", (json.dumps(result) + "\n").encode())
                except Exception: result["receipt_saved"] = False
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description="Local isolated restore test; no production connections.")
    parser.add_argument("--docker", required=True)
    parser.add_argument("--backup", required=True)
    parser.add_argument("--identity", required=True)
    parser.add_argument("--receipt")
    parser.add_argument("--recipient-sha256", default=RECIPIENT_SHA256)
    parser.add_argument("--receipt-sha256")
    parser.add_argument("--work")
    parser.add_argument("--preflight", action="store_true")
    parser.add_argument("--pull-images", action="store_true")
    parser.add_argument("--cleanup", action="store_true")
    args = parser.parse_args()
    outcome = perform(args)
    print(json.dumps(outcome))
    raise SystemExit(0 if outcome["status"] in {"restore_verified", "preflight_verified"} else 1)
