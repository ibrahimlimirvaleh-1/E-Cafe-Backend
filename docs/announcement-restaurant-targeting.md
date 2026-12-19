# Announcement Restaurant Targeting And Internal Links

## Scope

Platform product announcements, not restaurant campaigns. Only the existing real
platform administrator, ManageProductAnnouncements permission and verified MFA
session may manage announcements or read the new management metadata.
No permissions, role definitions, financial flows or notification channels change.

New branch: `feat/announcement-restaurant-targeting`.
Base: `1ef8ad1daa7a04a9540e73ed638245eca2b0c6d3`.

## Contract

Existing POST/PUT `/api/v1/admin/announcements` gains nullable `restaurantId` and
`targetPath`. New editor requests use `destination: "InternalLink"`, a nonempty
unique subset of role IDs 1..6 and a valid internal path. Existing texts,
expiresAtUtc, expectedVersion, draft-only edits, publication validation and audit
rules are unchanged. Admin records and pending cards return both added fields.
Batch `restaurantId` remains the actor's selected profile, not the event's scope.

- GET `/api/v1/admin/announcements/capabilities`: roleIds,
  maximumTargetPathLength=2048, maximumTitleLength=120, maximumBodyLength=600.
- GET `/api/v1/admin/announcements/restaurants?search=&afterId=`: items {id,name},
  hasMore and nextAfterId. Active, nondeleted restaurants; ID ascending, 30 rows
  per page, optional trimmed search of at most 120 characters. No implicit public
  contract or customer history requirement. Uses scalar projections, not graphs.
- GET `/api/v1/admin/announcements/restaurants/{restaurantId}`: exact active
  selection, or 404. A missing/inactive selection is never replaced automatically.
- Existing legacy destinations metadata remains available for compatibility.
- Existing acknowledge endpoint still returns 204, with no response body.

Existing AnnouncementInvalid (400), AnnouncementNotFound (404),
AnnouncementChanged (409) and authentication/authorization errors remain in use.

## Audience

For InternalLink announcements, a selected customer role means all valid signed-in
customer profiles, with no restaurant visit, reservation or assignment requirement.
This includes customer accounts that also have staff assignments when using their
customer profile. Role 1 is the platform administrator, independent of restaurant
assignment. Staff roles 2/3/4/6 require the validated active profile to match the
target restaurant. Null restaurantId means site-wide, for the selected roles.
Inactive/deleted targeted restaurants are excluded and cannot be published.

Audience filtering occurs in SQL before batch Take/HasMore. Acknowledgement
revalidates the live actor/profile and the same target boundary. Receipts remain
user + role + announcement + version: changing restaurant profile does not reset
seen state. Existing receipts can still be replayed after unpublication.

Legacy destinations retain their role/permission policy and account-deletion
restriction. Legacy records keep null fields and are not rewritten. New internal
links do not grant access to the destination page or its APIs.

## Internal Path Safety

Single leading slash; at most 2048 UTF-16 characters. No external/protocol-relative
URL, raw or decoded whitespace/control/backslash, malformed percent escape,
double encoding, decoded network prefix or dot segments. Raw and once-decoded
U+FEFF (BOM) are rejected, matching the frontend parser. A fixed-origin URI check
must stay on the same origin. Query/fragment values containing external schemes
or protocol-relative redirects are rejected. Encoded spaces and literal encoded
percent signs are deliberately unsupported. Normal internal query/hash paths and
UTF-8 product/page names are supported. Navigation uses the original validated
path, not a decoded/normalized replacement. No per-feature route allowlist exists.

## Persistence And Recovery

Migration `20261218203551_AnnouncementRestaurantTargets` adds nullable RestaurantId
and TargetPath, a restrictive restaurant FK and its index. It does not rewrite
texts, roles, publications, receipts or existing users. Down migration refuses
lossy rollback when any new target data exists. No migration was run on live data.

Create retains the existing non-idempotent contract: there is no new request UUID
or outcome lookup endpoint. The frontend must preserve/freeze an uncertain draft,
inspect saved records and avoid blind create retry. Selecting an existing server
record manually is not proof that the uncertain request created that record.
Update/publication recovery uses current server version/state and explicit review;
no automatic overwrite or replay is introduced.

## Verification

Release solution build: zero warnings/errors. Focused PostgreSQL and HTTP suite
uses an isolated loopback cluster and per-test GUID databases, not production.
Includes all existing announcement lifecycle/race/rollback/receipt tests, new
four-staff-role target filtering, unaffiliated customers, inactive restaurants,
bounded picker, migration preservation/loss guard, path validation, real MVC/PG
serialization, actual permission and MFA middleware with synthetic providers.

18 new localization keys / 54 AZ/EN/RU values match the frontend handoff exactly;
all 49 previous UI keys remain unchanged. Runtime localization and placeholder
rendering are covered. Actual previously published custom translation releases
are not automatically rewritten.

Final execution result and source hashes are recorded in the external task
manifest under the shared workspace. Frontend uses the same DTOs and mirrored
path policy; its built-app mocked browser proof is separate from backend HTTP/PG
proof. A combined real browser-to-backend E2E or live deployment is not claimed.

No staging, commit, push, merge, deployment or production API/DB mutation.
The protected local AlertRelay Properties directory is untouched.

## Review Follow-Up

Release build passed with zero warnings/errors. The focused announcement,
AdminMfaTests and LocalizationStructureTests suite passed 150 tests with zero
failures or skips in a fresh isolated PostgreSQL cluster, which was stopped after
the run. Proof: shared workspace tmp/announcement-restaurant-targeting/pg-followup/performance.trx.

The server now explicitly rejects raw and encoded BOM paths, including query and
fragment variants. The real HTTP/PostgreSQL test asserts 400 responses leave only
the original draft seed, then creates, publishes and reads a valid UTF-8 path
without decoding or rewriting the stored value. Ordinary UTF-8 path, query and
fragment variants remain accepted. Namespace, record constructors, optional
defaults and JSON property contracts are unchanged after moving the eight touched
DTO records from ProductAnnouncementDtos.cs into their matching type files.

The initial 26-path author manifest and 41-path review snapshot are retained as
historical evidence. The follow-up manifest explicitly records the deleted grouped
DTO file and eight new type paths; a deleted path has no file hash. This change
does not add a migration, role, permission, API field or localization key. The
frontend owner coordinates the combined follow-up submission to the existing Code
Review chat after both source packages are frozen; no parallel review is started.
