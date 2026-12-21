# Private customer feedback (#147)

## Scope

Approved v3 help-center design. This is private customer correspondence, not the public review system. Any authenticated customer profile can create a restaurant or ECafe support request without an order, visit or payment. The global launcher, modal and inbox UI are implemented in the separate frontend repository.

Sent entries and operation receipts are append-only. Replies are new messages. There are only `new`, `active`, and `resolved` states. The first staff reply starts `active`; a responsible employee must explicitly resolve with an explanation. Only the customer can reopen a resolved conversation with a reason. Reading does not change lifecycle status.

## Access

- Customer: actual global customer role 5, own threads only; customer profile headers must not select a restaurant.
- Restaurant: selected manager profile 3, exact restaurant header/route, active live assignment and permission `ManageCustomerFeedback` (34). An account with a real manager profile may use it; owner profile 2 itself gains no permission. Global platform admin cannot substitute for a restaurant manager.
- Support: real platform admin 1, permission `ManagePlatformFeedback` (35), normal admin MFA middleware; support destination only.
- Oversight: same platform admin authorization, restaurant destinations only, read-only. No write, operation or read-ack route. Oversight reads do not change manager unread marks.

Every service call rechecks account/session version, active refresh device session and current scope. Scoped object queries return not-found for foreign threads and linked records. Client capabilities are presentation metadata, not authorization grants.

## HTTP Contract

All paths begin `/api/v1`. Roots:

| Audience | Root |
| --- | --- |
| Customer | `/feedback` |
| Manager | `/restaurants/{restaurantId}/feedback` |
| Support | `/admin/feedback/support` |
| Oversight | `/admin/feedback/oversight` |

Common GETs: root list, `/capabilities`, `/{id}`, `/{id}/entries?afterSequence=0`, and `/{id}/entries/{entryId}/image`. Oversight accepts an optional restaurantId query filter. Lists accept status, unreadOnly and opaque cursor; oversight rejects unreadOnly. Twenty-item pagination is server-side, with filtering before the page. Entries are ascending sequence pages; list order is updated timestamp then ID descending. GET never marks read.

Customer POST root: `{requestId,destination,restaurantId,body,imageFileId?,recordKind?,recordId?}`. Exactly one destination, restaurant or support. A restaurant target requires a concrete active public-eligible restaurant; support requires null restaurantId. No separate subject field: the list uses a derived display preview, never truncating stored text.

POST `/{id}/messages`: `{requestId,expectedVersion,body,imageFileId?}`. Customer, manager and support only. POST manager/support `/{id}/resolve` and customer `/{id}/reopen`: `{requestId,expectedVersion,reason}`. Decision history has no image field in V1. First and ordinary follow-up messages can contain an image.

Write receipt: `{requestId,kind,scope,scopeRestaurantId,threadId,entryId,version,appliedAtUtc}`. `version` is the historical applied version, not a claim about current thread state. GET `/operations/{requestId}` returns this same receipt for the same actor/scope. Lookup takes the same actor lock as writes, so an in-flight request does not produce a premature missing result. Reuse of a UUID with different canonical content is rejected. Never send a new UUID merely because transport failed.

POST `/{id}/read`: `{upToSequence}` -> 204. Personal monotone cursor, separate by actor and audience; no thread version change. The client must only acknowledge visible entries. Each manager retains independent unread state.

Customer selectors: GET `/feedback/restaurants?search=&afterId=` gives active eligible restaurant IDs/names; GET `/feedback/records?kind=reservation|order&restaurantId?&beforeId?` gives only owned record metadata. Optional links never modify those records. A restaurant request requires a matching record restaurant.

New errors: FeedbackInvalid 400; FeedbackNotFound 404; FeedbackChanged 409; FeedbackRequestConflict 409; FeedbackRequestNotFound 404; FeedbackResolved 409. Authentication/authorization remain 401/403. The existing 16 KiB JSON transport bound is exposed in capabilities. Oversized HTTP bodies return 413 FeedbackInvalid through a feedback-only MVC filter. No new character-count business limit is imposed. Existing per-user fixed-window infrastructure protects reads/writes with finite queues; defaults 120/30 per minute are configurable under RateLimiting:FeedbackRead/FeedbackWrite.

