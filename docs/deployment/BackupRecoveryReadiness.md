# Backup and Recovery Readiness

Status: first encrypted B2 backup uploaded; independent readback/restore protection NOT yet verified.
Date: 30 November 2026, Asia/Baku. Branch: `ops/backup-recovery-readiness`.

## Scope and Safety

Only read-only SSH, Docker metadata, filesystem metadata and PostgreSQL size/configuration
queries were used. SSH required the existing trusted host key. No backup was created,
downloaded or restored. No container was restarted, no scheduler was installed, and no
database, object, key, credential or live configuration was changed. No secret values
or business rows were printed. There was no restore-test execution in this phase.

## Observations

| Area | Observed state | Meaning |
| --- | --- | --- |
| PostgreSQL | `postgres:17-alpine`, runtime 17.11; database about 25 MB | Use compatible 17.x dump/restore tools; local PostgreSQL 16 is not proof of a 17.x recovery |
| Database storage | Persistent Docker volume; port bound to loopback | Container recreation is not the same failure as losing the host disk; a volume is not an independent backup |
| Continuous archiving | `archive_mode=off`; no archive command or archived WAL timestamp | Point-in-time recovery from an independently archived WAL chain is not configured through this mechanism |
| Visible SQL backup | `database.dump`, 555,649 bytes, dated 5 October 2026, mode `0600` | A historical candidate exists; its integrity and recovery usability have not been tested |
| Visible schedules | No deploy-user crontab; no matching ECafe/backup timer or backup container found | No application backup job was demonstrated in the accessible scheduler inventory |
| Root cron | Noninteractive sudo is unavailable to `deploy` | Root-only jobs could not be inspected; do not claim that none exist |
| MinIO | Persistent volume; about 15 MB of allocated storage | Objects need their own recovery plan; database-only backup does not recover images/documents |
| Data Protection keys | Persistent API bind mount; about 8 KiB allocated | Secret key material requires protected recovery handling; contents were not read |
| Private APK releases | Read-only API mount; about 838 MiB allocated | Confirm required releases/manifests and retention rather than blindly copying every old release |
| Host disk | About 8.16 GiB free | Account for staging, retention and restore-test space before enabling jobs |
| Existing security/deploy archives | Source/configuration/log archives are present | Their presence does not establish current PostgreSQL or MinIO recovery coverage |
| Independent/offsite storage | Not confirmed | Provider snapshots, remote repositories and bucket replication were not established by this audit |

`wal_level=replica` alone does not provide an external WAL archive. Disabling archiving
does not by itself prove there are no logical dumps, external snapshots or provider
backups. Those are separate checks, especially given the root-cron access limit.

## Tasks

- [x] Identify the deployed storage components without revealing credentials.
- [x] Check accessible schedules, old backup candidates, storage sizes and WAL settings.
- [ ] Have an authorized administrator verify root-only jobs and provider snapshots.
- [x] Select an independent recovery destination (owner-created B2 bucket; first encrypted upload acknowledged).
- [ ] Agree acceptable data-loss time (RPO) and recovery time (RTO) with the owner.
- [x] Create first encrypted PostgreSQL, MinIO and key/configuration backup after explicit owner approval.
- [ ] Validate encryption, manifests/checksums, monitoring and retention behavior.
- [ ] Recover into an isolated PostgreSQL 17 / MinIO test environment.
- [ ] Enable the approved scheduler and run a measured recovery exercise.

## Implementation Requirements

1. Keep the secondary copy outside this server's disk/failure boundary. A bucket in
   the same MinIO instance or a second folder on the same disk is not offsite recovery.
2. Do not ask for passwords, private keys or backup encryption keys in chat. Provision
   credentials through an approved secret file/store with narrowly scoped permissions.
3. Use consistent PostgreSQL logical dumps or an explicitly designed physical/WAL
   strategy. Do not copy live PostgreSQL data files as if they were a valid cold backup.
   A successful dump exit code is necessary but not proof of successful restoration.
4. MinIO export must preserve required objects and metadata. Do not tar the running
   object-store volume and promise a consistent backup. Define the consistency boundary
   between database file references and stored objects, including concurrent uploads
   and deletes. Any maintenance/write pause needs a separately approved window.
