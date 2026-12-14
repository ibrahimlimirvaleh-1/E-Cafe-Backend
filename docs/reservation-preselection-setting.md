# Reservation Preselection Setting (#84)

## Scope And Readiness

The per-restaurant setting defaults to false with version 1. Only the selected restaurant's actual manager with a live account, device session, manager assignment, EditRestaurantInfo permission, and active contract may read or change it. A global owner/admin role is not a manager grant; an account with another global role can use its genuine selected manager profile.

Stage D completes the initial reservation/selection integration and verifies the full local creation-to-settlement flow. Readiness is a server-owned release policy, not an environment/configuration bypass. The per-restaurant setting still defaults to false; the actual selected manager must explicitly enable it. See [D implementation and evidence](reservation-preselection-completion.md).

Missing dependencies are represented by stable blocker codes:

- No blockers remain in the completed D release. Older clients must continue to treat any unknown blocker as unavailable, not as permission to enable.

Existing reservation Orders are not fabricated into preselection records. The [storage API](reservation-selection-storage.md) supports canonical snapshots, immutable history, enabled editing and off-mode reductions/removals. The [arrival offer API](reservation-product-offer.md) supplies B offers/consent after factual arrival, and C converts an eligible accepted selection once. D makes `existingSelectionSupported` true, but new creation still requires effective `canCreateSelection`; #84 is not a substitute for the whole workflow.

## API V1

All paths use `/api/v1`. Responses follow the existing API envelope.

- `GET /restaurants/{restaurantId}/reservation-preselection`: manager setting, no-store.
- `PUT /restaurants/{restaurantId}/reservation-preselection`: strict JSON `{enabled: boolean, expectedVersion: number}`, both required. Returns the current setting.
- `GET /public/restaurants/{restaurantId}/reservation-preselection`: minimal public availability, no-store; missing/inactive/uncontracted/expired restaurants return 404.

Manager response: `restaurantId`, `enabled` (stored setting), `version`, `ready`, `canEnable`, `canCreateSelection`, `existingSelectionSupported`, `unavailableReasonCode`, `blockers`.

Public response: `restaurantId`, `enabled` (effective setting AND readiness), `ready`, `canCreateSelection`, `existingSelectionSupported`, `unavailableReasonCode`.

In D, `ready`, `canEnable`, and `existingSelectionSupported` are true. `canCreateSelection` additionally requires the live restaurant setting. The UI must not infer permission from stored `enabled` alone, a prototype fixture, cached response, or a client field. Existing disabled restaurants remain disabled; there is no data migration or auto-enable.

`CreateReservationRequest` now explicitly recognizes optional `preselectionItems: [{itemId, quantity}]`. Null/empty preserves the ordinary reservation flow. Nonempty items are rejected after the shared restaurant schedule lock using a fresh scalar read, not a tracked earlier Restaurant. Unknown fields such as `items`, `cart`, `preorder`, or client capability overrides are rejected by strict JSON binding instead of being silently ignored. Both the controller and service preserve/enforce the canonical field.

Error codes:

- `PreselectionFlowNotReady` (5138): activation or products when the stored flag is true but the flow is unavailable.
- `PreselectionDisabled` (5139): new products when the live flag is false.
- `PreselectionSettingChanged` (5140): stale expectedVersion or EF concurrency conflict.
- `PreselectionRequestInvalid` (5141): invalid version/request.

Disabling preserves reservations and selections/history; it never modifies orders, order stages, sessions, stock, deposits, payments, or refunds. Repeating false with the current version does not create another audit event. A successful actual change increments the version and records `ReservationPreselectionSettingChanged` in the same transaction. The user and restaurant advisory locks, post-lock authorization recheck, version comparison, and EF concurrency token protect parallel requests.

## Database And Verification

Migration `20261208135418_ReservationPreselectionSetting` adds only `core.restaurants.reservation_preselection_enabled` (false) and `reservation_preselection_version` (1, concurrency token). It does not migrate or invent product choices and was not applied to production.

Focused tests cover live authorization/session/contract checks, strict JSON, stale versions, null/empty ordinary reservations, post-lock scalar checks, and three-language resources. PostgreSQL tests require `ECAFE_STOCK_TEST_CONNECTION` pointing to a dedicated loopback cluster on a non-default port with admin database `postgres`; the existing fixture creates and drops only its own GUID-named test databases. They exercise opposing parallel manager writes, rollback on audit failure, fresh scalar reads, role revocation while waiting, and migration defaults on existing data.

No real order/payment/push/provider/production mutation is part of this task. Manager enablement remains blocked until the dependent workflow is implemented and verified.

## Independent Review — 2026-12-09

Primary checkout: `C:/Users/mirvaleh.ibrahimli/Desktop/E-Cafe-Backend`, branch `feat/reservation-preselection-local`, review base `2c53782c19384406a373b6f0917473b29e8f5dfb`. The previous source worktree is retained as backup.

The touched reservation-controller request mapping now also preserves `ExpectedDepositAmount`; this prevents an existing mapping omission from bypassing the intended deposit-change check. A source-built regression covers both missing and supplied quotes along with canonical product forwarding. The frontend rejects version zero in both metadata and update requests, matching the positive server-version contract.

93 focused tests passed, including five real isolated PostgreSQL concurrency/rollback/scalar/revocation/migration tests; 122 related regressions also passed. Both final runs had zero fail/skip. Release solution build passed with zero warnings/errors. The first own-cluster launcher attempt failed five connection checks due to a Windows process-tree wait issue; the corrected full run passed. Only owned GUID databases/clusters were used and both temporary cluster directories were cleaned. No user/local/production database migration was executed.

Remote dev advanced after the base; this review did not merge or rebase it. The generated snapshot remains a 13-line addition. Protected WalkIn/waiter changes and the local AlertRelay Properties directory remain excluded. No commit/push/merge/deploy is authorized by this review; separate human approval is required after the final summary.
