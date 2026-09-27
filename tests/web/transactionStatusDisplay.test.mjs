/**
 * The transactions list, its status column, and its own status filter (DD-T07).
 *
 * The list used to disagree with itself in both directions. It rendered
 * `t.displayStatus || (t.status === 'InProgress' ? 'Dispatched' : t.status)`, while the
 * filter matched `t.status`. So:
 *
 *   - a Funded transaction with an active delivery record displays "Dispatched" (that is
 *     what ComputeDisplayStatus returns) but its raw status is "Funded", so it matched
 *     neither the "Funded" option nor the "Dispatched" one — no filter could find it;
 *   - an InProgress transaction with no delivery record displays "InProgress", yet the
 *     option labelled "Dispatched" carried value "InProgress" and did return it.
 *
 * Both halves are asserted against the real shipped files here, because a filter and a
 * rendered badge are easy to get individually right and wrong together.
 *
 * Run: node --test "tests/web/*.test.mjs"
 */
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync} from 'node:fs';
import vm from 'node:vm';
import {fileURLToPath} from 'node:url';
import {join} from 'node:path';

const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const read = (...parts) => readFileSync(join(ROOT, ...parts), 'utf8');

const APP = read('src', 'PayGuard.Web', 'wwwroot', 'app', 'app.js');
const TX = read('src', 'PayGuard.Web', 'wwwroot', 'app', 'transactions.js');
const TONES = read('src', 'PayGuard.Web', 'wwwroot', 'app', 'status-tones.js');

const SELLER_ID = '11111111-1111-1111-1111-111111111111';
const BUYER_ID = '22222222-2222-2222-2222-222222222222';

/** Evaluates a classic script and returns the globals it exported onto `window`. */
function evaluate(source, filename, globals = {}, documentStub = null) {
  const window = {};
  const document = documentStub || {
    getElementById: () => null,
    addEventListener() {},
    querySelector: () => null,
  };
  const sandbox = new Proxy(
    {
      window,
      document,
      main: {innerHTML: '', style: {}},
      console,
      JSON,
      Date,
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
      ...globals,
    },
    {
      has: () => true,
      get: (target, key) => {
        if (key === Symbol.unscopables || key === 'then' || typeof key === 'symbol') {
          return undefined;
        }
        if (key in target) return target[key];
        return () => '';
      },
      set: (target, key, value) => {
        target[key] = value;
        return true;
      },
    },
  );
  const context = vm.createContext(sandbox);
  vm.runInContext(source, context, {filename});
  return window;
}

/** `displayTxnStatus` and `statusToneFor`, from the two real files. */
function loadHelpers() {
  const tones = {};
  vm.runInContext(TONES, vm.createContext({module: {exports: tones}, console}), {
    filename: 'status-tones.js',
  });
  const app = evaluate(APP, 'app.js', {
    state: {user: {id: SELLER_ID}, activeRole: 'Seller', mockEnabled: false, statusFilter: ''},
    ...tones,
  });
  return app;
}

const txn = (over = {}) => ({
  id: 'txn-1',
  reference: 'PG-1',
  status: 'InProgress',
  displayStatus: 'InProgress',
  amount: 50000,
  currency: 'NGN',
  buyerId: BUYER_ID,
  sellerId: SELLER_ID,
  sellerName: 'Ada',
  buyerName: 'Ben',
  createdAt: '2026-09-01T00:00:00Z',
  ...over,
});

/**
 * Renders the transactions list for `items` and reports what the status column showed and
 * which rows survived each filter option. `statusBadge` is stubbed to a marker so the test
 * reads the status itself rather than parsing markup.
 */
function renderList(items, statusFilter = '') {
  const shown = [];
  const state = {
    user: {id: SELLER_ID},
    activeRole: 'Seller',
    mockEnabled: false,
    showMockActions: false,
    statusFilter,
    page: 1,
    pageSize: 20,
  };

  const mainEl = {innerHTML: '', style: {}};
  const documentStub = {
    getElementById: id => (id === 'main' ? mainEl : null),
    querySelector: () => null,
    addEventListener() {},
  };

  const window = evaluate(
    TX,
    'transactions.js',
    {
      state,
      esc: v => String(v ?? ''),
      shortId: v => String(v ?? '').slice(0, 8),
      formatMoney: () => 'NGN 500',
      formatDate: () => '1 Sep',
      iconSvg: () => '',
      parseDescription: () => ({shortText: 'x'}),
      sameUser: (a, b) => String(a) === String(b),
      displayTxnStatus: helpers.displayTxnStatus,
      apiGet: async () => items,
      // Captures the status the list chose, which is what the badge would render.
      statusBadge: s => {
        shown.push(s);
        return `<badge>${s}</badge>`;
      },
      buildRowActionsCell: () => '',
      toast: () => {},
      clearFieldErrors: () => {},
    },
    documentStub,
  );

  const entry = window.loadTransactions;
  assert.equal(typeof entry, 'function', 'could not find the list entry point on window');
  entry();
  // The view is async; drain the microtasks it needs to fetch and render.
  return new Promise(resolve =>
    setImmediate(() => setImmediate(() => resolve({html: mainEl.innerHTML, shown, state}))),
  );
}

const helpers = loadHelpers();

// ── 1. displayTxnStatus is the server's value and nothing else ────────────────

