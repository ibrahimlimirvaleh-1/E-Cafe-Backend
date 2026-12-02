# Critical Sentry alerts to Telegram

## Status and architecture

This is an opt-in, separate service. Adding it to the solution does not start it
or change the existing deployment. The regular API Dockerfile publishes only API
and migrator. Production activation needs a separately reviewed proxy/container
deployment and private configuration. No bot/Sentry secrets belong in Git.

Flow: ECafe -> existing Sentry SDK/privacy filter -> Sentry Cloud alert rule ->
signed webhook -> separate relay -> durable SQLite outbox -> Telegram.

- No Telegram request occurs in business requests or in the webhook handler.
- No new business-database table, Redis dependency or application credential.
- The relay is an independent process; application failures do not share its
  request pipeline. Whole-host/network/disk failure still affects it. Keep
  external HetrixTools site/API/backup monitors; do not replace them with relay.
- Existing `SentryPrivacy` continues to discard body, user, headers, cookies,
  arbitrary extras and exception messages. Critical message fingerprints are
  derived from category/event hashes, not free-form message or trace ID, so
  privacy redaction does not merge unrelated critical events into one issue.
- Scope is existing Sentry error/fatal events. This does NOT add new payment
  reconciliation, CPU/RAM, queue instrumentation or frontend error capture.

## Security and noise policy

- Private config at `ECAFE_ALERT_CONFIG`: absolute path, <=16 KiB, not symlink;
  exact 0600 on Linux. State uses a dedicated 0700 directory and 0600 SQLite DB.
- Required: Sentry integration **Client Secret** (not DSN), one project ID,
  organization slug, bot token and one paired positive private chat ID.
- Production only; warning/info, other projects/environments/actions ignored.
- HMAC-SHA256 checked in constant time over exact raw bytes before JSON parsing.
  Only `event_alert`/`triggered` results in a queue item. Other authenticated
  integration events get 202 with no message.
- At most 128 KiB body, depth 32, no encoded bodies, five-second body deadline,
  max eight concurrent webhook requests and 120 requests/minute globally (429
  on saturation). Malformed input has no detailed output.
- Signed event time must be within the last 15 minutes (two-minute future clock
  tolerance). Unsigned header timestamp is not trusted for replay protection.
- Project + event ID deduplicates redelivery for 24 hours. Queue stores only
  IDs, level, counts and timestamps; raw webhook/user/exception text never persists.
- Max 10,000 dedupe records / 1,000 issues / 100,000 pending count per issue;
  SQLite page budget ~64 MiB, FULL synchronous WAL, parameterized SQL. Queue-full
  or temporary database failure gets 503 rather than a false success.
- First matched alert goes immediately. Repeats for one issue are grouped with
  a 15-minute cooldown. A first fatal escalation bypasses issue cooldown, not
  global rate limits. Count means **webhook alerts grouped**, not total errors.
- A two-minute lease prevents competing workers from processing the same batch.
  New arrivals during send are not cleared with the old batch. At-least-once:
  a crash/timeout after Telegram accepted but before SQLite commit can duplicate
  a message. Telegram sendMessage offers no exactly-once delivery guarantee.
- Max ten send attempts per minute globally; bounded retry/backoff, Telegram
  `retry_after` honored globally up to one hour. 400/401/403 or eight failed
  attempts become dead-letter, not an infinite silent retry loop.
- Sender uses fixed HTTPS `api.telegram.org`, no redirects/environment proxy,
  bounded response size and ten-second overall cancellation. No HttpClientFactory
  URI logging: the Telegram token is part of its request path.
- Message has fixed text + numeric issue ID + level + grouped count. The Sentry
  link is constructed from the configured organization, never payload URLs.
  Plain text only, previews disabled, protected content enabled. No stack trace,
  HTTP path/query, request body, personal data, credentials or raw exception.
- `/health/ready` returns 503 for dead-letter or backlog older than 30 minutes;
  normal 15-minute grouping is not a false alarm. Monitor the relay externally.

## First step: verify the owner's bot privately

The owner created `@ecafe_ops_alerts_bot` and sent `/start`. Do not send its token
in chat, screenshot, browser URL, CLI arguments, `.env` or repo JSON.

