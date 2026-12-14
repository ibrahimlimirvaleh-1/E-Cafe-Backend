# Reservation Arrival Offer And Consent (Stage B)

## Scope

Stage B reads the latest immutable A selection only after factual `ArrivedAt` was recorded through the existing reservation workflow. It persists a separate current-price/availability offer and the customer's explicit consent. It does not edit A, create an Order/kitchen task, reserve/consume stock, charge/refund products, or change reservation deposits, cancellation, no-show and settlement rules.

Stage C (one-time conversion into an ordinary Order) remains a separate waiter action. Stage D completes initial selection integration and local full-flow verification; the restaurant setting still defaults off and only its actual manager may enable it. B itself does not toggle that setting or introduce a bypass. See [D evidence and rollout](reservation-preselection-completion.md).

## API

All routes have `/api/v1` prefix and existing response envelopes. GET responses are no-store and never create an offer. Actual live roles, device session, selected profile/restaurant, ownership and lifecycle are checked in the service as well as the controller.

Customer (global customer role 5, own reservation; a different selected staff role is rejected):

- `GET /reservations/{id}/arrival-offer`
- `POST /reservations/{id}/arrival-offer/quotes`
- `POST /reservations/{id}/arrival-offer/consents`
- `GET /reservations/{id}/arrival-offer/quotes/requests/{requestId:guid}`
- `GET /reservations/{id}/arrival-offer/consents/requests/{requestId:guid}`
- `GET /reservations/{id}/arrival-offer/consents/history?pageIndex=1&pageSize=20` (maximum 100).

Actual selected Manager/Owner (3/2) with `ManageReservations`, own restaurant and live assignment/session:

- `GET /restaurants/{rid}/reservations/{id}/arrival-offer`
- `GET /restaurants/{rid}/reservations/{id}/arrival-offer/consents/history`

Actual selected Waiter (4) with `RecordReservationArrival`, own assigned OPEN reserved table session matching reservation/customer/table/restaurant:

- `GET /restaurants/{rid}/service/reservations/{id}/arrival-offer`

There is no staff consent/quote POST and no waiter history endpoint. A endpoints/permissions are unchanged. No staff member can consent for the customer. No verbal, OTP or alternate-account bypass is implemented. B DTOs contain no deposit/finance grant for the waiter; authorized parent reservation detail remains separate.

Quote body (strict JSON, all fields required):

```json
{"requestId":"00000000-0000-0000-0000-000000000001","expectedSelectionRevision":1,"expectedOfferRevision":0,"excludedItemIds":[]}
```

The first offer uses revision 0 as baseline. Subsequent requests must use the latest revision. IDs must belong to A, be unique and positive. Exclusions are cumulative: recheck preserves explicit customer removals. No product addition, quantity increase/replacement, note/price editing or A overwrite is accepted.

Consent body (strict JSON, all fields required):

```json
{"requestId":"00000000-0000-0000-0000-000000000002","offerId":1,"expectedOfferRevision":1,"accepted":true}
```

Unchanged, reduced and zero prices still require explicit consent to a nonempty included offer. Empty/all-excluded offers cannot be accepted and do not cancel the reservation. There is no new time timeout, maximum price-increase policy or business quantity limit in B.

## Responses And Recovery

Context contains `reservationId`, `restaurantId`, `selectionRevision`, `arrivalConfirmed`, `available`, `canRequestQuote`, `canConsent`, `canConvertToOrder:false`, `unavailableReasonCode`, `offer`, `consent`, `consentCurrent`. Revision 0 represents no canonical A selection. Before arrival, offer/consent are hidden; history/request lookup also require arrival. Terminal arrived records preserve historical offers/consents but cannot accept anything new.

`available` describes base lifecycle eligibility. It can be true with stale/empty offer, allowing an explicit recheck while `canConsent` is false. A seated reservation requires its matching open table session; existing service-interval, contract, table and reservation lifecycle checks remain authoritative.

Offer: `id`, `revision`, `selectionRevision`, `createdAt` (UTC), `termsCurrent`, `items`, `total`, `initialIncludedTotal`, `priceDifference`.

