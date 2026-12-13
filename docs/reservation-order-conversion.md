# Reservation Preselection To Order (Stage C)

## Boundary

C materializes the owning customer's exact accepted B terms into one ordinary Waiter-source Created order, on the seated reservation's matching open table session, by its actual assigned waiter. It does not send, reserve/consume stock, notify the kitchen, prepare products, charge/refund money or alter deposits. Creation and the existing kitchen-send operation remain separate.

This is not D activation. New preselection creation and #84 Ready/canEnable/canCreateSelection remain closed. There is no production seed or bypass flag. The legacy B `canConvertToOrder:false` field is not C authority; new C context supplies `canConvert`. D must test the full flow from initial reservation+selection through arrival, seating, quote, consent, conversion, kitchen/stock and settlement in a separate test environment before activation. Do not ask the user to open a saved-selection record they do not have.

## V1 Routes

Existing API envelopes and `/api/v1` prefix apply. All C responses are no-store.

- Assigned waiter: `GET` and `POST /restaurants/{restaurantId}/service/reservations/{reservationId}/order-conversion`.
- Assigned waiter: `GET /restaurants/{restaurantId}/service/reservations/{reservationId}/order-conversion/requests/{requestId:guid}`.
- Own customer: `GET /reservations/{reservationId}/order-conversion`.
- Actual selected manager/owner: `GET /restaurants/{restaurantId}/reservations/{reservationId}/order-conversion`.

Waiter access uses B's live account/device/session/profile/restaurant assignment checks and the existing ManageOrders permission, in addition to its existing RecordReservationArrival requirement. Customer and manager/owner checks reuse the corresponding B access boundaries. There is no customer/manager/owner/kitchen C write route, permission or source/status addition. Selecting a staff profile is not customer consent.

Strict POST JSON, all required:

```json
{
  "requestId": "00000000-0000-0000-0000-000000000001",
  "expectedTableSessionId": 77,
  "expectedSelectionRevision": 2,
  "offerId": 1,
  "expectedOfferRevision": 1,
  "consentId": 1
}
```

No client price, product, quantity, actor or note is accepted. Positive IDs/revisions and a nonempty UUID are required. Normal order creation/storage limits still apply to accepted lines; no new business quantity or time limit was invented. Nonempty free products can create a zero-total order.

## Response And Recovery

Context:

```text
reservationId, restaurantId, tableSessionId:int|null,
canConvert, unavailableReasonCode:string|null,
candidateConsent:B.Consent|null, conversion:Conversion|null, canSendToKitchen
```

Candidate consent is the existing immutable B Consent DTO. Its actor is the CUSTOMER, not the converting waiter. Read-only audiences always have `canConvert:false` and `canSendToKitchen:false`. Before arrival/seating or without a matching open session, no conversion candidate is actionable. Only the C capability is authoritative for creation, not UI/profile guesses or B's legacy field.

Conversion:

```text
id, reservationId, requestId:ORIGINAL_UUID, createdAt:UTC,
actorUserId:CREATING_WAITER, tableSessionId,
accepted:IMMUTABLE_B_CONSENT, order:CURRENT_SessionOrderResponse
```

`accepted` is the historical customer-approved snapshot. `order` has current cancellation quantities, current subtotal, lifecycle and send status. A fully cancelled order's original accepted total is NOT its current payable balance. C order responses do not grant Cancel/Serve/RequestCancellation/ForwardCancellation capabilities. Authorized existing order pages retain their own permissions.

POST and request lookup return `{requestId:REQUESTED_UUID,isReplay,context}`. First creation has `isReplay:false`. Same original UUID/body replays the existing result; the same original UUID with changed baselines is a conflict. A DIFFERENT UUID also returns the reservation's canonical existing result with `isReplay:true`, without repricing, changing accepted terms or creating another order. Its `conversion.requestId` remains the ORIGINAL UUID, and its historical consent/session may differ from a new attempted baseline. This is restoration, not conversion of a new consent.

UUID lookup is only successful for the original applied request. A replay alias is not recorded as another creation request; lookup for such an alias can be 404. After unknown transport outcomes, reconcile BOTH the original UUID lookup and the reservation-level context GET. A 404 alone is not proof of success or permission to create another operation. Explicit retry uses the original body/UUID. If context already contains the conversion, restore that canonical result; never fabricate an order ID, new UUID, success, financial payment or stock result.

GET does not create anything. Applied historical result is distinct from current creation eligibility. Once a binding exists, recovery does not rerun first-creation price, consent, arrival, open-session or active-contract eligibility. It still rechecks live authorization and historical reservation/customer/restaurant/session/table ownership; an assigned waiter must still own the binding's table-session assignment. Closed sessions can preserve authorized history. Unavailable/deleted order data returns a controlled error, not an unlocked conversion gate.

