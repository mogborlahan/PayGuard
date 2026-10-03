/**
 * Node tests for the IVR outcome and edge-case copy added by DD-T12 in
 * src/PayGuard.Web/wwwroot/app/transactions.js.
 *
 * The five conditions the plan's "Done when" names — NoAnswer, Dropped, Timeout,
 * Locked and Overdue — are all copy a rider or seller reads at the moment something
 * has gone wrong on a call they are waiting on. Each gets a test that drives the
 * delivery record into that state and asserts the exact prescribed sentence reaches
 * the rendered modal, not merely that a helper returns a string.
 *
 * Two harnesses, because they answer different questions:
 *
 *   renderCard — the real shipped file evaluated behind a permissive Proxy sandbox
 *                (same approach as dispatchCodeCard.test.mjs). Good for "what does
 *                the user see", but the Proxy answers ANY unknown identifier with a
 *                stub, so it cannot detect a ReferenceError. Every sentence under
 *                test is routed through `esc(...)`, so `esc` is supplied explicitly
 *                rather than left to the Proxy's `() => ''` catch-all.
 *
 *   loadStrict — evaluates the shipped file with NO catch-all Proxy, exactly as a
 *                browser would, and asserts that it loads and that the re-send
 *                handlers actually run. This is what catches a helper declared in a
 *                scope the caller cannot reach: under the permissive sandbox that
 *                bug is invisible and the tests stay green while every real re-send
 *                click throws.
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

// Verbatim app.js:121. None of the sentences under test contain a character it
// rewrites, so the rendered text must equal the source text exactly.
const esc = s =>
  String(s ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');

// ── The prescribed copy ───────────────────────────────────────────────
// Four IvrCallResult values the client says something for. `Match` deliberately has no
// entry: a verified call is the happy path and must render no warning at all.
const OUTCOME_MESSAGES = {
  NoAnswer: 'Rider unreachable — retry or contact support',
  Dropped: 'Call dropped — call back within 5 minutes to retry, your entry was not recorded',
  Timeout: 'Call timed out — retry or contact support',
  Mismatch: 'Code mismatch — the code entered did not match. A new code reissue is required — contact support',
};

const LOCKOUT_MESSAGES = {
  DispatchLocked: 'A new code reissue is required — contact support',
  DeliveryLocked: 'A new code reissue is required — contact support',
  DeliveryOverdue: 'This delivery is overdue. You can raise a dispute to resolve this.',
};

const BUYER_INSTRUCTION = "Do not let the rider leave until you've given them this code.";

const delivery = (status, {outcome = null, hasReissue = true} = {}) => ({
  id: 'txn-1',
  status,
  hasReissueAvailable: hasReissue,
  dispatchedAt: '2026-09-27T10:00:00Z',
  dispatchType: 'InformalRider',
  riderOrBusName: 'Rider B',
  riderOrBusPhone: '08031234567',
  lastStillWaitingPing: null,
  stillWaitingPingCount: 0,
  latestDispatchCallOutcome: outcome,
});

function buildSandbox({deliveryStatus, outcome, viewer, mockEnabled, hasReissue, captured, posted}) {
  const explicit = {
    console, Date, JSON, Math, Promise, Set, Map, Number, String, Boolean,
    Array, Object, RegExp, Error, parseInt, parseFloat, isNaN,
    setTimeout: () => 0,
    clearTimeout: () => {},
    setInterval: () => 1,
    clearInterval: () => {},
    esc,
    state: {
      user: {id: viewer === 'seller' ? SELLER_ID : BUYER_ID},
      mockEnabled,
      showMockActions: false,
      activeRole: viewer === 'seller' ? 'Seller' : 'Buyer',
    },
    sameUser: (a, b) => String(a).toLowerCase() === String(b).toLowerCase(),
    apiGet: async url => {
      if (url.startsWith('/escrow/')) return TXN;
      if (url.endsWith('/delivery')) {
        return deliveryStatus ? delivery(deliveryStatus, {outcome, hasReissue}) : null;
      }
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
    toast: (msg, kind) => posted.push({toast: msg, kind}),
    document: {getElementById: () => null},
    window: {},
  };

  return new Proxy(explicit, {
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
}

/** Evaluates the shipped transactions.js and returns the HTML showTransactionDetail produced. */
async function renderCard({
  deliveryStatus,
  outcome = null,
  viewer = 'seller',
  mockEnabled = false,
  hasReissue = true,
}) {
  const captured = {};
  const posted = [];
  const sandbox = buildSandbox({
    deliveryStatus, outcome, viewer, mockEnabled, hasReissue, captured, posted,
  });

  const context = vm.createContext(sandbox);
  vm.runInContext(SOURCE, context, {filename: 'transactions.js'});

  await context.showTransactionDetail('txn-1');
  assert.ok(typeof captured.html === 'string', 'openModal must have been called');
  return {html: captured.html, posted};
}

