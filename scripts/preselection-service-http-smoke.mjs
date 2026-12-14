import assert from 'node:assert/strict';
import { randomUUID } from 'node:crypto';

const base = new URL(process.env.ECAFE_D_API_URL);
assert.equal(base.hostname, '127.0.0.1');
assert.equal(base.protocol, 'http:');
assert.notEqual(base.port, '');
const run = process.env.ECAFE_D_RUN_ID;
assert.match(run, /^[0-9a-f-]{36}$/i);

// Yalniz backendin teze yaratdigi isolated proof ile HTTP mutasiyasina kecir.
const proof = await fetch(new URL('/__ecafe_d__/fixture', base), { headers: { 'X-Ecafe-D-Run': run } }).then(r => r.json());
assert.equal(proof.runId, run);
assert.equal(proof.isolated, true);
assert.match(proof.databaseName, /^ecafe_stock_test_[0-9a-f]{32}$/);

// Envelope ve error statusunu yoxlayir; biznes neticelerini hec vaxt saxta cavabla evez etmir.
async function api(actor, method, path, body, headers = {}) {
  const response = await fetch(new URL(`/api/v1${path}`, base), {
    method, headers: { 'X-Ecafe-D-Run': run, 'X-Ecafe-D-Actor': actor, 'Content-Type': 'application/json', ...headers },
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const value = await response.text();
  assert.ok(response.ok, `${method} ${path} ${response.status}: ${value}`);
  return JSON.parse(value).data;
}

const r = proof.restaurantId;
const settings = await api('manager', 'GET', `/restaurants/${r}/reservation-preselection`);
assert.equal(settings.enabled, false);
await api('manager', 'PUT', `/restaurants/${r}/reservation-preselection`, { enabled: true, expectedVersion: settings.version });
const menu = await api('customer', 'GET', `/public/restaurants/${r}/menu`);
assert.ok(menu.flatMap(c => c.items).some(i => i.id === proof.itemIds[0]));
const availability = await api('customer', 'GET', `/public/restaurants/${r}/tables/availability?reservedAt=${encodeURIComponent(proof.reservedAt)}`);
assert.ok(availability.tables.some(t => t.id === proof.tableId));
const reservation = await api('customer', 'POST', `/restaurants/${r}/reservations`, {
  tableId: proof.tableId, reservedAt: proof.reservedAt, peopleCount: proof.peopleCount, expectedDepositAmount: 0,
  preselectionRequestId: randomUUID(), preselectionItems: [{ itemId: proof.itemIds[0], quantity: 2, note: 'less salt' }],
});
const id = reservation.id;
const selection = await api('customer', 'GET', `/reservations/${id}/preselection`);
await api('waiter', 'POST', `/restaurants/${r}/reservations/${id}/arrival`);
await api('waiter', 'POST', `/restaurants/${r}/reservations/${id}/check-in`);
const seated = await api('customer', 'GET', `/public/reservations/${id}`);
const quote = await api('customer', 'POST', `/reservations/${id}/arrival-offer/quotes`, {
  requestId: randomUUID(), expectedSelectionRevision: selection.revision, expectedOfferRevision: 0, excludedItemIds: [],
});
const offer = quote.context.offer;
const receipt = await api('customer', 'POST', `/reservations/${id}/arrival-offer/consents`, {
  requestId: randomUUID(), offerId: offer.id, expectedOfferRevision: offer.revision, accepted: true,
});
const conversion = await api('waiter', 'POST', `/restaurants/${r}/service/reservations/${id}/order-conversion`, {
  requestId: randomUUID(), expectedTableSessionId: seated.tableSessionId, expectedSelectionRevision: selection.revision,
  offerId: offer.id, expectedOfferRevision: offer.revision, consentId: receipt.consent.id,
});
const sid = seated.tableSessionId;
const oid = conversion.context.conversion.order.id;
await api('waiter', 'POST', `/restaurants/${r}/table-sessions/${sid}/orders/${oid}/send-to-kitchen`);
for (const action of ['accept', 'start', 'ready']) await api('kitchen', 'POST', `/restaurants/${r}/kitchen/orders/${oid}/${action}`);
await api('waiter', 'POST', `/restaurants/${r}/table-sessions/${sid}/orders/${oid}/serve`);
const payment = await api('customer', 'POST', `/table-sessions/${sid}/bill/checkout`, undefined, { 'Idempotency-Key': randomUUID() });
await api('customer', 'POST', `/table-sessions/${sid}/bill/payments/${payment.id}/test-outcome`, { outcome: 'Succeeded' });
await api('waiter', 'POST', `/restaurants/${r}/reservations/${id}/complete-service`);
console.log('Real local service-HTTP creation-to-settlement smoke passed; no browser or real bank claim.');
