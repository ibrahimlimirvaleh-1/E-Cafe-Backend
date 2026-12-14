# Reservation Preselection Completion (Stage D)

## Release Contract

D connects the already-existing atomic reservation+selection API to the customer UI and validates A/B/C through the existing kitchen, stock and Simulation settlement services. No new product endpoint, permission, status, entity, migration, cash/POS method or production rollout flag is introduced.

The server release policy is ready; each restaurant's stored setting remains false by default. Only its actual selected manager with EditRestaurantInfo, a live account/device session, assignment and active contract can enable it through the existing versioned setting API. Effective customer capability is readiness AND the live restaurant setting. Public/manager metadata is no-store. A stale enabled browser cannot submit products after a manager disables the setting.

New nonempty selections use existing reservation POST fields preselectionItems[{itemId,quantity,note?}] and preselectionRequestId. A UUID is bound to all effective reservation fields and normalized selection; same intent recovers the same owning customer's reservation, changed intent conflicts. An unknown creation UUID without products is rejected, not silently converted into an unrecoverable ordinary reservation. Ordinary null/empty products without a selection UUID keep the original reservation behavior.

Initial selection and reservation commit together. Product creation first locks and rechecks the live customer account/session before the restaurant schedule lock, matching the existing customer deletion/selection lock order. Setting and table availability are reread under their locks. Any later save/notification failure rolls back both reservation and revision/lines. No selection-only orphan or success is returned.

Existing enabled selections allow own-customer edits before arrival; additions get initial catalog snapshots and existing lines retain their original snapshots. Disabled selections allow only latest-baseline reductions/removal, not note changes or restoring an older larger quantity. Removed/unavailable products are retained unchanged or explicitly removed; they are not silently deleted. Restaurant reads remain read-only. Arrival/terminal/deadline/session/contract guards, immutable revision history and idempotent request recovery remain in force.

Selection is not an Order, stock reservation, preparation task or product payment. B requires factual arrival and explicit customer consent to the exact current offer. C creates one assigned-waiter order per reservation and never sends it automatically. Send reserves stock atomically; Preparing consumes it. Simulation payment remains explicitly IsTest and does not prove a bank transfer. Original deposit, payment/refund, cancellation/no-show and settlement policies are unchanged.

The combined browser run found a real B receipt inconsistency: .NET's freshly tracked AcceptedAt retained a 100ns digit while the current-context PostgreSQL read had microsecond precision. Strict frontend identity checking correctly refused that contradictory receipt. AcceptedAt is now normalized to PostgreSQL precision before persistence, using the existing order/stock timestamp convention. No immutable identity or frontend validation guard is relaxed; a deterministic clock regression compares immediate receipt, current context and recovered result exactly.

## Local Verification

The test suite creates GUID-named databases in its own temporary loopback PostgreSQL cluster on a non-default port, never loads production connection configuration, and stops/drops only its owned test resources. It does not seed a user database or switch a real restaurant setting.

- Real-service PostgreSQL flow begins with no reservation, selection or order: manager enable, initial atomic creation/replay, arrival and seating, B quote/customer consent, C conversion, separate send, kitchen progression, serve, unpaid completion refusal, Simulation checkout/success and final session completion.
- Separate PostgreSQL checks cover parallel creation keys, changed bodies, transaction rollback after database save, stale setting and customer revocation while waiting, snapshot-preserving edits, unavailable products and off-mode latest-baseline reductions/history.
- The test-project-only Kestrel bridge exposes the existing business routes to actual services/repositories/transactions. The HTTP facade and fixture principal transport are disclosed test infrastructure, not production Program/auth middleware. Normal controller strict-JSON/role/permission metadata is independently tested by the existing HTTP contract suite. Peripheral browser login/profile/header/i18n fixtures are synthetic; business reads and mutations must not be mocked in the combined run.
- A fresh run UUID/header plus isolated GUID database proof is required before the Node runner mutates anything. No arbitrary host is accepted. A standalone service-HTTP smoke is distinct from the frontend browser runner.

Reproduce after a Release test build:

