# Payments and Reports V2 — Local Implementation

Base: `origin/dev d8cddf6`; branch `feat/payments-reports-v2`.
Separate worktree under the backend checkout; previous catalog branch and the
untracked AlertRelay/Properties directory are unchanged and unread.

## Implemented Independent Slice

- Physical cash/POS receipt recording, separate from the existing Online gateway.
- Each confirmed component creates its own immutable Payment row. Received cash
  is separate from Amount; change is not revenue.
- Partial receipt is allowed against the current open, fully served bill. A
  planned/failed/pending POS component must not be submitted as received money.
- Existing bill/deposit calculation and the shared user-then-table transaction
  lock are reused. Payment does not close the table or change kitchen/stock state.
- The existing Online gateway currently runs in Simulation. Simulated paid money
  or a credited test deposit cannot be mixed with a physical receipt. Conversely,
  a physical partial receipt cannot be settled by a simulation checkout.
  Already-corrupt mixed funding fails closed, not with a fabricated paid balance.
  Pure existing Online/test flows remain separate.
- Actor/UUID receipt plus exact typed payload binding; lookup is read-only.
  Historical receipt balance is not a claim about the current bill.
- Current device/session version, selected role/restaurant headers, live
  assignment, ManagePayments permission and assigned waiter are checked.
  Manager may record in their own restaurant. Owner/admin/customer/kitchen gain
  no manual receipt access or write permission.
- Existing financial receipt queries include valid physical receipts and exclude
  excess banknotes. Manager still cannot access financial reports.
- New canonical sales/gross-profit, purchase, Ready-production and product-sales
  reports use full server-side totals/count/paging and existing financial scopes.
  Sales waiter and original payment recorder are distinct fields and filters.
- Local migration adds payment metadata, constraints, uniqueness and the immutable
  operation result table. Existing payment rows default to non-manual.
  Rollback refuses to discard any recorded manual history.

## Stable API

Existing bill remains unchanged:
`GET /api/v1/table-sessions/{id}/bill`.

New staff-only root:
`/api/v1/table-sessions/{id}/bill/manual-payments`.

- GET: ManualPaymentContext.
- POST: RecordManualPaymentRequest → ManualPaymentReceipt (200).
- GET `/requests/{requestId}`: same actor's historical receipt (200).

All money values in the new DTOs are invariant decimal **strings**. Input supports
the existing payment numeric(10,2) range without rounding. The existing bill
policy also caps TotalAmount at 99999999.99, so remaining balance cannot exceed
the same bound. Formats such as exponent, negative, comma and excess precision
are rejected. The frontend may normalize local comma input before sending.

Request fields are all presence-required:
requestId (nonempty UUID), billFingerprint, expectedRemainingAmount, cashAmount,
cardAmount, cashReceivedAmount (nullable), cashConfirmed, cardConfirmed.

Example: current bill100, actual cash30 received50 and POS70 failed:
cashAmount="30", cardAmount="0", cashReceivedAmount="50",
cashConfirmed=true, cardConfirmed=false. Receipt recorded30/change20/remaining70.
Later confirmed POS70 is a new explicit intent against a fresh context.

Absent cash requires null received cash and false cashConfirmed; absent card
requires false cardConfirmed. Both components may be recorded atomically only
after both are confirmed. There is no bank charge, terminal simulation or external
payment result verification here: this is a privileged staff accounting record.

Errors: ManualPaymentInvalid5189, Changed5190, RequestConflict5191,
RequestNotFound5192. 401/403 and transport errors are not success or proof of
non-application. Lookup404 alone does not initiate a new operation. Retain the
original UUID/body; reread the current context, preserve the draft, and require an
explicit user decision. Disable automatic auth-refresh POST replay.

## Open Business Decisions and Remaining Work

The human explicitly requested separate business clarification for:

1. Non-divisible refund pennies and cumulative distribution.
2. Refund allocation across cash/POS versus Online/deposit sources.
3. Method correction after a refund has started.
4. The snapshot moment for a new account's waiter percentage if the setting
   changes during service. The human also deferred this to the business chat.

No rounding policy or mixed-source refund adapter is invented. The existing
Online/deposit and order-refund paths are unchanged. New manual refund and
correction endpoints are not presented as implemented.

The full six-task package is **not complete**: manager method correction,
component-based manual refunds and the waiter fee ledger remain unimplemented.
Current settings are not applied retroactively to old accounts. No fee payment,
new percentage permission or pretend bank refund is created.

## Canonical Reports

Existing owner/platform dashboard report and export URLs are reused, with new
Kind values sales, purchases, production, product-sales. Manager is denied these
financial kinds; their existing operational products report is unchanged.
Platform requires a selected RestaurantId for the new kinds. Owner keeps the
existing live assignment boundary; this is not a blanket role grant.

