/*
 * PayGuard — live dispute chat E2E QA harness (R1–R6 contract).
 *
 * Connects three real SignalR clients to /hubs/dispute-chat as the dispute's
 * buyer, seller and an admin, then verifies the live events the UIs consume:
 *   - party send  -> NewMessage broadcast to all three (and REST visibility)
 *   - admin reply -> NewMessage broadcast to the parties (R6 hub-send path)
 *   - userTyping  -> typing events to the other group members (R1)
 *   - chat:locked -> LockChat broadcast disables chat for everyone (R4)
 *   - rate limit  -> the 20/min SendMessage budget rejects the excess (R5)
 *
 * Usage (tokens captured from logins; dispute must be Open):
 *   QA_BUYER=<jwt> QA_SELLER=<jwt> QA_ADMIN=<jwt> \
 *   DISPUTE_ID=<id> HUB_URL=http://localhost:5001/hubs/dispute-chat \
 *   node scripts/qa-chat-e2e.cjs
 */
const fs = require('fs');
const {HubConnectionBuilder, HubConnectionState, LogLevel, HttpTransportType} = require('../src/PayGuard.Mobile/node_modules/@microsoft/signalr');

const HUB_URL = process.env.HUB_URL || 'http://localhost:5001/hubs/dispute-chat';
const DISPUTE_ID = process.env.DISPUTE_ID || 'eae7b04a-fde6-4d67-8ea5-f5b4fe18d5fd';
const read = (name) => (process.env[name] || fs.readFileSync(`/tmp/qa_${name.toLowerCase().replace('qa_', '')}.token`, 'utf8')).trim();

let failures = 0;
function check(name, ok, detail = '') {
  console.log(`${ok ? 'PASS' : 'FAIL'}  ${name}${detail ? ' — ' + detail : ''}`);
  if (!ok) failures++;
}

function decodeSub(token) {
  try {
    const part = token.split('.')[1];
    const b64 = part.replace(/-/g, '+').replace(/_/g, '/');
    return JSON.parse(Buffer.from(b64, 'base64').toString()).sub;
  } catch { return null; }
}

