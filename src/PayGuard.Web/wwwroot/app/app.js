/* 
   JS  PayGuard  Core
    */

//  SVG Icons 
const icons = {
    dashboard: '<svg viewBox="0 0 24 24"><rect x="3" y="3" width="7" height="7" rx="1"/><rect x="14" y="3" width="7" height="7" rx="1"/><rect x="3" y="14" width="7" height="7" rx="1"/><rect x="14" y="14" width="7" height="7" rx="1"/></svg>',
    wallet: '<svg viewBox="0 0 24 24"><rect x="1" y="4" width="22" height="16" rx="2" ry="2"/><circle cx="16" cy="12" r="2"/><line x1="1" y1="10" x2="23" y2="10"/></svg>',
    transactions: '<svg viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 00-2 2v16a2 2 0 002 2h12a2 2 0 002-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/></svg>',
    kyc: '<svg viewBox="0 0 24 24"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/></svg>',
    disputes: '<svg viewBox="0 0 24 24"><path d="m16 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="m2 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="M7 21h10"/><path d="M12 3v18"/><path d="M3 7h2c2 0 5-1 7-2 2 1 5 2 7 2h2"/></svg>',
    notifications: '<svg viewBox="0 0 24 24"><path d="M18 8A6 6 0 006 8c0 7-3 9-3 9h18s-3-2-3-9"/><path d="M13.73 21a2 2 0 01-3.46 0"/></svg>',
    'payment-links': '<svg viewBox="0 0 24 24"><path d="M10 13a5 5 0 007.54.54l3-3a5 5 0 00-7.07-7.07l-1.72 1.71"/><path d="M14 11a5 5 0 00-7.54-.54l-3 3a5 5 0 007.07 7.07l1.71-1.71"/></svg>',
    profile: '<svg viewBox="0 0 24 24"><path d="M20 21v-2a4 4 0 00-4-4H8a4 4 0 00-4 4v2"/><circle cx="12" cy="7" r="4"/></svg>',
    logout: '<svg viewBox="0 0 24 24"><path d="M9 21H5a2 2 0 01-2-2V5a2 2 0 012-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/></svg>',
    search: '<svg viewBox="0 0 24 24"><circle cx="11" cy="11" r="8"/><line x1="21" y1="21" x2="16.65" y2="16.65"/></svg>',
    'plus-circle': '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="16"/><line x1="8" y1="12" x2="16" y2="12"/></svg>',
    'dollar-sign': '<svg viewBox="0 0 24 24"><line x1="12" y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 000 7h5a3.5 3.5 0 010 7H6"/></svg>',
    'refresh': '<svg viewBox="0 0 24 24"><polyline points="23 4 23 10 17 10"/><path d="M20.49 15a9 9 0 11-2.12-9.36L23 10"/></svg>',
    'send': '<svg viewBox="0 0 24 24"><line x1="22" y1="2" x2="11" y2="13"/><polygon points="22 2 15 22 11 13 2 9 22 2"/></svg>',
    'eye': '<svg viewBox="0 0 24 24"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/></svg>',
    'check-circle': '<svg viewBox="0 0 24 24"><path d="M22 11.08V12a10 10 0 11-5.93-9.14"/><polyline points="22 4 12 14.01 9 11.01"/></svg>',
    'x-circle': '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><line x1="15" y1="9" x2="9" y2="15"/><line x1="9" y1="9" x2="15" y2="15"/></svg>',
    'shield': '<svg viewBox="0 0 24 24"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/></svg>',
    'flag': '<svg viewBox="0 0 24 24"><path d="M4 15s1-1 4-1 5 2 8 2 4-1 4-1V3s-1 1-4 1-5-2-8-2-4 1-4 1z"/><line x1="4" y1="22" x2="4" y2="15"/></svg>',
    'lock': '<svg viewBox="0 0 24 24"><rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0110 0v4"/></svg>',
    'upload': '<svg viewBox="0 0 24 24"><path d="M21 15v4a2 2 0 01-2 2H5a2 2 0 01-2-2v-4"/><polyline points="17 8 12 3 7 8"/><line x1="12" y1="3" x2="12" y2="15"/></svg>',
    'users': '<svg viewBox="0 0 24 24"><path d="M17 21v-2a4 4 0 00-4-4H5a4 4 0 00-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 00-3-3.87"/><path d="M16 3.13a4 4 0 010 7.75"/></svg>',
    'trending-up': '<svg viewBox="0 0 24 24"><polyline points="23 6 13.5 15.5 8.5 10.5 1 18"/><polyline points="17 6 23 6 23 12"/></svg>',
    'trending-down': '<svg viewBox="0 0 24 24"><polyline points="23 18 13.5 8.5 8.5 13.5 1 6"/><polyline points="17 18 23 18 23 12"/></svg>',
    'alert-triangle': '<svg viewBox="0 0 24 24"><path d="M10.29 3.86L1.82 18a2 2 0 001.71 3h16.94a2 2 0 001.71-3L13.71 3.86a2 2 0 00-3.42 0z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/></svg>',
    'clock': '<svg viewBox="0 0 24 24"><circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/></svg>',
};

