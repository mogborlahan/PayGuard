/*
 * PayGuard — mobile dispute QA harness (R7 mobile contract + G6 appeal flow).
 *
 * Drives the SAME client behaviour the React Native app ships:
 *   - Login as the dispute's parties + a SuperAdmin (REST, deviceId like the app)
 *   - Dispute chat over SignalR with HttpTransportType.LongPolling — the transport
 *     disputeChatService.ts pins (WebSockets are the default in the web/admin SPAs) —
 *     verifying live NewMessage both directions, userTyping on/off and the REST
 *     fallback path (POST messages + list/detail visibility) the screen falls back to
 *   - Appeal flow: the admin dismisses the dispute via the real rulings API, then the
 *     buyer files the one-time appeal the DisputeDetailScreen offers when the status
 *     is Resolved/Dismissed — asserting status Dismissed → appealDeadline issued →
 *     appealed=true and status Escalated (raised to the senior tier).
 *
 * The whole fixture is created here when nothing is supplied: the seller creates a
 * directed payment link, the buyer redeems and pays it (mock adapter auto-succeeds →
 * Funded), then the buyer raises the dispute through POST /api/v1/escrow/{id}/dispute
 * with X-Step-Up-Password — the exact endpoint the mobile app calls, which is why the
 * fixture double-checks the dispute path rather than SQL-inserting rows. Set
 * E2E_SKIP_FIXTURE=1 to skip creation and rely on an existing dispute, or supply
 * E2E_BUYER_LOGIN / E2E_SELLER_LOGIN to use accounts that already have one.
 *
 * NOTE: the appeal leg permanently dismisses the chat fixture dispute (dev data only), so it
 * cannot be re-run against the same dispute — the fixture leg creates a fresh one every run.
 *
 * The two parties are provisioned by this script (register → OTP → credentials → KYC) unless
 * E2E_BUYER_LOGIN / E2E_SELLER_LOGIN supply existing accounts, and deleted again on the way out.
 *
 * Usage:
 *   WEB=http://localhost:5001 ADMIN=http://localhost:5002 \
 *   ADMIN_PASSWORD=PayGuard_Admin_2026! \
 *   node scripts/qa-mobile-e2e.cjs
 */
const {HubConnectionBuilder, HubConnectionState, LogLevel, HttpTransportType} =
  require('../src/PayGuard.Mobile/node_modules/@microsoft/signalr');

const WEB = process.env.WEB || 'http://localhost:5001';
const ADMIN = process.env.ADMIN || 'http://localhost:5002';
const HUB_URL = `${WEB}/hubs/dispute-chat`;

const ADMIN_ACCOUNT = {
  login: process.env.ADMIN_LOGIN || 'admin@payguard.com',
  password: process.env.ADMIN_PASSWORD || 'PayGuard_Admin_2026!',
};

// The parties are provisioned through the real registration flow when no E2E_*_LOGIN is
// supplied. The previous hardcoded pair (chiamaka.eze@test.com / adebayo.okafor@test.com)
// only exists on a database someone seeded by hand, and the password recorded for them
// predates the 12-character policy — so on any fresh database this harness could not start.
const BUYER_ACCOUNT = {
  envLogin: process.env.E2E_BUYER_LOGIN,
  envPassword: process.env.E2E_BUYER_PASSWORD,
  envDeviceId: process.env.E2E_BUYER_DEVICE_ID,
};
const SELLER_ACCOUNT = {
  envLogin: process.env.E2E_SELLER_LOGIN,
  envPassword: process.env.E2E_SELLER_PASSWORD,
  envDeviceId: process.env.E2E_SELLER_DEVICE_ID,
};
// E2E_SKIP_FIXTURE=1: don't create the funded escrow + dispute, just look for one.
const SKIP_FIXTURE = process.env.E2E_SKIP_FIXTURE === '1';

