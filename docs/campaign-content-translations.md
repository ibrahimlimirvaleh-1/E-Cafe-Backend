# Campaign Content Translations

## Contract

Existing campaign routes, permissions, text limits and manual publication remain unchanged.
The manager supplies the required base AZ `title`/`body` (120/600 characters) and optionally:

```json
{
  "translations": [
    { "languageCode": "en", "title": "English title", "body": null },
    { "languageCode": "ru", "title": null, "body": "Russian description" }
  ]
}
```

This additive field is supported on create and update. On update, missing/null preserves
existing additional translations; an explicit array replaces all additional languages,
and `[]` clears them. Null/whitespace fields use the base field at read time. Only exact
`en`/`ru` codes are accepted here; AZ is edited through the original base fields.
Duplicates, unknown languages, null array entries, excess entries and invalid text
return the existing `CampaignInvalid` response before writes. These are manual translations,
not automatic language conversion.

Manager responses always contain raw base text plus an explicit `translations` array.
They never localize editable source text based on the UI language. Limits also declare
`translationLanguages: ["az", "en", "ru"]` and `defaultLanguageCode: "az"`.
Public response fields are unchanged: `title` and `body` are selected using the existing
Accept-Language/RequestLocalization pipeline, with independent base fallback per field.
Other translations are not exposed publicly. Images remain shared across languages;
text embedded in an image is not translated.

## Persistence and Safety

Migration `20261216101952_AddRestaurantCampaignTranslations` adds only
`core.restaurant_campaign_translations`: a typed composite campaign/language key,
the existing language FK, bounded optional title/body, and translation revision.
It backfills canonical AZ rows from existing campaign text without changing originals.
Its down operation removes only the added translation table (additional translations
would be lost on rollback; base campaign content remains).

The implementation reuses the existing EntityTranslation and collection policy, not
generic content-editor endpoints that would grant wider owner/admin access. Existing
own-manager/live-account/session/restaurant/permission/contract checks stay in place.
All translations, base fields, campaign version and audit share the existing transaction
and locks. A stale translation update conflicts through the same campaign version.
Cleared rows retain revision tombstones, consistent with the existing collection policy.

Creation fingerprints include normalized, sorted nonempty translations. Null/empty
translations retain the legacy fingerprint format, allowing old requests to recover.
Changing actual translated content under the same request UUID returns the existing
request conflict instead of creating a second campaign. Public reads project the selected
translation in SQL; manager reads eagerly load the bounded translation collection.

## Verification Boundaries

Tests cover language/region and per-field fallback, omitted versus explicit replacement,
clearing, invalid input, legacy fingerprints, idempotent replay, changed-content conflict,
tenant/session denial, inactive-language fallback and raw manager reads. HTTP tests use
the actual controller/service and Accept-Language middleware. Isolated PostgreSQL tests
exercise concurrent create/edit, transactional audit-failure rollback, migration
backfill/up/down and the actual localized SQL projection.

Frontend verification and final suite counts are reported separately. Browser fixtures
are not evidence of a combined production frontend/backend E2E. No live campaign,
upload, publication, database migration, push, merge or deployment is performed here.

Campaign discovery (catalog badges, profile teaser, following/subscriptions, notification,
push, SMS or email) remains a separate business decision and is not enabled by this task.

## Final Local Results

- Backend branch: `feat/campaign-content-translations`, base `489a471` (updated dev).
- Release build: 0 warnings / 0 errors.
- Campaign focus: 96 passed / 0 failed / 0 skipped, including 13 real PostgreSQL cases.
- Final complete SERIAL backend suite: 2629 passed / 0 failed / 315 environment skips.
  These suites overlap; campaign PostgreSQL cases ran separately before the test cluster
  was stopped. No runtime logic changed afterward; final catalog/test-list updates are
  covered by the final complete suite.
- Full-suite baseline identified the existing closed list of five translation entity
  types. That test now includes the new sixth type and checks its PK/FKs/revision/filter,
  rather than weakening those assertions. The suite was rerun after this change.
- EF `has-pending-model-changes`: none. Existing EF CLI 10.0.10/runtime 10.0.15 version
  advisory is unchanged; no tool/package upgrade is part of this task.
