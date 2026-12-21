# Optional Walk-In Acknowledgement And Item Cancellation Reason

## Approved Scope

- [Trello #157](https://trello.com/c/w7uckuTj/157): the walk-in table-opening checkbox is optional. The card attachment identifies the checkbox about informing the guest of the departure time. It does not remove the actual departure time or availability checks.
- [Trello #159](https://trello.com/c/1q53bnwj/159): the reason in the selected-product/quantity cancellation dialog is optional. The card attachment identifies that dialog, not the full-order cancellation or refund form.
- The user explicitly confirmed this scope and preserving existing work. Both cards had no detailed description when inspected. No Trello content or status was changed.

## Contract And Persistence

Existing routes, response DTOs and permissions are unchanged.

- `OpenWalkInTableSessionRequest.customerConsent` may be omitted and defaults to `false`. Both checked and unchecked values are accepted. The first opening audit stores the actual supplied value, never a fabricated `true`. A replay returns the original session without rewriting its original audit; the existing table/people/departure-time/actor identity checks remain authoritative.
- `expectedMustVacateAt` remains required and is compared with the live server calculation under the existing schedule/table locks. Active waiter, tenant, contract, capacity, working-hours, reservation-buffer and duplicate-opening protections remain.
- `CancelOrderItemsRequest.reason` accepts an omitted field, `null`, empty text or whitespace. These all normalize to `""` for existing non-null persistence fields. No schema change or migration is needed.
- A provided nonempty reason is trimmed and retains the existing 3-500 character validation. Existing named errors remain. Old nonempty records and request replays keep their original behavior.
- For the same partial-cancellation UUID, canonical empty variants are equivalent. A different meaningful reason, actor, order or quantity selection still conflicts; no duplicate cancellation, stock operation, audit or notification is introduced.
- Preparing selected-item requests still require the existing customer-to-waiter-to-kitchen routing or direct waiter-to-kitchen routing. The server passes its validated selected-line snapshot into the shared request policy. No client flag weakens a full-order request.
- Full-order cancellation/request reasons and kitchen decision reasons remain mandatory. Refund, departure, moderation and feedback reasons are not changed.
- Selecting every remaining line through the item dialog may cancel that order, but does not close the table session or create a refund/payment. Existing stock, bill and eligibility rules apply atomically.

## Localization

The frontend handoff has 6 keys per language (18 values): one new optional item-reason label and five existing text updates. They are synchronized into the existing walk-in and item-cancellation resources. Other resource values and placeholders are preserved. Published administrator-customized translations are not mutated by this local source change.

## Verification Boundaries

Focused policy/MVC and isolated PostgreSQL checks cover omitted/blank values, actual audit booleans, unchanged terms/role boundaries, replay and concurrency, all-remaining selection, preparing approval/decision rules and unchanged stock/bill behavior. Counts and per-run results are recorded outside Git in the task verification manifest.

MVC binding tests use production controllers with a synthetic authentication handler and mocked mediator. PostgreSQL service tests use real repositories/transactions in an owned temporary cluster, with synthetic fixtures. These are separate layers, not a combined browser/backend E2E or real JWT/provider test. Frontend browser tests use mock API fixtures.

No production API/DB/provider mutation, real migration, stage, commit, push, merge or deployment is included. Roll out the compatible backend before enabling the optional inputs in the frontend; no fake reason or forced-true fallback is used against an older backend.