/**
 * Loads the shipped file the way a browser does: plain globals, NO catch-all Proxy.
 *
 * The proxy in renderCard answers `has` with true for every key, so an identifier the
 * file references but never declares resolves to a stub instead of throwing. That is
 * precisely how a helper declared inside `showTransactionDetail` and then called from
 * a top-level handler can ship broken while every render-based test stays green.
 */
function loadStrict({timers = [], posted = [], toasts = []} = {}) {
  const ctx = {
    console, Date, JSON, Math, Promise, Set, Map, Number, String, Boolean,
    Array, Object, RegExp, Error, parseInt, parseFloat, isNaN,
    setTimeout: () => 0,
    clearTimeout: () => {},
    setInterval: fn => {
      timers.push({fn, ms: 1000});
      return timers.length;
    },
    clearInterval: handle => {
      if (handle) timers[handle - 1].cleared = true;
    },
    confirm: () => true,
    state: {user: {id: SELLER_ID}, mockEnabled: false, showMockActions: false, activeRole: 'Seller'},
    sameUser: (a, b) => String(a).toLowerCase() === String(b).toLowerCase(),
    esc,
    $: id => ({id, style: {}, value: '', textContent: '', disabled: false, focus() {}}),
    apiGet: async () => TXN,
    apiPost: async (url, body) => {
      posted.push(url);
      return {ok: true};
    },
    openModal: () => {},
    closeModal: () => {},
    toast: (msg, kind) => toasts.push({toast: msg, kind}),
    document: {getElementById: () => null},
    // app.js globals; only reached if the guard fails open, but supplying them keeps a
    // failed guard from surfacing as an unhandled rejection in an unrelated test.
    renderLoading: () => {},
    renderSidebar: () => {},
    window: {},
  };

  const context = vm.createContext(ctx);
  // In a browser `window` IS the global object, so Object.assign(window, {...}) overwrites
  // the raw top-level function declarations with the guarded wrappers. Making `window` a
  // separate plain object here would quietly skip that overwrite and hide the defect.
  ctx.window = context;
  vm.runInContext(SOURCE, context, {filename: 'transactions.js'});
  return {context, timers, posted, toasts};
}

// ── The three call outcomes a seller is waiting on ────────────────────

for (const [outcome, message] of Object.entries(OUTCOME_MESSAGES)) {
  test(`${outcome} renders its prescribed message for a waiting seller`, async () => {
    const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', outcome});

    assert.ok(
      html.includes(message),
      `${outcome} must render exactly "${message}" — the seller is waiting on a live call ` +
      'and has no other way to learn why nothing happened',
    );
    assert.ok(html.includes('IVR Outcome:'), 'the sentence must be labelled as the call outcome');
  });
}

test('a call that matched renders no warning at all', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchConfirmed', outcome: 'Match'});

  assert.ok(!html.includes('IVR Outcome:'), 'the happy path must not be narrated as an outcome');
  assert.ok(!html.includes(OUTCOME_MESSAGES.NoAnswer), 'no copy borrowed from a failure outcome');
});

test('no recorded outcome renders no outcome block', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', outcome: null});
  assert.ok(!html.includes('IVR Outcome:'),
    'an absent outcome must render nothing rather than a placeholder warning');
});

