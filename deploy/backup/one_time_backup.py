"""Explicit one-time ECafe backup: private staging -> age -> approved B2 bucket."""

from datetime import datetime, timezone
import hashlib
import json
import os
from pathlib import Path
import re
import select
import shutil
import signal
import socket
import ssl
import stat
import subprocess
import tarfile
import tempfile
import time
import urllib.parse
import urllib.error
import uuid

import backup_crypto as crypto
import rotate_upload_key as b2
import recovery_generation

EXPECTED_RECIPIENT_DIGEST = "3d373d60f448646259e72165d9099fbec69b2816844d964dc5e372d3ed5db87a"
MAX_ARCHIVE = 2 * 1024**3
RESERVE = 3 * 1024**3
PG_COMMAND = 'exec psql -XqAt -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
SERVICES = ("ecafe-api", "ecafe-postgres", "ecafe-minio", "ecafe-redis", "ecafe-caddy", "ecafe-frontend")
CONFIG_FILES = ("api.env", "docker-compose.yml", "docker-compose.override.yml", "Caddyfile", "frontend-nginx-private.conf")
UPLOAD_ATTEMPTS = 3
UPLOAD_BUDGET_SECONDS = 900
MAX_RETRY_AFTER_SECONDS = 60
FAILURE_PHASES = {"backup", "preflight", "authorize", "encryption_preflight", "collecting_database_and_objects",
                  "collecting_keys_and_runtime", "encrypting", "get_upload_url", "uploading_encrypted_archive", "recording_receipt"}
FAILURE_CODES = {"backup_failed", "insufficient_disk_space", "encryption_space_insufficient", "backup_source_changed",
                 "archive_budget_exceeded", "recipient_changed", "backup_time_limit", "backup_locked", "local_io_failed",
                 "b2_http_error", "b2_connection_failed", "b2_timeout", "b2_tls_failed", "b2_invalid_response",
                 "b2_destination_rejected", "b2_receipt_mismatch", "b2_upload_outcome_unknown", "upload_retry_budget_exhausted"}
B2_ERROR_CODES = {"bad_auth_token", "expired_auth_token", "unauthorized", "bad_request", "cap_exceeded",
                  "storage_cap_exceeded", "transaction_cap_exceeded", "bandwidth_cap_exceeded", "access_denied",
                  "service_unavailable", "too_many_requests", "request_timeout", "internal_error"}


class BackupFailure(ValueError):
    # Raw HTTP/proses xetasini deyil, yalniz sabit kodlari dashiyir.
    def __init__(self, code, phase, attempt=1, http_status=None, b2_code=None, retryable=False,
                 outcome_unknown=False, retry_after=None):
        super().__init__(code if code in FAILURE_CODES else "backup_failed")
        self.details = {"code": self.args[0], "phase": phase, "attempt": attempt, "http_status": http_status,
                        "b2_code": b2_code, "retryable": retryable, "outcome_unknown": outcome_unknown}
        self.retry_after = retry_after


# State ve terminal ucun serbest metn/URL/tokeni deyil, yeniden yoxlanmis sabit saheleri qaytarir.
def sanitize_failure(value):
    if not isinstance(value, dict): value = {}
    code, phase, b2_code = value.get("code"), value.get("phase"), value.get("b2_code")
    result = {"code": code if isinstance(code, str) and code in FAILURE_CODES else "backup_failed",
              "phase": phase if isinstance(phase, str) and phase in FAILURE_PHASES else "backup",
              "retryable": value.get("retryable") is True, "outcome_unknown": value.get("outcome_unknown") is True}
    attempt, status = value.get("attempt"), value.get("http_status")
    if type(attempt) is int and 1 <= attempt <= UPLOAD_ATTEMPTS: result["attempt"] = attempt
    if type(status) is int and 100 <= status <= 599: result["http_status"] = status
    if isinstance(b2_code, str) and b2_code in B2_ERROR_CODES: result["b2_code"] = b2_code
    return result


