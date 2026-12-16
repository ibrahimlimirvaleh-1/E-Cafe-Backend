# Restaurant campaigns (#105)

## Scope

The approved surface is a Campaigns section in the restaurant profile, not a
login popup or platform product announcement. A manager with a live, selected
manager assignment may manage only that restaurant. Owner/admin roles do not
gain campaign management merely by having their global role.

The user separately approved manual publication: create a draft, publish it,
edit it, and unpublish it. Unpublishing retains the management record. There is
no expiry, scheduler, archive/delete endpoint, notification delivery, automatic
discount, coupon, reservation/payment/deposit mutation, or global advertisement.
Campaign text is plain text, not HTML. Text-only campaigns are supported without
placeholder pictures.

## API

All paths below start with `/api/v1`. JSON uses camelCase. Responses are no-store.

Manager, selected role 3, own restaurant, live session, `EditRestaurantInfo`:

- `GET /restaurants/{restaurantId}/campaigns?beforeId=...`
- `POST /restaurants/{restaurantId}/campaigns`
- `GET /restaurants/{restaurantId}/campaigns/{campaignId}`
- `PUT /restaurants/{restaurantId}/campaigns/{campaignId}`
- `POST /restaurants/{restaurantId}/campaigns/{campaignId}/publish`
- `POST /restaurants/{restaurantId}/campaigns/{campaignId}/unpublish`
- `GET /restaurants/{restaurantId}/campaigns/by-request/{requestId}`
- `GET /restaurants/{restaurantId}/campaigns/{campaignId}/image`

Public, only the profile's existing active restaurant/active contract boundary:

- `GET /public/restaurants/{restaurantId}/campaigns?beforeId=...`
- `GET /public/restaurants/{restaurantId}/campaigns/{campaignId}/image`

Public eligibility reuses the existing profile semantics; it does not introduce
a different date/contract-expiry rule. Both collections use descending ID keyset
pagination, fixed 30 rows, with `{items, hasMore, nextBeforeId}`. The manager
collection additionally returns `limits: {titleMaxLength:120, bodyMaxLength:600}`,
matching the existing announcement technical text limits. These are not campaign
business dates or a limit on the number of publications.

Create body: `{requestId:UUID,title,body,imageFileId:null|positiveInt}`. Only a
draft is created. Update body: `{expectedVersion,title,body,imageFileId}`.
Publication body: `{expectedVersion}`. Title/body are trimmed and nonempty.
Control characters in titles are rejected; body permits line breaks and tabs.
An update of a published campaign applies atomically and remains published.

Manager response: `{id,restaurantId,title,body,imageFileId,imageUrl,isPublished,
version,createdAt,updatedAt,publishedAt}`. Dates are explicit UTC ISO timestamps;
optional dates are null. Public cards contain only `{id,restaurantId,title,body,
imageUrl,publishedAt}`, never author, request fingerprint, upload ID or token.

Errors: `CampaignInvalid` (400), `CampaignNotFound` (404), `CampaignChanged`
(409), `CampaignRequestConflict` (409), existing `AccessDenied` (403),
`SessionInvalid` (401), and `FileNotFoundOrAlreadyAttached` (409).

## Writes and Recovery

Creation requires a stable UUID. The restaurant/request unique index and existing
restaurant transaction lock prevent concurrent duplicate creation. A SHA-256
fingerprint binds the UUID to the original normalized title/body/image ID.
The same request returns the existing current record, including after later
edits; changed create details with that UUID conflict. By-request lookup enables
recovery after transport uncertainty without a second UUID or fake success.

Updates and publication require the current version. An actual state change
increments it; a no-op publish/unpublish does not create a second audit. A stale
request conflicts and must be reviewed after GET, not blindly overwritten.
The server also uses an EF concurrency token. Account and restaurant locks are
followed by a fresh role/session/permission/eligibility check. Campaign persistence
and the existing audit outbox share the same transaction. Audit metadata contains
IDs, version and selected role, not body text or file tokens.

## Images

Use the existing multipart `/files/upload` with default private TemporaryUpload
type 8. Existing upload MIME/signature/decoder/size validation applies. Attachment
also checks the uploader, private type, supported image extension, size up to the
existing 10 MB image/upload limit, and whether the file is unattached. A campaign
may be text-only; a previously attached image may remain unchanged by another
authorized manager of the same restaurant, but a replacement must be that
manager's own unattached upload. Null explicitly removes the image.

Images remain private type 8. Responses expose scoped image routes, never raw
storage tokens or permanent public URLs. Public delivery requires current
publication and restaurant eligibility, checked again after storage I/O. Manager
delivery and generic private file access require a live own-manager profile.
The UI fetches manager images with authenticated requests and renders a local
blob URL. Public image responses are no-store and nosniff. Previously downloaded
bytes cannot be revoked from a client's own device.

File usage queries include campaigns, preventing reuse and normal unattached-file
cleanup/deletion while bound. A row lock and unique image binding protect competing
campaign attachments. The same file-row lock coordinates manual deletion and
cleanup; cleanup re-reads eligibility in a separate scope/transaction per file
rather than trusting an old candidate batch. Removing/replacing an image leaves the old private upload
to the existing cleanup lifecycle; this feature does not start cleanup.

## Persistence and Testing

