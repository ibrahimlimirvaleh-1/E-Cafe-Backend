# Daily Encrypted Backup and Failure Alerts

Date: 1 December 2026, Asia/Baku. Branch: `ops/daily-backup-alerting`.
Live scheduling is enabled after owner authorization. No commit or push was made.
This is a host-managed workload, not a recurring Codex conversation; it does not
depend on the owner's computer or Codex being open.

Follow-up: exact-calendar monthly copies and scoped daily/monthly cleanup are now
enabled; see [BackupRetention.md](BackupRetention.md) for owner activation and
independent read-only verification. The original daily-only setup below is a
historical snapshot, not the current offsite retention policy.

## Operational Result

- Daily backup slot: **04:15 Asia/Baku (00:15 UTC)**.
- The deploy user's cron invokes a due-slot/health tick every 15 minutes. The
  Python scheduler calculates UTC slots explicitly, independently of the shell TZ.
- One attempt per slot: overlapping ticks and the manual backup use file locks.
  A failed slot is not blindly uploaded again; the next slot or an explicit
  owner-run `run-now` starts a new attempt. Reboot catch-up attempts only the most
  recent due slot, not every missed historical day.
- Alert recipient: `ecafeadmin@gmail.com`.
- The existing SMTP provider accepted a clearly labelled test message. Inbox
  delivery/spam-folder placement has not been independently confirmed.
- SMTP uses STARTTLS on port 587 with normal certificate/hostname validation.
  Credentials remain in a server-only 0600 file under a 0700 directory; no SMTP/B2
  credentials or recovery identities were returned to the chat/client.
- API readiness returned HTTP 200 after setup. API container ID/start time remained
  unchanged; no application service was restarted or migrated.
- Cron daemon was verified active and enabled. The exact managed job also passed
  under a minimal cron-like environment without creating a duplicate backup.
  The next timed daily slot has not yet been observed; this is not a claim that
  the first future calendar-triggered daily run has already finished.

## First Real Daily-Path Verification

The owner authorized the same complete encrypted payload as the first manual
backup: database, MinIO objects, role definitions, APKs, Data Protection keys,
Redis ACL and server runtime/configuration. The B2 master, local recovery identity
and read-only recovery credential are not included.

| Field | Value |
| --- | --- |
| Run | `20261130T204238Z-2a26aaa4` |
| Started | 1 December 2026, 00:42:38 Asia/Baku |
| Uploaded | 1 December 2026, 00:43:23 Asia/Baku |
| Bucket | `ecafe-backups-2026-1130` |
| Object | `ecafe/daily/20261130T204238Z-2a26aaa4/backup.tar.gz.age` |
| Encrypted bytes | 444,025,442 |
| SHA-256 | `0e2152db964ecd1827f8ad095f88021380f7ee8066ea3f7d50bd1d26b9249938` |
| Objects / active file references | 65 / 65 |
| Provider acknowledgement | Expected name, bucket, length and SHA-1 matched |
| Independent readback / restore of this new run | Not performed |

The earlier manual backup's owner-run restore verified 70 tables and 65 files.
That result is not silently applied to this new daily archive. The existing
local restore harness deliberately pins the earlier approved receipt; a future
new-run restore must first use a separately trusted receipt/hash and adapt that
approval rather than bypassing its hash check.

## Code Responsibilities

- `one_time_backup.py`: shared, explicit backup pipeline. The default remains
  `manual`; `kind="daily"` changes only the approved object prefix and scheduled
  receipt flag. Read-only snapshot/file coverage and encryption-before-upload
  remain unchanged. Initial/final container identity/start-time and config hashes
  reject an overlapping restart/deploy/config edit rather than declaring a mixed
  snapshot successful. This does not freeze the entire host or claim a globally
  atomic VM snapshot; Data Protection/release files can still evolve independently.