test('an unknown outcome falls through to no message instead of throwing', async () => {
  // The projection is append-only server-side, so an IvrCallResult this build has never
  // heard of can reach it. The switch must default to null rather than throw.
  const {html} = await renderCard({deliveryStatus: 'DispatchPinIssued', outcome: 'SomeFutureResult'});
  assert.ok(!html.includes('IVR Outcome:'), 'an unrecognised outcome renders no warning');
});

test('the outcome is shown to both roles, not only the seller', async () => {
  const buyer = await renderCard({
    deliveryStatus: 'DispatchPinIssued', outcome: 'NoAnswer', viewer: 'buyer',
  });
  assert.ok(buyer.html.includes(OUTCOME_MESSAGES.NoAnswer),
    'the buyer waiting on the same handoff must see why the call failed');
});

// ── The two lockouts and the overdue case ─────────────────────────────

for (const [status, message] of Object.entries(LOCKOUT_MESSAGES)) {
  test(`${status} renders its prescribed message`, async () => {
    const {html} = await renderCard({deliveryStatus: status});

    assert.ok(html.includes(message), `${status} must render exactly "${message}"`);
    assert.ok(
      html.includes('Locked:') || html.includes('Delivery Overdue:'),
      `${status} must label what the seller is looking at`,
    );
  });
}

test('a locked dispatch still offers the real recovery action', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchLocked', hasReissue: true});
  assert.ok(html.includes("reissueDelivery('txn-1')"),
    'the copy says a reissue is required, so the control that performs it must be present');
});

test('a locked dispatch with no re-issues left says so rather than offering a dead button', async () => {
  const {html} = await renderCard({deliveryStatus: 'DispatchLocked', hasReissue: false});
  assert.ok(html.includes('escalated for review'));
  assert.ok(!html.includes("reissueDelivery('txn-1')"),
    'a button that always fails is worse than none');
});

test('locked and overdue are mutually exclusive — only one banner renders', async () => {
  const locked = await renderCard({deliveryStatus: 'DispatchLocked'});
  assert.ok(!locked.html.includes('You can raise a dispute'),
    'a locked dispatch must not also claim the delivery is overdue');

  const overdue = await renderCard({deliveryStatus: 'DeliveryOverdue'});
  assert.ok(!overdue.html.includes('A new code reissue is required'),
    'an overdue delivery is not a failed code — do not tell the seller to reissue');
});

// ── The buyer's half of the handoff ───────────────────────────────────

test('the buyer is told not to let the rider leave', async () => {
  const {html} = await renderCard({deliveryStatus: 'RiderArrived', viewer: 'buyer'});
  assert.ok(
    html.includes(BUYER_INSTRUCTION),
    'this is the only thing standing between the handoff and a rider driving off with the code',
  );
});

test('the buyer instruction is not shown to the seller', async () => {
  const {html} = await renderCard({deliveryStatus: 'RiderArrived', viewer: 'seller'});
  assert.ok(!html.includes(BUYER_INSTRUCTION),
    'the seller hands the package over; the rider-leaves warning addresses the buyer');
});

// ── The 60s re-send cooldown ──────────────────────────────────────────

test('both re-send handlers are gated by the same 60s cooldown', () => {
  assert.match(SOURCE, /RESEND_COOLDOWN_MS\s*=\s*60000/,
    'the window is a named constant, not a magic number');

  // Each handler must consult the remaining window before it reaches the network: a
  // guard placed after the request would let a determined click spam the IVR anyway.
  for (const name of ['resendDispatchCall', 'resendRiderCode']) {
    const fn = SOURCE.slice(SOURCE.indexOf(`async function ${name}`));
    assert.ok(fn.length > `${name}`.length, `${name} must exist`);

    const beforeNetwork = fn.slice(0, fn.indexOf('apiPost') > 0 ? fn.indexOf('apiPost') : 400);
    assert.match(beforeNetwork, /getResendCooldownRemaining\(\)/,
      `${name} must read the remaining window`);
    assert.match(beforeNetwork, /remaining > 0/, `${name} must compare against a positive remainder`);
    assert.match(beforeNetwork, /setResendCooldown\(\)/, `${name} must arm the window it just read`);
  }
});

