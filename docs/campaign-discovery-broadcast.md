# Campaign discovery and publication broadcasts

## Scope and delivery semantics

- Base: `95e3e731` (dev, including #205). Branch: `feat/campaign-discovery-broadcast`.
- Published campaigns appear in the existing public catalog and restaurant profile. No global advertising feed, discount, payment or reservation rule is added.
- Only the restaurant's authorized manager can publish, under the existing live profile/session/permission/active-contract checks.
- Each actual unpublished-to-published transition creates one durable publication in the campaign/audit transaction. No-op publish, stale-version retry and content edits do not broadcast again. Unpublish and republish create a new publication.
- Audience: currently active, nondeleted Customer accounts with a successful historical login OR a previously issued registration/login session on or before the publication timestamp. The publication captures a user-ID high-water mark. Offline customers remain eligible; staff accounts and never-signed-in accounts do not become recipients.
- Publication content is a localized immutable snapshot. Recipient language is fixed at fanout. Later edits do not silently replace an already queued email/inbox message.
- New publication creation and queue persistence are synchronous with publish; actual fanout and provider delivery are asynchronous. "Queued" does not mean "delivered to everybody".

## Public discovery contract

Existing public list items and `profile.restaurant` gain:

```json
{
  "campaigns": {
    "activeCount": 1,
    "latest": {
      "id": 42,
      "restaurantId": 1,
      "title": "Localized title",
      "body": "Localized body",
      "imageUrl": null,
      "publishedAt": "2026-12-16T12:00:00+00:00"
    }
  }
}
```

Zero campaigns is `{ "activeCount": 0, "latest": null }`. Only active restaurants with an active contract and published campaigns qualify. Latest ordering is publication timestamp DESC, ID DESC. Per-field AZ fallback is unchanged. Catalog metadata is projected in one bounded bulk SQL query for the current page's restaurant IDs. Search, filters, global totals and pagination are unchanged.

## Website and native push

- Notification type: `39` (`RestaurantCampaignPublished`).
- Related entity: `CampaignPublication`, related ID: publication ID.
- `payloadJson`: `{restaurantId,campaignId,publicationId}`. No recipient lists, email addresses or storage tokens are public.
- Persisted inbox notification, recipient and push outbox event share the same fanout transaction. The existing realtime interceptor adds a durable notification-change event; the existing SignalR service refreshes the inbox. No second SSE connection is added.
- Existing native delivery remains generic. It requires server readiness, a registered permitted installation and a live matching device session. New campaign eligibility additionally requires that user's persisted publication recipient and the matching current public restaurant/campaign. Existing reservation/payment/private-content safeguards are unchanged.
- An old notification may remain in history after unpublish; its public link can be unavailable. An old unpublished epoch is not revived by a later republish.

## Email preference and unsubscribe

- `GET /api/v1/customers/me/campaign-email-preference` -> `{emailEnabled,version}`; absent preference returns `true,0` without a write.
- `PUT` to the same route: `{emailEnabled,expectedVersion}` -> updated response. Live Customer account/session only, no selected staff profile. User-row serialization and optimistic version reject stale writes.
- Errors reuse `CampaignInvalid` (400), `CampaignChanged` (409), `SessionInvalid` (401), `AccessDenied` (403). Responses are no-store.
- Emails include `/campaign-email/unsubscribe#token=<opaque DataProtection value>`. Token is purpose-specific and disable-only. It does not authorize account reads, login or enabling email.
- `POST /api/v1/public/campaign-email/unsubscribe`, body `{token}`, returns 204 without disclosing the account. GET never mutates. Invalid token returns `CampaignInvalid`. Request body limit 4096 bytes; token limit 2048 characters.
- Frontend removes the fragment into memory and requires an explicit confirmation click. Email link scanners do not unsubscribe via GET. The authenticated profile toggle permits opting back in.
- This preference affects campaign email only, not security or financial mail and not OS notification permissions.

## Persistence and operations

Migration: `20261216121818_AddCampaignDiscoveryBroadcast`.

Three tables in the notification schema:

1. `campaign_publications`: publication epoch, immutable snapshot, audience boundary, resumable fanout cursor.
2. `campaign_broadcast_recipients`: unique publication/user pair, inbox binding, independent email lease/retry/result metadata.
3. `campaign_email_preferences`: customer's marketing email choice and optimistic version.

`restaurant_campaigns.PublicationVersion` is nullable. Existing published rows are not backfilled into broadcasts. Deployment alone does not email old campaigns.

Fanout and campaign-email timers have separate DI scopes/DB contexts. Slow SMTP does not block inbox/push fanout, and bulk marketing does not fill the transactional/security email outbox. PostgreSQL `FOR UPDATE SKIP LOCKED`, recipient uniqueness, atomic cursor progress and email lease concurrency protect parallel workers. Batches are bounded (fanout 100, email 10 per worker cycle), with five email attempts, exponential delay and a per-attempt cancellation timeout. Provider failure codes are generic; addresses, bodies, provider responses and unsubscribe tokens are not logged.

Before email or native send, current account, publication and channel eligibility are rechecked. Suppressed and exhausted email rows are not marked sent. External SMTP acknowledgement and a DB commit cannot be made atomic: a crash/timeout after provider acceptance can cause at-least-once uncertainty. No exactly-once external-delivery guarantee is claimed.

Uses existing SMTP settings, DataProtection key ring, native Expo configuration and trusted `Frontend:BaseUrl`. Campaign links require an HTTPS origin (HTTP is allowed only for loopback development). No new live credentials or provider settings were installed. Native push without OS permission/token cannot be delivered, and a browser login alone does not register an installation.

## Verification

- Release build: pass, zero warnings/errors.
- Focused package: 109 passed, zero failed/skipped, including eight real PostgreSQL tests (seven new plus existing campaign migration regression).
- Focused coverage: manager/tenant boundaries inherited from campaign tests; no-op/stale/concurrent publish, republish, immutable snapshots, language fallback, audience cutoff/offline sessions, bounded/resumable fanout, rollback/recovery, email opt-out/retries, HTTP contracts, native membership/foreign tenant/session revocation, migration up/down and model parity.
- SMTP and Expo transports are mocks. All PostgreSQL mutations use a newly owned GUID test cluster on loopback, with fresh disposable databases. No production data, backup, real customer mail or push was touched.
- Frontend is implemented/tested separately in the existing ECAFE Frontend chat. A combined real-browser/real-backend/provider end-to-end test is not claimed.
- Broad serial suite: 2651 passed, zero failed, 322 environment-dependent tests skipped. The eight focused real PostgreSQL tests above ran separately without skips. The owned test cluster is stopped and was not deleted.
- No commit, push, merge or deploy is part of this task.

Unrelated local `src/ECafe.AlertRelay/Properties/` remains protected and excluded.

## Independent Code Review — 2026-12-16

P2 reproduced and fixed: a queued customer campaign push could pass the generic staff fallback after the account became an eligible manager of that restaurant. The new became-staff variant produced one delivery instead of zero before the fix (1 fail / 7 pass). CampaignPublication payloads now require an actual active Customer plus exact recipient/current-publication/restaurant membership before any staff fallback; other existing push workflows retain their prior rules. The final focus/full suites cover the regression, while valid customer delivery remains allowed. No live Expo or SMTP call was made.

Named DTOs, EF configurations, publication snapshot, email message and test clock were split into matching files; the preference editor component was separated from its role gate. Two previously untracked aggregate files were replaced, so the final review scope is52backend+35frontend paths. Namespaces, JSON contracts and EF model are unchanged. No unnecessary service layer or pattern was added.

Reviewed publication+audit atomicity, actual transition/no-op/republish/version handling, immutable text snapshots, historical-login/session and ID cutoff, bounded cursor fanout with SKIP LOCKED, recipient uniqueness, independent SMTP batching and lease ownership, current eligibility checks, purpose-specific disable-only unsubscribe tokens, no GET mutation, early token scrubbing and explicit confirmation, preferences unknown-result/ABA/auth guards, bounded discovery/deep-target reads, locale fallbacks and live tenant boundaries.

Final independent verification: Release solution0warnings/0errors; complete SERIAL backend2652pass/0fail/322environment skips. PG/campaign/catalog/routes focus181pass/0fail/0skip, including21actual PostgreSQL cases. These suites overlap. New owned GUID PG16 cluster used loopback16907 (checked against Windows excluded ports), per-test GUID databases, and was stopped in finally. The PG focus preceded import/comment-only cleanup; final full/build include that cleanup. No runtime behavior changed after the passing PG focus.

Frontend fresh TypeScript/Vite/lint(typecheck),736contract/auth checks,947browser/race checks and3245i18nkeys passed. Browser totals:130new+417campaign+266catalog+95polish+6notification races+33tenant boundaries;118screenshots across the screenshot suites. All63new UI language values match the backend exactly. Existing PURE/chunk warnings remain. Desktop profile teaser, mobile preference reconciliation and RU unsubscribe screenshots were opened. A missing first screenshot path was corrected without changing test evidence.

The first PG runner setup did not execute tests because its helper creation failed; after correction and an elevated read-only port inventory, the recorded real run passed. The first legacy notification race launch lacked an executable path; it was rerun against installed Chrome with unchanged test logic and no repository test modification. Failed setup/expected-red attempts are not counted as passes. All completed final checks pass; only optional external-environment tests skip in the full backend suite. Default-parallel CI was not established.

SMTP acknowledgement and DB persistence remain non-atomic: a crash after provider acceptance can repeat an email. No exactly-once external delivery is claimed. SMTP/Expo are mocks; no combined real browser/backend/provider/native OS E2E or production auth/storage proof. Inbox and email loops have independent scopes/queues; no claim is made about an external provider's delivery SLA. No credentials, live recipients, app database migrations or real messages were touched. Migration leaves legacy published campaigns without publications, so deployment alone does not retro-broadcast.

Exact final source/status/SHA256, removed-untracked aggregate list, test/log/asset hashes and preserved worktree hashes are in Code Review outputs/campaign-broadcast-review-manifest.json; report campaign-broadcast-review.md. Old session-restore10files and D3files plus prior campaign worktrees/Desktop frontend are protected. AlertRelay/Properties contents were never read, changed or staged. Indices remain empty; no stage/commit/push/merge/deploy. Separate post-review human approval is pending.