```powershell
./scripts/test-preselection-postgres.ps1 -Filter 'FullyQualifiedName~PreselectionD'
./scripts/test-preselection-postgres.ps1 -Filter 'FullyQualifiedName~PreselectionDRealBrowser' -BrowserScript ./scripts/preselection-service-http-smoke.mjs
./scripts/test-preselection-postgres.ps1 -Filter 'FullyQualifiedName~PreselectionDRealBrowser' -BrowserScript <frontend-checkout>/scripts/reservation-preselection-real-e2e.mjs
```

The browser runner owns and closes its temporary frontend HTTP server/browser. Real external bank, email/push delivery, Redis backplane, physical-device/screen-reader QA and production deployment verification are separate checks, not implied by these local fixtures. Final counts and exact browser evidence are recorded after the combined run. No commit/push/merge/deploy is performed by these commands.

## Independent Code Review — 2026-12-14 (Asia/Baku)

Four scoped defects were reproduced and fixed: selected staff profiles could enter the own-customer selection API; fractional-cent snapshot values passed response validation; successful UUID lookup followed by snapshot404 incorrectly offered a creation retry; ordinary and product creation used opposite account/schedule lock order. The last issue reproduced PostgreSQL40P01. Both creation paths now take the existing customer lock before the restaurant schedule lock, without changing existing customer checks or ordinary empty-request validity. Successful lookup preserves the applied intent until its snapshot can be verified. Strict money parsing reuses the existing money validator and retains normal floating-point representation tolerance.

Backend helper types now each occupy their own named file. Frontend route/auth gating and the booking workspace/props are separated; server-authoritative capabilities, original request identity, two-tab locking, notes and auth/scope/late-response guards remain. The local PG runner accepts an explicit PostgresBin directory while preserving prior positional parameters and ownership-safe cleanup.

Final-source results: Release solution build0warnings/0errors; native full serial suite 2490passed/0failed/301skipped (2791total); isolated real PostgreSQL 46passed/0failed/1skipped; separate final frontend+real-service HTTP+fresh PG browser and timestamp proof2passed/0failed/0skipped. The PG batch skips the optional browser case because it is executed separately with its explicit browser runner. Native optional database/Redis/browser dependencies remain skipped; serial results do not prove default parallel CI stability.

Final frontend:189 initial-creation +274A +211setting +335B +285C =1294 contract assertions; stock108/realtime-token18/MFA58/auth-race37 bring the contract total to1515. Mock browser114D +257A +283setting +349B +304C =1307 assertions/190screenshots. TypeScript and Vite pass with existing SignalR PURE and large-chunk warnings; i18n3094 keys per language,123 exact D/backend/handoff values. Active build assets: index-Bu_sX84e.js and index-CoKoh0wm.css. A preview-held ignored log prevented Vite's directory cleanup; the final build preserved ignored dist content using emptyOutDir:false and the current index/bundle was tested. No application configuration workaround was introduced.

Expected pre-fix regressions were red (profile4fail; deadlock1fail; fractional money and snapshot404 browser assertions failed before their respective fixes). One initial combined attempt used Node20 and failed resolving bundled Playwright before business execution; the final bundled Node24 run passed. A failed test-patch anchor caused one no-matching-test invocation; it is not counted as test evidence. Interrupted implementation runs without completed TRX are not counted. Older counts/assets above are implementation history, superseded by this final review.

The combined host remains test-only Kestrel/fixture-principal transport, not production Program/MVC/JWT middleware. Browser login/profile/localization/bootstrap and SignalR are synthetic; business operations, repositories, transactions, stock and Simulation settlement are real within the owned loopback GUID database. Initial selection, B consent, C conversion and separate send use the browser; arrival/seating/kitchen/serve/settlement/completion use real HTTP. No real bank, production auth/deployment/SignalR/Redis, physical device or screen-reader claim. Combined cross-repository browser coverage is an explicit local check, not an automatic CI release gate. Restaurant Enabled remains false by default, with no automatic enable or data migration.

Authoritative review report and exact SHA256 manifest are under the Code Review workspace outputs/preselection-d-review.md and outputs/preselection-d-review-manifest.json. No staging, commit, push, merge, deploy or live mutation was performed; separate human approval remains required.