## Consistency

One new immutable ledger table: `ops.reservation_order_conversions`, with restrictive FKs to reservation, order, consent, table session and actor. Unique reservation, order and consent indexes enforce a single lifetime binding. The reservation-level uniqueness is independent of request UUID. Cancellation, closure, price changes and new B proposals do not remove it. The bool and ordinary SaveChanges history guards also reject modifying/deleting this binding.

First creation uses the existing customer/account-compatible lock ordering: waiter user row, restaurant schedule, table, then catalog items/current categories in a single item-then-category SHARE-lock operation. Ownership/role/device and session eligibility are rechecked after waiting. Under catalog locks, current B terms/consent and exact A/B/session baselines are checked again. Noncurrent, empty, unavailable, wrong-session or conflicting proposals cannot create partial orders. Accepted names, unit prices, quantities and notes are copied from B, not repriced by ordinary CreateForWaiter helpers.

Order, lines, binding and the existing OrderCreated audit action share one ReadCommitted database transaction. The audit contains relation IDs/counts, not product notes or secret data. Unique indexes provide an additional database integrity boundary. Historical replay creates no second audit or order. Creation does not call SendAsync, ReserveAsync or ConsumeAsync.

## Separate Existing Kitchen Send

`POST /restaurants/{restaurantId}/table-sessions/{tableSessionId}/orders/{orderId}/send-to-kitchen` remains the existing operation, without a new UUID/body. It keeps own open session, active contract, order/lifecycle and permission safeguards. `canSendToKitchen` is a hint for the assigned waiter with an unsent Created nonempty order; it is not a stock guarantee or a replacement for the endpoint's guards.

The existing stock reservation and SentToKitchenAt are atomic. One missing ingredient rejects the entire send, leaving the created order unchanged and unsent, without partial stock reservations. Once stock is restored, retry the SAME order ID. Already-sent replay does not reserve, notify or audit again. Physical consumption remains at the existing Preparing transition, not creation or send.

## Errors

- 5155 ConversionRequestInvalid (400): invalid/extra/missing intent fields.
- 5156 ConversionUnavailable (409): lifecycle/session or ordinary order limits prevent conversion.
- 5157 ConversionConsentChanged (409): exact session/A/B consent baseline is not currently eligible.
- 5158 ConversionRequestConflict (409): original UUID reused with different baselines.
- 5159 ConversionRequestNotFound (404): no result for this canonical request UUID.
- 5160 ConversionResultUnavailable (409): saved order/result is not available; do not recreate it.

Context-only `ConversionAlreadyExists` means restore the existing result. Existing SessionInvalid/AccessDenied/ReservationNotFound and separate kitchen/stock errors remain. All six new errors are centralized in AZ/EN/RU.

## Tests And Remaining D Work

Synthetic C business/HTTP tests verify accepted snapshots, no side effects, actual roles, stale terms/session after lock waits, UUID conflict/recovery, cancellation/closed-session replay, missing/deleted results, free products, strict JSON and immutable bindings. The isolated PostgreSQL batch covers A/B/#84 and eight real C tests: same/different UUID concurrency, audit rollback, catalog-price waiting, session closure, cancelled-result recovery, additive migration roundtrip and the separate shortage/retry/reserve/Preparing-consume sequence.

The migration only creates the C binding table/indexes/FKs. Existing A/B migration roundtrip tests first roll back their new dependent C table. No existing production schema/data is rewritten. Model snapshot change is 98 additive lines with existing mixed line endings preserved.

Frontend mocked-browser tests and backend real-database tests are separate evidence, not a combined browser-to-backend E2E or production readiness claim. D must validate the full initial creation path, all tenant/role boundaries, duplicate/recovery/rollback behavior and settlement before opening #84. No live order/payment/stock mutation, seed, activation, commit/push, merge or deploy is part of this task.

## Local Verification (2026-12-13)

