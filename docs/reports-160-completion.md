# Reports #160: Local Completion Slice

Base: `61a59fdd2386481a74c6f3daf1401c1b20a100df` (`origin/dev`).
Branch: `feat/reports-160-completion`; isolated backend worktree.
The already deployed V2 reports and manual/Online separation are preserved.
The primary Desktop checkout, protected AlertRelay/Properties, its local API,
existing Docker data and other worktrees were not edited or restarted.

## Periods and Stored Reporting Day

All18 report kinds accept the existing daily, rolling-week, rolling-month,
custom period semantics plus calendar quarter/year. Overview endpoints are not
silently extended. Existing timezone, day-start range0..12, explicit date
validation and half-open UTC boundaries remain in the shared period policy.

Restaurant `ReportDayStartHour` persists with default0 and `ReportDayVersion`
with default1. Private admin detail/list and authorized dashboard restaurant
options append those fields. JSON versions are decimal strings, not lossy JS
numbers. Public restaurant DTOs are not expanded with financial settings.

The existing whole-restaurant update endpoint and its existing
EditRestaurantInfo/live-profile/tenant authorization own the write; ViewReports
does not confer a new setting-write right. Both new update fields omitted means
preserve. Changing the setting requires `reportDayStartHour` and
`expectedReportDayVersion` together. Existing restaurant schedule lock serializes
writes; stale version returns409 `ReportDayChanged`. A real change increments
the version, and the restaurant audit includes hour/version. A same-value write
does not increment it. The new EF concurrency token also rejects stale writes.

This endpoint has no new UUID/idempotency contract. An unknown whole-form save
must be reconciled by reading the current setting; matching content alone is
not proof the original operation succeeded. No automatic write replay is added.

`DashboardReportRequest.DayStartHour` is now nullable. When omitted for a
selected restaurant, it resolves to the persisted hour. Explicit0..12 remains a
backward-compatible override. All-restaurants scope retains the existing
explicit global context, default0/Asia-Baku, rather than silently selecting one
restaurant's hour. Response.DayStartHour is always the actual effective value.

Migration `20261223153011_AddRestaurantReportDay` is a local file only. It adds
the two columns and range/version constraint. Down refuses to discard any
changed setting. The snapshot diff is15 additive lines; existing BOM and mixed
line endings are preserved. No production or existing local DB migration ran.

## Canonical Read Reports

Existing report/export endpoints add three financial kinds:

- `account-sales` (16): account revenue, historical cost, gross profit/margin.
  Sessions group multiple orders into one account. Sessionless legacy orders
  retain their order ID, not an invented session.
- `product-profit` (17): product revenue, historical cost, profit/margin and
  distinct account/order counts.
- `waiter-sales` (18): original sales waiter, distinct accounts/orders, served
  quantities and sales. FeeAmount remains null without a historical fee ledger.

These are authorized Owner/platform reads. Manager does not gain financial
report access; platform keeps its required selected restaurant context. All
counts, totals and paging are calculated server-side before paging. New kinds
also return12 annual sales/quantity buckets. CSV uses the same filtered rows
and existing explicit export limit/formula protection.

Sales and summaries share one canonical served-line query. Preparing/Ready
alone is not sales. Missing, negative or quantity-inconsistent historical cost
sets the affected group cost/profit/margin to null and suppresses incomplete
global profit metrics. Zero revenue does not produce a fabricated margin.
Current recipes, purchase prices or employee percentages are never substituted.

Sales retains its first10 existing cells, appending sessionId, salesWaiter,
paymentMethodIds and paymentRecorderIds. Account summaries append the last two.
Method/recorder values are ascending distinct actual IDs joined with semicolons,
or empty when no qualifying receipt exists. A separate page-scoped projection
avoids multiplying sales via a payment join. Method association does not allocate
the sales amount into cash/card revenue. The original payment recorder is not
substituted for the sales waiter. Names use first name only, with deleted names
omitted; no customer identity/provider references/contacts are exposed.

## Drilldown Contract

Only `sales`, `account-sales`, `product-profit`, `waiter-sales` accept optional
positive TableSessionId, OrderId, ItemId and DataRestaurantId. Existing method,
sales-waiter and recorder filters also work on these financial sales kinds.
All filters combine with AND inside the original authorized scope.

Drilldown reuses the existing report endpoint, not an unguarded order detail.
Use explicit typed cells, never parse an opaque row ID. Keep parent RestaurantId,
period and effective hour unchanged. Use DataRestaurantId to narrow a row's
restaurant without changing the parent's timezone. This keeps all-restaurants
to detail navigation on the same actual UTC interval, including different zones.
Unknown/foreign IDs return an empty authorized intersection, never extra access.

## Verification and Remaining Boundaries

Initial Release builds passed with0 warnings/errors. The first84-case run had
two test-only failures: an old report-kind expectation and a synthetic actor
with the wrong global role. Corrected tests passed121/0/0. This was before the
last DataRestaurantId, actual migration and expanded permission/copy tests;
the final exact-source run passed196/0/0, never inferred from121.
TRX: `dem/tmp/backend-performance/reports-160-final/performance.trx`.
The final Release build had0 warnings/errors; default `git diff --check` passed.
The owned GUID test cluster stopped successfully in its finally block.
The196 cases mix pure/mocked services and real PostgreSQL; they are not all
PostgreSQL cases. New ReportCompletion coverage includes18 pure/service cases
and4 actual PostgreSQL cases, with relevant pre-existing regressions retained.

New tests cover all18 kinds/quarter/year, omitted vs explicit hours, version
omission/conflict, lossless JSON, actual permission handler and foreign-tenant
whole-form denial. Owned GUID PostgreSQL tests cover account/product/waiter
queries, distinct accounts, incomplete costs, global pagination, actual payment
labels, data-scope intersection, persistence/concurrency, generated migration
Up/Down/defaults/retained data and custom-setting rollback refusal. Model drift
is checked against the generated snapshot. These are local synthetic tests,
not production JWT, physical bank/POS, phone or full-system E2E proof.

Frontend coordination uses the same real contract in its existing chat.
The21-key/63-value AZ/EN/RU handoff is synchronized in
`reports-160-ui.server.json`, including runtime bootstrap equality tests.

Still blocked by explicit business decisions: historical waiter-fee snapshot
moment, allocation across multiple sales waiters on one account, mixed
Online/deposit/manual refund sources and method correction after refund begins.
Cumulative penny allocation has since been approved separately; that does not
authorize rewriting the full refund module in this report-only slice.
No retroactive current-rate fee calculation or fake zero is implemented.

Latest confirmed business addendum:
`ecafe-statistic-and-business/outputs/ecafe-160-service-commission-confirmed.md`.
A refund for real service does not reduce the waiter's commission, even when
completed in a later period. Only correcting an erroneous/duplicate sale can
change its commission base, retaining the original record and audit. This
supersedes the earlier V2 refund-to-negative-commission rule. No such ledger or
refund-triggered fee adjustment is implemented in this read-only slice; feeAmount
stays null. Snapshot timing, multi-waiter allocation and correction-period rules
are not inferred from this narrower confirmation.

No staging, commit, push, merge, deployment, Trello mutation, real money action,
email/push provider call or original-data write was performed.
