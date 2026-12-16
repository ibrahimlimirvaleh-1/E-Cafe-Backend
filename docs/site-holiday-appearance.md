# Platform holiday appearance

## Scope

The confirmed 16-preset design is implemented as a manual, global platform-admin setting. This is not a restaurant campaign, discount, notification or automatic holiday calendar. No dates, scheduler, arbitrary scripts, HTML, remote URLs, file uploads or visitor-tracking fields are accepted.

Current review checkout: `C:/Users/mirvaleh.ibrahimli/Desktop/E-Cafe-Backend`. The original implementation worktree is preserved.
Branch: `feat/holiday-theme-admin-local`, base `eeb489243472758dd3179ecc94619826bee643c7` (updated dev including #206).
The unrelated local AlertRelay Properties folder is excluded; its contents are not read, hashed, changed or staged.

## Authorization and persistence

- Admin GET/PUT require both `HasPermission(PermissionCode.ManageSiteAppearance)` and the enum-based `RequireRole(RoleCode.SuperAdmin)` audience guard. Only an authenticated real global SuperAdmin (role 1) with the live permission can read or save the setting. Both the JWT global role and the active database role must match. Account activity, session version and the live device session are checked; an explicitly selected role must also be 1.
- Owner/manager/customer/staff roles and forged active-role headers do not grant access. No generic admin-role group or new owner/manager permission is used.
- Existing `AdminMfaMiddleware` still covers these new business routes. No MFA/auth exception was added.
- Save acquires the actor's existing user lock, then a dedicated singleton advisory lock, and rechecks live authorization after waiting. The current role-permission grant is re-read after the lock wait as well. The setting and its audit record share one transaction. Expected revision and the EF concurrency token prevent a stale second writer from overwriting the first.
- `platform.site_holiday_settings` is one row (ID 1), with enabled, preset key, positive revision, update timestamp and actor FK. Check constraints enforce singleton identity and the closed preset list.
- Missing configuration reads as confirmed default off, revision 0, without inserting anything. A disabled saved choice may retain its preset for the admin's next edit; public effective state always strips that disabled key.
- Migration `20261216140654_AddSiteHolidaySetting` creates the table only. It inserts no active demonstration/default row and does not overwrite a real setting. The prototype's open Qurban draft is not seeded.

## API

Admin `GET /api/v1/platform/appearance/holiday`:

```json
{"enabled":false,"presetKey":null,"revision":0,"updatedAt":null,"presetKeys":["newyear","novruz","ramazan","qurban","womens_day","victory_may","independence","national_salvation","armed_forces","sovereignty","independence_restoration","victory_november","flag_day","constitution","national_revival","solidarity"]}
```

`PUT` same path: `{enabled:boolean,presetKey:string|null,expectedRevision:integer>=0}`. All three JSON fields are required. Enabled requires a known key; disabled permits null or a known key. Keys are exact and case-sensitive, not trimmed aliases. A matching-revision no-op returns the stored revision without another audit. A transport-unknown result requires explicit GET reconciliation, not automatic replay. Body limit is 1024 bytes.

Errors: `SiteHolidayInvalid` (400, code 5166), `SiteHolidayChanged` (409, 5167), existing `SessionInvalid` (401) and `AccessDenied` (403). Admin reads never disguise failures as a saved off value. Responses are no-store.

Anonymous `GET /api/v1/public/appearance/holiday` returns only:

```json
{"enabled":true,"presetKey":"newyear","revision":1,"freshness":"current"}
```

Freshness is `current`, `stale`, or `unavailable`. Current/stale revisions are nonnegative integers. Unavailable is `{enabled:false,presetKey:null,revision:null,freshness:"unavailable"}`, not a claimed authoritative new off revision. No actor, timestamp, audit identity, permission or full admin catalog is public.

## Optional public read behavior

The singleton in-memory cache has a 30-second fresh period, a maximum five-minute last-verified age, a ten-second failed-read cooldown, single-flight refresh and a two-second optional-read timeout. Known DB/transient/invalid-setting failures return bounded stale data or unavailable HTTP 200. Caller cancellation is preserved and programming errors are not indiscriminately swallowed.

Successful saves update this process's cache only after commit. Revision/generation checks prevent a delayed old read or failure from replacing or stale-marking a newer committed write. Other app instances refresh through bounded reads; no Redis dependency or global unauthenticated hub is introduced.

The frontend revalidates only while the catalog is visible (60-second interval), on eligible focus/visibility changes and on same-origin post-save BroadcastChannel hints. Zero-latency propagation to every browser is not promised. Stale/unavailable responses must not renew the client's last-verified timestamp. A client with no verified history may safely show the standard view. The main catalog/reservation/auth/payment flows do not depend on a successful holiday read.

Public presets reference only bundled frontend assets/effects. Visitor pause and reduced-motion preferences remain stronger than an admin's enabled setting. No overlay is added to admin, workspace, authentication, connection-error or payment screens.

## Verification boundary

- Release build passed with zero warnings/errors.
- Final focused tests: 151 passed, zero failed/skipped, covering holiday service/cache/MVC/MFA, real permission policy and cache fallback, central routes, and nine isolated real PostgreSQL cases.
- Coverage includes all 16 keys; unknown/executable input; actual role vs forged selected profile; inactive/revoked/version-stale sessions; existing MFA middleware; default-off/no-read-write; public safe projection; explicit disable; no-op/stale revision; separate-instance persistence; two different concurrent admins; post-save rollback of setting and audit; lock-wait authorization recheck; EF token and DB constraints; migration up/down/model parity; bounded stale/cooldown/single-flight; caller cancellation; late-read/failure races.
- Final PostgreSQL verification used a new GUID-owned loopback cluster on nondefault port 16917 and disposable test databases only. It is stopped, not deleted. No live server, actual configuration activation, email, push, payment, stock or reservation mutation occurred.
- AZ/EN/RU UI handoff currently contains 74 keys, mirrored exactly in the backend bootstrap catalog. API error messages also have three-language entries.
- Final full serial regression after the controller authorization change: 2730 passed, zero failed, 331 environment-dependent tests skipped. Nine relevant real PostgreSQL cases ran separately with no skips as part of the 151-case focus package. Remaining external-service cases were not executed in this environment.
- Frontend browser/layout/motion checks are reported in the existing Frontend chat; a combined real-browser/real-DB E2E is not claimed.
- No commit, push, merge or deploy is included in this work.

## Review fixes and final focused verification

The four site-holiday contracts now live in their respective named files under the same DTO namespace. HolidayTestClock, SiteHolidayTestAuthentication, HolidayDbException and HolidayPostSaveFailure also have separate files. JSON fields, required binding, authorization, transaction locks, audit, schema and business behavior are unchanged.

Before the later controller authorization extension, the source-built holiday + central-route focused package passed 71/71, zero failures/skips, including all seven isolated real PostgreSQL cases. An earlier DB-less run passed 64 with seven explicit environment skips; these are repeated runs, not additional distinct tests. A fresh GUID-owned loopback PostgreSQL 16 cluster on port 16917 was stopped after the final run. Release solution build passed with zero warnings/errors. No application/user database was used or migrated.

The frontend admin transport deadline and unknown-result reconciliation are documented in the frontend report. No combined real frontend/backend/auth/Redis E2E is claimed. Both review findings are resolved locally; commit and push still require separate human approval.

## Controller permission consistency

The authorization attributes of all 67 controller source files were inspected. All 34 literal role declarations across 22 controllers now use the shared RoleCode-based RequireRole attribute. Existing customer-only, actual-manager-only, platform-only and MFA-bootstrap audiences remain exact. A permission is a business capability, and does not replace ownership, active profile/session/device/MFA or restaurant checks. Authenticated own-account, public, dynamic per-entity translation and mixed-audience billing endpoints retain their existing service-level guards; they are not assigned unrelated staff permissions.

Four platform capabilities have stable appended IDs and default grants only for SuperAdmin: ManageSiteAppearance (29), ManageTranslations (30), ManageProductAnnouncements (31), ManageMobileApp (32). Their admin business controllers use HasPermission in addition to the retained audience guard. Existing permissions 1–28 and their grants are unchanged; RestaurantGroup/User deletion/manager refund keep their existing HasPermission requirements.

Migration 20261216152255_AddPlatformManagementPermissions inserts only four permission rows and four SuperAdmin role-permission rows. It is deployment code, not an executed change to the user's DB; the deployment must apply it for the new gates to allow the default admin. No other role receives a new capability. Rollback removes only these new seeds; isolated PG checks preserve all old grants and verify model parity. The existing appearance-table migration still inserts no active holiday setting. Snapshot preserves original ordering/mixed line endings; its entire diff is 115 added lines including the original appearance entity and the eight new seed rows.

Tests cover role 1 permission revocation after a successful request, direct-service revocation/soft deletion, actual lock-wait revocation, and forced grants to roles 2–6 that still cannot open platform-only actions. The real PermissionPolicyProvider, PermissionAuthorizationHandler and fresh PermissionCacheService run in the HTTP/policy tests. MFA bootstrap is intentionally role-scoped without a business-permission dependency. No permission/role/MFA/cache/financial bypass was added.

Final Release build: zero warnings/errors. Offline EF model check: no pending changes; the existing CLI 10.0.10/runtime 10.0.15 warning remains. Final regression evidence is 2730 pass/331 external skips plus a separate 151 pass/0 skip focus run, including nine real PG cases. The owned test cluster was stopped. Frontend source/contract remains unchanged from its reviewed deadline-fix build. Real combined frontend/backend/auth/Redis E2E remains unverified. Commit/push/merge/deploy still require the user's separate approval.
