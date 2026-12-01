# Docker Build Cache and Disk Guard

Date: 1 December 2026, Asia/Baku. Branch: `ops/docker-cache-disk-guard`.
Status: installed and enabled on the deploy account after owner approval.
No commit/push was made. Existing backup jobs, objects and credentials were not
reconfigured; no new backup or offsite deletion was started by this task.

## Policy

| Item | Setting |
| --- | --- |
| Disk sampling | Every 15 minutes, at minutes 05/20/35/50 |
| Daily old-cache cleanup | 03:50 Asia/Baku (23:50 UTC), before the 04:15 backup |
| Minimum unused cache age | 168 hours (7 days), never relaxed automatically |
| Cache reserve | 8 GB, using supported Docker flags |
| Warning | Less than 9 GiB free |
| Critical | Less than 7 GiB free |
| Recovery | At least 10 GiB free after a warning/critical incident |
| Extra low-space attempt | At most once per 6 hours, still the same 168h filter |
| Alert destination | Existing protected SMTP configuration, ecafeadmin@gmail.com |

The 8 GB setting is a cache reserve, not a guarantee that total cache stays below
8 GB. Younger/in-use cache remains protected. No fallback to `--all`, younger ages,
image/container/volume/system prune, filesystem deletion, or backup deletion exists.
If old eligible cache is insufficient, the monitor alerts instead of broadening
its deletion scope. New builds can grow disk usage faster than a 15-minute check;
this reduces risk, not an absolute guarantee that storage can never fill.

## Exact Cleanup Boundary

The Docker CLI target is pinned to `/usr/bin/docker --host unix:///var/run/docker.sock`.
Environment host/context/builder overrides are rejected. The default context must
be local. For Buildx, the selected `default` builder must use the Docker driver and
the local default endpoint. No builder bootstrap or new container is requested.

The server supports the Buildx command variant:

```text
docker --host unix:///var/run/docker.sock builder prune --builder default --force --filter until=168h --reserved-space 8GB
```

A legacy engine may use the separately whitelisted `--keep-storage 8GB` variant
only when its help advertises that exact supported API. Unknown flags/builders
fail closed. There are only two allowed mutating command arrays; all other
Docker commands in the worker are narrowly whitelisted metadata/help reads.

Before pruning, the worker takes the existing schedule lock, then the backup
lock, both nonblocking. Active manual or scheduled backups therefore defer
pruning; they are not stopped or restarted. A separate maintenance lock prevents
two disk jobs from overlapping. Docker itself protects actively leased cache;
this does not introduce a shared lock into unrelated deployment workflows.

Before/after snapshots compare all container IDs/start times/running flags,
image IDs and volume names. No container environment, health log, volume content,
database row or backup content is inspected by the worker. Concurrent runtime
changes are reported rather than automatically rolled back or called a clean
unchanged result. Prune command output/errors are withheld, never emailed raw.

## Scheduling and Secrets

- A separate `ECAFE DISK MAINTENANCE v1` block is added to the deploy crontab.
  The existing backup and all other cron lines remain byte-for-byte unchanged.
- The 15-minute offset avoids the existing backup monitor's usual 00/15/30/45
  cadence. UTC due-slot arithmetic handles catch-up after a reboot. No root/sudo,
  system timezone, API restart or Docker daemon configuration change is needed.
- The private versioned runtime lives outside `/opt/ecafe/backend`, so a normal
  API deployment does not delete it. Updates require explicit helper activation;
  merely deploying the repository does not change the installed disk cron target.
- `disk-maintenance-state.json` and `disk-maintenance.lock` live in the existing
  protected backup-config directory. State is atomic 0600, parent 0700. Fixed
  filename allowlists prevent writing to credentials or arbitrary paths.
- The worker reads only the existing SMTP configuration for alerts. No B2 key,
  master credential, recovery identity or offsite API is used by the disk job.
- Activation requires passed Linux tests/local preflight plus a recent successful
  scoped cleanup with unchanged inventory and an SMTP-accepted labelled test mail.
- Cron wraps the process in `nice` and a 360-second timeout, followed by a bounded
  kill grace. Individual Docker prune calls have a 180-second client timeout.
  An interrupted/indeterminate cleanup is not reported as success or blindly
  repeated at every tick.

## Alerts

Warnings are deduplicated per incident/day. A warning-to-critical transition has
its own alert; recovery uses the 10 GiB threshold to avoid threshold oscillation.
Failed SMTP attempts can retry after an hour. Pending recovery delivery is retained
until accepted. Cleanup failure has a separate alert and never relaxes the filter.

Messages include only allowed numeric disk values and fixed event codes. They do
not contain passwords, tokens, exception text, Docker stdout, database data or
private paths. SMTP uses the existing TLS/certificate checks. A labelled
`disk_maintenance_test` message was accepted by the provider; actual inbox delivery
must be confirmed by the owner, not inferred from SMTP acceptance.

A complete host/cron/SMTP failure cannot be reliably reported by that same host;
an external dead-man monitor remains a separate requirement. If there is no free
space even to persist a tiny private state file, deduplication cannot be guaranteed.

## Verification Performed

- Windows regression: 137 tests, 118 passed and 19 POSIX-specific skipped.
- Linux targeted regression on the server: all 57 tests passed, including actual
  nonblocking backup/maintenance locks and private-file cases.
- Tests cover fixed Docker command/age/space allowlists, remote overrides,
  builder identity, safe metadata inspection, thresholds/hysteresis, daily and
  emergency cadence, deduplication/recovery retry, cleanup error sanitization,
  backup lock deferral, no backup/retention invocation, numeric-only mail details,
  preserved cron text and activation gates.
- Live preflight passed without cleanup. One explicit real scoped cleanup then
  completed with unchanged container/image/volume inventory. Free space remained
  approximately 11.05 GiB; no minimum reclaimed-byte amount is claimed.
- Minimal cron-environment execution returned exit 0. Excluding only the new disk
  block, the crontab hash matched the pre-installation hash exactly.
- The last successful backup run remained `20261201T001502Z-85692ee8`, and the
  number of local run directories stayed six during this verification. This task
  did not produce a daily/monthly backup or change their retention rules.
- API readiness returned HTTP 200 and its start timestamp remained unchanged.
  Disk state permissions were verified as 0600.
- Actual low-space conditions were simulated only in tests; production disk was
  not filled and no service/credential was disabled to manufacture a failure.

## Operator Commands

Run from a trusted PowerShell terminal using the discovered bundled Python:

```powershell
$backupDir = "$env:USERPROFILE\Desktop\E-Cafe-Backend\deploy\backup"
. "$backupDir\Rotate-BackupUploadKey.ps1"
$python = Find-BackupPython
$ctl = "$backupDir\configure_daily_backup.py"
& $python -B $ctl disk-status
& $python -B $ctl disk-check
```

`disk-check` performs metadata/disk preflight only: no prune, mail or new backup.

```powershell
& $python -B $ctl disk-alert-test
& $python -B $ctl disk-disable
```

`disk-alert-test` sends a clearly labelled test and records its safe timestamp.
`disk-disable` removes only the disk cron block; backup cron and data remain.
After an approved code update: `disk-prepare` tests without enabling, `disk-clean-now`
deliberately runs the fixed old-cache cleanup once, and `disk-enable` checks the
gates before replacing only the disk block. Do not edit the crontab concurrently.
No need to rerun backup `-Apply`, `run-now`, rotate keys or supply a master key.

Primary references:
- [Docker builder prune](https://docs.docker.com/reference/cli/docker/builder/prune/)
- [Docker Buildx prune](https://docs.docker.com/reference/cli/docker/buildx/prune/)
