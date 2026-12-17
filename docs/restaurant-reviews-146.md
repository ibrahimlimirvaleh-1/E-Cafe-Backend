# Restaurant Reviews #146

## Contract V1

Base paths below include `/api/v1`. Responses are direct JSON objects, not a
prototype payload or envelope. Types are in `DTOs/RestaurantReviews`; timestamps
are UTC ISO strings. Page size is 20, descending immutable ID order, optional
positive `beforeId` cursor (customer/admin visit pages use `beforeVisitId`).
`nextBeforeId: null` means no further page. Empty ratings are `{average:null,count:0}`.

### Public

- `GET /public/restaurants/{restaurantId}/reviews?beforeId=` returns
  `PublicReviewPage`: global visible summary, items, nextBeforeId.
- A public item contains only id, author's first name, rating, optional comment,
  createdAt, editedAt, likeCount and optional restaurant reply. There are no
  customer, order, visit, account, reservation or liker IDs, contact fields,
  moderation state or report data. All public and private review reads are no-store.
- Only active/public-profile-eligible restaurants are exposed. Text-only ratings
  are included in both pages and global aggregates. Legacy reviews without a
  proven visit are retained but are not automatically published.

### Customer (actual global role 5, selected role absent or 5)

- `GET /restaurants/{rid}/reviews/me?beforeVisitId=` -> `ReviewCustomerContext`.
  `canInteract` reflects current public restaurant eligibility. Each own visit
  supplies eligibilityCode, canCreate, visit-level version, awaitingAdminReview,
  optional own review and dates. This endpoint does not expose another customer.
- Eligibility codes: `Eligible`, `AccountOpen`, `ServiceNotReceived`,
  `AlreadyReviewed`. No unlinked walk-in claim flow is created.
- `GET /restaurants/{rid}/reviews/reactions?reviewIds=1&reviewIds=2` -> array of
  `ReviewReactionView` for at most 20 visible requested reviews. It includes only
  this customer's liked/version/isOwn state and global likeCount.
- `POST /restaurants/{rid}/reviews` body `ReviewWriteRequest`:
  `{requestId,visitId,expectedVersion,rating,comment}`.
- `PUT /restaurants/{rid}/reviews/{reviewId}` body `ReviewEditRequest`:
  `{requestId,expectedVersion,rating,comment}`.
- `POST /restaurants/{rid}/reviews/{reviewId}/delete` body
  `{requestId,expectedVersion}`. The customer version is the **visit version**,
  including when no active review remains. Zero is valid only before first save.
- `PUT /restaurants/{rid}/reviews/{reviewId}/like` body
  `{requestId,expectedVersion,liked}`. This is a desired state, not an unsafe
  blindly replayed toggle. Version belongs to this customer's reaction; absent=0.
- `GET /restaurants/{rid}/reviews/operations/{requestId}` recovers own receipt.

Comment is optional, existing technical DB bound=1000 UTF-16 code units, surfaced
as maxCommentLength. Ratings are JSON numbers from 1 through 5 in exact 0.1
increments; 3.4 and 3.7 are valid, 3.45 is rejected without rounding. Existing
whole ratings remain valid. Reply/reason have no newly invented
business text bound; normal request-size protection remains. New comments are
trimmed; empty/whitespace becomes null. Client must render all text as plain text.

Decimal follow-up, data-preserving migration and verification:
`docs/review-decimal-ratings.md`. Original implementation/review evidence below
is historical; it does not replace that follow-up's final test results.

### Manager (actual assignment 3 in selected restaurant + EditRestaurantInfo)

- `GET /restaurants/{rid}/reviews/management?beforeId=` -> page of
  `{review:PublicReview,replyVersion,canReply}`. Only currently visible reviews
  are shown. An existing active reply can only be edited/deleted by its manager
  author; another own-restaurant manager may create a new reply after deletion.
- `PUT /restaurants/{rid}/reviews/management/{reviewId}/reply` ->
  `{requestId,expectedVersion,body}`; reply absent/deleted has the server's
  retained reply version, initially 0.
- `POST /restaurants/{rid}/reviews/management/{reviewId}/reply/delete` ->
  `{requestId,expectedVersion}`. Customer edit preserves existing reply/likes.
- `POST /restaurants/{rid}/reviews/management/{reviewId}/report` ->
  `{requestId,reason}`. Report never changes publication automatically.
- `GET /restaurants/{rid}/reviews/management/operations/{requestId}` -> own receipt.
- Owner/admin/kitchen/waiter are not granted manager actions by generic role groups.

### Platform Admin (actual global/selected 1 + ModerateRestaurantReviews=33)

