// PayGuard — Payment-Link Flow E2E Test
// ============================================================================
// Exercises the exact API sequence the mobile app drives for the payment-link
// flow, end-to-end against a running backend:
//
//   1. Login as seeded KYC-verified buyer + seller (alice@test.com / bob@test.com)
//   2. Fetch profiles → EscrowIds (already minted — both users KYC Verified)
//   3. Seller (switched to Seller role) creates TWO payment links locked to buyer
//   4. Buyer verifies link A (item info + seller profile enrichment)
//   5. Buyer declines link A -> seller's link list shows Cancelled
//   6. Buyer redeems link B -> escrow created (AwaitingFunding)
//   7. Buyer pays via /api/payments/initialize + verify (mock auto-succeeds)
//   8. Both buyer and seller see the transaction as Funded (+ timeline)
//
// Run:  node scripts/e2e-payment-link-flow-test.js
//       BASE_URL=http://localhost:5001 node scripts/e2e-payment-link-flow-test.js
// Requires: payguard-web running (docker compose up) with the seeded users
//           from scripts/seed-data-mock-comprehensive.sql present in the DB.
// Exit code 0 if all checks pass, 1 otherwise.
// ============================================================================

import { execSync } from 'node:child_process';

const BASE_URL = process.env.BASE_URL || 'http://localhost:5001';
const API = `${BASE_URL}/api/v1`;
// VersionPrefixConvention in Program.cs prepends v1/ to all api/ routes,
// so PaymentsController with [Route("api/[controller]")] becomes
// api/v1/payments/... — same as any other controller. All paths below
// are relative to the API base (e.g., '/payments/initialize' →
// http://localhost:5001/api/v1/payments/initialize).

// Payment-link tokens are HMACs over buyerId:sellerId (deterministic) with a
// UNIQUE index on Token. Re-running the E2E for the same buyer+seller pair
// collides unless prior E2E links are removed from the DB (the DELETE endpoint
// only cancels — it does not free the token slot). Cleanup is guarded and
// non-fatal: on a fresh DB there is nothing to remove.
function cleanupPriorE2ELinks() {
  try {
    // Use a heredoc-style echo to psql via stdin to avoid the quoting nightmare
    // of passing quoted column names through shell layers.
    const out = execSync(
      `docker exec -i payguard-postgres psql -U payguard -d payguard -t -A`,
      {
        encoding: 'utf8',
        stdio: ['pipe', 'pipe', 'ignore'],
        input: `DELETE FROM payments.payment_links WHERE "Description" LIKE 'E2E Item %';`,
      },
    );
    const trimmed = out.trim();
    return trimmed.length > 0;
  } catch {
    return false;
  }
}

// ── Seeded users (seed-data-mock-comprehensive.sql, password Test@123) ────
// Both are KYC Verified with EscrowIds minted. DeviceIds come from the DB
// (accounts are device-bound; login requires the registered device).
// NOTE: payment-link tokens are HMACs over buyerId:sellerId (deterministic) with a
// UNIQUE DB index on Token — so only ONE link may exist per buyer+seller pair.
// The E2E therefore uses TWO buyers: alice (verifies + declines link A) and
// charlie (redeems + pays link B). Seller is bob.
const SEEDED_BUYER_A = {
  login: process.env.BUYER_A_LOGIN || 'alice@test.com',
  password: process.env.BUYER_A_PASSWORD || 'Test@123',
  deviceId: process.env.BUYER_A_DEVICE_ID || 'dev_ms6lfuo9_fctsvc',
};
const SEEDED_BUYER_B = {
  login: process.env.BUYER_B_LOGIN || 'charlie@test.com',
  password: process.env.BUYER_B_PASSWORD || 'Test@123',
  deviceId: process.env.BUYER_B_DEVICE_ID || 'd_msaw3g5d_ih89z7vbgt70',
};
const SEEDED_SELLER = {
  login: process.env.SELLER_LOGIN || 'bob@test.com',
  password: process.env.SELLER_PASSWORD || 'Test@123',
  deviceId: process.env.SELLER_DEVICE_ID || 'dev_mrqyyh29_9qm6ag',
};

const RUN_ID = Date.now();

let passed = 0;
let failed = 0;

function check(name, condition, detail = '') {
  if (condition) {
    passed += 1;
    console.log(`  ✅ ${name}`);
  } else {
    failed += 1;
    console.log(`  ❌ ${name}${detail ? ` — ${detail}` : ''}`);
  }
}

