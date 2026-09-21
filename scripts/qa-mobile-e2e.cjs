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
 * NOTE: the appeal leg permanently dismisses the chat fixture dispute (dev data only), so it
 * cannot be re-run against the same dispute — create a fresh one, or point the harness at
 * another pair with E2E_BUYER_LOGIN / E2E_SELLER_LOGIN.
 *
 * The two parties are provisioned by this script (register → OTP → credentials → KYC) unless
 * E2E_BUYER_LOGIN / E2E_SELLER_LOGIN supply existing accounts, and deleted again on the way out.
 * The one thing it cannot create for you is the fixture dispute itself: it exists to verify the
 * app's transport against a real dispute, so it needs a funded escrow between the two parties
 * with a dispute raised on it, and exits with code 3 (and a clear message) when there is none.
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

let failures = 0;
function check(name, ok, detail = '') {
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? ' — ' + detail : ''}`);
  if (!ok) failures++;
}
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function jsonFetch(base, path, {method = 'GET', token, body} = {}) {
  const res = await fetch(`${base}${path}`, {
    method,
    headers: {
      'Content-Type': 'application/json',
      ...(token ? {Authorization: `Bearer ${token}`} : {}),
    },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  let data = null;
  try { data = await res.json(); } catch { /* no body */ }
  return {status: res.status, data};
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
  const sellerToken = sellerAccount.token;

  // Dispute id: use the most recent open dispute from the buyer's list.
  const listRes = await jsonFetch(WEB, '/api/v1/dispute', {token: buyerToken});
  const disputes = Array.isArray(listRes.data) ? listRes.data : listRes.data?.items || [];
  const dispute = disputes
    .filter((d) => ['Open', 'UnderReview', 'Escalated'].includes(String(d.status || '')))
    .sort((a, b) => new Date(b.createdAt || 0) - new Date(a.createdAt || 0))[0];
  if (!dispute) {
    // Unlike the other suites, this harness needs live fixture DATA, not just accounts: a funded
    // escrow between the two parties with a dispute raised on it. Creating that means driving the
    // whole trade first, so the precondition stays explicit instead of being faked here.
    console.error(
      '\nNo open dispute found for ' + buyerAccount.login + '.\n' +
      'This harness verifies the app\'s dispute transport against a real dispute, so it needs a\n' +
      'funded escrow between the two parties with a dispute raised on it. Create one (drive the\n' +
      'trade in the app, or raise a dispute on an escrow from a prior run), then re-run.\n' +
      'Pass E2E_BUYER_LOGIN / E2E_SELLER_LOGIN to point it at accounts that already have one.',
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
    return !!(await waitFor(`join`, () => seen(h, 'JoinedDispute')));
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