- `GET /platform/restaurant-reviews?restaurantId=&beforeVisitId=` -> page of
  `ModerationReviewView`: visitId, restaurantId, version, isRestricted,
  isDeleted, latest/active review, reportCount. This is explicitly non-public.
- `GET /platform/restaurant-reviews/{visitId}/reports?beforeId=` -> reports page.
- `GET /platform/restaurant-reviews/{visitId}/history?beforeId=` -> decision audit
  `ReviewHistoryPage`. Audit IDs and nextBeforeId are canonical decimal strings
  because the existing audit primary key is bigint. Do not coerce them to JS Number.
- `PUT /platform/restaurant-reviews/{restaurantId}/{visitId}` ->
  `{requestId,expectedVersion,restricted,reason}`. Version belongs to visit state.
- `GET /platform/restaurant-reviews/{restaurantId}/operations/{requestId}` -> own receipt.
- A visit's restriction survives review deletion/new IDs. Only an explicit admin
  decision clears it. Restore does not resurrect an author-deleted review.

### Mutation, Conflict and Unknown Result

Every mutation returns `ReviewOperationReceipt`:
`{requestId,kind,restaurantId,visitId,reviewId,appliedAt}`. Kinds: create, edit,
delete, like, reply, deleteReply, report, moderate. Receipt proves a historical
operation, **not** that an old like/publication/content state is still current.
Read the relevant current context/page after receipt recovery.

Generate one UUID per explicit intent and retain exact body. On lost response,
lookup that UUID first. 404 ReviewRequestNotFound means no committed receipt;
the exact same UUID/body may be retried, never blindly create a new UUID.
Do not auto-refresh/replay financial-style mutation intents under a new
user/profile. Identity and restaurant scope must bind pending drafts/receipts.

ReviewChanged is 409: reload current saved state, retain user's draft separately,
require review before resubmitting with a new UUID/version. ReviewAlreadyExists
prevents even different UUIDs creating two active reviews. Reusing a committed
UUID with different kind/body/target yields ReviewRequestConflict. No partial
mutation/receipt/audit commits. Current session/profile is rechecked after locks.
Other codes: ReviewInvalid, ReviewNotFound, ReviewVisitIneligible,
ReviewRequestNotFound, ReviewSelfReaction, existing AccessDenied/SessionInvalid.

## Boundaries

No bank-payment certification, order/stock/payment/refund changes, OTP claims,
new time window, auto moderation, notifications or #144/#145 are introduced.
Closed session/account plus actual served products is the service proof; refund
records do not erase it. Schema/migrations are local code only until deployment.
The frontend owner integrated this contract in its separate
`feat/restaurant-reviews-146-ui` worktree. The backend work is on
`feat/restaurant-reviews-146`, based on updated `origin/dev` at `82d76ff`.
The unrelated local `src/ECafe.AlertRelay/Properties/` folder was preserved;
neither its contents nor secrets were inspected. Nothing was staged or pushed.

## Persistence and Safety

The existing review stores rating/comment/author/restaurant and now has a
nullable proven-visit foreign key. Five small tables keep independent concerns:
visit moderation/version, personal reactions, one versioned restaurant reply,
immutable reports, and immutable idempotency receipts. Moderation decisions use
the existing audit history rather than another history table. The partial unique
index permits only one non-deleted review per visit, including competing UUIDs.

Writes use the existing user lock followed by the restaurant schedule lock,
revalidate live access after waiting, and commit review/state/receipt/audit in
one transaction. Public page and global summary share a repeatable-read snapshot.
Eligibility uses a SQL EXISTS projection, not full order/item graph loading.
Profile and catalog ratings now use the same visible canonical-review aggregate;
legacy stored 4.8/count values cannot act as a fallback.

Migration `20261217135705_RestaurantVisitReviews146` retains legacy review rows
and grants permission 33 only to platform admin. Empty-feature downgrade/upgrade
was tested. Once feature visits exist, downgrade fails before dropping data and
requires an explicitly reviewed data-preservation plan; it never deletes reviews
to recreate the former user/restaurant unique index. No live or user-owned local
database migration was performed.

## Verification Boundaries

Nine distinct new PostgreSQL scenarios passed against fresh GUID databases in
an owned, loopback-only PostgreSQL 16 test cluster:

- Competing same/different UUID creates yield one active visit review.
- Database uniqueness still rejects duplicate rows without service locks.
- Independent author/reaction versions reject stale concurrent updates.
- Receipt-save failure rolls back review, visit state and audit together.
- Hidden delete/recreate remains private and earlier reports remain readable.
- Migration preserves legacy rows and rejects a destructive downgrade after use.
- Session revocation committed while waiting for the user lock prevents a write.
- Customer eligibility reads materialize no Order or OrderItem entity graphs.
- Actual production HTTP controllers with scoped PostgreSQL services cover
  create/receipt recovery, reply, like, hide, hidden edit and explicit restore.

