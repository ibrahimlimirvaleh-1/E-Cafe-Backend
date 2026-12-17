# Backend read paths and delivery reliability

## Scope and boundaries

Work is on `perf/backend-read-paths`, based on updated `origin/dev` (21e8f3b).
The prior holiday branch remains pushed and unchanged. Local AlertRelay Properties
are untouched. No frontend changes, new migration, production requests, load test,
live/user business DB mutation, commit, push or rollout were performed. Synthetic
business data is written only in owned GUID-named test databases.

## B1: Public restaurant reads

The profile response still includes its existing restaurant, menu, tables and
staff fields. Dedicated menu/tables/staff routes now select only the relevant
relations, through `PublicRestaurantReadScope`; eligibility remains active
restaurant plus active contract, with global soft-delete filters intact.
Inactive categories, unavailable/inactive items and inactive/non-waiter staff
are excluded while reading rather than after loading. Table occupancy retains
the same open-status AND ClosedAt-null condition; closed session history is not
materialized. Public URLs, campaigns and content-localization DTOs are unchanged.

The SQL probe compares the previous full Include graph with the new reads on
the same isolated restaurant (two tables, menu, staff and 80 closed + one open
session). It records commands and actual EF entity instances, not an assumed
one-object-per-row count. Results are captured in the test TRX output.

Measured on that same fixture: old full graph8SQL, dedicated menu3SQL,
dedicated tables3SQL. Unique sessions81 -> menu0/tables1; actual EF session
instances162 -> menu0/tables2. A separate single cold local sample was
950.6ms/747.4ms/734.0ms respectively; compilation/JIT and non-pooled local
connections are included. These are raw diagnostic samples, NOT warm latency
percentiles, load capacity, a performance SLA or production numbers.

## B2: Catalog

`GetActiveRestaurants` no longer Includes Categories/Items. Decimal deposit
predicates run in SQL before total/paging: no rule = zero, inclusive maximum,
and free-only combines with all other filters. For implicit dates only distinct
time zones are read first; the existing converter determines each local day.
No PostgreSQL-specific timezone rewrite or date-range restriction was added.
The unique existing restaurant/date deposit index is reused; no new index.

OpenNow still evaluates eligible working-hour metadata with the existing
overnight calculator. Each zone's current local time is computed once per
request, preserving the original Name/Id order. A deposit predicate, if any,
reduces this candidate set before OpenNow. This is NOT constant work for an
unfiltered OpenNow search: it remains O(eligible restaurants/hours). No stale
cache, candidate cap, truncated total or availability guarantee was introduced.

The deposit fixture previously read5candidate IDs before in-memory filtering;
the new query has SQL filtered total3 then a one-row page with COALESCE + LIMIT.
No Category/Item entity is materialized. Existing native and PG catalog tests
cover search/group/date/timezone/overnight/decimal/paging semantics.

## B3: Realtime outbox

1. A short SKIP LOCKED transaction claims a bounded batch by persisting a lease.
2. Recipient resolution and notifier delivery happen outside a DB transaction.
3. A conditional atomic update finalizes only the matching event ID AND lease.

The existing LockedUntil column is reused as a fencing token; the timestamp is
normalized to PostgreSQL microsecond precision. Lease duration covers the
sequential five-second cancellation budgets plus headroom (batch <=100).
Database cancellation cleanup must finish before reusing the context and can
exceed that budget; only notifier waiting is cut short by a proxy timeout.
Failure keeps the same event ID with bounded retry delay. Invalid payloads are
finished with the existing non-sensitive error code. Cancellation/crash leaves
the lease recoverable. A late old worker cannot overwrite the newer claim's
outcome. Sending before acknowledgement can duplicate delivery: this remains
at-least-once, with existing consumer event-ID dedupe/invalidation semantics,
NOT exactly-once. Business transactions are independent of send failure.

Real PG tests compare a row blocked by the old long-transaction selection with
NOWAIT access while the new notifier is held. They also cover multi-worker
claims, expired-lease recovery, late failure fencing, crash/send-before-ack,
claim rollback, and the existing stock/outbox atomicity cases.

## B4: Public read budgets

Public reads have verified-user (or anonymous IP) endpoint buckets plus a shared
IP aggregate bucket, using Connection.RemoteIpAddress after the existing trusted
proxy middleware. X-Forwarded-For is not read directly by the limiter. IPv4-mapped
addresses are normalized. Auth, payment and upload policy values are unchanged.
The aggregate has zero queue; 429/localization/Retry-After use the same handler.

New configuration: `RateLimiting:PublicRead:AggregateIpPermitLimit`. When absent
it falls back to the existing PermitLimit (default60/minute), so this change does
NOT silently increase permitted traffic or claim shared-Wi-Fi capacity is fixed
in production. After measuring legitimate page requests and shared-IP use, the
operator may explicitly set an aggregate budget while retaining per-user and
anonymous abuse protection. These are per-API-process budgets, as before; they
are not a distributed cross-replica quota. Replica count, upstream limits and
global capacity remain rollout inputs. No spoofable client identifier was added.

## B5: Measurement and rollout candidate, not applied limits

`deploy/monitoring/capacity_snapshot.py` reads only aggregate Linux proc/cgroup
and filesystem statistics. It does not enumerate environment/credentials/query
text or change services. Missing metrics are unknown, not capacity evidence.
Run it in the relevant host/container namespace only after operational approval.

The existing Compose example has no API resource settings; the Kubernetes
example has requests/limits. Neither proves the currently deployed limits.
`docker-compose.capacity.example.yml` is an opt-in review candidate requiring
all measured values; it is NOT included by the existing deployment compose.