- `daily_backup.py`: due-slot logic, persisted running/failure/upload state,
  single-host concurrency, timeout handling, secret-free SMTP messages and scoped
  local ciphertext cleanup. Upload acknowledgement never sets readback/restore
  verification flags to true.
- `install_daily_schedule.py`: protected versioned runtime, Linux synthetic tests,
  private SMTP configuration and one managed crontab block. It requires recent
  successful first upload and SMTP test before enabling the schedule. Existing
  crontab content is preserved and rechecked before writing.
- `configure_daily_backup.py`: owner-side controller over the already-trusted SSH
  host key. Only source code/email travels from the client; SMTP/B2 secrets stay
  server-side. No private key contents are read by Python.

## Alerts and Limits

The scheduler detects a failed backup, interrupted prior run, no successful upload
for over 30 hours, and upload-key expiry within 14 days. It attempts each unsent
event at most once per hour and records SMTP acceptance to avoid duplicate mail.
After a previous failed slot recovers, it attempts a recovery notification.

The existing credential creation/verification policy requires at least seven days
of remaining key lifetime. This policy has not been weakened: renew the upload key
when the 14-day alert arrives, before it reaches that seven-day threshold. The
current upload credential expires on 28 February 2027; the recovery credential is
separate and must also be renewed independently.

Server shutdown, cron failure, missing/unreadable scheduler code/config, or total
SMTP/network failure cannot reliably be reported by that same server. A separate
external dead-man monitor/heartbeat is still required for those cases; none was
silently registered with a third-party service. An SMTP acknowledgement is not
proof of delivery to the inbox. SMTP settings are a protected server-side snapshot
of the effective application configuration at setup; coordinate updates when
rotating the SMTP credential.

## Storage and Security

- Runtime: `/home/deploy/.local/lib/ecafe-backup/<source-hash>/`, directory 0700,
  source files 0600; independent of `/opt/ecafe/backend`, which deploy replaces.
- Config/state: `/home/deploy/.config/ecafe-backup/schedule-config.json` and
  `schedule-state.json`, 0600. The former contains SMTP credentials; do not print it.
- Locks: `schedule.lock` and existing `backup.lock`, exact owner/mode checks.
- Plaintext stays in private staging and is removed before any B2 upload.
- Only the current successfully uploaded **daily** ciphertext is removed locally,
  after its private receipt/length/SHA-256 match. Its receipt remains. The earlier
  manual ciphertext and all offsite versions are untouched. Upload failures retain
  their ciphertext for reconciliation; free-space guards eventually stop new work.
- Offsite copies currently accumulate: no retention deletion, immutable Object
  Lock or ransomware-proof guarantee is configured. Agree retention/cost limits
  before long-term growth becomes significant.
- Timeout is 30 minutes in Python, with a separate process-group timeout/kill bound
  around the cron command. SIGTERM raises into cleanup. A hard kill/host crash can
  leave private staging behind and requires manual review after the alert; this
  is logical deletion, not forensic secure erasure.
- No root/sudo/SSH-key, firewall, application session, Redis ACL or permission
  changes were made. No business writes or live restore was performed.

## Operator Commands

Use the bundled Python or an installed Python 3.12+ from a trusted terminal in
`deploy/backup`. Never pass an SMTP/B2 password as an argument or paste private
state/config into chat.

```powershell
python -B configure_daily_backup.py status
python -B configure_daily_backup.py check
python -B configure_daily_backup.py alert-test
```

`check` monitors only; it does not create a backup. `alert-test` sends a labelled
test message. For explicitly approved actions:

```powershell
python -B configure_daily_backup.py run-now
python -B configure_daily_backup.py disable
```

`run-now` deliberately makes another encrypted copy, even if the current slot was
already attempted. `disable` removes only the managed cron block, not backups or
credentials. A new version is prepared with `prepare --recipient ...` and enabled
only after the test/first-upload gates pass. Source changes alone or a normal API
deployment do not automatically replace the installed private scheduler runtime.
Do not edit the crontab concurrently with installation.

## Automated Tests

