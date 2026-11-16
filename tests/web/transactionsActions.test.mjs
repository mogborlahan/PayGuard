/**
 * Node tests for the pure transactions-row actions builder
 * (src/PayGuard.Web/wwwroot/app/transaction-row-actions.js).
 *
 * Run: node --test "tests/web/*.test.mjs"
 */
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {createRequire} from 'node:module';

const require = createRequire(import.meta.url);
// Loads the browser-style script; with no `window` it attaches the builder to globalThis.
require('../../src/PayGuard.Web/wwwroot/app/transaction-row-actions.js');

const build = globalThis.buildTransactionActionsCell;
assert.equal(typeof build, 'function', 'buildTransactionActionsCell must be exposed');

// Injected helper (mirror app.js semantics closely enough for assertions).
const sameUser = (a, b) => !!a && !!b && String(a).trim().toLowerCase() === String(b).trim().toLowerCase();
const USER_ID = 'ME-USER-ID';
const ctx = overrides => ({
  showMock: false,
  userId: USER_ID,
  sameUser,
  ...overrides,
});

const base = overrides => ({
  id: 'txn-1',
  reference: 'REF-1',
  status: 'Funded',
  displayStatus: 'Funded',
  amount: 50000,
  buyerId: 'OTHER-BUYER',
  sellerId: USER_ID,
  ...overrides,
});

test('refunded row (displayStatus Refunded over PayoutInitiated) → single disabled Refunded tag, no actions', () => {
  const html = build(base({status: 'PayoutInitiated', displayStatus: 'Refunded'}), ctx());
  assert.match(html, /<button[^>]*disabled[^>]*>Refunded<\/button>/);
  assert.doesNotMatch(html, /onclick/);
  assert.doesNotMatch(html, />View</);
});

test('refunded row (status Refunded) → disabled Refunded tag, no actions', () => {
  const html = build(base({status: 'Refunded', displayStatus: 'Refunded'}), ctx());
  assert.match(html, /disabled[^>]*>Refunded<\/button>/);
  assert.doesNotMatch(html, /onclick/);
});

test('refunded row (refundedAt set, status PayoutSettled) → disabled Refunded tag, no actions', () => {
  const html = build(base({status: 'PayoutSettled', refundedAt: '2026-08-06T10:00:00Z'}), ctx());
  assert.match(html, /disabled[^>]*>Refunded<\/button>/);
  assert.doesNotMatch(html, /onclick/);
});

test('refunded row cannot leak delivery shortcut buttons (Rider Arrived etc.)', () => {
  const html = build(
    base({status: 'PayoutFailed', displayStatus: 'Refunded', deliveryStatus: 'InTransit', buyerId: USER_ID}),
    ctx({isBuyer: true}),
  );
  assert.match(html, /disabled[^>]*>Refunded<\/button>/);
  assert.doesNotMatch(html, /Rider Arrived|Enter Delivery Code|Package Received/);
});

test('cancelled row → single disabled View tag, no actions', () => {
  const html = build(base({status: 'Cancelled', displayStatus: 'Cancelled'}), ctx());
  assert.match(html, /<button[^>]*disabled[^>]*>View<\/button>/);
  assert.doesNotMatch(html, /onclick/);
  assert.doesNotMatch(html, /Refunded/);
});

test('active funded row (seller view) → View + Dispatch buttons', () => {
  const html = build(base(), ctx({isBuyer: false}));
  assert.match(html, />View</);
  assert.match(html, /onclick="showDispatchForm/);
  assert.doesNotMatch(html, /disabled[^>]*>Refunded</);
});

test('active funded row (viewer is the buyer) → NO Dispatch button (role-gated)', () => {
  const html = build(base({sellerId: 'OTHER-SELLER', buyerId: USER_ID}), ctx({isBuyer: true}));
  assert.match(html, />View</);
  assert.doesNotMatch(html, /Dispatch/);
});

test('Delivered row (seller) → Release button', () => {
  const html = build(base({status: 'Delivered', displayStatus: 'Delivered'}), ctx());
  assert.match(html, /onclick="releaseFunds/);
});

test('Delivered row (buyer) → Release button', () => {
  const html = build(
    base({status: 'Delivered', displayStatus: 'Delivered', sellerId: 'OTHER-SELLER', buyerId: USER_ID}),
    ctx({isBuyer: true}),
  );
  assert.match(html, /onclick="releaseFunds/);
});

// Golden byte-for-byte assertion: proves the extraction preserved the original
// inline HTML exactly (a whitespace/quote drift in any concatenated branch
// would surface here), and guards against future drift.
test('golden: a rich active row produces the exact pre-extraction HTML string', () => {
  const txn = base({
    buyerId: USER_ID, // both roles → rider-arrival shortcut also renders
    deliveryStatus: 'InTransit',
  });
  const html = build(txn, ctx({showMock: true}));
  assert.equal(
    html,
    `<div class="btn-group"><button class="btn btn-sm btn-primary" onclick="showTransactionDetail('txn-1')">View</button><button class="btn btn-sm btn-success" onclick="showDispatchForm('txn-1')">Dispatch</button><button class="btn btn-sm btn-primary" onclick="riderIsHere('txn-1')">Rider Arrived</button><button class="btn btn-sm btn-purple" onclick="mockDispatchStep('txn-1')">M-Dispatch</button></div>`,
  );
});

test('mock actions only render when showMock is on (M-Dispatch for a funded seller)', () => {
  const hidden = build(base(), ctx({showMock: false}));
  assert.doesNotMatch(hidden, /M-Dispatch/);
  const shown = build(base(), ctx({showMock: true}));
  assert.match(shown, /M-Dispatch/);
});