# Istisnanin mesajini, arqumentlerini ve traceback-ni hec vaxt qeydiyyata daxil etmir.
def failure_details(error, phase="backup"):
    if isinstance(error, BackupFailure): return sanitize_failure(error.details)
    code = "backup_failed"
    if isinstance(error, ValueError) and len(error.args) == 1 and isinstance(error.args[0], str) and error.args[0] in FAILURE_CODES:
        code = error.args[0]
    elif isinstance(error, ssl.SSLError): code = "b2_tls_failed"
    elif isinstance(error, urllib.error.URLError):
        code = "b2_tls_failed" if isinstance(error.reason, ssl.SSLError) else "b2_connection_failed"
    elif isinstance(error, BlockingIOError): code = "backup_locked"
    elif isinstance(error, TimeoutError): code = "backup_time_limit"
    elif isinstance(error, OSError): code = "local_io_failed"
    return sanitize_failure({"code": code, "phase": phase})


# HTTP status ve allowlist B2 kodu saxlanir; cavab mesaji ve Retry-After metni saxlanmir.
def http_failure(status, raw, headers, phase, attempt):
    code = None
    try:
        parsed = json.loads(raw) if len(raw) <= 65536 else {}
        if isinstance(parsed, dict) and isinstance(parsed.get("code"), str) and parsed["code"] in B2_ERROR_CODES: code = parsed["code"]
    except (ValueError, TypeError): pass
    retryable = (status in {408, 429} or 500 <= status <= 599 or
                 (phase == "uploading_encrypted_archive" and status == 401 and code in {"bad_auth_token", "expired_auth_token"}))
    if code in {"unauthorized", "access_denied", "cap_exceeded", "storage_cap_exceeded", "transaction_cap_exceeded",
                "bandwidth_cap_exceeded", "bad_request"}: retryable = False
    delay = None
    value = headers.get("Retry-After", "")
    if value:
        if isinstance(value, str) and re.fullmatch(r"[0-9]{1,6}", value):
            delay = int(value)
            if delay > MAX_RETRY_AFTER_SECONDS: retryable = False
        else: retryable = False
    return BackupFailure("b2_http_error", phase, attempt, status, code, retryable, retry_after=delay)


# Deploy/restart ve konfiqurasiya deyisikliyi backup ile ust-uste duserse qarisiq nuxseni ugurlu saymir.
def source_stamp():
    containers = {}
    for name in SERVICES:
        data = inspect(name)
        if not data["State"].get("Running"): raise ValueError("required_service_not_running")
        containers[name] = (data["Id"], data["State"]["StartedAt"])
    files = {}
    for name in CONFIG_FILES:
        path = Path("/opt/ecafe") / name
        if not path.is_file() or path.is_symlink(): raise ValueError("required_config_unavailable")
        files[name] = digest(path)
    return containers, files


# Yalniz sirrsiz merhele ve saylari cixarir; ham process/API xetalarini capa vermir.
def report(phase, **fields):
    print(json.dumps({"phase": phase, **fields}), flush=True)


# Docker stdout yalniz proses yaddasina gedir; stderr sirr dasiya bileceyinden gosterilmir.
def run(args, **kwargs):
    return subprocess.run(args, stderr=subprocess.DEVNULL, timeout=kwargs.pop("timeout", 90), check=True, **kwargs)


# Arqumentlerde sirr olmadan konteyner metadatasini yaddasa alir.
def inspect(name):
    return json.loads(run(["docker", "inspect", name], stdout=subprocess.PIPE).stdout)[0]


# Saxlama faylinin butovluk hashini axinla hesablayir.
def digest(path, algorithm="sha256"):
    value = hashlib.new(algorithm)
    with open(path, "rb") as source:
        for block in iter(lambda: source.read(1024 * 1024), b""): value.update(block)
    return value.hexdigest()


# Yeni artefakta normal yazir; umask 077 ve private parent plaintext-i qoruyur.
def process_file(args, output, **kwargs):
    with open(output, "xb") as target:
        run(args, stdout=target, **kwargs)
        target.flush()
        os.fsync(target.fileno())