### Prepared Upload Diagnostics and Bounded Retries

The follow-up fix records `failure` (or `monthly_failure` for monthly promotion)
in the existing private scheduler state and
returns a sanitized projection in controller `status`. This is a local code
change only: preparing or testing it does not install a runtime, start a backup,
send a heartbeat, or delete an existing archive. A normal API deployment does not
upgrade the independently installed backup runtime.

- Diagnostics contain only allowlisted phase/code, numeric HTTP status and attempt
  count, known B2 error code, retry eligibility, and unknown-outcome flag. Request
  headers, tokens, key IDs, URLs, provider messages, exception text and traceback
  are never copied to the diagnostic record. Unknown errors become `backup_failed`.
- At most **3 total attempts** operate on the same ciphertext and object name,
  with 2/4-second backoff, a 15-minute retry budget and the existing whole-job
  timeout. Each retry fetches and validates a fresh B2 upload URL/token and opens
  the local stream from byte zero. Database collection/encryption is not repeated.
- Retryable cases: upload connection establishment timeout, temporary upload-URL
  network errors, explicit HTTP 408/429/5xx, or an expired/invalid upload token.
  Numeric `Retry-After` up to 60 seconds is respected; longer or unsupported values
  stop this run rather than retrying earlier than requested.
- Permission/usage-cap failures, unsafe destinations, TLS verification failures,
  invalid receipts and checksum mismatches stop immediately. A connection reset
  or read timeout after upload starts is conservatively recorded as
  `b2_upload_outcome_unknown`, without blind replay: this write-only key cannot
  reconcile whether an object/version was committed. No reconciliation deletes
  or broader permissions are introduced.
- Failed uploads retain local ciphertext and never produce a success receipt or
  success heartbeat. A later successful run clears stale current-failure fields
  and records its validated upload attempt count. Existing alerts, locks,
  encryption, retention boundaries and restore/readback flags remain unchanged.

Example of a safe failure projection (synthetic, not a live diagnosis):

```json
{"code":"b2_http_error","phase":"uploading_encrypted_archive","attempt":3,"http_status":503,"b2_code":"service_unavailable","retryable":true,"outcome_unknown":false}
```

`retryable` describes the error category, not an additional scheduled retry: after
attempt 3 the run is failed. Only a future slot or an explicitly authorized new run
can start a new backup. This fix cannot recover the missing details of an earlier
failure that the old runtime did not record.

The synthetic tests run in CI without live B2, SSH, SMTP or application services.
They cover attempt limits, response-size/secret filters, file-stream rewind, fresh
targets, Retry-After, permanent/ambiguous failures, atomic failure state and stale
diagnostic clearing. Provider retry guidance:
[Backblaze integration checklist](https://www.backblaze.com/docs/cloud-storage-integration-checklist).
The conservative unknown-outcome stop above is intentional rather than claiming
an exactly-once upload guarantee.

- Windows regression run: **105 tests, 88 passed, 17 POSIX-specific skipped**.
- Linux runtime tests on the server: **25 passed**, including actual POSIX locking,
  private-file mode and symlink cases, using synthetic directories and mocked
  backup/SMTP/B2 functions; no business data is read by these tests.
- Cases include due-time boundaries, timezone conversion, missed-slot catch-up,
  no duplicate slot, failed/interrupted/stale backup, expiry warning, SMTP retry
  deduplication, STARTTLS before login, TLS failure, private state/cleanup guards,
  unchanged existing cron jobs, concurrent crontab edit refusal, enable gates,
  stopped cron detection and runtime/config-change detection.
- Live checks: labelled SMTP test accepted, actual encrypted daily-path upload
  acknowledged, protected config 0600, same-slot minimal-cron check passed, API
  readiness HTTP 200 and unchanged container/start time.

Primary references:
- [crontab format](https://man7.org/linux/man-pages/man5/crontab.5.html)
- [Python SMTP/TLS API](https://docs.python.org/3/library/smtplib.html)
