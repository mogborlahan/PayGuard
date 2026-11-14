/**
 * Node tests for the seller dispatch form in
 * src/PayGuard.Web/wwwroot/app/transactions.js and mobile counterparts.
 *
 * Covers the redesigned dispatch workflow:
 * - No server-side pin pre-minting (/open-dispatch-form) or plaintext pin display.
 * - Grouped Informal Courier (Dispatch Rider, Bus Park) vs Formal Courier options.
 * - Informal "Pickup Station or Park *" field and camera capture input.
 * - High-value (> ₦500,000) advisory with Continue / Switch buttons instead of hard-blocking.
 * - Formal Courier service, drop-off location, tracking number, and delivery type.
 *
 * Run: node --test "tests/web/*.test.mjs"
 */
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';

const SOURCE = readFileSync(
  new URL('../../src/PayGuard.Web/wwwroot/app/transactions.js', import.meta.url),
  'utf8',
);
const MOBILE_SOURCE = readFileSync(
  new URL('../../src/PayGuard.Mobile/src/screens/transactions/TransactionDetailScreen.tsx', import.meta.url),
  'utf8',
);
const MOBILE_LIST_SOURCE = readFileSync(
  new URL('../../src/PayGuard.Mobile/src/screens/transactions/TransactionsScreen.tsx', import.meta.url),
  'utf8',
);

const SELLER_ID = '11111111-1111-1111-1111-111111111111';
const makeTxn = (amount = 50000) => ({
  id: 'txn-1',
  reference: 'PG-REF-1',
  status: 'Funded',
  amount,
  currency: 'NGN',
  buyerId: '22222222-2222-2222-2222-222222222222',
  sellerId: SELLER_ID,
  sellerName: 'Ada Seller',
  buyerName: 'Ben Buyer',
});

const esc = s =>
  String(s ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

async function renderDispatchForm({amount = 50000} = {}) {
  const captured = {};
  const posted = [];
  const toasts = [];

  const elements = new Map();
  const getEl = id => {
    if (!elements.has(id)) {
      elements.set(id, {
        id,
        value: id === 'dispType' ? 'InformalRider' : id === 'dispCourierDeliveryType' ? 'Pickup' : '',
        checked: false,
        disabled: false,
        style: {},
        textContent: '',
      });
    }
    return elements.get(id);
  };

  const explicit = {
    console,
    Date,
    JSON,
    Math,
    Promise,
    Set,
    Map,
    Number,
    String,
    Boolean,
    Array,
    Object,
    RegExp,
    Error,
    parseInt,
    parseFloat,
    isNaN,
    setTimeout: () => 0,
    clearTimeout: () => {},
    setInterval: () => 0,
    clearInterval: () => {},
    esc,
    $: getEl,
    state: {
      user: {id: SELLER_ID},
      mockEnabled: false,
      showMockActions: false,
      activeRole: 'Seller',
    },
    sameUser: (a, b) => String(a).toLowerCase() === String(b).toLowerCase(),
    apiGet: async url => (url.startsWith('/escrow/') ? makeTxn(amount) : null),
    apiPost: async (url, body) => {
      posted.push({url, body});
      return {ok: true};
    },
    openModal: (width, html, owner) => {
      captured.width = width;
      captured.html = html;
      captured.owner = owner;
    },
    closeModal: () => {},
    toast: msg => toasts.push(msg),
  };

  const sandbox = new Proxy(explicit, {
    has: () => true,
    get: (target, key) => {
      if (key === Symbol.unscopables || key === 'then' || typeof key === 'symbol') return undefined;
      if (key in target) return target[key];
      return () => '';
    },
    set: (target, key, value) => {
      target[key] = value;
      return true;
    },
  });

  const context = vm.createContext(sandbox);
  vm.runInContext(SOURCE, context, {filename: 'transactions.js'});

  await context.showDispatchForm('txn-1');
  return {html: captured.html, owner: captured.owner, posted, toasts, elements, context};
}

test('opening the dispatch form does not pre-mint or display split pins', async () => {
  const {html, posted} = await renderDispatchForm();

  assert.equal(posted.length, 0, 'showDispatchForm must not call /open-dispatch-form');
  assert.doesNotMatch(html, /6-digit handoff code/i);
  assert.doesNotMatch(html, /sellerPin|buyerPin/i);
});

test('dispatch form groups Informal Courier and Formal Courier methods and includes camera + Pickup Station or Park', async () => {
  const {html} = await renderDispatchForm();

  assert.match(html, /<optgroup label="Informal Courier">/);
  assert.match(html, /<option value="InformalRider">Dispatch Rider<\/option>/);
  assert.match(html, /<option value="BusPark">Bus Park<\/option>/);
  assert.match(html, /<optgroup label="Formal Courier">/);
  assert.match(html, /<option value="FormalCourier">Formal Courier/);
  assert.match(html, /Pickup Station or Park \*/);
  assert.match(html, /accept="image\/\*" capture="environment"/);
  assert.match(html, /id="dispCourierName"/);
  assert.match(html, /id="dispCourierDropOff"/);
  assert.match(html, /id="dispTrackingCode"/);
  assert.match(html, /id="dispCourierDeliveryType"/);
});

test('high-value transactions (> N500,000) show advisory with Continue and Switch buttons', async () => {
  const {html, elements, context} = await renderDispatchForm({amount: 600000});

  assert.match(html, /id="dispHighValueWarning"/);
  assert.match(html, /advised to be dispatched using Formal Couriers/i);
  assert.match(html, /onclick="continueInformalHighValue\(\)"/);
  assert.match(html, /onclick="switchToFormalCourier\(\)"/);

  // Before Continue/Switch, high-value warning is shown and submit stays blocked
  assert.equal(elements.get('dispHighValueWarning').style.display, 'block');
  assert.equal(elements.get('dispSubmitBtn').disabled, true);

  // Clicking Continue accepts the advisory and hides the banner
  context.continueInformalHighValue();
  assert.equal(elements.get('dispHighValueWarning').style.display, 'none');

  // Clicking Switch changes the method to FormalCourier and enables submit
  context.switchToFormalCourier();
  assert.equal(elements.get('dispType').value, 'FormalCourier');
  assert.equal(elements.get('dispSubmitBtn').disabled, false);
});

test('web and mobile keep consistent informal location label "Pickup Station or Park"', () => {
  for (const [name, source] of [
    ['web', SOURCE],
    ['mobile detail', MOBILE_SOURCE],
    ['mobile list', MOBILE_LIST_SOURCE],
  ]) {
    assert.ok(
      source.includes('Pickup Station or Park'),
      `${name} must use label "Pickup Station or Park"`,
    );
  }
});

test('no client still tells the seller to write the transaction reference', () => {
  for (const [name, source] of [
    ['web', SOURCE],
    ['mobile detail', MOBILE_SOURCE],
    ['mobile list', MOBILE_LIST_SOURCE],
  ]) {
    const offenders = source.match(/slip with the transaction reference[^'"<]*/gi) ?? [];
    assert.deepEqual(offenders, [], `${name} still tells the seller to write the reference`);
  }
});