class DatabaseSnapshot:
    # Eyni read-only snapshot hem pg_dump, hem fayl istinadlari ucun aciq qalir.
    def __enter__(self):
        self.process = subprocess.Popen(["docker", "exec", "-i", "ecafe-postgres", "sh", "-c", PG_COMMAND],
            stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL)
        try:
            sql = 'BEGIN ISOLATION LEVEL REPEATABLE READ READ ONLY;\nSELECT pg_export_snapshot();\n'
            sql += 'SELECT coalesce(json_agg(token ORDER BY token),\'[]\'::json) FROM common.files WHERE NOT "IsDeleted";\n'
            sql += '\\echo __ECAFE_SNAPSHOT_READY__\n'
            self.process.stdin.write(sql.encode())
            self.process.stdin.flush()
            deadline, raw = time.monotonic() + 30, b""
            marker = b"__ECAFE_SNAPSHOT_READY__\n"
            while marker not in raw:
                if time.monotonic() > deadline: raise TimeoutError("snapshot_timeout")
                if not select.select([self.process.stdout], [], [], 1)[0]: continue
                chunk = os.read(self.process.stdout.fileno(), 65536)
                if not chunk: raise ValueError("snapshot_process_failed")
                raw += chunk
                if len(raw) > 8 * 1024**2: raise ValueError("too_many_file_references")
            lines = raw.decode().splitlines()
            self.snapshot_id = lines[0]
            if not re.fullmatch(r"[0-9A-Fa-f]+-[0-9A-Fa-f]+-[0-9]+", self.snapshot_id):
                raise ValueError("invalid_snapshot")
            self.references = set(json.loads(lines[1]))
            if not all(isinstance(v, str) and v for v in self.references): raise ValueError("invalid_references")
            return self
        except BaseException:
            self.__exit__(None, None, None)
            raise

    # Istisnada da readonly transaction-i baglayir; biznes yazilari ve cache deyismir.
    def __exit__(self, kind, value, traceback):
        try:
            self.process.communicate(b"ROLLBACK;\n\\q\n", timeout=10)
        except Exception:
            self.process.kill()
            self.process.communicate(timeout=10)


# Movcud MinIO SDK ile ancaq loopback endpointinden obyekt oxuyur, hec bir write/delete yoxdur.
def minio_client(api):
    import boto3
    from botocore.config import Config
    env = dict(v.split("=", 1) for v in api["Config"]["Env"])
    values = {key.lower(): value for key, value in env.items()}
    client = boto3.client("s3", endpoint_url="http://127.0.0.1:9000", region_name="us-east-1",
        aws_access_key_id=values["minio__accesskey"], aws_secret_access_key=values["minio__secretkey"],
        config=Config(signature_version="s3v4", connect_timeout=10, read_timeout=60,
            retries={"max_attempts": 2}, s3={"addressing_style": "path"}, proxies={}))
    return client, values["minio__bucketname"]


# Snapshot-in aktiv istinadlari tamliq sertidir; obyekt silinibse backup ugurlu elan edilmir.
def ensure_references(references, objects):
    if not references <= set(objects): raise ValueError("required_object_missing")


# Tar entry yolunun restore vaxti qovluqdan cixmasina ve linkle esil fayllara toxunmasina imkan vermir.
def validate_tar(path):
    with tarfile.open(path, "r:*") as archive:
        count = 0
        for entry in archive:
            normalized = entry.name.replace("\\", "/")
            if normalized.startswith("/") or ".." in normalized.split("/") or not (entry.isfile() or entry.isdir()):
                raise ValueError("unsafe_component_tar")
            count += entry.isfile()
    if not count: raise ValueError("empty_component_tar")
    return count


# Redis ACL-in movcud file ve ya dar directory mount formasini taniyir; basqa volume-a genislenmir.
def redis_acl_source(mounts):
    matches = [m["Destination"] for m in mounts if m["Type"] == "bind" and
               (m["Destination"].endswith(".acl") or m["Destination"] == "/etc/redis-acl")]
    if len(matches) != 1:
        raise ValueError("redis_acl_mount_not_identified")
    return "ecafe-redis:" + matches[0] + ("/." if matches[0] == "/etc/redis-acl" else "")


