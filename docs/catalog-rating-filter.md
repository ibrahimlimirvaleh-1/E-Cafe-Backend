# Catalog Minimum Rating Filter

## Scope

Branch: `feat/catalog-rating-filter`.
Base: `f7f5c2b4bda218f9dfe75338b445c32c64ca45b5` (updated dev).
The earlier table panorama feature/fixes were already merged into this base. This task does not modify them.
The existing AlertRelay/Properties directory is preserved, without reading its contents.
No stage, commit, push, merge/deploy, Trello update or live data mutation is part of this implementation.

## Contract

Existing GET /api/v1/public/restaurants gains nullable MinimumRating (case-insensitive MVC query binding).
Omitted/blank means All. Supported thresholds: 3, 4, 4.5. Equivalent decimal zero suffixes such as 3.0, 4.0 and 4.50 are accepted.
Negative/unsupported thresholds, comma decimals, exponent/NaN, repeated values and lossy decimal strings return HTTP 400.
MVC binding uses existing ValidationProblemDetails field errors; it does not promise an error-code property.
Typed service validation uses CatalogRatingInvalid. AZ/EN/RU API messages are centralized.

No response shape, route, sorting, schema or migration change.
Existing search, OpenNow, deposit-free/maximum and RestaurantGroupId remain AND filters.
All threshold validation also runs at the service boundary, not only in MVC.

ReservationDate remains supported for legacy/API clients. When omitted, depositDate/depositAmount use each restaurant's
local calendar today from the request's existing server-clock snapshot. The new frontend omits ReservationDate and
removes catalog-only legacy date parameters from the visible URL. Reservation forms retain their own date/time behavior.
Paired rollout should deploy backend support before the new client; an older API can ignore unknown query fields.

## Canonical Query

RestaurantReviewSummary.RestaurantIdsAtLeast composes a SQL-only eligible-ID query using the same Visible() predicate
as public review summaries. It limits review aggregation to eligible/search/group candidates before grouping.
No candidate IDs or review histories are materialized in the application for the rating filter.

The unrounded SQL AVG must be >= the threshold. It is applied before deposit evaluation, global COUNT, OpenNow candidate
evaluation and paging. Unrated restaurants remain in All and are absent with a threshold.
Deleted/restricted/legacy or mismatched-visit reviews and deleted authors are excluded by the existing shared predicate.
Hearts, replies, stale Restaurant.RatingAverage/RatingCount and food/service ratings are not inputs.

Presentation remains the existing one-decimal AwayFromZero average. A raw 4.49 can display 4.5 on an unfiltered card
but does not meet MinimumRating=4.5. The filter does not round up to match presentation.
Name then ID ordering and all other public eligibility/contract rules are unchanged.
The All path does not add a new rating-filter query.

## Localization

Five frontend UI keys, fifteen AZ/EN/RU values, are copied exactly into catalog-rating-filter.server.json,
plus one localized API error. Existing helper-copy keys remain for compatibility; the frontend controls their removal
from this public page. Necessary field/error/accessibility messages are retained.

## Verification

- Release solution build: PASS, zero warnings/errors.
- Final isolated suite: 267 PASS, zero failures/skips (3m28s).
- Includes 31 new rating cases plus existing public catalog/read, reviews and table panorama regressions.
- Actual PostgreSQL proves HAVING/AVG without ROUND, raw 4.49 exclusion, inclusive thresholds, global page1/page2/count,
  AND/group/deposit boundaries, local day/legacy explicit date, no-rule zero, visibility/moderation/edit/delete updates
  and no private review text in public responses.
- Actual MVC query binding is tested for accepted/malformed/duplicate/lossy values. An HTTP/MVC + handler/service/PG
  test also checks the public contract; its mediator dispatch is a test wrapper.
- No production database migration is needed; HasPendingModelChanges remains false.
- First-run failures were old locale key-count expectations and a synthetic moderation fixture missing its version
  increment. Tests were corrected without relaxing production visibility/version rules.

A separate outside-Git loopback Kestrel bridge uses actual controllers, MediatR handlers, services/repositories and a
fresh GUID PostgreSQL database for compiled frontend integration. Only the two public catalog/group GET paths are enabled.
All restaurants, visits/reviews and authentication/shell bootstrap are synthetic; no real providers are invoked.
Combined compiled-frontend browser result: 50 checks PASS, repeated on the final reduced-motion CSS build;
both matching run-ID sentinels were verified. The final run is combined-02.
The bridge process exited zero, its GUID database was dropped, and its owned PostgreSQL cluster stopped.
This proves the catalog/group GET integration only, not production auth, native devices or external providers.

Evidence: dem/tmp/backend-performance/catalog-rating-final/performance.trx and stop.log.
The optional combined bridge artifacts live under dem/tmp/catalog-rating-bridge/runs, not in this repository.