test('displayTxnStatus returns the backend DisplayStatus verbatim', () => {
  // The delivery branch this used to derive locally is a duplicate of
  // EscrowService.ComputeDisplayStatus. Re-deriving it in the client means the two can
  // disagree silently, so the function now only reads the server's answer.
  assert.equal(helpers.displayTxnStatus(txn({status: 'InProgress', displayStatus: 'Dispatched'})), 'Dispatched');
  assert.equal(helpers.displayTxnStatus(txn({status: 'PayoutInitiated', displayStatus: 'Released'})), 'Released');
  // And it must not re-derive "Dispatched" for an in-progress row with no delivery record,
  // which is the specific inversion the old inline expression had.
  assert.equal(helpers.displayTxnStatus(txn({status: 'InProgress', displayStatus: 'InProgress'})), 'InProgress');
});

test('displayTxnStatus falls back to the raw status when the server sent none', () => {
  const bare = txn({status: 'Funded'});
  delete bare.displayStatus;
  assert.equal(helpers.displayTxnStatus(bare), 'Funded');
});

test('displayTxnStatus no longer duplicates the server delivery rule', () => {
  const body = APP.slice(APP.indexOf('function displayTxnStatus'), APP.indexOf('function displayTxnStatus') + 400);
  assert.ok(
    !/AwaitingDispatch/.test(body),
    'displayTxnStatus re-derives the delivery rule locally again',
  );
});

// ── 2. the list renders the same value the filter matches ─────────────────────

test('the list and its filter agree for an in-progress transaction with a delivery record', async () => {
  const row = txn({status: 'InProgress', displayStatus: 'Dispatched'});
  const {shown} = await renderList([row], '');

  assert.deepEqual(shown, ['Dispatched'], 'the list must show the backend headline');

  // Filtering by the value it displays must find it.
  const filtered = await renderList([row], 'Dispatched');
  assert.equal(filtered.shown.length, 1, '"Dispatched" must return the row that displays Dispatched');

  // And it must NOT be findable under the raw status it does not display.
  const wrong = await renderList([row], 'InProgress');
  assert.equal(wrong.shown.length, 0, '"InProgress" must not return a row that displays Dispatched');
});

test('the list and its filter agree for an in-progress transaction with no delivery record', async () => {
  const row = txn({status: 'InProgress', displayStatus: 'InProgress'});
  const {shown} = await renderList([row], '');
  assert.deepEqual(shown, ['InProgress']);

  const inProgress = await renderList([row], 'InProgress');
  assert.equal(inProgress.shown.length, 1, 'must be findable as InProgress');

  const dispatched = await renderList([row], 'Dispatched');
  assert.equal(
    dispatched.shown.length,
    0,
    'must not be findable as Dispatched — this is the old bug, inverted',
  );
});

test('a funded transaction that has been dispatched is no longer unfindable', async () => {
  // The clearest symptom: this row displays "Dispatched" and used to be reachable by
  // no filter option whatsoever.
  const row = txn({status: 'Funded', displayStatus: 'Dispatched'});
  const dispatched = await renderList([row], 'Dispatched');
  assert.equal(dispatched.shown.length, 1, 'must be findable as Dispatched');

  const funded = await renderList([row], 'Funded');
  assert.equal(funded.shown.length, 0, 'and not as Funded, which it does not display');
});

// ── 3. the filter offers only values the list can actually display ────────────

function filterOptions() {
  const block = TX.slice(TX.indexOf('id="statusFilter"'), TX.indexOf('id="statusFilter"') + 1200);
  return [...block.matchAll(/<option value="([^"]*)"/g)].map(m => m[1]);
}

test('every filter option is a status the table can render', () => {
  // The done-when: "no state renders grey unless the table says grey". An option whose
  // value is not in the table is a filter that returns rows rendered as a grey fallback.
  //
  // The keys are read from the generated source rather than from the loaded object: the
  // generated file declares its table with `const`, which in a classic script is
  // script-scoped and therefore not reachable from the vm context. statusToneFor cannot
  // answer the question either, because 'gray' is both a real token and the unknown-state
  // fallback — the very distinction being tested.
  const keys = new Set(
    [...TONES.slice(TONES.indexOf('DELIVERY_STATUS_TONES = {')).matchAll(/^ {4}'([^']+)':/gm)].map(
      m => m[1],
    ),
  );
  assert.ok(keys.size > 40, `only parsed ${keys.size} states from the generated table`);

  const unknown = filterOptions().filter(v => v !== '' && !keys.has(v));
  assert.deepEqual(unknown, [], `filter offers statuses the table cannot render: ${unknown.join(', ')}`);
});

test('the "Dispatched" option carries the value the list displays, not a raw status', () => {
  const options = filterOptions();
  assert.ok(options.includes('Dispatched'), 'there must be a Dispatched option');
  assert.ok(
    options.includes('InProgress'),
    'InProgress is a distinct display value and needs its own option — it used to be ' +
      'the hidden value of the option labelled "Dispatched"',
  );
});

test('the filter predicates on the display status, not the raw one', () => {
  const line = TX.split(/\r?\n/).find(l => l.includes('state.statusFilter) filtered'));
  assert.ok(line, 'could not find the filter predicate');
  assert.match(
    line,
    /displayTxnStatus\(t\)\s*===\s*state\.statusFilter/,
    'the filter still compares the raw status against a display value',
  );
});

test('the list no longer inlines its own delivery-headline expression', () => {
  const line = TX.split(/\r?\n/).find(l => l.includes('statusBadge(displayTxnStatus'));
  assert.ok(line, 'the list should call displayTxnStatus');
  assert.ok(
    !TX.includes("t.status === 'InProgress' ? 'Dispatched'"),
    "the list still maps InProgress to 'Dispatched' on its own, ignoring whether a delivery record exists",
  );
});
