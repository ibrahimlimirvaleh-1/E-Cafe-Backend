# Decimal Restaurant Ratings

## Scope

Customer ratings now accept 1.0 through 5.0 in increments of 0.1. Create/edit,
public/own/manager/moderation projections and persistence use decimal. Existing
routes, required JSON fields, authorization, visit eligibility/moderation,
independent versions, same-intent recovery and transaction boundaries are intact.
Optional review text remains optional. Likes do not affect the rating average.
Global average is still rounded once to one decimal, AwayFromZero.

API rating is a JSON number, not a localized string. A UI may normalize 3,4 to
3.4 before sending. Whole 4 and scale-equivalent 4.0/4.00 are the same rating;
3.45 and out-of-range values are rejected, not clamped or silently rounded.
Canonical decimal normalization preserves the previous integer DTO fingerprint
for an already persisted create/edit UUID and normalizes fractional scale too.

## Persistence

`20261217190808_ReviewDecimalRatings` changes only review.Rating from integer to
unconstrained PostgreSQL numeric and adds `Rating = trunc(Rating, 1)` CHECK.
An ordinary numeric(2,1) column was deliberately not used: PostgreSQL rounds
extra input precision before a constraint can reject it. Existing canonical
range/partial uniqueness and unproven-legacy visibility rules remain intact.
Legacy integer rows, including previously unproven rows, are not deleted,
reidentified, published or rewritten into invented visits. Comments, dates,
authors, replies, hearts, receipts and visit moderation keep their identities.

Down acquires an exclusive table lock in the migration transaction and checks
for fractions and int overflow before dropping the precision guard or altering
the type. If decimal data exists, it fails rather than rounding or deleting it.
An operator must review a data-preservation plan and coordinate application/
schema rollback; no live downgrade or migration has been run for this task.

## Verification

Initial focused native run: 126 passed, 0 failed, 15 environment-dependent
skipped. Separate owned loopback PostgreSQL run: 78 passed, 0 failed, 0 skipped.
Runs overlap and are not additive. New coverage includes:

- Exact 1/1.1/3.4/3.7/4.00/5.0 in all review projections.
- Create/edit rejection of 0.9, 5.1, 3.45, 3.4001 and decimal.MaxValue.
- Old integer create/edit fingerprint compatibility and scale-equivalent replay.
- Decimal edit preserving reply/hearts; global average and moderation filtering.
- Actual HTTP decimal create/edit, receipt lookup and missing-field guards.
- Real DB extra-precision/range constraints without silent coercion.
- Integer-to-numeric SQL migration round trip preserving review/reply/like/receipt.
- Fractional downgrade rejection before schema/data changes.
- Concurrent decimal intents creating one visit review and recovering its UUID.

Migration tests execute generated SQL Up/Down operations within a transaction
against disposable GUID databases, not a user's database. The existing PG
uniqueness, rollback, live authorization, private recreation and actual HTTP
service regressions also ran. Owned cluster stop was verified (pg_ctl exit3).
Test authentication/MFA is synthetic; this is not combined real browser/backend/
DB E2E, real bank/provider proof or production-load evidence.

Evidence outside Git:
`C:/Users/mirvaleh.ibrahimli/Documents/Codex/2026-07-20/dem/tmp/review-decimal-ratings`.
Full serial backend business regression: 2,804 passed, 0 failed,
350 environment-dependent skipped, 3,154 total (6m11s). The four added PG facts
are skipped in this environment-free run and were executed in the separate PG
run above. Its 78 passes include four new decimal PG cases, nine prior review
PG cases and one existing customer-history PG case; remaining passes are native
focused tests. These numbers must not be added as unique coverage.

Only the UI translation resource was synchronized after that full run. Fresh
final Release build: 0 warnings/errors. Fresh embedded-resource/review/catalog
follow-up: 99 passed, 0 failed, 14 PG-environment skipped, 113 total. It verifies
the final 107 keys / 321 exact AZ/EN/RU values and centrally managed draft/publish
integration. Test source and business logic did not change after the full run.
Tool scaffolding noted EF CLI 10.0.10 vs runtime 10.0.15 and a generic column
type-change data-loss warning; generated Up SQL and guarded Down were reviewed
and executed in isolated tests. No dependency/tool upgrade was made.