async function req(method, path, { token, body } = {}) {
  const headers = { 'Content-Type': 'application/json' };
  if (token) headers.Authorization = `Bearer ${token}`;
  const base = path.startsWith('http') ? '' : API;
  const res = await fetch(`${base}${path}`, {
    method,
    headers,
    body: body === undefined ? undefined : JSON.stringify(body),
  });
  const text = await res.text();
  let data = null;
  try {
    data = text ? JSON.parse(text) : null;
  } catch {
    data = text;
  }
  return { status: res.status, ok: res.ok, data, raw: text };
}

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

function extractTokenFromShareUrl(shareUrl) {
  // Mobile app mirrors this: token lives in the share URL path /pay/{token}
  if (!shareUrl) return null;
  const m = String(shareUrl).match(/\/pay\/([^\/?#]+)/);
  return m ? m[1] : shareUrl;
}

async function waitForEscrowStatus(token, transactionId, status) {
  // Up to 30s — the Funded transition can ride the RabbitMQ consumer.
  for (let i = 0; i < 60; i += 1) {
    const d = await req('GET', `/escrow/${transactionId}`, { token });
    if (d.ok && String(d.data?.status).toLowerCase() === status.toLowerCase()) return d.data;
    await sleep(500);
  }
  return null;
}

async function main() {
  console.log('============================================');
  console.log('  PayGuard Payment-Link Flow E2E Test');
  console.log(`  Base: ${BASE_URL}`);
  console.log(`  Run ID: ${RUN_ID}`);
  console.log('============================================\n');

  // ── 0. Health check ────────────────────────────────────────────────────
  const health = await fetch(`${BASE_URL}/api/health`).catch(() => null);
  check('Backend reachable', health !== null && health.ok, `status ${health?.status}`);
  if (health === null) {
    console.log('\nBackend not reachable. Start it with: cd src/PayGuard.Web && dotnet run');
    process.exit(1);
  }

  // Clean stale E2E links so deterministic tokens (per buyer+seller pair) are
  // free for this run. Non-fatal if the postgres container isn't reachable.
  const cleaned = cleanupPriorE2ELinks();
  if (cleaned) console.log('  🧹 Removed prior E2E payment links (frees deterministic token slots)');

  // ── 1. Login as seeded users ───────────────────────────────────────────
  console.log('\n[1] Login as seeded users (2 buyers + seller)...');
  let buyerAToken, buyerBToken, sellerToken0;
  try {
    const buyerALogin = await req('POST', '/auth/login', {
      body: { login: SEEDED_BUYER_A.login, password: SEEDED_BUYER_A.password, deviceId: SEEDED_BUYER_A.deviceId },
    });
    const buyerBLogin = await req('POST', '/auth/login', {
      body: { login: SEEDED_BUYER_B.login, password: SEEDED_BUYER_B.password, deviceId: SEEDED_BUYER_B.deviceId },
    });
    const sellerLogin = await req('POST', '/auth/login', {
      body: { login: SEEDED_SELLER.login, password: SEEDED_SELLER.password, deviceId: SEEDED_SELLER.deviceId },
    });
    buyerAToken = buyerALogin.ok ? buyerALogin.data.accessToken : null;
    buyerBToken = buyerBLogin.ok ? buyerBLogin.data.accessToken : null;
    sellerToken0 = sellerLogin.ok ? sellerLogin.data.accessToken : null;
    check('Buyer A login (alice@test.com)', !!buyerAToken, buyerALogin.raw.slice(0, 150));
    check('Buyer B login (charlie@test.com)', !!buyerBToken, buyerBLogin.raw.slice(0, 150));
    check('Seller login (bob@test.com)', !!sellerToken0, sellerLogin.raw.slice(0, 150));
  } catch (e) {
    check('Login users', false, e.message);
    process.exit(1);
  }

  // ── 2. Fetch profiles → EscrowIds ──────────────────────────────────────
  console.log('\n[2] Fetch profiles → EscrowIds...');
  const buyerAProfile = await req('GET', '/auth/profile', { token: buyerAToken });
  const buyerBProfile = await req('GET', '/auth/profile', { token: buyerBToken });
  const sellerProfile = await req('GET', '/auth/profile', { token: sellerToken0 });
  const buyerAEscrowId = buyerAProfile.data?.escrowId || buyerAProfile.data?.buyerEscrowId;
  const buyerBEscrowId = buyerBProfile.data?.escrowId || buyerBProfile.data?.buyerEscrowId;
  const sellerEscrowId = sellerProfile.data?.escrowId;
  check('Buyer A has EscrowId (KYC Verified)', !!buyerAEscrowId, `escrowId=${buyerAEscrowId}`);
  check('Buyer B has EscrowId (KYC Verified)', !!buyerBEscrowId, `escrowId=${buyerBEscrowId}`);
  check('Seller has EscrowId (KYC Verified)', !!sellerEscrowId, `escrowId=${sellerEscrowId}`);
  if (!buyerAEscrowId || !buyerBEscrowId || !sellerEscrowId) {
    console.log('\nSeeded users missing EscrowIds — re-run seed-data-mock-comprehensive.sql.');
    process.exit(1);
  }

  // ── 3. Seller switches to Seller role (CreateLink requires Seller) ─────
  console.log('\n[3] Seller switches to Seller role...');
  const switchRes = await req('POST', '/auth/switch-role', {
    token: sellerToken0,
    body: { role: 'Seller' },
  });
  const sellerToken = switchRes.ok ? switchRes.data.accessToken : sellerToken0;
  check('Switch to Seller role', switchRes.ok && !!sellerToken, switchRes.raw.slice(0, 120));

  // ── 4. Seller creates TWO payment links (A = cancel w/ buyer A, B = pay w/ buyer B) ──
  console.log('\n[4] Seller creates payment links A + B (different buyers — unique token per pair)...');
  const linkBody = (buyerPublicId, description, unitPrice) => ({
    buyerPublicId,
    description,
    detailedDescription: `${description} — detailed description for E2E test`,
    category: 'Electronics',
    quantity: 1,
    unitPrice,
    currency: 'NGN',
    inspectionWindowHours: 48,
    deliveryFee: 2000,
  });
  const linkA = await req('POST', '/payment-links', { token: sellerToken, body: linkBody(buyerAEscrowId, 'E2E Item A (cancel)', 15000) });
  const linkB = await req('POST', '/payment-links', { token: sellerToken, body: linkBody(buyerBEscrowId, 'E2E Item B (pay)', 25000) });
  const tokenA = extractTokenFromShareUrl(linkA.data?.shareUrl);
  const tokenB = extractTokenFromShareUrl(linkB.data?.shareUrl);
  check('Create link A (to cancel)', linkA.ok && !!tokenA, linkA.raw.slice(0, 150));
  check('Create link B (to pay)', linkB.ok && !!tokenB, linkB.raw.slice(0, 150));

  // ── 5. Buyer verifies link A (item info + seller enrichment) ───────────
  console.log('\n[5] Buyer verifies link A...');
  const verify = await req('GET', `/payment-links/${tokenA}`);
  const v = verify.data || {};
  check('Verify returns 200', verify.ok, verify.raw.slice(0, 150));
  check(
    'Item info present (description + amounts)',
    !!v.description && v.totalPrice > 0 && v.escrowAmount > 0,
    `desc=${v.description} total=${v.totalPrice}`,
  );
  check(
    'Seller profile enriched (name/trust)',
    !!v.sellerName || !!v.sellerUsername,
    `sellerName=${v.sellerName} trust=${v.sellerTrustScore}`,
  );
  check('Delivery fee included', v.deliveryFee === 2000, `deliveryFee=${v.deliveryFee}`);
  check('Buyer fee exposed', !!v.buyerFee, `buyerFee=${v.buyerFee}`);

  // ── 6. Buyer A declines link A → seller sees Cancelled ─────────────────
  console.log('\n[6] Buyer A declines link A → seller sees Cancelled...');
  const decline = await req('POST', `/payment-links/${tokenA}/decline`, { token: buyerAToken });
  check('Decline returns 200', decline.ok, decline.raw.slice(0, 150));
  const sellerLinks = await req('GET', '/payment-links', { token: sellerToken });
  const linksArr = Array.isArray(sellerLinks.data) ? sellerLinks.data : [];
  const declined = linksArr.find((l) => l.id === linkA.data?.id);
  check(
    'Seller sees link A as Cancelled',
    declined && String(declined.status).toLowerCase() === 'cancelled',
    `status=${declined?.status}`,
  );
  check('Link B still Active for seller', (() => {
    const activeB = linksArr.find((l) => l.id === linkB.data?.id);
    return activeB && String(activeB.status).toLowerCase() === 'active';
  })(), `status=${linksArr.find((l) => l.id === linkB.data?.id)?.status}`);

  // ── 7. Buyer B redeems link B → escrow created ─────────────────────────
  console.log('\n[7] Buyer B redeems link B → escrow created...');
  const redeem = await req('POST', `/payment-links/${tokenB}/redeem`, { token: buyerBToken });
  check('Redeem returns 200 + transactionId', redeem.ok && !!redeem.data?.transactionId, redeem.raw.slice(0, 200));
  const transactionId = redeem.data?.transactionId;
  const escrowAmount = Number(redeem.data?.amount ?? linkB.data?.escrowAmount ?? 0);
  const currency = redeem.data?.currency || 'NGN';

  // ── 8. Buyer B pays → Funded (mock adapter auto-succeeds) ──────────────
  console.log('\n[8] Buyer B pays (initialize + verify)...');
  const init = await req('POST', '/payments/initialize', {
    token: buyerBToken,
    body: { transactionId, amount: escrowAmount, currency, email: SEEDED_BUYER_B.login },
  });
  check('Initialize payment returns reference', init.ok && !!init.data?.paystackReference, init.raw.slice(0, 200));
  const reference = init.data?.paystackReference;

  console.log(`  ℹ️  Verify request: reference=${reference}, token length=${buyerBToken?.length}`);
  const verifyPay = await req('POST', '/payments/verify', {
    token: buyerBToken,
    body: { reference },
  });
  console.log(`  ℹ️  Verify response: status=${verifyPay.status}, ok=${verifyPay.ok}, hasWarning=${!!verifyPay.data?.warning}, hasRef=${!!verifyPay.data?.paystackReference}`);
  if (verifyPay.data?.warning) console.log(`  ⚠️  Funding warning: ${verifyPay.data.warning}`);
  if (verifyPay.data?.payment) console.log(`  ℹ️  Nested payment: status=${verifyPay.data.payment.status}, ref=${verifyPay.data.payment.paystackReference}`);
  check(
    'Verify payment succeeds (no funding warning)',
    verifyPay.ok && !verifyPay.data?.warning,
    verifyPay.data?.warning || verifyPay.raw.slice(0, 200),
  );

  // ── 9. Both parties see Funded + timeline ──────────────────────────────
  console.log('\n[9] Both parties see Funded status + timeline...');
  const buyerDetail = await waitForEscrowStatus(buyerBToken, transactionId, 'funded');
  const sellerDetail = await waitForEscrowStatus(sellerToken, transactionId, 'funded');
  check('Buyer sees transaction as Funded', !!buyerDetail, `status=${buyerDetail?.status ?? 'not-funded'}`);
  check('Seller sees transaction as Funded', !!sellerDetail, `status=${sellerDetail?.status ?? 'not-funded'}`);
  const timeline = buyerDetail?.events;
  check(
    'Timeline events available (Created → Funded)',
    Array.isArray(timeline) && timeline.length >= 2,
    `events=${Array.isArray(timeline) ? timeline.length : 0}`,
  );

  // ── 10. Transactions lists for buyer & seller ──────────────────────────
  console.log('\n[10] Buyer/seller transaction lists...');
  const buyerTxns = await req('GET', '/escrow/buyer-transactions', { token: buyerBToken });
  const sellerTxns = await req('GET', '/escrow/seller-transactions', { token: sellerToken });
  const buyerHas = (buyerTxns.data || []).some((t) => t.id === transactionId);
  const sellerHas = (sellerTxns.data || []).some((t) => t.id === transactionId);
  check('Buyer transactions list contains txn', buyerTxns.ok && buyerHas, buyerTxns.raw.slice(0, 120));
  check('Seller transactions list contains txn', sellerTxns.ok && sellerHas, sellerTxns.raw.slice(0, 120));

  // ── Summary ────────────────────────────────────────────────────────────
  console.log('\n============================================');
  console.log(`  RESULT: ${passed} passed, ${failed} failed`);
  console.log('============================================');
  if (failed > 0) {
    console.log(`\nE2E flow FAILED (${failed} failed).`);
    process.exit(1);
  }
  console.log('\n✅ Full payment-link flow verified end-to-end.');
  console.log('  - Buyer verified link A (item info + seller profile)');
  console.log('  - Buyer declined link A → seller sees Cancelled');
  console.log('  - Buyer redeemed link B → escrow created');
  console.log('  - Buyer paid → transaction Funded for both parties');
  process.exit(0);
}

main().catch((e) => {
  console.error('Fatal:', e);
  process.exit(1);
});
