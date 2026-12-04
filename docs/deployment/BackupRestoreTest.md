# Local Isolated Backup Restore Test

Status: scripts, automated guard tests and local preflight have passed. On
2026-11-30 the owner reported a successful local restore of the real backup:
70 tables restored, 65 object checksums verified, test resources cleaned.
This result is owner-reported terminal output, not an independent inspection of
the private restore receipt. Docker Desktop was initially stopped; image
preparation and local preflight subsequently passed.
An isolated synthetic PostgreSQL/MinIO restore has also passed (two tables/two
rows and one file); this is not the owner's real backup restore.
The agent did not enter a real password or run a production server command.
The owner entered the passphrase privately in their local terminal. No live
database modification was performed by the restore script.

## What This Tests

### A New Explicitly Approved Backup

The legacy default below still identifies only the first manual backup. A new
backup requires a separate receipt obtained over an already-trusted channel and
the independently pinned SHA-256 of that receipt. The tool never derives its
expected identity from the downloaded archive or automatically selects "latest".

`Invoke-ApprovedBackupRestoreTest.ps1` accepts `-ReceiptPath` and
`-ReceiptSha256`. `-PreflightOnly` checks the receipt, encrypted recovery files,
local Linux Docker context and existing pinned images without a password, network
request, decryption, or new container. No image is silently pulled.

The actual invocation first uses the local encrypted `b2-read-credentials.age`:
age privately asks for the recovery passphrase in the owner's terminal. Only
`listFiles/readFiles` for the expected bucket/prefix are accepted. The key and
token stay in process memory, are never supplied as arguments, and are never sent
to SSH or a restore container. Native B2 GET downloads the exact approved file ID
over certificate-verified HTTPS, with no proxies or redirects. The expected name,
size, SHA-1 and SHA-256 must all match. No B2 upload, deletion or key rotation exists
in this helper. Failed partial downloads are retained as encrypted `.partial`
files; existing files are never overwritten.

After verified download, the same isolated restore pipeline runs with the approved
run/hash/counts. age may ask for the same passphrase again to decrypt the archive.
The original encryption identity/recipient, archive path/resource guards, no-network
containers, no published ports, test labels and scoped cleanup remain required.
`-Cleanup` affects only the current drill's generated test resources and extracted
payload, never the original encrypted backup or recovery kit. The downloaded
encrypted archive remains in its new private folder.

On 4 December 2026 the new candidate was identified as run
`20261204T082603Z-de0cedfd`, 444,068,456 encrypted bytes, SHA-256
`691705316ec4d36357b2d269b5b27b38c37d7a9e1d8e1e75b4bec4a245ba25ce`.
Its nonsecret approval file was prepared outside the repository. Local preflight
passed without asking for a password or starting containers. The owner then ran
the approved restore wrapper and reported a successful real restore on 4 December:
**71 tables restored, 65 object checksums verified**, and only that drill's generated
containers, volumes and extracted test files cleaned. The reported result states
that the live system was untouched. The passphrase was entered privately by the
owner, not supplied to the agent.

This December result is owner-reported terminal output, not an independent
inspection of the private restore receipt. It is separate from the older November
70-table test. It validates the database/object restore scope, not a full-host or
application/business-flow recovery. No password, recovery identity, B2 credential,
downloaded archive or local approval/operator file is included in version control.

