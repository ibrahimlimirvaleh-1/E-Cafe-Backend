# Daily and Exact-Calendar Monthly Retention

Date: 1 December 2026, Asia/Baku. Branch: `ops/daily-backup-alerting`.

**Status:** enabled. The owner ran the private terminal helper and reported
`HAZIRDIR`, confirming the B2 daily policy readback, unchanged manual metadata and
no master credential storage. A subsequent agent read-only check independently
verified the active managed cron, successful monthly upload, restricted monthly
account scope, exact expiry calculation and healthy API. No commit/push was made.

## Live Verification

- Monthly source run: `20261130T213120Z-ec4acfb7` (1 December 2026 in Asia/Baku).
- Monthly object: `ecafe/monthly/2026-12/20261130T213120Z-ec4acfb7/backup.tar.gz.age`.
- Encrypted size: 444,012,159 bytes. B2 listed length and SHA-256 metadata matched
  the private upload receipt; this is not an independent ciphertext download.
- SHA-256: `8df6b82a3ad1914ad95aef4772082212140f16c3fad48daf32187af9b22f9321`.
- Six-calendar-month expiry: **1 June 2027, 01:32:04.078 Asia/Baku**. Deletion is
  eligible after this instant, subject to the normal cleanup/freshness guards.
- Actual B2 monthly authorization was checked: exactly `listFiles/deleteFiles`,
  exact bucket and `ecafe/monthly/`. Its server file mode is 0600.
- One monthly version listed, zero expired candidates, no delete API call made by
  the verification. The helper's initial cleanup likewise reported zero deletions.
- Daily upload, monthly upload and retention-check statuses succeeded; local
  current-run ciphertext was cleaned. The managed schedule is active.
- API readiness HTTP 200; same container ID/start time as before setup. No restart.
- The agent did not obtain the master key or directly reread the daily bucket
  policy. That readback/manual-inventory check was performed by the owner's helper.
- Waiting 30 days/six months to observe real provider/worker expiry remains a
  future operational check; synthetic deadline/deletion tests have passed.

## Approved Policy

- Daily objects: prefix **`ecafe/daily/`**, retained at least 30 days.
- Monthly objects: prefix **`ecafe/monthly/`**, six **calendar** months from the
  actual B2 upload timestamp in **Asia/Baku**, not 180/183/184 fixed days.
- Manual objects: **`ecafe/manual/`**, excluded from both deletion mechanisms.
- No new immutable Object Lock policy or other bucket setting is changed.

The first successful daily backup of a month is uploaded a second time, using the
same encrypted bytes, to `ecafe/monthly/YYYY-MM/<run>/backup.tar.gz.age`. The month
is selected from the source backup's Asia/Baku timestamp. No second database dump,
plaintext export or offsite download is needed. The monthly object is independent
of the daily object and survives daily expiry. Its own provider upload time starts
the full six-calendar-month retention interval.

For example, 1 December at 04:16 expires on 1 June at 04:16. An upload on 31 August
expires on the last day of February at the same local time (28th or leap-year
29th). Source timestamps around UTC midnight use the correct Baku month.

## Why Two Different Mechanisms

B2 lifecycle rules use a number of days; date-based S3 expiry is not supported.
It cannot express exactly six calendar months for every upload date. Therefore:

1. Daily age uses a narrow B2-native lifecycle rule:
   `daysFromUploadingToHiding=29`, `daysFromHidingToDeleting=1`. Bytes remain
   recoverable by file version ID during the hidden final day; physical deletion
   becomes eligible at 30 days. B2 processes lifecycle asynchronously, so deletion
   is not guaranteed at the exact upload anniversary second.
2. Monthly expiry is calculated in Python with calendar-month arithmetic. The
   existing 15-minute cron tick checks monthly cleanup no more than hourly. It
   deletes only eligible immutable monthly file-version IDs after their six-month
   deadline, on the next successful check (normally within about 75 minutes, not
   at a guaranteed exact second).

Monthly cleanup requires a recent successful monthly checkpoint (within 35 days)
before deleting any expired version. If new backups stop, it fails closed and
alerts rather than deleting the only remaining old copy. Host/credential failure
can therefore prolong retention; expired copies are not deleted early or without
confirmation. This is operational backup retention, not a certified regulatory
erasure deadline.

## Accounts and Secret Boundaries

- Existing upload account stays **`writeFiles` only**, existing bucket, `ecafe/`.
  Its role/credential is not broadened or replaced.
- A separate 90-day monthly maintenance account receives exactly
  **`listFiles` and `deleteFiles`**, one bucket, **`ecafe/monthly/` only**.
  It cannot read file contents, upload, delete daily/manual copies, or manage
  buckets/keys. Real authorization scope/expiry is checked before installation
  and before every cleanup.