Before proposing production numbers collect: host and each service's peak RAM,
API working set/GC/threadpool/CPU, cgroup OOM/throttling events, disk growth/free
space, DB active/idle connections and waiting sessions, pool busy/idle/wait time,
request p50/p95/p99/429/timeouts and outbox oldest-age/retry/lease age. Do not log
tokens, connection strings, SQL query text or users. DB inspection should use a
read-only monitoring role and aggregate pg_stat_activity counts/state/wait-event
only. Total pool budgets across replicas/workers must fit measured database
connection headroom, with management/migration reserve. No pool number is set here.

Validate limits in an isolated environment with the same data shape and gradual
bounded load; compare latency, failures, OOM/throttle, queue age and business
invariants. Apply only with separate approval, one controlled change at a time.
If OOM, error/latency/queue growth regress, restore the prior overlay/config and
controlled service version; this patch needs no schema rollback. Do not prune,
flush Redis, stop DB, run production stress or move all workers as a shortcut.

Production capacity, physical hardware, Redis backplane and real email/push
delivery have NOT been measured or claimed. The resource collector has synthetic
unit tests; production resource limits remain an explicit information gap.

## Pre-review verification snapshot

- Final Release build:0warnings/0errors; git diff whitespace check passes.
- Native full serial regression:2734passed/0failed/336environment-dependent
  skips,3070total. This is not a default-parallel stability claim.
- Final targeted real-PG plus native catalog/read/limiter suite:56passed,
  0failed/0skipped, including6real-PGcases. It covers SQL filter execution,
  materialization, claim/recovery/fencing/rollback and unknown send acknowledgement.
- Additional two raw SQL/latency measurement cases passed on a fresh owned PG
  cluster. Test clusters were verified stopped; only fixture-created GUID DBs
  were created/dropped. No existing local database was reused.
- Capacity collector:2synthetic Python tests passed. No Docker overlay was applied.
- Earlier measurement runs exposed incorrect test expectations (one EF object
  per physical row and a direct rather than wrapped PostgreSQL55P03exception).
  Only the measurement/assertion helpers changed to distinguish unique keys,
  actual instances and the provider's exception chain. Production behavior was
  unchanged after the full-suite run; the corrected PG cases were rerun separately.

Artifacts are under Documents/Codex/2026-07-20/dem/tmp/backend-performance:
`full/performance-full.trx`, `measured/performance.trx`, `latency/performance.trx`.
Initial failed measurement logs are retained, not presented as final green results.
This is backend verification, not a combined real browser/production-auth E2E run.

## Post-review fixes

The timeout proxy previously surrounded the whole delivery method, including EF
recipient reads. If cancellation cleanup was delayed, finalization could reuse
the same context before its read completed. Two held-recipient PostgreSQL cases
reproduced the concurrent-context exception on the reviewed implementation.

The processor now awaits actual EF completion/cancellation before finalization.
It checks cancellation again before sending; only the notifier call has a
proxy-bounded wait. The production notifier uses the hub context, not this DB
context. A provider's physical cancellation cleanup can exceed five seconds;
this does not claim otherwise. Retry, event identity, lease fencing, recipient
authorization and at-least-once delivery remain unchanged.

Eight frontend performance keys (24 exact AZ/EN/RU values) are included through
the existing embedded-resource catalog. A bootstrap/draft/save/publish test
confirms they remain editable through the normal translation workflow. No seed
rewrite or migration is required, and frontend handoff parity has zero mismatches.

The frontend owner separately extracted `ChunkBoundary` into its class-named
file. Its 28-file follow-up manifest preserves 24 original frozen file hashes;
only three original files plus the added boundary belong to that delta. The
owner reports build/lint, 3,207 contract checks, 32 focused browser checks,
516 conversion checks and 424 campaign checks passing. Browser APIs are
synthetic, not combined backend/provider E2E evidence.

The full public-profile graph and the 77 legacy loaders documented by the
frontend remain explicit limitations outside these three fixes. No unrelated
resource settings, migrations, live mutations, stage, commit or push were added.

Post-fix verification on the final source:

- Release build: zero warnings/errors; whitespace check passes.
- Initial focused suite: 77 passed, zero failed/skipped, including seven real
  PostgreSQL cases and the embedded-catalog administration workflow.
- Final outbox suite: 11 passed, zero failed/skipped, comprising nine real PG
  cases plus both non-cooperative-notifier timeout cases. This includes DB
  rollback/commit visibility, multi-worker claim, stock/outbox atomicity, lease
  recovery/fencing and both held-recipient read paths. The two held-read tests
  failed on the reviewed implementation and pass after this fix.
- Full serial native regression: 2,737 passed, zero failed, 337 environment
  skips (3,074 total). Skips are not counted as PostgreSQL/Redis/browser passes.
- Independent Code Review follow-up closed all three findings with no new
  blocker; it also reran 32 synthetic-browser checks and TypeScript.

The artifacts are `review-fix-red/performance.trx`,
`review-fix-green/performance.trx`, `review-fix-outbox-final/performance.trx`,
`review-fix-full/performance-full.trx` and `backend-review-fix-manifest.json`
under the same backend-performance artifact directory. Both new GUID PG
clusters were verified stopped. The original pre-review manifest is retained;
the follow-up manifest records the seven-file fix delta within the 25-file
backend optimization package. No combined real browser/provider E2E or live
capacity measurement is inferred from these results.
