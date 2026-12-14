# Public Catalog Filters (#143)

## Contract

`GET /api/v1/public/restaurants` retains `Search`, `PageNumber`, `PageSize`, and `ReservationDate` and adds:

- `OpenNow` (boolean, default false): current instant in each restaurant's timezone, using the existing working-hours calculator, including yesterday's overnight interval. It is independent of the deposit date and does not promise reservation acceptance or a free table. Missing hours do not match. Existing timezone converter defaults/UTC fallback remain unchanged.
- `DepositFreeOnly` (boolean, default false): effective deposit equals zero.
- `MaxDepositAmount` (nullable decimal): inclusive maximum, no predefined business ceiling. Empty/omitted is unlimited; zero is valid. Canonical query input uses a decimal point, not a grouping separator; UI normalizes Azerbaijani decimal commas. Malformed, negative, overflowing and repeated amounts return HTTP 400. Service validation uses `CatalogDepositAmountInvalid` (5161); MVC binding failures use the standard validation-problem response.
- `RestaurantGroupId` (nullable positive integer): exact existing brand/group, not cuisine. Nonpositive IDs are HTTP 400; unavailable positive IDs produce zero matches and are not silently replaced with all groups.

All criteria, including search, combine with AND. Global filtering and total calculation precede pagination. Stable ordering remains name, with ID as the tie-breaker. Excessive page offsets cannot overflow into page one. Pagination normalizes through the existing helper.

Each list item adds `depositDate` (`YYYY-MM-DD`). `depositAmount` is populated from the same effective date even when no deposit filter is enabled. Explicit `ReservationDate` is used unchanged for every restaurant. If omitted, the request's single clock instant determines each restaurant's own local calendar date. No rule for that date means zero, following the existing deposit service. This is not a menu price, average bill or per-person budget.

`GET /api/v1/public/restaurants/groups` returns an unpaged array `[{ "id": 1, "name": "Canonical brand" }]`. Options come from the entire active, non-deleted, active-contract public catalog, independently of search/date/filter/page. Groups with no eligible restaurant are excluded; ungrouped restaurants remain in the unfiltered catalog. No synthetic fallback exists.

Both endpoints are anonymous, read-only and use the existing public-read rate limit. Cancellation propagates through mediator, database reads and batched deposit lookup. No schema/entity/migration changes, data backfill, new permission or production mutation.

## Implementation

`RestaurantManager.Catalog.cs` owns the catalog query. SQL applies public eligibility, search and brand predicates first. Ordinary searches retain SQL count/pagination. Filters requiring timezone evaluation read only projected IDs, timezone and, when needed, working hours across candidate restaurants; deposit rules are batched by effective date rather than fetched per restaurant. Mapping and image URL work run only for the resulting page. The existing public repository and search/working-hours/deposit policies remain authoritative.

The public brand query applies DISTINCT/order in SQL before DTO construction. Its relational translation is covered by a real isolated PostgreSQL test, not inferred from the InMemory provider.

## Verification Boundary

Focused tests cover AND/global pagination, inclusive/zero/empty maximum, HTTP model binding, public routes, public eligibility/soft deletion, canonical brands, unknown groups, date/no-rule-zero, restaurant-local today and overnight/open-close boundaries. Tests use synthetic data only. The PostgreSQL fixture accepts only a dedicated loopback cluster on a non-default port, creates a GUID-named database and drops only that database.

Frontend desktop/mobile, AZ/EN/RU, accessibility and stale-response checks belong to the frontend chat. Mock browser checks and these service/HTTP tests are not production or combined browser-to-real-DB E2E proof. No live rollout or changes to payment, stock, reservation preselection, arrival consent or order conversion are part of this task.

## Local Results (2026-12-14)

- Final focused build/test: 52 passed, 0 failed, 0 skipped. Includes actual MVC binding, real isolated PostgreSQL, AZ/EN/RU catalog/placeholder parity, route contracts and cancellation-message rechecks. The last soft-deleted-brand guard is covered here by both InMemory and PostgreSQL.
- Wide sequential regression before that last narrow guard: 2539 passed, 0 failed, 302 skipped (external integration environments not supplied). The earlier parallel run had one existing cancellation-message matcher failure in English; it passed independently in all three languages and in the sequential run. No unrelated matcher change was made; parallel stability remains a test-suite risk.
- The frontend handoff's 37 UI keys matched backend resources exactly in all three languages. Existing messages were not replaced.
- `git diff --check` passed. Index remained empty, no commit/push/merge/deploy. The existing local AlertRelay Properties directory was preserved.
- The temporary PostgreSQL fixture databases were absent after the tests; the dedicated `127.0.0.1:16843` test cluster was stopped. Production configuration, databases and APIs were not used.