function iconSvg(name) { return `<span class="icon">${icons[name]||''}</span>`; }

//  State 
const state = {
    token: null,
    refreshToken: null,
    view: 'login',
    page: 1,
    pageSize: 20,
    search: '',
    statusFilter: '',
    data: null,
    totalCount: 0,
    user: null,
    profile: null,
    activeRole: 'Buyer',
    sellerInfo: null,
    devices: [],
    paymentImages: [],
    lastValidationErrors: null, // populated by api() on 400 validation failures
    // Server-advertised mock capability. Fail-closed default: false until the server
    // says otherwise. Every mock surface in this client is gated on it.
    mockEnabled: false,
    showMockActions: false, // toggle for mock action buttons (requires mockEnabled)
};

// ── Mock capability ────────────────────────────────────────────────
// Whether this environment serves mock endpoints, per the server's
// GET /api/v1/mockcapability/status. Fetched WITHOUT the api() helper on purpose:
// it must work before login and before a token exists, and it must never trigger
// the auth-refresh/redirect path on failure.
//
// Fail-closed — a network error, a non-OK status, a malformed body or a missing
// field all leave mockEnabled false. The server's [MockOnly] filter is the real
// security control; this is the UI half, and the safe direction for the UI half to
// fail is "hide everything".
async function fetchMockCapability() {
    try {
        const res = await fetch('/api/v1/mockcapability/status', {
            headers: { 'Accept': 'application/json' },
            cache: 'no-store'
        });
        if (!res.ok) return false;
        const body = await res.json();
        return body?.enabled === true;
    } catch {
        return false;
    }
}

const API = '/api/v1';
let toastContainer;

//  Init 
document.addEventListener('DOMContentLoaded', async () => {
    toastContainer = Object.assign(document.createElement('div'), { className: 'toast-container' });
    document.body.appendChild(toastContainer);

    // Resolve mock capability BEFORE the first render, so the sidebar never paints a
    // "Testing" section that is about to be removed — and never briefly shows mock
    // controls to a user who should not see them.
    state.mockEnabled = await fetchMockCapability();
    if (!state.mockEnabled) state.showMockActions = false;

    const token = sessionStorage.getItem('pg_test_token');
    const refresh = sessionStorage.getItem('pg_test_refresh');
    // The JWT is the source of truth for the active role: tokens are minted with an
    // explicit 'active_role' claim (Buyer at login, Seller after switch-role), so the
    // UI derives the view from the token rather than trusting localStorage — the UI can
    // never desync from what the token actually grants. pg_test_role remains only a
    // fallback for tokens minted before the claim existed.
    const role = decodeJwtRole(token) || localStorage.getItem('pg_test_role') || 'Buyer';
    const deviceId = getDeviceId();
    if (token) {
        state.token = token;
        state.refreshToken = refresh;
        state.activeRole = role;
        state.deviceId = deviceId;
        verifyAndLoad();
    } else {
        renderLogin();
    }
});

