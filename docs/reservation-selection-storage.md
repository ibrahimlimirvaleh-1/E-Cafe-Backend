# Reservation Selection Storage (Stage A)

## Boundaries

Stage A persists reservation-linked product snapshots and per-product customer notes, immutable versions and history. It does not create Orders, reserve or consume inventory, submit a kitchen task or create product payments. The existing reservation deposit, cancellation, refund and no-show policies are unchanged. Removing every product leaves the reservation in place.

Production rollout remains CLOSED: `ReservationPreselectionPolicy.Ready`, #84 `canEnable`, `canCreateSelection` and the legacy `existingSelectionSupported` flag remain false. New reservations with products are rejected even if a stored restaurant setting is true. Authenticated storage reads expose `storageSupported: true` independently. Existing selections may only reduce/remove while the complete flow is unavailable. No synthetic selection is backfilled from old Orders or the removed unsaved cart.

[Stage B](reservation-product-offer.md) now separately provides an arrival-gated current price/availability offer and explicit customer consent for stored selections. Remaining stages are C (idempotent ordinary Order conversion using existing waiter/kitchen/stock/billing safeguards) and D (full end-to-end verification before enabling #84). Snapshot prices are not guaranteed future prices. A customer note is not a promise that a special request will be fulfilled.

## API V1

Paths below have the `/api/v1` prefix and existing API envelope. All selection endpoints are authenticated and no-store.

Customer role 5, live account/session/version, own reservation:

- `GET /reservations/{reservationId}/preselection`
- `PUT /reservations/{reservationId}/preselection`
- `GET /reservations/{reservationId}/preselection/history?pageIndex=1&pageSize=20`
- `GET /reservations/{reservationId}/preselection/requests/{requestId}`
- `GET /restaurants/{restaurantId}/reservations/preselection-requests/{requestId}`

Selected actual Manager 3 or Owner 2, live assignment/session/version and ManageReservations permission, own restaurant, READ ONLY:

- `GET /restaurants/{restaurantId}/reservations/{reservationId}/preselection`
- `GET /restaurants/{restaurantId}/reservations/{reservationId}/preselection/history`

There is no restaurant mutation endpoint. A waiter/payment permission does not permit edits. Reads retain historical access for the owning customer/authorized restaurant even after restaurant/contract inactivity; mutations require an available restaurant with an active contract.

Current response is `ReservationSelectionResponse`: reservationId, restaurantId, revision, active, mode, readOnlyReasonCode, storageSupported, canCreateSelection, canConvertToOrder, maxNoteLength, items, calculableTotal, updatedAt. No aggregate gives 200 with revision 0, empty items, readOnly mode. Missing/inaccessible reservation gives 404 without notes or totals.

Items: itemId, name (initial snapshot), initialUnitPrice, quantity, note, excluded, lineAmount. Current catalog disappearance/inactivity/unavailability makes a line excluded with null lineAmount and removes it from calculableTotal. The line is not silently deleted. It can only be retained unchanged or explicitly removed, not replaced or reduced while unavailable. Its immutable history remains unchanged by subsequent catalog changes.

PUT JSON: `{requestId: UUID, expectedRevision: positive Int64, items: [{itemId, quantity, note}]}`. Items are the complete desired selection; an empty array explicitly removes all lines. IDs and quantities are positive Int32. A product appears at most once. Notes use the existing 500-character line-note storage boundary, trim outer whitespace and normalize whitespace-only to null. Unknown JSON fields, absent required fields and malformed values are rejected. The server supplies the note boundary in metadata; there is no new product-count business limit.

Current `mode` is authoritative: readOnly after arrival/seating or a terminal/expired existing lifecycle deadline, or without an aggregate; otherwise reduceOnly until full readiness. When reduceOnly, additions, replacements, increases and independent note edits are rejected against the LATEST server baseline. Restoring an earlier larger quantity is an increase. A restaurant read always reports readOnly.

PUT and request lookup return `{requestId, appliedRevision, selection}`. `selection` is the CURRENT authoritative view, which may be newer than the revision applied by that request. A known write must have appliedRevision equal to expectedRevision + 1; the current selection revision may be greater. Same UUID and normalized body replay without another revision; different content with that UUID gives 409. A stale expectedRevision never overwrites or merges the draft. A 404 request lookup is not success: the client may retry the original UUID/body after reconciliation, not automatically create a new intention.

History is the standard PaginatedList, newest first; page size defaults to 20 and is bounded at 100. Rows contain revision, requestId, changedAt and immutable items `{itemId,name,initialUnitPrice,quantity,note}`. They deliberately have no current excluded/calculable fields. Dates are UTC. Invalid/overflowing pagination is rejected.

Creation extends the EXISTING reservation POST with preselectionItems (now with optional note) and preselectionRequestId. A nonempty selection requires that UUID. The writer attaches revision 1 and the reservation's creation fingerprint to the reservation graph before the existing SaveChanges/transaction commit; failure cannot leave a committed orphan. The fingerprint binds all effective reservation fields and sorted normalized lines. A repeated creation key/body resolves the same own reservation. A supplied creation UUID is still checked when products are changed to null or an empty list: removing the original products cannot bypass its body binding. Ordinary null/empty creation without a UUID remains compatible. Create responses include preselectionRequestId/preselectionRevision when present. Creation lookup returns `{reservationId,restaurantId,revision,requestId}`; fetch normal reservation details separately. THIS PATH IS WIRED BUT STILL BLOCKED BY #84 READINESS IN THIS RELEASE, with no bypass/config switch.

## Integrity And Errors

Save takes the customer account row lock, then the restaurant schedule advisory lock, then the table reservation advisory lock. The account-before-restaurant order agrees with setting writes and avoids a cross-flow lock cycle. It then rechecks ownership, session, table, lifecycle and the live setting. The existing reservation-creation transaction and its own customer-reservation lock are preserved. Revision/request unique indexes provide another database guard. Immutable revisions/lines cannot be updated/deleted through DbContext; new intentions append a complete snapshot. Audit context is actorUserId, changedAt, requestId, revision and snapshot; notes and request hashes are not logged or exposed outside the authorized read.

Migration `20261209135344_ReservationSelectionStorage` adds two nullable reservation creation fields and two new tables with request/revision uniqueness, snapshot precision, positive quantity and nonnegative price constraints. It does not update existing reservations, Orders, payments or inventory. No production migration is run by this task.

- 5141 PreselectionRequestInvalid: malformed request, note or pagination (400).
- 5142 PreselectionRevisionConflict: stale baseline/concurrent revision (409).
- 5143 PreselectionRequestConflict: same request key, different intent (409).
- 5144 PreselectionReadOnly: lifecycle or restaurant disallows editing (409).
- 5145 PreselectionItemUnavailable: removed/unavailable line cannot change (409).
- 5146 PreselectionRequestNotFound: no saved operation/creation outcome (404).
- Existing 5139 PreselectionDisabled and 5138 PreselectionFlowNotReady still enforce setting/readiness.

AZ/EN/RU errors are in the central reservation-preselection resource. The frontend's 63 UI keys per language are mirrored exactly in reservation-selection-ui.server.json. User notes are plain user text, never translated or interpreted as markup.

## Verification

Focused unit/service/contract tests cover snapshot round-trip, reductions/removal, lifecycle/auth/scope, excluded catalog items, strict DTOs, latest-baseline conflicts, same-key recovery, immutable history and unchanged order/payment/stock state. PostgreSQL tests use only new GUID-named databases in a dedicated loopback cluster, exercise real parallel requests and rollback/migration behavior, and never read production connection configuration.

The positive new-reservation-with-products rollout remains deliberately unexecutable through the live API until B/C/D are implemented. Tests of an isolated storage graph/transaction do not represent completed arrival consent/conversion or a production activation test.

### Implementation checks before independent review, 2026-12-09

- Base `origin/dev` was `05850f1`; work is on `feat/reservation-selection-storage` in the main Desktop backend checkout. The original checkout was clean and had no unpushed commits before branching.
- Final broad reservation/session/workspace/refund/stock/authorization/localization/controller regression: 560 passed, 55 optional external-database tests skipped with their environment unset, zero failures. The independent PostgreSQL run below is not represented by those skips.
- Dedicated PostgreSQL run: 12 passed, zero failed/skipped, including seven new selection tests and five #84 setting regressions. Only owned GUID databases on 127.0.0.1:55497 were used. The temporary cluster was stopped and removed.
- Focused API/route run: 18 passed, including real in-process MVC JSON binding, role rejection, no-store and strict unknown-field rejection. No production Program startup or configured infrastructure was used.
- Release solution build: zero warnings/errors. EF reports no pending model changes. Snapshot diff is 149 added lines, with existing line endings preserved rather than unrelated formatting churn.
- All 63 UI keys per language and the updated #84 readiness copy match the frontend handoff exactly for AZ/EN/RU. User notes are not part of these translations.
- No commit, push, merge, deployment, production migration or live order/payment/stock mutation was performed. Full browser-to-real-backend arrival/consent/conversion remains outside this gated stage.

### Independent review, 2026-12-09

- Preserved the two-entity revision/line model, immutable snapshots, Stage A boundaries and disabled creation/conversion readiness. Split the seven DTOs, two EF configurations, writer interface and HTTP authentication test helper into individual named files.
- Fixed account/restaurant lock ordering and creation-UUID binding for null/empty changed product lists. Both defects were first reproduced by source-built failing regressions; the corrected tests pass.
- Source-built Release focus: 110 passed, zero failed/skipped. Final wider reservation/session/workspace/refund/stock/route/localization regression: 649 passed, zero failed, 148 skipped (146 external PostgreSQL and 2 Redis tests; those environments were unset).
- Independent isolated PostgreSQL: 13 passed, zero failed/skipped (eight selection and five setting tests), including a real customer-row-lock/restaurant-advisory-lock race. The owned GUID cluster/databases were stopped and removed. Initial versions of the new observer test incorrectly waited for an advisory account lock; the repository uses a row lock. That test harness was corrected to observe ungranted transaction/tuple locks, then the whole isolated package passed.
- Release solution build: zero warnings/errors. Offline EF check: no pending model changes; the tool/runtime patch-version warning remains. Model snapshot still has only 149 additions. No database update was run.
- Exact backend/frontend/handoff parity: 63 new keys per language and the existing readiness copy. UI request conflict classification and applied-revision validation were verified on both immediate and recovered receipts.
- No staging, commit, push, merge, deployment, user-database mutation or full creation/arrival/conversion E2E. A separate human approval is required for the reviewed file manifest before commit/push.
