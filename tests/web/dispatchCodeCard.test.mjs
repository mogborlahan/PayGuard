/**
 * Node tests for the seller Dispatch Code card in
 * src/PayGuard.Web/wwwroot/app/transactions.js (DD-T03).
 *
 * The card is the only production route to completing the dispatch leg, so these
 * tests assert the rendered markup, not just the helpers. The real shipped file is
 * evaluated in a `vm` context with stubbed browser globals, and `openModal` captures
 * the HTML `showTransactionDetail` produced.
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

const SELLER_ID = '11111111-1111-1111-1111-111111111111';
const BUYER_ID = '22222222-2222-2222-2222-222222222222';

const TXN = {
  id: 'txn-1',
  reference: 'PG-REF-1',
  status: 'InProgress',
  amount: 50000,
  currency: 'NGN',
  buyerId: BUYER_ID,
  sellerId: SELLER_ID,
  sellerName: 'Ada Seller',
  buyerName: 'Ben Buyer',
};

const delivery = status => ({
  id: 'txn-1',
  status,
  dispatchedAt: '2026-09-27T10:00:00Z',
  riderOrBusName: 'Rider B',
  lastStillWaitingPing: null,
});

/**
 * Evaluates the shipped transactions.js and returns the HTML it would render.
 *
 * The sandbox is a Proxy: anything the file references that this test does not care
 * about resolves to a no-op returning '', so the harness stays robust against
 * unrelated helpers (formatters, icon maps, timeline builders) without stubbing each
 * one by hand. The identifiers that DO matter — state, apiGet, openModal — are
 * explicit.
 */
async function renderCard({deliveryStatus, viewer = 'seller', mockEnabled = false}) {
  const captured = {};
  const posted = [];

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
    state: {
      user: {id: viewer === 'seller' ? SELLER_ID : BUYER_ID},
      mockEnabled,
      showMockActions: false,
      activeRole: viewer === 'seller' ? 'Seller' : 'Buyer',
    },
    sameUser: (a, b) => String(a).toLowerCase() === String(b).toLowerCase(),
    apiGet: async url => {
      if (url.startsWith('/escrow/')) return TXN;
      if (url.endsWith('/delivery')) return deliveryStatus ? delivery(deliveryStatus) : null;
      if (url.endsWith('/return')) return null;
      return null;
    },
    apiPost: async (url, body) => {
      posted.push({url, body});
      return {ok: true};
    },
    openModal: (width, html) => {
      captured.width = width;
      captured.html = html;
    },
    closeModal: () => {},
    toast: () => {},
  };

  const sandbox = new Proxy(explicit, {
    has: () => true,
    get: (target, key) => {
      // Promise resolution and with-statement probing must see "absent", not a stub.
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

  await context.showTransactionDetail('txn-1');
  assert.ok(typeof captured.html === 'string', 'openModal must have been called');
  return {html: captured.html, posted, context};
}

test('waiting seller sees the IVR-waiting card and no code box in production', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: false});

  assert.match(html, /Dispatch Code<\/div>/, 'the card is titled "Dispatch Code" while waiting');
  assert.match(html, /id="dispatchCallPlacing"/, 'shows the "calling rider" state');
  assert.match(html, /id="dispatchCallReady"/, 'ships the post-call state to reveal');
  assert.match(html, /Re-send dispatch call to rider/, 'keeps the manual re-call escape hatch');

  // The whole point of DD-T03: no production affordance that posts to the [MockOnly] route.
  assert.doesNotMatch(html, /dispatchCodeInput/, 'no code input outside a mock-capable environment');
  assert.doesNotMatch(html, /verifyAndConfirmDispatch/, 'no button wired to the mock DTMF route');
});

test('waiting seller in a mock-capable environment gets the DTMF simulator', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: true});

  assert.match(html, /id="dispatchCodeInput"/);
  assert.match(html, /verifyAndConfirmDispatch\('txn-1'\)/);
  assert.match(html, /development only/);
});

test('waiting seller gets exactly one dispatch call and a status watcher', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: false});

  const triggers = html.match(/trigger-dispatch-call/g) || [];
  assert.equal(triggers.length, 1, 'the auto-trigger must fire once, not per re-render segment');
  assert.match(html, /startDispatchStatusWatch\("txn-1"\)/,
    'the watcher carries the IVR verdict back into the open modal');
});

test('DispatchConfirmed shows the completion step instead of the waiting copy', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchConfirmed', mockEnabled: false});

  assert.match(html, /Dispatch Code Verified/);
  assert.match(html, /completeDispatchAfterIvr\('txn-1'\)/,
    'the real confirm-dispatch endpoint is now reachable from the web app');
  assert.doesNotMatch(html, /id="dispatchCallPlacing"/, 'no "calling rider" state once verified');
  assert.doesNotMatch(html, /trigger-dispatch-call/, 'a verified dispatch must not re-dial the rider');
});

test('DispatchConfirmed does not re-expose the code box even where mock is on', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchConfirmed', mockEnabled: true});

  assert.doesNotMatch(html, /dispatchCodeInput/,
    'the code is already accepted; the box would only confuse');
  assert.match(html, /completeDispatchAfterIvr/);
});

test('the card is seller-only and absent before a dispatch code exists', async () => {
  const buyer = await renderCard({deliveryStatus: 'DispatchPinIssued', viewer: 'buyer', mockEnabled: true});
  assert.doesNotMatch(buyer.html, /dispatchCodeSection/, 'the buyer never sees the seller dispatch card');

  const notYet = await renderCard({deliveryStatus: 'AwaitingDispatch', mockEnabled: true});
  assert.doesNotMatch(notYet.html, /dispatchCodeSection/, 'no card before the dispatch form is submitted');
});

test('the mock DTMF route is reachable from exactly one guarded function', () => {
  // Count call sites, not the string: the route is named in a comment too, and a comment
  // is not a production dependency.
  const callSites = SOURCE.split("apiPost('/delivery/mock-enter-dtmf").length - 1;
  assert.equal(callSites, 1,
    'mock-enter-dtmf must have exactly one caller — a second is a second production dependency');

  // And that one caller must refuse before it touches the network when mock is off.
  const fn = SOURCE.slice(SOURCE.indexOf('async function verifyAndConfirmDispatch'));
  const guard = fn.slice(0, fn.indexOf('apiPost'));
  assert.match(guard, /state\.mockEnabled !== true/, 'the mock path fails closed on the capability flag');
  assert.doesNotMatch(guard.slice(0, guard.indexOf('state.mockEnabled')), /apiPost/,
    'the capability check must come before any request');
});

test('closing the modal stops the status watcher', () => {
  const appSource = readFileSync(
    new URL('../../src/PayGuard.Web/wwwroot/app/app.js', import.meta.url),
    'utf8',
  );
  const closeModal = appSource.slice(appSource.indexOf('function closeModal'));
  assert.match(closeModal.slice(0, 400), /stopDispatchStatusWatch/,
    'a watcher left running would re-open a modal the seller already closed');
});