# MinIO siyahisindaki ETag ile conditional GET edir; required obyekti deyisdirib/silibse dayanir.
def collect_objects(client, bucket, references, stage):
    objects = {}
    for page in client.get_paginator("list_objects_v2").paginate(Bucket=bucket):
        for item in page.get("Contents", []):
            if item["Key"] in objects: raise ValueError("duplicate_object")
            objects[item["Key"]] = item
    ensure_references(references, objects)
    if sum(v["Size"] for v in objects.values()) > 1024**3: raise ValueError("object_budget_exceeded")
    (stage / "objects").mkdir(mode=0o700)
    inventory = []
    for key, item in objects.items():
        if item["Size"] > 64 * 1024**2: raise ValueError("object_too_large")
        relative = "objects/" + hashlib.sha256(key.encode()).hexdigest() + ".bin"
        response = client.get_object(Bucket=bucket, Key=key, IfMatch=item["ETag"])
        try:
            total = 0
            with open(stage / relative, "xb") as target:
                for block in response["Body"].iter_chunks(1024 * 1024):
                    total += len(block)
                    if total > item["Size"]: raise ValueError("object_size_changed")
                    target.write(block)
            if total != item["Size"]: raise ValueError("object_size_changed")
            inventory.append({"key": key, "path": relative, "size": total,
                "content_type": response.get("ContentType"), "metadata": response.get("Metadata", {}), "etag": item["ETag"]})
        finally:
            response["Body"].close()
    crypto.write_new(stage / "objects.json", (json.dumps({"bucket": bucket, "objects": inventory}) + "\n").encode())
    return len(objects), sum(v["Size"] for v in objects.values())


# B2 URL yalniz resmi HTTPS upload hostu ola biler; redirect tokeni basqa hosta gondermir.
def validate_upload_url(url):
    parsed = urllib.parse.urlsplit(url)
    if parsed.scheme != "https" or parsed.username or parsed.port not in {None, 443} or parsed.fragment:
        raise ValueError("unsafe_upload_url")
    host = parsed.hostname or ""
    if not re.fullmatch(r"[a-z0-9-]+\.(?:backblaze\.com|backblazeb2\.com)", host):
        raise ValueError("unsafe_upload_host")
    if not re.fullmatch(r"/b2api/v[1-4]/b2_upload_file(?:/[A-Za-z0-9_-]+)*", parsed.path):
        raise ValueError("unsafe_upload_path")


# Upload unvani alinarken yarana bilen xeta yalniz tehlukesiz metadataya cevrilir.
def upload_target(auth, attempt):
    storage = auth["apiInfo"]["storageApi"]
    try:
        target = b2.api_request(storage["apiUrl"] + "/b2api/v4/b2_get_upload_url", auth["authorizationToken"], {"bucketId": b2.BUCKET_ID})
    except urllib.error.HTTPError as error:
        try: failure = http_failure(error.code, error.read(65537), error.headers, "get_upload_url", attempt)
        except Exception: failure = BackupFailure("b2_invalid_response", "get_upload_url", attempt)
        finally: error.close()
        raise failure from None
    except urllib.error.URLError as error:
        tls = isinstance(error.reason, ssl.SSLError)
        raise BackupFailure("b2_tls_failed" if tls else "b2_connection_failed", "get_upload_url", attempt, retryable=not tls) from None
    except TimeoutError as error:
        if error.args == ("backup_time_limit",): raise
        raise BackupFailure("b2_timeout", "get_upload_url", attempt, retryable=True) from None
    except ssl.SSLError:
        raise BackupFailure("b2_tls_failed", "get_upload_url", attempt) from None
    except (ConnectionError, socket.gaierror):
        raise BackupFailure("b2_connection_failed", "get_upload_url", attempt, retryable=True) from None
    except Exception:
        raise BackupFailure("b2_invalid_response", "get_upload_url", attempt) from None
    try:
        if target.get("bucketId") != b2.BUCKET_ID: raise ValueError()
        validate_upload_url(target["uploadUrl"])
        if not isinstance(target["authorizationToken"], str) or not target["authorizationToken"]: raise ValueError()
    except Exception:
        raise BackupFailure("b2_destination_rejected", "get_upload_url", attempt) from None
    return target