Each item preserves A `itemId`, initial `name`, `quantity`, `note`, `initialUnitPrice`; it adds `currentName`, `currentUnitPrice`, `availability` (`available`, `unavailable`, `notOnSale`), `excludedByCustomer`, `included`, `lineAmount`. Excluded/unavailable lines remain visible with `lineAmount:null` and do not contribute to totals or accepted lines. `notOnSale` has null current name/price. Current names/prices are server catalog values, not a guarantee that a customer note will be fulfilled.

`initialIncludedTotal` is the A-price total of the SAME currently included lines. `priceDifference = total - initialIncludedTotal`; removed products are not misrepresented as a price discount. Monetary amounts have 2 decimal places. Catalog availability is not a stock reservation or a guarantee of physical availability.

Consent: `id`, `requestId`, `offerId`, `offerRevision`, `selectionRevision`, `acceptedAt` (UTC), `actorUserId`, `total`, immutable included `items` (`itemId`, accepted current `name`, `quantity`, `note`, `unitPrice`, `lineAmount`). History returns standard pagination with `{consent,isCurrent}` rows. Old consents are not overwritten.

Quote receipt: `{requestId,appliedOfferId,appliedOfferRevision,context}`. Consent receipt: `{requestId,consent,context}`. Applied history is distinct from CURRENT context/validity. Replaying the same UUID/body returns the same applied result, not a new revision. A same UUID with different body is a conflict. Another UUID for an already accepted offer is not reported as a new success.

After unknown transport/timeout, use the SAME operation's request lookup. A 404 is not success; do not create a new UUID or silently consent again. Reconcile any retry against the original body and current principal/profile/restaurant. New quotes invalidate the prior current consent, even when prices match; old receipts remain immutable.

## Consistency And Storage

Three additive tables: `ops.reservation_product_offers`, `ops.reservation_product_offer_lines`, `ops.reservation_product_consents`. Offer references the exact A revision; consent references its immutable offer, avoiding a duplicate consent-line snapshot table. Unique constraints cover reservation/revision, reservation/operation UUID and one consent per offer. Restrictive FKs, quantity/price/status checks and EF immutable-history guards preserve the ledger.

Mutations use ReadCommitted transactions and the existing lock order: customer user row, restaurant schedule, table. Live principal/ownership/lifecycle are rechecked after waits. Item then current-category SHARE locks stabilize current terms until transaction commit; concurrent menu writes must finish first or wait. Price/availability/names/counts/exclusions/A revision and catalog change markers form the server fingerprint. Save checks this again, so a previously shown stale quote cannot be accepted. Price changes and reversal (ABA) do not revive an older consent. The fingerprint conservatively invalidates consent after audited catalog changes, even some edits unrelated to price.

The additive `ReservationProductOffers` migration only creates these tables/indexes/FKs. No production migration has been run. Local PostgreSQL tests use disposable GUID databases in a separate loopback cluster, not the configured application database.

## Errors

- 5147 `ProductOfferRequestInvalid` (400): malformed intent/exclusions/acceptance.
- 5148 `ProductOfferArrivalRequired` (409): no factual arrival.
- 5149 `ProductOfferUnavailable` (409): lifecycle/contract/service interval unavailable.
- 5150 `ProductOfferChanged` (409): stale A/offer/current terms; re-review explicitly.
- 5151 `ProductOfferRequestConflict` (409): UUID belongs to a different intent; stop automatic recovery.
- 5152 `ProductOfferRequestNotFound` (404): no persisted result for this UUID.
- 5153 `ProductOfferEmpty` (409): no included products to accept.
- 5154 `ProductOfferAlreadyConsented` (409): another intent already accepted this offer.

All eight errors and 71 UI keys are centralized in AZ/EN/RU. Existing session/authorization/not-found errors remain. Two existing #84 copy keys and A's future-step footer now describe the remaining C/D work without claiming B is missing; blocker codes and activation policy are unchanged.

## Verification Boundary

Focused business, in-process HTTP, localization and isolated PostgreSQL concurrency/rollback/migration tests cover B; regression tests also cover A and #84. Frontend tests run in its own chat/worktree. Separate frontend mocked HTTP/browser tests and backend tests are not a browser-to-real-backend E2E test. Full activation and conversion are not claimed.

## Implementation checks before independent review (2026-12-10)