Migration `20261215193518_AddRestaurantCampaigns` adds only
`core.restaurant_campaigns`, its restrictive foreign keys, unique request/image
indexes, version token and publication consistency constraints. No demo campaigns
or real production migrations are executed by this task. The model snapshot keeps
unrelated original content and line endings.

Focused tests include text-only lifecycle, normalization, invalid payloads,
own/foreign tenant and actual selected roles, live permission/session changes,
private images, upload reuse/cleanup guards, late image suppression, keyset paging,
central AZ/EN/RU errors, and in-process MVC contract/authorization behavior.
The MVC host uses a synthetic authentication scheme, synthetic storage and a test
contract adapter; business service and permission handlers remain real. This is
not production JWT, object-storage integration, or combined browser E2E proof.

PostgreSQL tests create and dispose only GUID-named test databases on a dedicated
loopback/non-default-port cluster. They cover concurrent same-request creates,
same-version edits, duplicate image attachment, audit rollback, post-lock session
revocation, competing attachment/delete/cleanup, migration Up/Down and snapshot/model consistency. They do not use
production connection settings. Wider external integration tests retain their
environment-based skips; final results are reported separately after completion.

## Verified Results

- Full serial backend regression: 2,597 passed, zero failed, 310 environment-based
  integration skips. Report: local `tmp/campaign105-tests/campaign105-resumed-final.trx`.
- Final campaign, file security, upload and localization checks: 123 passed, zero
  failed/skipped. This targeted run includes the final defensive change keeping
  the retired-payment-receipt denial ahead of campaign navigation checks; the full
  serial run above started before that small guard-order change.
- Eight isolated PostgreSQL campaign tests passed separately: replay uniqueness,
  edit concurrency, audit rollback, image binding, post-lock authorization,
  migration/snapshot consistency, and both attachment-vs-delete/cleanup outcomes.
  The fixture databases were dropped and the owned local cluster was stopped.
- All 50 UI handoff keys are an exact AZ/EN/RU match to the frontend handoff;
  placeholder and bootstrap catalog tests passed. Campaign content itself is
  author-supplied plain text, not automatically translated.

The optional live storage/production JWT and combined real browser/backend E2E
integrations were not exercised. In-process MVC, PostgreSQL tests and frontend
mock-API browser checks are separate evidence, not a claim of production rollout.
No commit, push, merge, deployment, production data mutation or Trello change was
performed. The unrelated local AlertRelay Properties directory was left untouched.

## Independent Code Review — 2026-12-16

Two P2 findings were independently reproduced and fixed. First, standalone publish/unpublish recovery did not GET the affected campaign, leaving a stale confirmation/version. Recovery now retains the attempted campaign ID even when Cancel closes the confirmation; Check only GETs the current record, retires the old confirmation and asks the manager to review current state. Browser regressions cover lost response before and after persistence and version conflict, including Cancel before Check; no blind publication POST is replayed.

Second, a legacy generic attachment could read an unattached upload before a campaign committed, then promote that campaign's private type8 image to a public file type. A real PostgreSQL expected-red test reproduced the promotion. All four DbContext SaveChanges overloads now protect actual existing-file type changes: file IDs are locked in deterministic order, campaign binding is read fresh, and the check and write share the caller transaction or a locally owned transaction. A bound image fails with the existing FileNotFoundOrAlreadyAttached code. Ordinary upload/unchanged-type metadata writes do not start this extra transaction. Tests cover both winning orders, stale generic reads and all four save overloads. No schema/API/business lifecycle change was introduced by this fix.

Named manager/public components and fixture transaction/authentication helpers were separated into their own files. Existing public/manager role, tenant, account/session, active contract, permission and post-lock authorization checks remain; campaign plus audit writes remain atomic. Creation UUID/fingerprint replay, optimistic version checks, draft-private image delivery, post-storage publication recheck and file cleanup/delete locks were reviewed. Public pages remain unpaged-profile integration plus descending-ID cursor campaign pages, not a login popup or financial/discount feature.

Independent final evidence: Release solution build0warning/0error; complete SERIAL backend 2602pass/0fail/312environment skips; isolated PostgreSQL/file/route focus93pass/0fail/0skip (10 actual campaign PG cases). These suites overlap. The real PG focus preceded import/indent-only helper cleanup; final full/build cover those helper changes too. Frontend 1770contract/auth assertions,164mock-browser assertions/22screenshots,TS/Vite/lint(typecheck),3221i18nkeys and150exact AZ/EN/RU backend/frontend handoff values passed. Existing Vite PURE/chunk warnings remain. Desktop manager and mobile RU screenshots were visually inspected; fixture imagery/content are synthetic.

Expected-red failures were kept separately (one real PG privacy race and browser recovery timeout); temporary compile errors during helper extraction were corrected before the final build. Two initially mistyped script paths did not execute tests and were rerun using the correct auth/i18n scripts. No failed/interrupted attempt is counted as a pass.

Only new owned GUID PG16 clusters on127.0.0.1:16845 were used, with per-test GUID databases; each cluster was stopped in finally and retained stopped as review evidence. No user/production DB, real storage/JWT, bank, deploy or combined real frontend/backend E2E was exercised. Serial success is not evidence for default-parallel CI stability. Unrelated AlertRelay/Properties contents were never read, changed or staged. Main Desktop frontend and old D worktree's three changes were preserved. No stage/commit/push/merge/deploy was performed; post-review human approval is required. Exact final paths/hashes are in Code Review outputs/campaign105-review-manifest.json.