//  Helpers 
function $(id) { return document.getElementById(id); }
function esc(s) { return String(s??'').replace(/&/g,'&amp;').replace(/</g,'&lt;').replace(/>/g,'&gt;').replace(/"/g,'&quot;'); }
function trunc(s,n=30) { return s&&s.length>n ? s.substring(0,n)+'...' : s; }

// Decodes the active role from a JWT payload without a library. The server mints both
// ClaimTypes.Role (short 'role' when outbound claim mapping is cleared, full URI
// otherwise) and an explicit short 'active_role' claim — prefer the latter. Used on
// page reload so the sidebar view always matches the stored token's role.
function decodeJwtRole(token) {
    try {
        if (!token) return null;
        const part = token.split('.')[1];
        if (!part) return null;
        const b64 = part.replace(/-/g, '+').replace(/_/g, '/');
        const json = JSON.parse(atob(b64.padEnd(b64.length + (4 - (b64.length % 4)) % 4, '=')));
        return json['active_role'] || json['role'] ||
            json['http://schemas.microsoft.com/ws/2008/06/identity/claims/role'] || null;
    } catch { return null; }
}
function shortId(id) { return id ? id.substring(0,8)+'...' : '-'; }

// Case-insensitive GUID comparison for party identity. The same GUID can arrive
// in different casing from the login/JWT vs the transaction DTO (and users may
// switch roles), so a strict === would silently mark the user as a stranger and
// flip buyer/seller-gated actions. Mirrors the mobile sameUser helper
// (src/PayGuard.Mobile/src/utils/transaction.ts) so both surfaces never drift.
function sameUser(a, b) {
    return !!a && !!b && String(a).trim().toLowerCase() === String(b).trim().toLowerCase();
}
// Exact seller payout: (EscrowAmount × (1 − SellerFeeBps/10000)) + DeliveryFee.
// Delivery fee is exempt from the platform fee. No approximations.
function sellerPayout(t) {
    var escrowAmt = t.escrowAmount || t.amount || 0;
    var feeBps = t.sellerFeeBps != null ? t.sellerFeeBps : 100;
    var delivery = t.deliveryFee || 0;
    return Math.round((escrowAmt * (1 - feeBps / 10000)) + delivery);
}
function formatDate(d) { return d ? new Date(d).toLocaleDateString('en-US',{month:'short',day:'numeric',year:'numeric'}) : '-'; }
function formatDateTime(d) { return d ? new Date(d).toLocaleString('en-US',{month:'short',day:'numeric',hour:'2-digit',minute:'2-digit'}) : '-'; }
function formatMoney(amount,currency='NGN') {
    const n = Number(amount||0);
    return currency+' '+n.toLocaleString('en-US',{minimumFractionDigits:2,maximumFractionDigits:2});
}
function formatPercent(value, decimals) {
    if (decimals === undefined) decimals = 2;
    var n = Number(value);
    if (isNaN(n)) return '0.00%';
    return n.toFixed(decimals) + '%';
}
function getInitials() {
    return ((state.user?.firstName?.[0]||'')+(state.user?.lastName?.[0]||'')).toUpperCase()||'?';
}
function getDeviceId() {
    let id = localStorage.getItem('pg_device_id');
    if (!id) {
        id = 'dev_' + Date.now().toString(36) + '_' + Math.random().toString(36).substring(2, 8);
        localStorage.setItem('pg_device_id', id);
    }
    return id;
}

function toast(msg,type='info') {
    const el = Object.assign(document.createElement('div'),{className:`toast ${type}`,textContent:msg});
    toastContainer.appendChild(el);
    setTimeout(()=>el.remove(),3500);
}

function renderLoading() {
    const main = $('mainContent');
    if (main) main.innerHTML = '<div class="loading"><div class="spinner"></div><p>Loading...</p></div>';
}

// ── Inline Field Error Helpers ───────────────────────────────────────
// Maps ASP.NET model property names to HTML element IDs for the payment link form.
// Returns the element ID or null if no mapping exists.
function fieldIdForName(fieldName) {
    var map = {
        // Payment link fields
        'Description': 'plDesc',
        'DetailedDescription': 'plDetail',
        'Category': 'plCategory',
        'Quantity': 'plQty',
        'UnitPrice': 'plPrice',
        'Currency': 'plCurrency',
        'InspectionWindowHours': 'plInspection',
        'BuyerPublicId': 'plBuyerId',
        'ExpiresAt': null,
        'ImageUrls': null,
        // Login fields
        'Email': 'loginEmail',
        'Password': 'loginPassword',
        // Forgot-password fields
        'ResetCode': 'fpCode',
        'NewPassword': 'fpNew',
        // Register fields
        'FirstName': 'regFirstName',
        'LastName': 'regLastName',
        'Username': 'regUsername',
        'Phone': 'regPhone',
        'Nin': 'regNin',
        // Change Password fields (profile.js)
        'CurrentPassword': 'cpCurrent',
        'NewPassword': 'cpNew',
        // Device token fields (profile.js)
        'Token': 'dtToken',
        'Platform': 'dtPlatform',
        // Step-up OTP fields (profile.js)
        'Otp': 'suOtp',
        // Dispute fields (transactions.js)
        'Reason': 'disputeReason',
        // KYC verification fields (kyc.js)
        'NinNumber': 'kycNin',
        'BvnNumber': 'kycBvn',
        'SelfieUrl': 'kycNinSelfie',
        'ReferenceImageUrl': 'kycBvnRef',
        'BankName': 'kycBank',
        'AccountNumber': 'kycAccountNum',
        'AccountName': 'kycAccountName',
        // Delivery dispatch fields (transactions.js)
        'RiderOrBusName': 'dispRiderName',
        'RiderOrBusPhone': 'dispRiderPhone',
        'HandoffPhotoUrl': 'dispPhotoUrl',
        'FormalCourierTrackingCode': 'dispTrackingCode',
        'Pin': 'delPin',
        // Return dispatch fields
        'RetRiderName': 'retRiderName',
        'RetRiderPhone': 'retRiderPhone',
        'RetPhotoUrl': 'retPhotoUrl',
        'RetPin': 'retPin',
    };
    return map[fieldName] || null;
}

/// Clears all visible field error indicators from form elements inside a modal.
function clearFieldErrors() {
    state.lastValidationErrors = null;
    document.querySelectorAll('.field-error').forEach(function(el) {
        el.classList.remove('visible');
        el.textContent = '';
    });
    document.querySelectorAll('.form-group.input-error').forEach(function(el) {
        el.classList.remove('input-error');
    });
}

/// Shows inline field errors for each field in the `errors` object (from ValidationProblemDetails).
/// The `errors` object maps property names to arrays of error strings, e.g.
///   { "Description": ["The Description field is required."], "Quantity": ["Must be ≥ 1"] }
function showFieldErrors(errors) {
    if (!errors || typeof errors !== 'object') return;
    Object.keys(errors).forEach(function(fieldName) {
        var id = fieldIdForName(fieldName);
        if (!id) return; // no mapped field, skip
        var msg = Array.isArray(errors[fieldName]) ? errors[fieldName].join('; ') : String(errors[fieldName]);
        if (!msg) return;
        // Show error text in the matching field-error div
        var errorEl = document.getElementById('FE_' + id);
        if (errorEl) {
            errorEl.textContent = msg;
            errorEl.classList.add('visible');
        }
        // Add error styling to the parent form-group
        var inputEl = document.getElementById(id);
        if (inputEl) {
            inputEl.closest('.form-group')?.classList.add('input-error');
        }
    });
}

async function api(method, path, body, options) {
    const headers = { 'Content-Type': 'application/json' };
    if (state.token) headers['Authorization'] = `Bearer ${state.token}`;
    if (options?.headers) Object.assign(headers, options.headers);
    const fullUrl = `${API}${path}`;
    // 20-second timeout to prevent endless loading on any page
    const controller = new AbortController();
    const timeoutId = setTimeout(function() { controller.abort(); }, 20000);
    const silent = options?.silent === true;
    try {
        const res = await fetch(fullUrl, { method, headers, body: body ? JSON.stringify(body) : undefined, signal: controller.signal });
        clearTimeout(timeoutId);
        if (res.status === 401 && state.token) {
            // Step-up-protected endpoints (e.g. open dispute) return 401 when a step-up
            // header is missing/invalid — that is NOT a session expiry and must never
            // log the user out. Surfacing the server message keeps the session intact.
            if (options?.skipLogoutOn401) {
                let msg = 'Step-up authentication required.';
                try {
                    const e = await res.json();
                    msg = e.message || e.error || msg;
                } catch { /* keep default */ }
                state.lastValidationErrors = null;
                if (!silent) toast(msg, 'error');
                return null;
            }
            // Only treat as 'session expired' when user already had a token (protected endpoint)
            if (!silent) toast('Session expired. Please log in again.', 'error');
            logout();
            return null;
        }
        if (!res.ok) {
            let msg;
            try {
                const e = await res.json();
                // ASP.NET ValidationProblemDetails has an "errors" dict with field-level errors
                if (e.errors && typeof e.errors === 'object') {
                    state.lastValidationErrors = e.errors;
                    var fieldErrors = Object.keys(e.errors).map(function(field) {
                        var fieldMsgs = Array.isArray(e.errors[field]) ? e.errors[field].join('; ') : String(e.errors[field]);
                        return field + ': ' + fieldMsgs;
                    });
                    msg = fieldErrors.join(' | ');
                    console.warn('[Validation Errors]', fieldErrors);
                } else {
                    state.lastValidationErrors = null;
                    msg = e.message || e.error || e.title || 'Error ' + res.status;
                }
            } catch { msg = 'Request failed ('+res.status+')'; }
            if (!silent) toast(msg, 'error');
            return null;
        }
        return res.status === 204 ? true : res.json();
    } catch(e) {
        clearTimeout(timeoutId);
        if (!silent) {
            if (e.name === 'AbortError') {
                toast('Request timed out. Please try again.', 'error');
            } else {
                toast('Network error: '+e.message, 'error');
            }
        }
        return null;
    }
}
const apiGet = (p, options) => api('GET', p, null, options);
const apiPost = (p, b, options) => api('POST', p, b, options);
const apiPut = (p, b, options) => api('PUT', p, b, options);
const apiDel = (p, options) => api('DELETE', p, null, options);

//  Status Badge — accepts a status key and optional display label
//  If label is omitted, uses the raw status value as display text
//
//  The colour comes from the generated status→tone table (status-tones.js, generated from
//  config/delivery-status-tones.json). This used to carry its own inline map of ~30 states,
//  which is how the four states missing from it rendered grey and how the web app came to
//  disagree with mobile and the admin surfaces about what a status looks like.
function statusBadge(s, label) {
    const c = statusToneFor(s, state.activeRole);
    const displayText = label || s;
    return `<span class="badge badge-${c}"><span class="badge-dot ${c}"></span>${esc(displayText)}</span>`;
}

//  Lifecycle progress % per transaction status — mirrors the mobile app's
//  STATUS_PROGRESS map (src/PayGuard.Mobile/src/utils/transaction.ts) so both
//  surfaces always agree. Unknown statuses fall back to a small floor (5).
const STATUS_PROGRESS = {
    'Pending': 10,
    'AwaitingFunding': 20,
    'Funded': 30,
    'InProgress': 50,
    'Dispatched': 50,
    'Delivered': 70,
    'Released': 100,
    'Completed': 100,
    'Cancelled': 100,
    'Refunded': 100,
};
function progressFor(status) {
    return STATUS_PROGRESS[status] || 5;
}

// Maps internal delivery/transaction statuses to user-friendly labels
const friendlyStatusLabels = {
    'DispatchPinIssued': 'Dispatched',
    'DispatchCallInProgress': 'Calling Rider…',
    'DispatchConfirmed': 'Dispatched',
    'InTransit': 'In Transit',    'DeliveryCallInProgress': 'Verifying…',
    'DeliveryConfirmed': 'Verified — awaiting receipt',
    'DeliveryLocked': 'Delivery Locked',
    'DeliveryOverdue': 'Overdue',
    'DeliveryDisputed': 'Delivery Disputed',
    'RiderArrived': 'Rider Arrived',
  };
  function friendlyStatus(s) { return friendlyStatusLabels[s] || s; }

// Returns the effective display status for a transaction given its delivery record
//
// The backend DisplayStatus is authoritative and is the ONLY thing this should return.
// EscrowService.ComputeDisplayStatus already applies the delivery rule ("Dispatched" for a
// funded or in-progress transaction that has an active delivery record) and already folds
// the internal payout states into their Refunded/Released headlines. Both list endpoints
// populate it, so the derivation below used to be unreachable in practice.
//
// It was still here, which is worse than unreachable: it was a second copy of a server rule,
// so the day ComputeDisplayStatus changed this would quietly disagree with it and nobody
// would find out from a test. The delivery argument is kept for shape compatibility with
// callers, and the branch is gone. If you find yourself wanting to restore it, the fix is
// on the server, not here.
function displayTxnStatus(t, delivery) { // eslint-disable-line no-unused-vars
    return t.displayStatus || t.status;
}

// Parse a description string of the form "[Category] Description text — short"
function parseDescription(desc) {
    if (!desc) return { category: null, text: '-', shortText: '-' };
    var match = desc.match(/^\[([^\]]+)\]\s*(.*)/);
    var fullText = '-';
    if (match) {
        fullText = match[2] || '-';
    } else {
        fullText = desc;
    }
    // Extract short text (before " — " or " - " separator)
    var shortText = fullText;
    var sepMatch = fullText.match(/^(.*?)\s*(?:—|–|-)\s/);
    if (sepMatch) {
        shortText = sepMatch[1];
    }
    return { category: match ? match[1] : null, text: fullText, shortText: shortText.trim() };
}

//  Auth 
async function verifyAndLoad() {
    const profile = await apiGet('/auth/profile');
    if (profile) {
        state.profile = profile;
        state.user = {
            id: profile.id,
            email: profile.email,
            firstName: profile.firstName,
            lastName: profile.lastName,
            username: profile.username || '',
            roles: profile.roles || ['Buyer'],
            kycStatus: profile.kycStatus || 'Incomplete',
            emailVerified: profile.emailVerified,
            phoneVerified: profile.phoneVerified,
            trustScore: profile.trustScore || 50,
            createdAt: profile.createdAt,
            escrowId: profile.escrowId || null,
            credentialVersion: profile.credentialVersion != null ? profile.credentialVersion : 1,
        };
        renderApp();
    } else {
        logout();
    }
}

function logout() {
    state.token = null;
    state.refreshToken = null;
    state.user = null;
    state.profile = null;
    sessionStorage.removeItem('pg_test_token');
    sessionStorage.removeItem('pg_test_refresh');
    sessionStorage.removeItem('pg_test_role');
    renderLogin();
}

//  Sidebar 
function renderSidebar() {
    const role = state.activeRole;
    const initials = getInitials();
    const isBuyer = state.activeRole === 'Buyer';
    const sections = [
        { label: 'Main', items: [
            { id: 'dashboard', icon: 'dashboard', label: 'Dashboard' },
            { id: 'transactions', icon: 'transactions', label: 'Transactions' },
        ]},
        { label: 'Sell', items: isBuyer ? [] : [
            { id: 'payment-links', icon: 'payment-links', label: 'Escrow' },
        ]},
        { label: 'Compliance', items: [
            { id: 'kyc', icon: 'kyc', label: 'KYC Verification' },
            { id: 'disputes', icon: 'disputes', label: 'Disputes' },
        ]},
        { label: 'Testing', items: (!isBuyer && state.mockEnabled) ? [
            { id: 'mock-flow', icon: 'eye', label: 'Mock Flow' },
        ] : []},
        { label: 'Alerts', items: [
            { id: 'notifications', icon: 'notifications', label: 'Notifications' },
        ]},
        { label: 'Account', items: [
            { id: 'profile', icon: 'profile', label: 'Profile' },
        ]},
    ];

    const nav = sections.map(sec =>
        sec.items.length === 0 ? '' :
        '<div class="sidebar-section">'+sec.label+'</div>'+
        sec.items.map(n =>
            '<button class="sidebar-link '+(state.view===n.id?'active':'')+'" onclick="switchView(\''+n.id+'\')">'+
            iconSvg(n.icon)+' '+esc(n.label)+'</button>'
        ).join('')
    ).join('');

    // Apply theme class to body based on role
    document.body.classList.remove('theme-buyer', 'theme-seller');
    document.body.classList.add(isBuyer ? 'theme-buyer' : 'theme-seller');

    document.getElementById('app').innerHTML =
        '<aside class="sidebar">'+
            '<div class="sidebar-logo"><img class="sidebar-logo-icon" src="favicon.svg" width="32" height="32" alt=""><div>'+
            '<div class="sidebar-logo-text">payguard</div><div class="subtle-label">Escrow Protection</div></div>'+
            '<span class="sidebar-logo-badge">v2</span></div>'+
            '<div class="sidebar-user">'+
                '<div class="sidebar-user-avatar">'+initials+'</div>'+
                '<div class="sidebar-user-info">'+
                    '<div class="sidebar-user-name">'+esc((state.user?.firstName||'')+' '+(state.user?.lastName||''))+'</div>'+
                    '<div class="sidebar-user-role">'+esc(role)+'</div>'+
                    (state.user?.username ? '<div class="sidebar-user-username">@'+esc(state.user.username)+'</div>' : '')+
                '</div>'+
                '<button class="switch-role-btn '+(role==='Buyer'?'buyer':'seller')+'" onclick="switchRole()" title="Switch role">'+
                    (role==='Buyer'?' Buyer':' Seller')+
                '</button>'+
            '</div>'+
            '<nav class="sidebar-nav">'+nav+'</nav>'+
            '<div class="sidebar-footer">'+
                '<button class="sidebar-link" onclick="logout()">'+iconSvg('logout')+' Sign Out</button>'+
            '</div>'+
        '</aside>'+
        '<main class="main" id="mainContent"><div class="loading"><div class="spinner"></div></div></main>';
}

function switchView(view) {
    state.view = view;
    state.page = 1;
    state.search = '';
    state.statusFilter = '';
    renderSidebar();
    refreshView();
}

function refreshView() {
    switch(state.view) {
        case 'dashboard': loadDashboard(); break;
        case 'transactions': loadTransactions(); break;
        case 'payment-links': loadPaymentLinks(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'notifications': loadNotifications(); break;
        case 'profile': loadProfilePage(); break;
        case 'mock-flow':
            // Defence in depth: the sidebar no longer links here when mock is off, but
            // switchView('mock-flow') is reachable from the console and any stale view
            // state. Show an explanation rather than a page of 404-ing controls.
            if (!state.mockEnabled) { renderMockUnavailable(); break; }
            loadMockFlow();
            break;
    }
}

// Deep-link / stale-state landing for the mock wizard in an environment that does not
// serve mock endpoints.
function renderMockUnavailable() {
    const main = $('mainContent');
    if (!main) return;
    main.innerHTML =
    '<div class="section-header"><h2>Mock Flow</h2></div>'+
    '<div class="card"><div class="card-body">'+
    '<p style="color:var(--text-muted);margin-bottom:8px">'+
    'The mock flow is <strong>unavailable in this environment</strong>. It is only served in '+
    'Development and Staging, or where <code>Mock:Enabled=true</code> is explicitly configured.</p>'+
    '<p style="color:var(--text-muted);font-size:13px;margin:0">'+
    'No test data was created and no action was taken.</p>'+
    '</div></div>';
}

//  Role Switch 
async function switchRole() {
    const newRole = state.activeRole === 'Buyer' ? 'Seller' : 'Buyer';
    const res = await apiPost('/auth/switch-role', { role: newRole });
    if (res) {
        state.token = res.accessToken;
        state.refreshToken = res.refreshToken;
        state.activeRole = newRole;
        sessionStorage.setItem('pg_test_token', res.accessToken);
        sessionStorage.setItem('pg_test_refresh', res.refreshToken);
        sessionStorage.setItem('pg_test_role', newRole);
        var newProfile = await apiGet('/auth/profile');
        state.profile = newProfile;
        if (newProfile) {
            state.user = {
                id: newProfile.id,
                email: newProfile.email,
                firstName: newProfile.firstName,
                lastName: newProfile.lastName,
                username: newProfile.username || '',
                roles: newProfile.roles || ['Buyer'],
                kycStatus: newProfile.kycStatus || 'Incomplete',
                emailVerified: newProfile.emailVerified,
                phoneVerified: newProfile.phoneVerified,
                trustScore: newProfile.trustScore || 50,
                createdAt: newProfile.createdAt,
                escrowId: newProfile.escrowId || null,
                credentialVersion: newProfile.credentialVersion != null ? newProfile.credentialVersion : 1,
            };
        }
        toast('Switched to '+newRole, 'success');
        renderApp();
    }
}

//  Modal Helpers 
// `owner` is the entity the modal is about (a transaction id, for example). The
// transaction detail's dispatch watcher reads it back to check that a verdict
// landing now belongs to the modal the seller is actually looking at, rather than
// re-opening a modal they have navigated away from.
function openModal(width, content, owner) {
    closeModal();
    if (document.getElementById('modalOverlay')) return;
    const overlay = Object.assign(document.createElement('div'), { className: 'modal-overlay', id: 'modalOverlay' });
    overlay.dataset.pgOwner = owner == null ? '' : String(owner);
    const locked = Boolean(arguments[3]); if (locked) overlay.dataset.pgLocked = 'true';
    overlay.addEventListener('click', e => {
        if (e.target === overlay && overlay.dataset.pgLocked !== 'true') closeModal();
    });
    const modal = Object.assign(document.createElement('div'), { className: 'modal', id: 'modalContent' });
    modal.style.width = width + 'px';
    modal.style.maxWidth = '92vw';
    modal.innerHTML = content;
    overlay.appendChild(modal);
    document.body.appendChild(overlay);
}
function closeModal(force) {
    const overlay = document.getElementById('modalOverlay');
    if (overlay && overlay.dataset.pgLocked === 'true' && !force) return;
    // The dispatch status watcher polls on a timer; it must not outlive the modal it
    // belongs to, or a closed modal would re-open itself when the IVR verdict lands.
    if (typeof stopDispatchStatusWatch === 'function') stopDispatchStatusWatch();
    if (overlay) overlay.remove();
}

//  Pagination 
function goPage(p) { state.page = p; refreshView(); }
function doFilter() { state.statusFilter = ($('statusFilter')?.value||''); state.page = 1; refreshView(); }

//  Forgot Password 
let forgotPasswordEmail = '';
function showForgotPassword() {
    closeModal();
    openModal(420,
        '<h3> Forgot Password</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Enter your email to receive a password reset code.</p>'+
        '<div class="form-group"><label>Email</label><input type="email" id="fpEmail" required placeholder="you@example.com"></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" onclick="forgotPassword()">Send Reset Code</button></div>'
    );
}
let forgotInFlight = false;
async function forgotPassword() {
    if (forgotInFlight) return;
    const email = $('fpEmail')?.value?.trim();
    if (!email) { toast('Email is required', 'warning'); return; }
    forgotInFlight = true;
    const btn = document.querySelector('#modalContent .btn-primary');
    if (btn) { btn.disabled = true; btn.textContent = 'Sending…'; }
    const res = await apiPost('/auth/forgot-password', { email });
    forgotInFlight = false;
    if (btn) { btn.disabled = false; btn.textContent = 'Send Reset Code'; }
    if (res) {
        toast('If that email exists, a reset code has been sent.', 'success');
        // Move straight into the reset step (code + new password) — the old flow sent the
        // code and then stopped, leaving the user with nowhere to enter it.
        showResetPassword(email);
    }
}

//  Reset Password — enter the emailed code + a new password to complete the reset.
function showResetPassword(email) {
    forgotPasswordEmail = email || forgotPasswordEmail;
    closeModal();
    openModal(440,
        '<h3> Reset Password</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Enter the reset code from the email sent to <strong>'+esc(forgotPasswordEmail)+'</strong> and choose a new password.</p>'+
        '<div class="form-group"><label>Reset Code</label><input type="text" id="fpCode" placeholder="Paste the code from your email" autocomplete="one-time-code"><div class="field-error" id="FE_fpCode"></div></div>'+
        '<div class="form-group"><label>New Password</label><div class="pw-wrapper"><input type="password" id="fpNew" required placeholder="Min. 12 characters, uppercase, lowercase, digit, special char" minlength="12" autocomplete="new-password"><button type="button" class="pw-toggle" onclick="togglePwReveal(\'fpNew\', this)" tabindex="-1" aria-label="Toggle password visibility">&#128065;</button></div><div class="field-error" id="FE_fpNew"></div></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="showForgotPassword()">Change Email</button>'+
            '<button class="btn btn-primary" onclick="resetPassword()">Reset Password</button></div>'
    );
}
let resetInFlight = false;
async function resetPassword() {
    const code = $('fpCode')?.value?.trim();
    const newPassword = $('fpNew')?.value;
    // The reset code is the full token from the email (NOT a 6-digit PIN).
    if (!code) { toast('Paste the reset code from your email', 'warning'); return; }
    if (!newPassword || newPassword.length < 12) { toast('Password must be at least 12 characters with uppercase, lowercase, digit, and special character', 'warning'); return; }
    // Reset codes are single-use server-side (deleted after a successful reset),
    // so guard against a double-click burning the code.
    if (resetInFlight) return;
    resetInFlight = true;
    const btn = document.querySelector('#modalContent .btn-primary');
    if (btn) { btn.disabled = true; btn.textContent = 'Resetting…'; }
    const res = await apiPost('/auth/reset-password', {
        email: forgotPasswordEmail,
        resetCode: code,
        newPassword: newPassword,
    });
    resetInFlight = false;
    if (btn) { btn.disabled = false; btn.textContent = 'Reset Password'; }
    if (res) {
        toast('Password reset successfully. Please sign in.', 'success');
        closeModal();
        forgotPasswordEmail = '';
        showLoginForm();
    }
}

//  Export all functions globally 
Object.assign(window, {
    $, esc, trunc, shortId, formatDate, formatDateTime, formatMoney, formatPercent, toast, renderLoading,
    api, apiGet, apiPost, apiPut, apiDel, statusBadge, progressFor, iconSvg, icons,
    state, API,
    logout, verifyAndLoad, switchView, refreshView, switchRole,
    renderSidebar,
    openModal, closeModal, goPage, doFilter, getInitials, getDeviceId,
    showForgotPassword, forgotPassword, showResetPassword, resetPassword,
    clearFieldErrors, showFieldErrors, fieldIdForName,
    sameUser,
    friendlyStatusLabels, friendlyStatus, displayTxnStatus, parseDescription,
});
