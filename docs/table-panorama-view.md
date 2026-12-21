# Table Panorama Backend

## Scope and ownership

- Branch: `feat/table-panorama-view`.
- Base/HEAD: `d0ab29519ce2ef70387ff4c4049951bbb1848798` (updated dev).
- No staging, commit, push, merge, deploy, production writes, cloud uploads or Trello changes.
- Earlier #104 work is preserved. The pre-existing AlertRelay/Properties directory was not read or edited.
- Frontend owns its separate implementation; no frontend or approved UX files were edited here.

## Business boundary

Restaurant enablement defaults to false, version 1. Only a live global PlatformAdmin with permission 36 can manage it.
Manager reads require the actual selected Manager profile, matching restaurant, current assignment, ViewRestaurantInfo and
existing active/public-contract eligibility. An Owner profile itself gains no permission. A legitimate Manager profile
on an Owner account follows existing multi-profile rules. Admin impersonation as Manager is rejected.

Each existing table has an independent current binding and monotonically increasing version. No binding means version 0.
Disabling a restaurant hides public metadata and media without deleting bindings/files. Re-enabling restores visibility.
Explicit delete clears only the chosen table and retains its version tombstone. Zero media does not prevent enablement.
Normal photos, availability, reservations, payments, stock and preselection are unchanged.

## API contract

All paths use the existing v1 API. DTOs are in Application/DTOs/TablePanorama; route constants in TablePanoramaRoutes.

| Method | Path | Contract |
| --- | --- | --- |
| GET | /api/v1/admin/restaurants/{rid}/table-panoramas | Authoritative admin context, table IDs/names/status and upload policy |
| GET | /api/v1/manager/restaurants/{rid}/table-panoramas | Own restaurant read-only context; canManage false, uploadPolicy null |
| GET | /api/v1/restaurants/{rid}/table-panoramas | Public eligible metadata; items empty when disabled |
| PUT | Admin context path + /setting | requestId, expectedVersion, enabled |
| PUT | Admin context path + /{tid} | requestId, expectedVersion, imageFileId |
| DELETE | Admin context path + /{tid} | JSON requestId, expectedVersion |
| GET | Admin context path + /operations/{requestId} | Actor-scoped immutable applied result |
| GET | /api/v1/restaurants/{rid}/tables/{tid}/panorama/{version} | Flag/eligibility/current-version guarded public bytes |
| GET | Admin/manager context path + /{tid}/{version}/image | Current stored bytes, including while restaurant flag is off |

UUIDs bind actor, restaurant, table, kind and canonical request values. Same UUID/body replays the historical result;
changed body conflicts. Stale expectedVersion conflicts. Current context is separate from historical receipt.
A true state change increments version; same-state no-op keeps the version but records one receipt/audit.
Deleting a never-bound empty table returns version 0 without creating a binding.
Unknown results require same-intent lookup, not a fresh UUID or blind retry.

Missing lookup code: TablePanoramaRequestNotFound.
Other feature codes: TablePanoramaInvalid, TablePanoramaChanged, TablePanoramaNotFound,
TablePanoramaRequestConflict, TablePanoramaProjectionInvalid.

## Media and safety

Use existing singular POST /api/v1/file/upload, multipart File and FileTypeId=9.
This is a private, admin-only purpose. Existing generic upload has no operation UUID:
an unknown upload is an unknown artifact, not a successful table attachment. No automatic duplicate upload/attach is implied.

Allowed prepared input: single-frame JPEG/PNG/WebP, equirectangular 2:1; metadata is stripped and resolution preserved.
The seeded 10 MiB bound matches existing standard image upload policy, not the prototype asset size.
Dimension/pixel/queue/concurrency limits reuse the same ImageProcessing singleton and semaphore:
defaults 12000 dimension, 24000000 pixels, 2 concurrent jobs and 5-second queue timeout; actual values are exposed in policy.
Ordinary image optimization being disabled cannot bypass panorama validation.
Decoder geometry validation cannot certify that a photograph genuinely covers all 360 degrees.

Storage tokens/raw URLs are never in context/receipts. Attached panoramas are blocked from generic file reads, reattachment,
public token reads, file-type promotion and ordinary deletion. FileAccessUrlService never generates a public URL for type 9.
Dedicated image reads recheck authorization, restaurant flag/eligibility and current file/version after storage returns.
Responses use no-store/private/nosniff. Already downloaded bytes cannot be recalled.