test('a blocked re-send tells the seller how long to wait', () => {
  const body = SOURCE.slice(SOURCE.indexOf('async function resendDispatchCall'));
  const guard = body.slice(0, body.indexOf('setResendCooldown'));
  assert.match(guard, /Please wait /,
    'a silently inert link reads as broken; the seller needs the remaining seconds');
});

test('the countdown label is wired to both re-send links', () => {
  assert.match(SOURCE, /function updateResendLinks\(\)/, 'one writer owns both links');
  assert.match(SOURCE, /Re-send in ' \+ remaining \+ 's/);
  assert.match(SOURCE, /Re-announce in ' \+ remaining \+ 's/);
  assert.match(SOURCE, /getElementById\('resendDispatchLink'\)/);
  assert.match(SOURCE, /getElementById\('resendRiderLink'\)/);
});

test('the dispatch card renders the id updateResendLinks looks up', async () => {
  // updateResendLinks reaches each link only through getElementById. An id the card
  // never renders leaves the whole countdown as dead code: the label never changes and
  // pointerEvents is never cleared, stranding the seller on an inert link.
  const dispatch = await renderCard({deliveryStatus: 'DispatchPinIssued'});
  assert.ok(dispatch.html.includes('id="resendDispatchLink"'),
    'the dispatch re-send link must carry the id its countdown targets');

  // The rider link lives on the buyer\'s Delivery Code card, not the dispatch card.
  const rider = await renderCard({deliveryStatus: 'RiderArrived', viewer: 'buyer'});
  assert.ok(rider.html.includes('id="resendRiderLink"'),
    'the rider re-send link must carry its own');
});

// ── Behaviour a permissive sandbox cannot see ─────────────────────────

test('the file evaluates in a browser scope with no unresolved references', () => {
  // loadStrict has no catch-all Proxy, so an identifier the file references but never
  // declares throws here instead of silently resolving to a stub.
  assert.doesNotThrow(() => loadStrict(),
    'a ReferenceError at evaluation time aborts the rest of the script, including the ' +
    'Object.assign(window, ...) export that installs the mock-action guard');
});

test('the mock-action guard installs, so money-moving helpers are unreachable with mock off', async () => {
  // Object.assign(window, {...guardMockActions({...})}) is the single export point that
  // wraps every helper moving real money in a capability check. Any undefined name in
  // that object literal makes the whole statement throw, leaving the RAW helpers on the
  // global object — reachable from the console with no check at all.
  const {context, posted, toasts} = loadStrict();

  await vm.runInContext('mockFundStep("txn-1")', context);
  assert.deepEqual(posted, [],
    'with state.mockEnabled false the guarded helper must not post to /mock/.../fund');
  assert.ok(toasts.some(t => /unavailable/i.test(t.toast ?? '')),
    'and it must say why rather than failing silently');
});

test('the cooldown helpers are reachable from the top-level re-send handlers', () => {
  // Regression: these were declared inside showTransactionDetail while the handlers that
  // call them are top-level, so every re-send click threw before it could dial. The
  // render harness above masks that (its Proxy stubs any unknown name); this one does not.
  const {context} = loadStrict();

  for (const name of ['getResendCooldownRemaining', 'setResendCooldown', 'updateResendLinks']) {
    assert.equal(
      vm.runInContext(`typeof ${name}`, context),
      'function',
      `${name} must be visible to the handler that calls it`,
    );
  }
});

test('a re-send actually dials, and the cooldown stops the second one', async () => {
  const {context, posted, toasts} = loadStrict();

  await vm.runInContext('resendDispatchCall("txn-1")', context);
  assert.deepEqual(posted, ['/delivery/txn-1/trigger-dispatch-call'],
    'the first click must place the call');

  const armed = vm.runInContext('getResendCooldownRemaining()', context);
  assert.ok(armed > 0 && armed <= 60, 'the window must be armed after a successful re-send');

  await vm.runInContext('resendDispatchCall("txn-1")', context);
  assert.deepEqual(posted, ['/delivery/txn-1/trigger-dispatch-call'],
    'a second click inside the window must not reach the network');

  assert.ok(toasts.some(t => /Please wait \d+s/.test(t.toast ?? '')),
    'the blocked click must be explained, not silently dropped');
});