- That restricted credential is stored server-side in
  `/home/deploy/.config/ecafe-backup/monthly-retention.json`, mode 0600, within
  a 0700 directory. This intentionally allows the server to delete monthly copies;
  it is not ransomware-proof monthly retention. A host compromise may use that
  monthly credential, but does not gain daily/manual deletion rights from it.
- The admin/master credential is used only in the owner's local process memory
  to create the restricted account and update/read back the daily bucket policy.
  It is not written to disk, sent to SSH, or printed. No private recovery identity
  is needed or opened.
- Renew the restricted monthly credential before its 90-day expiry. A 14-day
  warning is implemented; an expired key stops cleanup, preserving data.

## Owner-Run Activation

Use a trusted private terminal without a transcript/screen recording. Never enter
real keys in chat. Plan-only (no bucket/key changes or new backup):

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "C:\Users\mirvaleh.ibrahimli\Desktop\E-Cafe-Backend\deploy\backup\Set-BackupRetention.ps1"
```

Apply the owner-approved deletion policy and run the first monthly smoke test:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "C:\Users\mirvaleh.ibrahimli\Desktop\E-Cafe-Backend\deploy\backup\Set-BackupRetention.ps1" -Apply
```

The script privately prompts for master keyID/applicationKey. It then:

1. Verifies the exact B2 account/private bucket and existing server upload scope.
2. Refuses broad, overlapping, manual or monthly lifecycle rules needing review;
   unrelated non-overlapping rules are preserved.
3. Creates/verifies the restricted monthly account if not already installed,
   sends only that restricted credential via trusted-host SSH, and stores it 0600.
4. Takes a metadata-only manual-version fingerprint (no content download), updates
   only the lifecycle field with `ifRevisionIs` concurrency protection, reads back
   the result, and compares manual metadata/unrelated bucket settings unchanged.
5. Runs Linux synthetic tests and a labelled SMTP test, then makes one actual daily
   encrypted backup and its first monthly checkpoint. It checks the live monthly
   listing/expiry plan. No real aged monthly object should exist at initial setup.
6. Activates the updated versioned cron command only if daily upload, monthly
   upload and cleanup checks succeed. Source lives outside the deploy-replaced
   backend directory; application services are not restarted.

The helper can return an indeterminate partial phase after a network failure;
do not blindly repeat, revoke credentials or rollback the entire bucket policy.
Reconcile the reported phase first. A created key may already be installed even
when the client did not receive its receipt. Only the final safe status should
be shared; never master keys or full logs.

## Guardrails and Tests

Windows regression: 118 tests, 101 passed and 17 POSIX-specific skipped. All 38
targeted scheduler/backup/retention tests also passed under Linux on the server,
including the two POSIX cases skipped in the targeted Windows run. PowerShell
retention wrapper: 15 checks passed without real credential/API operations.

- Calendar-month end/leap-year/Baku-boundary tests, including just before/at expiry.
- Daily total age 29+1=30, preserved unrelated rules, rejection of empty/broad/
  manual/monthly overlaps, revision-CAS update and unchanged manual fingerprint.
- Synthetic exact-version deletion and post-delete verification; dry-run makes no
  delete API call. Unexpected keys, hide markers, malformed metadata, future times,
  duplicate IDs, cursor loops or deletion budgets fail closed.
- Monthly inventory limited to 1,000 versions, with at most 12 deletions per run;
  no bucket-wide listing/deletion/prune exists in the server cleanup worker.
- Same ciphertext promotion, source receipt/hash checks and idempotent reuse of
  a persisted monthly receipt. Monthly upload failure does not invalidate a good
  daily backup; it retains local ciphertext and emits a dedicated alert. Upload
  acknowledgement is not silently labelled readback/restore verification.
- PowerShell parser/SecureString/stdin/no-file-write guards.
- Real B2 30-day deletion and a six-month deadline cannot be observed immediately;
  tests use synthetic aged metadata and mocked B2 endpoints. No live manual or
  existing backup is deleted by those tests.

There is a small crash window after B2 accepts a monthly upload but before its
receipt is persisted; reconciliation may find an extra version. The limited
maintenance role can list its metadata. Do not broaden it to read/admin access
or remove the fresh-checkpoint requirement merely to clear a backlog.

References:
- [B2 lifecycle age rules](https://www.backblaze.com/docs/cloud-storage-lifecycle-rules)
- [B2 lifecycle update and revision precondition](https://www.backblaze.com/apidocs/b2-update-bucket)
- [B2 S3 date-based expiration limitation](https://www.backblaze.com/apidocs/s3-put-lifecycle-configuration)
