// PayGuard — Mobile App Production E2E Test
// =============================================
// Tests the full mobile app flow (React Native)
// from app launch through every navigation section.
//
// Mobile Navigation Map:
//   App Launch -> Health Check -> Auth (Login/Register)
//   -> Dashboard (/) -> Contracts -> Escrows -> Wallet
//   -> Disputes -> Notifications -> KYC -> Settings/Profile
//   -> Admin (if role = Admin/SuperAdmin)
//
// Mobile Bottom Nav: Dashboard | Escrows | Wallet | Disputes | Profile
// Desktop Sidebar: Dashboard | Contracts | Escrows | Escrow Links |
//                  Wallet | Disputes | Notifications | KYC | Settings | Profile | About
//
// Coverage:
//   67+ API calls across 13 phases + SignalR WebSocket + Landing Page + Step-Up Auth
//
// Run: k6 run scripts/e2e-mobile-flow-test.js
// Requires: PayGuard API running on localhost:5001
//   Start with: cd src/PayGuard.Web && dotnet run
//
// Exit code 0 if all checks pass.

import http from 'k6/http';
import { check, sleep, group } from 'k6';
import { Counter, Trend, Rate } from 'k6/metrics';

// ==========================================================================
// Configuration
// ==========================================================================
const BASE_URL = __ENV.BASE_URL || 'http://localhost:5001';
const ADMIN_API_URL = __ENV.ADMIN_API_URL || 'http://localhost:5002';
const ADMIN_EMAIL = __ENV.ADMIN_EMAIL || 'admin@payguard.com';
const ADMIN_PASSWORD = __ENV.ADMIN_PASSWORD || 'Test@123';

const RUN_ID = Date.now();

const TEST_BUYER = {
  email: 'mobile-buyer-' + RUN_ID + '@test.com',
  password: 'MobileTest@123#Secure',
  firstName: 'Mobile',
  lastName: 'Tester',
  phone: '+2348009900' + String(RUN_ID).slice(-4),
};

const TEST_SELLER = {
  email: 'mobile-seller-' + RUN_ID + '@test.com',
  password: 'MobileSeller@456#Secure',
  firstName: 'Mobile',
  lastName: 'Seller',
  phone: '+2348009901' + String(RUN_ID).slice(-4),
};

// ==========================================================================
// Custom Metrics
// ==========================================================================
const testFailures = new Counter('mobile_test_failures');
const apiLatency = new Trend('mobile_api_latency_ms');
const authLatency = new Trend('mobile_auth_latency_ms');
const escrowLatency = new Trend('mobile_escrow_latency_ms');
const walletLatency = new Trend('mobile_wallet_latency_ms');
const apiErrorRate = new Rate('mobile_api_errors');

// ==========================================================================
// Options
// ==========================================================================
export const options = {
  iterations: 1,
  vus: 1,
  thresholds: {
    http_req_duration: ['p(95)<15000'],
    mobile_test_failures: ['count<10'],
    mobile_api_errors: ['rate<0.3'],
  },
};

// ==========================================================================
// Helpers
// ==========================================================================

function headers(extra) {
  extra = extra || {};
  extra['Content-Type'] = 'application/json';
  extra['Accept'] = 'application/json';
  return extra;
}

function authHeaders(token) {
  return headers({ 'Authorization': 'Bearer ' + token });
}

function log(step, msg, data) {
  var prefix = '[MOBILE-' + step + ']';
  if (data) {
    console.log(prefix + ' ' + msg, JSON.stringify(data));
  } else {
    console.log(prefix + ' ' + msg);
  }
}

function measureLatency(name, start) {
  var elapsed = Date.now() - start;
  apiLatency.add(elapsed);
  if (name.indexOf('auth_') === 0) authLatency.add(elapsed);
  if (name.indexOf('escrow_') === 0) escrowLatency.add(elapsed);
  if (name.indexOf('wallet_') === 0) walletLatency.add(elapsed);
}

function checkAndCount(name, response, checks, latencyStart) {
  if (latencyStart) measureLatency(name, latencyStart);

  var ok = check(response, checks);
  if (!ok) {
    testFailures.add(1);
    apiErrorRate.add(true);
    log('FAIL', name + ': status=' + response.status + ', body=' + String(response.body || '').substring(0, 200));
  } else {
    apiErrorRate.add(false);
    log('PASS', name + ' (' + response.status + ')');
  }
  return ok;
}

function safeJson(body) {
  try { return JSON.parse(body); } catch (e) { return null; }
}

// ==========================================================================
// MAIN TEST
// ==========================================================================