Frontend owner separately verified TypeScript/Vite, 759 contract/auth assertions,
205 built-app mock-HTTP browser checks and 159 component checks. This is not
real browser-to-database E2E. See its `docs/review-decimal-ratings.md` for source
paths and final visual/keyboard/locale evidence. The 107-key UI handoff matches
the backend resource exactly. Native screen reader/physical device tests were
not performed.

Deploy the backend/schema and matching frontend as a coordinated release;
refresh old cached integer-only browser bundles. An old backend does not accept
fractional writes and an old strict frontend does not accept fractional reads.
No automatic live rollout or data change is performed by this work.

## Preserved Work

Branch `feat/review-decimal-ratings` was created from refreshed dev, base
`7543fd3`. The pre-existing `.github/workflows/deploy-dev.yml` edit was carried
unchanged with human approval and is outside this task's allowlist. The local
`src/ECafe.AlertRelay/Properties/` folder was not read or modified. No stage,
commit, push, merge, deployment, real review or live database mutation.

## Independent Code Review — Final Source

One P2 precision-loss defect was confirmed and fixed. Native JSON-to-decimal
binding rounded raw numbers such as3.40000000000000000000000000001,
5.00000000000000000000000000001 and0.99999999999999999999999999999 into allowed
values before the step/range policy ran. Four raw-HTTP regression cases returned
200 before the fix (red artifact:4failed).

ReviewRatingJsonConverter now applies only to Rating on ReviewWriteRequest and
ReviewEditRequest. It compares the exact raw coefficient/exponent with the
converted decimal before accepting the value. Lost precision raises the existing
ReviewInvalid business error. Native malformed/unrepresentable JSON handling,
required fields, numeric JSON output, service validation and all other endpoints
remain intact. The helper is stateless framework serialization code; no global
serializer setting, dependency, business limit or readiness flag was introduced.

Final HTTP precision package:18passed/0failed/0skipped, including16new cases:
eight invalid raw values protect create/edit and persisted receipts; eight valid
scale/exponent forms protect numeric values and canonical same-UUID replay.
Examples include3.40,34e-1,0.34e1,exact long trailing zeros and legacy4.00.

Independent final checks:
- Full serial backend:2820passed/0failed/350environment-skipped,3170total,6m15s.
- Separate disposable PostgreSQL focus:94passed/0failed/0skipped, including14real
  PG scenarios (4newdecimal,9priorreview,1existingcustomer-history). These overlap
  the native suite and are not additive unique coverage counts.
- Release solution build:0warnings/0errors; whitespace checks passed.
- Frontend:759contract/auth checks,205built-app mock HTTP browser checks with
  51screenshots,159component checks with18screenshots,9additional emulated-touch
  checks with1screenshot. TypeScript/Vite passed with existing annotation/chunk
  warnings.3439i18nkeys;107featurekeys/321AZENRU values exactly match handoff and
  central backend resource (0mismatches).

No frontend source fix was needed. A sandbox-restricted auth harness startup
could not read node_modules; the unchanged harness passed in the permitted local
execution context. This was an execution restriction, not a product assertion
failure. The intentional four-case red precision reproduction is retained.

Review changed2DTOs,1HTTPtest file,this report,and added the dedicated converter.
Final allowlist:19backend+16frontend=35files. Other initial package hashes remain
unchanged. The unrelated deploy workflow retains SHA256
fd6a546bbf0cc0a358811eb4d384f3bd73ec8a4a9127bfc69eac832c726f455f and is excluded.
The protected AlertRelay/Properties contents were not read, hashed or modified.
The reviewer-owned GUID loopback PG cluster was stopped and removed. Other
frontend worktrees were untouched. No staging,commit,push,merge,deploy or live
API/database mutation was performed.

Report/frozen SHA256 manifest:
C:/Users/mirvaleh.ibrahimli/Documents/Codex/2026-12-07/code-review/outputs/review-decimal-ratings-review.md
C:/Users/mirvaleh.ibrahimli/Documents/Codex/2026-12-07/code-review/outputs/review-decimal-ratings-review-manifest.json

No confirmed open finding remains. Default-parallel stability, combined real
browser/backend/DB E2E, native screen reader and physical devices were not
verified. Coordinate the backend/schema/frontend rollout and refresh old
integer-only bundles. Commit/push requires separate post-review human approval.