The new receipt/download/archive/restore guard tests use synthetic data and mocked
HTTP/crypto/Docker. Provider reference:
[B2 version-specific download](https://www.backblaze.com/apidocs/b2-download-file-by-id).

The fixed first backup is identified by SHA-256, not by filename alone:

```text
run: 20261130T123845Z-18554ffe
bytes: 444049794
sha256: 567626e226c1640c6c78ab75972d6a5ca59833cfee20b3ad1d6f447a9af65780
```

The owner has already downloaded it from B2, and its encrypted SHA-256 matched.
The owner separately reported a successful complete age decryption-to-NUL check.
Those checks alone are not a database/object restore test. The owner subsequently
reported the successful isolated restore described above. This script uses the
downloaded copy; it does not connect to B2, SSH or any production endpoint.

## Before Running

1. Open Docker Desktop manually and wait for its Linux engine to start. The agent
   deliberately did not start it: doing so might auto-start unrelated local stacks.
2. Select a local Docker context such as `desktop-linux`. Remote SSH/TCP Docker
   contexts and `DOCKER_HOST`/`DOCKER_CONTEXT` overrides are rejected, not silently
   changed. Windows-container mode is rejected. Windows/Linux amd64 is required.
3. Keep the encrypted recovery identity and backup in their existing local paths.
   Do not put a password in a parameter, environment variable, text file or chat.
4. Allow at least 4 GiB free local disk plus Docker image/volume space, and enough
   Docker memory for a 512 MiB PostgreSQL and 768 MiB MinIO limit.
5. Use a trusted private terminal, not a transcript, screen recording or shared
   terminal. Full endpoint compromise can read memory despite hidden prompts.

## First Run Preflight Only

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "C:\Users\mirvaleh.ibrahimli\Desktop\E-Cafe-Backend\deploy\backup\Invoke-BackupRestoreTest.ps1" -PreflightOnly
```

Preflight reads local files/context/image metadata and hashes the encrypted file.
It does not ask for a password, decrypt data, pull an image or create containers.
The expected result is `LOKAL HAZIRLIQ UGURLUDUR`.

Docker was initially stopped during preparation, so the real preflight correctly returned
`local_preflight` / `local_docker_command_failed` before decryption or resources.
That failure was NOT a passed restore and was NOT evidence of backup corruption.
After Docker started, missing exact images were diagnosed and prepared below.
The latest real preflight returned `LOKAL HAZIRLIQ UGURLUDUR` without asking for a
password, decrypting the backup or creating test resources.

## Image Availability

- PostgreSQL 17.11-alpine is pinned to the official Linux/amd64 manifest:
  `postgres@sha256:4717f90960a225c2d1c5dac50508c401230f693ff626e06e84e6db0a68ded508`.
  The official registry index/body digest and child platform were checked.
- MinIO now uses the explicitly approved cached official image by immutable digest:
  `minio/minio@sha256:14cea493d9a34af32f524e538b8346cf79f3321eff8e708c1e2960462bd8936e`.
  Its local RepoDigest, Linux/amd64 platform and release label
  `RELEASE.2025-09-07T16-13-09Z` were checked. The `latest` tag is NOT accepted by the
  script. This is a logical S3-object compatibility restore to the newer September
  release, not an exact July production-version replica or raw-volume migration.
- The optional `-PullImages` flag permits pulls ONLY for these exact official refs.
  It never silently switches to a mirror, `latest`, another version or the production host.
- The unavailable July MinIO registry lookup was not bypassed. A different, explicitly
  pinned September image already present locally was selected and documented instead.
  A fresh pull on another machine may still fail; the script must stop rather than
  fetch from an arbitrary mirror. No source build/export from production was attempted.
- PostgreSQL was successfully pulled from the official repository at the exact
  digest above. No existing local image/tag was deleted or retagged.
- Docker's credential helper was not on the invoking process PATH. `call_raw` now
  prepends the selected Docker executable's directory only for its child processes.
  System/user PATH, Docker credential configuration and passwords are unchanged.
- A digest/label check is not a reproducible-build attestation. Local immutable image
  IDs are captured once and used throughout the run.

## Actual Owner-Run Test

After local preflight/images are ready:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "C:\Users\mirvaleh.ibrahimli\Desktop\E-Cafe-Backend\deploy\backup\Invoke-BackupRestoreTest.ps1" -Cleanup
```

If the approved images are not cached and their official registry is accessible,
add `-PullImages` to the actual-test command. Pulling is done before decryption.
Custom absolute `-BackupPath`, `-IdentityPath`, `-DockerPath` and `-PythonPath` are
supported, but the backup SHA-256 remains fixed to the approved backup.

When age asks for the passphrase, enter the EXISTING backup encryption passphrase
in that terminal. No B2 key/account password is requested. The private identity is
never copied into Docker or sent to a server. The helper passes only its path.

## Exact Behavior

1. A new `ECafe-RestoreTest-<UTC>-<random>` directory outside the repo is created
   with protected Windows ACLs (current user and SYSTEM only).
2. age decrypts directly into a streaming tar parser. The full decrypted tar is
   never saved. Links, path traversal, unknown members, duplicates, resource-budget
   violations, unexpected manifest/run/recipient and checksum mismatches fail closed.
3. All archived component hashes are checked, but ONLY `database.dump` and object
   files are materialized in the private payload directory. Server configs, role SQL,
   runtime environments, Data Protection key material and APK tar contents are not
   restored or executed. They are consumed only as opaque bytes for their hashes.
4. After age authenticates the complete ciphertext, fresh uniquely labelled Docker
   volumes and containers are created. Names begin `ecafe-restoretest-<32 hex>-`.
5. Both containers use `--network none`, no published ports, read-only root filesystems,
   no Docker socket/host bind mounts, limited CPU/RAM/PIDs and disabled Docker logs.
   PostgreSQL entrypoint receives only its necessary ownership/UID capabilities,
   including DAC_OVERRIDE for preparing the fresh postgres-owned 0700 data directory.
   Entrypoint, readiness and restore commands use the same `/var/run/postgresql`
   Unix socket; TCP listening remains disabled.
   Only fresh test passwords, not archived production credentials, are supplied.
6. `pg_restore --exit-on-error --single-transaction --no-owner --no-acl` writes ONLY
   to `ecafe_restore` in the new labelled PostgreSQL container. `roles.sql` is never
   executed. Tables/rows and constraint validation are checked; active file keys
   must be covered by the archived object inventory and manifest count.
7. The bundled MinIO `mc` client talks only to the test MinIO's loopback address.
   It writes objects under the private test bucket, reads EVERY object back and
   compares byte length/SHA-256 with the verified archive manifest.
8. No API, worker, migrator, scheduler, email, push or payment process is started.
   Restored SQL can execute code inside PostgreSQL, so isolation/resource limits
   remain important even when the archive is authenticated.
9. Only fixed results/aggregate counts are shown. Full database rows, object names,
   private configuration, passwords and raw SQL/Docker errors are not printed.

The original backup did not contain per-table source row counts, so aggregate
restored row counts are not claimed as an independent source-count comparison.
Successful pg_restore plus authenticated component hashes and constraints establish
the tested database load; this is not an application/business-flow smoke test.

## Cleanup

`-Cleanup` is explicit opt-in. Before every exec/stop/rm operation, the script checks
the exact recorded container ID, run/purpose labels, no-network/no-port isolation
and expected volume mounts. Volumes require exact names and matching labels too.
No global `prune`, production name selection or recursive host-folder deletion exists.

With `-Cleanup`, only this run's containers, volumes, random test env files and
known materialized payload files are removed. A nonsecret `restore-result.json`
remains in the protected report directory. This is logical cleanup, not forensic
secure erasure of the Docker VM/host disk; protect the endpoint and storage.

Without `-Cleanup`, the script stops the test containers but retains their volumes,
test env files and private plaintext payload. These contain sensitive restored data.
Do not move them into a shared/Desktop/repo folder or paste their contents in chat.
If ownership/isolation checks fail, cleanup refuses to operate and success is not
reported as a fully clean result; reconcile only the specific test-owned resources.

## Tests and Limitations

- 26 new Python guard/flow tests passed using synthetic archives and mocked Docker,
  including digest-only MinIO selection and process-local credential-helper PATH.
- 18 PowerShell wrapper/ACL/parameter checks passed without Docker or decryption.
- Earlier backup crypto/credential tests are retained and regression-tested.
- Initial local preflight failed safely; final local preflight passed after images
  were prepared, without decrypting a backup or creating containers.
- Synthetic Docker integration passed: custom-format dump restored into a fresh
  isolated PostgreSQL, two tables/two rows validated, one synthetic S3 file uploaded
  and downloaded with matching SHA-256. All test-owned containers/volumes were
  removed. No real backup was opened in that test.
- The owner subsequently reported `BERPA SINAGI UGURLUDUR`: 70 tables restored,
  65 object checksums verified and test-owned resources cleaned. This validates
  the database/object restore scope, not an application/business-flow smoke test
  or a full-server recovery including roles, keys and runtime configuration.
- No production server was inspected or modified during this task.
- Backup helpers were brought from the already-pushed backup branch as
  prerequisites before it was merged into dev (PR #172 is now merged). The only
  common helper changes add a restricted test-directory prefix and preserve PythonPath.

Official references used:
- https://www.postgresql.org/docs/17/app-pgrestore.html
- https://docs.docker.com/engine/network/drivers/none/
- https://raw.githubusercontent.com/minio/minio/RELEASE.2025-07-23T15-54-02Z/Dockerfile.release
- https://raw.githubusercontent.com/minio/mc/RELEASE.2025-07-21T05-28-08Z/cmd/pipe-main.go