- Branch `feat/reservation-order-conversion`, base/HEAD `6ea42800bfa4bb265b96f469c06c6e022c5d513c` (updated dev containing reviewed A/B and runtime security work). Protected local AlertRelay/Properties contents were not read, changed or staged. Index stays empty; no task commit/push.
- Source-built focus: 201 passed, 0 failed/skipped. This includes all 32 new C business/HTTP/localization cases plus A/B, ordinary waiter creation and route regressions.
- Isolated PostgreSQL 16: 33 passed, 0 failed/skipped, twice on the final C business implementation (8 C and 25 A/B/#84). New GUID-named loopback clusters on port15498 were stopped and removed. No configured application database was used. Helper/results are outside the repo under Documents/Codex/2026-12-11/reservation-order-conversion.
- Release build: 0 warnings/errors. Offline EF model check: no pending changes, with the existing EF CLI10.0.10/runtime10.0.15 patch-version warning. No database migration was applied outside the disposable test databases.
- Default parallel full suite: 2473 passed, 2 failed, 290 skipped (2765 total). This run is NOT entirely green. Optional PostgreSQL/Redis variables were unset; PostgreSQL evidence above is a separate explicitly isolated run.
- The two failures are unchanged KitchenOrderProgressTests.FullProgressRecordsActorsTimesAuditAndNotifiesResponsibleWaiterForEachStage (notification source matcher returned null) and TranslationSourceMatcherTests.RegexTimeoutReturnsNoTranslationWithoutBreakingLaterRequests (restored regex match returned null). Both passed separately without any code/test change. Their production matcher has a bounded regex timeout and intentionally returns null on timeout; the full-run failures remain recorded rather than hidden by isolated success.
- Complete sequential diagnostic rerun: 2475 passed, 0 failed, 290 skipped (2765 total). Both default-run failures passed without source/test changes. No test was excluded and repository/CI parallel settings were not changed. This establishes a green sequential run, not a guarantee that the timing-sensitive default parallel run is stable. The CLI switch is documented by [xUnit RunSettings](https://xunit.net/docs/config-runsettings). The last D-only copy synchronization is also covered by source-built focus and exact handoff parity.
- Frontend reports 276 C contract assertions and 299 mocked-browser assertions/32 screenshots, plus existing-flow regressions. Its source is handled in the separate frontend chat/worktree, not this backend checkout.
- Localization source parity: 57 new UI keys and 2 existing #84 D-only copy keys match the frontend handoffs exactly in AZ/EN/RU. Readiness behavior and blocker code are unchanged. Physical screen-reader/device QA and a combined real browser/backend full-flow E2E are not claimed.

## Code Review checkpoint (2026-12-13)

- C only was independently reviewed on the existing frozen feature branches. D activation/new creation/full-flow E2E is not part of this package. API routes, ID-only write body, accepted terms, role/tenant boundaries and existing send/stock behavior are retained.
- Fixed the frontend historical-context parser: conversion and context table-session IDs must match even when kitchen send is disabled. The new regression failed before the fix and passes afterward. Malformed replies cannot install an order result under a different/null context session.
- Scoped refactor: the C immutable ledger guard is separate from B offer history, with all four SaveChanges overloads protected. Eight tests cover modification/deletion across sync/async and bool/default overloads; these passed before and after refactoring. Existing B guard source is unchanged from the base. Frontend auth entry, presentation panel and panel props have separate files; existing RoleIds/orderStatusId constants and readable ownership/binding/create/send guards are reused.
- Source-built Release focus: 232 passed, 0 failed/skipped, including 40 C business/HTTP/localization/history cases. Fresh UTF-8 GUID PostgreSQL cluster on loopback/nondefault port: 33 passed, 0 failed/skipped (8 C + 25 A/B/#84). It was stopped and removed; no configured application database was used.
- Final complete serial backend run: 2483 passed, 0 failed, 290 skipped, 2773 total. No test exclusion or repository/CI parallelism change was made. Optional PG/Redis variables were unset for this full run; the 33 real PG tests above are separate evidence. The earlier implementation default-parallel run (2473 passed/2 failed/290 skipped) remains recorded; its unchanged KitchenOrderProgress notification-source and TranslationSourceMatcher follow-up timing failures are not hidden or declared fixed by this serial success.
- Final C frontend: 285 contract assertions, 304 mocked-browser checks and 32 screenshots passed after the last runtime refactor. A/B/#84 contracts: 274/335/211; browsers: 246/349/283; arrival-cutoff/closing-window and realtime browser smokes passed. Refund494/workspace393/stock108/item-cancel127/auth37 regressions passed. A first realtime attempt lacked PLAYWRIGHT_MODULE and did not start; rerunning with the installed bundled module passed without source/dependency changes.
- Release solution build: 0 warnings/errors. The offline pending-model guard passed in the full suite; model snapshot remains only98 additive lines. Frontend TypeScript/Vite build passed with the existing SignalR PURE and large-bundle warnings. i18n3056 keys/3 languages passed;57 C keys plus2 existing copy keys have177 exact backend/frontend/handoff values. Mobile/desktop, keyboard and cancelled/current-total screenshots were checked; physical screen-reader/device QA was not performed.
- Frontend HTTP/WS fixtures, service PostgreSQL tests and in-process HTTP tests are independent checks, not real combined browser/backend full-flow E2E. #84 Ready/canEnable/canCreateSelection remains false; no live seed, API/DB/order/stock/payment operation, migration, commit/push, merge or deploy was performed. Final reviewed file/hash manifest is maintained in the Code Review workspace pending separate human commit/push approval.