Run locally (this changes neither Sentry nor the server):

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\Desktop\E-Cafe-Backend\deploy\alerts\Test-TelegramAlertBot.ps1"
```

Enter token into the masked prompt. The terminal prints an ephemeral
`ecafe-pair-...` challenge. Send it **only to the new Telegram bot**, not this
chat. The helper accepts only an exact fresh challenge from a private human
chat whose sender ID equals chat ID; it does not trust the first `/start` or
an arbitrary first bot follower. Multiple matching chats fail closed.

It confirms getMe username, refuses an existing webhook without deleting it,
then sends one explicitly labelled TEST to the paired private chat. No token,
chat profile or chat ID is printed/persisted. API errors/tracebacks are redacted.
It does not acknowledge/clear unrelated pending updates or modify bot commands.
Report only success/failure, never the token or full console contents. Token is
not saved; private provisioning is a later separately approved action.

## Activation gates (not performed automatically)

1. Confirm the bot connection/test with its owner and verify the intended Sentry
   project. Verify the current account supports internal integration alert action;
   do not buy/upgrade a plan without separate approval.
2. Sentry Settings -> Developer Settings -> Internal Integration; enable alert
   rule action and configure webhook. Keep unnecessary API read/write grants off;
   relay makes no Sentry API calls and needs no Sentry API auth token.
3. Endpoint must be a dedicated HTTPS route, e.g. `/ops-alerts/hooks/sentry`.
   Generated webhook data goes only to this relay, not directly to Telegram.
   Do not use public request-capture services with production payloads.
4. Privately provision config using a protected operator workflow; do not paste
   secrets into `relay.example.json`. Use a new untracked outside-repo 0600 file.
   After the separate source-only staging step, run the owner-side installer below.
5. Review Docker UID/GID (must be non-root), private state directory and existing
   proxy network. `compose.example.yml` has no production defaults and fails on
   missing paths/UID/network. Bind only localhost, cap-drop/no-new-privileges,
   read-only rootfs, 192 MiB limit and bounded Docker logs. Do not mount Docker
   socket, application volumes, DB credentials or backup directory into relay.
6. Proxy rewrites `/ops-alerts/hooks/sentry` -> `/hooks/sentry` and
   `/ops-alerts/health/ready` -> `/health/ready`, with body/time/rate limits.
   Do not log request body/signature headers; never weaken global TLS/auth rules.
   Reuse a separately reviewed Caddy change, not an automatic public port opening.
7. Source alert rules, Production only: fatal immediately; error new/regressed
   issues and a sustained burst (e.g. >=5 in 5 minutes). Exclude routine 4xx/auth
   warnings. Use Sentry-side throttling as well as relay dedupe.
8. Add a separate HetrixTools monitor for relay ready endpoint with the existing
   contact list. This catches stopped relay, failed token and backlog; initial
   queue acceptance alone cannot prove notification delivery.
9. Send a clearly labelled synthetic Sentry error in a separate test project or
   controlled test scope, verify webhook signature/dedupe/queue/Telegram. Do not
   deliberately crash live payment/order operations. Production switch requires
   explicit owner acceptance after controlled end-to-end test.

## Private first activation

Operator staging (`prepare_relay.py`) uploads an allowlisted source archive only,
checks its SHA-256 on the pinned SSH host, runs Linux isolation/rollback tests and
validates the candidate Caddy config without applying it. It builds a dedicated
Docker image and records its immutable image ID in a private prepared receipt.
No application container is recreated, no credential is installed, and no alert
route is exposed at this stage. Source staging refuses an existing installation;
do not retry partial failures without inspection.

The approved target is organization `ecafe-yr`, project `4511864314527744`,
environment `Production`. The owner then runs in their own local terminal:

```powershell
& "$env:WINDIR\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "$env:USERPROFILE\Desktop\E-Cafe-Backend\deploy\alerts\Install-TelegramAlertRelay.ps1"
```

Enter the Telegram bot token and Sentry integration **Client Secret**, not an
auth token or DSN, into the masked prompts. Send the new nonce only to the bot.
The private chat is verified again; a labelled TEST is sent. Secrets are sent
only in strict-host-key SSH stdin, never argv, files on the local PC, or output.

The first-install controller checks the prepared image ID, creates a 0600 config
and 0700 state directory outside the repository, starts only `ecafe-alert-relay`
under host UID/GID 1000 with the documented resource/security limits, and checks
local readiness before Caddy reload (not restart). HTTPS readiness and original
website/API readiness must all pass. Other containers' IDs, images and start
times must be unchanged. No database/Redis/socket/backup volume is mounted.

The Caddy route has exact GET-ready and POST-webhook matchers; all other requests
under `/ops-alerts/` receive 404. Explicit `route` preserves fallback ordering.
The existing global request/header privacy filter is required. On failure after
proxy update, restore only the unchanged candidate file and reload it; stop only
the new relay. Preserve private files/state for review, never delete DB/backup
volumes. A concurrently changed Caddy file is never overwritten by rollback.

First activation does not modify Sentry account settings or alert rules. Configure
the integration webhook/alert action only after relay HTTPS readiness succeeds.
Client Secret correspondence is proven by the later Sentry-signed end-to-end
test, not by merely accepting a well-formed secret. Keep secrets off screenshots.

## Automated verification

```powershell
dotnet test tests/ECafe.Tests/ECafe.Tests.csproj -c Release --filter "FullyQualifiedName~AlertRelayTests|FullyQualifiedName~LoggingPrivacyTests"
& $python -B -m unittest discover -s deploy/alerts -p 'test_*.py'
```

These tests use synthetic credentials, real isolated local SQLite files and mock
HTTP transport. No production database/Redis/Telegram/Sentry is used. Broader
PostgreSQL/Redis integration tests require isolated CI services; do not point
their test connection variables at live systems.

Rollback disables the Sentry rule/relay deployment only; never disable existing
HetrixTools monitors or delete backups/business data. Preserve private state for
investigation; rotate bot/integration credentials on suspected disclosure.

Sources:
- https://docs.sentry.io/integrations/integration-platform/webhooks/
- https://docs.sentry.io/integrations/integration-platform/webhooks/issue-alerts/
- https://docs.sentry.io/product/monitors-and-alerts/alerts/
- https://core.telegram.org/bots/api#sendmessage
- https://core.telegram.org/bots/tutorial#obtain-your-bot-token
