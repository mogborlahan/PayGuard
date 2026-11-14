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

const delivery = (status, hasReissue = true) => ({
  id: 'txn-1',
  status,
  hasReissueAvailable: hasReissue,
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
async function renderCard({deliveryStatus, viewer = 'seller', mockEnabled = false, hasReissue = true}) {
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
      if (url.endsWith('/delivery')) return deliveryStatus ? delivery(deliveryStatus, hasReissue) : null;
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

/**
 * Executes the inline <script> the card embeds, and reports what it called.
 *
 * Asserting the script's *text* is not enough: it is built by string concatenation,
 * so a dropped `+` or a stray quote would emit syntactically invalid JavaScript that
 * still contains every substring the other tests look for. The browser would throw on
 * it and the dispatch call would simply never happen. Running it is what closes that
 * hole — and it needs no DOM beyond a `getElementById` that returns a fake element.
 */
async function runInlineScript(html) {
  const match = html.match(/<script>([\s\S]*?)<\/script>/);
  assert.ok(match, 'the card must embed an auto-trigger script');
  const code = match[1];

  const calls = {posted: [], watched: [], elements: []};
  const element = id => ({id, style: {display: ''}, focus() { calls.elements.push(id + '.focus'); }});
  const elements = new Map();

  const scriptSandbox = {
    console,
    JSON,
    setTimeout: fn => { pending.push(fn); return 0; },
    document: {
      getElementById(id) {
        if (!elements.has(id)) elements.set(id, element(id));
        return elements.get(id);
      },
    },
    apiPost: async (url, body) => { calls.posted.push({url, body}); return {ok: true}; },
    startDispatchStatusWatch: id => { calls.watched.push(id); },
  };
  scriptSandbox.startDispatchStatusWatch.__watched = calls.watched;

  const pending = [];
  const context = vm.createContext(scriptSandbox);

  // Throws on invalid JavaScript, which is the assertion that matters.
  vm.runInContext('(function(){' + code + '})()', context, {filename: 'dispatchCard.inline.js'});
  for (const fn of pending.splice(0)) await fn();

  return {calls, code};
}

/**
 * Runs one tick of the shipped status watcher and reports whether it re-rendered.
 *
 * This is the behavioural half of the ownership check. The string assertions below prove
 * the code mentions `pgOwner`; only running it proves the watcher actually *refuses* to
 * re-render. A verdict that arrives while the seller is looking at a different transaction
 * must leave the screen alone — the overlay is only ever removed by closeModal, so without
 * this the seller gets dragged back into a call they walked away from, at the exact moment
 * they decided to do something else.
 */
async function runWatcherVerdict({owner, verdictStatus = 'DispatchLocked'}) {
  const state = {ticks: 0, renders: 0, cleared: 0, overlay: null};

  const explicit = {
    console, Date, JSON, Math, Promise, Set, Map, Number, String, Boolean,
    Array, Object, RegExp, Error, parseInt, parseFloat, isNaN,
    state: {
      user: {id: SELLER_ID},
      mockEnabled: false,
      showMockActions: false,
      activeRole: 'Seller',
    },
    sameUser: (a, b) => String(a).toLowerCase() === String(b).toLowerCase(),
    apiGet: async url => {
      if (url.startsWith('/escrow/')) return TXN;
      if (url.endsWith('/delivery')) return delivery(verdictStatus);
      return null;
    },
    apiPost: async () => ({ok: true}),
    // A re-render always routes through openModal, so counting it detects showTransactionDetail
    // being re-entered without having to stub a function declared in the file under test.
    openModal: () => { state.renders++; },
    closeModal: () => {},
    toast: () => {},
    setTimeout: () => 0,
    // A truthy handle: stopDispatchStatusWatch() only calls clearInterval when the timer it
    // is holding is truthy, so a stub returning 0 would silently disable the self-stop.
    setInterval: fn => { state.tick = fn; return 1; },
    clearInterval: () => { state.cleared++; },
    document: {
      getElementById(id) {
        if (id !== 'modalOverlay') return null;
        if (owner === undefined) return null;
        return {dataset: {pgOwner: owner}};
      },
    },
  };

  const sandbox = new Proxy(explicit, {
    has: () => true,
    get: (target, key) => {
      if (key === Symbol.unscopables || key === 'then' || typeof key === 'symbol') return undefined;
      if (key in target) return target[key];
      return () => '';
    },
    set: (target, key, value) => { target[key] = value; return true; },
  });

  const context = vm.createContext(sandbox);
  vm.runInContext(SOURCE, context, {filename: 'transactions.js'});

  context.startDispatchStatusWatch('txn-1');
  assert.equal(typeof state.tick, 'function', 'the watcher must arm an interval');
  state.ticks++;
  await state.tick();
  // The watcher re-renders without awaiting it (it is already stopping), so the re-render's
  // own awaits settle on later microtasks. Drain them before deciding whether it happened.
  for (let i = 0; i < 10; i++) await new Promise(resolve => setImmediate(resolve));

  return state;
}

test('waiting seller sees the IVR status and dispatch code verification box in production', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: false});

  assert.match(html, /Dispatch Code<\/div>/, 'the card is titled "Dispatch Code" while waiting');
  assert.match(html, /id="dispatchCallPlacing"/, 'shows the "calling rider" state');
  assert.match(html, /id="dispatchCallReady"/, 'ships the post-call state to reveal');
  assert.match(html, /Re-send dispatch call to rider/, 'keeps the manual re-call escape hatch');

  assert.match(html, /id="dispatchCodeInput"/, 'seller enters the dispatch code read back by the rider');
  assert.match(html, /verifySellerDispatchCode\('txn-1'\)/, 'wires submission to verify-dispatch-code');
  assert.doesNotMatch(html, /verifyAndConfirmDispatch/, 'no button wired to the mock DTMF route');
});