- Branch: `feat/reservation-arrival-offer-consent`, base `125d146` (merged A). No staging, commit, push, merge, deployment or production mutation.
- Release build: 0 warnings, 0 errors.
- Full backend test suite: 2430 passed, 1 failed, 281 skipped (2712 total). All 49 B business/HTTP/localization tests passed. Optional PostgreSQL/Redis tests are skipped without their dedicated test connection variables; the 11 B PostgreSQL tests were instead run in the isolated batch below.
- The only full-suite failure is unchanged `PkcsCompatibilityTests.RuntimeLoadsThePatchedPkcsImplementation`: it asserts exactly 10.0.15, but the installed runtime loads 10.0.16. No package, runtime pin or unrelated test was modified to conceal this failure. Remaining cryptographic behavior tests passed.
- Isolated PostgreSQL 16 loopback batch: 24 passed, 0 failed/skipped (11 B and 13 A/#84). Covers same UUID parallel replay, stale baseline, competing consents, catalog writes before/during acceptance, ABA, fresh arrival checks, quote/consent rollback and additive migration roundtrips. A's old migration test now rolls back its later B dependency first; production migration operations are unchanged.
- EF offline pending-model check: no pending changes. The installed EF CLI emits its existing 10.0.10 tools versus 10.0.15 runtime-version warning. No application database connection/update was used.
- Frontend handoff parity: 71 B UI keys plus 2 existing #84 and 1 A footer key matched exactly in AZ/EN/RU. Source-side interpolation remains unchanged.
- Existing model snapshot line endings were preserved; its logical diff contains only 277 added lines for the three new entities/relationships. Whitespace check passed.
- Disposable test cluster stopped and removed; no listener remains on its local port 15496. The protected local `src/ECafe.AlertRelay/Properties/` directory is untouched and excluded from task ownership.

Test output is local under `Documents/Codex/2026-12-10/reservation-product-offer/`; it is not a production artifact or part of the repository.

## Independent two-repository review (2026-12-10)

- Fixed the immutable aggregate guard: a saved offer cannot gain child lines later, including when the parent is untracked. B update/delete and append guards also apply through the bool SaveChanges overloads. Their prior audit semantics are preserved; normal saves keep their existing audit behavior.
- Rechecked reservation access after context reads, including the waiter's assigned OPEN session. Reassignment/closure while reading cannot return another waiter's terms. The selected-customer role comparison uses the existing RoleCode enum.
- Frontend validation now rejects contradictory current-consent/capability states, missing or inconsistent applied/current offer receipts, a different customer's actor in customer reads/recovery/history, and non-minor-unit money. Applied consent remains distinct from a newer current context. Primitive values and receipt validation are separate modules. Desktop translated table headings stay within their columns.
- Final source-built Release focus: 116 pass, 0 fail/skip, including 57 B tests, A/routes and all reservation ordering checks. Final isolated PostgreSQL: 25 pass, 0 fail/skip (12 B and 13 A/#84); owned GUID cluster/databases stopped and removed.
- Final full backend suite: 2438 pass, 1 fail, 282 skip. The remaining unchanged PKCS compatibility test expects 10.0.15; this local runtime loads 10.0.16. Optional test environments were unset (271 PostgreSQL and 11 Redis skips). This is not an entirely green suite. Packages/runtime pins and that unrelated test were not edited.
- An intermediate review implementation incorrectly applied common audit processing to bool saves: three ordering fixture regressions appeared in the first full run (2433 pass/4 fail/282 skip, including the same PKCS failure). The audit change was scoped back to B guards, and all three regressions passed in the final focused and full runs.
- Solution build: 0 warnings/errors. Offline EF model check: no pending change, with the existing CLI/runtime patch warning. The snapshot remains 277 additive lines; unchanged mixed EOL bytes in DbContext were preserved. No production database update was run.
- Final frontend: 335 contract checks, 349 browser assertions/34 screenshots; TS/Vite/lint pass, existing PURE/chunk warnings remain. A/#84, auth, refund, workspace, stock and realtime regressions pass; 2999 i18n keys/language and 555 backend/frontend/handoff values match.
- No stage, commit, push, merge, deploy or live mutation. The protected AlertRelay/Properties directory was not read or staged. C conversion, D real full-flow E2E/activation, and #84 false readiness guards remain unchanged. Separate mocked-browser and real-PostgreSQL tests are not a combined browser/backend E2E test.
