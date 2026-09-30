/**
 * Node tests for the seller dispatch form in
 * src/PayGuard.Web/wwwroot/app/transactions.js (DD-T30 / DEC-5).
 *
 * DEC-5 moved minting of the 12-digit split ahead of form completion so the seller can
 * write their own six digits onto a slip and put that slip in the handoff photo. These
 * tests cover the client half of that move: that the form asks the server for the code
 * before it renders, that it shows the seller's half, and — the part with security
 * weight — that the copy never asks the seller to write "the code" or "the full code",
 * which would require handing them the buyer's half and collapse the split.
 *
 * The real shipped file is evaluated in a `vm` context with stubbed browser globals, the
 * same approach as dispatchCodeCard.test.mjs.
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
const TXN = {
  id: 'txn-1',
  reference: 'PG-REF-1',
  status: 'Funded',
  amount: 50000,
  currency: 'NGN',
  buyerId: '22222222-2222-2222-2222-222222222222',
  sellerId: SELLER_ID,
  sellerName: 'Ada Seller',
  buyerName: 'Ben Buyer',
};

const esc = s =>
  String(s ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');

/**
 * Evaluates the shipped transactions.js and returns what showDispatchForm produced.
 *
 * `esc` and `$` are explicit: the sandbox Proxy answers unknown identifiers with a stub
 * returning '', which would silently blank the code the form is supposed to render, and
 * would throw when toggleDispatchFields writes to `.style`.
 */
async function renderDispatchForm({openResponse, openFails = false} = {}) {
  const captured = {};
  const posted = [];
  const toasts = [];

  const element = () => ({
    value: 'InformalRider',
    checked: false,
    disabled: false,
    style: {},
    textContent: '',
  });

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
    $: element,
    state: {
      user: {id: SELLER_ID},
      mockEnabled: false,
      showMockActions: false,
      activeRole: 'Seller',
    },
    sameUser: (a, b) => String(a).toLowerCase() === String(b).toLowerCase(),
    apiGet: async url => (url.startsWith('/escrow/') ? TXN : null),
    apiPost: async (url, body) => {
      posted.push({url, body});
      if (url.includes('/open-dispatch-form')) {
        if (openFails) return null;
        return openResponse;
      }
      return {ok: true};
    },
    openModal: (width, html) => {
      captured.width = width;
      captured.html = html;
    },
    closeModal: () => {},
    toast: (msg) => toasts.push(msg),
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
  return {html: captured.html, posted, toasts, opened: 'html' in captured};
}

const CODE = {sellerPin: '481902', reissued: false, expiresAt: '2026-09-28T21:00:00Z', message: 'ok'};

// ── The form must ask for the code before it renders ─────────────────

test('opening the dispatch form mints the code server-side before rendering', async () => {
  const {posted} = await renderDispatchForm({openResponse: CODE});

  const open = posted.find(p => p.url.includes('/open-dispatch-form'));
  assert.ok(open, 'showDispatchForm must call /open-dispatch-form');
  assert.match(open.url, /\/delivery\/txn-1\/open-dispatch-form$/);
});

test('the form is not rendered when the code could not be minted', async () => {
  // Minting failed, so the seller has no digits to put on a slip. Showing an empty form would
  // invite them to photograph a photo that can never validate.
  const {opened, toasts} = await renderDispatchForm({openFails: true});
  assert.equal(opened, false, 'the modal must not open without a code');
  assert.ok(
    toasts.some(t => /could not open the dispatch form/i.test(t)),
    'the seller must be told why',
  );
});

// ── The seller's own half, and only that half ────────────────────────

test("the form shows the seller's own 6 digits", async () => {
  const {html} = await renderDispatchForm({openResponse: CODE});
  assert.ok(html.includes('481902'), 'the minted seller pin must be rendered');
  assert.match(html, /6-digit handoff code/i);
});

test('the form never renders a buyer half or a full code', async () => {
  const {html, posted} = await renderDispatchForm({
    openResponse: {...CODE, buyerPin: '907213', fullCodeHash: 'deadbeef'},
  });

  // Even if the API leaked extra fields, the client must not surface them.
  assert.ok(!html.includes('907213'), 'a buyer half must never be rendered to the seller');
  assert.ok(!html.includes('deadbeef'), 'the full-code hash must never be rendered');
  assert.ok(!/buyer.?pin/i.test(html), 'no buyer-pin field in the form');
});

// ── The slip instruction ─────────────────────────────────────────────

test('the slip instruction names the 6 digits and never "the code"', async () => {
  const {html} = await renderDispatchForm({openResponse: CODE});

  assert.match(
    html,
    /write the 6 digits shown above on a slip and include it in the photo/i,
    'the slip instruction is the whole point of minting early',
  );
  assert.match(html, /only when you hand them the package in person/i);
  assert.match(html, /never read it out over a phone call beforehand/i);

  // Subtask 4: the seller can only ever know their own 6 digits, so copy that says "the
  // code" or "the full code" would be a lie the UI cannot support.
  assert.ok(!/\bthe code\b/i.test(html), 'copy must not say "the code"');
  assert.ok(!/\bfull code\b/i.test(html), 'copy must not say "the full code"');
});

test('web and mobile ship the identical slip instruction', async () => {
  // The spec requires identical wording across clients so a seller who switches platform
  // is not told two different things about what to photograph.
  const sentence = 'write the 6 digits shown above on a slip and include it in the photo';
  const phishing = 'give this 6-digit code to your rider only when you hand them the package in person';

  for (const [name, source] of [
    ['web', SOURCE],
    ['mobile detail', MOBILE_SOURCE],
    ['mobile list', MOBILE_LIST_SOURCE],
  ]) {
    // Whitespace-normalised and lowercased: the three clients wrap the sentence differently
    // (web concatenates string literals, mobile wraps it across JSX lines), and only the
    // wording has to match, not the layout.
    const normalised = source.replace(/\s+/g, ' ').toLowerCase();
    assert.ok(
      normalised.includes(sentence),
      `${name} must carry the slip instruction`,
    );
    assert.ok(normalised.includes(phishing), `${name} must carry the anti-phishing line`);
  }
});

test('no client still tells the seller to write the transaction reference', async () => {
  // The old copy. A transaction reference is not the secret being proven, so photographing it
  // verified nothing about possession.
  for (const [name, source] of [
    ['web', SOURCE],
    ['mobile detail', MOBILE_SOURCE],
    ['mobile list', MOBILE_LIST_SOURCE],
  ]) {
    const offenders = source.match(/slip with the transaction reference[^'"<]*/gi) ?? [];
    assert.deepEqual(offenders, [], `${name} still tells the seller to write the reference`);
  }
});

// ── Reissue is surfaced, not silent ──────────────────────────────────

test('a replaced code is announced rather than silently swapped', async () => {
  const {html, toasts} = await renderDispatchForm({
    openResponse: {
      sellerPin: '556677',
      reissued: true,
      expiresAt: '2026-09-28T21:00:00Z',
      message: 'Your previous dispatch code expired. Use these new 6 digits in the handoff photo.',
    },
  });

  assert.ok(html.includes('556677'));
  assert.match(html, /previous dispatch code expired/i);
  assert.ok(
    toasts.some(t => /previous dispatch code expired/i.test(t)),
    'a code change must be visible before the seller photographs the new one',
  );
});