async function connect(name, token) {
  const hub = new HubConnectionBuilder()
    .withUrl(HUB_URL, {accessTokenFactory: () => token, transport: HttpTransportType.WebSockets})
    .configureLogging(LogLevel.None)
    .build();
  hub.events = [];
  ['NewMessage', 'userTyping', 'chat:locked', 'messageFlagged', 'adminJoined', 'Error', 'JoinedDispute'].forEach((ev) => {
    hub.on(ev, (p) => hub.events.push({ev, p, t: Date.now()}));
  });
  hub.onclose(() => { hub.events.push({ev: '__closed', t: Date.now()}); });
  await hub.start();
  console.log(`  [${name}] connected, state=${hub.state}`);
  return hub;
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

async function waitFor(desc, fn, ms = 12000) {
  const deadline = Date.now() + ms;
  while (Date.now() < deadline) {
    const v = fn();
    if (v) return v;
    await sleep(250);
  }
  return null;
}

async function join(hub, who, disputeId) {
  hub.events.length = 0;
  await hub.invoke('JoinDisputeGroup', disputeId);
  const joined = await waitFor(`join-${who}`, () => hub.events.find((e) => e.ev === 'JoinedDispute'));
  return !!joined;
}

function seen(hub, ev, predicate) {
  return hub.events.some((e) => e.ev === ev && (!predicate || predicate(e.p)));
}

async function main() {
  const buyerToken = read('QA_BUYER');
  const sellerToken = read('QA_SELLER');
  const adminToken = read('QA_ADMIN');
  const buyerId = decodeSub(buyerToken);
  console.log(`Dispute ${DISPUTE_ID}\nbuyer=${buyerId} seller=${decodeSub(sellerToken)} admin=${decodeSub(adminToken)}`);

  const buyer = await connect('buyer', buyerToken);
  const seller = await connect('seller', sellerToken);
  const admin = await connect('admin', adminToken);

  check('hub connections established', [buyer, seller, admin].every((h) => h.state === HubConnectionState.Connected));

  // Parties join first, then the admin — so the group actually observes adminJoined.
  const buyerJoined = await join(buyer, 'buyer', DISPUTE_ID);
  const sellerJoined = await join(seller, 'seller', DISPUTE_ID);
  check('buyer + seller joined dispute group', buyerJoined && sellerJoined);
  const adminJoined = await join(admin, 'admin', DISPUTE_ID);
  check('admin token accepted by web hub (join)', adminJoined);
  // R2: joining as admin announces adminJoined to the group.
  const announce = await waitFor('adminJoined', () =>
    seen(buyer, 'adminJoined') || seen(seller, 'adminJoined'));
  check('adminJoined broadcast received by the parties', !!announce);

  // 1) Buyer sends a live message -> all three should receive NewMessage.
  const partyText = `QA buyer live message ${Date.now()}`;
  await buyer.invoke('SendMessage', DISPUTE_ID, partyText);
  const gotParty = await waitFor('party-newmessage', () =>
    ['buyer', 'seller', 'admin'].every((n) => {
      const h = n === 'buyer' ? buyer : n === 'seller' ? seller : admin;
      return seen(h, 'NewMessage', (p) => p.message === partyText);
    }));
  check('buyer send -> NewMessage on buyer+seller+admin', !!gotParty);

  // 2) Admin replies through the hub (the R6 admin-SPA path) -> parties must see it live.
  const replyText = `QA admin live reply ${Date.now()}`;
  await admin.invoke('SendMessage', DISPUTE_ID, replyText);
  const gotReply = await waitFor('admin-reply', () =>
    seen(buyer, 'NewMessage', (p) => p.message === replyText) &&
    seen(seller, 'NewMessage', (p) => p.message === replyText));
  check('admin hub reply -> NewMessage on buyer+seller', !!gotReply);

  // 3) R1 typing: buyer types -> seller + admin see userTyping(true), then (false).
  await buyer.invoke('Typing', DISPUTE_ID, true);
  const typingOn = await waitFor('typing-on', () =>
    seen(seller, 'userTyping', (p) => p.senderId === buyerId && p.isTyping === true) &&
    seen(admin, 'userTyping', (p) => p.senderId === buyerId && p.isTyping === true));
  check('buyer typing -> userTyping(true) on seller+admin', !!typingOn);
  await buyer.invoke('Typing', DISPUTE_ID, false);
  const typingOff = await waitFor('typing-off', () =>
    seen(seller, 'userTyping', (p) => p.senderId === buyerId && p.isTyping === false) &&
    seen(admin, 'userTyping', (p) => p.senderId === buyerId && p.isTyping === false));
  check('buyer typing stop -> userTyping(false) on seller+admin', !!typingOff);

  // 4) R4 chat lock: admin LockChat -> group gets chat:locked (UI disables composers).
  await admin.invoke('LockChat', DISPUTE_ID);
  const locked = await waitFor('chat-locked', () =>
    seen(buyer, 'chat:locked') && seen(seller, 'chat:locked'));
  check('admin LockChat -> chat:locked on buyer+seller', !!locked);

  // 5) R5 rate limiting: >20 sends in a minute from the seller must be throttled.
  seller.events.length = 0;
  buyer.events.length = 0;
  const burstTexts = [];
  let errors = 0;
  const errListener = (p) => { if (String(p || '').toLowerCase().includes('too quickly')) errors++; };
  seller.on('Error', errListener);
  for (let i = 0; i < 22; i++) {
    const t = `QA rate ${i} ${Date.now()}`;
    burstTexts.push(t);
    try { await seller.invoke('SendMessage', DISPUTE_ID, t); } catch { errors++; }
  }
  seller.off('Error', errListener);
  await sleep(2500);
  const delivered = burstTexts.filter((t) => seen(buyer, 'NewMessage', (p) => p.message === t)).length;
  check('rate limit: >20/min rejected', errors > 0, `errors=${errors} delivered=${delivered}`);
  check('rate limit: at most 20 delivered', delivered <= 20, `delivered=${delivered}`);

  // REST visibility (the client fallbacks / list views):
  try {
    const detail = await (await fetch(`http://localhost:5001/api/v1/dispute/${DISPUTE_ID}`, {
      headers: {Authorization: `Bearer ${buyerToken}`},
    })).json();
    const msgs = (detail.messages || []).map((m) => m.message);
    check('REST (web, buyer view) shows live messages', msgs.includes(partyText) && msgs.includes(replyText), `msgs=${msgs.length}`);
  } catch (e) { check('REST (web, buyer view) shows live messages', false, e.message); }

  try {
    const adminDetail = await (await fetch(`http://localhost:5002/api/v1/admin/disputes/${DISPUTE_ID}`, {
      headers: {Authorization: `Bearer ${adminToken}`},
    })).json();
    const msgs = (adminDetail.messages || []).map((m) => m.message);
    check('REST (admin workspace) shows live messages', msgs.includes(partyText) && msgs.includes(replyText), `msgs=${msgs.length}`);
    check('admin workspace dispute detail loads (UI contract)', !!adminDetail.id);
  } catch (e) { check('REST (admin workspace) shows live messages', false, e.message); }

  for (const h of [buyer, seller, admin]) { try { await h.stop(); } catch {} }
  console.log(failures === 0 ? '\nALL CHECKS PASSED' : `\n${failures} CHECK(S) FAILED`);
  process.exit(failures === 0 ? 0 : 1);
}

main().catch((e) => { console.error('HARNESS ERROR', e); process.exit(2); });