let failures = 0;
function check(name, ok, detail = '') {
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? ' — ' + detail : ''}`);
  if (!ok) failures++;
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function jsonFetch(base, path, {method = 'GET', token, body, stepUpPassword} = {}) {
  const res = await fetch(`${base}${path}`, {
    method,
    headers: {
      'Content-Type': 'application/json',
      ...(token ? {Authorization: `Bearer ${token}`} : {}),
      ...(stepUpPassword ? {'X-Step-Up-Password': stepUpPassword} : {}),
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  let data = null;
  try { data = await res.json(); } catch { /* no body */ }
  return {status: res.status, data};
}

/** Backoff for the Web app's strict per-client rate limits (429s have empty bodies). */
async function backoff429(fn, tag, attempts = 4) {
  for (let attempt = 1; attempt <= attempts; attempt++) {
    const r = await fn();
    if (r.status !== 429) return r;
    console.log(`  (${tag}: 429, waiting 65s — rate limiter window)`);
    await sleep(65_000);
  }
  return {status: 429, data: null};
}

async function partyLogin(name, acc) {
  const {status, data} = await jsonFetch(WEB, '/api/v1/auth/login', {
    method: 'POST',
    body: {login: acc.login, password: acc.password, deviceId: acc.deviceId},
  });
  if (status !== 200) {
    // Device-binding hiccup (bound to a previous QA device): clear via admin API and retry once.
    console.log(`  [${name}] login ${status}; attempting device unbind + retry`);
    const admin = await adminLogin();
    const users = await jsonFetch(ADMIN, '/api/v1/admin/users', {token: admin});
    const list = Array.isArray(users.data) ? users.data : users.data?.items || [];
    const user = list.find((u) => String(u.email || '').toLowerCase() === acc.login.toLowerCase());
    if (user?.id) await jsonFetch(ADMIN, `/api/v1/admin/users/${user.id}/clear-device`, {method: 'POST', token: admin});
    const retry = await jsonFetch(WEB, '/api/v1/auth/login', {
      method: 'POST',
      body: {login: acc.login, password: acc.password, deviceId: acc.deviceId},
    });
    return retry.status === 200 ? retry.data : null;
  }
  return data;
}

async function adminLogin() {
  const {status, data} = await jsonFetch(ADMIN, '/api/v1/admin/auth/login', {
    method: 'POST',
    body: {login: ADMIN_ACCOUNT.login, password: ADMIN_ACCOUNT.password},
  });
  if (status !== 200) throw new Error(`admin login failed (${status})`);
  return data.accessToken;
}

function decodeSub(token) {
  try {
    const b64 = token.split('.')[1].replace(/-/g, '+').replace(/_/g, '/');
    return JSON.parse(Buffer.from(b64, 'base64').toString()).sub;
  } catch { return null; }
}

async function connect(name, token, transport) {
  const hub = new HubConnectionBuilder()
    .withUrl(HUB_URL, {accessTokenFactory: () => token, transport})
    .configureLogging(LogLevel.None)
    .build();
  hub.__name = name;
  hub.events = [];
  ['NewMessage', 'userTyping', 'chat:locked', 'messageFlagged', 'adminJoined', 'Error', 'JoinedDispute'].forEach((ev) => {
    hub.on(ev, (p) => hub.events.push({ev, p, t: Date.now()}));
  });
  hub.onclose(() => hub.events.push({ev: '__closed', t: Date.now()}));
  await hub.start();
  console.log(`  [${name}] connected (${transport === HttpTransportType.LongPolling ? 'LongPolling' : 'WebSockets'})`);
  return hub;
}

async function waitFor(desc, fn, ms = 15000) {
  const deadline = Date.now() + ms;
  while (Date.now() < deadline) {
    const v = fn();
    if (v) return v;
    await sleep(250);
  }
  return null;
}

function seen(hub, ev, predicate) {
  return hub.events.some((e) => e.ev === ev && (!predicate || predicate(e.p)));
}

async function main() {
  // Provision (or log in as) the two parties. Accounts used to be hardcoded fixtures that no
  // seeding step created, which is why this harness could not start on a clean database.
  const provision = await import('./lib/e2e-provision.js');
  const adminToken = await provision.adminLogin({
    adminUrl: ADMIN,
    login: ADMIN_ACCOUNT.login,
    password: ADMIN_ACCOUNT.password,
  });
  provision.installExitCleanup({adminUrl: ADMIN, adminToken});

  const provisioned = [];
  const buyerAccount = await provision.provisionOrLogin(1, {
    baseUrl: WEB,
    envLogin: BUYER_ACCOUNT.envLogin,
    envPassword: BUYER_ACCOUNT.envPassword,
    envDeviceId: BUYER_ACCOUNT.envDeviceId,
    prefix: 'qa-mobile-buyer',
  });
  if (buyerAccount.provisioned) provisioned.push(buyerAccount);
  const sellerAccount = await provision.provisionOrLogin(2, {
    baseUrl: WEB,
    envLogin: SELLER_ACCOUNT.envLogin,
    envPassword: SELLER_ACCOUNT.envPassword,
    envDeviceId: SELLER_ACCOUNT.envDeviceId,
    prefix: 'qa-mobile-seller',
  });
  if (sellerAccount.provisioned) provisioned.push(sellerAccount);
  console.log(`buyer=${buyerAccount.login} seller=${sellerAccount.login}`);

  const buyerToken = buyerAccount.token;
  // Mutable: switch-role rotates the session, so the pre-switch token is dead afterwards.
  let sellerToken = sellerAccount.token;

  // ── Fixture: funded escrow + a real dispute, built through the app's own endpoints ──
  // Skipped when E2E_SKIP_FIXTURE=1 or when existing accounts were supplied (they are expected
  // to already have a dispute — the pre-harness behaviour).
  if (!SKIP_FIXTURE && (buyerAccount.provisioned || sellerAccount.provisioned)) {
    console.log('\n── fixture: funded escrow → dispute (through the mobile endpoints) ──');
    const escrowIdOf = (account) => account.escrowId || account.profile?.escrowId || account.profile?.buyerEscrowId;
    const buyerEscrowId = escrowIdOf(buyerAccount);

    // 1. Seller role — creating a payment link requires the Seller scope (escrow:create).
    const switchRes = await backoff429(
      () => jsonFetch(WEB, '/api/v1/auth/switch-role', {method: 'POST', token: sellerToken, body: {role: 'Seller'}}),
      'switch-role');
    const sellerToken2 = switchRes.status === 200 && switchRes.data?.accessToken ? switchRes.data.accessToken : sellerToken;
    // switch-role issues a new access token AND retires the old one (the previous jti's
    // session entry is gone, so it 401s). Carry the rotated token forward — every later
    // seller call, REST or hub, must use it.
    sellerToken = sellerToken2;
    check('fixture: seller switched to Seller role', switchRes.status === 200 && !!sellerToken2, `status=${switchRes.status}`);

    // 2. Directed payment link to this buyer.
    const linkRes = await backoff429(
      () => jsonFetch(WEB, '/api/v1/payment-links', {
        method: 'POST', token: sellerToken2,
        body: {
          buyerPublicId: buyerEscrowId,
          description: `QA mobile dispute fixture ${Date.now()}`,
          detailedDescription: 'Fixture escrow for the dispute transport + appeal leg',
          category: 'Electronics',
          quantity: 1,
          unitPrice: 12000,
          currency: 'NGN',
          inspectionWindowHours: 48,
          deliveryFee: 1000,
        },
      }),
      'create-link');
    // ShareUrl is the path /pay/{token} (same shape the mobile app parses).
    const shareUrl = linkRes.data?.shareUrl || '';
    const linkToken = (String(shareUrl).match(/\/pay\/([^\/?#]+)/) || [])[1];
    check('fixture: directed payment link created', linkRes.status === 200 && !!linkToken, `status=${linkRes.status}`);

    // 3. Buyer redeems → escrow, then pays via the mock adapter.
    const redeemRes = await backoff429(
      () => jsonFetch(WEB, `/api/v1/payment-links/${linkToken}/redeem`, {method: 'POST', token: buyerToken}),
      'redeem');
    const txnId = redeemRes.data?.transactionId;
    const amount = Number(redeemRes.data?.amount ?? 0);
    check('fixture: link redeemed → escrow created', redeemRes.status === 200 && !!txnId, `status=${redeemRes.status}`);

    const initRes = await backoff429(
      () => jsonFetch(WEB, '/api/v1/payments/initialize', {
        method: 'POST', token: buyerToken,
        body: {transactionId: txnId, amount, currency: 'NGN', email: buyerAccount.login},
      }),
      'pay-init');
    const reference = initRes.data?.paystackReference;
    check('fixture: payment initialized', initRes.status === 200 && !!reference, `status=${initRes.status}`);

    const verifyRes = await backoff429(
      () => jsonFetch(WEB, '/api/v1/payments/verify', {
        method: 'POST', token: buyerToken, body: {reference},
      }),
      'pay-verify');
    check('fixture: payment verified (mock adapter)', verifyRes.status === 200, `status=${verifyRes.status}`);

    // Wait for Funded on both sides before disputing — the state machine only allows the
    // dispute transition from Funded/InProgress/Delivered.
    let funded = false;
    for (let i = 0; i < 20 && !funded; i++) {
      const d = await jsonFetch(WEB, `/api/v1/escrow/${txnId}`, {token: buyerToken});
      funded = String(d.data?.status || '').toLowerCase() === 'funded';
      if (!funded) await sleep(1000);
    }
    check('fixture: escrow reached Funded', funded);

    // 4. Raise the dispute the way the app does: POST /api/v1/escrow/{id}/dispute with the
    //    password in X-Step-Up-Password ([RequireStepUp] 401s otherwise). This both flips the
    //    transaction to Disputed and persists the Dispute record the lists read.
    const disputeRes = await backoff429(
      () => jsonFetch(WEB, `/api/v1/escrow/${txnId}/dispute`, {
        method: 'POST', token: buyerToken, stepUpPassword: buyerAccount.password,
        body: {reason: 'QA mobile fixture — item not as described, testing the dispute transport'},
      }),
      'open-dispute');
    check('fixture: dispute opened via the mobile endpoint (step-up accepted)', disputeRes.status === 200, `status=${disputeRes.status} ${JSON.stringify(disputeRes.data || {}).slice(0, 150)}`);
  }

  // Dispute id: use the most recent open dispute from the buyer's list.
  const listRes = await backoff429(() => jsonFetch(WEB, '/api/v1/dispute', {token: buyerToken}), 'dispute-list');
  const disputes = Array.isArray(listRes.data) ? listRes.data : listRes.data?.items || [];
  const dispute = disputes
    .filter((d) => ['Open', 'UnderReview', 'Escalated'].includes(String(d.status || '')))
    .sort((a, b) => new Date(b.createdAt || 0) - new Date(a.createdAt || 0))[0];
  if (!dispute) {
    // The fixture leg creates the dispute, so reaching this means either E2E_SKIP_FIXTURE=1
    // with no dispute to find, or the fixture leg failed — say which.
    console.error(
      '\nNo open dispute found for ' + buyerAccount.login + '.\n' +
      (SKIP_FIXTURE
        ? 'E2E_SKIP_FIXTURE=1 was set, so no fixture was created. Unset it, or point\n' +
          'E2E_BUYER_LOGIN / E2E_SELLER_LOGIN at accounts that already have a dispute.\n'
        : 'The fixture leg should have created one — check the fixture checks above for\n' +
          'the step that failed (rate-limit backoffs print as they wait).\n'),
    );
    if (provisioned.length) {
      await provision.deleteUsers({adminUrl: ADMIN, adminToken, users: provisioned, reason: 'qa-mobile-e2e no-fixture cleanup'});
    }
    process.exit(3);
  }
  const DISPUTE_ID = dispute.id;
  console.log(`Dispute ${DISPUTE_ID} (status=${dispute.status})\nbuyer=${decodeSub(buyerToken)} seller=${decodeSub(sellerToken)}`);

  // ── Leg 1: live dispute chat over LongPolling (the mobile transport) ──────────
  const buyer = await connect('buyer(mobile)', buyerToken, HttpTransportType.LongPolling);
  const seller = await connect('seller(mobile)', sellerToken, HttpTransportType.LongPolling);
  const admin = await connect('admin', adminToken, HttpTransportType.WebSockets);

  check('LongPolling hub connections established',
    [buyer, seller].every((h) => h.state === HubConnectionState.Connected) && admin.state === HubConnectionState.Connected);

  const joinHub = async (h, id) => {
    h.events.length = 0;
    await h.invoke('JoinDisputeGroup', id);
    const ok = !!(await waitFor('join', () => seen(h, 'JoinedDispute')));
    if (!ok) {
      // The hub answers a rejected join with an Error event instead of a failed invoke —
      // print it, otherwise the group checks below fail with nothing to go on.
      const errs = h.events.filter((e) => e.ev === 'Error').map((e) => e.p);
      console.log(`  [join failed: ${h.__name} @ ${id}] hub errors: ${JSON.stringify(errs) || '(none)'}`);
    }
    return ok;
  };
  const bJoined = await joinHub(buyer, DISPUTE_ID);
  const sJoined = await joinHub(seller, DISPUTE_ID);
  const aJoined = await joinHub(admin, DISPUTE_ID);
  check('buyer + seller (LongPolling) + admin joined dispute group', bJoined && sJoined && aJoined);

  const partyText = `QA mobile LongPolling message ${Date.now()}`;
  await buyer.invoke('SendMessage', DISPUTE_ID, partyText);
  const gotParty = await waitFor('party-msg', () =>
    seen(buyer, 'NewMessage', (p) => p.message === partyText) &&
    seen(seller, 'NewMessage', (p) => p.message === partyText) &&
    seen(admin, 'NewMessage', (p) => p.message === partyText));
  check('buyer send (LongPolling) -> NewMessage on buyer+seller+admin', !!gotParty);

  const replyText = `QA admin reply over LongPolling ${Date.now()}`;
  await admin.invoke('SendMessage', DISPUTE_ID, replyText);
  const gotReply = await waitFor('admin-reply', () =>
    seen(buyer, 'NewMessage', (p) => p.message === replyText) &&
    seen(seller, 'NewMessage', (p) => p.message === replyText));
  check('admin hub reply -> NewMessage on both LongPolling parties', !!gotReply);

  await buyer.invoke('Typing', DISPUTE_ID, true);
  const typingOn = await waitFor('typing-on', () =>
    seen(seller, 'userTyping', (p) => p.isTyping === true) && seen(admin, 'userTyping', (p) => p.isTyping === true));
  check('buyer typing (LongPolling) -> userTyping(true) on seller+admin', !!typingOn);
  await buyer.invoke('Typing', DISPUTE_ID, false);
  const typingOff = await waitFor('typing-off', () =>
    seen(seller, 'userTyping', (p) => p.isTyping === false) && seen(admin, 'userTyping', (p) => p.isTyping === false));
  check('buyer typing stop -> userTyping(false) on seller+admin', !!typingOff);

  // Mobile REST surface: the screen's list/detail + messages endpoints see the live sends.
  const detailRes = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}`, {token: buyerToken});
  const msgs = (detailRes.data?.messages || []).map((m) => m.message);
  check('REST dispute detail (mobile view) shows live messages', msgs.includes(partyText) && msgs.includes(replyText), `msgs=${msgs.length}`);
  const msgRes = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}/messages`, {token: buyerToken});
  const msgList = Array.isArray(msgRes.data) ? msgRes.data : [];
  check('REST messages endpoint (mobile screen) includes live thread', msgList.length >= msgs.length, `count=${msgList.length}`);

  // REST fallback: hub-down path the mobile screen uses (disputeApi.addMessage), then re-fetch.
  const fallbackText = `QA mobile REST fallback ${Date.now()}`;
  const fb = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}/messages`, {
    method: 'POST', token: buyerToken, body: {message: fallbackText},
  });
  const fbDetail = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}`, {token: buyerToken});
  const fbMsgs = (fbDetail.data?.messages || []).map((m) => m.message);
  check('REST fallback send (disputeApi.addMessage) persisted', fb.status === 200 && fbMsgs.includes(fallbackText), `status=${fb.status}`);

  for (const h of [buyer, seller, admin]) { try { await h.stop(); } catch {} }

  // ── Leg 2: appeal flow (dismiss -> one-time party appeal) ─────────────────────
  const dismissRes = await jsonFetch(ADMIN, `/api/v1/admin/disputes/${DISPUTE_ID}/dismiss`, {
    method: 'POST', token: adminToken,
    body: {reason: 'QA mobile e2e — no fault established', adminNotes: 'Automated mobile QA dismissal'},
  });
  check('admin dismiss -> 200', dismissRes.status === 200, `status=${dismissRes.status}`);

  const dismissed = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}`, {token: buyerToken});
  const d = dismissed.data || {};
  check('buyer detail shows Dismissed + appeal deadline issued',
    String(d.status) === 'Dismissed' && !!d.appealDeadline, `status=${d.status} appealDeadline=${d.appealDeadline}`);
  const windowDays = Math.round((new Date(d.appealDeadline) - new Date()) / 86400000);
  check('appeal window is the 7-day spec window', windowDays >= 6 && windowDays <= 8, `days=${windowDays}`);

  const appealRes = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}/appeal`, {
    method: 'POST', token: buyerToken, body: {notes: 'QA mobile appeal — the dismissal was not fair'},
  });
  check('buyer appeal -> 200', appealRes.status === 200, `status=${appealRes.status}`);

  const appealed = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}`, {token: buyerToken});
  const a = appealed.data || {};
  check('appealed=true + status Escalated (senior review)',
    a.appealed === true && String(a.status) === 'Escalated', `appealed=${a.appealed} status=${a.status}`);

  const reAppeal = await jsonFetch(WEB, `/api/v1/dispute/${DISPUTE_ID}/appeal`, {
    method: 'POST', token: buyerToken, body: {notes: 'second appeal must fail'},
  });
  check('second appeal rejected (one-time appeal enforced)', reAppeal.status !== 200, `status=${reAppeal.status}`);

  // ── Cleanup: delete only what this run provisioned (the appeal leg dismissed the dispute,
  //    so the escrow rows go with the accounts). ─────────────────────────────────────────
  if (provisioned.length) {
    try {
      await provision.deleteUsers({
        adminUrl: ADMIN,
        adminToken,
        users: provisioned,
        reason: 'qa-mobile-e2e cleanup',
      });
    } catch (error) {
      console.log(`  ⚠️  cleanup skipped: ${error.message}`);
    }
  }

  console.log(failures === 0 ? '\nALL CHECKS PASSED' : `\n${failures} CHECK(S) FAILED`);
  process.exit(failures === 0 ? 0 : 1);
}

main().catch((e) => { console.error('HARNESS ERROR', e); process.exit(2); });