## Media And Notifications

Reuse the existing singular `/api/v1/file/upload` private TemporaryUpload policy (type 8). Capabilities expose actual configured image formats and maximum bytes; there is no new arbitrary upload policy. Only the uploader's unattached private image can be linked. Attached media cannot be reused, cleaned as orphan, promoted to a public type or read through generic public/private file routes. Feedback image GET performs scoped authorization before and after storage access, validates image bytes, and returns no-store/private/nosniff binary. DTOs expose only a protected path, not storage URL/token or raw file ID. Operator display is role-only; private internal actor identity remains in history/audit, not client projections.

`NotificationType.FeedbackUpdated` = 40; only in-app rows are created in the same transaction. Generic push/email writers explicitly skip this type even if delivery is enabled. Notification text is generic, not a copy of private message content. Payload: `{feedbackTarget,threadId,restaurantId}` with a concrete restaurant only for manager targets. Existing notification hints are flushed after commit; network hint failure cannot undo a successful write. The persisted inbox remains authoritative, not the transient hint. No SMS, email, native push, assignment, scheduler, forwarding or auto-close feature is added.

## Persistence And Rollout

Additive migration CustomerFeedback147 creates feedback.threads/entries/reads/operations and only the two explicit permission grants (admin35/manager34). Actor and thread locks serialize duplicate and concurrent writes. The feedback actor lock uses PostgreSQL FOR NO KEY UPDATE: it still conflicts with the existing auth FOR UPDATE lock and same-actor writes, but allows the opposite party's notification foreign-key KEY SHARE lock. This avoids a customer/manager notification deadlock without changing shared auth locking. Version conflicts preserve the stored history; no automatic overwrite. Thread, entry, receipt, audit and notifications commit atomically. Entries and receipts reject modifications/deletion in EF and PostgreSQL triggers. Down refuses to remove populated feedback history.

Migration files are prepared locally, not applied to production. New claims/profile permissions may require the normal refreshed login/profile flow after deployment. Existing published custom translations are not rewritten. The new bootstrap catalog provides the source defaults.

## Verification Boundaries

Focused tests use fresh GUID databases on an owned loopback PostgreSQL cluster, never a user or production database. Real Kestrel/MVC tests exercise role/MFA, transport size, rate limits, API response and protected binary behavior. Claims and MFA verification are synthetic test providers; object storage and realtime network transport are mocked. These are not production-provider delivery or combined frontend/browser/backend E2E claims. Frontend maintains its separate built-app browser/contract evidence. Final test totals and exact hashes are recorded in the external task manifest; initial failed runs are retained separately, not presented as passing.

No commit, push, merge, deploy, production mutation or Trello change was performed for this task. The pre-existing local AlertRelay/Properties directory is excluded and untouched.

## Review Follow-up: Historical Restaurant Name

Restaurant eligibility continues to apply to creation, not owned history.
The existing nullable RestaurantName projection is retained when a restaurant
is soft-deleted; its positive RestaurantId and thread ownership remain intact.
A new isolated-PG regression covers the mixed support/restaurant list, detail,
entries, original receipt, customer isolation, read-only oversight and exclusion
from new-thread restaurant choices. Backend runtime/API/auth/transaction/schema
behavior is unchanged. The paired client accepts the nullable name and renders
a destination-aware restaurant label with its ID, rather than a support label.

## Audience Strategy Refactor

CustomerFeedbackAccess retains the shared live user/device/session checks, then
selects one injected IFeedbackAudienceAccessPolicy. Customer, Manager and
Platform strategies separately retain the existing actual-role, selected-header,
assignment and permission rules; Platform handles support and read-only oversight.
Selection is per call, with unknown audiences denied. No policy caches permission
or assignment results. Existing callers still recheck access inside transactions
and after private storage reads. DTOs/routes/notifications/lock order are unchanged.