Uses existing private object-storage convention. A live bucket ACL/provider integration was not inspected or changed;
private bucket policy remains a deployment prerequisite. Tests use synthetic storage, not a real provider.

## Transactions, cleanup and migration

Image inspection/storage I/O occurs before mutation transactions. Writes lock actor, restaurant schedule and actual table;
file attachment also locks the file row and rechecks owner/type/token/size/extension and attachability.
A transaction atomically persists binding/settings, receipt and audit. Audit failure rolls back replacement and receipt.
The table lock is FOR NO KEY UPDATE, compatible with normal FK key-share reads.
Current file IDs are unique across table bindings.

Replace/delete do not synchronously delete old cloud objects. Unattached artifacts use existing cleanup
(default 24-hour TTL, hourly sweep; deployment configuration can differ). Bound files are excluded from cleanup.

Local migration AddTablePanoramas adds two restaurant fields, two ops tables, private file type 9 and admin-only permission 36.
It contains geometry/version checks, a unique current-file index, immutable receipt trigger and a non-empty-data Down guard.
It was generated from Release without connecting to a DB, and was NOT applied to any live DB.
PostgreSQL tests use EnsureCreated plus targeted migration SQL checks; this is not a full production upgrade rehearsal.
Snapshot retains original existing line endings; only task model additions remain.

## Verification

- Release solution build: passed, 0 warnings and 0 errors.
- Initial focused native/image/PG/HTTP suite: 77 passed, 0 failed, 0 skipped.
- Related regression suite: 395 passed, 0 failed, 0 skipped (3m59s).
  Includes panorama, ordinary image upload, campaigns, feedback, announcement presentation, public catalog,
  preselection and order conversion.
- Final expanded focused verification: 89 passed, 0 failed, 0 skipped (1m18s), on final runtime source.
  Covers no-op receipts, distinct-admin race, MFA/profile denial, rollback, DB NULL geometry/version checks,
  singleton sharing and localization as well as existing upload/image behavior.
- Broad regression preceded the final equivalent manager-read cleanup and policy case normalization;
  the final focused suite re-exercised all changed panorama paths. The two suite totals overlap.
- git diff --check: clean after generated-file newline repair.
- Localization: 77 frontend UI keys (231 AZ/EN/RU values) copied exactly, plus 6 API errors per language.
- Evidence is outside the repo under dem/tmp/backend-performance/table-panorama-*.

The HTTP tests run real loopback Kestrel/MVC, permissions/MFA middleware, repositories and PostgreSQL transactions.
Authentication actors and object storage are synthetic; no real accounts, SMTP, push or cloud mutations are used.
Frontend mocked-HTTP/WebGL proof is separate. Combined real browser + backend + cloud E2E and physical phone testing
are not claimed. No production panorama records or demo seeds were created.

## Post-review P2 fixes

The independent review found that generic downloads of unattached type-9 files checked live authorization only before
storage. This follow-up adds a panorama-only post-storage check to DownloadFileQueryHandler: a fresh no-tracking query
must still find the same private type/token, the file must remain unattached, and the actual admin session/permission
must still be valid. Cancellation is checked before and after this validation. Ordinary file types keep their prior
flow; no transaction or row lock is held during storage I/O. Dedicated panorama image reads retain their existing guards.

Eight deterministic real-PG regression cases hold the storage task while an independent connection revokes session or
permission, attaches/deletes/retypes/replaces the file, or the caller cancels. Before the runtime fix, seven denial cases
failed and the healthy control passed. On the fixed source, the focused panorama/image/file-security suite passed
59/59, with zero failures/skips (29 actual isolated-PG cases and 30 native/unit/contract cases). Release solution build:
zero warnings/errors. Both owned red/green GUID loopback clusters were stopped. Evidence is external under
dem/tmp/table-panorama-view-p2-fix/{red,green}/performance.trx.

The paired frontend fix distinguishes stable account/session/authorization identity from ordinary credential refresh.
No API/DTO, upload UUID policy, stored operation key/body, schema, permission or cleanup policy changed. This follow-up
does not claim a full repository suite, live JWT/cloud/bucket test or combined browser/backend E2E. Source remains
uncommitted; no staging, push, merge, deploy or live mutation occurred.