# Her cehd fayli evvelden acir; redirect/proxy yoxdur, qeyri-mueyyen upload avtomatik tekrarlanmir.
def upload_attempt(path, object_name, size, sha1, sha256, auth, attempt, remaining):
    import requests
    target = upload_target(auth, attempt)
    try:
        with requests.Session() as session:
            session.trust_env = False
            with path.open("rb") as source, session.post(target["uploadUrl"], data=source,
                headers={"Authorization": target["authorizationToken"], "X-Bz-File-Name": urllib.parse.quote(object_name, safe="/"),
                    "Content-Type": "application/octet-stream", "Content-Length": str(size), "X-Bz-Content-Sha1": sha1,
                    "X-Bz-Info-sha256": sha256, "User-Agent": "ECafe-Backup/1.0"},
                allow_redirects=False, timeout=(min(15, remaining), min(300, remaining)), stream=True) as response:
                # HTTP status body oxunmazdan evvel melumdur; body/URL hec vaxt loglanmir.
                raw = response.raw.read(65537, decode_content=True)
                if response.status_code != 200:
                    raise http_failure(response.status_code, raw, response.headers, "uploading_encrypted_archive", attempt)
                if len(raw) > 65536: raise BackupFailure("b2_invalid_response", "uploading_encrypted_archive", attempt, outcome_unknown=True)
                result = json.loads(raw)
    except BackupFailure: raise
    except requests.exceptions.SSLError:
        raise BackupFailure("b2_tls_failed", "uploading_encrypted_archive", attempt) from None
    except requests.exceptions.ConnectTimeout:
        raise BackupFailure("b2_timeout", "uploading_encrypted_archive", attempt, retryable=True) from None
    except requests.exceptions.RequestException:
        # Server fayli alib cavabi itirmis ola biler; write-only acar ile bunu ayird etmek olmur.
        raise BackupFailure("b2_upload_outcome_unknown", "uploading_encrypted_archive", attempt, outcome_unknown=True) from None
    except TimeoutError as error:
        if error.args == ("backup_time_limit",): raise
        raise BackupFailure("b2_upload_outcome_unknown", "uploading_encrypted_archive", attempt, outcome_unknown=True) from None
    except (ValueError, OSError):
        raise BackupFailure("b2_invalid_response", "uploading_encrypted_archive", attempt, outcome_unknown=True) from None
    except Exception:
        raise BackupFailure("b2_upload_outcome_unknown", "uploading_encrypted_archive", attempt, outcome_unknown=True) from None
    if (not isinstance(result, dict) or result.get("bucketId") != b2.BUCKET_ID or result.get("fileName") != object_name or
        result.get("contentLength") != size or result.get("contentSha1") != sha1 or not isinstance(result.get("fileId"), str) or not result["fileId"]):
        raise BackupFailure("b2_receipt_mismatch", "uploading_encrypted_archive", attempt, outcome_unknown=True)
    return {"bucket": b2.BUCKET, "object_name": object_name, "file_id": result["fileId"],
        "ciphertext_bytes": size, "sha256": sha256, "sha1": sha1, "upload_attempts": attempt}


# Eyni ciphertext/ad ile en cox uc cehd edir; limit/icaze/butovluk xetalari ve qeyri-mueyyen cavab dayanir.
def upload_ciphertext(path, object_name, auth):
    if not object_name.startswith(b2.PREFIX) or ".." in object_name.split("/"): raise ValueError("invalid_object_name")
    size = path.stat().st_size
    if not 0 < size <= MAX_ARCHIVE: raise ValueError("archive_budget_exceeded")
    sha1, sha256 = digest(path, "sha1"), digest(path)
    deadline = time.monotonic() + UPLOAD_BUDGET_SECONDS
    for attempt in range(1, UPLOAD_ATTEMPTS + 1):
        remaining = deadline - time.monotonic()
        if remaining <= 0: raise BackupFailure("upload_retry_budget_exhausted", "uploading_encrypted_archive", attempt)
        try:
            return upload_attempt(path, object_name, size, sha1, sha256, auth, attempt, remaining)
        except BackupFailure as error:
            if not error.details["retryable"] or attempt == UPLOAD_ATTEMPTS: raise
            delay = max(2 ** attempt, error.retry_after or 0)
            if time.monotonic() + delay >= deadline: raise
            time.sleep(delay)


