# Brave session labels

## Cause

Brave on desktop/Android uses a Chrome-compatible `User-Agent`. The old session
label matcher read only that value, so Brave appeared as Chrome. Brave normally
also identifies itself in `Sec-CH-UA`; on iOS it can include a `Brave/1` product.
See [Brave's detection documentation](https://github.com/brave/brave-browser/wiki/Detecting-Brave-%28for-Websites%29).

## Change

- Login, refresh rotation and profile-issued tokens capture the existing user
  agent plus a normalized `Brave/1` display marker when an exact Brave brand is
  present in the request's client hints.
- The token's existing 500-character metadata column is reused. No migration,
  frontend header, tracking identifier or extra client permission is required.
- Session listing chooses Brave before the configurable Chrome match. Existing
  Chrome, Edge, platform, current-session and session ordering behavior remains.
- The capture modifies only the stored session display metadata, not the
  incoming HTTP header or raw audit/login-attempt records.
- Browser metadata is self-reported and spoofable. It never selects user,
  session, role, restaurant, authorization or revocation targets.

## Limits and verification

Old stored Chrome-shaped values cannot reliably be reconstructed as Brave.
After deploying, log in again or allow refresh rotation to capture the hints.
Check that a new Brave session shows `Brave / Windows`, a separate Chrome
session still shows `Chrome / Windows`, and revoking either uses the selected
session ID rather than its browser label.

If privacy settings, a proxy or browser compatibility rules hide Brave's hints,
the label falls back to the existing user-agent matcher. Do not promise perfect
browser identification or weaken authentication to improve cosmetic labels.

Automated tests cover exact/absent/malformed/unrelated hints, iOS product tokens,
metadata bounds, unchanged Chrome/Edge labels and current-session identity.
Real authentication and SignalR regression checks remain independent of this
cosmetic detection. No live account or production data is modified by these tests.
