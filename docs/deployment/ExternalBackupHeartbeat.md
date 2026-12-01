# External backup heartbeat (HetrixTools + Telegram)

## Purpose and limits

The independent provider expects proof of a new successful daily B2 upload.
It can notify the owner even when this ECafe host and its SMTP job are down.
Existing SMTP alerts, backups, monthly retention and disk maintenance remain in place.
The provider receives only an HTTPS GET to the private heartbeat URL. No database
rows, receipts, archives, SMTP credentials or B2 keys are transmitted.

This signal confirms the already-validated upload acknowledgement, not readback,
decryption or a restore test. Monthly promotion and retention failures still use
their existing SMTP alerts; they are not misrepresented as daily upload failures.

## Provider setup (owner)

Create a Website monitor for each public URL:

- Site: `https://2-28-52-34.sslip.io/`
- API: `https://2-28-52-34.sslip.io/health/ready`
- Method GET, SSL validation enabled, four locations, 1-minute checks.
- Assign the contact list with the owner's verified Telegram destination.

Create a third monitor:

- Name `ECafe Daily Backup`, type Heartbeat Monitor / Cron Job.
- Advanced schedule `15 4 * * *`, timezone `Asia/Baku`, grace 60 minutes.
- Assign the same contact list.
- Do not open or screenshot the generated private URL. A GET itself asserts success.

Provider documentation:

- https://docs.hetrixtools.com/advanced-cron-job-monitoring/
- https://docs.hetrixtools.com/telegram-integration/
- https://hetrixtools.com/pricing/uptime-monitor/

The free plan currently requires signing in at least once every 90 days.
Recheck plan terms before relying on it for production. Telegram delivery test
alone does not prove outage detection or correct assignment to all monitors.

## Private installation (no backup or fake signal)

Use the **new** URL if an earlier one appeared in chat/screenshots. Recreate that
heartbeat monitor first; do not rotate the unrelated Website/API monitors.

Run in the owner's local PowerShell, not chat:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\Desktop\E-Cafe-Backend\deploy\backup\Set-BackupHeartbeat.ps1"
```

Paste the URL only into the masked `Yeni Heartbeat URL` prompt. The wrapper uses
SecureString input and existing private-text conversion. The plaintext is used
in process memory and stdin to the local helper, then verified SSH stdin.
It is never placed in command arguments, Git, a local credential file or stdout.
Do not use `curl URL`, `Write-Host`, screenshots, or terminal transcripts with
plaintext URLs. No master key, bot token or new Telegram permissions are needed.

The installer:

1. Tests a hash-addressed private runtime on the Linux host.
2. Requires the existing daily cron and working cron daemon.
3. Holds the existing schedule lock, refusing concurrent scheduler work.
4. Writes `~/.config/ecafe-backup/backup-heartbeat.json` once (0600; parent 0700).
5. Updates only the existing daily cron's runtime path, preserving its schedule,
   the disk-monitor block, and other cron entries with compare-before-write.
6. Does **not** ping HetrixTools, start a backup, touch a database, or restart services.

A second install of the same URL is idempotent. A different URL is refused for
separate rotation review; it never silently overwrites a prior credential.
If setup is not confirmed, report only that outcome, not raw output or the URL.
Do not assume the cron changed or the monitor is armed after an error.

## Success and outage behavior

- No config: existing backup behavior is unchanged.
- After a daily run, validate bucket, daily object prefix, run, hash, byte count,
  private on-disk receipt, upload status and removed plaintext staging.
- Only a receipt finished after installation, in the current 04:15 Baku slot,
  not in the future, and at most one hour old may produce a signal.
- A failed/running run, manual receipt, missing/mismatched receipt, previous day's
  backup, or pre-installation backup cannot keep the monitor artificially healthy.
- Only `https://sm.hetrixtools.net/hb/?s=<32 lowercase hex>` is accepted. TLS
  verification is mandatory. No redirects, environment proxy or netrc auth.
  A fixed `ECafe-BackupHeartbeat/1.0` User-Agent identifies the client; the provider
  can reject the default Python User-Agent with HTTP 403. No user data goes in headers.
  Timeout is 10 seconds, no body/log output, only 2xx responses count as accepted.
- Persist attempt and run before sending. A successful run is not resent.
  Failed deliveries retry no more than once per ten minutes on the normal
  15-minute tick, only while the receipt is still fresh. They never rerun backup.
- Provider errors are redacted and do not change a confirmed B2 upload into a
  backup failure. Existing email alert processing continues.

**First-run caveat:** HetrixTools starts monitoring only after its first valid
signal. Until a new successful daily upload occurs, the heartbeat is pending;
it cannot yet detect a first missed backup. Keep SMTP alerts enabled. Either
wait for the scheduled upload or explicitly authorize a separate real `run-now`
to arm it. Do not send a synthetic success ping just to clear the pending status.

## Verification

Local synthetic tests (no live B2, SSH, Telegram, SMTP or production changes):

```powershell
& $python -B -m unittest discover -s deploy/backup -p 'test_*.py'
```

Use the existing Python finder if needed:

```powershell
$backupDir = "$env:USERPROFILE\Desktop\E-Cafe-Backend\deploy\backup"
. "$backupDir\Rotate-BackupUploadKey.ps1"
$python = Find-BackupPython
$ctl = "$backupDir\configure_daily_backup.py"
& $python -B $ctl heartbeat-status
```

Status exposes no URL. `configured` confirms the protected config exists;
`runtime_active` confirms this source bundle is selected by cron. Source changes
after installation intentionally make `runtime_active` false until reviewed
runtime activation. `last_signal_status=accepted` is provider HTTP acceptance,
not proof of a Telegram message or successful restore.

`heartbeat-prepare` installs/tests only a versioned runtime, without changing
cron/config or making a provider request. `heartbeat-check` starts no backup and
will send only when a new, fresh validated receipt is eligible. Its expected
initial result is `waiting_for_fresh_daily_upload`.

After a reviewed runtime fix, `heartbeat-upgrade` activates the tested new daily
runtime using the existing protected URL entirely on the server. It preserves
the config bytes/enabled time, SMTP settings, backup state and unrelated cron;
it neither pings the provider nor starts backup. Then use `heartbeat-check` to
retry an eligible receipt, respecting the ten-minute retry cooldown. Do not
reset its timestamp or weaken the freshness guard just to obtain a green status.

After an authorized real upload or the next scheduled one:

1. Check backup `status=uploaded` and heartbeat `last_signal_status=accepted`.
2. Confirm the provider's first access time and UP state without exposing the URL.
3. Confirm Site/API monitors are independently UP.
4. Test DOWN/UP Telegram routing with a separate temporary test monitor, never
   by stopping ECafe or disabling real backup scheduling.
5. Keep periodic isolated restore tests: a green heartbeat cannot replace them.

## Rollback

An existing immutable runtime can be reselected in the managed daily cron block
after review, preserving all other lines. Disabling/removing only the provider's
backup monitor stops its alerts but not backups; clearly record lost external
coverage. Never disable the whole daily cron or remove archives/B2 credentials
as a heartbeat rollback. Rotation/removal of installed private config is a
separate reviewed operation, not an automatic cleanup command.