# Tam backup-i bir defe yaradir; merhele xetasini sirrsiz saxlayir, snapshot yeniden yaradilmir.
def execute(kind="manual"):
    phase = "preflight"
    # Cari merheleni saxlayir; raw istisna mesaji ve parametrleri saxlanmir.
    def progress(current, **fields):
        nonlocal phase
        phase = current
        report(current, **fields)
    try:
        return _execute(kind, progress)
    except BackupFailure: raise
    except Exception as error:
        details = failure_details(error, phase)
        raise BackupFailure(details["code"], details["phase"]) from None


# Movcud snapshot/sifreleme/kilid qorumalarini saxlayir; yalniz upload qati oz daxilinde retry edir.
def _execute(kind, progress):
    import fcntl
    if kind not in {"manual", "daily"}: raise ValueError("invalid_backup_kind")
    os.umask(0o077)
    root = Path.home() / ".config" / "ecafe-backup"
    crypto.private_directory(root)
    credentials, _ = b2.read_private_record(root)
    progress("authorize")
    try:
        auth = b2.authorize(credentials["key_id"], credentials["application_key"])
    except urllib.error.HTTPError as error:
        try: failure = http_failure(error.code, error.read(65537), error.headers, "authorize", 1)
        except Exception: failure = BackupFailure("b2_invalid_response", "authorize")
        finally: error.close()
        raise failure from None
    b2.verify_upload_authority(auth)
    progress("encryption_preflight")
    age, _ = crypto.ensure_tools(root / ("age-" + crypto.VERSION))
    with os.fdopen(os.open(root / "backup.lock", os.O_CREAT | os.O_RDWR | os.O_NOFOLLOW, 0o600), "wb") as lock:
        info = os.fstat(lock.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_uid != os.geteuid() or info.st_nlink != 1 or stat.S_IMODE(info.st_mode) != 0o600:
            raise ValueError("unsafe_lock")
        fcntl.flock(lock, fcntl.LOCK_EX | fcntl.LOCK_NB)
        # Recipient və trust manifesti eyni backup kilidi altında birlikdə oxunur.
        config = json.loads((root / "encryption.json").read_text())
        recipient = config["recipient"]
        crypto.validate_recipient(recipient)
        recipient_digest = recovery_generation.active_digest(root, EXPECTED_RECIPIENT_DIGEST)
        if hashlib.sha256(recipient.encode()).hexdigest() != recipient_digest or config.get("recipient_sha256") != recipient_digest:
            raise ValueError("recipient_changed")
        if shutil.disk_usage(root).free < RESERVE + 3 * 1024**3: raise ValueError("insufficient_disk_space")
        runs = root / "runs"
        runs.mkdir(mode=0o700, exist_ok=True)
        crypto.private_directory(runs)
        run_id = datetime.now(timezone.utc).strftime("%Y%m%dT%H%M%SZ-") + uuid.uuid4().hex[:8]
        destination = runs / run_id
        destination.mkdir(mode=0o700)
        started = datetime.now(timezone.utc).isoformat()
        progress("collecting_database_and_objects", run_id=run_id)
        with tempfile.TemporaryDirectory(prefix=".stage-", dir=destination) as folder:
            stage = Path(folder)
            original_stamp = source_stamp()
            api = inspect("ecafe-api")
            client, bucket = minio_client(api)
            with DatabaseSnapshot() as snapshot:
                dump_command = 'exec pg_dump -Fc --no-owner --no-acl --lock-wait-timeout=10000 --snapshot="$1" -U "$POSTGRES_USER" -d "$POSTGRES_DB"'
                process_file(["docker", "exec", "ecafe-postgres", "sh", "-c", dump_command, "backup", snapshot.snapshot_id], stage / "database.dump", timeout=300)
                with (stage / "database.dump").open("rb") as source:
                    toc = run(["docker", "exec", "-i", "ecafe-postgres", "pg_restore", "--list"], stdin=source, stdout=subprocess.PIPE, timeout=60).stdout
                if b"TABLE DATA" not in toc: raise ValueError("dump_validation_failed")
                object_count, object_bytes = collect_objects(client, bucket, snapshot.references, stage)
                referenced = len(snapshot.references)
            progress("collecting_keys_and_runtime", run_id=run_id, objects=object_count)
            roles_command = 'exec pg_dumpall --roles-only -U "$POSTGRES_USER"'
            process_file(["docker", "exec", "ecafe-postgres", "sh", "-c", roles_command], stage / "roles.sql", timeout=60)
            process_file(["docker", "cp", "ecafe-api:/var/lib/ecafe/data-protection-keys/.", "-"], stage / "data-protection-keys.tar")
            key_count = validate_tar(stage / "data-protection-keys.tar")
            process_file(["docker", "cp", "ecafe-api:/var/lib/ecafe/private-releases/.", "-"], stage / "private-releases.tar", timeout=300)
            release_count = validate_tar(stage / "private-releases.tar")
            runtime = {name: inspect(name) for name in SERVICES}
            crypto.write_new(stage / "runtime-private.json", (json.dumps(runtime) + "\n").encode())
            (stage / "config").mkdir(mode=0o700)
            for name in CONFIG_FILES:
                source = Path("/opt/ecafe") / name
                if not source.is_file() or source.is_symlink(): raise ValueError("required_config_unavailable")
                crypto.write_new(stage / "config" / name, source.read_bytes())
            acl_source = redis_acl_source(runtime["ecafe-redis"]["Mounts"])
            process_file(["docker", "cp", acl_source, "-"], stage / "redis-acl.tar")
            validate_tar(stage / "redis-acl.tar")
            manifest = {"version": 1, "run_id": run_id, "started_at_utc": started,
                "database_snapshot": "repeatable-read-exported", "active_file_references": referenced,
                "object_count": object_count, "object_bytes": object_bytes, "data_protection_files": key_count,
                "private_release_files": release_count, "recipient_sha256": recipient_digest,
                "redis_data_included": False, "container_images_included": False,
                "restore_tested": False, "files": []}
            for path in sorted(stage.rglob("*")):
                if path.is_file(): manifest["files"].append({"path": str(path.relative_to(stage)), "bytes": path.stat().st_size, "sha256": digest(path)})
            crypto.write_new(stage / "manifest.json", (json.dumps(manifest) + "\n").encode())
            archive = stage / "payload.tar.gz"
            with tarfile.open(archive, "x:gz", compresslevel=1) as target:
                for path in sorted(stage.iterdir()):
                    if path != archive: target.add(path, arcname=path.name, recursive=True)
            if source_stamp() != original_stamp: raise ValueError("backup_source_changed")
            if any(digest(stage / "config" / name) != original_stamp[1][name] for name in CONFIG_FILES):
                raise ValueError("backup_source_changed")
            if not 0 < archive.stat().st_size <= MAX_ARCHIVE: raise ValueError("archive_budget_exceeded")
            if shutil.disk_usage(root).free < RESERVE + archive.stat().st_size: raise ValueError("encryption_space_insufficient")
            progress("encrypting", run_id=run_id)
            cipher = destination / "backup.tar.gz.age"
            crypto.encrypt_file(age, recipient, archive, cipher)
        # Plaintext staging artiq temizlenib; yalniz ciphertext bundan sonra serverden cixir.
        progress("uploading_encrypted_archive", run_id=run_id, bytes=cipher.stat().st_size)
        upload = upload_ciphertext(cipher, b2.PREFIX + kind + "/" + run_id + "/backup.tar.gz.age", auth)
        receipt = {"status": "uploaded_readback_pending", "run_id": run_id, "started_at_utc": started,
            "finished_at_utc": datetime.now(timezone.utc).isoformat(), "recipient_sha256": recipient_digest,
            "object_count": object_count, "active_file_references": referenced, "data_protection_files": key_count,
            "private_release_files": release_count, "readback_verified": False, "restore_verified": False,
            "scheduled": kind == "daily", "plaintext_staging_removed": True, **upload}
        progress("recording_receipt")
        crypto.write_new(destination / "receipt.json", (json.dumps(receipt) + "\n").encode())
        report("uploaded", **receipt)
        return receipt


# Umumi vaxt limitinde ugur iddiasi etmeden dayanir; finally private staging-i temizleyir.
def time_limit(signum, frame):
    raise TimeoutError("backup_time_limit")


if __name__ == "__main__":
    signal.signal(signal.SIGALRM, time_limit)
    signal.alarm(1800)
    try:
        execute()
    except Exception as error:
        report("failed", status="backup_not_confirmed", failure=failure_details(error))
        raise SystemExit(1)
