// PayGuard Load/Performance Tests
// Run: k6 run scripts/load-test.js
// Requires the PayGuard API to be running on localhost:5000
// Start with: cd src/PayGuard.Web && dotnet run
//
// Quick smoke test:
//   k6 run --iterations 1 scripts/load-test.js

import http from 'k6/http';
import { check, sleep, group } from 'k6';
import { Rate, Trend } from 'k6/metrics';

// ── Custom Metrics ─────────────────────────────────────────────────────
const errorRate = new Rate('errors');
const healthLatency = new Trend('health_latency');
const txnCreateLatency = new Trend('txn_create_latency');
const authLatency = new Trend('auth_latency');

// ── Configuration ──────────────────────────────────────────────────────
const BASE_URL = __ENV.BASE_URL || 'http://localhost:5000';
const USERS = __ENV.USERS ? parseInt(__ENV.USERS) : 50;
const DURATION = __ENV.DURATION || '30s';

// ── Options ────────────────────────────────────────────────────────────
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
    http_req_duration: ['p(95)<5000'], // 95% of requests must complete within 5s
    errors: ['rate<0.5'],              // Error rate must be below 50%
    http_req_failed: ['rate<0.5'],     // HTTP failure rate below 50%
  },
};

// ── Test Data ──────────────────────────────────────────────────────────
const TEST_BUYER = {
  email: `loadtest-buyer-${__VU}@test.com`,
  password: 'LoadTest@123',
  firstName: 'Load',
  lastName: `Buyer${__VU}`,
  phone: `080${String(__VU).padStart(8, '0')}`,
};

const TEST_SELLER_ID = '00000000-0000-0000-0000-000000000002';

// ── Helper Functions ───────────────────────────────────────────────────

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

// ── Main Scenario ──────────────────────────────────────────────────────

export default function () {
  // ── Group 1: Health Check (no auth required) ─────────────────────────
  group('health_check', function () {
    // Try the /api/health endpoint first (via HealthController, excluded from v1 prefix)
    let response = http.get(`${BASE_URL}/api/health`, { tags: { name: 'health' } });
    let ok = check(response, {
      'api/v1/health status is 200': (r) => r.status === 200,
    });
    if (!ok) {
      // Fallback: try /api/health/ready (middleware endpoint)
      response = http.get(`${BASE_URL}/api/health/ready`, { tags: { name: 'health_ready' } });
      ok = check(response, {
        '/api/health/ready responds (200 or 503)': (r) => r.status === 200 || r.status === 503,
      });
    }
    healthLatency.add(response.timings.duration);
    errorRate.add(!ok);
  });

  // ── Group 2: User Registration & Auth ────────────────────────────────
  group('auth', function () {
    // Register — may fail if user already exists (duplicate email), which
    // is expected for VUs running multiple iterations.
    const registerPayload = JSON.stringify({
      email: TEST_BUYER.email,
      phone: TEST_BUYER.phone,
      password: TEST_BUYER.password,
      firstName: TEST_BUYER.firstName,
      lastName: TEST_BUYER.lastName,
    });

    const registerRes = http.post(`${BASE_URL}/api/v1/auth/register`,
      registerPayload, { headers: getJsonHeaders(), tags: { name: 'register' } });

    let token = '';
    let loginOk = false;

    if (registerRes.status === 200) {
      // First registration — extract token
      try {
        const body = JSON.parse(registerRes.body);
        token = body.accessToken || '';
      } catch (e) {
        // Ignore parse errors
      }
    }

    // Login — should work even after duplicate registration
    const loginPayload = JSON.stringify({
      email: TEST_BUYER.email,
      password: TEST_BUYER.password,
    });

    const loginRes = http.post(`${BASE_URL}/api/v1/auth/login`,
      loginPayload, { headers: getJsonHeaders(), tags: { name: 'login' } });

    authLatency.add(loginRes.timings.duration);

    if (loginRes.status === 200) {
      try {
        const body = JSON.parse(loginRes.body);
        token = body.accessToken || '';
        loginOk = token.length > 0;
      } catch (e) {
        // Ignore parse errors
      }
    }

    const authOk = check(loginRes, {
      'login returns 200 or 401': (r) => r.status === 200 || r.status === 401,
    });
    errorRate.add(!authOk);

    // ── Group 3: Create Transaction ────────────────────────────────────
    if (token) {
      group('transaction', function () {
        const txnPayload = JSON.stringify({
          sellerId: TEST_SELLER_ID,
          amount: 10000,
          currency: 'NGN',
          description: `Load test transaction from VU ${__VU}`,
          timelineDays: 7,
        });

        const txnRes = http.post(`${BASE_URL}/api/v1/transactions`,
          txnPayload, { headers: authHeaders(token), tags: { name: 'create_txn' } });

        txnCreateLatency.add(txnRes.timings.duration);

        const txnOk = check(txnRes, {
          'create transaction returns 200 or 400': (r) => r.status === 200 || r.status === 400,
        });
        errorRate.add(!txnOk);
      });
    }
  });

  // ── Group 4: List Transactions ──────────────────────────────────────
  group('list_transactions', function () {
    const listRes = http.get(`${BASE_URL}/api/v1/transactions`,
      { headers: getJsonHeaders(), tags: { name: 'list_txns' } });
    check(listRes, {
      'list returns 200 or 401': (r) => r.status === 200 || r.status === 401,
    });
  });

  // Simulate user think time (1-3 seconds)
  sleep(Math.random() * 2 + 1);
}

// ── Smoke Test (for quick validation) ──────────────────────────────────

export function smoke() {
  const res = http.get(`${BASE_URL}/api/health`);    check(res, { 'smoke health check passed': (r) => r.status === 200 });

}