- Only 51 relevant snapshot lines were added; original mixed EOL on unchanged lines
  was preserved mechanically, avoiding unrelated snapshot churn.
- UI catalog: 53 campaign keys x AZ/EN/RU match the frontend handoff exactly.
- Frontend: 301 campaign contracts, 417 browser assertions / 65 screenshots, typecheck,
  build/lint, 3224 i18n keys, 37 auth race and 18 realtime token checks passed.
- The new owned PG16 cluster on loopback port 16901 was stopped. Per-test GUID databases
  were disposed by their fixture; no pre-existing database or file was deleted.
- No commit/push/merge/deploy, production API/DB mutation or combined real browser/API
  E2E was performed. Existing local AlertRelay Properties and unrelated work are preserved.

Frontend mock preview: `http://127.0.0.1:5289/__preview/manager` (synthetic data only).

## Independent Code Review — 2026-12-16

No open blocking/actionable finding; no additional runtime refactor was needed. Reviewed the required raw AZ base, optional EN/RU per-field fallback, strict closed-language/duplicate/text validation, normalized replacement/null-preserve/empty-clear semantics and revision tombstones. Base text, translations, global campaign version and audit are protected by the existing account/restaurant lock order and transaction. Translation-only updates conflict through the existing global version; audit failure rolls back all data. Creation canonicalization binds sorted nonempty translations to the UUID while preserving the legacy empty fingerprint. Replay/by-request returns current raw manager state, not a localized edit source.

Public localized fields are SQL-projected within the existing bounded page query, without per-card queries; inactive languages fall back while manager edits retain all rows. The typed table has the expected composite PK, real language/parent FKs, revision concurrency token and restaurant soft-delete filter. Migration Up copies existing base content without overwriting it; Down drops additional translations but preserves base campaigns. The generic content editor enum/API was not extended with campaign access. Manager permissions, private shared-image behavior and manual publication remain unchanged.

The frontend requires the declared backend language metadata and raw translations, validates optional fields separately, preserves draft language tabs and sends the full intended replacement set. Old v1 intents keep their original UUID/body without injected translation fields; unknown translated/image requests recover without blind new UUID/POST/upload. Mismatching translated acknowledgements fail closed. Locale/auth/scope/ABA, pagination reset, escaped content and disabled-tab behavior were reviewed. This is only the approved text-translation package, with no discovery badge, teaser, following or broadcast feature.

Independent final checks: Release solution0warning/0error; complete SERIAL backend 2629pass/0fail/315environment skips (2944total); isolated PG/model/campaign focus100pass/0fail/0skip, including13real campaign PG tests and4model tests. Suites overlap. Real SQL fallback, concurrent same-request create/edit, audit rollback and migration backfill/Up/Down/model consistency passed on a new owned GUID PG16 cluster at127.0.0.1:16903, stopped in finally; no user/live DB was used. No schema was applied to an application database.

Frontend fresh TypeScript/Vite/lint(typecheck),301campaign contracts+37auth races+18realtime contracts,417mock-browser assertions/65screenshots and3224i18nkeys passed;159exact backend/frontend/handoff values match. Existing PURE/chunk warnings remain. Mobile RU editor and public EN partial fallback screenshots were opened. All completed independent tests have0fail; only the full backend's optional external-environment cases skip. Serial success does not establish default-parallel CI stability. Frontend API is mocked; no combined real frontend/backend E2E, production JWT/storage/bank or physical screen reader proof is claimed.

The source-owner's earlier closed-five-type model test failure was fixed before handoff; it is historical evidence, not a failure hidden from our final run. Snapshot diff is51additions/0deletions with original mixed EOL preserved. Deployment order must account for the editor requiring new backend metadata; no deployment was performed. Rollback drops EN/RU rows and cannot retain those extra translations without a separate data backup; required base text remains.

The47reviewed task paths (24backend+23frontend) and source/log/asset hashes are frozen in Code Review outputs/campaign-content-review-manifest.json. Protected session-restore10files, oldD3files, earlier image/save worktrees and Desktop frontend were preserved; AlertRelay/Properties contents were never read. No stage/commit/push/merge/deploy. Post-review human approval is required; the next discovery/notification feature remains deferred.