5. Include required database roles/ownership, private file access configuration,
   Data Protection keys and active private-release artifacts in the recovery plan.
   Encrypt secret-bearing artifacts and keep recovery keys recoverable independently.
6. Choose frequency from the agreed RPO. A daily dump cannot promise recovery of
   changes made after that dump. Do not silently assume a full day of data loss is OK.
7. Jobs need restrictive file permissions, a single-run lock, disk/capacity guards,
   finite timeouts, atomic success publication and redacted failure notifications.
   Retention must never delete the last known-good independent copy on a failed run.
8. Verify the independent upload and its retrieval. A successful local copy, an empty
   file, a listable archive or an untested provider snapshot is not the acceptance test.

## Restore-Test Guardrails

- Obtain explicit approval for the destination and any production backup handling
  before creating resources or moving real data. No billable storage is provisioned
  implicitly by this report.
- Never restore over `ecafe-postgres`, production MinIO or production volumes.
- Use separate uniquely named containers/volumes, no published ports and no production
  network attachments. Pin a compatible PostgreSQL 17 image/toolchain.
- Do not start the API, migrator, email/audit/push workers or payment integrations
  against the recovered data. A database-only exercise needs no business workers.
- Recovered secret-bearing data must remain private. Validate aggregate counts,
  constraints, file-reference coverage and object checksums without logging customer
  records, tokens, keys or full SQL contents.
- Measure recovery time and the timestamp/data-loss boundary. Record failures as
  failures, not as a passed backup check.
- Cleanup must be opt-in and restricted to positively identified test-owned resources;
  production resources and the last recovery copy must never match deletion targets.

## Inputs Still Needed

- Independent recovery-material custody and readback/restore verification.
  Upload/encryption/read-key setup is complete and a first encrypted backup was uploaded.
- Administrator confirmation of root-only scheduling/provider backups; `deploy` cannot
  inspect root crontab with noninteractive sudo.
- RPO, RTO, retention and an approved restore-test destination.

## Owner Setup Progress

After the audit the owner created the private B2 bucket
`ecafe-backups-2026-1130` (encryption enabled; Object Lock disabled), confirmed
account 2FA and reported creating a bucket/prefix-scoped Write Only app key.
The owner installed this key through the protected prompt. Read-only authentication
confirmed the exact bucket, prefix and endpoint, expiration on 28 February 2027,
and 0600/0700 server permissions. The API also showed permanent version-delete and
other excessive capabilities: this console profile is NOT accepted as the final
backup upload policy. No object has been uploaded with it.

A separate owner-run rotation helper now creates EXACTLY `writeFiles`, verifies it
locally and on the server, atomically replaces the private file, and revokes the
old key only after confirmed installation. The owner ran it successfully; a separate
server/API check confirmed the new stored `writeFiles`-only policy and expiration
at 2027-02-28 11:33:30 UTC. See [BackupCredentialSetup.md](BackupCredentialSetup.md).

The owner completed encryption/read-only recovery setup; the local nonsecret
receipt and live server public recipient digest match. The private identity and
read-only B2 key are encrypted locally. Independent custody is still pending:
the owner clarified that the files remain on the computer/Desktop, not verified USB.
See [BackupEncryptionRecovery.md](BackupEncryptionRecovery.md). No private encryption
identity or read-only recovery credential is to be installed on the live server.

The first ciphertext was uploaded on 30 November 2026, 16:39:44 Asia/Baku; see
[FirstBackup20261130.md](FirstBackup20261130.md). B2 acknowledged 444,049,794 bytes
and the expected transport hash. Independent retrieval, immutable retention and
restore readiness remain unverified. No real credential value was printed to chat.

Until these are completed, the backup/recovery task stays open. Application code was
not changed. This document does not authorize deployment, live reconfiguration,
production restoration, commit or push.

References: [PostgreSQL 17 logical dumps](https://www.postgresql.org/docs/17/backup-dump.html),
[PostgreSQL 17 continuous archiving](https://www.postgresql.org/docs/17/continuous-archiving.html).
