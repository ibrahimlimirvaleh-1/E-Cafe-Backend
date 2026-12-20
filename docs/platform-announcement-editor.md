# Platform Announcement Editor

## Scope

Additive image and localized CTA support for the approved three-section platform announcement editor. Existing audience, internal-path, translation, MFA, session, expiry, draft/publish and version rules remain authoritative. This is not restaurant campaign delivery or a new notification channel.

Branch base: `c3117c5e2b6f93ba0d7bd11db6f3c312790af57f`.

## Contract

- Existing announcement routes and constructor fields are unchanged.
- Write `imageFileId`: omitted preserves an existing image, explicit null clears it, a positive ID attaches the current uploader's own unattached private TemporaryUpload image. Create without an image is valid.
- Each text's `buttonLabel`: omitted preserves the stored label; null/whitespace clears the custom label; nonblank trimmed plain text without control characters is stored. Maximum 120 uses the existing title bound. It is optional independently in each language. Null means the existing localized Open action, not another language's custom label. Existing title/body multiline rules are unchanged.
- Admin rows append nullable `imageFileId` and `imageUrl`; texts append nullable `buttonLabel`.
- Recipient cards append nullable localized `buttonLabel` and protected `imageUrl`; no raw storage URL, token or file ID is returned there.
- Capabilities append `maximumButtonLabelLength` and nullable `image` with `fileTypeId`, `maximumBytes`, `extensions`, `contentTypes`. Image policy is the intersection of existing private TemporaryUpload policy and supported image formats; extension/MIME metadata is normalized to lowercase without changing the allowed set. Missing/unsafe policy disables image capability only, not text authoring.
- Upload reuses the existing singular `POST /api/v1/file/upload` with File and FileTypeId. No plural upload alias exists. The confirmed response ID must be obtained before saving the announcement.
- Images use authenticated binary GET `/api/v1/admin/announcements/{id}/image?version={version}` or `/api/v1/announcements/{id}/image?version={version}`. Frontend uses a scoped authenticated blob request, not a public storage URL. Responses are private/no-store/nosniff. Acknowledging a card does not prevent its image from loading.

## Security And Persistence

Private image ownership and file-row locking follow existing attachment conventions. Attached images cannot be reused, removed by orphan cleanup, read via generic download/metadata/public-token paths, or promoted to a public file type. Permission, session, publication, recipient scope, version and image association are rechecked after storage reads. Actual MIME, length and file signature use existing validation before returning bytes.

The migration adds nullable ImageFileId and ButtonLabel plus the restrictive file FK/index, with no seed rewrites. Existing rows remain text-only with default CTA labels. Down refuses to destroy populated presentation fields and requires an explicit data-migration decision. No migration has been applied to a live database.

Old request JSON omitting the new fields preserves them. No UUID/idempotency API has been invented for create: existing client unknown-result recovery must prevent blind retries and must not treat matching content as proof of the original operation. Update/publish versions and unpublish-first remain unchanged.

## Localization

50 new `ui.announcementEditor.*` keys match the frontend handoff exactly in AZ/EN/RU. All 67 prior announcement keys remain unchanged. Runtime TextLocalizer tests cover all 150 new values and placeholder rendering. No published custom translation release is overwritten by this source update.

## Verification Boundaries

Release build and targeted tests use local source. PostgreSQL tests create GUID databases in a fresh dedicated loopback cluster and close it afterward. Controller tests exercise real MVC/permissions/MFA middleware and repositories, but authentication/MFA adapters and object storage are synthetic. Migration Up/Down SQL is exercised in isolated PostgreSQL; fixture creation itself uses EnsureCreated, not a claim that the full historical production migration chain was rerun.

Frontend built-app browser tests and their results are owned by the existing Frontend chat. A combined real-browser/backend/object-storage E2E or production rollout is not claimed here. Commit, push, merge, deploy and production data changes were not performed.

An expanded 622-case run lost its terminal session before a TRX/final result was produced. That run is not counted as passed. Its existing opt-in D real-browser case was skipped because no frontend bridge was configured. Subsequent bounded runs, with their own completed TRX files, are the authoritative results.

## Final Results

- Release solution build: 0 warnings, 0 errors.
- Exact final announcement/editor/MFA/file-security/campaign/localization package: 317 passed, 0 failed, 0 skipped. Includes 66 new presentation/policy/localization cases, real MVC omitted-field binding, parallel private attachment, stale version protection, and session/permission/unpublish changes during storage reads.
- Separate conversion/refund/stock-policy/file-upload regression package: 126 passed, 0 failed, 0 skipped. Includes real ConversionPg and refund PostgreSQL scenarios, not an opt-in browser bridge.
- 443 distinct cases across those two completed packages; no duplicate counting.
- Final source resource equals all 150 frontend handoff values; all 201 prior values are unchanged. Runtime localization and placeholder interpolation are tested.
- `git diff --check` passes; index is empty; HEAD remains the branch base; protected local AlertRelay/Properties directory is untouched.
- Test artifacts outside Git: `Documents/Codex/2026-07-20/dem/tmp/platform-announcement-editor/pg-final-317/performance.trx` and `pg-core-regressions/performance.trx`. Both owned clusters have completed stop logs.
- Exact task path/hash manifest outside Git: `Documents/Codex/2026-07-20/dem/work/platform-announcement-editor/backend-manifest.json`.

These are scoped regression results, not a claim that the whole repository test suite or combined browser/backend/object-storage E2E passed. The incomplete expanded run remains explicitly excluded.