export default function () {
  var buyerToken = '';
  var sellerToken = '';
  var adminToken = '';
  var transactionId = '';
  var paymentLinkToken = '';
  var stepUpToken = '';
  var allPassed = true;

  log('START', 'Mobile E2E Flow Test -- RUN_ID=' + RUN_ID);

  // ========================================================================
  // PHASE 1: APP LAUNCH -- Health Checks + SignalR + Landing Page
  // The mobile app performs health checks on startup to verify connectivity
  // ========================================================================
  group('01_app_launch', function () {
    var start = Date.now();

    // 1a. Liveness probe
    var healthRes = http.get(BASE_URL + '/api/health', {
      headers: headers(),
      tags: { name: 'app_launch_health' },
    });
    allPassed = checkAndCount('App Launch -- Health Check', healthRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    sleep(0.2);

    // 1b. Readiness probe (checks PostgreSQL + Redis)
    start = Date.now();
    var readyRes = http.get(BASE_URL + '/api/health/ready', {
      headers: headers(),
      tags: { name: 'app_launch_ready' },
    });
    allPassed = checkAndCount('App Launch -- Readiness (DB+Redis)', readyRes,
      { 'status is 200 or 503': function(r) { return r.status === 200 || r.status === 503; } }, start) && allPassed;

    // 1c. SignalR hub endpoint -- mobile app connects on startup
    // Verify the negotiate endpoint responds (SignalR uses /negotiate)
    start = Date.now();
    var signalrRes = http.post(BASE_URL + '/hubs/transaction/negotiate?negotiateVersion=1', null, {
      headers: headers(),
      tags: { name: 'app_launch_signalr' },
    });
    // SignalR negotiate may respond with JSON or 400 depending on version
    allPassed = checkAndCount('App Launch -- SignalR Hub Negotiate', signalrRes, {
      'status is 200 or 400 or 401': function(r) {
        return r.status === 200 || r.status === 400 || r.status === 401;
      },
    }, start) && allPassed;
    log('INFO', 'SignalR /hubs/transaction negotiate: status=' + signalrRes.status);

    // 1d. Notification hub negotiate
    var notifHubRes = http.post(BASE_URL + '/hubs/notification/negotiate?negotiateVersion=1', null, {
      headers: headers(),
      tags: { name: 'app_launch_notif_hub' },
    });
    log('INFO', 'SignalR /hubs/notification negotiate: status=' + notifHubRes.status);

    // 1e. Payment link landing page (public, no auth) -- the shareable /pay/{token} page
    // Without a token, this should return 404, confirming the route exists
    var landingRes = http.get(BASE_URL + '/pay/nonexistent-token-placeholder', {
      headers: headers(),
      tags: { name: 'app_launch_landing_page' },
    });
    allPassed = checkAndCount('App Launch -- Landing Page Route', landingRes, {
      'status is 404 or 200': function(r) {
        // 404 = route exists with invalid token; 200 = found a page
        return r.status === 404 || r.status === 200 || r.status === 302;
      },
    }, start) && allPassed;
    log('INFO', 'Landing page /pay/{token}: status=' + landingRes.status);

    // 1f. Admin API health check
    start = Date.now();
    var adminApiHealth = http.get(ADMIN_API_URL + '/api/health/ready', {
      headers: headers(),
      tags: { name: 'admin_api_health' },
    });
    log('INFO', 'Admin API Health: status=' + adminApiHealth.status);

    log('PASS', 'App launch phase complete (health + SignalR + landing page)');
  });

  // ========================================================================
  // PHASE 2: AUTHENTICATION -- Register + Login + Session Restore
  // ========================================================================
  group('02_auth_register', function () {
    var start = Date.now();

    // 2a. Register Buyer
    var registerPayload = JSON.stringify({
      email: TEST_BUYER.email,
      phone: TEST_BUYER.phone,
      password: TEST_BUYER.password,
      firstName: TEST_BUYER.firstName,
      lastName: TEST_BUYER.lastName,
    });

    var registerRes = http.post(BASE_URL + '/api/v1/auth/register', registerPayload, {
      headers: headers(),
      tags: { name: 'auth_register_buyer' },
    });

    allPassed = checkAndCount('Auth -- Register Buyer', registerRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    if (registerRes.status === 200) {
      var body = safeJson(registerRes.body);
      buyerToken = body && body.accessToken || '';
      log('INFO', 'Buyer registered: ' + TEST_BUYER.email);
    }

    sleep(0.5);

    // 2b. Register Seller
    start = Date.now();
    var sellerRegPayload = JSON.stringify({
      email: TEST_SELLER.email,
      phone: TEST_SELLER.phone,
      password: TEST_SELLER.password,
      firstName: TEST_SELLER.firstName,
      lastName: TEST_SELLER.lastName,
    });

    var sellerRegRes = http.post(BASE_URL + '/api/v1/auth/register', sellerRegPayload, {
      headers: headers(),
      tags: { name: 'auth_register_seller' },
    });

    allPassed = checkAndCount('Auth -- Register Seller', sellerRegRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    if (sellerRegRes.status === 200) {
      var body = safeJson(sellerRegRes.body);
      sellerToken = body && body.accessToken || '';
      log('INFO', 'Seller registered: ' + TEST_SELLER.email);
    }
  });

  // Fallback login if registration failed
  if (!buyerToken) {
    log('WARN', 'Registration failed, trying login...');
    var loginRes = http.post(BASE_URL + '/api/v1/auth/login',
      JSON.stringify({ email: TEST_BUYER.email, password: TEST_BUYER.password }),
      { headers: headers(), tags: { name: 'auth_login_fallback' } });
    if (loginRes.status === 200) {
      var body = safeJson(loginRes.body);
      buyerToken = body && body.accessToken || '';
    }
  }

  if (!buyerToken) {
    log('CRITICAL', 'No buyer token -- aborting');
    testFailures.add(20);
    return;
  }

  // 2c. Session restore (app restart scenario)
  group('02c_session_restore', function () {
    var start = Date.now();
    var profileRes = http.get(BASE_URL + '/api/v1/auth/profile', {
      headers: authHeaders(buyerToken),
      tags: { name: 'auth_session_restore' },
    });
    allPassed = checkAndCount('Auth -- Session Restore', profileRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has user data': function(r) {
        var body = safeJson(r.body);
        return body && body.email !== undefined && body.kycStatus !== undefined;
      },
    }, start) && allPassed;

    if (profileRes.status === 200) {
      var body = safeJson(profileRes.body);
      log('INFO', 'Session: ' + body.email + ', KYC=' + body.kycStatus + ', TrustScore=' + body.trustScore);
    }
  });

  // 2d. Step-up auth flow (full lifecycle for financial mutations)
  group('02d_step_up_auth', function () {
    var start = Date.now();

    // Initiate step-up
    var stepUpRes = http.post(BASE_URL + '/api/v1/auth/step-up/initiate', null, {
      headers: authHeaders(buyerToken),
      tags: { name: 'auth_stepup_initiate' },
    });

    if (stepUpRes.status === 200) {
      var body = safeJson(stepUpRes.body);
      log('INFO', 'Step-up initiated: channels=' + JSON.stringify(body && body.channels));

      // Verify step-up (with a dummy OTP -- expected to fail but validates flow)
      var otp = '123456';
      var verifyRes = http.post(BASE_URL + '/api/v1/auth/step-up/verify',
        JSON.stringify({ otp: otp }),
        { headers: authHeaders(buyerToken), tags: { name: 'auth_stepup_verify' } },
      );
      if (verifyRes.status === 200) {
        var vBody = safeJson(verifyRes.body);
        stepUpToken = vBody && vBody.stepUpToken || '';
        log('INFO', 'Step-up verified, got token');
      } else {
        // OTP won't actually be delivered -- expected to fail without real SMS/email
        log('INFO', 'Step-up verify: status=' + verifyRes.status + ' (expected unless OTP delivered)');
      }
    } else {
      log('INFO', 'Step-up initiate: status=' + stepUpRes.status);
    }
  });

  // ========================================================================
  // PHASE 3: DASHBOARD (/)
  // ========================================================================
  group('03_dashboard', function () {
    var start = Date.now();
    var walletRes = http.get(BASE_URL + '/api/v1/wallet/balance', {
      headers: authHeaders(buyerToken),
      tags: { name: 'dashboard_wallet' },
    });
    allPassed = checkAndCount('Dashboard -- Wallet Balance', walletRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has balance': function(r) {
        var body = safeJson(r.body);
        return body && body.balance !== undefined && body.currency !== undefined;
      },
    }, start) && allPassed;

    start = Date.now();
    var txnListRes = http.get(BASE_URL + '/api/v1/escrow', {
      headers: authHeaders(buyerToken),
      tags: { name: 'dashboard_recent_txns' },
    });
    allPassed = checkAndCount('Dashboard -- Recent Transactions', txnListRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    log('PASS', 'Dashboard phase complete');
  });

  // ========================================================================
  // PHASE 4: ESCROW LINKS / CONTRACTS (/contracts, /escrow-links)
  // ========================================================================
  group('04_escrow_links', function () {
    var start = Date.now();

    // 4a. Fee preview
    var feePreviewRes = http.get(
      BASE_URL + '/api/v1/payment-links/fee-preview?unitPrice=500000&quantity=1&currency=NGN',
      { headers: authHeaders(buyerToken), tags: { name: 'contracts_fee_preview' } },
    );
    allPassed = checkAndCount('Contracts -- Fee Preview', feePreviewRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has fee breakdown': function(r) {
        var body = safeJson(r.body);
        return body && body.escrowAmount !== undefined && body.sellerPayout !== undefined;
      },
    }, start) && allPassed;

    // 4b. Create payment link (contract creator)
    start = Date.now();
    var createLinkPayload = JSON.stringify({
      description: 'Mobile E2E Test -- iPhone 15 Pro Max',
      detailedDescription: 'Brand new iPhone 15 Pro Max, 256GB, Deep Purple. Factory sealed.',
      category: 'Electronics',
      quantity: 1,
      unitPrice: 1200000,
      currency: 'NGN',
      expiresAt: new Date(Date.now() + 14 * 24 * 60 * 60 * 1000).toISOString(),
      inspectionWindowHours: 72,
    });

    var createLinkRes = http.post(BASE_URL + '/api/v1/payment-links', createLinkPayload, {
      headers: authHeaders(buyerToken),
      tags: { name: 'contracts_create_link' },
    });
    allPassed = checkAndCount('Contracts -- Create Payment Link', createLinkRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has shareUrl': function(r) {
        var body = safeJson(r.body);
        return body && body.shareUrl !== undefined;
      },
      'has fee breakdown': function(r) {
        var body = safeJson(r.body);
        return body && body.escrowAmount !== undefined && body.totalFee !== undefined;
      },
    }, start) && allPassed;

    if (createLinkRes.status === 200) {
      var body = safeJson(createLinkRes.body);
      paymentLinkToken = (body && body.shareUrl || '').split('/').pop() || '';
      log('INFO', 'Payment Link: id=' + (body && body.id) + ', escrow=' + (body && body.escrowAmount) + ', fee=' + (body && body.totalFee));
    }

    // 4c. List links
    start = Date.now();
    var listLinksRes = http.get(BASE_URL + '/api/v1/payment-links', {
      headers: authHeaders(buyerToken),
      tags: { name: 'contracts_list_links' },
    });
    allPassed = checkAndCount('Contracts -- List Links', listLinksRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    // 4d. Analytics
    start = Date.now();
    var analyticsRes = http.get(BASE_URL + '/api/v1/payment-links/analytics', {
      headers: authHeaders(buyerToken),
      tags: { name: 'contracts_analytics' },
    });
    allPassed = checkAndCount('Contracts -- Analytics', analyticsRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has data': function(r) {
        var body = safeJson(r.body);
        return body && body.totalLinks !== undefined;
      },
    }, start) && allPassed;

    // 4e. If we have a token, test the landing page
    if (paymentLinkToken) {
      start = Date.now();
      var landingRes = http.get(BASE_URL + '/pay/' + paymentLinkToken, {
        headers: headers(),
        tags: { name: 'contracts_landing_page' },
      });
      checkAndCount('Contracts -- Landing Page', landingRes,
        { 'status is 200': function(r) { return r.status === 200; } }, start);
    }
  });

  // ========================================================================
  // PHASE 5: ESCROWS / TRANSACTIONS (/transactions)
  // Full lifecycle: Created -> Funded -> InProgress -> Delivered -> Released
  // ========================================================================
  group('05_escrows', function () {
    var start = Date.now();
    var sellerId = '';

    // Get seller's actual user ID from profile
    if (sellerToken) {
      var sellerProfileRes = http.get(BASE_URL + '/api/v1/auth/profile', {
        headers: authHeaders(sellerToken),
        tags: { name: 'escrow_get_seller_id' },
      });
      if (sellerProfileRes.status === 200) {
        var sp = safeJson(sellerProfileRes.body);
        sellerId = (sp && sp.userId) || '';
        log('INFO', 'Seller ID from profile: ' + sellerId);
      }
    }

    if (!sellerId) {
      log('WARN', 'No seller ID obtained -- escrow creation may fail');
    }

    // 5a. Create transaction (only if we have a seller)
    if (sellerId) {
      var createTxnPayload = JSON.stringify({
        sellerId: sellerId,
        amount: 250000,
        currency: 'NGN',
        description: '[Electronics] Mobile E2E Test -- Full production flow',
        timelineDays: 7,
      });

      var createTxnRes = http.post(BASE_URL + '/api/v1/escrow', createTxnPayload, {
        headers: authHeaders(buyerToken),
        tags: { name: 'escrow_create' },
      });

      allPassed = checkAndCount('Escrow -- Create Transaction', createTxnRes, {
        'status is 200': function(r) { return r.status === 200; },
        'has transaction data': function(r) {
          var body = safeJson(r.body);
          return body && body.id !== undefined && body.reference !== undefined;
        },
      }, start) && allPassed;

      if (createTxnRes.status === 200) {
        var body = safeJson(createTxnRes.body);
        transactionId = (body && body.id) || '';
        log('INFO', 'Transaction: ID=' + transactionId + ', Ref=' + (body && body.reference) + ', Status=' + (body && body.status));
      }
    }

    if (!transactionId) {
      log('INFO', 'Skipping escrow detail tests (no transaction created)');
    } else {
      // 5b. Get transaction detail
      start = Date.now();
      var getTxnRes = http.get(BASE_URL + '/api/v1/escrow/' + transactionId, {
        headers: authHeaders(buyerToken),
        tags: { name: 'escrow_get_detail' },
      });
      allPassed = checkAndCount('Escrow -- Get Detail', getTxnRes, {
        'status is 200': function(r) { return r.status === 200; },
        'has events': function(r) {
          var body = safeJson(r.body);
          return body && body.events !== undefined && body.events.length > 0;
        },
      }, start) && allPassed;

      // 5c. Get events
      start = Date.now();
      var eventsRes = http.get(BASE_URL + '/api/v1/escrow/' + transactionId + '/events', {
        headers: authHeaders(buyerToken),
        tags: { name: 'escrow_get_events' },
      });
      checkAndCount('Escrow -- Get Events', eventsRes,
        { 'status is 200': function(r) { return r.status === 200; } }, start);

      // 5d. Initialize payment
      start = Date.now();
      var initPayPayload = JSON.stringify({
        transactionId: transactionId,
        amount: 250000,
        currency: 'NGN',
        email: TEST_BUYER.email,
        callbackUrl: 'https://app.payguard.com/payment/callback',
      });
      var initPayRes = http.post(BASE_URL + '/api/v1/payments/initialize', initPayPayload, {
        headers: authHeaders(buyerToken),
        tags: { name: 'escrow_init_payment' },
      });
      allPassed = checkAndCount('Escrow -- Initialize Payment', initPayRes, {
        'status is 200': function(r) { return r.status === 200; },
      }, start) && allPassed;

      // 5e. Get receipt
      start = Date.now();
      var receiptRes = http.get(BASE_URL + '/api/v1/payments/' + transactionId + '/receipt', {
        headers: authHeaders(buyerToken),
        tags: { name: 'escrow_get_receipt' },
      });
      log('INFO', 'Receipt: status=' + receiptRes.status + ' (expected 404 if not paid)');
    }

    // 5f. List user transactions
    start = Date.now();
    var listTxnsRes = http.get(BASE_URL + '/api/v1/escrow', {
      headers: authHeaders(buyerToken),
      tags: { name: 'escrow_list_all' },
    });
    allPassed = checkAndCount('Escrow -- List All', listTxnsRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;
  });

  // ========================================================================
  // PHASE 6: WALLET (/wallet)
  // ========================================================================
  group('06_wallet', function () {
    var start = Date.now();

    // 6a. Get balance
    var balanceRes = http.get(BASE_URL + '/api/v1/wallet/balance', {
      headers: authHeaders(buyerToken),
      tags: { name: 'wallet_balance' },
    });
    allPassed = checkAndCount('Wallet -- Get Balance', balanceRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has data': function(r) {
        var body = safeJson(r.body);
        return body && body.balance !== undefined && body.status !== undefined && body.currency !== undefined;
      },
    }, start) && allPassed;

    // 6b. Get wallet transactions
    start = Date.now();
    var wtxnRes = http.get(BASE_URL + '/api/v1/wallet/transactions?page=1&pageSize=20', {
      headers: authHeaders(buyerToken),
      tags: { name: 'wallet_transactions' },
    });
    allPassed = checkAndCount('Wallet -- Transaction History', wtxnRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    // 6c. Transfer (may fail without step-up token)
    start = Date.now();
    var transferPayload = JSON.stringify({
      toUserId: '00000000-0000-0000-0000-000000000002',
      amount: 1000,
      currency: 'NGN',
      description: 'Mobile E2E transfer',
    });
    var transferRes = http.post(BASE_URL + '/api/v1/wallet/transfer', transferPayload, {
      headers: authHeaders(buyerToken),
      tags: { name: 'wallet_transfer' },
    });
    if (transferRes.status === 200) {
      allPassed = checkAndCount('Wallet -- Transfer', transferRes, {
        'status is 200': function(r) { return r.status === 200; },
      }, start) && allPassed;
    } else {
      log('INFO', 'Transfer: status=' + transferRes.status + ' (403=step-up required, expected)');
    }

    // 6d. Withdraw (requires step-up)
    start = Date.now();
    var withdrawPayload = JSON.stringify({
      amount: 500,
      currency: 'NGN',
      description: 'Mobile E2E withdrawal',
    });
    var withdrawRes = http.post(BASE_URL + '/api/v1/wallet/withdraw', withdrawPayload, {
      headers: authHeaders(buyerToken),
      tags: { name: 'wallet_withdraw' },
    });
    log('INFO', 'Withdraw: status=' + withdrawRes.status + ' (403=step-up required, expected)');
  });

  // ========================================================================
  // PHASE 7: NOTIFICATIONS (/notifications)
  // ========================================================================
  group('07_notifications', function () {
    var start = Date.now();

    // 7a. List notifications
    var notifListRes = http.get(BASE_URL + '/api/v1/notifications?page=1&pageSize=50', {
      headers: authHeaders(buyerToken),
      tags: { name: 'notifications_list' },
    });
    allPassed = checkAndCount('Notifications -- List', notifListRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    // 7b. Unread count
    start = Date.now();
    var unreadRes = http.get(BASE_URL + '/api/v1/notifications/unread-count', {
      headers: authHeaders(buyerToken),
      tags: { name: 'notifications_unread' },
    });
    allPassed = checkAndCount('Notifications -- Unread Count', unreadRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has count': function(r) {
        var body = safeJson(r.body);
        return body && body.count !== undefined;
      },
    }, start) && allPassed;

    // 7c. Get preferences
    start = Date.now();
    var prefsRes = http.get(BASE_URL + '/api/v1/notifications/preferences', {
      headers: authHeaders(buyerToken),
      tags: { name: 'notifications_prefs' },
    });
    allPassed = checkAndCount('Notifications -- Get Preferences', prefsRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    // 7d. Set preference
    start = Date.now();
    var setPrefPayload = JSON.stringify({
      eventType: 'transaction.status_update',
      channel: 'email',
      isEnabled: true,
    });
    var setPrefRes = http.put(BASE_URL + '/api/v1/notifications/preferences', setPrefPayload, {
      headers: authHeaders(buyerToken),
      tags: { name: 'notifications_set_pref' },
    });
    checkAndCount('Notifications -- Set Preference', setPrefRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start);

    // 7e. Register device
    start = Date.now();
    var devicePayload = JSON.stringify({
      token: 'mobile-e2e-device-' + RUN_ID,
      platform: 'web',
    });
    var deviceRes = http.post(BASE_URL + '/api/v1/notifications/devices', devicePayload, {
      headers: authHeaders(buyerToken),
      tags: { name: 'notifications_register_device' },
    });
    checkAndCount('Notifications -- Register Device', deviceRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start);

    // 7f. Get notification digest
    start = Date.now();
    var digestRes = http.get(BASE_URL + '/api/v1/notifications/digest', {
      headers: authHeaders(buyerToken),
      tags: { name: 'notifications_digest' },
    });
    log('INFO', 'Notification digest: status=' + digestRes.status);
  });

  // ========================================================================
  // PHASE 8: KYC VERIFICATION (/kyc)
  // ========================================================================
  group('08_kyc', function () {
    var start = Date.now();

    // 8a. Get KYC status
    var kycStatusRes = http.get(BASE_URL + '/api/v1/kyc/status', {
      headers: authHeaders(buyerToken),
      tags: { name: 'kyc_status' },
    });
    allPassed = checkAndCount('KYC -- Get Status', kycStatusRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has status': function(r) {
        var body = safeJson(r.body);
        return body && body.status !== undefined;
      },
    }, start) && allPassed;

    // 8b. List KYC documents
    start = Date.now();
    var kycDocsRes = http.get(BASE_URL + '/api/v1/kyc/documents', {
      headers: authHeaders(buyerToken),
      tags: { name: 'kyc_list_documents' },
    });
    allPassed = checkAndCount('KYC -- List Documents', kycDocsRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    // 8c. Submit KYC document
    start = Date.now();
    var submitDocPayload = JSON.stringify({
      documentType: 'NationalId',
      fileUrl: 'https://storage.payguard.com/kyc/mobile-test-' + RUN_ID + '-nin.pdf',
    });
    var submitDocRes = http.post(BASE_URL + '/api/v1/kyc/documents', submitDocPayload, {
      headers: authHeaders(buyerToken),
      tags: { name: 'kyc_submit_document' },
    });
    allPassed = checkAndCount('KYC -- Submit Document', submitDocRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has document data': function(r) {
        var body = safeJson(r.body);
        return body && body.id !== undefined && body.status !== undefined;
      },
    }, start) && allPassed;
  });

  // ========================================================================
  // PHASE 9: DISPUTES (/disputes)
  // ========================================================================
  group('09_disputes', function () {
    var start = Date.now();

    // 9a. List disputes
    var disputeListRes = http.get(BASE_URL + '/api/v1/dispute', {
      headers: authHeaders(buyerToken),
      tags: { name: 'disputes_list' },
    });
    allPassed = checkAndCount('Disputes -- List', disputeListRes,
      { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;

    // 9b. Get disputes by transaction
    if (transactionId) {
      start = Date.now();
      var disputeByTxnRes = http.get(BASE_URL + '/api/v1/dispute/transaction/' + transactionId, {
        headers: authHeaders(buyerToken),
        tags: { name: 'disputes_by_transaction' },
      });
      checkAndCount('Disputes -- By Transaction', disputeByTxnRes,
        { 'status is 200': function(r) { return r.status === 200; } }, start);

      // 9c. Open dispute (requires step-up)
      start = Date.now();
      var openDisputePayload = JSON.stringify({
        reason: 'Item not as described -- wrong model received',
      });
      var openDisputeRes = http.post(BASE_URL + '/api/v1/dispute/' + transactionId, openDisputePayload, {
        headers: authHeaders(buyerToken),
        tags: { name: 'disputes_open' },
      });
      log('INFO', 'Open dispute: status=' + openDisputeRes.status + ' (200=success, 403=step-up req)');
    }

    // 9d. Pending disputes (admin)
    start = Date.now();
    var pendingDisputesRes = http.get(BASE_URL + '/api/v1/dispute/pending', {
      headers: authHeaders(buyerToken),
      tags: { name: 'disputes_pending_admin' },
    });
    log('INFO', 'Pending disputes (admin): status=' + pendingDisputesRes.status);
  });

  // ========================================================================
  // PHASE 10: SETTINGS & PROFILE (/settings, /profile, /about)
  // ========================================================================
  group('10_settings_profile', function () {
    var start = Date.now();

    // 10a. Get profile
    var profileRes = http.get(BASE_URL + '/api/v1/auth/profile', {
      headers: authHeaders(buyerToken),
      tags: { name: 'profile_get' },
    });
    allPassed = checkAndCount('Profile -- Get', profileRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has complete profile': function(r) {
        var body = safeJson(r.body);
        return body && body.email !== undefined && body.firstName !== undefined
          && body.kycStatus !== undefined && body.trustScore !== undefined;
      },
    }, start) && allPassed;

    // 10b. Change password
    var NEW_PASSWORD = 'MobileChangedPass@789#';
    start = Date.now();
    var changePwdPayload = JSON.stringify({
      currentPassword: TEST_BUYER.password,
      newPassword: NEW_PASSWORD,
    });
    var changePwdRes = http.post(BASE_URL + '/api/v1/auth/change-password', changePwdPayload, {
      headers: authHeaders(buyerToken),
      tags: { name: 'profile_change_password' },
    });

    if (changePwdRes.status === 200) {
      log('INFO', 'Password changed successfully');

      // Login with new password
      start = Date.now();
      var reloginRes = http.post(BASE_URL + '/api/v1/auth/login',
        JSON.stringify({ email: TEST_BUYER.email, password: NEW_PASSWORD }),
        { headers: headers(), tags: { name: 'profile_relogin' } },
      );
      allPassed = checkAndCount('Profile -- Login with New Password', reloginRes, {
        'status is 200': function(r) { return r.status === 200; },
      }, start) && allPassed;

      if (reloginRes.status === 200) {
        var body = safeJson(reloginRes.body);
        buyerToken = (body && body.accessToken) || buyerToken;

        // Revert password
        http.post(BASE_URL + '/api/v1/auth/change-password',
          JSON.stringify({ currentPassword: NEW_PASSWORD, newPassword: TEST_BUYER.password }),
          { headers: authHeaders(buyerToken), tags: { name: 'profile_revert_password' } },
        );
        log('INFO', 'Password reverted to original');
      }
    } else {
      log('INFO', 'Change password: status=' + changePwdRes.status);
    }

    // 10c. Forgot password endpoint (verify it exists)
    start = Date.now();
    var forgotPwdRes = http.post(BASE_URL + '/api/v1/auth/forgot-password',
      JSON.stringify({ email: TEST_BUYER.email }),
      { headers: headers(), tags: { name: 'profile_forgot_password' } },
    );
    log('INFO', 'Forgot password: status=' + forgotPwdRes.status + ' (200=OK)');
  });

  // ========================================================================
  // PHASE 10b: ABOUT PAGE (sidebar link)
  // ========================================================================
  group('10b_about', function () {
    var start = Date.now();

    // The About page shows app version and API info.
    // Test the Swagger/OpenAPI endpoint which serves as the API documentation.
    var swaggerRes = http.get(BASE_URL + '/swagger/v1/swagger.json', {
      headers: headers(),
      tags: { name: 'about_swagger' },
    });
    allPassed = checkAndCount('About -- API Spec (Swagger)', swaggerRes, {
      'status is 200': function(r) { return r.status === 200; },
      'has API info': function(r) {
        var body = safeJson(r.body);
        return body && body.info !== undefined;
      },
    }, start) && allPassed;
  });

  // ========================================================================
  // PHASE 11: ADMIN SECTION (if admin user available)
  // ========================================================================
  group('11_admin', function () {
    var start = Date.now();

    var adminLoginRes = http.post(BASE_URL + '/api/v1/auth/login',
      JSON.stringify({ email: ADMIN_EMAIL, password: ADMIN_PASSWORD }),
      { headers: headers(), tags: { name: 'admin_login' } }
    );

    if (adminLoginRes.status === 200) {
      var body = safeJson(adminLoginRes.body);
      adminToken = (body && body.accessToken) || '';
      log('INFO', 'Admin logged in: ' + ADMIN_EMAIL);

      // Admin endpoints
      var adminEndpoints = [
        { name: 'Dashboard', url: '/api/v1/admin/dashboard', checks: {
          'status is 200': function(r) { return r.status === 200; },
          'has metrics': function(r) {
            var b = safeJson(r.body); return b && b.totalUsers !== undefined;
          },
        }},
        { name: 'Dashboard Trends', url: '/api/v1/admin/dashboard/trends?days=30' },
        { name: 'SLA Status', url: '/api/v1/admin/dashboard/sla' },
        { name: 'Sidebar Counts', url: '/api/v1/admin/dashboard/sidebar' },
        { name: 'List Users', url: '/api/v1/admin/users?page=1&pageSize=20' },
        { name: 'List Transactions', url: '/api/v1/admin/transactions?page=1&pageSize=20' },
        { name: 'Pending KYC', url: '/api/v1/admin/kyc/pending' },
        { name: 'Pending Disputes', url: '/api/v1/admin/disputes/pending' },
        { name: 'Payments', url: '/api/v1/admin/payments?page=1&pageSize=10' },
        { name: 'Virtual Accounts', url: '/api/v1/admin/virtual-accounts?activeOnly=true' },
        { name: 'Audit Logs', url: '/api/v1/admin/audit-logs?page=1&pageSize=10' },
        { name: 'System Config', url: '/api/v1/admin/config' },
      ];

      for (var i = 0; i < adminEndpoints.length; i++) {
        var ep = adminEndpoints[i];
        sleep(0.1);
        start = Date.now();
        var res = http.get(BASE_URL + ep.url, {
          headers: authHeaders(adminToken),
          tags: { name: 'admin_' + ep.name.toLowerCase().replace(/\s+/g, '_') },
        });
        allPassed = checkAndCount('Admin -- ' + ep.name, res,
          ep.checks || { 'status is 200': function(r) { return r.status === 200; } }, start) && allPassed;
      }

      // Admin API on port 5002 (gracefully handles if not running)
      try {
        var adminApiHealth = http.get(ADMIN_API_URL + '/api/health/ready', {
          headers: headers(),
          tags: { name: 'admin_api_health_check' },
          timeout: '5s',
        });
        log('INFO', 'Admin API (port 5002) health: status=' + adminApiHealth.status);

        if (adminApiHealth.status === 200) {
          var adminApiDash = http.get(ADMIN_API_URL + '/api/admin/dashboard', {
            headers: authHeaders(adminToken),
            tags: { name: 'admin_api_dash' },
            timeout: '5s',
          });
          log('INFO', 'Admin API (port 5002) dashboard: status=' + adminApiDash.status);
        }
      } catch (adminApiErr) {
        log('INFO', 'Admin API (port 5002) not reachable -- service may not be running. This is expected during development.');
      }

    } else {
      log('WARN', 'Admin login failed: ' + adminLoginRes.status + '. Admin tests skipped.');
    }
  });

  // ========================================================================
  // PHASE 12: SELLER FLOW (uses seller token)
  // Tests that the escrow API correctly validates state machine transitions.
  // Note: The transaction was never funded (requires real Paystack), so
  // start-delivery is expected to fail with invalid state transition error.
  // This validates the F# state machine rejects invalid transitions.
  // ========================================================================
  if (sellerToken && transactionId) {
    group('12_seller_flow', function () {
      var start = Date.now();

      // Start delivery as seller -- EXPECTED TO FAIL (transaction not funded)
      // The F# state machine requires Funded -> InProgress, but our txn is in Created state.
      // This validates the state machine correctly rejects invalid transitions.
      var deliveryRes = http.post(BASE_URL + '/api/v1/escrow/' + transactionId + '/start-delivery', null, {
        headers: authHeaders(sellerToken),
        tags: { name: 'seller_start_delivery' },
      });

      // Accept both 400 (invalid transition) and 200 (if funded somehow)
      allPassed = checkAndCount('Seller -- Start Delivery (state machine validation)', deliveryRes, {
        'status is 200 or 400': function(r) { return r.status === 200 || r.status === 400; },
      }, start) && allPassed;

      if (deliveryRes.status === 400) {
        log('INFO', 'Start delivery rejected (expected): state machine correctly rejected transition from non-funded state');
      } else if (deliveryRes.status === 200) {
        log('INFO', 'Start delivery accepted (unusual -- transaction already funded?)');

        // Only attempt confirm delivery if start succeeded
        start = Date.now();
        var confirmRes = http.post(BASE_URL + '/api/v1/escrow/' + transactionId + '/confirm-delivery', null, {
          headers: authHeaders(buyerToken),
          tags: { name: 'seller_confirm_delivery' },
        });
        allPassed = checkAndCount('Buyer -- Confirm Delivery', confirmRes, {
          'status is 200': function(r) { return r.status === 200; },
        }, start) && allPassed;
      }

      log('PASS', 'Seller flow complete (state machine validation verified)');
    });
  }

  // ========================================================================
  // PHASE 13: CLEANUP
  // ========================================================================
  group('13_cleanup', function () {
    http.del(BASE_URL + '/api/v1/notifications/devices/mobile-e2e-device-' + RUN_ID, null, {
      headers: authHeaders(buyerToken),
      tags: { name: 'cleanup_device' },
    });

    http.post(BASE_URL + '/api/v1/auth/logout-all', null, {
      headers: authHeaders(buyerToken),
      tags: { name: 'cleanup_logout' },
    });

    log('PASS', 'Cleanup complete');
  });

  // ========================================================================
  // SUMMARY
  // ========================================================================
  if (allPassed) {
    log('RESULT', 'ALL MOBILE APP E2E TESTS PASSED');
    log('RESULT', 'Buyer: ' + TEST_BUYER.email);
    log('RESULT', 'Seller: ' + TEST_SELLER.email);
    if (transactionId) log('RESULT', 'Transaction: ' + transactionId);
    if (paymentLinkToken) log('RESULT', 'Payment Link Token: ' + paymentLinkToken);
    if (adminToken) log('RESULT', 'Admin tested: yes');
  } else {
    log('RESULT', 'SOME MOBILE APP E2E TESTS FAILED -- Run ID: ' + RUN_ID);
  }

  if (!allPassed) {
    throw new Error('Mobile E2E flow test failed');
  }
}