Test authentication and MFA proof in HTTP hosts are synthetic test-only adapters;
this is not real JWT login, a bank certification, or a combined real-browser/DB
E2E claim. Frontend browser tests use mocked business HTTP responses; real
backend HTTP/PostgreSQL evidence is separate. No production seed, email, push,
payment, order or stock mutation was used. All owned test clusters were stopped.

The 103 UI keys have 309 exact AZ/EN/RU values matching the frontend handoff.
Error, permission and audit labels use the existing centrally managed catalog.
Final Release build: 0 warnings, 0 errors. Final native serial regression:
2,786 passed, 0 failed, 346 skipped, 3,132 total (4m52s). Skipped tests require
separately configured PostgreSQL/Redis/provider environments; their skip is not a
pass. The nine new review PostgreSQL scenarios above were exercised separately.
The native run also includes the actual profile/catalog aggregate integration,
HTTP/MFA/role policies, managed translation catalog and central route contracts.

During verification, fixed a route-catalog omission without changing URLs,
microsecond receipt timestamp normalization, report counts after author-deleted
review recreation, and isolation of two test HttpContextAccessor fixtures.
Earlier failed artifacts are retained for traceability; the final run is green.

Local evidence root (outside Git):
`C:/Users/mirvaleh.ibrahimli/Documents/Codex/2026-07-20/dem/tmp/restaurant-reviews-146`.
`full-final/reviews-full.trx` is the final native result;
`pg-final/performance.trx` and `pg-http-final/performance.trx` together contain
the nine distinct new PostgreSQL scenarios. These are overlapping focused runs,
not nine plus the raw per-run counts. No commit/push/deployment was performed.

## Independent Code Review — 2026-12-17

One P2 defect was confirmed and corrected within this package. The positional
request records previously accepted omitted expectedVersion/liked/restricted
as CLR defaults (0/false). A malformed moderation request without restricted
returned HTTP200 and removed an existing visit restriction. A like request
without liked also returned HTTP200. Missing create expectedVersion reached
business processing rather than being rejected at binding (HTTP409 in the
initial reproduction fixture).

All seven review request DTOs now mark their required JSON properties with
JsonRequired. Optional comment remains optional. Explicit initial version0,
liked=false and restricted=false remain valid; global serializer options,
existing endpoints, controller permissions and business rules are unchanged.
Three HTTP regressions reject omitted fields with400 and verify no unintended
review/reaction/restriction mutation. Initial red artifact:3fail/0pass; final
regressions:3pass. The final create test uses a fresh eligible visit and asserts
that no review or receipt was created.

Independent final verification, from the current source:
- Release solution build:0warnings/0errors.
- Full serial suite:2789passed/0failed/346environment-skipped,3135total.
  This does not establish default-parallel CI stability.
- Focus with authorization policy tests:65passed/0failed/10skipped without PG.
- Separate isolated PG focus:59passed/0failed/0skipped, including nine new
  review PG scenarios and one existing customer-closure/history PG scenario.
  These runs overlap and are not additive coverage counts.
- Frontend TypeScript/Vite:PASS, existing SignalR annotation/large-chunk warnings.
  19mapper+111API/receipt/privacy/role/storage/Int64 contract checks,190built-app
  mock-HTTP browser checks/51screenshots,81controlled-component checks/18screenshots,
  and existing profile regression (AZ/EN/RU,roles,six viewports) passed.
- 3435i18n key/placeholder checks;103feature keys/309values exactly match frontend,
  backend central resource and handoff. Diff whitespace checks passed.

No further frontend source fix was required. Controller audience/permission,
service live authorization after locks, visit restriction/recreation, UUID replay,
independent versions, transaction rollback and public projection were reviewed.
No additional confirmed open finding remains in this review.

Evidence/report and frozen147-file allowlist:
C:/Users/mirvaleh.ibrahimli/Documents/Codex/2026-12-07/code-review/outputs/restaurant-reviews-146-review.md
C:/Users/mirvaleh.ibrahimli/Documents/Codex/2026-12-07/code-review/outputs/restaurant-reviews-146-review-manifest.json

The review used only its own two GUID loopback PG clusters; both were stopped
and their data directories removed. No user/live DB or API was used. Synthetic
HTTP authentication/MFA and mocked frontend HTTP are not production JWT proof
or combined real browser+backend+DB E2E. No physical-device/native-screen-reader
verification, external-provider or bank certification is claimed. The protected
AlertRelay/Properties directory was not inspected, hashed or modified. Other
frontend checkouts were untouched. No staging, commit, push, merge or deploy.