Artifacts are outside the repository at `C:/Users/mirvaleh.ibrahimli/Documents/Codex/2026-07-20/dem/catalog143-regression-results/` (`catalog143-focused-final.trx`, `catalog143-regression-serial.trx`, earlier diagnostic runs).

## Independent Code Review — 2026-12-14 (Asia/Baku)

Two scoped findings were reproduced and fixed. P2: MVC decimal.TryParse silently rounded values beyond .NET decimal precision (three requests returned200 instead of400). The binder now compares the normalized original value with its exact decimal representation and rejects rounding; representable values, zero, inclusive bounds and insignificant trailing zeros remain valid. No two-decimal business ceiling was introduced. P3: deleting an applied chip with Enter discarded keyboard focus; chip removal and Clear now return focus to the visible search field. The focus test was red before the fix and passes after it.

Public restaurant DTOs, queries/handlers, projection/deposit helper types and the fixture clock now occupy separate named files. Namespace, CLR/JSON contracts, handler behavior and business policy are preserved. Two aggregate files are replaced by their individual type files; the final manifest marks these deletions explicitly. Frontend maximum serialization removes duplicate normalization and an unnecessary non-null assertion. Only this catalog package was refactored; no schema/entity/migration, new sort, finance transaction, reservation/preselection or stock policy was added.

Final independent verification:

- Release solution build:0warnings/0errors.
- Final complete SERIAL native suite:2546passed/0failed/302skipped,2848total. Optional external database/Redis environments were deliberately not supplied; skip outcomes were counted from TRX results rather than trusting its notExecuted counter. This does not prove default parallel CI stability.
- Real isolated PostgreSQL + MVC/route/cancellation focus:58passed/0failed/0skipped. Separate HTTP precision suite:21passed/0failed/0skipped, including three previously red lossy cases plus exact minimum/maximum/trailing-zero checks. Suites overlap and their counts are not additive.
- Only the explicitly authorized stopped PG16 GUID cluster at127.0.0.1:16843 was temporarily restarted. Fixtures used their own GUID databases; the cluster was stopped in finally and no cluster directory was deleted. No production/user database was used.
- Frontend final TypeScript/Vite build and TypeScript lint passed, with existing SignalR PURE/chunk warnings. Contracts/auth:2868 assertions (196 new catalog checks,2635 related checks,37 auth races). I18n3170 keys per language,111 exact frontend/handoff/backend UI values.
- Actual built-app browser with intercepted synthetic API:247checks/19screenshots. Coverage includes AND/global total/paging, local-today/explicit-date contract, zero/comma/blank/invalid maximum, metadata retry/unavailable group, late/A-B-A/locale responses, public401 isolation, keyboard/chip focus, responsive/dark/long text and missing images. Desktop AZ and mobile RU screenshots were opened for visual inspection.

The implementation handoff reported an earlier default-parallel cancellation-message matcher failure in English; it passed separately/serial and the matcher was not changed. That history remains a parallel stability risk, not a newly green CI claim. The final serial suite includes the last soft-deleted-group guard and all review changes.

Frontend browser HTTP is mocked; no combined frontend-to-real-backend/DB E2E, production auth, physical screen-reader/device, deployment or real bank proof is claimed. Catalog reads capture one service clock instant for opening/local date but do not promise a full database snapshot across separate reads. Server filter/total/pagination authority and existing timezone/deposit/public eligibility policies remain.

Both feature branches remain uncommitted, indexes empty. Main Desktop frontend, old D worktree's three local button changes and unrelated backend files remain untouched; AlertRelay/Properties contents were not read, changed or staged. Exact status/path/SHA256, deletion markers, test/log/asset hashes and remaining limits are in Code Review outputs/catalog143-review-manifest.json; full report outputs/catalog143-review.md. Separate post-review human commit/push approval is pending. No stage, commit, push, merge, deploy or live mutation was performed.