test('waiting seller in a mock-capable environment also verifies via verifySellerDispatchCode', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: true});

  assert.match(html, /id="dispatchCodeInput"/);
  assert.match(html, /verifySellerDispatchCode\('txn-1'\)/);
  assert.doesNotMatch(html, /verifyAndConfirmDispatch/, 'no button wired to the mock DTMF route');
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

test('the emitted auto-trigger script is valid JavaScript and does what it claims', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: false});

  // runInlineScript throws on a syntax error, which is the point: the script is
  // assembled by string concatenation inside the card.
  const {calls} = await runInlineScript(html);

  assert.deepEqual(
    calls.posted.map(c => c.url),
    ['/delivery/txn-1/trigger-dispatch-call'],
    'exactly one dispatch call, to the transaction being viewed',
  );
  assert.deepEqual(calls.watched, ['txn-1'],
    'the watcher starts with the transaction id, so it watches the right record');
  assert.deepEqual(calls.elements, ['dispatchCodeInput.focus'],
    'focuses the seller dispatch code input once rendered');
});

test('the auto-trigger focuses the code box in both mock and production modes', async () => {
  const mocked = await runInlineScript(
    (await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: true})).html);
  assert.deepEqual(mocked.calls.elements, ['dispatchCodeInput.focus']);

  const production = await runInlineScript(
    (await renderCard({deliveryStatus: 'DispatchPinIssued', mockEnabled: false})).html);
  assert.deepEqual(production.calls.elements, ['dispatchCodeInput.focus']);
});

test('a verified dispatch runs no auto-trigger side effects at all', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchConfirmed', mockEnabled: true});
  const {calls} = await runInlineScript(html);

  assert.deepEqual(calls.posted, [], 'never re-dial a rider whose code already verified');
  assert.deepEqual(calls.watched, [], 'the seller is no longer waiting on a call');
});

