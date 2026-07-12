// PayGuard Load/Performance Tests
// Run: k6 run scripts/load-test.js
// Requires the PayGuard API to be running on localhost:5000
// Start with: cd src/PayGuard.Web && dotnet run --urls http://localhost:5000 --no-launch-profile
//
// Quick smoke test (1 iteration):
//   k6 run --iterations 1 scripts/load-test.js

import http from 'k6/http';
import { check, sleep, group } from 'k6';
import { Rate, Trend } from 'k6/metrics';

// ── Custom Metrics ─────────────────────────────────────────────────────
const errorRate = new Rate('errors');
const http500Rate = new Rate('http_500s');
const healthLatency = new Trend('health_latency');
const txnCreateLatency = new Trend('txn_create_latency');
const authLatency = new Trend('auth_latency');

// ── Configuration ──────────────────────────────────────────────────────
const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';
const USERS = __ENV.USERS ? parseInt(__ENV.USERS) : 10;
const DURATION = __ENV.DURATION || '30s';

// ═══════════════════════════════════════════════════════════════════════
// OPTIONS
// ═══════════════════════════════════════════════════════════════════════
export const options = {
  stages: [
    // Ramp up from 0 to target users over 10s
    { duration: '10s', target: USERS },
    // Stay at target for the main duration
    { duration: DURATION, target: USERS },
    // Ramp down to 0 over 5s
    { duration: '5s', target: 0 },
  ],
  thresholds: {
    http_req_duration: ['p(95)<5000'],  // 95% of requests under 5s
    http_req_failed: ['rate<0.7'],      // Allow expected 400s from registration; real server errors tracked via http_500s
    http_500s: ['rate<0.05'],           // <5% actual server errors (5xx)
  },
};

// ═══════════════════════════════════════════════════════════════════════
// HELPERS
// ═══════════════════════════════════════════════════════════════════════

function getJsonHeaders() {
  return {
    'Content-Type': 'application/json',
    'Accept': 'application/json',
  };
}

function authHeaders(token) {
  return {
    'Content-Type': 'application/json',
    'Accept': 'application/json',
    'Authorization': `Bearer ${token}`,
  };
}

// Each VU registers once. On subsequent iterations the registration is skipped.
// The `http_500s` metric (expected 0%) is the real measure of server health.
const VU_REGISTERED = new Set();

// ═══════════════════════════════════════════════════════════════════════
// SCENARIO
// ═══════════════════════════════════════════════════════════════════════

export default function () {
  // ── Phase 1: Health Check (no auth, always succeeds) ──────────────
  group('health_check', function () {
    const response = http.get(`${BASE_URL}/api/health`, { tags: { name: 'health' } });
    const ok = check(response, {
      'health status is 200': (r) => r.status === 200,
    });
    healthLatency.add(response.timings.duration);
    errorRate.add(!ok);
    http500Rate.add(response.status >= 500);
  });

  // ── Phase 2: Single user registration per VU (first iteration only) ─
  // Each VU picks a unique email based on its VU ID, so registration
  // succeeds on the first run and returns 400 (already exists) thereafter.
  // Login is used on subsequent iterations to get a fresh JWT.

  const vuEmail = `loadtest-vu-${__VU}@test.com`;
  const vuPhone = `+2348000000${String(__VU).padStart(4, '0')}`;

  group('auth', function () {
    let token = '';

    // Only register on the first iteration per VU. On subsequent iterations
    // the user already exists, so registration would return 400 unnecessarily.
    if (!VU_REGISTERED.has(__VU)) {
      const registerPayload = JSON.stringify({
        email: vuEmail,
        phone: vuPhone,
        password: 'LoadTest@123#Secure',
        firstName: 'Load',
        lastName: `TestVU${__VU}`,
      });

      const registerRes = http.post(`${BASE_URL}/api/v1/auth/register`,
        registerPayload, { headers: getJsonHeaders(), tags: { name: 'register' } });

      // 200 = just registered, 400 = already exists (from previous test run)
      if (registerRes.status === 200) {
        VU_REGISTERED.add(__VU);
        try { token = JSON.parse(registerRes.body).accessToken || ''; } catch {}
      } else if (registerRes.status === 400) {
        // User exists from a previous run — that's fine, login will work
        VU_REGISTERED.add(__VU);
      }
    }

    // Login — should always succeed since user exists
    const loginPayload = JSON.stringify({
      email: vuEmail,
      password: 'LoadTest@123#Secure',
    });

    const loginRes = http.post(`${BASE_URL}/api/v1/auth/login`,
      loginPayload, { headers: getJsonHeaders(), tags: { name: 'login' } });

    authLatency.add(loginRes.timings.duration);
    http500Rate.add(loginRes.status >= 500);

    if (loginRes.status === 200) {
      try { token = JSON.parse(loginRes.body).accessToken || ''; } catch {}
    }

    // ── Phase 3: Wallet (auth required) ────────────────────────────────
    if (token) {
      group('wallet', function () {
        const walletRes = http.get(`${BASE_URL}/api/v1/wallet/balance`,
          { headers: authHeaders(token), tags: { name: 'wallet' } });
        check(walletRes, {
          'wallet balance returns 200': (r) => r.status === 200,
        });
        http500Rate.add(walletRes.status >= 500);
      });

      // ── Phase 4: List transactions (auth required) ──────────────────
      group('list_transactions', function () {
        const listRes = http.get(`${BASE_URL}/api/v1/transactions`,
          { headers: authHeaders(token), tags: { name: 'list_txns' } });
        check(listRes, {
          'list transactions returns 200': (r) => r.status === 200,
        });
        http500Rate.add(listRes.status >= 500);
      });

      // ── Phase 5: Notifications (auth required) ──────────────────────
      group('notifications', function () {
        const notifRes = http.get(`${BASE_URL}/api/v1/notifications?pageSize=5`,
          { headers: authHeaders(token), tags: { name: 'notifications' } });
        check(notifRes, {
          'notifications returns 200': (r) => r.status === 200,
        });
        http500Rate.add(notifRes.status >= 500);
      });

      // ── Phase 6: Unread count (auth required) ───────────────────────
      group('unread_count', function () {
        const unreadRes = http.get(`${BASE_URL}/api/v1/notifications/unread-count`,
          { headers: authHeaders(token), tags: { name: 'unread_count' } });
        check(unreadRes, {
          'unread count returns 200': (r) => r.status === 200,
        });
        http500Rate.add(unreadRes.status >= 500);
      });
    }
  });

  // Simulate user think time (0.5-2 seconds)
  sleep(Math.random() * 1.5 + 0.5);
}
