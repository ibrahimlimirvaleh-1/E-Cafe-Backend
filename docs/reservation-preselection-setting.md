# Reservation Preselection Setting (#84)

## Scope And Readiness

The per-restaurant setting defaults to false with version 1. Only the selected restaurant's actual manager with a live account, device session, manager assignment, EditRestaurantInfo permission, and active contract may read or change it. A global owner/admin role is not a manager grant; an account with another global role can use its genuine selected manager profile.

The complete preselection workflow does not exist yet. Readiness is deliberately false in the server policy, not an environment/configuration flag. Even a previously persisted true setting cannot advertise product-selection capability or accept products in a new reservation.

Missing dependencies are represented by stable blocker codes:

- `arrivalConsentAndOrderConversion`: the stable compound blocker remains until full end-to-end verification (D) is complete. Stage B implements arrival-gated current-price/availability offers and explicit customer consent; [Stage C](reservation-order-conversion.md) adds one-time conversion to an ordinary order and keeps kitchen send separate. Neither implementation alone unlocks activation.

Existing reservation Orders are not fabricated into preselection records. A separate [storage API](reservation-selection-storage.md) supports canonical snapshots, immutable revision history and reductions/removals of existing choices. The [arrival offer API](reservation-product-offer.md) adds B offers/consent for existing stored choices after factual arrival, and C can convert an eligible accepted selection once. The legacy public `existingSelectionSupported` rollout flag remains false and must not activate a new product-selection step. Full initial creation-to-settlement verification remains D; #84 is not the entire preordering system.

## API V1

All paths use `/api/v1`. Responses follow the existing API envelope.

- `GET /restaurants/{restaurantId}/reservation-preselection`: manager setting, no-store.
- `PUT /restaurants/{restaurantId}/reservation-preselection`: strict JSON `{enabled: boolean, expectedVersion: number}`, both required. Returns the current setting.
- `GET /public/restaurants/{restaurantId}/reservation-preselection`: minimal public availability, no-store; missing/inactive/uncontracted/expired restaurants return 404.

Manager response: `restaurantId`, `enabled` (stored setting), `version`, `ready`, `canEnable`, `canCreateSelection`, `existingSelectionSupported`, `unavailableReasonCode`, `blockers`.

Public response: `restaurantId`, `enabled` (effective setting AND readiness), `ready`, `canCreateSelection`, `existingSelectionSupported`, `unavailableReasonCode`.

At this release `ready`, `canEnable`, `canCreateSelection`, and `existingSelectionSupported` are always false. The UI must not infer readiness from `enabled` alone, a prototype fixture, a cached response, or a client field.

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
