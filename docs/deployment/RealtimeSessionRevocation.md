# Server-enforced SignalR session revocation

## What changes

The user-events hub now requires a signed identity with `userId`, `sessionVersion`,
`sessionId` and `exp`. Real login/refresh/profile token issuance already supplies
these claims. A legacy/custom token without a device session is refused by the
hub and needs a fresh login; it is not silently treated as a permanent connection.
HTTP authorization, refresh rotation, notifications, the JSON-only hub protocol,
Redis ACLs and per-user connection lease limits remain unchanged.

Connections are registered before admission is revalidated. The new database
validator checks active/nondeleted account, current session version, required
staff profile and an active/nondeleted/unexpired refresh token for the exact
user/device session in one SQL query. The existing user/session index is reused;
there is no schema change or migration. Rotating a refresh token within the same
active session does not disconnect that device.

## How closing works

- Existing auth services still commit their database transaction before calling
  `IUserSessionStateCache.InvalidateAsync` or `InvalidateSessionAsync`.
- In an API host, these calls first ask the singleton session registry to
  revalidate matching open connections, then clean up the legacy Redis key.
  A device-scoped change does not even query another device or another account.
  User-scoped changes revalidate rather than blindly closing a fresh valid login.
- An invalid connection is closed with server-side `HubCallerContext.Abort`.
  Client cooperation or a logout notification handler is not required.
- Every API also sweeps its own connections against the database. This catches
  revocations committed by another API replica, missed local signals and direct
  database changes without adding Redis Pub/Sub permissions or a new channel.
- The default sweep interval is **5 seconds**, with a **3-second database query
  timeout**. Cross-instance revocation is periodic, not an instantaneous global
  broadcast: allow the next sweep plus query/queue time. This is not a claim that
  zero events can race with a revocation. Query concurrency is limited to four.
- Validation failures/timeouts close the affected connection fail-closed. No
  previously cached authorization is used. Redis cache-eviction failure cannot
  prevent the local close. Existing Redis lease behavior still applies when its
  own connection-limit store is unavailable.
- JWT expiration also closes the transport through `CloseOnAuthenticationExpiration`.
  A legitimate active device can reconnect with a refreshed access token; a
  revoked device cannot. Expiration is independently checked by the registry.
- Disconnect/admission failure clears the registry and existing connection lease;
  service shutdown stops the sweep and aborts remaining connections.

## Configuration

Defaults require no new production settings. Optional bounded settings are:

```text
SignalR__SessionValidation__IntervalSeconds=5
SignalR__SessionValidation__QueryTimeoutSeconds=3
```

The interval must be 1-30 seconds and the query timeout 1-10 seconds. Unsafe
values are rejected at startup. Monitor database capacity when changing these
values or increasing the number of allowed connections. The validator is scoped
and uses a new database context per check; no request context is retained by a hub.

## Automated checks

`RealtimeSessionRevocationTests` uses real loopback Kestrel/WebSocket clients and
synthetic isolated state to test device/tab scoping, other-account isolation,
logout-all version changes, preserved new sessions, refresh rotation, account
deactivation/deletion, last staff profile loss, access/refresh expiration,
missing/invalid claims, database errors/timeouts, Redis eviction failure,
reconnection, Long Polling closure and connection-limit slot cleanup.

`RealtimeSessionRegistryTests` controls a delayed admission read racing logout;
the old read cannot resurrect the aborted connection. It also checks unrelated
device/account signals and startup option limits.

`RealtimeSessionPostgresTests` extends the existing isolated PostgreSQL auth
fixture: actual `AuthManager` logout and logout-all and session-management
revocation commit before socket close; a failed logout or uncommitted/rolled-back
change does not close a valid socket; last staff profile loss uses current data; two independent
APIs detect the same committed revocation without Redis or shared registries.
The existing CI PostgreSQL connection enables these tests automatically.
Use only the documented dedicated loopback, nondefault-port test cluster.

Existing realtime limit/backplane, authorization consistency, account, payment,
notification and business regression tests remain part of CI. Do not use a live
server, real account or production Redis for automated revocation tests.

### Local verification, 28 November 2026

- Broad regression run during implementation: 2,112 passed, 11 Redis integration
  cases skipped, zero failures. It used a dedicated PostgreSQL 16 loopback cluster
  on port 55439, not the production database.
- Final focused run after the added claim/Long Polling/reconnect and transaction
  cases: 165 passed, 5 Redis-dependent cases skipped, zero failures. This includes
  the PostgreSQL auth suite and all new session tests; it overlaps the broad run
  and must not be added to it as a unique-test count.
- The skipped Redis cases require a running isolated Redis/ACL fixture; no real
  Redis stop/restart/backplane claim is made from this machine. Redis eviction
  failure and multi-API database-only revocation were tested separately.
- Release compilation and `git diff --check` passed. The temporary PostgreSQL
  test cluster was stopped after verification. No production service was changed.
- Frontend transport-loss reconciliation was prepared separately in
  `security/realtime-session-revocation-ui`; its mocked browser checks are not
  substituted for the backend's real WebSocket/PostgreSQL checks.

## Post-deploy checklist

1. Use a disposable account with two device sessions and multiple tabs on one
   session. Confirm both receive normal notifications before revocation.
2. Revoke one device from session management. Its tabs must lose the transport;
   the other device must continue receiving events. The old JWT cannot reconnect.
3. Repeat with logout and then logout-all. Logout-all closes both devices;
   a genuinely new login with the current version reconnects normally.
4. Repeat for password reset, confirmed email change, account deactivation and
   last active staff profile removal. Ordinary customer access stays available.
5. Observe a token reaching expiration: transport closes and a valid refreshed
   token reconnects. Normal refresh-token rotation must not disconnect the device.
6. On an isolated multi-API setup, revoke through API A and confirm API B closes
   its socket at the next sweep even without an invalidation signal.
7. Check connection counts are reclaimed and no user/token/provider secrets appear
   in logs. A failed database validation must not leave a connection authorized.

Do not weaken the guard to mask a database problem. Investigate health/readiness
and restore the database service. No commit, deployment or live configuration
change is implied by this document.
