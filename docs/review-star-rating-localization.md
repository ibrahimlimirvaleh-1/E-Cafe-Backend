# Review star picker localization follow-up

## Scope and provenance

- Branch: `fix/review-star-rating-localization`.
- Base/HEAD: `10c06edf08bbccf0db8e9ec9ed6681fe79036122` (fresh `dev`).
- Approved frontend handoff: `docs/restaurant-reviews-ui-messages.json` in the
  `review-star-rating-picker/E-Cafe-Frontend` worktree.
- Handoff SHA256: `c25047ff2b15906e9ce54808dccab10f4252891ca12ac94f503a5ea24d8d5f86`.
- Production change: only `restaurant-reviews-ui.server.json`.
- Six new keys: `modalTitle`, `editTitle`, `modalContext`, `rate`, `addText`,
  `pickHint` under `ui.restaurantReviews.`.
- Two updated keys: `ratingHint`, `ratingRequired`. Numeric-input instructions
  are replaced by the approved star-picker copy without changing rating rules.
- All other 105 existing keys are unchanged; no keys were removed.
- The resource remains key-first, with exactly 113 keys and 339 AZ/EN/RU values.
  All 339 values match the frontend handoff exactly.

No API, DTO, schema, permission, authentication, rating validation or runtime
localization implementation changed. Frontend source and handoff files were
read-only. The protected local AlertRelay Properties folder was not read or
modified. Nothing was staged, committed, pushed, merged or deployed for this task.

## Validation

`RestaurantReviewStarLocalizationTests` adds 14 cases covering:

- All eight approved copy triples through `TranslationBootstrap` and the actual
  request-scoped `TextLocalizer`, rather than an independent mock dictionary.
- Exactly 113 unique embedded review keys, exact resource-to-bootstrap values,
  complete language fields and placeholder validation for every entry.
- Actual `{{restaurant}}` substitution in all languages; parameter content is
  text and is not recursively interpreted as another template.

Focused Release run: **97 passed, 0 failed, 0 skipped**, including the new tests,
`TranslationCatalogTests`, `LocalizationStructureTests`,
`RestaurantReviewDecimalTests` and `RestaurantReviewDecimalHttpTests`.
The existing catalog tests cover draft/publication, warm-cache invalidation,
in-flight stale loads, editable central entries and request dictionary rendering.

External structured comparison checks all 339 handoff values, six additions,
exactly two modifications and zero removals against the base commit. This check
does not read customer data or depend on a live API/DB. No new PostgreSQL setup,
live request or browser E2E was used for this copy-only follow-up.

## Existing publication boundary

The bundled resource is the bootstrap baseline. `TranslationManager.Merge`
intentionally retains valid published admin overrides, and its release version
also includes the bootstrap version. This change does not rewrite an existing
published release, draft or translation history and does not change cache or
fallback policy. If an administrator has explicitly published an older value
for either updated key, that override remains authoritative until updated via
the existing localization draft/publish flow. No production catalog was read or
written here, so no claim is made that such overrides are absent in production.

The frontend owner will pass this frozen package to the existing Code Review
chat for its actual frontend catalog merge/cache-override probe and closure of
the open P2 finding. That verification is separate from these backend tests;
this report does not claim the review finding is already closed.
