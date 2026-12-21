# Restaurant Discovery And Support Delivery

## Approved Scope

- Trello #104: https://trello.com/c/sqFI6otX/104. First public eligibility (active, non-deleted restaurant with an active, non-deleted contract) announces the restaurant to active registered customer accounts. No follow/visit/login-history condition.
- One discovery per restaurant for its lifetime. Deactivation, contract renewal and reactivation cannot create another discovery. Accounts created after the discovery are not retroactively included.
- Only a new ECafe-support feedback thread adds email and native push for active platform administrators with live ManagePlatformFeedback permission. Restaurant feedback, replies, resolve and reopen retain their in-app-only channel rules. Oversight is not a recipient grant.
- No private message, image, customer identity or attachment is copied into email or push. A support email contains generic notification text and an authenticated support-inbox link; push uses the existing generic authenticated-inbox flow.

## Persistence And Transactions

`notification.restaurant_discoveries` stores the first public transition, public name snapshot, audience boundary and resumable cursor. Database triggers capture restaurant and contract activation in the same transaction; a parent-row lock serializes concurrent transitions. The restaurant primary key is the lifetime uniqueness boundary. A rollback also rolls back discovery creation.

The migration locks the two source tables briefly while installing a silent baseline for restaurants already public. This avoids a deployment-time retroactive broadcast. Non-public restaurants are not baselined: their later first eligibility creates a discovery. The migration is local source only and was not applied to production.

Fanout claims a visible discovery using SKIP LOCKED and atomically writes each bounded batch of inbox notifications, email intentions, mobile outbox events and its cursor. Hidden restaurants pause expansion; an existing cursor resumes after eligibility returns, never resending completed recipients. Production realtime interception generates inbox refresh signals in the same transaction.

`notification.audience_email_deliveries` has one row per notification, separate from feedback history and restaurant identity. Email uses short claim/finalize transactions and a lease ID concurrency fence; network I/O is outside transactions. Retry uses the existing five-attempt/backoff convention. SMTP acknowledgment and durable completion are not atomically coupled: delivery is not claimed to be exactly-once. A lease expiry/process crash after provider acceptance can cause a duplicate external email, but never a second support thread or discovery.

The downgrade refuses to drop discovery/email history or replace global push scopes with fabricated restaurant IDs. Existing data is not silently discarded.

## Channels And Authorization

- Notification type 41: `RestaurantDiscovered`; entity `RestaurantDiscovery`, entity ID and payload restaurantId are the positive restaurant ID. Site link: `/restaurants/{id}`. Existing notification DTO/routes are unchanged.
- Existing support in-app type 40 / `FeedbackThread` and feedbackTarget payload remain unchanged. Only internal native outbox uses `SupportFeedbackCreated` with a null restaurant scope.
- Native delivery's restaurant ID becomes nullable only to represent this explicitly supported global event. All other missing/invalid scopes remain rejected. Old numeric payloads remain compatible.
- Push installation registration additionally accepts an active platform administrator with live support permission. Existing authenticated session/token ownership protections remain. Before expansion and before sending, support delivery rechecks the real support thread, stored recipient notification, current role/permission, device and session. Other staff/customer/tenant eligibility is unchanged.
- New-restaurant push requires current customer role, own saved type-41 inbox notification, matching restaurant/discovery, current public eligibility and an active installation/session.
- Email rechecks active account, exact support authorization or customer/public membership immediately before calling the transport. Existing campaign-email opt-out is honored for restaurant-discovery email; in-app and native push remain separate. Discovery email includes the existing unsubscribe endpoint, not a new preference API.
- Real push requires configured readiness, the matching Expo project, notification permission and a registered active native token. This source change does not configure secrets or publish a native app release. Website notification permission alone is not native push registration.
- Worker fanout/email loops are independent bounded batches on the existing five-second cadence. Queueing success is not device delivery; Expo receipt acceptance is not proof the user viewed a message.

## Localization And Validation

Two new notification keys have exact AZ/EN/RU values in `restaurant-discovery.server.json`. The restaurant placeholder uses the existing NotificationTextService argument shape so language changes preserve the actual restaurant name. Generic support copy remains unchanged. Public names do not become arbitrary redirect URLs.

Tests and source manifests are recorded outside Git under `work/restaurant-discovery-support`. In-process/mock, isolated PostgreSQL and frontend-mock proof are distinguished there; no real SMTP, Expo, production API/database mutation or combined real native-device/browser E2E is claimed. No commit, push, merge, deployment or Trello edit is included.
