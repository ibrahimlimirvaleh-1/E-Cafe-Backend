# Customer Preselection UI Copy

This change publishes 38 `ui.customerPreselection.*` messages in AZ, EN and RU
for the customer reservation product view. The source is the frontend
`docs/customer-preselection-ui-messages.json` handoff. All 114 values match.

The new embedded resource is
`src/ECafe.Application/Services/Localization/Resources/customer-preselection-ui.server.json`.
Existing shared messages and their keys are unchanged.

The UI distinguishes saved selection, current offer, valid customer consent,
an empty included-product set, historical consent and an existing converted
order. Copy does not grant permissions, create an order, change prices or
alter the reservation, deposit, payment, stock or conversion policies.

## Verification

- Four new `CustomerPreselectionLocalizationTests` cases verify publication,
  unique resource keys and matching interpolation placeholders.
- Before adding the resource, those four tests failed as expected.
- After adding it, all 162 localization tests passed without skips.
- The test project and its backend references built successfully.
- No production API, database or payment operations were performed.

The paired frontend change controls presentation only. This backend package
must accompany it so the central dictionary contains the new customer copy.

## Independent Code Review — 2026-12-14 (Asia/Baku)

No new blocking correctness, authorization or data-integrity defect was found. Actual customer/session scope, exact current offer-consent identity, unknown/recovery handling, read-only staff views, explicit removal, empty versus nonempty free offers, historical versus current totals, and truthful converted/cancelled order presentation were reviewed. No API payload, readiness, role, stock, payment, deposit or refund behavior was changed.

Scoped refactor separates CustomerReservationProducts (verified profile/session entry) from CustomerProductsFlow (existing A/B/C presentation coordination), with CustomerProductsFlowProps in its own named file. Original controller calls, keyed auth/session lifetime and refresh behavior remain identical. Eight additional negative/state contracts cover busy/error confirmation, missing offer/consent and mismatched offer/revision/quantity/note; the extracted flow also receives the existing six forbidden-operation checks. This brings customer contracts from268 to282, total contracts/auth from1617 to1631. No backend runtime refactor was needed for the embedded copy-only package.

Independent final-source verification:

- Backend localization:162 passed,0 failed,0 skipped; source-built Release test project and backend references passed. No full backend suite or PostgreSQL cluster was run for this copy-only change.
- Final TypeScript build/lint and Vite build passed; existing SignalR PURE annotation and chunk-size warnings remain. Build preserved ignored preview artifacts with emptyOutDir:false; no application configuration file was changed.
- Contracts/auth:1631 passed; i18n3132 matching keys per language;114 exact AZ/EN/RU values across frontend handoff/catalogs/backend resource.
- Final same-build mocked browser:548 arrival/customer consent +257 saved selection +418 conversion/customer result +204 initial creation +283 setting +112 menu/scope =1822 assertions,309 screenshots. Browser suites overlap contract scenarios and must not be summed as independent end-to-end cases.
- Accepted mobile dark, empty desktop and converted/cancelled customer screenshots were opened for visual inspection; keyboard/removal Escape/focus and overflow assertions are automated. Physical device and screen-reader testing was not performed.

All browser HTTP/WS is synthetic; these tests do not prove production authentication, real database concurrency, SignalR delivery, deployment or bank integration. Existing server authority, transaction/idempotency boundaries and explicit consent/conversion/send separation remain. The backend change publishes38 new UI keys only, with no data-writing flow to change. A/B/C business services were not modified.

The final exact package is27 frontend files plus3 backend files. Main Desktop frontend and the old D worktree's three unrelated local summary-button changes remain untouched. Backend AlertRelay/Properties contents were not read or modified. Review report and file/asset/log SHA256 manifest are in Code Review outputs/customer-preselection-ux-review.md and outputs/customer-preselection-ux-review-manifest.json. Nothing was staged, committed, pushed, merged or deployed; separate post-review human approval remains pending.