Sales uses Served/Closed orders with actual ServedAt and positive net quantity.
Prices are original line snapshots. Ingredient cost is known only with a valid
historical snapshot and matching consumed quantity. Missing/ambiguous cost yields
null row profit/margin and omits aggregate profit/margin; it never becomes zero.
Zero-sales margin is not fabricated.

Purchases are positive Purchase movements only, in their recorded stock unit.
Unit price is derived from the recorded CostAmount/QuantityChange, not a current
purchase price or an invented original invoice unit. Initial stock, manual
increases, returns and corrections are excluded. Different units are not summed.

Production requires actual ReadyAt, not PreparingAt/stock consumption alone.
Without partial cancellation, stored quantity/cost can be read exactly.
Partial-cancellation history does not preserve an unambiguous Ready quantity/cost;
those cells and affected totals remain incomplete. Preparing orders and recorded
waste movements are separate metrics, not inferred production.

Product-sales ranks Top/Least10 by served quantity, with amounts separate and
positive quantities only. Main rows remain globally paged. ProductView=sales is
the default; ProductView=never-sold pages current non-deleted catalog items with
no served quantity across ALL history, not merely zero in the selected period.
ProductRanks contains the bounded top/least lists and full NeverSoldTotal.
The response echoes ProductView, and CSV marks the all-history view explicitly.

Sales/Payments accept nullable PaymentMethodId4001/4002/4003/4004,
SalesWaiterId and PaymentRecorderId. All predicates are AND. Method and recorder
must match the same qualifying receipt. A sale is selected as a whole matching
order; the filter does not apportion its revenue into cash shares. Other kinds
reject these irrelevant filters.

FilterOptions is server-sourced for Sales/Payments, across the eligible scope
rather than the current page: actual assigned/historical waiters, receipt
recorders and method IDs. Only names/IDs are exposed; deleted names are null.
The existing authorized dashboard overview supplies restaurant choices, with its
existing HasMoreRestaurants limit semantics. No ManageStaff endpoint is needed.

New kinds and Payments add quarter/year calendar ranges while existing
today/week/month/custom semantics and DayStartHour remain intact. Optional explicit
From/To must align to quarter/year boundaries. A year response for the four new
kinds supplies exactly12 Months with server aggregates and null incomplete costs.
Purchases do not sum quantities of different units. Annual computation uses
12 bounded monthly aggregate queries, not per-row queries. Production/global
performance and capacity are not claimed.

## Verification

Earlier focused runs:104/0/0,138/0/0,222/0/0,249/0/0. The broader
pre-final pass was397 pass/0 fail/1 skip; its optional dashboard-PG variable was
unset. These overlapping runs are not a unique summed test count. Final
authoritative rerun after the final Release build passed414/failed0/skipped0,
with both owned PG test connection variables configured. Release build passed
with0 warnings/errors. The first414-case run had one test-only localization
prefix-count failure (413 business/other checks passed); the corrected all99-key
runtime-copy assertion is included in the final414/0/0 result. Production copy
was already correct and was not weakened to satisfy the test.

Final TRX: `dem/tmp/backend-performance/payments-reports-final-verified/performance.trx`.
This suite mixes pure, mocked-dependency, MVC and actual PostgreSQL tests;
414 is not a claim that every test uses PG. The owned16927 cluster stopped
successfully in the runner's finally block. No test session is left running.

Combined compiled frontend to actual MVC/service/owned GUID PG, run
d83582c5cb8d423bb0ed257e6a2ac862:15 checks PASS. Cash30/received50→change20/
remaining70, then actual POS70 with deliberately dropped response→reload, same UUID
lookup, remaining0 and exactly2 writes. Owned database and PG16928 were stopped.
Shell/profile/login were synthetic; this is not production JWT/MFA, provider,
private storage, physical POS or full-system E2E proof.

Frontend final source is frozen at base
`0122e8347c7e044334505d43ebdeebee13a1c5ee`, with57 task paths.
Final compiled-app mocked-HTTP checks:120 manual-payment checks/18 screenshots
and94 report checks/18 screenshots. Exact-money/API/storage/report contracts103,
auth37 and walk-in380 checks passed, along with existing waiter and11 legacy
report/CSV regressions. TypeScript/Vite passed;3801 locale keys were verified.
These overlapping suites are not added into a unique full-repository count.

The99-key/297-value UI handoff is synchronized exactly. Two shared keys are
`ui.dashboard.period.quarter` and `ui.dashboard.period.year`; the other97 use
`ui.paymentsReports`. The localization regression reads all99 resource keys and
compares their actual bootstrap AZ/EN/RU values, including placeholder validity.

Sales waiter uses the stored order waiter, including the existing customer-order
approval assignment. It is not replaced by the payment recorder or a later
session assignment. No new staff identity or historical fee reconstruction is
introduced.

No commit, push, merge, deployment, live database migration, bank action, seed,
email or push provider call is authorized or performed by this task.