test('arming the cooldown starts a ticker, and the ticker stops when the window closes', () => {
  // Without a repaint the label freezes on "Re-send in 60s" and, because the link is also
  // pointer-events:none for the whole window, the seller is stranded on an inert link
  // for the rest of the session rather than for a minute.
  const {context, timers} = loadStrict();

  vm.runInContext('setResendCooldown()', context);
  assert.equal(timers.length, 1, 'the cooldown must arm exactly one ticker');
  assert.equal(timers[0].ms, 1000, 'a countdown label ticks once a second');

  vm.runInContext('setResendCooldown()', context);
  assert.equal(timers.length, 1, 'a second re-send must not stack a second ticker');

  vm.runInContext('resendCooldownUntil = 0', context);
  timers[0].fn();
  assert.equal(vm.runInContext('resendCooldownTicker === null', context), true,
    'the ticker must clear itself once the window has expired');
});

// ── Cross-client parity ───────────────────────────────────────────────

test('web and mobile ship identical wording for every outcome and lockout', () => {
  // A seller who switches platform must not be told two different things about what
  // happened on a call they were waiting for.
  // The web client builds its HTML from single-quoted JS literals, so an apostrophe is
  // written `\'` in the source; mobile is JSX and writes it plainly. Only the wording has
  // to match, not how each client escapes it.
  const normalise = s => s.replace(/\\'/g, "'").replace(/\s+/g, ' ');
  const sentences = {...OUTCOME_MESSAGES, ...LOCKOUT_MESSAGES, buyerInstruction: BUYER_INSTRUCTION};

  for (const [name, sentence] of Object.entries(sentences)) {
    for (const [client, source] of [['web', SOURCE], ['mobile', MOBILE_SOURCE]]) {
      assert.ok(
        normalise(source).includes(normalise(sentence)),
        `${client} must carry the ${name} copy: "${sentence}"`,
      );
    }
  }
});

test('neither client claims an unrecorded call was answered', () => {
  // NoAnswer is written at insertion time (call placed, still ringing) AND after a
  // genuine ring-out, so it is ambiguous until LatestDispatchCallAt and DeliveryStatus
  // are read alongside it. Until that disambiguation exists the copy must not assert
  // that the phone rang out — it can only say the rider is unreachable.
  for (const [client, source] of [['web', SOURCE], ['mobile', MOBILE_SOURCE]]) {
    const offenders = source.match(/(?:did not answer|went unanswered|nobody answered|phone rang)[^'"<?]*/gi) ?? [];
    assert.deepEqual(offenders, [], `${client} asserts an outcome the projection cannot prove`);
  }
});

test('the overloaded NoAnswer verdict stays ambiguous in code, not just in copy', () => {
  // Flagged in the handover rather than silently resolved: NoAnswer is both the value at
  // insertion and the value after a real ring-out. This pins the fact so whoever adds the
  // disambiguation finds it, and so nobody "fixes" it by inventing a rule client-side.
  const web = SOURCE.replace(/\s+/g, ' ');
  const mobile = MOBILE_SOURCE.replace(/\s+/g, ' ');

  assert.ok(web.includes("case 'NoAnswer'"), 'web must key off the projected outcome');
  assert.ok(mobile.includes("case 'NoAnswer'"), 'mobile must key off the projected outcome');

  // Neither client may synthesise a verdict from the timestamp: that is a server-side
  // mapping decision (DeliveryService.MapDetailAsync), not a copy decision.
  for (const [client, source] of [['web', SOURCE], ['mobile', MOBILE_SOURCE]]) {
    assert.ok(!/latestDispatchCallAt\s*===/.test(source),
      `${client} must not derive a verdict by comparing timestamps`);
  }
});