test('a locked dispatch explains itself and offers a way out', async () => {
  // Three failed DTMF attempts leave the record at DispatchLocked. The watcher treats that
  // as a verdict worth re-rendering for, so the card MUST have a state to render — if it
  // does not, the seller is re-opened onto a modal that says nothing about what went wrong
  // or what to do next, which is the exact "present and failing" shape this task removes.
  const {html} = await renderCard({deliveryStatus: 'DispatchLocked', mockEnabled: false, hasReissue: true});

  assert.match(html, /Dispatch Code Failed/);
  assert.match(html, /three times/, 'says what actually happened, not just "error"');
  assert.match(html, /reissueDelivery\('txn-1'\)/, 'offers the real recovery action');
  assert.doesNotMatch(html, /dispatchCodeInput/, 'no code box on a locked dispatch');
  assert.doesNotMatch(html, /completeDispatchAfterIvr/, 'the IVR never verified anything here');
});

test('a locked dispatch with no re-issues left says so instead of offering a dead button', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchLocked', mockEnabled: false, hasReissue: false});

  assert.match(html, /escalated for review/);
  assert.doesNotMatch(html, /reissueDelivery/, 'a button that always fails is worse than none');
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

test('the modal records which transaction it belongs to', () => {
  const appSource = readFileSync(
    new URL('../../src/PayGuard.Web/wwwroot/app/app.js', import.meta.url),
    'utf8',
  );

  // The watcher re-renders the transaction detail when the IVR reaches a verdict, and the
  // overlay outlives sidebar navigation — only closeModal removes it. Without an owner tag
  // the watcher cannot tell "the seller is watching this call" from "the seller is looking
  // at something else and this modal is just still on screen", and would yank them back.
  const openModal = appSource.slice(appSource.indexOf('function openModal'),
    appSource.indexOf('function openModal') + 800);
  assert.match(openModal, /pgOwner/,
    'openModal must tag the overlay with its owner');
  assert.match(openModal, /function openModal\(width, content, owner\)/,
    'openModal must accept an owner argument');

  const tx = readFileSync(
    new URL('../../src/PayGuard.Web/wwwroot/app/transactions.js', import.meta.url),
    'utf8',
  );
  assert.match(tx, /openModal\(640,[\s\S]*?,\s*id\);/,
    'the transaction detail must pass its id as the owner');
});

test('the watcher refuses to re-render a modal that is no longer this transaction', () => {
  const tx = readFileSync(
    new URL('../../src/PayGuard.Web/wwwroot/app/transactions.js', import.meta.url),
    'utf8',
  );
  const watcher = tx.slice(tx.indexOf('function startDispatchStatusWatch'));

  assert.match(watcher, /dataset\.pgOwner/,
    'the ownership check is the whole point of the re-render path');
  // And it must be a comparison against this transaction, not merely a presence check.
  assert.match(watcher, /pgOwner\s*!==\s*String\(id\)/,
    'presence alone is not enough — a different transaction is still a different owner');
});

test('a verdict re-renders when the open modal is still this transaction', async () => {
  const state = await runWatcherVerdict({owner: 'txn-1'});

  assert.equal(state.renders, 1,
    'the seller waiting on this call must be shown the outcome when it arrives');
  assert.ok(state.cleared > 0, 'the watcher must stop itself once it has a verdict');
});

test('a verdict does not re-render a modal owned by another transaction', async () => {
  const state = await runWatcherVerdict({owner: 'txn-OTHER'});

  assert.equal(state.renders, 0,
    'the overlay outlives navigation, so a verdict for a transaction the seller has moved ' +
    'on from must not drag them back into it');
  assert.ok(state.cleared > 0,
    'the watcher must still stop itself — bailing out must not leave a timer running');
});

test('a verdict with no open modal re-renders nothing and still stops the watcher', async () => {
  const state = await runWatcherVerdict({owner: undefined});

  assert.equal(state.renders, 0, 'no modal means no owner, so there is nothing to update');
  assert.ok(state.cleared > 0, 'an unverifiable owner must fail safe, not poll forever');
});
