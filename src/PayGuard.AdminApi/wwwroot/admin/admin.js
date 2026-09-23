// ── State ──────────────────────────────────────────────
let state = {
    token: null,
    view: 'login',
    page: 1,
    pageSize: 20,
    search: '',
    source: '',
    statusFilter: '',
    status: '',
    data: null,
    totalCount: 0,
    user: null,
    errorEventItems: [],
    errorEventDetail: null,
};

// Auto-refresh intervals (cleared on view switch)
let errorEventsRefreshInterval = null;
let dashboardRefreshInterval = null;

function clearAutoRefresh() {
    if (errorEventsRefreshInterval) {
        clearInterval(errorEventsRefreshInterval);
        errorEventsRefreshInterval = null;
    }
    if (dashboardRefreshInterval) {
        clearInterval(dashboardRefreshInterval);
        dashboardRefreshInterval = null;
    }
}

const API_BASE = '/api/v1/admin';
const AUTH_API = '/api/v1/admin/auth';
let toastContainer = null;
let lastAuthError = null; // Server-provided reason for the last failed auth call

// ── Init ──────────────────────────────────────────────
document.addEventListener('DOMContentLoaded', () => {
    toastContainer = document.createElement('div');
    toastContainer.className = 'toast-container';
    document.body.appendChild(toastContainer);

    // Check for stored session
    const token = sessionStorage.getItem('pg_admin_token');
    if (token) {
        state.token = token;
        verifyToken().then(valid => {
            if (!valid) { state.token = null; sessionStorage.removeItem('pg_admin_token'); renderLogin(); return; }
            if (valid.mustChangePassword) renderChangePassword();
            else renderApp();
        });
    } else {
        renderLogin();
    }
});

// ── Toast ────────────────────────────────────────────
// Mirrors the React admin's toast-action pattern (design-system §4.21): an
// optional action renders a small underlined button after the message — used
// for the "View audit log" deep-link on destructive-action confirmations.
function toast(message, type = 'info', action = null) {
    const el = document.createElement('div');
    el.className = `toast ${type}`;
    el.innerHTML = `<span>${escapeHtml(message)}</span>`;
    if (action && action.label && typeof action.onClick === 'function') {
        const btn = document.createElement('button');
        btn.textContent = action.label;
        btn.style.cssText = 'margin-left:10px;background:none;border:none;color:inherit;text-decoration:underline;cursor:pointer;font:inherit;padding:0';
        btn.addEventListener('click', action.onClick);
        el.appendChild(btn);
    }
    toastContainer.appendChild(el);
    setTimeout(() => el.remove(), 3000);
}

// ── Loading ──────────────────────────────────────────
function renderLoading() {
    document.getElementById('app').innerHTML = '<div class="loading"><div class="spinner"></div></div></div>';
}

// ── API ───────────────────────────────────────────────
async function apiRequest(method, url, body = null) {
    const headers = { 'Content-Type': 'application/json' };
    // Capture the token this specific request is sent with, so a 401 from a stale
    // in-flight request cannot wipe out a token that was refreshed mid-flight.
    const sentToken = state.token ? state.token : null;
    if (sentToken) headers['Authorization'] = `Bearer ${sentToken}`;

    const res = await fetch(url, { method, headers, body: body ? JSON.stringify(body) : null });
    if (res.status === 403) {
        const text = await res.text();
        try { const err = JSON.parse(text); toast(err.message || 'Forbidden', 'error'); }
        catch { toast('Access denied from external IP', 'error'); }
        return null;
    }
    if (res.status === 401) {
        // Capture the server-provided reason (lockout, bad credentials, expired
        // session) so the login page can surface it instead of a generic message.
        try { const err = await res.clone().json(); lastAuthError = err.message || err.error || null; }
        catch { lastAuthError = null; }
        // A 401 means the token used for THIS request is invalid, expired, or its
        // backing session was terminated (revocation, password change, legacy jti,
        // or forced re-login). Only treat it as a session expiry if that token is
        // STILL the current one — a 401 from an old request that raced a successful
        // re-login must not clobber the fresh login (which both toasts in sequence).
        if (state.token && sentToken && state.token === sentToken) {
            state.token = null;
            sessionStorage.removeItem('pg_admin_token');
            if (state.view !== 'login') {
                renderLogin();
                toast('Session expired or revoked — please sign in again.', 'error');
            }
        }
        return null;
    }
    if (!res.ok) {
        const text = await res.text();
        try { const err = JSON.parse(text); toast(err.message || err.error || 'Request failed', 'error'); }
        catch { toast(`Request failed (${res.status})`, 'error'); }
        return null;
    }
    return res.status === 204 ? true : res.json();
}

function apiGet(path) { return apiRequest('GET', `${API_BASE}${path}`); }
function apiPost(path, body) { return apiRequest('POST', `${API_BASE}${path}`, body); }
function apiPut(path, body) { return apiRequest('PUT', `${API_BASE}${path}`, body); }
function apiDel(path) { return apiRequest('DELETE', `${API_BASE}${path}`); }
function authPost(path, body) { return apiRequest('POST', `${AUTH_API}${path}`, body); }

// ── Auth ───────────────────────────────────────────────
async function verifyToken() {
    const res = await authPost('/verify');
    if (res) { state.user = res; return res; }
    return null;
}

// ── Render: Force password change ───────────────────────────────
// Shown when the signed-in admin's token carries must_change_password=true.
// Server-side, all other admin endpoints return 403 until this is completed.
function renderChangePassword() {
    state.view = 'changePassword';
    document.getElementById('app').innerHTML = `
        <div class="login-page">
            <div class="login-card">
                <div class="logo"><img class="logo-icon" src="favicon.svg" width="40" height="40" alt=""></div>
                <h1>Update Password</h1>
                <p class="subtitle">You must set a new password before continuing</p>
                <form id="changePasswordForm">
                    <div class="form-group">
                        <label>Current Password</label>
                        <input type="password" id="cpCurrent" required>
                    </div>
                    <div class="form-group">
                        <label>New Password</label>
                        <input type="password" id="cpNew" required minlength="8" autocomplete="new-password">
                    </div>
                    <div class="form-group">
                        <label>Confirm New Password</label>
                        <input type="password" id="cpConfirm" required autocomplete="new-password">
                    </div>
                    <button type="submit" class="btn btn-primary btn-full">Update Password</button>
                </form>
                <p id="cpError" style="color:var(--danger);font-size:13px;margin-top:12px;display:none"></p>
            </div>
        </div>`;

    document.getElementById('changePasswordForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        const current = document.getElementById('cpCurrent').value;
        const next = document.getElementById('cpNew').value;
        const confirm = document.getElementById('cpConfirm').value;
        const errorEl = document.getElementById('cpError');
        errorEl.style.display = 'none';
        if (next.length < 12) { errorEl.textContent = 'New password must be at least 12 characters'; errorEl.style.display = 'block'; return; }
        if (next !== confirm) { errorEl.textContent = 'Passwords do not match'; errorEl.style.display = 'block'; return; }

        const res = await authPost('/change-password', { currentPassword: current, newPassword: next });
        if (res) {
            state.token = null;
            sessionStorage.removeItem('pg_admin_token');
            renderLogin();
            toast('Password updated — please sign in with your new password', 'success');
        } else {
            errorEl.textContent = 'Could not update password. Check your current password and try again.';
            errorEl.style.display = 'block';
        }
    });
}

// ── Render: Login ──────────────────────────────────────
function renderLogin() {
    state.view = 'login';
    document.getElementById('app').innerHTML = `
        <div class="login-page">
            <div class="login-card">
                <div class="logo"><img class="logo-icon" src="favicon.svg" width="40" height="40" alt=""></div>
                <h1 class="brand-word" style="text-align:center">payguard <small>admin</small></h1>
                <p class="subtitle">Sign in to manage the platform</p>
                <form id="loginForm">
                    <div class="form-group">
                        <label>Email</label>
                        <input type="email" id="loginEmail" required placeholder="admin@payguard.com">
                    </div>
                    <div class="form-group">
                        <label>Password</label>
                        <input type="password" id="loginPassword" required placeholder="Enter your password">
                    </div>
                    <button type="submit" class="btn btn-primary btn-full">Sign In</button>
                </form>
                <p id="loginError" style="color:var(--danger);font-size:13px;margin-top:12px;display:none"></p>
            </div>
        </div>`;

    document.getElementById('loginForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        const email = document.getElementById('loginEmail').value;
        const password = document.getElementById('loginPassword').value;
        const errorEl = document.getElementById('loginError');
        errorEl.style.display = 'none';

        renderLoading();
        lastAuthError = null;
        const res = await authPost('/login', { login: email, password });
        if (res) {
            state.token = res.accessToken;
            sessionStorage.setItem('pg_admin_token', res.accessToken);
            state.user = { adminId: res.userId, roles: res.roles };
            if (res.mustChangePassword) {
                renderChangePassword();
                toast('Please set a new password before continuing', 'warning');
            } else {
                renderApp();
                toast('Logged in successfully', 'success');
            }
        } else {
            // Show the server-provided reason (e.g. a temporary lockout) when
            // available instead of a generic message.
            errorEl.textContent = lastAuthError || 'Invalid credentials or not authorized';
            errorEl.style.display = 'block';
            renderLogin();
        }
    });
}

// ── Render: App ────────────────────────────────────────
function renderApp() {
    state.view = 'dashboard';
    renderSidebar();
    loadDashboard();
}

// ── SVG icon helper ──
function sidebarIcon(svgContent) {
    return `<span class="icon"><svg viewBox="0 0 24 24">${svgContent}</svg></span>`;
}

function renderSidebar() {
    // Define nav items organized by section
    const mainNav = [
        { id: 'dashboard', label: 'Dashboard', icon: '<path d="M3 9l9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><polyline points="9 22 9 12 15 12 15 22"/>' },
        { id: 'transactions', label: 'Transactions', icon: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/><polyline points="10 9 9 9 8 9"/>' },
        { id: 'kyc', label: 'KYC Reviews', icon: '<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>' },
        { id: 'disputes', label: 'Disputes', icon: '<path d="m16 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="m2 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="M7 21h10"/><path d="M12 3v18"/><path d="M3 7h2c2 0 5-1 7-2 2 1 5 2 7 2h2"/>' },
        { id: 'payments', label: 'Payments', icon: '<line x1="12" y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6"/>' },
        { id: 'paymentops', label: 'Payment Ops', icon: '<path d="M3 3v18h18"/><path d="M18 9l-5 5-3-3-4 4"/><circle cx="18" cy="9" r="1"/>' },
        { id: 'kyb', label: 'KYB Threshold', icon: '<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>' },
        { id: 'approvals', label: 'Approvals', icon: '<polyline points="9 11 12 14 22 4"/><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11"/>' },
        { id: 'rules', label: 'Escrow Rules', icon: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="9" y1="15" x2="15" y2="15"/>' },
    ];

    const userNav = [
        { id: 'appusers', label: 'App Users', icon: '<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>' },
        { id: 'sessions', label: 'Sessions', icon: '<rect x="3" y="4" width="18" height="18" rx="2" ry="2"/><line x1="16" y1="2" x2="16" y2="6"/><line x1="8" y1="2" x2="8" y2="6"/><line x1="3" y1="10" x2="21" y2="10"/><path d="M8 14h.01M12 14h.01M16 14h.01M8 18h.01M12 18h.01M16 18h.01"/>' },
    ];

    const settingsNav = [
        { id: 'teams', label: 'Teams', icon: '<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>' },
        { id: 'mock', label: 'Mock Mode', icon: '<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>' },
        { id: 'lockdown', label: 'Lockdown', icon: '<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>' },
        { id: 'audit', label: 'Audit Logs', icon: '<path d="M12 20h9"/><path d="M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z"/>' },
        { id: 'config', label: 'Configurations', icon: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1 0 2.83 2 2 0 0 1-2.83 0l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-2 2 2 2 0 0 1-2-2v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83 0 2 2 0 0 1 0-2.83l.06-.06A1.65 1.65 0 0 0 4.68 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1-2-2 2 2 0 0 1 2-2h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 0-2.83 2 2 0 0 1 2.83 0l.06.06A1.65 1.65 0 0 0 9 4.68a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 2-2 2 2 0 0 1 2 2v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 0 2 2 0 0 1 0 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 2 2 2 2 0 0 1-2 2h-.09a1.65 1.65 0 0 0-1.51 1z"/>' },
        { id: 'adapters', label: 'Adapters', icon: '<path d="M4 9V5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4"/><path d="M2 9h20v6H2z"/><path d="M4 15v4a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4"/>' },
        { id: 'breakglass', label: 'Break-Glass', icon: '<circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>' },
        { id: 'errorevents', label: 'Error Events', icon: '<path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>' },
    ];

    function renderNavGroup(items) {
        return items.map(n => `
            <button class="sidebar-link ${state.view === n.id ? 'active' : ''}"
                    onclick="switchView('${n.id}')">
                ${sidebarIcon(n.icon)} ${n.label}
            </button>
        `).join('');
    }

    // Save sidebar scroll position before re-render
    const oldSidebar = document.querySelector('.sidebar-nav');
    const savedScrollTop = oldSidebar ? oldSidebar.scrollTop : 0;

    const env = window.APP_ENV || 'Development';
    const envHtml = env === 'Production'
        ? '<div class="env-banner env-production">\u26A0\uFE0F PRODUCTION — LIVE FUNDS</div>'
        : env === 'Staging'
        ? '<div class="env-banner env-staging">\uD83D\uDFE1 STAGING — TEST DATA ONLY</div>'
        : '<div class="env-banner env-development">\uD83D\uDFE2 DEVELOPMENT</div>';
    const sidebarHtml = `
        <aside class="sidebar">
            ${envHtml}
            <div class="sidebar-logo">pg · payguard admin</div>
            <div class="sidebar-refresh-row">
                <button class="sidebar-link" onclick="refreshView()">
                    ${sidebarIcon('<polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>')} Refresh current view
                </button>
            </div>
            <nav class="sidebar-nav">
                <div class="sidebar-section">MAIN</div>
                ${renderNavGroup(mainNav)}
                <div class="sidebar-section">USERS</div>
                ${renderNavGroup(userNav)}
                <div class="sidebar-section">SETTINGS</div>
                ${renderNavGroup(settingsNav)}
            </nav>
            <div class="sidebar-footer">
                <button class="sidebar-link" onclick="handleLogout()">
                    ${sidebarIcon('<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/>')} Sign Out
                </button>
            </div>
        </aside>
        <main class="main" id="mainContent"></main>`;

    document.getElementById('app').innerHTML = sidebarHtml;

    // Restore sidebar scroll position after re-render
    requestAnimationFrame(() => {
        const newSidebar = document.querySelector('.sidebar-nav');
        if (newSidebar) newSidebar.scrollTop = savedScrollTop;
    });
}

function switchView(view) {
    state.view = view;
    state.page = 1;
    state.search = '';
    state.source = '';
    state.statusFilter = '';
    state.status = '';
    // Clear any auto-refresh timers when switching views
    clearAutoRefresh();
    renderSidebar();
    switch (view) {
        case 'dashboard': loadDashboard(); break;
        case 'appusers': loadAppUsers(); break;
        case 'sessions': loadSessions(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'paymentops': loadPaymentOps(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
        case 'teams': loadTeams(); break;
        case 'breakglass': loadBreakGlass(); break;
        case 'errorevents': loadErrorEvents(); break;
    }
}

async function handleLogout() {
    state.token = null;
    sessionStorage.removeItem('pg_admin_token');
    renderLogin();
    toast('Logged out', 'info');
}

// ── Helpers ────────────────────────────────────────────
function escapeHtml(str) {
    if (!str) return '';
    return String(str).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

function renderPagination() {
    const totalPages = Math.ceil(state.totalCount / state.pageSize) || 1;
    return `
        <div class="pagination">
            <button onclick="prevPage()" ${state.page <= 1 ? 'disabled' : ''}>Previous</button>
            <span class="page-info">Page ${state.page} of ${totalPages} (${state.totalCount} total)</span>
            <button onclick="nextPage()" ${state.page >= totalPages ? 'disabled' : ''}>Next</button>
        </div>`;
}

function prevPage() { if (state.page > 1) { state.page--; refreshView(); } }
function nextPage() { state.page++; refreshView(); }
function doSearch() {
    state.search = document.getElementById('searchInput')?.value || '';
    state.page = 1;
    refreshView();
}

function applyStatusFilter() {
    state.statusFilter = document.getElementById('statusFilterInput')?.value || '';
    state.page = 1;
    refreshView();
}

function setStatusFilter(status) {
    state.statusFilter = status;
    state.page = 1;
    refreshView();  // view-agnostic: works for both transactions and sessions
}

// Opens the Error Events view pre-filtered by source/status/date range (dashboard drill-down).
// Mirrors switchView('errorevents') but carries the filters into the load.
// from/to are optional 'YYYY-MM-DD' strings (chart-segment drill-down passes the clicked day).
function openErrorEvents(source, status, from, to) {
    state.view = 'errorevents';
    state.page = 1;
    state.search = '';
    state.source = source || '';
    state.status = status || '';
    state.errorFromDate = from || '';
    state.errorToDate = to || '';
    state.statusFilter = '';
    clearAutoRefresh();
    renderSidebar();
    loadErrorEvents();
}

// Opens the Audit Logs view pre-filtered by search key (deep-link target for the
// "View audit log" toast action — design-system §4.21/§5.4). The key MUST match
// the audit record's EntityId (user GUID, dispute GUID, lockdown.{aspect}, …).
function openAudit(searchKey) {
    state.view = 'audit';
    state.page = 1;
    state.auditSearch = searchKey || '';
    state.auditActorType = '';
    state.auditEntityType = '';
    state.auditFromDate = '';
    state.auditToDate = '';
    clearAutoRefresh();
    renderSidebar();
    loadAuditLogs();
}

// Convenience: audit deep-link action object for toast() — pass as its 3rd arg.
function auditToastAction(searchKey) {
    return { label: 'View audit log', onClick: () => openAudit(searchKey) };
}

function refreshView() {
    switch (state.view) {
        case 'dashboard': loadDashboard(); break;
        case 'appusers': loadAppUsers(); break;
        case 'sessions': loadSessions(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'paymentops': loadPaymentOps(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'rules': loadRules(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
        case 'teams': loadTeams(); break;
        case 'breakglass': loadBreakGlass(); break;
        case 'errorevents': loadErrorEvents(); break;
    }
}

// ── Adapters ──────────────────────────────────────────
const ADAPTER_API = '/api/v1/adapter';

// Maps display titles to URL-safe segments for the adapter API routes
function adapterSegment(title) {
    var map = {
        'payment': 'payment',
        'payment gateway': 'payment',
        'payments': 'payment',
        'identity (kyc)': 'identity',
        'identity': 'identity',
        'kyc': 'identity',
        'ivr (telephony)': 'ivr',
        'ivr': 'ivr',
        'telephony': 'ivr',
        'sms': 'sms',
        'email': 'email',
        'voiceotp': 'voiceotp',
        'storage': 'storage'
    };
    return map[title.toLowerCase().trim()] || title.toLowerCase().replace(/[^a-z0-9]/g, '');
}
const TITLE_TO_SEGMENT = {}; // Deprecated — use adapterSegment(title) instead

async function loadAdapters() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const status = await apiRequest('GET', `${ADAPTER_API}/status`);
    if (!status) { main.innerHTML = '<p>Failed to load adapter status</p>'; return; }

    function renderProviderGroup(title, group) {
        if (!group || !group.providers || group.providers.length === 0) {
            return `<div class="section-header" style="margin-top:20px"><h3>${title}</h3></div><p class="text-muted">No providers configured</p>`;
        }
        const seg = adapterSegment(title) || title.toLowerCase();
        const providerNames = group.providers.map(p => escapeHtml(p.name)).join(',');
        const options = group.providers.map(p =>
            `<option value="${escapeHtml(p.name)}" ${p.name === group.activeProvider ? 'selected' : ''}>${escapeHtml(p.name)}</option>`
        ).join('');
        const routingOptions = ['SingleActive', 'ManualFailover', 'AutomaticFailover', 'UserChoice']
            .map(m => `<option value="${m}" ${m === group.routingMode ? 'selected' : ''}>${m}</option>`)
            .join('');

        const rows = group.providers.map(p => `
            <tr>
                <td><span class="badge badge-${p.healthy ? 'green' : 'red'}">${escapeHtml(p.name)}</span></td>
                <td><span class="badge badge-${p.enabled ? 'green' : 'gray'}">${p.enabled ? 'Yes' : 'No'}</span></td>
                <td>
                    <span id="priority-${seg}-${escapeHtml(p.name)}">${p.priority}</span>
                    <button class="btn btn-xs btn-outline" style="margin-left:4px;padding:2px 6px;font-size:11px" title="Edit priority" aria-label="Edit priority" onclick="editAdapterPriority('${seg}', '${escapeHtml(p.name)}')">
                        <svg viewBox="0 0 24 24" style="width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round;vertical-align:middle"><path d="M17 3a2.828 2.828 0 1 1 4 4L7.5 20.5 2 22l1.5-5.5L17 3z"/></svg>
                    </button>
                </td>
                <td><span class="badge badge-${p.healthy ? 'green' : 'red'}">${p.healthy ? 'Healthy' : 'Unhealthy'}</span></td>
                <td>
                    <button class="btn btn-sm btn-${p.enabled ? 'danger' : 'primary'}" onclick="toggleAdapter('${seg}', '${escapeHtml(p.name)}', ${!p.enabled})">
                        ${p.enabled ? 'Disable' : 'Enable'}
                    </button>
                </td>
            </tr>`).join('');

        return `
            <div class="card" style="margin-bottom:20px;padding:20px">
                <div class="section-header"><h3>${title}</h3></div>
                <div style="display:flex;gap:16px;flex-wrap:wrap;margin-bottom:16px">
                    <div style="flex:1;min-width:200px">
                        <label class="form-label-compact">Active Provider</label>
                        <div style="display:flex;gap:8px">
                            <select id="active-provider-${seg}" class="form-select" style="flex:1">
                                ${options}
                            </select>
                            <button class="btn btn-sm btn-primary" onclick="setActiveAdapterProvider('${seg}')">Apply</button>
                        </div>
                    </div>
                    <div style="flex:1;min-width:200px">
                        <label class="form-label-compact">Routing Mode</label>
                        <div style="display:flex;gap:8px">
                            <select id="routing-mode-${seg}" class="form-select" style="flex:1">
                                ${routingOptions}
                            </select>
                            <button class="btn btn-sm btn-primary" onclick="setAdapterRoutingMode('${seg}')">Apply</button>
                        </div>
                    </div>
                </div>
                <div class="table-container">
                    <table>
                        <thead><tr><th>Provider</th><th>Enabled</th><th>Priority</th><th>Health</th><th>Actions</th></tr></thead>
                        <tbody>${rows}</tbody>
                    </table>
                </div>
            </div>`;
    }

    main.innerHTML = `
        <div class="section-header"><h2>Adapter Providers</h2>
            <p class="section-subtitle">Manage runtime-switchable external service providers. Changes take effect within 30 seconds.</p>
        </div>
        ${renderProviderGroup('Payment', status.payment)}
        ${renderProviderGroup('Identity (KYC)', status.identity)}
        ${renderProviderGroup('IVR (Telephony)', status.ivr)}
        ${renderProviderGroup('Email', status.email)}`;
}

async function toggleAdapter(type, providerName, enable) {
    const action = enable ? 'enable' : 'disable';
    if (!confirm(`${action.charAt(0).toUpperCase() + action.slice(1)} ${providerName}?`)) return;
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/${providerName}/toggle`, { enabled: enable });
    if (res) {
        toast(`Provider ${providerName} ${action}d`, 'success');
        loadAdapters();
    }
}

async function setActiveAdapterProvider(type) {
    const select = document.getElementById(`active-provider-${type}`);
    if (!select) return;
    const providerName = select.value;
    if (!providerName) return;
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/active-provider`, { providerName });
    if (res) {
        toast(`Active ${type} provider set to ${providerName}`, 'success');
        loadAdapters();
    }
}

async function setAdapterRoutingMode(type) {
    const select = document.getElementById(`routing-mode-${type}`);
    if (!select) return;
    const mode = select.value;
    if (!mode) return;
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/routing-mode`, { mode });
    if (res) {
        toast(`${type} routing mode set to ${mode}`, 'success');
        loadAdapters();
    }
}

async function editAdapterPriority(type, providerName) {
    const current = document.getElementById(`priority-${type}-${providerName}`)?.textContent || '99';
    const newPriority = prompt(`Enter new priority for ${providerName} (current: ${current}, lower = higher priority):`, current);
    if (!newPriority || newPriority === current) return;
    const priority = parseInt(newPriority, 10);
    if (isNaN(priority) || priority < 0 || priority > 999) {
        toast('Priority must be a number between 0 and 999', 'error');
        return;
    }
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/${encodeURIComponent(providerName)}/priority`, { priority });
    if (res) {
        toast(`Priority for ${providerName} set to ${priority}`, 'success');
        loadAdapters();
    }
}

// ── Trend Chart ─────────────────────────────────────────
let trendChartInstance = null;
let trendChartInitialized = false;
let usersChartInstance = null;
let errorTrendChartInstance = null;
let dashboardErrorTrendChartInstance = null;
let errorSparklineInstance = null;

async function loadTrendChart(days, btn) {
    // Update active tab styling
    document.querySelectorAll('.chart-tab[data-days]').forEach(t => t.classList.remove('active'));
    if (btn) btn.classList.add('active');

    const data = await apiGet(`/dashboard/trends?days=${days}`);
    if (!data || data.length === 0) return;

    const labels = data.map(d => d.date ? new Date(d.date).toLocaleDateString('en-GB', {day:'numeric', month:'short'}) : '');
    const values = data.map(d => d.count || d.volume || 0);

    const canvas = document.getElementById('trendChart');
    if (!canvas) return;

    if (trendChartInstance) trendChartInstance.destroy();

    const ctx = canvas.getContext('2d');
    trendChartInstance = new Chart(ctx, {
        type: 'line',
        data: {
            labels,
            datasets: [{
                label: 'Transactions',
                data: values,
                borderColor: '#F5A623',
                backgroundColor: 'rgba(245, 166, 35, 0.08)',
                fill: true,
                tension: 0.3,
                pointRadius: 3,
                pointHoverRadius: 5,
                borderWidth: 2,
            }]
        },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            plugins: { legend: { display: false } },
            scales: {
                x: {
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                },
                y: {
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                }
            }
        }
    });
}

// ── Escrow Rules ───────────────────────────────────────
const RULES_STATUS_MAP = {
    0: 'Created', 1: 'AwaitingFunding', 2: 'Funded', 3: 'InProgress',
    4: 'Delivered', 5: 'Disputed', 6: 'UnderReview', 7: 'Released',
    8: 'Refunded', 9: 'Cancelled', 10: 'PayoutInitiated',
    11: 'PayoutSettled', 12: 'PayoutFailed'
};

async function loadRules() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const rules = await apiRequest('GET', '/api/v1/RulesAdmin');
    if (!rules) { main.innerHTML = '<p>Failed to load escrow rules</p>'; return; }

    if (rules.length === 0) {
        main.innerHTML = `
            <div class="section-header"><h2>Escrow State Transition Rules</h2>
            <p class="section-subtitle">No configurable rules defined. The F# engine default transitions apply.</p></div>`;
        return;
    }

    const rows = rules.map(r => `
        <tr>
            <td>${escapeHtml(r.label)}</td>
            <td><span class="badge badge-blue">${RULES_STATUS_MAP[r.fromStatusCode] || r.fromStatusCode}</span></td>
            <td><code>${escapeHtml(r.transitionName)}</code></td>
            <td><span class="badge badge-blue">${RULES_STATUS_MAP[r.toStatusCode] || r.toStatusCode}</span></td>
            <td>
                <label class="switch">
                    <input type="checkbox" ${r.isEnabled ? 'checked' : ''} onchange="toggleRule('${r.id}', this.checked)">
                    <span class="slider"></span>
                </label>
            </td>
            <td>${r.isOverride ? '<span class="badge badge-yellow">Override</span>' : '<span class="badge badge-gray">Default</span>'}</td>
            <td>${escapeHtml(r.notes || '-')}</td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Escrow State Transition Rules</h2>
            <p class="section-subtitle">
                Override rules allow specific state transitions that the F# engine would otherwise reject.
                Toggle a rule on to bypass the hardcoded flow for that specific path.
            </p>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>Rule</th><th>From State</th><th>Transition</th><th>To State</th><th>Enabled</th><th>Type</th><th>Notes</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

async function toggleRule(id, enabled) {        const res = await apiPut(`/RulesAdmin/${id}/toggle`, { enabled });
    if (res) {
        toast(`Rule ${enabled ? 'enabled' : 'disabled'}`, 'success');
    } else {
        loadRules(); // Reload to reset the toggle if the API call failed
    }
}

// ── Dashboard ─────────────────────────────────────────
// Humanizes hours for the time-to-fix widget: <1h → minutes, <48h → hours, else days.
function formatTimeToFix(hours) {
    if (hours == null || !isFinite(hours)) return '\u2014';
    if (hours < 1) return Math.max(1, Math.round(hours * 60)) + 'm';
    if (hours < 48) return (Math.round(hours * 10) / 10) + 'h';
    return (Math.round(hours / 24 * 10) / 10) + 'd';
}

// Time-to-fix per triage priority group (P1–P11). Click a row to open error events.
function renderTimeToFixWidget(groups) {
    const rows = groups.map(g => {
        const avg = g.avgTimeToFixHours;
        const cls = avg == null ? '' : (avg < 24 ? 'green' : avg < 168 ? 'yellow' : 'red');
        return `<tr style="cursor:pointer" onclick="openErrorEvents('','Open')" title="Open error events">
                <td><strong>${g.group}</strong></td>
                <td><span class="stat-value ${cls}" style="font-size:16px">${formatTimeToFix(avg)}</span></td>
                <td>${g.fixedCount}</td>
                <td>${g.openCount > 0 ? `<span class="stat-value red" style="font-size:16px">${g.openCount}</span>` : '0'}</td>
            </tr>`;
    }).join('');
    return `
        <div class="section-header" style="margin-top:8px"><h2>Time to Fix by Priority Group</h2></div>
        <div class="table-container">
            <table>
                <thead><tr><th>Group</th><th>Avg Time to Fix</th><th>Fixed</th><th>Open</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        <div class="stat-sub" style="margin-top:8px">Average of (FixedAt \u2212 CreatedAt) over resolved events · groups per docs/operations/ERROR_EVENTS_TRIAGE.md · &lt;24h green, &lt;7d yellow, else red · click a row for open events</div>`;
}

async function loadDashboard() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const [metrics, sla, errorTrends, timeToFix] = await Promise.all([
        apiGet('/dashboard'),
        apiGet('/dashboard/sla'),
        apiGet('/error-events/trends?days=30'),
        apiGet('/error-events/time-to-fix'),
    ]);

    if (!metrics) { main.innerHTML = '<p>Failed to load dashboard</p>'; return; }

    function statIcon(svgBody, colorClass) {
        return `<div class="stat-icon ${colorClass}"><svg viewBox="0 0 24 24">${svgBody}</svg></div>`;
    }

    main.innerHTML = `
        <div class="section-header"><h2>Dashboard Overview</h2></div>
        <div class="stats-grid">
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="switchView('appusers')">${statIcon('<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/>', 'blue')}<span class="stat-label">Total Users</span></div>
                <div class="stat-value blue" style="cursor:pointer" onclick="switchView('appusers')">${metrics.totalUsers}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="switchView('appusers')">${metrics.activeUsers} active</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="switchView('appusers')">${statIcon('<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>', 'green')}<span class="stat-label">Active Users</span></div>
                <div class="stat-value green" style="cursor:pointer" onclick="switchView('appusers')">${metrics.activeUsers}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="switchView('appusers')">Active in last 30 days</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="switchView('transactions')">${statIcon('<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/>', 'purple')}<span class="stat-label">Transactions</span></div>
                <div class="stat-value" style="cursor:pointer" onclick="switchView('transactions')">${metrics.totalTransactions}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="switchView('transactions')">${metrics.completedTransactions} completed</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="m16 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="m2 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="M7 21h10"/><path d="M12 3v18"/><path d="M3 7h2c2 0 5-1 7-2 2 1 5 2 7 2h2"/>', 'red')}<span class="stat-label">Active Disputes</span></div>
                <div class="stat-value red">${metrics.activeDisputes}</div>
                <div class="stat-sub">Open & under review</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="openErrorEvents('', 'Open')" title="View open error events">${statIcon('<path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>', 'red')}<span class="stat-label">Unresolved Errors</span></div>
                <div class="stat-value red" style="cursor:pointer" onclick="openErrorEvents('', 'Open')" title="View open error events">${errorTrends ? (errorTrends.unresolvedCount ?? 0) : '\u2014'}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="openErrorEvents('', 'Open')" title="View open error events">${errorTrends ? 'of ' + (errorTrends.totalErrors ?? 0) + ' events · last 30d' : 'No trend data'}</div>
                ${typeof Chart !== 'undefined' && errorTrends && errorTrends.dailyTrends && errorTrends.dailyTrends.length > 1
                    ? '<div class="sparkline-wrap" title="Daily error events over the last 14 days"><canvas id="errorSparkline"></canvas></div>'
                    : ''}
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="switchView('kyc')">${statIcon('<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>', 'yellow')}<span class="stat-label">Pending KYC</span></div>
                <div class="stat-value yellow" style="cursor:pointer" onclick="switchView('kyc')">${metrics.pendingKycReviews}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="switchView('kyc')">Awaiting review</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<line x1="12" y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6"/>', 'green')}<span class="stat-label">Escrow Volume</span></div>
                <div class="stat-value green">₦${Number(metrics.totalEscrowVolume).toLocaleString()}</div>
                <div class="stat-sub">Funded & held in escrow</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<circle cx="12" cy="12" r="10"/><path d="M12 6v6l4 2"/>', 'yellow')}<span class="stat-label">Pending Escrow</span></div>
                <div class="stat-value yellow">₦${Number(metrics.pendingEscrowVolume || 0).toLocaleString()}</div>
                <div class="stat-sub">Created, awaiting funding</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>', 'purple')}<span class="stat-label">Platform Fees (2%)</span></div>
                <div class="stat-value">₦${Number(metrics.platformRevenue).toLocaleString()}</div>
                <div class="stat-sub">Total fees collected</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="switchView('payments')">${statIcon('<path d="M4 7V5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v2"/><path d="M2 7h20v6H2z"/><path d="M4 13v4a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4"/>', 'green')}<span class="stat-label">Successful Payments</span></div>
                <div class="stat-value green" style="cursor:pointer" onclick="switchView('payments')">${metrics.successfulPayments} / ${metrics.totalPayments}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="switchView('payments')">Payment success rate</div>
            </div>
            ${metrics.averageSettlementVelocityHours !== undefined && metrics.averageSettlementVelocityHours !== null ? `
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>', metrics.averageSettlementVelocityHours < 24 ? 'green' : metrics.averageSettlementVelocityHours < 72 ? 'yellow' : 'red')}<span class="stat-label">Avg Lifecycle</span></div>
                <div class="stat-value ${metrics.averageSettlementVelocityHours < 24 ? 'green' : metrics.averageSettlementVelocityHours < 72 ? 'yellow' : 'red'}">${Number(metrics.averageSettlementVelocityHours).toFixed(1)}h</div>
                <div class="stat-sub">Creation to settlement</div>
            </div>` : ''}
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="switchView('sessions');setStatusFilter('Active')">${statIcon('<rect width="18" height="11" x="3" y="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>', 'blue')}<span class="stat-label">Active Sessions</span></div>
                <div class="stat-value blue" style="cursor:pointer" onclick="switchView('sessions');setStatusFilter('Active')">${metrics.activeSessions ?? 0}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="switchView('sessions');setStatusFilter('Active')">Live sessions passing the session check</div>
            </div>
            ${metrics.pendingPayouts !== undefined && metrics.pendingPayouts > 0 ? `
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header" style="cursor:pointer" onclick="switchView('transactions');setStatusFilter('PayoutInitiated')">${statIcon('<circle cx="12" cy="12" r="10"/><path d="M12 6v6l4 2"/>', 'yellow')}<span class="stat-label">Pending Payouts</span></div>
                <div class="stat-value yellow" style="cursor:pointer" onclick="switchView('transactions');setStatusFilter('PayoutInitiated')">${metrics.pendingPayouts}</div>
                <div class="stat-sub" style="cursor:pointer" onclick="switchView('transactions');setStatusFilter('PayoutInitiated')">₦${Number(metrics.pendingPayoutVolume || 0).toLocaleString()} in flight</div>
            </div>` : ''}
            ${metrics.totalTelephonyCalls !== undefined && metrics.totalTelephonyCalls > 0 ? `
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z"/>', 'purple')}<span class="stat-label">IVR Call Costs</span></div>
                <div class="stat-value">₦${Number(metrics.totalTelephonyCost).toLocaleString(undefined, {minimumFractionDigits:2, maximumFractionDigits:2})}</div>
                <div class="stat-sub">${metrics.totalTelephonyCalls} calls · ₦${Number(metrics.averageCostPerCall).toFixed(2)} avg</div>
            </div>` : ''}
        </div>
        ${sla ? `
        ${typeof Chart !== 'undefined' ? `
        <div class="chart-row" style="display:grid;grid-template-columns:1fr 1fr;gap:16px;margin-top:16px">
            <div class="chart-container">
                <div class="chart-header">
                    <h3>Transaction Trends</h3>
                    <div class="chart-tabs">
                        <button class="chart-tab active" data-days="7" onclick="loadTrendChart(7, this)">7d</button>
                        <button class="chart-tab" data-days="30" onclick="loadTrendChart(30, this)">30d</button>
                        <button class="chart-tab" data-days="90" onclick="loadTrendChart(90, this)">90d</button>
                    </div>
                </div>
                <div class="chart-canvas-wrapper">
                    <canvas id="trendChart"></canvas>
                </div>
                <div class="stat-sub" style="margin-top:8px;text-align:center">Transaction volume over time</div>
            </div>
            <div class="chart-container">
                <div class="chart-header">
                    <h3>New Users</h3>
                    <div class="chart-tabs">
                        <button class="chart-tab active" data-udays="7" onclick="loadUsersChart(7, this)">7d</button>
                        <button class="chart-tab" data-udays="30" onclick="loadUsersChart(30, this)">30d</button>
                        <button class="chart-tab" data-udays="90" onclick="loadUsersChart(90, this)">90d</button>
                    </div>
                </div>
                <div class="chart-canvas-wrapper">
                    <canvas id="usersChart"></canvas>
                </div>
                <div class="stat-sub" style="margin-top:8px;text-align:center">New user signups over time</div>
            </div>
            <div class="chart-container" style="grid-column:1 / -1">
                <div class="chart-header">
                    <h3>Error Trends by Source</h3>
                    <div class="chart-tabs">
                        <button class="chart-tab active" data-dedays="7" onclick="loadDashboardErrorTrendChart(7, this)">7d</button>
                        <button class="chart-tab" data-dedays="30" onclick="loadDashboardErrorTrendChart(30, this)">30d</button>
                        <button class="chart-tab" data-dedays="90" onclick="loadDashboardErrorTrendChart(90, this)">90d</button>
                    </div>
                </div>
                <div class="chart-canvas-wrapper">
                    <canvas id="dashboardErrorTrendChart"></canvas>
                </div>
                <div class="stat-sub" style="margin-top:8px;text-align:center">Error events per day, stacked by source (Mobile / Web / Admin / Other)</div>
            </div>
        </div>` : ''}
        ${timeToFix && Array.isArray(timeToFix.groups) && timeToFix.groups.length ? renderTimeToFixWidget(timeToFix.groups) : ''}
        <div class="section-header" style="margin-top:8px"><h2>SLA Status</h2></div>
        <div class="stats-grid">
            <div class="stat-card">
                <div class="stat-label">KYC Compliance</div>                            <div class="stat-value ${(sla.kyConfig?.complianceRate ?? 0) >= 90 ? 'green' : 'yellow'}">${sla.kyConfig?.complianceRate ?? 0}%</div>
                                <div class="stat-sub">Pending: ${sla.kycPendingCount ?? 0} | Breached: ${sla.kycBreachedCount ?? 0}</div>
                            </div>
                            <div class="stat-card">
                                <div class="stat-label">Dispute Compliance</div>
                                <div class="stat-value ${(sla.disputeConfig?.complianceRate ?? 0) >= 90 ? 'green' : 'yellow'}">${sla.disputeConfig?.complianceRate ?? 0}%</div>
                                <div class="stat-sub">Open: ${sla.disputeOpenCount ?? 0} | Breached: ${sla.disputeBreachedCount ?? 0}</div>
            </div>
        </div>` : ''}
        <div id="degradedDepsSection" style="display:none"></div>
        <div class="section-header" style="margin-top:16px"><h2>Quick Actions</h2></div>
        <div class="stats-grid">
            ${state.user?.roles?.includes('SuperAdmin') || state.user?.roles?.includes('Viewer') ? `
            <div class="stat-card" style="cursor:pointer" onclick="switchView('config')">
                <div class="stat-icon" style="font-size:20px">⚙️</div>
                <div class="stat-label">System Configuration</div>
                <div class="stat-sub">View and manage all system configuration values</div>
            </div>` : ''}
            ${state.user?.roles?.includes('SuperAdmin') ? `
            <div class="stat-card" style="cursor:pointer" onclick="switchView('approvals')">
                <div class="stat-icon" style="font-size:20px">✅</div>
                <div class="stat-label">Pending Approvals</div>
                <div class="stat-sub">Review and approve Maker-Checker requests</div>
            </div>` : ''}
            <div class="stat-card" style="cursor:pointer" onclick="switchView('kyb')">
                <div class="stat-icon" style="font-size:20px"><svg width="20" height="20" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2"><polyline points="23 6 13.5 15.5 8.5 10.5 1 18"/><polyline points="17 6 23 6 23 12"/></svg></div>
                <div class="stat-label">KYB Threshold Sellers</div>
                <div class="stat-sub">Sellers exceeding ₦20M monthly volume without KYB</div>
            </div>
        </div>`;

        // Load degraded dependencies
        loadDegradedDependencies();

        // Draw the unresolved-errors sparkline (daily error volume, last 30 days)
        if (typeof Chart !== 'undefined' && errorTrends && errorTrends.dailyTrends && errorTrends.dailyTrends.length > 1) {
            drawErrorSparkline(errorTrends.dailyTrends);
        }

        // Auto-load trend chart on first dashboard load
        if (typeof Chart !== 'undefined' && !trendChartInitialized) {
            trendChartInitialized = true;
            setTimeout(() => {
                const firstTab = document.querySelector('.chart-tab[data-days="7"]');
                if (firstTab) loadTrendChart(7, firstTab);
                const userFirstTab = document.querySelector('.chart-tab[data-udays="7"]');
                if (userFirstTab) loadUsersChart(7, userFirstTab);
                const errorFirstTab = document.querySelector('.chart-tab[data-dedays="7"]');
                if (errorFirstTab) loadDashboardErrorTrendChart(7, errorFirstTab);
            }, 200);
        }

        // Auto-refresh dashboard every 30 seconds
        clearAutoRefresh();
        dashboardRefreshInterval = setInterval(() => {
            // Refresh trends silently (don't re-render entire dashboard)
            const activeDays = document.querySelector('.chart-tab.active[data-days]');
            if (activeDays) loadTrendChart(parseInt(activeDays.dataset.days), activeDays);
            const activeUserDays = document.querySelector('.chart-tab.active[data-udays]');
            if (activeUserDays) loadUsersChart(parseInt(activeUserDays.dataset.udays), activeUserDays);
            const activeErrDays = document.querySelector('.chart-tab.active[data-dedays]');
            if (activeErrDays) loadDashboardErrorTrendChart(parseInt(activeErrDays.dataset.dedays), activeErrDays);
        }, 30000);
}

// ── Degraded Dependencies ────────────────────────────
async function loadDegradedDependencies() {
    const section = document.getElementById('degradedDepsSection');
    if (!section) return;
    const deps = await apiGet('/dashboard/degraded-dependencies');
    if (!deps || !deps.hasDegradedDependencies) {
        section.style.display = 'none';
        section.innerHTML = '';
        return;
    }
    var cards = deps.dependencies.filter(function(d) { return !d.isHealthy; }).map(function(d) {
        var lastGood = d.lastKnownGoodAt ? new Date(d.lastKnownGoodAt).toLocaleString() : 'Unknown';
        return '<div class="stat-card" style="border-color:var(--danger);border-width:2px">' +
            '<div class="stat-label" style="color:var(--danger-text)">\u26A0\uFE0F ' + escapeHtml(d.name) + '</div>' +
            '<div class="stat-value red" style="font-size:16px">' + escapeHtml(d.category) + '</div>' +
            '<div class="stat-sub" style="margin-top:4px">' +
            (d.isFallbackActive ? '<span style="color:var(--warning)">Fallback active</span> &middot; ' : '') +
            'Last known good: ' + lastGood +
            (d.errorMessage ? '<br><span style="color:var(--danger-text);font-size:11px">' + escapeHtml(d.errorMessage) + '</span>' : '') +
            '</div>' +
            '</div>';
    }).join('');
    if (cards) {
        section.innerHTML = '<div class="section-header" style="margin-top:8px"><h2 style="color:var(--danger-text)">\u26A0\uFE0F Degraded Dependencies</h2></div>' +
            '<div class="stats-grid">' + cards + '</div>';
        section.style.display = 'block';
    } else {
        section.style.display = 'none';
    }
}

// ── Users ─────────────────────────────────────────────
async function loadAppUsers() {
    const main = document.getElementById('mainContent');
    const searchParam = state.search ? `&search=${encodeURIComponent(state.search)}` : '';
    main.innerHTML = `
        <div class="section-header"><h2>App Users</h2></div>
        <div class="search-bar">
            <input type="text" id="searchInput" placeholder="Search by email, name, phone..." value="${escapeHtml(state.search)}" onkeydown="if(event.key==='Enter')doSearch()">
            <button class="btn btn-primary btn-sm" onclick="doSearch()">Search</button>
        </div>
        <div class="loading"><div class="spinner"></div></div>`;

    const res = await apiGet(`/users?role=app&page=${state.page}&pageSize=${state.pageSize}${searchParam}`);
    const table = document.getElementById('userTable') || main.querySelector('.loading');
    if (!res) { main.innerHTML = '<p>Failed to load users</p>'; return; }

    state.totalCount = res.totalCount || 0;
    const items = res.items || [];
    const rows = items.map(u => `
        <tr>
            <td>${escapeHtml(u.firstName)} ${escapeHtml(u.lastName)}</td>
            <td>${escapeHtml(u.email)}</td>
            <td>${escapeHtml(u.phoneNumber || '-')}</td>
            <td><span class="badge badge-${u.kycStatus === 'Verified' ? 'green' : u.kycStatus === 'Pending' ? 'yellow' : 'gray'}">${u.kycStatus}</span></td>
            <td>${u.trustScore}</td>
            <td>${u.isDisabled ? '<span class="badge badge-red">Disabled</span>' : '<span class="badge badge-green">Active</span>'}</td>
            <td>
                <div class="user-actions">
                    <button class="action-btn" title="View user details" aria-label="View user details" onclick="showUserDetail('${u.id}')">
                        <svg viewBox="0 0 24 24"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/></svg><span>View</span>
                    </button>
                    ${u.isDisabled
                        ? `<button class="action-btn action-btn-ok" title="Enable user" aria-label="Enable user" onclick="enableUser('${u.id}')">
                            <svg viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"/></svg><span>Enable</span>
                        </button>`
                        : `<button class="action-btn action-btn-danger" title="Disable user" aria-label="Disable user" onclick="disableUser('${u.id}')">
                            <svg viewBox="0 0 24 24"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg><span>Disable</span>
                        </button>`}
                </div>
            </td>
        </tr>`).join('');

    const tableHtml = `
        <div class="table-container">
            <table>
                <thead><tr><th>Name</th><th>Email</th><th>Phone</th><th>KYC</th><th>Trust</th><th>Status</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`;

    table.outerHTML = tableHtml;
}

async function showUserDetail(id) {
    const user = await apiGet('/users/' + id);
    if (!user) return;
    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    var currentRoles = (user.roles || []).join(', ');
    var initials = (escapeHtml((user.firstName || '')[0] || '') + escapeHtml((user.lastName || '')[0] || '')).toUpperCase();
    var trustColor = user.trustScore ?? null;
    var trustRingColor = trustColor == null ? 'var(--danger)' : trustColor >= 70 ? 'var(--success)' : trustColor >= 40 ? 'var(--warning)' : 'var(--danger)';
    var roleChips = (user.roles || []).map(function(r){ return '<span class="user-badge role">' + escapeHtml(r) + '</span>'; }).join('');
    var statusClass = user.isDisabled ? 'disabled' : 'active';
    var trustRingOffset = trustColor == null ? 0 : 0;
    var statusLabel = user.isDisabled ? 'Disabled' : 'Active';
    function trustRingLabel(v){ if (v == null) return ''; if (v >= 70) return 'Strong'; if (v >= 40) return 'Moderate'; return 'Low'; }
    modal.innerHTML =
        '<div class="modal user-detail-modal">' +
        '<div class="user-detail-hero">' +
        '<div class="user-detail-breadcrumb"><a href="#users">Users</a><span class="sep">/</span><span style="color:var(--text-muted)">' + escapeHtml(user.firstName) + ' ' + escapeHtml(user.lastName) + '</span></div>' +
        '<div class="user-avatar">' + initials + '</div>' +
        '<div class="user-detail-identity">' +
        '<h2 class="user-full-name">' + escapeHtml(user.firstName) + ' ' + escapeHtml(user.lastName) + '</h2>' +
        '<div class="user-meta-row">' +
        '<span class="text-muted">' + escapeHtml(user.email) + '</span>' +
        (user.phoneNumber ? '<span class="text-dim"> · ' + escapeHtml(user.phoneNumber) + '</span>' : '') +
        '</div>' +
        '<div class="user-badges-row">' +
        '<span class="user-badge status ' + statusClass + '">' + statusLabel + '</span>' +
        (roleChips ? '<span class="user-badge role">' + escapeHtml(currentRoles) + '</span>' : '') +
        '</div>' +
        '</div>' +
        '</div>' +
        '<div class="user-detail-grid">' +
        '<div class="user-detail-side">' +
        '<div class="user-trust-block">' +
        '<div class="detail-block-title">Trust Score</div>' +
        '<div class="user-trust-ring" style="--trust: ' + (trustColor ?? 0) + '; --trust-color: ' + trustRingColor + '">' +
        '<svg viewBox="0 0 100 100"><circle cx="50" cy="50" r="42" fill="none" stroke="rgba(255,255,255,0.06)" stroke-width="10"/><circle class="user-trust-ring-fill" cx="50" cy="50" r="42" fill="none" stroke="var(--trust-color)" stroke-width="10" stroke-linecap="round" stroke-dasharray="263.89" stroke-dashoffset="' + (trustColor == null ? 263.89 : (263.89 * (1 - (trustColor / 100)))) + '" /></svg>' +
        '<div class="user-trust-ring-score">' + (trustColor == null ? '—' : trustColor) + '</div>' +
        '</div>' +
        '<div class="user-trust-meta">' +
        '<span class="trust-label">Base Score</span>' +
        (trustColor == null ? '<span class="text-dim">Not assessed</span>' : '<span style="color:' + trustRingColor + ';font-weight:600">' + trustRingLabel(trustColor) + '</span>') +
        '</div>' +
        '</div>' +
        '<div class="detail-block">' +
        '<div class="detail-block-title">Account Details</div>' +
        '<div class="detail-sidebar">' +
        '<div class="detail-item">' +
        '<label class="detail-label">User ID</label>' +
        '<span class="detail-value"><code style="font-size:11px;word-break:break-all">' + user.id + '</code></span>' +
        '</div>' +
        '<div class="detail-item">' +
        '<label class="detail-label">Registered</label>' +
        '<span class="detail-value">' + (user.createdAt ? new Date(user.createdAt).toLocaleDateString() : '-') + '</span>' +
        '</div>' +
        '<div class="detail-item">' +
        '<label class="detail-label">Last Login</label>' +
        '<span class="detail-value">' + (user.lastLoginAt ? new Date(user.lastLoginAt).toLocaleString() : 'Never') + '</span>' +
        '</div>' +
        '<div class="detail-item">' +
        '<label class="detail-label">Phone</label>' +
        '<span class="detail-value">' + (user.phoneNumber ? escapeHtml(user.phoneNumber) : '<span class="text-dim">Not set</span>') + '</span>' +
        '</div>' +
        '</div>' +
        '<div class="detail-block" style="margin-top:16px">' +
        '<div class="detail-block-title">KYC Status</div>' +
        '<div class="kyc-status-block">' +
        '<span class="usr-badge badge-' + (user.kycStatus === 'Verified' ? 'green' : user.kycStatus === 'Pending' ? 'yellow' : user.kycStatus === 'Rejected' ? 'red' : 'gray') + '">' + escapeHtml(user.kycStatus) + '</span>' +
        '<span class="usr-desc">' + escapeHtml(user.kycStatusDescription || KYCDescription(user.kycStatus)) + '</span>' +
        '</div>' +
        '</div>' +
        '</div>' +
        '<div class="user-detail-side user-detail-actions">' +
        '<div class="detail-block">' +
        '<div class="detail-block-title">Account Actions</div>' +
        '<div class="action-list">' +
        '<button class="action-btn action-row" data-action="enable" ' + (user.isDisabled ? '' : 'disabled') + '>' +
        '<svg viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"/></svg><span>Enable</span>' +
        '</button>' +
        '<button class="action-btn action-row" data-action="disable" ' + (user.isDisabled ? 'disabled' : '') + '>' +
        '<svg viewBox="0 0 24 24"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg><span>Disable</span>' +
        '</button>' +
        '<button class="action-btn action-row" data-action="update-trust">' +
        '<svg viewBox="0 0 24 24"><polyline points="23 6 13.5 15.5 8.5 10.5 1 18"/><polyline points="17 6 23 6 23 12"/></svg><span>Update Trust Score</span>' +
        '</button>' +
        '<button class="action-btn action-row" data-action="reset-password">' +
        '<svg viewBox="0 0 24 24"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/></svg><span>Reset Password</span>' +
        '</button>' +
        '<button class="action-btn action-row" data-action="force-rekyc">' +
        '<svg viewBox="0 0 24 24"><path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10"/><path d="M12 8v4"/><path d="M12 16h.01"/></svg><span>Force Re-KYC</span>' +
        '</button>' +
        '<button class="action-btn action-row" data-action="revoke">' +
        '<svg viewBox="0 0 24 24"><path d="M1 4v6h6"/><path d="M3.5 15.5A8.5 8.5 0 1 0 6 8"/></svg><span>Revoke Tokens</span>' +
        '</button>' +
        '<button class="action-btn action-row" data-action="device">' +
        '<svg viewBox="0 0 24 24"><rect x="5" y="2" width="14" height="20" rx="2"/><line x1="12" y1="18" x2="12.01" y2="18"/></svg><span>Clear Device</span>' +
        '</button>' +
        '<button class="action-btn action-row action-btn-danger" data-action="delete">' +
        '<svg viewBox="0 0 24 24"><path d="M3 6h18"/><path d="M19 6v14a2 2 0 0 1-2 2H7a2 2 0 0 1-2-2V6"/><path d="M10 11v6"/><path d="M14 11v6"/></svg><span>Delete User</span>' +
        '</button>' +
        '<button class="action-btn action-row" data-action="export-profile">' +
        '<svg viewBox="0 0 24 24"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg><span>Export Profile JSON</span>' +
        '</button>' +
        '</div>' +
        '<div class="action-subtext">' +
        '<span class="trust-chip">Trust ' + (user.trustScore ?? '—') + ' · KYC ' + escapeHtml(user.kycStatus) + '</span>' +
        '</div>' +
        '</div>' +
        '<div class="user-meta-footer">' +
        '<span>Created</span><span style="font-weight:500">' + (user.createdAt || '—') + '</span>' +
        '<span>Last Modified</span><span style="font-weight:500">' + (user.updatedAt || user.lastLoginAt || '—') + '</span>' +
        '</div>' +
        '</div>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline">Close</button>' +
        '</div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}
async function disableUser(id) {
    if (!confirm('Disable this user?')) return;
    await apiPost(`/users/${id}/disable`, { reason: 'Disabled by admin' });
    toast('User disabled', 'success', auditToastAction(id));
    if (state.view === 'teams') { loadTeams(); } else { loadAppUsers(); }
}

async function enableUser(id) {
    await apiPost(`/users/${id}/enable`);
    toast('User enabled', 'success', auditToastAction(id));
    if (state.view === 'teams') { loadTeams(); } else { loadAppUsers(); }
}

// ── KYC helper ────────────────────────────────────
function KYCDescription(status) {
    switch ((status || '').toString()) {
        case 'Verified': return 'Identity fully verified by KYC components.';
        case 'Pending': return 'KYC components in progress — not yet verified.';
        case 'Rejected': return 'KYC verification rejected by reviewer.';
        case 'Expired': return 'KYC components expired and require renewal.';
        case 'Revoked': return 'KYC verification was revoked.';
        default: return 'No KYC status recorded.';
    }
}

// ── User Sessions ────────────────────────────────────
// Ops view over identity.user_sessions: which role each session was minted for
// (ActiveRole — the role token refresh preserves, so a revoked/demoted session is
// visible here), device/IP context, and lifecycle state. Force-revoking a session
// logs that device out on its next request (JWT middleware session check).
function sessionStatusColor(s) {
    if (s === 'Active') return 'green';
    if (s === 'Revoked') return 'red';
    return 'gray'; // ExpiredIdle / ExpiredAbsolute
}

function sessionStatusLabel(s) {
    if (s === 'ExpiredIdle') return 'Expired (idle)';
    if (s === 'ExpiredAbsolute') return 'Expired (absolute)';
    return s;
}

async function loadSessions() {
    const main = document.getElementById('mainContent');
    const searchParam = state.search ? `&search=${encodeURIComponent(state.search)}` : '';
    const statusParam = state.statusFilter ? `&status=${encodeURIComponent(state.statusFilter)}` : '';
    const statusOptions = [
        { value: '', label: 'All statuses' },
        { value: 'Active', label: 'Active' },
        { value: 'Revoked', label: 'Revoked' },
        { value: 'ExpiredIdle', label: 'Expired (idle)' },
        { value: 'ExpiredAbsolute', label: 'Expired (absolute)' },
    ].map(o => `<option value="${o.value}"${o.value === state.statusFilter ? ' selected' : ''}>${o.label}</option>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>User Sessions</h2>
            <p class="section-subtitle">Active role + device per session. Revoking a session logs that device out on its next request. A <span class="badge badge-yellow">legacy jti</span> badge means the session predates the jti fix — it will force a re-login on its next request.</p>
        </div>
        <div class="search-bar">
            <input type="text" id="searchInput" placeholder="Search by email, name, device..." value="${escapeHtml(state.search)}" onkeydown="if(event.key==='Enter')doSearch()">
            <button class="btn btn-primary btn-sm" onclick="doSearch()">Search</button>
            <select id="statusFilterInput" onchange="applyStatusFilter()">${statusOptions}</select>
        </div>
        <div class="loading"><div class="spinner"></div></div>`;

    const res = await apiGet(`/sessions?page=${state.page}&pageSize=${state.pageSize}${statusParam}${searchParam}`);
    if (!res) { main.innerHTML = '<p>Failed to load sessions</p>'; return; }

    state.totalCount = res.totalCount || 0;
    const items = res.items || [];
    const rows = items.map(s => `
        <tr>
            <td>${escapeHtml(s.name)}<br><span class="text-muted" style="font-size:12px">${escapeHtml(s.email)}</span></td>
            <td><span class="badge badge-${s.activeRole === 'Seller' ? 'yellow' : 'blue'}">${escapeHtml(s.activeRole || 'Buyer')}</span></td>
            <td><span class="badge badge-${sessionStatusColor(s.status)}">${escapeHtml(sessionStatusLabel(s.status))}</span>${s.currentJtiLegacy ? ` <span class="badge badge-yellow" title="Stored jti predates the jti fix or could not be parsed — this session will force a re-login on its next request">legacy jti</span>` : ''}</td>
            <td>${escapeHtml(s.deviceLabel || '-')}</td>
            <td>${escapeHtml(s.ipAddress || '-')}</td>
            <td>${s.createdAt ? new Date(s.createdAt).toLocaleString() : '-'}</td>
            <td>${s.lastActivityAt ? new Date(s.lastActivityAt).toLocaleString() : '-'}</td>
            <td>${s.absoluteExpiresAt ? new Date(s.absoluteExpiresAt).toLocaleString() : '-'}</td>
            <td>
                ${s.status === 'Active'
                    ? `<button class="btn btn-sm btn-danger" onclick="revokeUserSession('${s.id}', '${escapeHtml(s.email)}')">Revoke</button>`
                    : `<span class="text-muted" style="font-size:11px">${s.revokedBy ? 'by ' + escapeHtml(s.revokedBy) : '-'}</span>`}
            </td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>User Sessions</h2>
            <p class="section-subtitle">Active role + device per session. Revoking a session logs that device out on its next request. A <span class="badge badge-yellow">legacy jti</span> badge means the session predates the jti fix — it will force a re-login on its next request.</p>
        </div>
        <div class="search-bar">
            <input type="text" id="searchInput" placeholder="Search by email, name, device..." value="${escapeHtml(state.search)}" onkeydown="if(event.key==='Enter')doSearch()">
            <button class="btn btn-primary btn-sm" onclick="doSearch()">Search</button>
            <select id="statusFilterInput" onchange="applyStatusFilter()">${statusOptions}</select>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>User</th><th>Active Role</th><th>Status</th><th>Device</th><th>IP</th><th>Created</th><th>Last Activity</th><th>Expires</th><th>Actions</th></tr></thead>
                <tbody>${rows.length > 0 ? rows : '<tr><td colspan="9" class="text-center text-muted">No sessions found</td></tr>'}</tbody>
            </table>
        </div>
        ${renderPagination()}`;
}

async function revokeUserSession(id, email) {
    if (!confirm(`Revoke this session for ${email}? The user will be logged out on their next request.`)) return;
    const reason = prompt('Reason for revocation (optional):', '') || 'Revoked by admin';
    const res = await apiPost(`/sessions/${id}/revoke`, { reason });
    if (res) { toast('Session revoked', 'success', auditToastAction(id)); loadSessions(); }
}

// ── Transactions ──────────────────────────────────────
// Admins track payout states operationally (PayoutInitiated = in flight,
// PayoutSettled = landed, PayoutFailed = needs follow-up), so the admin list shows
// the RAW status — unlike user-facing surfaces which show the headline
// (Refunded/Released) via displayStatus.
function adminStatusColor(s) {
    if (s === 'Dispatched' || s === 'Released' || s === 'PayoutSettled' || s === 'Delivered' || s === 'InTransit' || s === 'DispatchConfirmed') return 'green';
    if (s === 'Pending' || s === 'PayoutInitiated' || s === 'InProgress' || s === 'DispatchSubmitted' || s === 'DispatchPinIssued' || s === 'RiderArrived' || s === 'DispatchCallInProgress' || s === 'DeliveryCallInProgress') return 'yellow';
    if (s === 'Cancelled' || s === 'Refunded' || s === 'PayoutFailed' || s === 'DispatchLocked' || s === 'DeliveryLocked' || s === 'DeliveryOverdue' || s === 'DeliveryDisputed') return 'red';
    return 'blue';
}

// Status options for the filter dropdown. Payout states are surfaced raw here
// (admins track them operationally: PayoutInitiated = in flight, PayoutSettled = landed,
// PayoutFailed = needs follow-up) — consistent with the list badge labels.
const TRANSACTION_STATUS_OPTIONS = [
    { value: '', label: 'All statuses' },
    { value: 'Created', label: 'Created' },
    { value: 'AwaitingFunding', label: 'Awaiting Funding' },
    { value: 'Funded', label: 'Funded' },
    { value: 'InProgress', label: 'In Progress' },
    { value: 'Delivered', label: 'Delivered' },
    { value: 'Disputed', label: 'Disputed' },
    { value: 'UnderReview', label: 'Under Review' },
    { value: 'Released', label: 'Released' },
    { value: 'Refunded', label: 'Refunded' },
    { value: 'Cancelled', label: 'Cancelled' },
    { value: 'PayoutInitiated', label: 'Payout Initiated (in flight)' },
    { value: 'PayoutSettled', label: 'Payout Settled (landed)' },
    { value: 'PayoutFailed', label: 'Payout Failed (follow-up)' },
];

async function loadTransactions() {
    const main = document.getElementById('mainContent');
    const searchParam = state.search ? `&search=${encodeURIComponent(state.search)}` : '';
    const statusParam = state.statusFilter ? `&status=${encodeURIComponent(state.statusFilter)}` : '';
    const statusOptions = TRANSACTION_STATUS_OPTIONS.map(o =>
        `<option value="${o.value}"${o.value === state.statusFilter ? ' selected' : ''}>${o.label}</option>`
    ).join('');
    var headerHtml = `
        <div class="section-header"><h2>Transactions</h2></div>
        <div class="search-bar">
            <input type="text" id="searchInput" placeholder="Search by reference..." value="${escapeHtml(state.search)}" onkeydown="if(event.key==='Enter')doSearch()">
            <button class="btn btn-primary btn-sm" onclick="doSearch()">Search</button>
            <select id="statusFilterInput" onchange="applyStatusFilter()">${statusOptions}</select>
        </div>`;
    main.innerHTML = headerHtml + '<div class="loading"><div class="spinner"></div></div>';

    const res = await apiGet(`/transactions?page=${state.page}&pageSize=${state.pageSize}${statusParam}${searchParam}`);
    if (!res) { main.innerHTML = headerHtml + '<p>Failed to load transactions</p>'; return; }

    state.totalCount = res.totalCount || 0;
    var items = res.items || [];
    const rows = items.map(t => `
        <tr>
            <td>${escapeHtml(t.reference)}</td>
            <td>${escapeHtml(t.buyerName || '')}</td>
            <td>${escapeHtml(t.sellerName || '')}</td>
            <td>₦${Number(t.amount).toLocaleString()}</td>
            <td><span class="badge badge-${adminStatusColor(t.status)}">${escapeHtml(t.status)}</span></td>
            <td>${t.createdAt ? new Date(t.createdAt).toLocaleDateString() : '-'}</td>
            <td>
                <button class="btn btn-sm btn-outline" onclick="showTransaction('${t.id}')">View</button>
            </td>
        </tr>`).join('');

    main.innerHTML = headerHtml + `
        <div class="table-container">
            <table>
                <thead><tr><th>Reference</th><th>Buyer</th><th>Seller</th><th>Amount</th><th>Status</th><th>Date</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`;
}

async function showTransaction(id) {
    const [tx, delivery] = await Promise.all([
        apiGet(`/transactions/${id}`),
        apiGet(`/transactions/${id}/delivery`).catch(() => null),
    ]);
    if (!tx) return;
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    var buyerDisplay = tx.buyerName || tx.buyerEmail || tx.buyerPhone || 'Unknown';
    var sellerDisplay = tx.sellerName || tx.sellerEmail || tx.sellerPhone || 'Unknown';

    // Full delivery-record view for ops: dispatch type, pickup station, courier
    // tracking, still-waiting pings, IVR call refs, flag state — resolves dispatch
    // complaints without guessing from the status badge.
    var deliveryHtml = '';
    if (delivery && delivery.status && delivery.status !== 'AwaitingDispatch') {
        deliveryHtml = `<div class="section-header" style="margin-top:8px"><h4>Delivery Record</h4></div>
            <div class="table-container" style="max-height:260px;overflow-y:auto">
                <table>
                    <thead><tr><th>Field</th><th>Value</th></tr></thead>
                    <tbody>
                        <tr><td class="dt-label">Status</td><td><span class="badge badge-${adminStatusColor(delivery.status)}">${escapeHtml(delivery.status)}</span></td></tr>
                        <tr><td class="dt-label">Dispatch Type</td><td>${escapeHtml(delivery.dispatchType || '-')}</td></tr>
                        <tr><td class="dt-label">Rider / Bus</td><td>${escapeHtml(delivery.riderOrBusName || '-')}${delivery.riderOrBusPhone ? ` (${escapeHtml(delivery.riderOrBusPhone)})` : ''}</td></tr>
                        ${delivery.pickupStationName ? `<tr><td class="dt-label">Pickup Station</td><td>${escapeHtml(delivery.pickupStationName)}${delivery.pickupStationAddress ? ` — ${escapeHtml(delivery.pickupStationAddress)}` : ''}</td></tr>` : ''}
                        ${delivery.formalCourierName ? `<tr><td class="dt-label">Courier</td><td>${escapeHtml(delivery.formalCourierName)}${delivery.formalCourierTrackingCode ? ` · ${escapeHtml(delivery.formalCourierTrackingCode)}` : ''}</td></tr>` : ''}
                        ${delivery.handoffPhotoUrl ? `<tr><td class="dt-label">Handoff Photo</td><td><a href="${escapeHtml(delivery.handoffPhotoUrl)}" target="_blank" rel="noopener">View</a></td></tr>` : ''}
                        <tr><td class="dt-label">Dispatched</td><td>${delivery.dispatchedAt ? new Date(delivery.dispatchedAt).toLocaleString() : '-'}</td></tr>
                        <tr><td class="dt-label">Confirmed</td><td>${delivery.confirmedAt ? new Date(delivery.confirmedAt).toLocaleString() : '-'}</td></tr>
                        <tr><td class="dt-label">Still-Waiting Pings</td><td>${delivery.stillWaitingPingCount || 0}${delivery.lastStillWaitingPing ? ` (last: ${new Date(delivery.lastStillWaitingPing).toLocaleString()})` : ''}</td></tr>
                        ${delivery.pinAttemptCount > 0 || delivery.deliveryAttemptCount > 0 ? `<tr><td class="dt-label">Failed Code Attempts</td><td>${delivery.pinAttemptCount || 0} legacy / ${delivery.deliveryAttemptCount || 0} IVR</td></tr>` : ''}
                        ${delivery.flaggedForReview ? `<tr><td class="dt-label">Flagged</td><td class="payout-failed">⚠ ${escapeHtml(delivery.flaggedReviewReason || 'Flagged for manual review')}</td></tr>` : ''}
                        ${delivery.lockedReason ? `<tr><td class="dt-label">Locked</td><td>${escapeHtml(delivery.lockedReason)}</td></tr>` : ''}
                        <tr><td class="dt-label">Reissues</td><td>${delivery.reissueCount || 0}${delivery.hasReissueAvailable ? ' (reissue available)' : ''}</td></tr>
                    </tbody>
                </table>
            </div>`;
    }

    var eventsHtml = (tx.events && tx.events.length > 0)
        ? tx.events.map(function(e) {
            return '<tr><td>' + new Date(e.createdAt).toLocaleString() + '</td><td>' + e.fromStatus + ' → ' + e.toStatus + '</td><td>' + (e.reason || '-') + '</td></tr>';
          }).join('')
        : '<tr><td colspan="3" class="text-muted">No events</td></tr>';
    var displayStatus = tx.displayStatus || tx.status;
    modal.innerHTML = `
        <div class="modal" style="max-width:600px">
            <h3>Transaction ${escapeHtml(tx.reference)}</h3>
            <div class="stats-grid" style="margin-bottom:16px">
                <div class="stat-card"><div class="stat-label">Amount</div>₦${Number(tx.amount).toLocaleString()}</div>
                <div class="stat-card"><div class="stat-label">Status</div><span class="badge badge-${adminStatusColor(displayStatus)}">${escapeHtml(displayStatus)}</span><div class="stat-sub">${tx.status !== displayStatus ? 'Raw: ' + escapeHtml(tx.status) : 'Transaction status'}</div></div>
                <div class="stat-card"><div class="stat-label">Buyer</div>${escapeHtml(buyerDisplay)}</div>
                <div class="stat-card"><div class="stat-label">Seller</div>${escapeHtml(sellerDisplay)}</div>
                <div class="stat-card"><div class="stat-label">Currency</div>${escapeHtml(tx.currency || 'NGN')}</div>
                <div class="stat-card"><div class="stat-label">Description</div>${escapeHtml(tx.description || '-')}</div>
                <div class="stat-card"><div class="stat-label">Created</div>${tx.createdAt ? new Date(tx.createdAt).toLocaleString() : '-'}</div>
                <div class="stat-card"><div class="stat-label">Funded</div>${tx.fundedAt ? new Date(tx.fundedAt).toLocaleString() : '-'}</div>
                <div class="stat-card"><div class="stat-label">Delivered</div>${tx.deliveredAt ? new Date(tx.deliveredAt).toLocaleString() : '-'}</div>
                <div class="stat-card"><div class="stat-label">Released</div>${tx.releasedAt ? new Date(tx.releasedAt).toLocaleString() : '-'}</div>
                ${tx.deliveryStatus && tx.deliveryStatus !== 'AwaitingDispatch' ? `<div class="stat-card"><div class="stat-label">Delivery</div><span class="badge badge-${adminStatusColor(tx.deliveryStatus)}">${escapeHtml(tx.deliveryStatus)}</span>${tx.riderName ? `<div class="stat-sub">${escapeHtml(tx.riderName)}${tx.riderPhone ? ' · ' + escapeHtml(tx.riderPhone) : ''}</div>` : ''}</div>` : ''}
            </div>
            ${(tx.payoutTransferRef || tx.status === 'PayoutInitiated' || tx.status === 'PayoutSettled' || tx.status === 'PayoutFailed' || tx.status === 'Refunded') ? `
            <div class="payout-disclosure" style="margin-bottom:16px">
                <div class="payout-disclosure-title">
                    ${tx.status === 'PayoutFailed' ? '⚠' : tx.status === 'PayoutSettled' ? '✓' : '⟳'} Payout / Refund
                    <span class="badge badge-${adminStatusColor(tx.status)}">${escapeHtml(tx.status)}</span>
                </div>
                <div class="payout-disclosure-body">
                    ${tx.payoutTransferRef ? `<div class="payout-row"><span class="stat-label">Transfer Ref</span><code>${escapeHtml(tx.payoutTransferRef)}</code></div>` : ''}
                    ${tx.status === 'PayoutFailed' && tx.payoutFailedReason ? `<div class="payout-row payout-failed"><span class="stat-label">Failure Reason</span>${escapeHtml(tx.payoutFailedReason)}</div>` : ''}
                    ${tx.payoutSettledAt ? `<div class="payout-row"><span class="stat-label">Settled</span>${new Date(tx.payoutSettledAt).toLocaleString()}</div>` : ''}
                    ${tx.refundedAt ? `<div class="payout-row"><span class="stat-label">Refunded</span>${new Date(tx.refundedAt).toLocaleString()}</div>` : ''}
                    ${!tx.payoutTransferRef && !tx.payoutSettledAt && !tx.payoutFailedReason && tx.status === 'Refunded' ? `<div class="payout-row"><span class="stat-label">Note</span>Refunded to the buyer — no payout transfer reference recorded.</div>` : ''}
                </div>
            </div>` : ''}
            ${deliveryHtml}
            <div class="section-header" style="margin-top:8px"><h4>Event Timeline</h4></div>
            <div class="table-container" style="max-height:200px;overflow-y:auto">
                <table>
                    <thead><tr><th>Time</th><th>Transition</th><th>Reason</th></tr></thead>
                    <tbody>${eventsHtml}</tbody>
                </table>
            </div>
            <div class="modal-actions" style="margin-top:12px">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Close</button>
                <button class="btn btn-sm btn-primary" onclick="this.closest('.modal-overlay').remove();manageSplits('${id}')">Manage Splits</button>
                ${(tx.canCancel !== undefined ? tx.canCancel : ['Created', 'AwaitingFunding', 'Funded'].includes(tx.status)) ? `<button class="btn btn-danger" onclick="cancelTransaction('${id}')">Cancel</button>` : ''}
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

// ── Split Management (Multi-Party Release / Royalty Splits) ──────
async function manageSplits(transactionId) {
    const data = await apiRequest('GET', `/api/v1/split-admin/${transactionId}`);
    if (!data) return;

    const modal = document.createElement('div');
    modal.className = 'modal-overlay';

    const rows = data.items.map(s => `
        <tr>
            <td>${s.beneficiaryId.substring(0, 8)}...</td>
            <td>${s.percentage}%</td>
            <td>₦${Number(s.amount).toLocaleString(undefined, {minimumFractionDigits: 2, maximumFractionDigits: 2})}</td>
            <td>${escapeHtml(s.label || '-')}</td>
            <td><span class="badge badge-${s.status === 'Processed' ? 'green' : s.status === 'Failed' ? 'red' : 'blue'}">${s.status}</span></td>
            <td>
                ${s.status === 'Pending'
                    ? `<button class="btn btn-sm btn-danger" onclick="removeSplit('${s.id}', '${transactionId}')">Remove</button>`
                    : '<span class="badge badge-gray">Locked</span>'}
            </td>
        </tr>`).join('');

    const isReleased = ['Released', 'PayoutInitiated', 'PayoutSettled', 'Refunded', 'Cancelled'].includes(data.transactionStatus);

    modal.innerHTML = `
        <div class="modal" style="max-width:700px">
            <h3>Split Instructions — ${escapeHtml(data.reference)}</h3>
            <p class="section-subtitle">
                Total allocated: <strong>${data.totalPercentage}%</strong> |
                Remaining for primary seller: <strong>${data.remainingPercentage}%</strong>
                ${data.totalPercentage === 100 ? ' | <span style="color:var(--success)">✅ Fully allocated</span>' : ''}
            </p>
            <div class="table-container" style="margin-bottom:16px">
                <table>
                    <thead><tr><th>Beneficiary ID</th><th>Percentage</th><th>Amount</th><th>Label</th><th>Status</th><th>Actions</th></tr></thead>
                    <tbody>${rows.length > 0 ? rows : '<tr><td colspan="6" class="text-center text-muted">No split instructions — all funds go to primary seller</td></tr>'}</tbody>
                </table>
            </div>
            ${!isReleased ? `
                <div style="border-top:1px solid var(--border);padding-top:16px">
                    <h4 style="margin-bottom:8px">Add Split</h4>
                    <div style="display:flex;gap:8px;flex-wrap:wrap">
                        <input type="text" id="splitBeneficiaryId" placeholder="Beneficiary User ID" style="flex:2;min-width:180px">
                        <input type="number" id="splitPercentage" placeholder="Percentage (1-${100 - data.totalPercentage})" min="1" max="${100 - data.totalPercentage}" step="0.1" style="flex:1;min-width:100px">
                        <input type="text" id="splitLabel" placeholder="Label (optional)" style="flex:1;min-width:120px">
                        <button class="btn btn-primary" onclick="addSplit('${transactionId}')">Add</button>
                    </div>
                    <p id="splitError" style="color:var(--danger);font-size:12px;margin-top:4px;display:none"></p>
                </div>
            ` : '<p class="text-muted" style="font-size:13px">Transaction is closed — splits cannot be modified.</p>'}
            <div class="modal-actions" style="margin-top:16px">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Close</button>
            </div>
        </div>`;

    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

async function addSplit(transactionId) {
    const beneficiaryId = document.getElementById('splitBeneficiaryId').value.trim();
    const percentage = parseFloat(document.getElementById('splitPercentage').value);
    const label = document.getElementById('splitLabel').value.trim() || null;
    const errorEl = document.getElementById('splitError');

    if (!beneficiaryId) { errorEl.textContent = 'Beneficiary ID is required'; errorEl.style.display = 'block'; return; }
    if (!percentage || isNaN(percentage) || percentage <= 0 || percentage > 100) { errorEl.textContent = 'Percentage must be between 1 and 100'; errorEl.style.display = 'block'; return; }

    errorEl.style.display = 'none';
    const res = await apiRequest('POST', `/api/v1/split-admin/${transactionId}`, { beneficiaryId, percentage, label });
    if (res) {
        toast(`Split ${percentage}% added for beneficiary`, 'success');
        // Close and reopen the modal to refresh
        document.querySelector('.modal-overlay').remove();
        manageSplits(transactionId);
    }
}

async function removeSplit(splitId, transactionId) {
    if (!confirm('Remove this split instruction?')) return;
    const res = await apiRequest('DELETE', `/api/v1/split-admin/${splitId}`);
    if (res) {
        toast('Split instruction removed', 'success');
        document.querySelector('.modal-overlay').remove();
        manageSplits(transactionId);
    }
}

async function cancelTransaction(id) {
    const reason = prompt('Reason for cancellation:');
    if (!reason) return;
    await apiPost(`/transactions/${id}/cancel`, { reason });
    toast('Transaction cancelled', 'success');
    loadTransactions();
}

// ── KYC ─────────────────────────────────────────────
async function loadKyc() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const docs = await apiGet('/kyc/pending');
    if (!docs) { main.innerHTML = '<p>Failed to load KYC reviews</p>'; return; }

    if (docs.length === 0) {
        main.innerHTML = '<div class="section-header"><h2>KYC Reviews</h2></div><p class="text-muted">No pending KYC reviews</p>';
        return;
    }

    const rows = docs.map(d => `
        <tr>
            <td>${d.userId}</td>
            <td>${escapeHtml(d.documentType)}</td>
            <td><span class="badge badge-yellow">${d.status}</span></td>
            <td>${d.createdAt ? new Date(d.createdAt).toLocaleDateString() : '-'}</td>
            <td>
                <button class="btn btn-sm btn-primary" onclick="approveKyc('${d.id}')">Approve</button>
                <button class="btn btn-sm btn-danger" onclick="rejectKyc('${d.id}')">Reject</button>
            </td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>KYC Reviews</h2></div>
        <div class="table-container">
            <table>
                <thead><tr><th>User ID</th><th>Document Type</th><th>Status</th><th>Submitted</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

async function approveKyc(id) {
    if (!confirm('Approve this KYC document?')) return;
    await apiPost(`/kyc/${id}/approve`);
    toast('KYC approved', 'success', auditToastAction(id));
    loadKyc();
}

async function rejectKyc(id) {
    const reason = prompt('Rejection reason:');
    if (!reason) return;
    await apiPost(`/kyc/${id}/reject`, { approved: false, rejectionReason: reason, notes: reason });
    toast('KYC rejected', 'success', auditToastAction(id));
    loadKyc();
}

// ── Disputes ──────────────────────────────────────────
// Mediation workspace: the admin sees the full dispute (reason, escrow context,
// evidence, conversation) and can reply in the thread, escalate, resolve with a
// decision + fault party + severity, or dismiss. Resolved/dismissed disputes stay
// reachable via the status filter.
const DISPUTE_STATUS_META = {
    Open: { label: 'Open', color: 'red' },
    UnderReview: { label: 'Under Review', color: 'yellow' },
    Escalated: { label: 'Escalated', color: 'purple' },
    Resolved: { label: 'Resolved', color: 'green' },
    Dismissed: { label: 'Dismissed', color: 'gray' },
    Finalized: { label: 'Finalized', color: 'blue' }
};

const DISPUTE_RESOLUTION_LABELS = {
    BuyerFull: 'Full refund to buyer',
    SellerFull: 'Full release to seller',
    Split: 'Split between buyer and seller'
};

function disputeResolutionLabel(r) { return DISPUTE_RESOLUTION_LABELS[r] || r || '-'; }

const DISPUTE_SEVERITY_LABELS = {
    MinorQualityComplaint: 'Minor quality complaint',
    ItemNotAsDescribed: 'Item not as described',
    NonDeliveryConfirmed: 'Non-delivery confirmed',
    ConfirmedFraud: 'Confirmed fraud'
};

const DISPUTE_FAULT_LABELS = {
    SellerFault: 'Seller at fault',
    BuyerRemorse: 'Buyer at fault (remorse)',
    Indeterminate: 'Indeterminate / no fault'
};

function disputeStatusBadge(status) {
    const meta = DISPUTE_STATUS_META[status] || { label: status || 'Unknown', color: 'gray' };
    return `<span class="badge badge-${meta.color}">${meta.label}</span>`;
}

function disputeSeverityLabel(s) { return DISPUTE_SEVERITY_LABELS[s] || s || '-'; }
function disputeFaultLabel(f) { return DISPUTE_FAULT_LABELS[f] || f || '-'; }

function disputeAge(d) {
    if (!d) return '-';
    const days = Math.floor((Date.now() - new Date(d).getTime()) / 86400000);
    if (days <= 0) {
        const hours = Math.max(0, Math.floor((Date.now() - new Date(d).getTime()) / 3600000));
        return hours < 1 ? 'just now' : `${hours}h ago`;
    }
    return `${days}d ago`;
}

function deadlineChip(label, dt) {
    if (!dt) return '';
    const ms = new Date(dt).getTime() - Date.now();
    const overdue = ms < 0;
    const mins = Math.floor(Math.abs(ms) / 60000);
    const text = overdue ? 'overdue' :
        mins < 60 ? `${mins}m left` :
        mins < 1440 ? `${Math.floor(mins / 60)}h left` : `${Math.floor(mins / 1440)}d left`;
    const color = overdue ? '#ef4444' : (mins < 1440 ? '#f59e0b' : 'var(--text-muted)');
    return `<span style="font-size:11.5px;font-weight:600;padding:3px 10px;border-radius:20px;border:1px solid ${color};color:${color}" title="${label}: ${new Date(dt).toLocaleString()}">${label} · ${text}</span>`;
}

async function loadDisputes() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const filter = state.disputeStatusFilter || 'Open,UnderReview,Escalated';
    const statusParam = (filter === 'All') ? '' : `?status=${encodeURIComponent(filter)}`;
    const disputes = await apiGet(`/disputes${statusParam}`);
    if (!disputes) { main.innerHTML = '<p>Failed to load disputes</p>'; return; }

    const filterOptions = [
        { value: 'Open,UnderReview,Escalated', label: 'Active (Open + Review + Escalated)' },
        { value: 'Open', label: 'Open' },
        { value: 'UnderReview', label: 'Under Review' },
        { value: 'Escalated', label: 'Escalated' },
        { value: 'Resolved', label: 'Resolved' },
        { value: 'Dismissed', label: 'Dismissed' },
        { value: 'Finalized', label: 'Finalized' },
        { value: 'All', label: 'All statuses' }
    ];

    const filterBar = `
        <div style="display:flex;align-items:center;gap:10px;flex-wrap:wrap;margin-bottom:16px;padding:12px 14px;background:var(--bg-alt);border-radius:10px;">
            <span style="font-size:12px;color:var(--text-muted);font-weight:600;text-transform:uppercase;letter-spacing:0.4px">Status</span>
            <select id="disputeStatusFilter" onchange="applyDisputeFilter()" style="padding:7px 10px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text);">
                ${filterOptions.map(o => `<option value="${o.value}" ${filter === o.value ? 'selected' : ''}>${o.label}</option>`).join('')}
            </select>
            <span class="text-muted" style="font-size:12px">${disputes.length} dispute${disputes.length === 1 ? '' : 's'}</span>
        </div>`;

    if (disputes.length === 0) {
        main.innerHTML = `<div class="section-header"><h2>Disputes</h2></div>${filterBar}<p class="text-muted">No disputes match this filter</p>`;
        return;
    }

    const rows = disputes.map(d => {
        const active = ['Open', 'UnderReview', 'Escalated'].includes(d.status);
        const reason = (d.reason || '').replace(/\s+/g, ' ').trim();
        const truncated = reason.length > 90 ? reason.slice(0, 90) + '…' : reason;
        const sig = (d.severity ? `<span style="margin-left:6px">${disputeSeverityLabel(d.severity)}</span>` : '');
        return `
        <tr style="cursor:pointer" onclick="openDisputeWorkspace('${d.id}')" title="Open mediation workspace">
            <td style="white-space:nowrap"><code style="font-size:11px">${escapeHtml(d.transactionReference)}</code></td>
            <td>${disputeStatusBadge(d.status)}</td>
            <td style="max-width:320px"><span title="${escapeHtml(reason)}">${escapeHtml(truncated) || '<em class="text-muted">No reason provided</em>'}</span></td>
            <td style="white-space:nowrap">${escapeHtml(d.openedByName || shortId(d.openedBy))}${d.openedByEmail ? `<br><span class="text-muted" style="font-size:11px">${escapeHtml(d.openedByEmail)}</span>` : ''}</td>
            <td style="white-space:nowrap" title="${d.createdAt ? new Date(d.createdAt).toLocaleString() : ''}">${disputeAge(d.createdAt)}</td>
            <td style="white-space:nowrap">
                <button class="btn btn-sm ${active ? 'btn-primary' : 'btn-outline'}" onclick="event.stopPropagation();openDisputeWorkspace('${d.id}')">${active ? 'Mediate' : 'View'}</button>
            </td>
        </tr>`;
    }).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Disputes</h2>
            <p class="section-subtitle">Review the escrow, evidence and conversation, then mediate — propose a ruling (moves the escrow), escalate or dismiss.</p>
        </div>
        ${filterBar}
        <div class="table-container">
            <table>
                <thead><tr><th>Transaction</th><th>Status</th><th>Reason</th><th>Opened By</th><th>Age</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

function applyDisputeFilter() {
    state.disputeStatusFilter = document.getElementById('disputeStatusFilter')?.value || 'Open,UnderReview';
    loadDisputes();
}

function shortId(id) { return id ? String(id).slice(0, 8) : '-'; }

// Senior tier = SuperAdmin role (matches the SeniorAdminOnly authorization policy).
function isSeniorAdmin() { return (state.user?.roles || []).includes('SuperAdmin'); }

// ── Dispute mediation workspace ──────────────────────
async function openDisputeWorkspace(id) {
    if (document.getElementById('disputeWorkspaceModal')) return;

    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.id = 'disputeWorkspaceModal';
    modal.innerHTML = `
        <div class="modal" style="width:980px;max-width:97vw;max-height:94vh;padding:0;display:flex;flex-direction:column;overflow:hidden">
            <div style="display:flex;align-items:center;justify-content:space-between;gap:12px;padding:16px 22px;border-bottom:1px solid var(--border)">
                <div style="display:flex;align-items:center;gap:10px">
                    <h3 style="margin:0">Dispute Mediation</h3>
                    <span id="disputeWsStatus"></span>
                </div>
                <button class="close-btn" onclick="closeDisputeWorkspaceModal()" title="Close">×</button>
            </div>
            <div id="disputeWorkspaceBody" style="flex:1;overflow-y:auto;padding:20px 22px"><div class="loading"><div class="spinner"></div></div></div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) closeDisputeWorkspaceModal(); });
    await refreshDisputeWorkspace(id);
    // R6: live conversation — join the dispute group on the chat hub.
    joinDisputeLive(id);
}

// R6: closes the mediation workspace and leaves the live chat group.
function closeDisputeWorkspaceModal() {
    leaveDisputeLive();
    const modal = document.getElementById('disputeWorkspaceModal');
    if (modal) modal.remove();
}

async function refreshDisputeWorkspace(id) {
    const d = await apiGet(`/disputes/${id}`);
    const statusEl = document.getElementById('disputeWsStatus');
    const body = document.getElementById('disputeWorkspaceBody');
    if (!d || !body) {
        if (body) body.innerHTML = '<p>Failed to load dispute</p>';
        return;
    }
    state.openDisputeId = id;
    if (statusEl) statusEl.innerHTML = disputeStatusBadge(d.status);
    body.innerHTML = renderDisputeWorkspace(d);
    // R1: broadcast admin typing to the parties (throttled) — only while live.
    attachWorkspaceTyping();
}

function wsSection(title, inner) {
    return `<div style="margin-bottom:18px">` +
        `<div style="font-size:10px;font-weight:700;color:var(--text-dim);text-transform:uppercase;letter-spacing:0.6px;margin-bottom:8px;padding-bottom:6px;border-bottom:1px solid var(--border)">${title}</div>` +
        inner + `</div>`;
}

function wsFieldRow(label, valueHtml) {
    if (valueHtml === null || valueHtml === undefined || valueHtml === '') return '';
    return `<div style="display:flex;gap:14px;padding:5px 0;font-size:13px">` +
        `<div style="flex:0 0 140px;color:var(--text-muted);font-weight:600">${label}</div>` +
        `<div style="flex:1;word-break:break-word">${valueHtml}</div></div>`;
}

function renderDisputeWorkspace(d) {
    const txn = d.transaction;
    const active = ['Open', 'UnderReview', 'Escalated'].includes(d.status);
    const terminal = ['Resolved', 'Dismissed', 'Finalized'].includes(d.status);

    // ── header summary ──
    let html = `<div style="display:flex;gap:14px;flex-wrap:wrap;margin-bottom:4px">` +
        `<div style="flex:1;min-width:220px">` +
        `<div style="font-size:15px;font-weight:700;margin-bottom:2px">${escapeHtml(d.transactionReference)} <span style="font-weight:500;color:var(--text-muted)">· dispute ${shortId(d.id)}</span>` +
        (d.escalated ? ` <span class="badge badge-purple">Escalated</span>` : '') +
        (d.appealed ? ` <span class="badge badge-purple">Appealed</span>` : '') +
        `</div>` +
        `<div class="text-muted" style="font-size:12px">Opened ${new Date(d.createdAt).toLocaleString()} by <strong>${escapeHtml(d.openedByName || shortId(d.openedBy))}</strong>${d.openedByEmail ? ` (${escapeHtml(d.openedByEmail)})` : ''} · ${disputeAge(d.createdAt)}</div>` +
        `</div>` +
        (active ? `<div style="display:flex;gap:8px;align-items:flex-start">` +
            (!d.escalated && (d.status === 'Open' || d.status === 'UnderReview') ? `<button class="btn btn-sm btn-warning" onclick="openEscalateDisputeModal('${d.id}')">Escalate · senior review</button>` : '') +
            ((!d.escalated || isSeniorAdmin()) ? `<button class="btn btn-sm btn-primary" onclick="openRuleDisputeModal('${d.id}')">Rule · move escrow</button>` : '') +
            `<button class="btn btn-sm btn-danger" onclick="openDismissDisputeModal('${d.id}')">Dismiss</button>` +
            `<button class="btn btn-sm btn-outline" onclick="openAssignDisputeModal('${d.id}')">Assign</button>` +
            `</div>` : '') +
        (d.escalated && active && !isSeniorAdmin()
            ? `<div style="margin:8px 0 4px;padding:8px 12px;border-radius:8px;background:rgba(168,85,247,0.08);border:1px solid rgba(168,85,247,0.4);font-size:12.5px"><strong style="color:#a78bfa">Senior review tier.</strong> This dispute is escalated — its ruling is final and only a senior admin (SuperAdmin) can rule on or approve it. You can still assign, dismiss and post messages.</div>`
            : '') +
        (terminal ? `<div style="display:flex;gap:8px;align-items:flex-start">` +
            `<button class="btn btn-sm btn-outline" onclick="openDisputeAudit('${d.id}')">Audit trail</button>` +
            (['Resolved', 'Finalized'].includes(d.status) ? `<button class="btn btn-sm btn-warning" onclick="openSettleBondModal('${d.id}')">Settle bond</button>` : '') +
            `</div>` : '') +
        (active ? `<div style="display:flex;gap:8px;align-items:flex-start;margin-left:auto">` +
            `<button class="btn btn-sm btn-outline" onclick="openDisputeAudit('${d.id}')">Audit trail</button>` +
            `</div>` : '') +
        `</div>`;

    // ── deadlines ──
    const deadlineChips = [];
    if (d.evidenceDeadline) deadlineChips.push(deadlineChip('Evidence due', d.evidenceDeadline));
    if (d.slaDeadline) deadlineChips.push(deadlineChip('SLA ruling due', d.slaDeadline));
    if (deadlineChips.length) {
        html += `<div style="display:flex;gap:8px;flex-wrap:wrap;margin:8px 0 4px">${deadlineChips.join('')}</div>`;
    }

    // ── risk flags ──
    if (d.riskFlags && d.riskFlags.length) {
        html += `<div style="padding:10px 14px;border-radius:10px;background:rgba(239,68,68,0.08);border:1px solid rgba(239,68,68,0.35);margin:10px 0 4px">` +
            `<div style="font-weight:700;font-size:12px;color:#ef4444;margin-bottom:4px">⚠ Risk signals — weigh these before ruling</div>` +
            d.riskFlags.map(f => `<div style="font-size:12.5px;color:var(--text);padding:2px 0">• ${escapeHtml(f)}</div>`).join('') +
            `</div>`;
    }

    // ── pending ruling (dual control) ──
    if (d.pendingRuling) {
        const pr = d.pendingRuling;
        html += `<div style="padding:12px 14px;border-radius:10px;background:rgba(245,158,11,0.09);border:1px solid rgba(245,158,11,0.4);margin:10px 0 4px">` +
            `<div style="font-weight:700;font-size:12.5px;margin-bottom:2px">⏳ Ruling proposed — ${pr.approvalCount}/${pr.requiredApprovals} approvals recorded (${Math.max(0, pr.requiredApprovals - pr.approvalCount)} more needed)</div>` +
            `<div style="font-size:12.5px;color:var(--text);padding:2px 0">` +
            `<strong>${escapeHtml(disputeResolutionLabel(pr.resolutionType))}</strong>` +
            (pr.buyerBps != null ? ` — buyer ${(pr.buyerBps / 100).toFixed(1)}% · seller ${(pr.sellerBps / 100).toFixed(1)}%` : '') +
            ` · fault: ${escapeHtml(disputeFaultLabel(pr.faultParty))}` +
            (pr.severity ? ` · severity: ${escapeHtml(disputeSeverityLabel(pr.severity))}` : '') +
            `</div>` +
            `<div style="font-size:12.5px;color:var(--text);padding:2px 0">${escapeHtml(pr.resolution)}</div>` +
            `<div class="text-muted" style="font-size:11.5px;padding:2px 0">Proposed ${pr.createdAt ? new Date(pr.createdAt).toLocaleString() : ''}${pr.isMine ? ' — by you' : ''}</div>` +
            `<div style="display:flex;gap:8px;margin-top:8px">` +
            (pr.isMine
                ? `<button class="btn btn-sm btn-outline" onclick="rejectRuling('${pr.id}', '${d.id}')">Withdraw proposal</button>`
                : d.escalated && !isSeniorAdmin()
                    ? `<span class="text-muted" style="font-size:12px;padding:6px 0">⏳ Awaiting a senior admin (SuperAdmin) to approve — escalated rulings are senior-only.</span>`
                    : `<button class="btn btn-sm btn-primary" onclick="confirmRuling('${pr.id}', '${d.id}')">Confirm ruling (approval ${pr.approvalCount + 1} of ${pr.requiredApprovals})</button>
                   <button class="btn btn-sm btn-outline" onclick="rejectRuling('${pr.id}', '${d.id}')">Reject</button>`
            ) +
            `</div></div>`;
    }

    // ── outcome (resolved/dismissed/finalized) ──
    if (terminal) {
        const rulingLine = d.resolutionType
            ? wsFieldRow('Ruling', `<strong>${escapeHtml(disputeResolutionLabel(d.resolutionType))}</strong>` +
                (d.resolutionBuyerBps != null
                    ? ` — buyer ${(d.resolutionBuyerBps / 100).toFixed(1)}% · seller ${(d.resolutionSellerBps / 100).toFixed(1)}%` : ''))
            : '';
        html += `<div style="padding:12px 14px;border-radius:10px;background:${d.status === 'Resolved' || d.status === 'Finalized' ? 'rgba(16,185,129,0.08)' : 'rgba(148,163,184,0.08)'};border:1px solid var(--border);margin:10px 0 18px">` +
            `<div style="font-weight:700;font-size:13px;margin-bottom:6px">${d.status === 'Resolved' || d.status === 'Finalized' ? 'Resolution' : 'Dismissal'}</div>` +
            rulingLine +
            wsFieldRow('Decision', escapeHtml(d.resolution)) +
            (d.severity ? wsFieldRow('Severity', escapeHtml(disputeSeverityLabel(d.severity))) : '') +
            (d.faultParty ? wsFieldRow('Fault', escapeHtml(disputeFaultLabel(d.faultParty))) : '') +
            wsFieldRow('Resolved by', `${escapeHtml(d.resolvedByName || shortId(d.resolvedBy || ''))} · ${d.resolvedAt ? new Date(d.resolvedAt).toLocaleString() : ''}`) +
            wsFieldRow('Admin notes', escapeHtml(d.adminNotes)) +
            `</div>`;
    }

    // ── dispute details ──
    const disputeDetail = wsFieldRow('Reason', `<span style="white-space:pre-wrap">${escapeHtml(d.reason) || '<em class="text-muted">No reason provided</em>'}</span>`) +
        wsFieldRow('Dispute ID', `<code style="font-size:11px">${d.id}</code>`) +
        wsFieldRow('Transaction ID', `<code style="font-size:11px">${d.transactionId}</code>`);
    html += wsSection('Dispute', disputeDetail);

    // ── transaction context ──
    if (txn) {
        const partyCard = (role, party) => `<div style="flex:1;min-width:200px;padding:12px;border:1px solid var(--border);border-radius:10px;background:var(--bg-card)">` +
            `<div style="font-size:10px;font-weight:700;text-transform:uppercase;letter-spacing:0.5px;color:var(--text-dim);margin-bottom:6px">${role}</div>` +
            `<div style="font-weight:600;font-size:13px">${escapeHtml(party.name || shortId(party.id))}</div>` +
            `<div class="text-muted" style="font-size:12px">${escapeHtml(party.email || '')}</div>` +
            `<code style="font-size:10px">${party.id}</code></div>`;

        const txnRows = wsFieldRow('Item', `<span style="white-space:pre-wrap">${escapeHtml(txn.description) || '-'}</span>`) +
            wsFieldRow('Escrow amount', `<strong>${money(txn.escrowAmount || txn.amount)}</strong> ${escapeHtml(txn.currency || 'NGN')}`) +
            wsFieldRow('Delivery fee', money(txn.deliveryFee)) +
            wsFieldRow('Transaction status', `<code>${escapeHtml(txn.status)}</code>${txn.displayStatus && txn.displayStatus !== txn.status ? ` <span class="text-muted">(shown as ${escapeHtml(txn.displayStatus)})</span>` : ''}`) +
            wsFieldRow('Created', new Date(txn.createdAt).toLocaleString()) +
            (txn.fundedAt ? wsFieldRow('Funded', new Date(txn.fundedAt).toLocaleString()) : '') +
            (txn.deliveredAt ? wsFieldRow('Delivered', new Date(txn.deliveredAt).toLocaleString()) : '');

        html += wsSection('Transaction',
            `<div style="display:flex;gap:12px;flex-wrap:wrap;margin-bottom:12px">` +
            partyCard('Buyer', { id: txn.buyerId, name: txn.buyerName, email: txn.buyerEmail }) +
            partyCard('Seller', { id: txn.sellerId, name: txn.sellerName, email: txn.sellerEmail }) +
            `</div>` + txnRows);
    } else {
        html += wsSection('Transaction', `<p class="text-muted" style="font-size:13px">Transaction context unavailable for dispute ${escapeHtml(d.transactionReference)}</p>`);
    }

    // ── evidence ──
    const evidence = (d.evidence || []);
    html += wsSection(`Evidence (${evidence.length})${d.evidenceMerkleRoot ? ` · merkle ${escapeHtml(shortId(d.evidenceMerkleRoot))}` : ''}`,
        evidence.length === 0
            ? `<p class="text-muted" style="font-size:13px">No evidence has been submitted. Ask the parties to upload proof in the conversation below.</p>`
            : `<div style="display:flex;gap:10px;flex-wrap:wrap">` + evidence.map(ev => {
                const by = ev.uploadedBy === d.openedBy ? `opened by ${escapeHtml(d.openedByName || shortId(d.openedBy))}` : 'submitted by the other party';
                const hashLine = ev.fileHash
                    ? `<div class="text-muted" style="font-size:10.5px;font-family:monospace;margin-top:3px;word-break:break-all">sha256 ${escapeHtml(ev.fileHash.slice(0, 32))}…</div>`
                    : `<div class="text-muted" style="font-size:10.5px;margin-top:3px">no content hash recorded</div>`;
                return `<div style="flex:1;min-width:220px;padding:9px 11px;border:1px solid var(--border);border-radius:8px;background:var(--bg-card)">` +
                    `<div style="font-size:13px;font-weight:500">${escapeHtml(ev.description || 'Evidence file')}</div>` +
                    `<div class="text-muted" style="font-size:11px">${by} · ${ev.uploadedAt ? new Date(ev.uploadedAt).toLocaleString() : '-'}</div>` +
                    hashLine +
                    `<div style="display:flex;gap:6px;margin-top:6px"><a class="btn btn-sm btn-outline" href="${escapeHtml(ev.fileUrl)}" target="_blank" rel="noopener noreferrer">Open file</a>` +
                    `<button class="btn btn-sm btn-outline" onclick="verifyEvidence('${d.id}','${ev.id}')">Verify hash</button></div>` +
                    `<div id="evVerify_${ev.id}"></div>` +
                    `</div>`;
            }).join('') + `</div>`);

    // ── conversation ──
    const messages = (d.messages || []);
    const thread = messages.length === 0
        ? `<p class="text-muted" style="font-size:13px">No messages yet.</p>`
        : messages.map(m => {
            const admin = m.isAdminMessage;
            return `<div style="display:flex;margin-bottom:8px">` +
                `<div style="max-width:86%;padding:9px 12px;border-radius:12px;background:${admin ? 'rgba(59,130,246,0.10)' : 'var(--bg-card)'};border:1px solid var(--border)">` +
                `<div style="font-size:11px;margin-bottom:3px">` +
                `<span style="font-weight:700;color:${admin ? 'var(--accent, #4f8ef7)' : 'var(--text)'}">${admin ? '🛡 PayGuard Admin' : escapeHtml(m.senderName || shortId(m.senderId))}</span>` +
                `<span class="text-muted" style="margin-left:8px">${m.createdAt ? new Date(m.createdAt).toLocaleString() : ''}</span></div>` +
                `<div style="font-size:13px;white-space:pre-wrap;word-break:break-word">${escapeHtml(m.message)}</div>` +
                `</div></div>`;
        }).join('');

    const composer = active
        ? `<div style="display:flex;gap:10px;align-items:flex-end;margin-top:10px">` +
            `<textarea id="disputeReplyText" rows="2" placeholder="Message the buyer and seller — they can reply from their app..." style="flex:1;padding:9px 11px;border:1px solid var(--border);border-radius:10px;font-size:13px;background:var(--bg);color:var(--text);resize:vertical"></textarea>` +
            `<button class="btn btn-primary" onclick="sendDisputeMessage('${d.id}')">Send</button>` +
            `</div>`
        : `<p class="text-muted" style="font-size:12px;margin-top:8px">Conversation closed — no messages can be added to a ${d.status.toLowerCase()} dispute.</p>`;

    html += wsSection(`Conversation (${messages.length})`, `<div id="disputeThread">${thread}</div>` + composer);
    return html;
}

async function sendDisputeMessage(id) {
    const box = document.getElementById('disputeReplyText');
    const msg = (box?.value || '').trim();
    if (!msg) { toast('Type a message first', 'warning'); return; }
    // R6: when the live hub is connected, send through it so the parties see the message
    // instantly (the echo is re-appended below by the NewMessage handler). REST is fallback.
    if (disputeChat.live && disputeChat.hub && disputeChat.hub.state === signalR.HubConnectionState.Connected) {
        try {
            await disputeChat.hub.invoke('SendMessage', id, msg);
            box.value = '';
            return;
        } catch (e) {
            toast('Live send failed — retrying over REST.', 'warning');
        }
    }
    // The AdminApi binds these positional-record DTOs case-sensitively, so payload keys must be PascalCase.
    const res = await apiPost(`/disputes/${id}/messages`, { Message: msg });
    if (res) { toast('Message sent to the parties', 'success'); await refreshDisputeWorkspace(id); }
}

// ── R6: Live dispute conversation (SignalR /hubs/dispute-chat) ────────
// Connects the mediation workspace to the real-time hub on the PayGuard Web API so new
// messages, typing and chat locks appear without a manual refresh. Every path degrades to
// REST (refreshDisputeWorkspace) when the hub is unreachable, so chat never breaks.
const disputeChat = {
    hub: null,       // HubConnection (one per SPA session)
    disputeId: null, // dispute group this SPA is currently joined to
    live: false,     // hub connected AND joined to the dispute
    typingTimer: null,
};

function disputeHubBaseUrl() {
    if (window.PG_WEB_ORIGIN) return String(window.PG_WEB_ORIGIN).replace(/\/+$/, '');
    // Local docker-compose layout: web API = :5001, admin API = :5002 — the
    // /hubs/dispute-chat path only lives on the Web API. Behind any gateway in
    // production the two share one origin, so location.origin is correct there.
    const isLocal = location.hostname === 'localhost' || location.hostname === '127.0.0.1';
    if (isLocal && location.port === '5002') return `${location.protocol}//${location.hostname}:5001`;
    return location.origin;
}

function disputeHubAvailable() { return typeof signalR !== 'undefined' && !!signalR.HubConnectionBuilder; }

async function ensureDisputeChatHub() {
    if (!disputeHubAvailable()) return null;
    if (disputeChat.hub) return disputeChat.hub;

    const hub = new signalR.HubConnectionBuilder()
        .withUrl(`${disputeHubBaseUrl()}/hubs/dispute-chat`, {
            accessTokenFactory: () => state.token,
        })
        .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
        .configureLogging(signalR.LogLevel.Warning)
        .build();

    hub.on('NewMessage', m => onLiveNewMessage(m));
    hub.on('userTyping', t => onLiveTyping(t));
    hub.on('chat:locked', l => onLiveLocked(l));
    hub.on('messageFlagged', f => onLiveFlagged(f));
    hub.on('Error', err => { if (err) toast(String(err), 'error'); });

    hub.onreconnected(async () => {
        if (disputeChat.disputeId) {
            try {
                await hub.invoke('JoinDisputeGroup', disputeChat.disputeId);
                disputeChat.live = true;
            } catch { disputeChat.live = false; }
        }
    });
    hub.onclose(() => { disputeChat.live = false; });

    disputeChat.hub = hub;
    try { await hub.start(); } catch { /* REST fallback — auto-reconnect retries */ }
    return hub;
}

async function joinDisputeLive(id) {
    if (disputeChat.disputeId && disputeChat.disputeId !== id) {
        await leaveDisputeGroup(disputeChat.disputeId);
    }
    disputeChat.disputeId = id;
    const hub = await ensureDisputeChatHub();
    if (!hub || !disputeHubAvailable() || hub.state !== signalR.HubConnectionState.Connected) {
        disputeChat.live = false;
        return;
    }
    try { await hub.invoke('JoinDisputeGroup', id); disputeChat.live = true; }
    catch { disputeChat.live = false; }
}

async function leaveDisputeGroup(id) {
    const hub = disputeChat.hub;
    if (hub && disputeHubAvailable() && hub.state === signalR.HubConnectionState.Connected) {
        try { await hub.invoke('LeaveDisputeGroup', id); } catch { /* best-effort */ }
    }
}

function leaveDisputeLive() {
    const id = disputeChat.disputeId;
    disputeChat.disputeId = null;
    disputeChat.live = false;
    if (id) leaveDisputeGroup(id);
    if (disputeChat.typingTimer) { clearTimeout(disputeChat.typingTimer); disputeChat.typingTimer = null; }
}

// Workspace thread container, but only when the modal still shows THIS dispute.
function liveThread() {
    if (!disputeChat.disputeId || !document.getElementById('disputeWorkspaceModal')) return null;
    return document.getElementById('disputeThread');
}

function liveMsg(m) { // normalise camelCase (SignalR default) + PascalCase defensively
    return {
        id: m.id ?? m.Id,
        senderId: m.senderId ?? m.SenderId,
        message: m.message ?? m.Message,
        isAdminMessage: m.isAdminMessage ?? m.IsAdminMessage,
        createdAt: m.createdAt ?? m.CreatedAt,
        flagged: m.flagged ?? m.Flagged,
        flaggedReason: m.flaggedReason ?? m.FlaggedReason,
        disputeId: m.disputeId ?? m.DisputeId,
    };
}

function liveMsgBubble(m) {
    const mine = String(m.senderId).toLowerCase() === String(state.user?.adminId || '').toLowerCase();
    const label = m.isAdminMessage ? '🛡 PayGuard Admin' : (mine ? 'You' : shortId(m.senderId));
    const color = m.isAdminMessage ? 'var(--accent, #4f8ef7)' : 'var(--text)';
    return `<div class="wsLiveMsg" data-msg-id="${escapeHtml(m.id)}" style="display:flex;margin-bottom:8px">` +
        `<div style="max-width:86%;padding:9px 12px;border-radius:12px;background:${m.isAdminMessage ? 'rgba(59,130,246,0.10)' : 'var(--bg-card)'};border:1px solid var(--border)">` +
        `<div style="font-size:11px;margin-bottom:3px">` +
        `<span style="font-weight:700;color:${color}">${escapeHtml(label)}</span>` +
        `<span class="text-muted" style="margin-left:8px">${m.createdAt ? new Date(m.createdAt).toLocaleString() : ''}</span></div>` +
        `<div style="font-size:13px;white-space:pre-wrap;word-break:break-word">${escapeHtml(m.message)}</div>` +
        (m.flagged ? `<div style="font-size:11px;color:#ef4444;margin-top:2px">⚑ Flagged: ${escapeHtml(m.flaggedReason || '')}</div>` : '') +
        `</div></div>`;
}

function scrollLiveThread(thread) { if (thread) thread.scrollTop = thread.scrollHeight; }

function onLiveNewMessage(raw) {
    const m = liveMsg(raw);
    if (m.disputeId && m.disputeId !== disputeChat.disputeId) return;
    const thread = liveThread();
    if (!thread || !m.id) return;
    if (thread.querySelector(`[data-msg-id="${CSS.escape(m.id)}"]`)) return; // dedupe (REST refresh echoes)
    thread.insertAdjacentHTML('beforeend', liveMsgBubble(m));
    scrollLiveThread(thread);
}

function onLiveTyping(raw) {
    const t = liveMsg(raw);
    const thread = liveThread();
    if (!thread) return;
    const mine = String(t.senderId).toLowerCase() === String(state.user?.adminId || '').toLowerCase();
    if (mine) return; // the admin SPA does not broadcast typing
    let el = document.getElementById('wsTypingLine');
    if (!el) {
        el = document.createElement('div');
        el.id = 'wsTypingLine';
        el.style.cssText = 'font-size:11.5px;color:var(--text-muted);font-style:italic;padding:2px 2px 6px';
        thread.appendChild(el);
    }
    if (disputeChat.typingTimer) { clearTimeout(disputeChat.typingTimer); disputeChat.typingTimer = null; }
    if (!t.isTyping) {
        el.remove();
        return;
    }
    el.textContent = '… a party is typing';
    scrollLiveThread(thread);
    disputeChat.typingTimer = setTimeout(() => { el.remove(); disputeChat.typingTimer = null; }, 4000);
}

function onLiveLocked(raw) {
    const l = liveMsg(raw);
    if (l.disputeId && l.disputeId !== disputeChat.disputeId) return;
    const thread = liveThread();
    if (!thread) return;
    if (!document.getElementById('wsLockedBanner')) {
        const banner = document.createElement('div');
        banner.id = 'wsLockedBanner';
        banner.style.cssText = 'font-size:12px;color:#ef4444;font-weight:600;padding:4px 2px 8px';
        banner.textContent = '🔒 Chat locked — this dispute has been resolved and is read-only.';
        thread.insertAdjacentElement('afterbegin', banner);
    }
    const box = document.getElementById('disputeReplyText');
    if (box) box.disabled = true;
    const sendBtn = document.querySelector('#disputeWorkspaceModal .modal-actions button, #disputeWorkspaceModal button[onclick*="sendDisputeMessage"]');
    if (sendBtn) sendBtn.disabled = true;
    // Reflect the terminal status (composer disappears server-side too).
    refreshDisputeWorkspace(disputeChat.disputeId);
}

function onLiveFlagged(raw) {
    const thread = liveThread();
    if (!thread) return;
    const id = raw.messageId ?? raw.MessageId ?? null;
    const reason = raw.flaggedReason ?? raw.FlaggedReason ?? '';
    // The flagged bubble itself already shows the ⚑ reason (NewMessage carries flagged=true),
    // so a separate banner is only needed if that bubble was dropped.
    if (id && !thread.querySelector(`[data-msg-id="${CSS.escape(id)}"]`)) {
        const note = document.createElement('div');
        note.style.cssText = 'font-size:11px;color:#ef4444;padding:2px 2px 6px';
        note.textContent = `⚑ A message was flagged by moderation${reason ? ': ' + reason : ''}.`;
        thread.appendChild(note);
        scrollLiveThread(thread);
    }
}

// R1: broadcast admin typing to the parties (throttled, cleared on idle). The
// parties' web/mobile clients render it as a "PayGuard is typing…" line.
function attachWorkspaceTyping() {
    const box = document.getElementById('disputeReplyText');
    if (!box) return;
    let last = 0;
    let timer = null;
    box.addEventListener('input', () => {
        if (!disputeChat.live || !disputeChat.hub || !disputeChat.disputeId) return;
        const now = Date.now();
        if (now - last > 2500) {
            last = now;
            disputeChat.hub.invoke('Typing', disputeChat.disputeId, true).catch(() => {});
        }
        if (timer) clearTimeout(timer);
        timer = setTimeout(() => {
            if (disputeChat.hub && disputeChat.disputeId) {
                disputeChat.hub.invoke('Typing', disputeChat.disputeId, false).catch(() => {});
            }
        }, 3000);
    });
}

// ── Assign admin (self-assign) ─────────────────────────
function openAssignDisputeModal(id) {
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal" style="width:520px">
            <h3>Assign Dispute</h3>
            <p class="text-muted" style="font-size:13px;margin:-6px 0 16px;text-align:center">Assign the dispute to yourself (or another admin id) so it appears in that admin's queue.</p>
            <div class="form-group">
                <label>Admin ID</label>
                <input id="assignAdminId" type="text" placeholder="Paste an admin user id..." style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
            </div>
            <div class="modal-actions">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Cancel</button>
                <button class="btn btn-primary" onclick="submitAssignDispute('${id}')">Assign</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

async function submitAssignDispute(id) {
    const adminId = (document.getElementById('assignAdminId')?.value || '').trim();
    if (!adminId) { toast('Enter an admin user id', 'warning'); return; }
    if (!/^[0-9a-fA-F-]{36}$/.test(adminId)) { toast('That does not look like a valid GUID admin id', 'warning'); return; }
    const res = await apiPost(`/disputes/${id}/assign`, { AdminId: adminId });
    if (res) { toast('Dispute assigned', 'success'); document.querySelector('.modal-overlay')?.remove(); await refreshDisputeWorkspace(id); loadDisputes(); }
}

// ── Per-dispute audit trail ────────────────────────────
async function openDisputeAudit(id) {
    const timeline = await apiGet(`/disputes/${id}/audit`);
    const items = Array.isArray(timeline) ? timeline : [];
    const rows = items.length === 0
        ? '<p class="text-muted" style="font-size:13px;text-align:center;padding:24px">No audit entries yet.</p>'
        : items.map(t => {
            const color = t.eventType === 'DisputeResolved' ? 'green' : t.eventType === 'ResolutionRejected' ? 'red' : t.eventType === 'ResolutionExecuted' ? 'purple' : t.eventType === 'ResolutionApproved' ? 'yellow' : 'blue';
            return `<div style="display:flex;gap:10px;padding:8px 0;border-bottom:1px solid var(--border);font-size:13px">` +
                `<div style="flex:0 0 150px;white-space:nowrap" class="text-muted" title="${t.timestamp ? new Date(t.timestamp).toLocaleString() : ''}">${t.timestamp ? new Date(t.timestamp).toLocaleString() : '-'}</div>` +
                `<div style="flex:0 0 170px"><span class="badge badge-${color}">${escapeHtml(t.eventType)}</span></div>` +
                `<div style="flex:1;word-break:break-word">${escapeHtml(t.details)}</div>` +
                `</div>`;
        }).join('');

    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal" style="width:780px;max-width:95vw">
            <h3>Dispute Audit Trail</h3>
            <p class="text-muted" style="font-size:12px;margin:-6px 0 12px">Evidence submissions, messages, resolution proposals and approvals — chronological.</p>
            <div style="max-height:60vh;overflow-y:auto">${rows}</div>
            <div class="modal-actions"><button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Close</button></div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

// ── Settle bond (automated — locates the placed bond hold) ──
function openSettleBondModal(id) {
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal" style="width:560px">
            <h3>Settle Dispute Bond</h3>
            <p class="text-muted" style="font-size:13px;margin:-6px 0 16px;text-align:center">The bond placed on the disputant at dispute-open will be located automatically from the payment outbox and either slashed (frivolous dispute, 30% to treasury) or released back to the disputant. Leave the fields blank for the automated path.</p>
            <div class="form-group">
                <label>Manual bond hold id (optional — override)</label>
                <input id="settleBondHoldId" type="text" placeholder="Leave blank to auto-locate" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
            </div>
            <div class="form-group" style="margin-top:10px">
                <label>Manual bond amount (minor units — optional)</label>
                <input id="settleBondAmount" type="number" min="0" placeholder="0" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
            </div>
            <div class="modal-actions">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Cancel</button>
                <button class="btn btn-warning" onclick="submitSettleBond('${id}')">Settle bond</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

async function submitSettleBond(id) {
    const holdId = (document.getElementById('settleBondHoldId')?.value || '').trim();
    const amount = parseInt(document.getElementById('settleBondAmount')?.value || '0', 10);
    const body = holdId && amount > 0 ? { BondHoldId: holdId, BondAmountMinor: amount } : {};
    const res = await apiPost(`/reconciliation/disputes/${id}/settle-bond`, body);
    if (res) { toast('Bond settlement enqueued', 'success'); document.querySelector('.modal-overlay')?.remove(); await refreshDisputeWorkspace(id); }
}

// ── Rule modal (money-moving + dual control) ────────────
const RULE_RUBRIC_ITEMS = [
    { key: 'DeliveryProof', label: 'Delivery / tracking proof reviewed' },
    { key: 'ItemCondition', label: 'Item-condition evidence reviewed (photos/video)' },
    { key: 'Conversation', label: 'Buyer-seller conversation reviewed' },
    { key: 'PaymentVerification', label: 'Funding / payout records verified' },
    { key: 'PolicyApplied', label: 'Platform policy applied consistently' }
];

function openRuleDisputeModal(id) {
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal" style="width:680px">
            <h3>Rule on Dispute</h3>
            <p class="text-muted" style="font-size:13px;margin:-6px 0 4px;text-align:center">A ruling decides who gets the escrowed money. It applies only once the required number of distinct admins approve — 2 normally, 3 for high-value or escalated disputes.</p>
            <div style="display:flex;gap:10px;margin:12px 0">
                <div style="flex:1">
                    <label>Escrow outcome</label>
                    <select id="ruleType" onchange="toggleRuleSplit()" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
                        <option value="1">Release full escrow to seller</option>
                        <option value="0">Refund full escrow to buyer</option>
                        <option value="2">Split escrow (set %) — funds held pending manual payout</option>
                    </select>
                </div>
                <div style="flex:0 0 170px">
                    <label>Fault party</label>
                    <select id="ruleFault" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
                        <option value="0">Seller at fault</option>
                        <option value="1">Buyer at fault (remorse)</option>
                        <option value="2" selected>Indeterminate / no fault</option>
                    </select>
                </div>
                <div style="flex:0 0 190px">
                    <label>Severity</label>
                    <select id="ruleSeverity" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
                        <option value="0">Minor quality complaint</option>
                        <option value="1">Item not as described</option>
                        <option value="2">Non-delivery confirmed</option>
                        <option value="3">Confirmed fraud</option>
                    </select>
                </div>
            </div>
            <div id="ruleSplitRow" style="display:none;margin:10px 0 14px">
                <div style="display:flex;gap:12px;align-items:flex-end">
                    <div style="flex:1">
                        <label>Buyer gets (%)</label>
                        <input id="ruleBuyerPct" type="number" min="0" max="100" value="50" onchange="syncRuleSplit()" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
                    </div>
                    <div style="flex:1">
                        <label>Seller gets (%)</label>
                        <input id="ruleSellerPct" type="number" min="0" max="100" value="50" onchange="syncRuleSplit()" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text)">
                    </div>
                    <div style="flex:0 0 80px;padding-bottom:9px"><button class="btn btn-sm btn-outline" onclick="split50_50()" type="button">50/50</button></div>
                </div>
                <div id="ruleSplitWarn" class="text-muted" style="font-size:11.5px;margin-top:4px">Percentages must sum to 100. Split funds stay held in escrow — a two-legged manual payout is required after this ruling.</div>
            </div>
            <div class="form-group" style="margin-top:12px">
                <label>Written rationale (mandatory — min 20 characters)</label>
                <textarea id="ruleRationale" rows="3" placeholder="e.g. Delivery was confirmed by tracking at the buyer's address and the buyer did not present defect evidence, so the full escrow releases to the seller..." style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text);resize:vertical"></textarea>
            </div>
            <div style="margin-top:10px">
                <label style="font-size:12px;font-weight:600;color:var(--text-muted);display:block;margin-bottom:6px">Rubric — check what you reviewed (attached to the ruling record)</label>
                ${RULE_RUBRIC_ITEMS.map((r, i) => `<label style="display:flex;align-items:center;gap:7px;font-size:12.5px;padding:2px 0;color:var(--text)"><input type="checkbox" id="rubric_${r.key}" value="1"> ${r.label}</label>`).join('')}
            </div>
            <div class="form-group" style="margin-top:12px">
                <label>Admin notes (visible to both parties)</label>
                <textarea id="ruleNotes" rows="2" placeholder="Optional context for the parties..." style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text);resize:vertical"></textarea>
            </div>
            <div class="modal-actions">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Cancel</button>
                <button class="btn btn-primary" onclick="submitRuleDispute('${id}')">Propose ruling</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

function toggleRuleSplit() {
    const split = (document.getElementById('ruleType')?.value || '1') === '2';
    document.getElementById('ruleSplitRow').style.display = split ? 'flex' : 'none';
}

function syncRuleSplit() {
    const b = parseInt(document.getElementById('ruleBuyerPct')?.value || '50', 10);
    const s = 100 - b;
    document.getElementById('ruleSellerPct').value = (s >= 0 && s <= 100) ? s : 0;
}

function split50_50() {
    document.getElementById('ruleBuyerPct').value = 50;
    document.getElementById('ruleSellerPct').value = 50;
}

async function submitRuleDispute(id) {
    const resolution = (document.getElementById('ruleRationale')?.value || '').trim();
    if (resolution.length < 20) { toast('Write a full rationale (min 20 characters) before ruling', 'warning'); return; }
    const type = parseInt(document.getElementById('ruleType')?.value || '1', 10);
    let buyerBps = null, sellerBps = null, rubric = null;
    if (type === 2) {
        const b = parseInt(document.getElementById('ruleBuyerPct')?.value || '50', 10);
        const s = parseInt(document.getElementById('ruleSellerPct')?.value || '50', 10);
        if (b + s !== 100) { toast('Split percentages must sum to 100', 'warning'); return; }
        buyerBps = b * 100; sellerBps = s * 100;
    }
    const rubricChecked = RULE_RUBRIC_ITEMS.filter(r => document.getElementById(`rubric_${r.key}`)?.checked);
    if (rubricChecked.length) {
        rubric = JSON.stringify(Object.fromEntries(rubricChecked.map(r => [r.label, 'Reviewed'])));
    }
    // AdminApi binds these positional-record DTOs case-sensitively with enums as numbers.
    const payload = {
        Resolution: resolution,
        Severity: parseInt(document.getElementById('ruleSeverity')?.value || '0', 10),
        FaultParty: parseInt(document.getElementById('ruleFault')?.value || '2', 10),
        ResolutionType: type,
        BuyerBps: buyerBps,
        SellerBps: sellerBps,
        RubricJson: rubric,
        AdminNotes: (document.getElementById('ruleNotes')?.value || '').trim() || null
    };
    const res = await apiRequest('POST', `${API_BASE}/rulings/disputes/${id}`, payload);
    if (!res) return;
    document.querySelector('.modal-overlay')?.remove();
    if (res.disputeId) {
        toast(res.manualStep ? `Ruling applied — ${res.manualStep}` : 'Ruling applied — escrow money moved', 'success', auditToastAction(id));
    } else if (res.id) {
        const needed = Math.max(0, (res.requiredApprovals || 2) - (res.approvalCount || 1));
        toast(`Ruling proposed — ${needed} more approval${needed === 1 ? '' : 's'} required before it applies`, 'info');
    }
    await refreshDisputeWorkspace(id);
    loadDisputes();
}

async function verifyEvidence(disputeId, evidenceId) {
    const res = await apiRequest('GET', `${API_BASE}/disputes/${disputeId}/evidence/${evidenceId}/verify`);
    if (!res) return;
    const slot = document.getElementById(`evVerify_${evidenceId}`);
    if (res.verified) {
        const msg = `Hash verified ✓ — content matches the recorded sha256` + (res.anchored ? ' and the anchored merkle root' : '');
        toast(msg, 'success');
        if (slot) slot.innerHTML = `<div style="font-size:11px;color:#16a34a;margin-top:4px">${msg}</div>`;
    } else {
        const why = res.anchored && !res.anchorOk ? 'the record no longer matches the anchored merkle root'
            : !res.contentOk && res.computedHash ? 'content hash mismatch — the stored file differs from what was submitted'
            : res.detail || 'verification failed';
        toast('Verification failed — ' + why, 'error');
        if (slot) slot.innerHTML = `<div style="font-size:11px;color:#ef4444;margin-top:4px">Verification failed — ${escapeHtml(why)}</div>`;
    }
}

async function confirmRuling(rulingId, disputeId) {
    if (!confirm('Confirm this ruling? Once the required number of distinct admins have approved it, the dispute is resolved and the escrowed money is moved.')) return;
    const res = await apiRequest('POST', `${API_BASE}/rulings/${rulingId}/confirm`, {});
    if (!res) return;
    toast(res.manualStep ? `Ruling confirmed — ${res.manualStep}` : 'Ruling confirmed — escrow moved and dispute resolved', 'success', disputeId ? auditToastAction(disputeId) : undefined);
    if (state.openDisputeId) await refreshDisputeWorkspace(state.openDisputeId);
    loadDisputes();
}

async function rejectRuling(rulingId, disputeId) {
    const note = prompt('Reason for rejecting/withdrawing this ruling (optional):');
    if (note === null) return;
    const res = await apiRequest('POST', `${API_BASE}/rulings/${rulingId}/reject`, { Note: note || null });
    if (!res) return;
    toast('Ruling rejected / withdrawn', 'success', disputeId ? auditToastAction(disputeId) : undefined);
    if (state.openDisputeId) await refreshDisputeWorkspace(state.openDisputeId);
    loadDisputes();
}

// ── Dismiss modal ────────────────────────────────────
function openDismissDisputeModal(id) {
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal" style="width:540px">
            <h3>Dismiss Dispute</h3>
            <p class="text-muted" style="font-size:13px;margin:-6px 0 16px;text-align:center">Dismissing closes the dispute without assigning fault to either party.</p>
            <div class="form-group">
                <label>Dismissal reason</label>
                <textarea id="dismissReason" rows="2" placeholder="e.g. Buyer and seller reached a private agreement and requested closure..." style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text);resize:vertical"></textarea>
            </div>
            <div class="form-group" style="margin-top:12px">
                <label>Admin notes</label>
                <textarea id="dismissNotes" rows="2" placeholder="Optional context..." style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text);resize:vertical"></textarea>
            </div>
            <div class="modal-actions">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Cancel</button>
                <button class="btn btn-danger" onclick="submitDismissDispute('${id}')">Dismiss dispute</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

async function submitDismissDispute(id) {
    const reason = (document.getElementById('dismissReason')?.value || '').trim();
    if (!reason) { toast('Enter a dismissal reason first', 'warning'); return; }
    // AdminApi binds these positional-record DTOs case-sensitively — payload keys must be PascalCase.
    const res = await apiPost(`/disputes/${id}/dismiss`, {
        Reason: reason,
        AdminNotes: (document.getElementById('dismissNotes')?.value || '').trim() || null
    });
    if (!res) return;
    toast('Dispute dismissed', 'success', auditToastAction(id));
    document.querySelector('.modal-overlay')?.remove();
    await refreshDisputeWorkspace(id);
    loadDisputes();
}

// ── Escalate modal (G11: raises the case to the SENIOR review tier — final rulings) ──
function openEscalateDisputeModal(id) {
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal" style="width:540px">
            <h3>Escalate to Senior Review</h3>
            <p class="text-muted" style="font-size:13px;margin:-6px 0 16px;text-align:center">Raises this dispute to the <strong>senior review tier</strong>: the dispute is stamped Escalated, only senior admins (SuperAdmin) can then rule on it, a 3-approval quorum applies, and the next ruling is <strong>final — no appeal window</strong>. Use this for genuinely hard or high-stakes cases.</p>
            <div class="form-group">
                <label>Escalation notes</label>
                <textarea id="escalateNotes" rows="3" placeholder="Why does this need the senior tier?" style="width:100%;padding:9px 11px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);color:var(--text);resize:vertical"></textarea>
            </div>
            <div class="modal-actions">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Cancel</button>
                <button class="btn btn-warning" onclick="submitEscalateDispute('${id}')">Escalate to senior review</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

async function submitEscalateDispute(id) {
    const notes = (document.getElementById('escalateNotes')?.value || '').trim() || null;
    // AdminApi binds these positional-record DTOs case-sensitively — payload keys must be PascalCase.
    const res = await apiPost(`/disputes/${id}/escalate`, { Notes: notes });
    if (!res) return;
    toast('Dispute escalated to the senior review tier', 'success', auditToastAction(id));
    document.querySelector('.modal-overlay')?.remove();
    await refreshDisputeWorkspace(id);
    loadDisputes();
}

function money(n) {
    const v = Number(n || 0);
    return '₦' + v.toLocaleString(undefined, { maximumFractionDigits: 2 });
}

// ── Payments ──────────────────────────────────────────
async function loadPayments() {
    const main = document.getElementById('mainContent');
    const headerHtml = '<div class="section-header"><h2>Payments</h2></div>';
    main.innerHTML = headerHtml + '<div class="loading"><div class="spinner"></div></div>';

    const res = await apiGet(`/payments?page=${state.page}&pageSize=${state.pageSize}`);
    if (!res) { main.innerHTML = headerHtml + '<p>Failed to load payments</p>'; return; }

    state.totalCount = res.totalCount || 0;
    const items = res.items || [];
    const rows = items.map(p => `
        <tr>
            <td>${escapeHtml(p.reference || p.id)}</td>
            <td>₦${Number(p.amount).toLocaleString()}</td>
            <td>${escapeHtml(p.currency || 'NGN')}</td>
            <td><span class="badge badge-${p.status === 'Success' ? 'green' : p.status === 'Pending' ? 'yellow' : 'red'}">${p.status}</span></td>
            <td>${p.createdAt ? new Date(p.createdAt).toLocaleDateString() : '-'}</td>
        </tr>`).join('');

    main.innerHTML = headerHtml + `
        <div class="table-container">
            <table>
                <thead><tr><th>Reference</th><th>Amount</th><th>Currency</th><th>Status</th><th>Date</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`;
}

// ── Payment Ops Dashboard (§11.4) ────────────────────
let paymentOpsTab = 'operations';

async function loadPaymentOps() {
    const main = document.getElementById('mainContent');
    main.innerHTML = `
        <div class="section-header"><h2>Payment Operations</h2>
            <p class="section-subtitle">Outbox operations against the payment provider — retry failures and review anomalies (spec §9/§10).</p>
        </div>
        <div style="display:flex;gap:8px;margin-bottom:16px">
            <button class="btn btn-sm ${paymentOpsTab === 'operations' ? 'btn-primary' : 'btn-outline'}" onclick="paymentOpsTab='operations';loadPaymentOps()">Operations</button>
            <button class="btn btn-sm ${paymentOpsTab === 'anomalies' ? 'btn-primary' : 'btn-outline'}" onclick="paymentOpsTab='anomalies';loadPaymentOps()">Reconciliation Anomalies</button>
        </div>
        <div id="paymentOpsContent"><div class="loading"><div class="spinner"></div></div></div>`;

    if (paymentOpsTab === 'anomalies') {
        await loadReconciliationAnomalies();
        return;
    }
    await loadPaymentOpsTable();
}

async function loadPaymentOpsTable() {
    const el = document.getElementById('paymentOpsContent');
    if (!el) return;

    const [health, list] = await Promise.all([
        apiGet('/payment-ops/health'),
        apiGet(`/payment-ops/operations?page=${state.page}&pageSize=${state.pageSize}`),
    ]);

    const byStatus = (health?.byStatus || []).reduce((m, s) => { m[s.status] = s.count; return m; }, {});
    const failed = byStatus['Failed'] || 0;
    const pending = byStatus['Pending'] || 0;
    const submitted = byStatus['Submitted'] || 0;
    const confirmed = byStatus['Confirmed'] || 0;
    const stale = health?.staleSubmittedCount || 0;

    const items = list?.items || [];
    state.totalCount = list?.total || 0;

    const rows = items.length === 0
        ? '<tr><td colspan="7" style="text-align:center;padding:32px;color:var(--text-muted)">No payment operations</td></tr>'
        : items.map(op => {
            const opLabel = op.opType || '—';
            const statusColor = op.status === 'Confirmed' ? 'green' : op.status === 'Pending' ? 'yellow' : op.status === 'Submitted' ? 'yellow' : 'red';
            return `<tr>
                <td style="white-space:nowrap"><code style="font-size:11px">${shortId(op.id)}</code></td>
                <td>${op.disputeId ? '<span class="badge badge-purple">Dispute</span>' : '<span class="badge badge-blue">Deal</span>'}</td>
                <td>${opLabel}</td>
                <td><span class="badge badge-${statusColor}">${op.status}</span></td>
                <td class="text-muted" style="font-size:11px">${op.providerReference || '—'}</td>
                <td class="${op.attemptCount >= 5 ? 'text-danger' : 'text-muted'}" style="font-size:12px">${op.attemptCount}</td>
                <td>
                    <button class="btn btn-sm btn-outline" onclick="showPaymentOpDetail('${op.id}')">Detail</button>
                    ${op.status === 'Failed' ? `<button class="btn btn-sm btn-warning" onclick="retryPaymentOp('${op.id}')">Retry</button>` : ''}
                </td>
            </tr>`;
        }).join('');

    el.innerHTML = `
        <div style="display:flex;gap:12px;flex-wrap:wrap;margin-bottom:14px">
            <div class="stat-card" style="padding:12px 16px;min-width:110px"><div style="font-size:11px;color:var(--text-muted)">Pending</div><div style="font-size:20px;font-weight:700">${pending}</div></div>
            <div class="stat-card" style="padding:12px 16px;min-width:110px"><div style="font-size:11px;color:var(--text-muted)">In Flight</div><div style="font-size:20px;font-weight:700">${submitted}</div></div>
            <div class="stat-card" style="padding:12px 16px;min-width:110px"><div style="font-size:11px;color:var(--text-muted)">Confirmed</div><div style="font-size:20px;font-weight:700">${confirmed}</div></div>
            <div class="stat-card" style="padding:12px 16px;min-width:110px;${failed ? 'background:rgba(239,68,68,0.08);border-color:rgba(239,68,68,0.4)' : ''}"><div style="font-size:11px;color:${failed ? '#ef4444' : 'var(--text-muted)'}">Failed</div><div style="font-size:20px;font-weight:700;color:${failed ? '#ef4444' : ''}">${failed}</div></div>
            <div class="stat-card" style="padding:12px 16px;min-width:140px;${stale ? 'background:rgba(239,68,68,0.08);border-color:rgba(239,68,68,0.4)' : ''}"><div style="font-size:11px;color:var(--text-muted)">Stale Submitted (30m+)</div><div style="font-size:20px;font-weight:700;color:${stale ? '#ef4444' : ''}">${stale}</div></div>
        </div>
        <div class="table-container"><table>
            <thead><tr><th>ID</th><th>Scope</th><th>Op Type</th><th>Status</th><th>Provider Ref</th><th>Attempts</th><th></th></tr></thead>
            <tbody>${rows}</tbody>
        </table></div>
        ${renderPagination()}`;
}

async function showPaymentOpDetail(id) {
    const op = await apiGet(`/payment-ops/operations/${id}`);
    if (!op) return;
    let payload = '';
    try { payload = JSON.stringify(JSON.parse(op.payloadJson || '{}'), null, 2); } catch { payload = op.payloadJson || ''; }
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    const body = '<h3>Payment Operation</h3>'
        + wsFieldRow('ID', `<code style="font-size:11px">${op.id}</code>`)
        + wsFieldRow('Type', op.opType)
        + wsFieldRow('Status', `<span class="badge badge-${op.status === 'Confirmed' ? 'green' : op.status === 'Failed' ? 'red' : 'yellow'}">${op.status}</span>`)
        + wsFieldRow('Transaction', `<code style="font-size:11px">${op.transactionId}</code>`)
        + (op.disputeId ? wsFieldRow('Dispute', `<code style="font-size:11px">${op.disputeId}</code>`) : '')
        + wsFieldRow('Attempts', String(op.attemptCount))
        + wsFieldRow('Provider Ref', op.providerReference || '—')
        + wsFieldRow('Idempotency Key', `<code style="font-size:10px">${escapeHtml(op.idempotencyKey || '')}</code>`)
        + (op.lastError ? wsFieldRow('Last Error', `<span style="color:#ef4444">${escapeHtml(op.lastError)}</span>`) : '')
        + (op.submittedAt ? wsFieldRow('Submitted', new Date(op.submittedAt).toLocaleString()) : '')
        + (op.confirmedAt ? wsFieldRow('Confirmed', new Date(op.confirmedAt).toLocaleString()) : '')
        + (payload ? `<div style="margin-top:8px;font-weight:600;font-size:12px">Payload</div><pre style="white-space:pre-wrap;word-break:break-word;background:var(--bg-alt);padding:10px;border-radius:8px;font-size:11px;max-height:200px;overflow:auto">${escapeHtml(payload)}</pre>` : '')
        + '<div class="modal-actions"><button class="btn btn-outline" onclick="this.closest(\'.modal-overlay\').remove()">Close</button></div>';
    modal.innerHTML = `<div class="modal" style="max-width:680px">${body}</div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

async function retryPaymentOp(id) {
    const note = prompt('Justification for retrying this failed operation (min 10 chars):');
    if (note === null) return;
    if (note.trim().length < 10) { toast('A justification of at least 10 characters is required', 'warning'); return; }
    const res = await apiPost(`/payment-ops/operations/${id}/retry`, {});
    if (res) { toast('Operation reset to Pending for retry', 'success'); loadPaymentOps(); }
}

async function loadReconciliationAnomalies() {
    const el = document.getElementById('paymentOpsContent');
    if (!el) return;
    const anomalies = await apiGet('/reconciliation/anomalies?openOnly=true');
    const items = Array.isArray(anomalies) ? anomalies : [];

    const rows = items.length === 0
        ? '<tr><td colspan="5" style="text-align:center;padding:32px;color:var(--text-muted)">No open reconciliation anomalies — all clear.</td></tr>'
        : items.map(a => {
            let details = '—';
            try { details = JSON.stringify(JSON.parse(a.details || '{}')); } catch { details = a.details || '—'; }
            return `<tr>
                <td style="white-space:nowrap"><code style="font-size:11px">${shortId(a.id)}</code></td>
                <td><span class="badge badge-red">${escapeHtml(a.anomalyType)}</span></td>
                <td style="max-width:360px;word-break:break-word"><span class="text-muted" style="font-size:11px">${escapeHtml(details)}</span></td>
                <td style="white-space:nowrap">${a.transactionId ? shortId(a.transactionId) : '—'}${a.disputeId ? ' / ' + shortId(a.disputeId) : ''}</td>
                <td style="white-space:nowrap">${a.detectedAt ? new Date(a.detectedAt).toLocaleString() : '—'}</td>
                <td><button class="btn btn-sm btn-primary" onclick="resolveReconciliationAnomaly('${a.id}')">Resolve</button></td>
            </tr>`;
        }).join('');

    el.innerHTML = `<div class="table-container"><table>
        <thead><tr><th>ID</th><th>Type</th><th>Details</th><th>Transaction / Dispute</th><th>Detected</th><th></th></tr></thead>
        <tbody>${rows}</tbody>
    </table></div>`;
}

async function resolveReconciliationAnomaly(id) {
    if (!confirm('Mark this anomaly as resolved after investigating? This records the resolution and hides it from the open queue.')) return;
    const res = await apiPost(`/reconciliation/anomalies/${id}/resolve`, {});
    if (res) { toast('Anomaly resolved', 'success'); loadReconciliationAnomalies(); }
}

// ── Audit Logs ────────────────────────────────────────
async function loadAuditLogs() {
    const main = document.getElementById('mainContent');
    main.innerHTML = `
        <div class="section-header"><h2>Audit Logs</h2>
            <p class="section-subtitle">Append-only trail with SHA-256 hash chaining. Records can never be edited or deleted.</p>
        </div>
        <div id="auditTools"></div>
        <div class="filter-bar" style="display:flex;flex-wrap:wrap;gap:8px;align-items:center;margin-bottom:16px;padding:12px;background:var(--bg-alt);border-radius:10px;">
            <input type="text" id="auditSearch" placeholder="Search actioned by, action, entity..." value="${escapeHtml(state.auditSearch || '')}"
                style="flex:1;min-width:180px;padding:8px 12px;border:1px solid var(--border);border-radius:8px;font-size:13px;" />
            <select id="auditActorType" style="padding:8px 12px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);">
                <option value="">All sources</option>
                <option value="Admin" ${state.auditActorType === 'Admin' ? 'selected' : ''}>Admin</option>
                <option value="User" ${state.auditActorType === 'User' ? 'selected' : ''}>User</option>
            </select>
            <select id="auditEntityType" style="padding:8px 12px;border:1px solid var(--border);border-radius:8px;font-size:13px;background:var(--bg);">
                <option value="">All entities</option>
                <option value="Transaction" ${state.auditEntityType === 'Transaction' ? 'selected' : ''}>Transaction</option>
                <option value="Payment" ${state.auditEntityType === 'Payment' ? 'selected' : ''}>Payment</option>
                <option value="ApplicationUser" ${state.auditEntityType === 'ApplicationUser' ? 'selected' : ''}>User</option>
                <option value="KYCDocument" ${state.auditEntityType === 'KYCDocument' ? 'selected' : ''}>KYC</option>
                <option value="Dispute" ${state.auditEntityType === 'Dispute' ? 'selected' : ''}>Dispute</option>
                <option value="SystemConfiguration" ${state.auditEntityType === 'SystemConfiguration' ? 'selected' : ''}>Config</option>
                <option value="Lockdown" ${state.auditEntityType === 'Lockdown' ? 'selected' : ''}>Lockdown</option>
                <option value="Mock" ${state.auditEntityType === 'Mock' ? 'selected' : ''}>Mock</option>
                <option value="Adapter" ${state.auditEntityType === 'Adapter' ? 'selected' : ''}>Adapter</option>
            </select>
            <input type="text" id="auditFromDate" placeholder="From date (e.g. 2026-01-01)" value="${state.auditFromDate || ''}"
                style="width:150px;padding:8px 12px;border:1px solid var(--border);border-radius:8px;font-size:13px;" />
            <input type="text" id="auditToDate" placeholder="To date" value="${state.auditToDate || ''}"
                style="width:130px;padding:8px 12px;border:1px solid var(--border);border-radius:8px;font-size:13px;" />
            <button onclick="applyAuditFilters()" class="btn btn-primary" style="padding:8px 16px;border-radius:8px;font-size:13px;">Search</button>
            <button onclick="clearAuditFilters()" class="btn btn-secondary" style="padding:8px 16px;border-radius:8px;font-size:13px;">Clear</button>
        </div>
        <div id="auditResults"><div class="loading"><div class="spinner"></div></div></div>`;

    await Promise.all([fetchAuditLogs(), loadAuditTools()]);
}

async function loadAuditTools() {
    const el = document.getElementById('auditTools');
    if (!el) return;

    const [retention, verify] = await Promise.all([
        apiGet('/audit-logs/retention'),
        apiGet('/audit-logs/verify-chain'),
    ]);

    const retentionHtml = retention
        ? `<div class="stat-card" style="padding:14px;min-width:200px">
            <div class="stat-label">Retention Window</div>
            <div class="stat-value" style="font-size:18px">${retention.retentionDays} days</div>
            <div class="stat-sub">Records outside window: <b>${retention.outsideRetentionCount}</b> of ${retention.totalRecords} total</div>
           </div>`
        : '';

    const verifyHtml = verify
        ? `<div class="stat-card" id="auditVerifyCard" style="padding:14px;min-width:200px">
            <div class="stat-label">Hash-Chain Integrity</div>
            <div class="stat-value" id="auditVerifyValue" style="font-size:18px;color:${verify.isValid ? 'var(--success)' : 'var(--danger)'};display:flex;align-items:center;gap:6px">
                ${verify.isValid
                    ? '<svg viewBox="0 0 24 24" style="width:16px;height:16px;fill:none;stroke:var(--success);stroke-width:2.5;stroke-linecap:round;stroke-linejoin:round;flex-shrink:0"><circle cx="12" cy="12" r="10"/><polyline points="8.5 12.5 11 15 16 9"/></svg> Verified'
                    : '<svg viewBox="0 0 24 24" style="width:16px;height:16px;fill:none;stroke:var(--danger);stroke-width:2.5;stroke-linecap:round;stroke-linejoin:round;flex-shrink:0"><circle cx="12" cy="12" r="10"/><line x1="15" y1="9" x2="9" y2="15"/><line x1="9" y1="9" x2="15" y2="15"/></svg> MISMATCH'}
            </div>
            <div class="stat-sub" id="auditVerifySub">${verify.verifiedRecords}/${verify.totalRecords} records verified</div>
           </div>`
        : '';

    el.innerHTML = `
        <div class="stats-grid" style="grid-template-columns:repeat(auto-fill,minmax(200px,1fr));margin-bottom:16px">
            ${retentionHtml}${verifyHtml}
            <div class="stat-card" style="padding:14px;min-width:200px;display:flex;flex-direction:column;justify-content:center;gap:8px">
                <button class="btn btn-primary btn-sm" onclick="exportAuditLogs()" style="justify-content:center">
                    <svg viewBox="0 0 24 24" style="width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round;margin-right:6px"><path d="M21 15v4a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2v-4"/><polyline points="7 10 12 15 17 10"/><line x1="12" y1="15" x2="12" y2="3"/></svg>Export signed extract
                </button>
                <button class="btn btn-outline btn-sm" onclick="openAuditExportVerify()" style="justify-content:center">
                    <svg viewBox="0 0 24 24" style="width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round;margin-right:6px"><circle cx="11" cy="11" r="8"/><line x1="21" y1="21" x2="16.65" y2="16.65"/></svg>Verify exported extract
                </button>
                <button class="btn btn-outline btn-sm" onclick="reVerifyAuditChain()" style="justify-content:center">
                    <svg viewBox="0 0 24 24" style="width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round;margin-right:6px"><polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/></svg>Re-verify chain
                </button>
            </div>
        </div>`;
}

async function exportAuditLogs() {
    toast('Generating signed audit export...', 'info');
    const data = await apiGet('/audit-logs/export');
    if (!data) { toast('Export failed', 'error'); return; }

    if (data.chainVerification && !data.chainVerification.isValid) {
        toast(`Chain has ${data.chainVerification.mismatchedRecords} mismatch(es) — investigate before relying on export`, 'error');
    }

    const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
    const url = URL.createObjectURL(blob);
    const a = document.createElement('a');
    a.href = url;
    a.download = `${data.exportId || 'audit-export'}.json`;
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
    state.lastAuditExport = { exportId: data.exportId, manifestHash: data.manifestHash, signature: data.signature };
    toast(`Exported ${data.recordCount} records (${data.signatureAlgorithm})`, 'success');
}

async function reVerifyAuditChain() {
    toast('Re-verifying hash chain...', 'info');
    const result = await apiGet('/audit-logs/verify-chain');
    if (!result) { toast('Verification failed', 'error'); return; }
    const valueEl = document.getElementById('auditVerifyValue');
    if (valueEl) {
        valueEl.style.color = result.isValid ? 'var(--success)' : 'var(--danger)';
        valueEl.innerHTML = result.isValid
            ? '<svg viewBox="0 0 24 24" style="width:16px;height:16px;fill:none;stroke:var(--success);stroke-width:2.5;stroke-linecap:round;stroke-linejoin:round;flex-shrink:0"><circle cx="12" cy="12" r="10"/><polyline points="8.5 12.5 11 15 16 9"/></svg> Verified'
            : '<svg viewBox="0 0 24 24" style="width:16px;height:16px;fill:none;stroke:var(--danger);stroke-width:2.5;stroke-linecap:round;stroke-linejoin:round;flex-shrink:0"><circle cx="12" cy="12" r="10"/><line x1="15" y1="9" x2="9" y2="15"/><line x1="9" y1="9" x2="15" y2="15"/></svg> MISMATCH';
    }
    const subEl = document.getElementById('auditVerifySub');
    if (subEl) subEl.textContent = `${result.verifiedRecords}/${result.totalRecords} records verified`;
    if (result.isValid) toast(`Chain verified: ${result.verifiedRecords}/${result.totalRecords} records`, 'success');
    else toast(`MISMATCH: ${result.mismatchedRecords} record(s) failed verification`, 'error');
}

async function openAuditExportVerify() {
    if (document.getElementById('verifyManifestHash')) return; // avoid stacking duplicate modals
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal" style="max-width:660px">
            <h3 style="margin-bottom:4px">Verify Exported Audit Extract</h3>
            <p class="text-muted" style="font-size:13px;margin-bottom:16px">
                Paste the manifest hash and signature from an exported audit JSON (or open the file directly).
                The server re-derives the HMAC signature from the manifest hash and confirms the extract was
                produced by this server and not tampered with.
            </p>
            <div style="margin-bottom:16px;display:flex;gap:8px;flex-wrap:wrap">
                <button class="btn btn-sm btn-outline" onclick="document.getElementById('auditExportFileInput').click()">
                    <svg viewBox="0 0 24 24" style="width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round;margin-right:6px;vertical-align:middle"><path d="M22 19a2 2 0 0 1-2 2H4a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h5l2 3h9a2 2 0 0 1 2 2z"/></svg>Open exported .json
                </button>
                ${state.lastAuditExport ? `<button class="btn btn-sm btn-outline" onclick="fillAuditExportFromLast()">
                    <svg viewBox="0 0 24 24" style="width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round;margin-right:6px;vertical-align:middle"><polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/></svg>Use last export
                </button>` : ''}
                <input type="file" id="auditExportFileInput" accept=".json,application/json" style="display:none" />
            </div>
            <div class="form-group">
                <label>Manifest Hash</label>
                <input type="text" id="verifyManifestHash" placeholder="Paste the manifestHash value..." style="font-family:monospace;font-size:12px" onkeydown="if(event.key==='Enter')verifyAuditExport()" />
            </div>
            <div class="form-group">
                <label>Signature</label>
                <input type="text" id="verifySignature" placeholder="Paste the signature value..." style="font-family:monospace;font-size:12px" onkeydown="if(event.key==='Enter')verifyAuditExport()" />
            </div>
            <div id="auditVerifyResult" style="display:none;margin-top:12px;padding:12px;border-radius:8px;font-size:13px"></div>
            <div class="modal-actions" style="margin-top:16px">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Close</button>
                <button class="btn btn-primary" id="verifyExportBtn" onclick="verifyAuditExport()">Verify signature</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', function (e) { if (e.target === modal) modal.remove(); });

    document.getElementById('auditExportFileInput').addEventListener('change', async (e) => {
        const file = e.target.files && e.target.files[0];
        e.target.value = '';
        if (!file) return;
        try {
            const parsed = JSON.parse(await file.text());
            if (parsed.manifestHash && parsed.signature) {
                document.getElementById('verifyManifestHash').value = parsed.manifestHash;
                document.getElementById('verifySignature').value = parsed.signature;
                const recCount = parsed.recordCount !== undefined ? ` · ${parsed.recordCount} records` : '';
                toast(`Loaded ${parsed.exportId || 'audit export'}${recCount}`, 'success');
            } else {
                toast('That JSON is not an audit export (missing manifestHash/signature)', 'error');
            }
        } catch {
            toast('Could not read that file as JSON', 'error');
        }
    });
}

function fillAuditExportFromLast() {
    const last = state.lastAuditExport;
    if (!last) return;
    const hashEl = document.getElementById('verifyManifestHash');
    const sigEl = document.getElementById('verifySignature');
    if (hashEl) hashEl.value = last.manifestHash;
    if (sigEl) sigEl.value = last.signature;
    toast(`Loaded last export (${last.exportId})`, 'success');
}

async function verifyAuditExport() {
    const hash = (document.getElementById('verifyManifestHash')?.value || '').trim();
    const sig = (document.getElementById('verifySignature')?.value || '').trim();
    if (!hash || !sig) {
        toast('Enter both the manifest hash and signature', 'error');
        return;
    }
    const btn = document.getElementById('verifyExportBtn');
    if (btn) { btn.disabled = true; btn.textContent = 'Verifying...'; }
    const res = await apiPost('/audit-logs/export/verify', { manifestHash: hash, signature: sig });
    const resultEl = document.getElementById('auditVerifyResult');
    if (resultEl) {
        resultEl.style.display = 'block';
        if (res) {
            const valid = res.isValid === true;
            resultEl.style.background = valid ? 'rgba(34,197,94,0.12)' : 'rgba(239,68,68,0.12)';
            resultEl.style.color = valid ? 'var(--success)' : 'var(--danger)';
            resultEl.style.border = `1px solid ${valid ? 'var(--success)' : 'var(--danger)'}`;
            resultEl.innerHTML = `<b>${valid ? '✓ Signature is valid' : '✗ Signature mismatch'}</b><br>${escapeHtml(res.message || '')}`;
            if (valid) toast('Export signature verified', 'success');
            else toast('Export signature verification failed', 'error');
        } else {
            resultEl.style.background = 'rgba(239,68,68,0.12)';
            resultEl.style.color = 'var(--danger)';
            resultEl.style.border = '1px solid var(--danger)';
            resultEl.textContent = 'Verification request failed — check server connectivity and try again.';
        }
    }
    if (btn) { btn.disabled = false; btn.textContent = 'Verify signature'; }
}

async function applyAuditFilters() {
    state.auditSearch = document.getElementById('auditSearch')?.value || '';
    state.auditActorType = document.getElementById('auditActorType')?.value || '';
    state.auditEntityType = document.getElementById('auditEntityType')?.value || '';
    state.auditFromDate = document.getElementById('auditFromDate')?.value || '';
    state.auditToDate = document.getElementById('auditToDate')?.value || '';
    state.page = 1;
    await fetchAuditLogs();
}

async function clearAuditFilters() {
    state.auditSearch = '';
    state.auditActorType = '';
    state.auditEntityType = '';
    state.auditFromDate = '';
    state.auditToDate = '';
    state.page = 1;
    await loadAuditLogs();
}

async function fetchAuditLogs() {
    const main = document.getElementById('mainContent');
    const ac = document.getElementById('auditResults') || main;
    const params = new URLSearchParams({ page: state.page, pageSize: state.pageSize });
    if (state.auditSearch) params.set('search', state.auditSearch);
    if (state.auditActorType) params.set('actorType', state.auditActorType);
    if (state.auditEntityType) params.set('entityType', state.auditEntityType);
    if (state.auditFromDate) params.set('fromDate', state.auditFromDate);
    if (state.auditToDate) params.set('toDate', state.auditToDate);

    const res = await apiGet(`/audit-logs?${params.toString()}`);
    if (!res) { ac.innerHTML = '<p>Failed to load audit logs</p>'; return; }

    state.totalCount = res.totalCount || 0;
    const items = res.items || [];
    const rows = items.map(l => `
        <tr>
            <td>${escapeHtml(l.adminName || l.userName || l.adminId || l.userId || '-')}</td>
            <td>${escapeHtml(l.action)}</td>
            <td>${escapeHtml(l.entityType)}</td>
            <td>${escapeHtml(l.entityId || '-')}</td>
            <td>${escapeHtml(l.actorType || l.source || (l.adminId ? 'Admin' : l.userId ? 'User' : '-'))}</td>
            <td>${l.createdAt ? new Date(l.createdAt).toLocaleString() : '-'}</td>
        </tr>`).join('');

    // Replace the auditResults div content (no innerHTML.replace on the whole main)
    ac.innerHTML = `
        <div class="table-container">
            <table>
                <thead><tr><th>Actioned by</th><th>Action</th><th>Entity</th><th>Entity ID</th><th>Source</th><th>Timestamp</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`;
}

// ── Configuration Governance (§13) ─────────────────────────────
let configData = [];
let configFilter = { category: '', search: '' };
const CONFIG_CATEGORIES = ['All', 'Money', 'Timing', 'BaaS', 'Identity', 'Fraud', 'Security', 'Notifications', 'FeatureFlags'];
const TIER_LABELS = { 1: 'Standard', 2: 'Sensitive', 3: 'Critical' };
const TIER_COLORS = { 1: 'var(--success)', 2: '#eab308', 3: 'var(--danger)' };

// Human-friendly display names — maps raw config keys to readable labels.
// Raw keys stay in the database; only the UI uses this mapping.
const CONFIG_DISPLAY_NAMES = {
    'BUYER_FEE_BPS': 'Buyer Fee',
    'SELLER_FEE_BPS': 'Seller Fee',
    'MIN_TRANSACTION_AMOUNT_KOBO': 'Minimum Transaction',
    'MAX_TRANSACTION_AMOUNT_KOBO': 'Maximum Transaction',
    'REFUND_POLICY_MATRIX': 'Refund Policy Rules',
    'PAYMENT_WINDOW_MINUTES': 'Payment Window',
    'INSPECTION_WINDOW_MIN_HOURS': 'Inspection Window (Min)',
    'INSPECTION_WINDOW_MAX_HOURS': 'Inspection Window (Max)',
    'INSPECTION_WINDOW_BY_CATEGORY': 'Inspection by Category',
    'AUTO_RELEASE_DAYS': 'Auto-Release Period',
    'DISPUTE_EVIDENCE_WINDOW_HOURS': 'Dispute Evidence Window',
    'DISPUTE_AUTO_ESCALATION_DAYS': 'Dispute Auto-Escalation',
    'APPEAL_WINDOW_HOURS': 'Appeal Window',
    'APPEAL_ELIGIBLE_MIN_KOBO': 'Appeal Minimum Amount',
    'PAYMENT_LINK_DEFAULT_EXPIRY_DAYS': 'Payment Link Expiry',
    'PENDING_PAYMENT_REMINDER_INTERVAL_HOURS': 'Payment Reminder Interval',
    'PROVIDER_PAYSTACK_ENABLED': 'Paystack Enabled',
    'PROVIDER_PAYSTACK_PRIORITY': 'Paystack Priority',
    'PROVIDER_ROUTING_MODE': 'Provider Routing Mode',
    'AUTO_FAILOVER_ERROR_RATE_THRESHOLD': 'Auto-Failover Error Threshold',
    'AUTO_FAILOVER_TIMEOUT_MS': 'Auto-Failover Timeout',
    'WEBHOOK_IDEMPOTENCY_TTL_HOURS': 'Webhook Idempotency Window',
    'OUTBOUND_RETRY_MAX_ATTEMPTS': 'Retry Max Attempts',
    'OUTBOUND_RETRY_BACKOFF_MS': 'Retry Backoff Delay',
    'IDENTITY_ACTIVE_VENDOR': 'Identity Vendor',
    'FACE_MATCH_CONFIDENCE_THRESHOLD': 'Face Match Threshold',
    'NAME_CROSS_MATCH_SIMILARITY_THRESHOLD': 'Name Match Threshold',
    'DOB_MISMATCH_HANDLING': 'DOB Mismatch Policy',
    'REGISTRATION_EXPIRY_DAYS': 'Registration Expiry',
    'FRAUD_AMOUNT_THRESHOLD_KOBO': 'Fraud Amount Threshold',
    'FRAUD_NEW_USER_POINTS': 'New User Risk Points',
    'FRAUD_VELOCITY_MAX_TXNS_PER_24H': 'Velocity Limit (24h)',
    'FRAUD_DEVIATION_MULTIPLIER': 'Deviation Multiplier',
    'FRAUD_LOW_RISK_MAX_SCORE': 'Low Risk Max Score',
    'FRAUD_MEDIUM_RISK_MAX_SCORE': 'Medium Risk Max Score',
    'FRAUD_HIGH_RISK_MAX_SCORE': 'High Risk Max Score',
    'FRAUD_TRUST_SCORE_WEIGHT': 'Trust Score Weight',
    'VPN_DETECTION_ENABLED': 'VPN Detection',
    'VPN_BLOCKING_MODE': 'VPN Blocking Mode',
    'JWT_EXPIRY_MINUTES': 'JWT Expiry',
    'REFRESH_TOKEN_LIFETIME_DAYS': 'Refresh Token Lifetime',
    'DEVICE_BINDING_REQUIRED': 'Device Binding',
    'MAKER_CHECKER_THRESHOLD_KOBO': 'Maker-Checker Threshold',
    'PASSWORD_MIN_LENGTH': 'Minimum Password Length',
    'PASSWORD_REQUIRE_SPECIAL_CHARS': 'Require Special Characters',
    'NOTIFICATION_SMS_ENABLED': 'SMS Notifications',
    'NOTIFICATION_EMAIL_ENABLED': 'Email Notifications',
    'NOTIFICATION_PUSH_ENABLED': 'Push Notifications',
    'DIGEST_FREQUENCY_HOURS': 'Digest Frequency',
    'mock.enabled': 'Mock Mode',
    'mock.default_buyer_email': 'Default Buyer Email',
    'mock.default_seller_email': 'Default Seller Email',
    'mock.default_amount': 'Default Amount',
    'mock.default_description': 'Default Description',
    'mock.default_rider_name': 'Default Rider Name',
    'mock.default_rider_phone': 'Default Rider Phone',
    'mock.step_delay_ms': 'Step Delay',
    'mock.auto_refresh': 'Auto Refresh',
};

// Friendly descriptions shown as subtitles under display names
const CONFIG_DESCRIPTIONS = {
    'BUYER_FEE_BPS': 'Percentage charged to buyers (basis points)',
    'SELLER_FEE_BPS': 'Percentage charged to sellers (basis points)',
    'MIN_TRANSACTION_AMOUNT_KOBO': 'Lowest allowed transaction in kobo',
    'MAX_TRANSACTION_AMOUNT_KOBO': 'Highest allowed transaction in kobo',
    'REFUND_POLICY_MATRIX': 'JSON rules for refund eligibility',
    'PAYMENT_WINDOW_MINUTES': 'Time limit for buyer to complete payment',
    'INSPECTION_WINDOW_MIN_HOURS': 'Minimum hours buyer has to inspect goods',
    'INSPECTION_WINDOW_MAX_HOURS': 'Maximum hours buyer has to inspect goods',
    'INSPECTION_WINDOW_BY_CATEGORY': 'Custom inspection windows per item category',
    'AUTO_RELEASE_DAYS': 'Days after which escrow auto-releases funds',
    'DISPUTE_EVIDENCE_WINDOW_HOURS': 'Time window to submit dispute evidence',
    'DISPUTE_AUTO_ESCALATION_DAYS': 'Days before unresolved disputes escalate',
    'APPEAL_WINDOW_HOURS': 'Time window to file an appeal after resolution',
    'APPEAL_ELIGIBLE_MIN_KOBO': 'Minimum transaction amount eligible for appeal',
    'PAYMENT_LINK_DEFAULT_EXPIRY_DAYS': 'Default expiry for payment links',
    'PENDING_PAYMENT_REMINDER_INTERVAL_HOURS': 'How often to remind about pending payments',
    'PROVIDER_PAYSTACK_ENABLED': 'Whether Paystack payment provider is active',
    'PROVIDER_PAYSTACK_PRIORITY': 'Priority ranking for Paystack routing',
    'PROVIDER_ROUTING_MODE': 'How payments are routed to providers',
    'AUTO_FAILOVER_ERROR_RATE_THRESHOLD': 'Error rate that triggers automatic failover',
    'AUTO_FAILOVER_TIMEOUT_MS': 'Provider timeout before failover kicks in',
    'WEBHOOK_IDEMPOTENCY_TTL_HOURS': 'How long webhook IDs are remembered',
    'OUTBOUND_RETRY_MAX_ATTEMPTS': 'Maximum retry attempts for failed outbound calls',
    'OUTBOUND_RETRY_BACKOFF_MS': 'Delay between retry attempts',
    'IDENTITY_ACTIVE_VENDOR': 'Active KYC/identity verification provider',
    'FACE_MATCH_CONFIDENCE_THRESHOLD': 'Minimum face match score to pass',
    'NAME_CROSS_MATCH_SIMILARITY_THRESHOLD': 'Minimum name similarity for cross-match',
    'DOB_MISMATCH_HANDLING': 'How to handle date of birth mismatches',
    'REGISTRATION_EXPIRY_DAYS': 'Days before unverified registrations expire',
    'FRAUD_AMOUNT_THRESHOLD_KOBO': 'Transaction amount triggering fraud review',
    'FRAUD_NEW_USER_POINTS': 'Risk points assigned to new users',
    'FRAUD_VELOCITY_MAX_TXNS_PER_24H': 'Max transactions per 24 hours before flagging',
    'FRAUD_DEVIATION_MULTIPLIER': 'Multiplier for detecting spending deviations',
    'FRAUD_LOW_RISK_MAX_SCORE': 'Score below which risk is considered low',
    'FRAUD_MEDIUM_RISK_MAX_SCORE': 'Score below which risk is considered medium',
    'FRAUD_HIGH_RISK_MAX_SCORE': 'Score below which risk is considered high',
    'FRAUD_TRUST_SCORE_WEIGHT': 'Weight of trust score in fraud calculation',
    'VPN_DETECTION_ENABLED': 'Detect VPN/proxy usage on transactions',
    'VPN_BLOCKING_MODE': 'How to handle detected VPN connections',
    'JWT_EXPIRY_MINUTES': 'Access token lifetime in minutes',
    'REFRESH_TOKEN_LIFETIME_DAYS': 'Refresh token lifetime in days',
    'DEVICE_BINDING_REQUIRED': 'Require device binding for user accounts',
    'MAKER_CHECKER_THRESHOLD_KOBO': 'Amount above which maker-checker approval is needed',
    'PASSWORD_MIN_LENGTH': 'Minimum required password length',
    'PASSWORD_REQUIRE_SPECIAL_CHARS': 'Require special characters in passwords',
    'NOTIFICATION_SMS_ENABLED': 'Enable SMS notifications',
    'NOTIFICATION_EMAIL_ENABLED': 'Enable email notifications',
    'NOTIFICATION_PUSH_ENABLED': 'Enable push notifications',
    'DIGEST_FREQUENCY_HOURS': 'How often to send notification digests',
};

function getConfigDisplayName(key) {
    return CONFIG_DISPLAY_NAMES[key] || key.replace(/[-_.]/g, ' ').replace(/\b\w/g, c => c.toUpperCase());
}

function getConfigDescription(key, fallback) {
    return CONFIG_DESCRIPTIONS[key] || fallback || '';
}

async function loadConfig() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const configs = await apiGet('/config/governance');
    if (configs === null) {
        main.innerHTML = `
            <div class="section-header"><h2>System Configuration</h2></div>
            <div class="card restricted-state">
                <div style="font-size:40px;margin-bottom:12px">&#x1f512;</div>
                <h3 style="margin-bottom:8px">Access Restricted</h3>
                <p class="text-muted" style="margin-bottom:16px;max-width:400px;margin-left:auto;margin-right:auto">
                    Your current role does not have the <strong>SystemConfig.View</strong> permission.
                    This section requires <strong>SuperAdmin</strong> role.
                </p>
                <div class="flex-row" style="justify-content:center">
                    <button class="btn btn-outline" onclick="handleLogout()">Sign in as different user</button>
                    <button class="btn btn-primary" onclick="switchView('dashboard')">Return to Dashboard</button>
                </div>
            </div>`;
        return;
    }

    configData = configs || [];
    renderConfigPage();
}

function renderConfigPage() {
    const main = document.getElementById('mainContent');
    const filtered = configData.filter(c => {
        if (configFilter.category && configFilter.category !== 'All' && c.category !== configFilter.category) return false;
        if (configFilter.search) {
            const q = configFilter.search.toLowerCase();
            const friendlyName = getConfigDisplayName(c.key).toLowerCase();
            if (!c.key.toLowerCase().includes(q) && !friendlyName.includes(q) && !(c.description || '').toLowerCase().includes(q)) return false;
        }
        return true;
    });

    const grouped = {};
    CONFIG_CATEGORIES.forEach(cat => { if (cat !== 'All') grouped[cat] = []; });
    filtered.forEach(c => {
        const cat = c.category || 'Money';
        if (!grouped[cat]) grouped[cat] = [];
        grouped[cat].push(c);
    });

    let html = `<div class="section-header"><h2>System Configuration</h2>
        <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap">
            <select id="configCatFilter" class="form-select" style="padding:6px 10px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px" onchange="filterConfigCategory(this.value)">
                ${CONFIG_CATEGORIES.map(c => `<option value="${c}" ${configFilter.category === c ? 'selected' : ''}>${c}</option>`).join('')}
            </select>
            <input id="configSearchInput" type="text" placeholder="Search keys..." value="${escapeHtml(configFilter.search)}" style="padding:6px 10px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px;width:180px" oninput="filterConfigSearch(this.value)">
        </div></div>`;

    const tierCounts = { 1: 0, 2: 0, 3: 0 };
    filtered.forEach(c => { tierCounts[c.tier] = (tierCounts[c.tier] || 0) + 1; });
    html += `<div style="display:flex;gap:12px;margin-bottom:16px;flex-wrap:wrap">
        <span style="font-size:12px;color:var(--text-muted)">${filtered.length} configs</span>
        <span style="font-size:12px;color:${TIER_COLORS[1]}">&#x25cf; ${tierCounts[1]} Standard</span>
        <span style="font-size:12px;color:${TIER_COLORS[2]}">&#x25cf; ${tierCounts[2]} Sensitive</span>
        <span style="font-size:12px;color:${TIER_COLORS[3]}">&#x25cf; ${tierCounts[3]} Critical</span>
    </div>`;

    Object.entries(grouped).forEach(([cat, items]) => {
        if (items.length === 0) return;
        html += `<div class="card" style="margin-bottom:16px">
            <div class="card-title" style="cursor:pointer;display:flex;align-items:center;justify-content:space-between" onclick="toggleConfigSection(this)">
                <span>${escapeHtml(cat)}</span>
                <span style="font-size:12px;color:var(--text-muted)">${items.length} items</span>
            </div>
            <div class="config-section-body">`;
        items.forEach(c => { html += renderConfigRow(c); });
        html += `</div></div>`;
    });

    if (filtered.length === 0) {
        html += `<div class="restricted-state text-muted">No configurations found</div>`;
    }

    main.innerHTML = html;
}

function renderConfigRow(c) {
    const tierColor = TIER_COLORS[c.tier] || TIER_COLORS[1];
    const tierLabel = TIER_LABELS[c.tier] || 'Standard';
    const isSecret = c.isSecret;
    const displayValue = isSecret && !c._revealed ? maskValue(c.value) : escapeHtml(c.value);
    const canEdit = state.user?.roles?.includes('SuperAdmin');
    const friendlyName = getConfigDisplayName(c.key);
    const friendlyDesc = getConfigDescription(c.key, c.description);

    return `<div class="config-row" id="config-row-${c.id}" style="display:flex;align-items:center;gap:12px;padding:10px 16px;border-bottom:1px solid var(--border);flex-wrap:wrap;min-height:44px">
        <div style="flex:1;min-width:200px;max-width:320px">
            <div style="font-size:13px;font-weight:500;color:var(--text)" title="${escapeHtml(c.key)}">${escapeHtml(friendlyName)}</div>
            ${friendlyDesc ? `<div style="font-size:11px;color:var(--text-muted);margin-top:2px">${escapeHtml(friendlyDesc)}</div>` : ''}
        </div>
        <div style="flex:1;min-width:120px;max-width:260px" id="config-val-${c.id}">
            <span style="font-size:13px">${displayValue}</span>
            ${isSecret ? `<button onclick="toggleSecretValue('${c.id}')" class="btn-icon-muted" title="Toggle visibility">&#x1f441;</button>` : ''}
        </div>
        <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <span style="font-size:10px;padding:2px 8px;border-radius:10px;background:${tierColor}22;color:${tierColor};border:1px solid ${tierColor}44;font-weight:500">${tierLabel}</span>
            <span style="font-size:10px;color:var(--text-muted)">v${c.version}</span>
            <span style="font-size:10px;padding:2px 6px;border-radius:4px;background:var(--bg);color:var(--text-muted);border:1px solid var(--border)">${c.valueType}</span>
        </div>
        <div style="display:flex;gap:6px;align-items:center">
            <button onclick="showConfigHistory('${escapeHtml(c.key)}')" class="btn btn-outline" style="font-size:11px;padding:3px 8px" title="Version History">&#x1f4dc;</button>
            ${canEdit ? `<button onclick="editConfig('${c.id}')" class="btn btn-outline" style="font-size:11px;padding:3px 8px">Edit</button>` : ''}
        </div>
    </div>`;
}

function maskValue(val) {
    if (!val) return '****';
    if (val.length <= 4) return '****';
    return '****' + val.slice(-4);
}

function toggleSecretValue(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;
    c._revealed = !c._revealed;
    const valEl = document.getElementById('config-val-' + id);
    if (valEl) {
        const display = c._revealed ? escapeHtml(c.value) : maskValue(c.value);
        valEl.innerHTML = `<span style="font-size:13px">${display}</span>
            <button onclick="toggleSecretValue('${id}')" class="btn-icon-muted" title="Toggle visibility">&#x1f441;</button>`;
    }
}

function toggleConfigSection(el) {
    const body = el.nextElementSibling;
    if (body) body.style.display = body.style.display === 'none' ? '' : 'none';
}

function filterConfigCategory(val) {
    configFilter.category = val;
    renderConfigPage();
}

function filterConfigSearch(val) {
    configFilter.search = val;
    renderConfigPage();
}

// ── Edit Config (inline for T1, modal for T2/3) ──────────────

function editConfig(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;

    if (c.tier === 1) {
        startInlineEdit(c);
    } else {
        openConfigEditModal(c);
    }
}

function startInlineEdit(c) {
    const valEl = document.getElementById('config-val-' + c.id);
    if (!valEl) return;
    valEl.innerHTML = `<input id="config-edit-input-${c.id}" type="text" value="${escapeHtml(c.value)}" style="width:100%;padding:4px 8px;border-radius:4px;border:1px solid var(--primary);background:var(--bg);color:var(--text);font-size:13px">
        <div style="display:flex;gap:4px;margin-top:4px">
            <button onclick="saveInlineConfig('${c.id}')" class="btn btn-primary" style="font-size:11px;padding:2px 8px">Save</button>
            <button onclick="renderConfigPage()" class="btn btn-outline" style="font-size:11px;padding:2px 8px">Cancel</button>
        </div>`;
    document.getElementById('config-edit-input-' + c.id)?.focus();
}

async function saveInlineConfig(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;
    const input = document.getElementById('config-edit-input-' + id);
    if (!input) return;
    const newValue = input.value.trim();
    if (newValue === c.value) { renderConfigPage(); return; }

    const res = await apiPut('/config/governance/' + encodeURIComponent(c.key), {
        value: newValue,
        reason: 'Updated via admin config UI',
        expectedVersion: c.version,
        tier: c.tier,
        isSecret: c.isSecret
    });

    if (res) {
        toast(c.key + ' updated successfully', 'success');
        await loadConfig();
    }
}

// ── Config Edit Modal (for Tier 2/3) ──────────────────────────

function openConfigEditModal(c) {
    const tierColor = TIER_COLORS[c.tier] || TIER_COLORS[1];
    const tierLabel = TIER_LABELS[c.tier] || 'Standard';
    const overlay = document.createElement('div');
    overlay.id = 'configModalOverlay';
    overlay.className = 'modal-overlay';

    overlay.innerHTML = `<div class="modal" style="width:90%;max-width:520px;max-height:80vh;overflow-y:auto">
        <div class="modal-header">
            <h3 style="margin:0">Edit Configuration</h3>
            <button onclick="closeConfigModal()" class="btn-icon-muted" style="font-size:20px">&times;</button>
        </div>
        <div style="margin-bottom:12px">
            <div class="form-label">Setting</div>
            <div style="font-size:14px;font-weight:500">${escapeHtml(getConfigDisplayName(c.key))}</div>
            <div class="text-dim" style="font-size:11px;margin-top:2px" title="${escapeHtml(c.key)}">${escapeHtml(getConfigDescription(c.key, c.description))}</div>
        </div>
        <div class="flex-row" style="gap:12px;margin-bottom:12px">
            <div style="flex:1">
                <div class="form-label">Tier</div>
                <span class="tier-badge" style="background:${tierColor}22;color:${tierColor};border:1px solid ${tierColor}44">${tierLabel}</span>
            </div>
            <div style="flex:1">
                <div class="form-label">Current Version</div>
                <span style="font-size:12px">v${c.version}</span>
            </div>
        </div>
        <div style="margin-bottom:12px">
            <div class="form-label">Current Value</div>
            <div style="font-size:13px;padding:8px;background:var(--bg);border-radius:6px;border:1px solid var(--border)">${c.isSecret ? maskValue(c.value) : escapeHtml(c.value)}</div>
        </div>
        <div style="margin-bottom:12px">
            <label class="form-label">New Value *</label>
            <input id="configModalValue" type="text" value="${escapeHtml(c.value)}" style="width:100%;padding:8px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px;box-sizing:border-box">
        </div>
        <div style="margin-bottom:16px">
            <label class="form-label">Reason for Change *</label>
            <textarea id="configModalReason" rows="2" placeholder="Explain why this change is needed..." style="width:100%;padding:8px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px;box-sizing:border-box;resize:vertical"></textarea>
        </div>
        <div class="alert alert-warning">
            This is a <strong>${tierLabel}</strong> tier configuration. Changes require approval from a second SuperAdmin before taking effect.
        </div>
        <div class="modal-actions">
            <button onclick="closeConfigModal()" class="btn btn-outline">Cancel</button>
            <button onclick="submitConfigEdit('${c.id}')" class="btn btn-primary">Submit for Approval</button>
        </div>
    </div>`;

    document.body.appendChild(overlay);
    document.getElementById('configModalValue')?.focus();
}

function closeConfigModal() {
    document.getElementById('configModalOverlay')?.remove();
}

async function submitConfigEdit(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;
    const value = document.getElementById('configModalValue')?.value?.trim();
    const reason = document.getElementById('configModalReason')?.value?.trim();
    if (!value) { toast('Value is required', 'error'); return; }
    if (!reason) { toast('Reason is required for Tier 2/3 changes', 'error'); return; }

    const res = await apiPut('/config/governance/' + encodeURIComponent(c.key), {
        value: value,
        reason: reason,
        expectedVersion: c.version,
        tier: c.tier,
        isSecret: c.isSecret
    });

    if (res) {
        closeConfigModal();
        if (res.status === 'pending_approval') {
            toast('Change submitted for approval. Awaiting second SuperAdmin review.', 'info');
        } else {
            toast(c.key + ' updated successfully', 'success');
        }
        await loadConfig();
    }
}

// ── Config History Modal ──────────────────────────────────────

async function showConfigHistory(key) {
    const overlay = document.createElement('div');
    overlay.id = 'configModalOverlay';
    overlay.className = 'modal-overlay';
    overlay.innerHTML = `<div class="modal" style="width:90%;max-width:640px;max-height:80vh;overflow-y:auto">
        <div class="modal-header">
            <h3 style="margin:0">${escapeHtml(getConfigDisplayName(key))} <span class="text-muted" style="font-size:12px;font-weight:normal">History</span></h3>
            <button onclick="closeConfigModal()" class="btn-icon-muted" style="font-size:20px">&times;</button>
        </div>
        <div id="configHistoryBody"><div class="loading"><div class="spinner"></div></div></div>
    </div>`;
    document.body.appendChild(overlay);

    const history = await apiGet('/config/governance/' + encodeURIComponent(key) + '/history');
    const body = document.getElementById('configHistoryBody');
    if (!body) return;

    if (!history || history.length === 0) {
        body.innerHTML = '<div class="text-center text-muted" style="padding:16px">No history found</div>';
        return;
    }

    const rows = history.map(h => `<tr>
        <td style="font-size:12px">v${h.newVersion}</td>
        <td style="font-size:12px">${escapeHtml(h.oldValueMasked || '-')}</td>
        <td style="font-size:12px">${escapeHtml(h.newValueMasked || '-')}</td>
        <td style="font-size:12px">${escapeHtml(h.action)}</td>
        <td style="font-size:12px">${escapeHtml(h.approvalStatus)}</td>
        <td style="font-size:12px">${h.changedAt ? new Date(h.changedAt).toLocaleString() : '-'}</td>
        <td style="font-size:12px">${escapeHtml(h.reason || '-')}</td>
    </tr>`).join('');

    body.innerHTML = `<table style="width:100%;border-collapse:collapse">
        <thead><tr style="border-bottom:1px solid var(--border)">
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Ver</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Old</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">New</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Action</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Status</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Date</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Reason</th>
        </tr></thead>
        <tbody>${rows}</tbody>
    </table>`;
}

// ── KYB Threshold Sellers ───────────────────────────────
async function loadKybThreshold() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const sellers = await apiGet('/kyb/threshold-sellers');
    if (sellers === null) {
        main.innerHTML = '<div class="section-header"><h2>KYB Threshold Sellers</h2></div><p class="text-muted">Failed to load KYB threshold sellers</p>';
        return;
    }

    if (!sellers || sellers.length === 0) {
        main.innerHTML = `
            <div class="section-header"><h2>KYB Threshold Sellers</h2></div>
            <p class="text-muted">No sellers have hit the ₦20M monthly threshold without completing KYB.</p>`;
        return;
    }

    const rows = sellers.map(s => `
        <tr>
            <td>${s.id.substring(0, 8)}...</td>
            <td>${escapeHtml(s.firstName)} ${escapeHtml(s.lastName)}</td>
            <td>${escapeHtml(s.email)}</td>
            <td>₦${Number(s.monthlyVolume).toLocaleString()}</td>
            <td>${s.transactionCount}</td>
            <td>${s.lastTransactionDate ? new Date(s.lastTransactionDate).toLocaleDateString() : '-'}</td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>KYB Threshold Sellers</h2>
            <p class="text-muted">Sellers exceeding ₦20M monthly volume without KYB verification — ${sellers.length} found</p>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>ID</th><th>Name</th><th>Email</th><th>Monthly Volume</th><th>Txns</th><th>Last Txn</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

// ── Pending Approvals ───────────────────────────────────
async function loadApprovals() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const res = await apiGet('/approvals');
    if (res === null) {
        main.innerHTML = `
            <div class="section-header"><h2>Pending Approvals</h2></div>
            <div class="card restricted-state">
                <div style="font-size:40px;margin-bottom:12px"><svg width="40" height="40" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.5"><rect x="3" y="11" width="18" height="11" rx="2"/><path d="M7 11V7a5 5 0 0110 0v4"/></svg></div>
                <h3 style="margin-bottom:8px">Access Restricted</h3>
                <p class="text-muted" style="margin-bottom:16px;max-width:400px;margin-left:auto;margin-right:auto">
                    Your current role does not have the <strong>MakerChecker.Approve</strong> permission.
                    This section requires <strong>SuperAdmin</strong> role.
                </p>
                <div class="flex-row" style="justify-content:center">
                    <button class="btn btn-outline" onclick="handleLogout()">Sign in as different user</button>
                    <button class="btn btn-primary" onclick="switchView('dashboard')">Return to Dashboard</button>
                </div>
            </div>`;
        return;
    }

    const items = res.items || [];
    if (items.length === 0) {
        main.innerHTML = `
            <div class="section-header"><h2>Pending Approvals</h2></div>
            <p class="text-muted">No pending approval requests. Maker-Checker approvals are created when high-value transactions or config changes require a second admin to authorize.</p>`;
        return;
    }

    const rows = items.map(a => `
        <tr>
            <td>${a.id.substring(0, 8)}...</td>
            <td>${escapeHtml(a.requestType)}</td>
            <td>${a.transactionId ? a.transactionId.substring(0, 8) + '...' : '-'}</td>
            <td>₦${Number(a.amount).toLocaleString()}</td>
            <td>${a.requestedBy ? a.requestedBy.substring(0, 8) + '...' : '-'}</td>
            <td>${escapeHtml(a.reason || '-')}</td>
            <td>${a.createdAt ? new Date(a.createdAt).toLocaleDateString() : '-'}</td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Pending Approvals</h2></div>
        <div class="table-container">
            <table>
                <thead><tr><th>ID</th><th>Type</th><th>Transaction</th><th>Amount</th><th>Requested By</th><th>Reason</th><th>Date</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}


// ── User Management Helpers ─────────────────────────────────
async function updateUserKycStatus(id) {
    const statuses = ['Unverified', 'Pending', 'Verified', 'Rejected'];
    var current = prompt('Enter new KYC status (' + statuses.join(', ') + '):', 'Verified');
    if (!current || statuses.indexOf(current) === -1) { toast('Invalid KYC status', 'error'); return; }
    var res = await apiPut('/users/' + id + '/kyc-status', { kycStatus: current });
    if (res) { toast('KYC status updated', 'success'); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); showUserDetail(id); }
}

async function updateUserTrustScore(id) {
    var score = prompt('Enter new trust score (0-100):', '50');
    if (!score) return;
    var num = parseInt(score, 10);
    if (isNaN(num) || num < 0 || num > 100) { toast('Trust score must be 0-100', 'error'); return; }
    var res = await apiPut('/users/' + id + '/trust-score', { trustScore: num });
    if (res) { toast('Trust score updated', 'success'); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); showUserDetail(id); }
}

async function manageUserRoles(id, currentRoles) {
    var newRole = prompt('Enter role to add (SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, User):', '');
    if (!newRole) return;
    var res = await apiPost('/users/' + id + '/roles', { role: newRole });
    if (res) { toast('Role added', 'success'); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); showUserDetail(id); }
}

async function revokeUserTokens(id) {
    if (!confirm('Revoke ALL tokens for this user? They will be logged out everywhere.')) return;
    var res = await apiPost('/users/' + id + '/revoke-tokens');
    if (res) { toast('All tokens revoked', 'success', auditToastAction(id)); }
}

async function clearUserDevice(id) {
    if (!confirm('Clear all registered devices for this user?')) return;
    var res = await apiPost('/users/' + id + '/clear-device');
    if (res) { toast('Device(s) cleared', 'success', auditToastAction(id)); }
}

async function deleteUser(id) {
    var reason = prompt('Reason for deleting this user? This is a soft-delete that disables the account.');
    if (!reason) return;
    if (!confirm('Are you SURE you want to delete this user? This action can be reversed by re-enabling the account.')) return;
    var res = await apiDel('/users/' + id);
    if (res) { toast('User deleted (soft)', 'success', auditToastAction(id)); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); if (state.view === 'teams') { loadTeams(); } else { loadAppUsers(); } }
}

// ── Lockdown Mode ─────────────────────────────────────────

// ── Teams (Admin Team Management) ──────────────────────────
async function loadTeams() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const res = await apiGet('/users?role=team');
    if (!res) { main.innerHTML = '<p>Failed to load team members</p>'; return; }

    const adminMembers = res.items || [];

    if (adminMembers.length === 0) {
        // Still render the table header for empty state
    }
    const rows = adminMembers.map(m => {
        const adminRoleList = ['SuperAdmin','Admin','SupportAgent','Viewer','Auditor','ComplianceOfficer'];
        const adminRole = (m.roles || []).find(r => adminRoleList.includes(r)) || (m.roles || [])[0] || 'User';
        const roleBadgeClass = adminRole === 'SuperAdmin' ? 'purple' : adminRole === 'Admin' ? 'blue' : adminRole === 'SupportAgent' ? 'yellow' : 'gray';
        const lastLogin = m.lastLoginAt || m.lastLogin || m.updatedAt || null;
        return '<tr>' +
            '<td>' + escapeHtml(m.firstName) + ' ' + escapeHtml(m.lastName) + '</td>' +
            '<td>' + escapeHtml(m.email) + '</td>' +
            '<td><span class="badge badge-' + roleBadgeClass + '">' + adminRole + '</span></td>' +
            '<td><span class="badge badge-' + (m.isDisabled ? 'red' : 'green') + '">' + (m.isDisabled ? 'Disabled' : 'Active') + '</span></td>' +
            '<td>' + (lastLogin ? new Date(lastLogin).toLocaleString() : 'Never') + '</td>' +
            '<td><button class="btn btn-sm btn-outline" onclick="showTeamMemberDetail(\'' + m.id + '\')">Manage</button></td>' +
            '</tr>';
    }).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Team Members</h2>
            <div>
                <p class="section-subtitle" style="margin-bottom:0">Manage admin team members and their roles. Admins have access to the PayGuard Admin Portal.</p>
            </div>
            <div>
                <button class="btn btn-primary btn-sm" onclick="showCreateTeamMember()">+ Create Admin User</button>
            </div>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>Name</th><th>Email</th><th>Role</th><th>Status</th><th>Last Login</th><th>Actions</th></tr></thead>
                <tbody>${rows.length > 0 ? rows : '<tr><td colspan="5" class="text-center text-muted">No admin team members found</td></tr>'}</tbody>
            </table>
        </div>
        `;
}

async function showTeamMemberDetail(id) {
    const user = await apiGet('/users/' + id);
    if (!user) return;
    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    var currentRoles = (user.roles || []).join(', ');
    modal.innerHTML =
        '<div class="modal" style="max-width:700px">' +
        '<div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:16px">' +
        '<div>' +
        '<h3 style="margin-bottom:4px">' + escapeHtml(user.firstName) + ' ' + escapeHtml(user.lastName) + '</h3>' +
        '<span class="badge badge-' + (user.isDisabled ? 'red' : 'green') + '">' + (user.isDisabled ? 'Disabled' : 'Active') + '</span>' +
        '<span class="badge badge-blue" style="margin-left:4px">' + currentRoles + '</span>' +
        '</div>' +
        '</div>' +
        '<div class="stats-grid" style="margin-bottom:16px;grid-template-columns:repeat(auto-fill,minmax(150px,1fr))">' +
        '<div class="stat-card"><div class="stat-label">Email</div>' + escapeHtml(user.email) + '</div>' +
        '<div class="stat-card"><div class="stat-label">Phone</div>' + escapeHtml(user.phoneNumber || '-') + '</div>' +
        
        '<div class="stat-card"><div class="stat-label">Joined</div>' + (user.createdAt ? new Date(user.createdAt).toLocaleDateString() : '-') + '</div>' +
        '<div class="stat-card"><div class="stat-label">User ID</div><code style="font-size:11px">' + user.id + '</code></div>' +
        '</div>' +
        '<div style="border-top:1px solid var(--border);padding-top:16px;margin-bottom:16px">' +
        '<h4 style="margin-bottom:8px">Team Member Actions</h4>' +
        '<div style="display:flex;gap:6px;flex-wrap:wrap">' +
        (user.isDisabled
            ? '<button class="btn btn-sm btn-primary" onclick="enableUser(\'' + user.id + '\');this.closest(\'.modal-overlay\').remove()">Enable User</button>'
            : '<button class="btn btn-sm btn-danger" onclick="disableUser(\'' + user.id + '\');this.closest(\'.modal-overlay\').remove()">Disable User</button>') +
        '' +
        '<button class="btn btn-sm btn-danger" onclick="revokeUserTokens(\'' + user.id + '\')">Revoke Tokens</button>' +
        '<button class="btn btn-sm btn-danger" onclick="clearUserDevice(\'' + user.id + '\')">Clear Device</button>' +
        '</div>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline" onclick="this.closest(\'.modal-overlay\').remove()">Close</button>' +
        '</div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}

async function createTeamMember() {
    var firstName = document.getElementById('createFirstName').value.trim();
    var lastName = document.getElementById('createLastName').value.trim();
    var email = document.getElementById('createEmail').value.trim();
    var phone = document.getElementById('createPhone').value.trim();
    var role = document.getElementById('createRole').value;
    var statusEl = document.getElementById('createStatus');
    
    if (!firstName) { toast('First name is required', 'error'); return; }
    if (!email) { toast('Email is required', 'error'); return; }
    
    statusEl.style.display = 'block';
    statusEl.innerHTML = '<div class="loading" style="padding:12px"><div class="spinner"></div></div>';
    
    var res = await apiPost('/users/create-admin', { 
        firstName: firstName, 
        lastName: lastName || 'Admin', 
        email: email, 
        phoneNumber: phone || null,
        role: role 
    });
    
    if (res) {
        // Show the temporary password to the admin creating the user
        statusEl.innerHTML = '<div class="alert alert-success" style="text-align:left">' +
            '<strong>Admin user created successfully!</strong><br><br>' +
            '<div style="background:var(--bg);padding:12px;border-radius:8px;margin:8px 0">' +
            '<strong>Email:</strong> ' + escapeHtml(res.email) + '<br>' +
            '<strong>Temporary Password:</strong> <code style="font-size:14px;user-select:all">' + escapeHtml(res.temporaryPassword) + '</code><br>' +
            '<strong>Role:</strong> ' + escapeHtml(res.role) + '<br>' +
            '<strong>User ID:</strong> <code style="font-size:10px">' + res.userId + '</code><br><br>' +
            '<em style="font-size:12px;color:var(--warning)">⚠️ The user will be required to change this password on first sign-in.</em>' +
            '</div></div>';
        toast('Admin user created: ' + email, 'success');
    } else {
        statusEl.innerHTML = '<div class="alert alert-danger">Failed to create admin user. Please try again.</div>';
    }
}

async function showCreateTeamMember() {
    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML =
        '<div class="modal" style="max-width:560px">' +
        '<h3>Create Admin Team Member</h3>' +
        '<p class="section-subtitle" style="margin-bottom:16px">Create a new admin user with a generated strong password. The user must change their password on first sign-in.</p>' +
        '<div class="form-group">' +
        '<label>First Name *</label>' +
        '<input type="text" id="createFirstName" placeholder="John" style="width:100%;padding:9px 12px;background:var(--bg-input);border:1px solid var(--border);border-radius:var(--radius);color:var(--text);font-size:13px;font-family:inherit">' +
        '</div>' +
        '<div class="form-group">' +
        '<label>Last Name</label>' +
        '<input type="text" id="createLastName" placeholder="Doe" style="width:100%;padding:9px 12px;background:var(--bg-input);border:1px solid var(--border);border-radius:var(--radius);color:var(--text);font-size:13px;font-family:inherit">' +
        '</div>' +
        '<div class="form-group">' +
        '<label>Email Address *</label>' +
        '<input type="email" id="createEmail" placeholder="admin@payguard.com" style="width:100%;padding:9px 12px;background:var(--bg-input);border:1px solid var(--border);border-radius:var(--radius);color:var(--text);font-size:13px;font-family:inherit">' +
        '</div>' +
        '<div class="form-group">' +
        '<label>Phone Number</label>' +
        '<input type="tel" id="createPhone" placeholder="+2348012345678" style="width:100%;padding:9px 12px;background:var(--bg-input);border:1px solid var(--border);border-radius:var(--radius);color:var(--text);font-size:13px;font-family:inherit">' +
        '</div>' +
        '<div class="form-group">' +
        '<label>Admin Role</label>' +
        '<select id="createRole" style="width:100%;padding:9px 12px;background:var(--bg-input);border:1px solid var(--border);border-radius:var(--radius);color:var(--text);font-size:13px;font-family:inherit">' +
        '<option value="Admin">Admin</option>' +
        '<option value="SupportAgent">Support Agent</option>' +
        '<option value="Viewer">Viewer</option>' +
        '<option value="Auditor">Auditor</option>' +
        '<option value="ComplianceOfficer">Compliance Officer</option>' +
        '</select>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline" onclick="this.closest(\'.modal-overlay\').remove()">Cancel</button>' +
        '<button class="btn btn-primary" onclick="createTeamMember()">Create User</button>' +
        '</div>' +
        '<div id="createStatus" style="margin-top:12px;display:none"></div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}



async function loadLockdown() {
    var main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';
    var status = await apiGet('/lockdown/status');
    if (!status) { main.innerHTML = '<p>Failed to load lockdown status</p>'; return; }
    var aspects = ['registration', 'transactions', 'withdrawals'];
    var labels = {
        registration: 'User Registration',
        transactions: 'New Transactions',
        withdrawals: 'Withdrawals'
    };
    var icons = {
        registration: '<path d="M16 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="8.5" cy="7" r="4"/><line x1="20" y1="8" x2="20" y2="14"/><line x1="23" y1="11" x2="17" y2="11"/>',
        transactions: '<path d="M12 2l3.09 6.26L22 9.27l-5 4.87 1.18 6.88L12 17.77l-6.18 3.25L7 14.14 2 9.27l6.91-1.01L12 2z"/>',
        withdrawals: '<path d="M21 12a9 9 0 1 1-9-9"/><polyline points="21 3 12 12 15 12 21 3"/>'
    };
    var cards = aspects.map(function(a) {
        var aspect = status.aspects ? status.aspects[a] : null;
        var isActive = aspect ? aspect.enabled : false;
        var bgCls = isActive ? 'red' : 'green';
        var bgColor = isActive ? 'var(--danger)' : 'var(--success)';
        var checkedAttr = isActive ? 'checked' : '';
        var note = '';
        if (aspect && aspect.updatedAt) {
            note = '<p style="font-size:11px;color:var(--text-muted);margin-top:4px">Updated: ' + new Date(aspect.updatedAt).toLocaleString() + '</p>';
        }
        return '<div class="stat-card" style="border-left:4px solid ' + bgColor + '">' +
            '<div class="dash-card-header">' +
            '<div class="stat-icon ' + bgCls + '" style="width:32px;height:32px"><svg viewBox="0 0 24 24" style="width:16px;height:16px">' + icons[a] + '</svg></div>' +
            '<span class="stat-label">' + labels[a] + '</span></div>' +
            '<div style="margin:12px 0;display:flex;align-items:center;justify-content:space-between">' +
            '<span class="badge badge-' + bgCls + '" style="font-size:14px">' + (isActive ? 'ACTIVE' : 'Inactive') + '</span>' +
            '<label class="switch switch-lg"><input type="checkbox" ' + checkedAttr + ' onchange="toggleLockdown(\'' + a + '\', this.checked)"><span class="slider switch-lg"></span></label>' +
            '</div>' + note + '</div>';
    }).join('');
    main.innerHTML = '<div class="section-header">' +
        '<h2>System Lockdown</h2>' +
        '<p class="section-subtitle">Freeze specific platform capabilities during fraud/security incidents. ' +
        (status.activeAspects > 0 ? '<span style="color:var(--warning)">' + status.activeAspects + ' aspect(s) locked</span>' :
         '<span style="color:var(--success)">All systems normal</span>') +
        '</p></div>' +
        '<p style="margin-bottom:16px;font-size:13px">' + (status.message || '') + '</p>' +
        '<div class="stats-grid">' + cards + '</div>' +
        '<div style="margin-top:16px;padding:16px;background:var(--bg-card);border-radius:12px">' +
        '<h4>Emergency Override</h4>' +
        '<p style="font-size:13px;color:var(--text-muted);margin-bottom:8px">SuperAdmins can bypass lockdown by sending requests with X-Lockdown-Override header.</p>' +
        '<div style="display:flex;gap:8px;align-items:center">' +
        '<input type="text" id="lockdownBypassToken" placeholder="Enter bypass token..." style="flex:1">' +
        '<button class="btn btn-sm btn-outline" onclick="setLockdownBypassToken()">Save Token</button>' +
        '<button class="btn btn-sm btn-danger" onclick="clearLockdownBypassToken()">Clear</button>' +
        '</div></div>';
}

async function toggleLockdown(aspect, enable) {
    var reason = prompt('Reason for ' + (enable ? 'enabling' : 'disabling') + ' lockdown on \'' + aspect + '\':');
    if (reason === null) { loadLockdown(); return; }
    var res = await apiPost('/lockdown/toggle', { aspect: aspect, enable: enable, reason: reason || 'Toggle via admin panel' });
    if (res) { toast(res.message || 'Lockdown ' + (enable ? 'activated' : 'deactivated'), enable ? 'error' : 'success', auditToastAction('lockdown.' + aspect)); loadLockdown(); }
}

async function setLockdownBypassToken() {
    var el = document.getElementById('lockdownBypassToken');
    var token = el ? el.value : null;
    if (!token || !token.trim()) { toast('Enter a bypass token', 'error'); return; }
    var res = await apiPut('/config/governance/lockdown.bypass_token', { value: token.trim(), reason: 'Emergency lockdown bypass token' });
    if (res) { toast('Bypass token saved', 'success'); }
}

async function clearLockdownBypassToken() {
    if (!confirm('Clear the lockdown bypass token?')) return;
    var res = await apiPut('/config/governance/lockdown.bypass_token', { value: '', reason: 'Emergency lockdown bypass token (cleared)' });
    if (res) { toast('Bypass token cleared', 'success'); }
}

// ── Mock Mode ────────────────────────────────────────────
async function loadMockMode() {
    var main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';
    var status = await apiGet('/mock/status');
    if (!status) { main.innerHTML = '<p>Failed to load mock mode status</p>'; return; }
    var isEnabled = status.enabled;
    var configEntries = [
        { key: 'mock.enabled', label: 'Mock Mode Enabled', type: 'toggle' },
        { key: 'mock.default_buyer_email', label: 'Default Buyer Email', type: 'text' },
        { key: 'mock.default_seller_email', label: 'Default Seller Email', type: 'text' },
        { key: 'mock.default_amount', label: 'Default Amount (NGN)', type: 'number' },
        { key: 'mock.default_description', label: 'Default Description', type: 'text' },
        { key: 'mock.default_rider_name', label: 'Default Rider Name', type: 'text' },
        { key: 'mock.default_rider_phone', label: 'Default Rider Phone', type: 'text' },
        { key: 'mock.step_delay_ms', label: 'Step Delay (ms)', type: 'number' },
        { key: 'mock.auto_refresh', label: 'Auto Refresh Dashboard', type: 'toggle' },
    ];
    var cfgLookup = status.configs || [];
    var cfgMap = {};
    cfgLookup.forEach(function(c) { cfgMap[c.key] = c.value; });
    var isMockEnabled = cfgMap['mock.enabled'] === 'true' || cfgMap['mock.enabled'] === true;
    var configCards = configEntries.map(function(c) {
        var val = cfgMap[c.key];
        var displayVal = val !== undefined && val !== null ? String(val) : '';
        var cfgId = 'cfg-' + c.key.replace(/[.]/g, '-');
        var toggleChecked = displayVal === 'true' ? 'checked' : '';

        if (c.key === 'mock.enabled') {
            // Master switch — always visible
            return '<div class="stat-card" style="padding:16px;grid-column:1/-1;background:var(--bg-card);border:2px solid ' + (isMockEnabled ? 'var(--accent)' : 'var(--border)') + '">' +
                '<div style="display:flex;justify-content:space-between;align-items:center">' +
                '<div>' +
                '<div class="stat-label" style="font-size:15px;font-weight:600">Mock Mode</div>' +
                '<div class="stat-sub">When enabled, the system uses mock providers for testing</div>' +
                '</div>' +
                '<label class="switch switch-lg" style="transform:scale(1.3);margin:0 8px"><input type="checkbox" class="mock-master-switch" ' + (isMockEnabled ? 'checked' : '') + ' onchange="updateMockConfig(\'mock.enabled\', this.checked ? \'true\' : \'false\');document.querySelectorAll(\'.mock-config-body\').forEach(function(e){e.style.display=this.checked?\'block\':\'none\'}.bind(this))"><span class="slider"></span></label>' +
                '</div></div>';
        }

        var bodyStyle = isMockEnabled ? '' : ' style="display:none"';
        return '<div class="mock-config-body"' + bodyStyle + '>' +
            '<div class="stat-card" style="padding:12px">' +
            '<div class="stat-label" style="margin-bottom:4px">' + c.label + '</div>' +
            (c.type === 'toggle'
                ? '<label class="switch" style="margin-top:4px"><input type="checkbox" ' + toggleChecked + ' onchange="updateMockConfig(\'' + c.key + '\', this.checked ? \'true\' : \'false\')"><span class="slider"></span></label>'
                : '<div style="display:flex;gap:6px;margin-top:4px"><input type="' + c.type + '" id="' + cfgId + '" value="' + escapeHtml(displayVal) + '" style="flex:1;font-size:13px">' +
                  '<button class="btn btn-xs btn-primary" onclick="updateMockConfig(\'' + c.key + '\', document.getElementById(\'' + cfgId + '\').value)">Save</button></div>') +
            '</div></div>';
    }).join('');
    var mockTxnCount = status.mockTransactionCount || 0;
    var mockRiders = status.riders || [];
    var testData = status.testData || {};
    main.innerHTML = '<div class="section-header"><h2>Mock Mode</h2>' +
        '<p class="section-subtitle">Simulate complete escrow flows without real payment, IVR, or identity checks. ' +
        '<span class="badge badge-' + (isEnabled ? 'green' : 'gray') + '" style="margin-left:8px">' + (isEnabled ? 'Enabled' : 'Disabled') + '</span></p></div>' +
        '<div class="section-header" style="margin-top:16px"><h3>Configuration</h3></div>' +
        '<div class="stats-grid" style="grid-template-columns:repeat(auto-fill,minmax(220px,1fr))">' + configCards + '</div>' +
        '<div class="section-header" style="margin-top:20px"><h3>Run E2E Mock Escrow</h3></div>' +
        '<div class="card" style="padding:20px;margin-bottom:20px;text-align:left">' +
        '<div style="display:flex;gap:16px;flex-wrap:wrap;margin-bottom:8px">' +
        '<div style="flex:1;min-width:150px"><label class="form-label-compact">Buyer Email</label><input type="email" id="mockBuyerEmail" placeholder="' + (cfgMap['mock.default_buyer_email'] || 'alice@test.com') + '" style="width:100%;font-size:13px;padding:8px"></div>' +
        '<div style="flex:1;min-width:150px"><label class="form-label-compact">Seller Email</label><input type="email" id="mockSellerEmail" placeholder="' + (cfgMap['mock.default_seller_email'] || 'bob@test.com') + '" style="width:100%;font-size:13px;padding:8px"></div>' +
        '<div style="flex:1;min-width:120px"><label class="form-label-compact">Amount (NGN)</label><input type="number" id="mockAmount" placeholder="' + (cfgMap['mock.default_amount'] || '50000') + '" style="width:100%;font-size:13px;padding:8px"><div style="flex:2;min-width:200px"><label class="form-label-compact">Description</label><input type="text" id="mockDescription" placeholder="Mock Item" style="width:100%;font-size:13px;padding:8px"></div><div style="display:flex;gap:16px;flex-wrap:wrap;margin-bottom:12px"><div style="flex:1;min-width:200px"><label class="form-label-compact">Rider</label><select id="mockRider" style="width:100%;font-size:13px;padding:8px"><option value="">-- Select a mock rider --</option>' + (mockRiders.length > 0 ? mockRiders.map(function(r) { return '<option value=\\"'+escapeHtml(r.name)+'|'+escapeHtml(r.phone)+'\\">'+escapeHtml(r.name)+' ('+escapeHtml(r.phone)+')</option>'; }).join('') : '<option value=\\"Emeka Nwosu|08051234569\\">Emeka Nwosu (08051234569)</option>') + '</select></div></div></div>' +
        '</div>' +
        '<div style="display:flex;gap:8px;flex-wrap:wrap">' +
        '<button class="btn btn-primary" onclick="runMockEscrow()">Run Full Escrow Flow</button>' +
        '<button class="btn btn-outline" onclick="runMockStep(\'fund\')">Fund Only</button>' +
        '<button class="btn btn-outline" onclick="runMockStep(\'dispatch\')">Dispatch Only</button>' +
        '<button class="btn btn-outline" onclick="runMockStep(\'deliver\')">Confirm Delivery</button>' +
        '<button class="btn btn-danger" onclick="resetMockData()">Reset All Mock Data</button>' +
        '</div>' +
        '<div id="mockProgress" style="margin-top:12px"></div>' +
        '</div>' +
        (mockTxnCount > 0
            ? '<div class="section-header" style="margin-top:8px"><h3>Statistics</h3></div><div class="stats-grid"><div class="stat-card"><div class="stat-label">Mock Transactions</div><div class="stat-value">' + mockTxnCount + '</div></div><div class="stat-card"><div class="stat-label">Mock Riders</div><div class="stat-value">' + mockRiders.length + '</div></div></div>'
            : '') +
        (Object.keys(testData).length > 0
            ? '<div class="section-header" style="margin-top:16px"><h3>Test Credentials</h3></div><div class="card" style="padding:16px"><pre style="font-size:12px;background:var(--bg);padding:12px;border-radius:8px;overflow-x:auto">' + escapeHtml(JSON.stringify(testData, null, 2)) + '</pre></div>'
            : '');
}

async function updateMockConfig(key, value) {
    var res = await apiPost('/mock/config', { key: key, value: value });
    if (res) { toast('Config updated', 'success'); }
}

async function runMockEscrow() {
    var buyerEl = document.getElementById('mockBuyerEmail');
    var sellerEl = document.getElementById('mockSellerEmail');
    var amtEl = document.getElementById('mockAmount');
    var buyer = buyerEl ? buyerEl.value || undefined : undefined;
    var seller = sellerEl ? sellerEl.value || undefined : undefined;
    var amount = amtEl ? amtEl.value || undefined : undefined;
    var progressEl = document.getElementById('mockProgress');
    if (progressEl) progressEl.innerHTML = '<div class="spinner" style="width:20px;height:20px;margin:8px auto"></div><p style="font-size:13px;text-align:center">Running full e2e mock escrow flow...</p>';
    var res = await apiPost('/mock/run-escrow', {
        buyerEmail: buyer || undefined,
        sellerEmail: seller || undefined,
        amount: amount ? parseFloat(amount) : undefined
    });
    if (progressEl) {
        if (res) {
            progressEl.innerHTML = '<p style="font-size:13px;color:var(--success);text-align:center">Mock escrow completed successfully!</p>' +
                (res.reference ? '<p style="font-size:12px;text-align:center;margin-top:4px">Reference: ' + res.reference + '</p>' : '');
            toast('Mock escrow completed', 'success');
        } else {
            progressEl.innerHTML = '<p style="font-size:13px;color:var(--danger);text-align:center">Mock escrow failed. Check server logs.</p>';
        }
    }
}

async function runMockStep(step) {
    var labels = { fund: 'Funding', dispatch: 'Dispatching', deliver: 'Confirming Delivery' };
    // The deliver step walks the REAL production rider-arrival flow through the mock
    // IVR gateway (dispatch call → seller DTMF → InTransit → rider-is-here → buyer
    // code entry) instead of jumping straight to the legacy direct-confirm path.
    var endpoints = { fund: 'fund-escrow', dispatch: 'dispatch-rider', deliver: 'rider-confirm-delivery' };
    var progressEl = document.getElementById('mockProgress');
    if (progressEl) progressEl.innerHTML = '<p style="font-size:13px;text-align:center">' + (labels[step] || step) + '...</p>';
    var res = await apiPost('/mock/' + (endpoints[step] || step));
    if (progressEl) {
        progressEl.innerHTML = '<p style="font-size:13px;color:var(--' + (res ? 'success' : 'danger') + ');text-align:center">' +
            (res ? 'Completed ' : 'Failed ') + (labels[step] || step) + '</p>';
    }
}

async function loadUsersChart(days, btn) {
    // Update active tab styling
    if (btn) {
        document.querySelectorAll('.chart-tab[data-udays]').forEach(t => t.classList.remove('active'));
        btn.classList.add('active');
    }

    const data = await apiGet('/dashboard/trends?days=' + days);
    if (!data || data.length === 0) return;

    // Find the daily period data
    const dailyData = data.find(function(d) { return d.period === 'daily'; });
    if (!dailyData || !dailyData.data || dailyData.data.length === 0) return;

    const labels = dailyData.data.map(function(d) {
        return new Date(d.date).toLocaleDateString('en-GB', {day:'numeric', month:'short'});
    });
    const newUsers = dailyData.data.map(function(d) { return d.newUsers || 0; });

    const canvas = document.getElementById('usersChart');
    if (!canvas) return;

    if (usersChartInstance) usersChartInstance.destroy();

    const ctx = canvas.getContext('2d');
    usersChartInstance = new Chart(ctx, {
        type: 'bar',
        data: {
            labels: labels,
            datasets: [{
                label: 'New Users',
                data: newUsers,
                backgroundColor: 'rgba(52, 199, 89, 0.6)',
                borderColor: '#34C759',
                borderWidth: 1,
                borderRadius: 4,
            }]
        },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            plugins: { legend: { display: false } },
            scales: {
                x: {
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                },
                y: {
                    beginAtZero: true,
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                }
            }
        }
    });
}

// Cached trend payload + view state so the severity/source toggle can redraw without a refetch.
let lastErrorTrendPayload = null;
let errorTrendDays = 7;
let errorTrendMode = 'severity';

async function loadErrorTrendChart(days, btn) {
    if (btn) {
        document.querySelectorAll('.chart-tab[data-edays]').forEach(t => t.classList.remove('active'));
        btn.classList.add('active');
    }
    errorTrendDays = days;

    const trends = await apiGet('/error-events/trends?days=' + days);
    if (!trends || !trends.dailyTrends || trends.dailyTrends.length === 0) return;
    lastErrorTrendPayload = trends;
    drawErrorTrendChart();
}

// Switches the Error Trends chart between "by severity" and "by source" (Mobile vs Web vs Admin).
function setErrorTrendMode(mode, btn) {
    errorTrendMode = mode;
    document.querySelectorAll('.chart-tab[data-emode]').forEach(t => t.classList.remove('active'));
    if (btn) btn.classList.add('active');
    if (lastErrorTrendPayload) drawErrorTrendChart();
}

function drawErrorTrendChart() {
    const trends = lastErrorTrendPayload;
    if (!trends || !trends.dailyTrends || trends.dailyTrends.length === 0) return;

    const labels = trends.dailyTrends.map(d => new Date(d.date).toLocaleDateString('en-GB', {day:'numeric', month:'short'}));
    const canvas = document.getElementById('errorTrendChart');
    if (!canvas) return;

    if (errorTrendChartInstance) errorTrendChartInstance.destroy();

    let datasets;
    if (errorTrendMode === 'source') {
        // Per-source breakdown: Mobile / Web (Web API) / Admin (Admin API), rest grouped as Other.
        const sources = [
            { label: 'Mobile', key: 'mobileCount', borderColor: '#36A2EB', backgroundColor: 'rgba(54, 162, 235, 0.10)' },
            { label: 'Web', key: 'webCount', borderColor: '#4BC0C0', backgroundColor: 'rgba(75, 192, 192, 0.10)' },
            { label: 'Admin', key: 'adminCount', borderColor: '#9966FF', backgroundColor: 'rgba(153, 102, 255, 0.10)' },
            { label: 'Other', key: 'otherCount', borderColor: '#8899b4', backgroundColor: 'rgba(136, 153, 180, 0.10)' }
        ];
        datasets = sources.map(s => ({
            label: s.label,
            data: trends.dailyTrends.map(d => d[s.key] || 0),
            borderColor: s.borderColor,
            backgroundColor: s.backgroundColor,
            fill: true,
            tension: 0.3,
            pointRadius: 3,
            pointHoverRadius: 5,
            borderWidth: 2
        }));
    } else {
        datasets = [
            {
                label: 'Critical',
                data: trends.dailyTrends.map(d => d.criticalCount),
                borderColor: '#FF3B30',
                backgroundColor: 'rgba(255, 59, 48, 0.08)',
                fill: true,
                tension: 0.3,
                pointRadius: 3,
                pointHoverRadius: 5,
                borderWidth: 2
            },
            {
                label: 'Error',
                data: trends.dailyTrends.map(d => d.errorCount),
                borderColor: '#F5A623',
                backgroundColor: 'rgba(245, 166, 35, 0.08)',
                fill: true,
                tension: 0.3,
                pointRadius: 3,
                pointHoverRadius: 5,
                borderWidth: 2
            },
            {
                label: 'Warning',
                data: trends.dailyTrends.map(d => d.warningCount),
                borderColor: '#8899b4',
                backgroundColor: 'rgba(136, 153, 180, 0.08)',
                fill: true,
                tension: 0.3,
                pointRadius: 3,
                pointHoverRadius: 5,
                borderWidth: 2
            }
        ];
    }

    const ctx = canvas.getContext('2d');
    errorTrendChartInstance = new Chart(ctx, {
        type: 'line',
        data: { labels, datasets },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            onClick: (evt, elements) => {
                // Chart-segment drill-down: click a data point to open the Error Events
                // list filtered to that day (severity/source datasets both map cleanly).
                if (!elements || elements.length === 0) return;
                const i = elements[0].index;
                const day = trends.dailyTrends[i];
                if (!day || !day.date) return;
                const d = new Date(day.date);
                const iso = d.toISOString().slice(0, 10);
                const nextIso = new Date(d.getTime() + 24 * 60 * 60 * 1000).toISOString().slice(0, 10);
                if (errorTrendMode === 'source') {
                    // The trends payload breaks volume out per source; the element's
                    // dataset maps back to the clicked source's drill-down filter.
                    const srcKeys = ['mobile', 'web', 'admin', 'other'];
                    const srcVal = srcKeys[elements[0].datasetIndex] || '';
                    openErrorEvents(srcVal === 'other' ? '' : (srcVal === 'web' ? 'WebApi' : srcVal === 'admin' ? 'AdminApi' : srcVal), '', iso, nextIso);
                } else {
                    openErrorEvents('', '', iso, nextIso);
                }
            },
            plugins: {
                legend: {
                    display: true,
                    position: 'top',
                    labels: { color: '#8899b4', font: { size: 10 }, boxWidth: 12, padding: 8 }
                },
                tooltip: {
                    callbacks: {
                        afterBody: (items) => (items && items.length ? '\nClick to view this day in Error Events' : '')
                    }
                }
            },
            scales: {
                x: {
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                },
                y: {
                    beginAtZero: true,
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                }
            }
        }
    });
}

// Mini area chart of daily error-event volume drawn inside the dashboard stat card.
// Shows only the last 14 calendar days so recent spikes stand out (a 30-day view would
// compress them against older bursts). Zero-event days are naturally absent from the
// trends payload, so the line only has points for days that actually logged errors.
function drawErrorSparkline(dailyTrends) {
    const canvas = document.getElementById('errorSparkline');
    if (!canvas) return;

    const cutoff = new Date();
    cutoff.setUTCHours(0, 0, 0, 0);
    cutoff.setUTCDate(cutoff.getUTCDate() - 13); // inclusive: last 14 calendar days
    const points = (dailyTrends || []).filter(d => new Date(d.date).getTime() >= cutoff.getTime());
    if (points.length < 2) return; // not enough recent activity to draw

    if (errorSparklineInstance) errorSparklineInstance.destroy();
    const ctx = canvas.getContext('2d');
    errorSparklineInstance = new Chart(ctx, {
        type: 'line',
        data: {
            labels: points.map(() => ''),
            datasets: [{
                label: 'Errors',
                data: points.map(d => d.totalCount || 0),
                borderColor: '#FF5A5A',
                backgroundColor: 'rgba(255, 59, 48, 0.15)',
                fill: true,
                tension: 0.35,
                pointRadius: 0,
                borderWidth: 1.5
            }]
        },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            animation: false,
            plugins: { legend: { display: false }, tooltip: { enabled: false } },
            scales: { x: { display: false }, y: { display: false, beginAtZero: true } }
        }
    });
}

// Daily error events per source on the dashboard (stacked bars: Mobile / Web / Admin / Other).
async function loadDashboardErrorTrendChart(days, btn) {
    if (btn) {
        document.querySelectorAll('.chart-tab[data-dedays]').forEach(t => t.classList.remove('active'));
        btn.classList.add('active');
    }

    const trends = await apiGet('/error-events/trends?days=' + days);
    if (!trends || !trends.dailyTrends || trends.dailyTrends.length === 0) return;

    const labels = trends.dailyTrends.map(d => new Date(d.date).toLocaleDateString('en-GB', {day:'numeric', month:'short'}));
    const canvas = document.getElementById('dashboardErrorTrendChart');
    if (!canvas) return;

    if (dashboardErrorTrendChartInstance) dashboardErrorTrendChartInstance.destroy();

    const sources = [
        { label: 'Mobile', key: 'mobileCount', color: 'rgba(54, 162, 235, 0.8)' },
        { label: 'Web', key: 'webCount', color: 'rgba(75, 192, 192, 0.8)' },
        { label: 'Admin', key: 'adminCount', color: 'rgba(153, 102, 255, 0.8)' },
        { label: 'Other', key: 'otherCount', color: 'rgba(136, 153, 180, 0.8)' }
    ];

    const ctx = canvas.getContext('2d');
    dashboardErrorTrendChartInstance = new Chart(ctx, {
        type: 'bar',
        data: {
            labels,
            datasets: sources.map(s => ({
                label: s.label,
                data: trends.dailyTrends.map(d => d[s.key] || 0),
                backgroundColor: s.color,
                borderColor: s.color,
                borderWidth: 1,
                borderRadius: 2
            }))
        },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            plugins: {
                legend: {
                    display: true,
                    position: 'top',
                    labels: { color: '#8899b4', font: { size: 10 }, boxWidth: 12, padding: 8 }
                }
            },
            scales: {
                x: {
                    stacked: true,
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                },
                y: {
                    stacked: true,
                    beginAtZero: true,
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                }
            }
        }
    });
}

async function resetMockData() {
    if (!confirm('Delete ALL mock transactions and reset mock mode to defaults? This cannot be undone.')) return;
    var res = await apiPost('/mock/reset');
    if (res) { toast('All mock data reset', 'success'); loadMockMode(); }
}

// ── Break-Glass Access ────────────────────────────────
async function loadBreakGlass() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const [activeRes, historyRes] = await Promise.all([
        apiGet('/break-glass/active'),
        apiGet('/break-glass/history?page=' + state.page + '&pageSize=' + state.pageSize),
    ]);

    const activeItems = (activeRes && activeRes.items) || [];
    const historyItems = (historyRes && historyRes.items) || [];

    function renderSessionCard(s) {
        const expiresIn = new Date(s.expiresAt).getTime() - Date.now();
        const expiresStr = expiresIn > 0 ? Math.ceil(expiresIn / 60000) + ' min remaining' : 'Expired';
        const drillBadge = s.isDrill ? '<span class="badge badge-yellow" style="margin-left:4px">DRILL</span>' : '';
        const statusBadge = s.status === 'Active'
            ? '<span class="badge badge-green">Active</span>'
            : s.status === 'Expired'
            ? '<span class="badge badge-gray">Expired</span>'
            : '<span class="badge badge-red">Revoked</span>';
        return '<div class="stat-card" style="border-color:' + (s.isActive ? 'var(--danger)' : 'var(--border)') + ';border-width:' + (s.isActive ? '2px' : '1px') + '">' +
            '<div class="card-header" style="display:flex;justify-content:space-between;align-items:center">' +
            '<span class="badge badge-red" style="font-size:13px;padding:4px 12px">\u26A0\uFE0F ' + escapeHtml(s.aspect) + '</span>' +
            statusBadge + drillBadge +
            '</div>' +
            '<p style="margin:8px 0;font-size:13px">' + escapeHtml(s.reason) + '</p>' +
            '<div class="stat-sub" style="font-size:11px">' +
            'Started: ' + new Date(s.createdAt).toLocaleString() + '<br>' +
            'Expires: ' + new Date(s.expiresAt).toLocaleString() + ' (' + expiresStr + ')' +
            (s.status === 'Revoked' ? '<br>Revoked: ' + escapeHtml(s.revocationReason || '') : '') +
            '</div>' +
            (s.isActive
                ? '<button class="btn btn-sm btn-danger" style="margin-top:8px" onclick="revokeBreakGlass(\'' + s.id + '\')">Revoke Access</button>'
                : '') +
            '</div>';
    }

    const activeCards = activeItems.length > 0
        ? activeItems.map(renderSessionCard).join('')
        : '<p class="text-muted">No active break-glass sessions</p>';

    const historyRows = historyItems.length > 0
        ? historyItems.map(s =>
            '<tr>' +
            '<td><span class="badge badge-red" style="font-size:11px">' + escapeHtml(s.aspect) + '</span></td>' +
            '<td>' + escapeHtml(s.status) + '</td>' +
            '<td style="max-width:200px;overflow:hidden;text-overflow:ellipsis">' + escapeHtml(s.reason) + '</td>' +
            '<td>' + new Date(s.createdAt).toLocaleString() + '</td>' +
            '<td>' + (s.expiresAt ? new Date(s.expiresAt).toLocaleString() : '-') + '</td>' +
            (s.status === 'Revoked' ? '<td>' + escapeHtml(s.revocationReason || 'Manual revocation') + '</td>' : '<td>-</td>') +
            '</tr>'
        ).join('')
        : '<tr><td colspan="6" class="text-muted text-center">No break-glass history</td></tr>';

    const aspects = ['All', 'Registration', 'Transactions', 'Withdrawals', 'KycVendor', 'PaymentVendor', 'IvrVendor', 'LockdownOverride'];
    const aspectOptions = aspects.map(function(a) {
        return '<option value="' + a + '">' + a + '</option>';
    }).join('');

    main.innerHTML = `
        <div class="section-header">
            <h2>\u26A0\uFE0F Break-Glass Access</h2>
            <p class="section-subtitle">Emergency override mechanism. When activated, normal system controls (lockdown, adapter checks, maker-checker) are bypassed for the selected aspect. All activations are time-limited and audited.</p>
        </div>
        <div class="card" style="padding:20px;margin-bottom:20px;border-color:var(--danger);border-width:2px">
            <h3 style="margin-bottom:12px">Activate Break-Glass</h3>
            <div style="display:flex;gap:12px;flex-wrap:wrap;align-items:end">
                <div style="flex:1;min-width:150px">
                    <label class="form-label-compact">Aspect</label>
                    <select id="bg-aspect" class="form-select" style="width:100%">${aspectOptions}</select>
                </div>
                <div style="flex:1;min-width:120px">
                    <label class="form-label-compact">Duration (min)</label>
                    <input type="number" id="bg-duration" class="form-input" value="60" min="15" max="480" style="width:100%">
                </div>
                <div style="flex:2;min-width:250px">
                    <label class="form-label-compact">Reason</label>
                    <input type="text" id="bg-reason" class="form-input" placeholder="Detailed justification required" style="width:100%">
                </div>
        <div style="display:flex;gap:4px;align-items:center;padding-bottom:4px">
            <label class="switch">
                <label class="switch"><input type="checkbox" id="bg-drill"><span class="slider"></span></label>
                <span class="slider"></span>
            </label>
            <label for="bg-drill" style="font-size:12px;margin:0">Drill</label>
        </div>
                <button class="btn btn-danger" onclick="activateBreakGlass()">Activate</button>
            </div>
            <p id="bg-error" style="color:var(--danger);font-size:12px;margin-top:8px;display:none"></p>
        </div>
        <div class="section-header" style="margin-top:20px"><h3>Active Sessions</h3></div>
        <div class="stats-grid" id="bg-active-sessions">${activeCards}</div>
        <div class="section-header" style="margin-top:20px"><h3>History</h3></div>
        <div class="table-container">
            <table>
                <thead><tr><th>Aspect</th><th>Status</th><th>Reason</th><th>Activated</th><th>Expires</th><th>Revocation</th></tr></thead>
                <tbody>${historyRows}</tbody>
            </table>
        </div>`;
}

async function activateBreakGlass() {
    const aspect = document.getElementById('bg-aspect').value;
    const duration = parseInt(document.getElementById('bg-duration').value, 10);
    const reason = document.getElementById('bg-reason').value.trim();
    const isDrill = document.getElementById('bg-drill').checked;
    const errorEl = document.getElementById('bg-error');

    if (!reason || reason.length < 10) {
        errorEl.textContent = 'Please provide a detailed reason (at least 10 characters)';
        errorEl.style.display = 'block';
        return;
    }
    if (isNaN(duration) || duration < 15 || duration > 480) {
        errorEl.textContent = 'Duration must be between 15 and 480 minutes';
        errorEl.style.display = 'block';
        return;
    }
    errorEl.style.display = 'none';

    if (!isDrill && !confirm('Are you sure you want to activate break-glass for ' + aspect + '? This bypasses normal system controls. All SuperAdmins will be notified.')) return;

    var res = await apiPost('/break-glass/activate', {
        aspect: aspect,
        reason: reason,
        durationMinutes: duration,
        isDrill: isDrill
    });
    if (res) {
        // ActivateBreakGlass logs EntityId = aspect (not the session id) — §5.4 contract.
        toast('Break-glass activated for ' + aspect, 'warning', auditToastAction(aspect));
        loadBreakGlass();
    }
}

async function revokeBreakGlass(id) {
    var reason = prompt('Reason for revoking break-glass access:');
    if (!reason) return;
    var res = await apiPost('/break-glass/' + id + '/revoke', { reason: reason });
    if (res) {
        toast('Break-glass session revoked', 'info', auditToastAction(id));
        loadBreakGlass();
    }
}

// ── Error Events ────────────────────────────────────────
async function loadErrorEvents() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const filterParam = '?page=' + state.page + '&pageSize=' + state.pageSize;
    const searchParam = state.search ? '&severity=' + encodeURIComponent(state.search) : '';
    const sourceParam = state.source ? '&source=' + encodeURIComponent(state.source) : '';
    const statusParam = state.status ? '&status=' + encodeURIComponent(state.status) : '';
    // Date range (chart-segment drill-down): fromDate inclusive, toDate exclusive
    // (server compares CreatedAt <= toDate, so pass the day AFTER the picked day).
    const fromParam = state.errorFromDate ? '&fromDate=' + encodeURIComponent(state.errorFromDate + 'T00:00:00Z') : '';
    const toParam = state.errorToDate ? '&toDate=' + encodeURIComponent(state.errorToDate + 'T00:00:00Z') : '';

    const [eventsRes, trendsRes] = await Promise.all([
        apiGet('/error-events' + filterParam + searchParam + sourceParam + statusParam + fromParam + toParam),
        apiGet('/error-events/trends?days=30'),
    ]);

    const items = (eventsRes && eventsRes.items) || [];
    state.totalCount = (eventsRes && eventsRes.totalCount) || 0;
    state.errorEventItems = items;
    const trends = trendsRes;

    function sevBadge(s) {
        if (s === 'Critical') return '<span class="badge badge-red">Critical</span>';
        if (s === 'Error') return '<span class="badge badge-red" style="opacity:0.7">Error</span>';
        if (s === 'Warning') return '<span class="badge badge-yellow">Warning</span>';
        return '<span class="badge badge-gray">' + escapeHtml(s) + '</span>';
    }

    var unresolvedCount = 0;
    const rows = items.map(function(e) {
        if (!e.isResolved) unresolvedCount++;
        const status = e.status || (e.isResolved ? 'Fixed' : 'Open');
        return '<tr>' +
            '<td>' + sevBadge(e.severity) + '</td>' +
            '<td>' + escapeHtml(e.source) + '</td>' +
            '<td>' + escapeHtml(e.category) + '</td>' +
            // One-liner: anything longer than the column width ends with "..." (CSS ellipsis).
            '<td style="max-width:300px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap" title="' + escapeHtml(e.message) + '">' + escapeHtml(e.message) + '</td>' +
            '<td>' + (e.correlationId ? '<code style="font-size:10px">' + escapeHtml(e.correlationId.substring(0, 12)) + '...</code>' : '-') + '</td>' +
            '<td>' + new Date(e.createdAt).toLocaleString() + '</td>' +
            '<td>' + timeToFix(e) + '</td>' +
            '<td>' +
            (status === 'Fixed'
                ? '<span class="badge badge-green" title="' + (e.resolutionNote ? escapeHtml(e.resolutionNote) : 'Fix confirmed') + '">Fixed</span>'
                : '<button class="btn btn-sm btn-outline" onclick="markErrorFixed(\'' + e.id + '\')">Mark as Fixed</button>') +
            '</td>' +
            '<td>' +
            '<button class="btn btn-sm btn-outline action-btn" title="View event details" aria-label="View event details" onclick="showErrorEventDetail(\'' + e.id + '\')">' +
            '<svg viewBox="0 0 24 24"><path d="M1 12s4-8 11-8 11 8 11 8-4 8-11 8-11-8-11-8z"/><circle cx="12" cy="12" r="3"/></svg><span>View</span>' +
            '</button>' +
            '</td>' +
            '</tr>';
    }).join('');

    const trendCards = trends && trends.categoryBreakdown
        ? trends.categoryBreakdown.slice(0, 8).map(function(c) {
            return '<div class="stat-card" style="text-align:center;padding:12px">' +
                '<div class="stat-label">' + escapeHtml(c.category) + '</div>' +
                '<div class="stat-value ' + (c.criticalCount > 0 ? 'red' : '') + '" style="font-size:18px">' + c.count + '</div>' +
                (c.criticalCount > 0 ? '<div class="stat-sub" style="color:var(--danger-text)">' + c.criticalCount + ' critical</div>' : '') +
                '</div>';
        }).join('')
        : '';

    main.innerHTML = `
        <div class="section-header">
            <h2>Error Events</h2>
            <p class="section-subtitle">System-wide error monitoring and trend analysis for all sources (Admin API, User API, Mobile, Background Services).</p>
        </div>
        ${trends ? `
        <div class="stats-grid" style="margin-bottom:20px">
            <div class="stat-card">
                <div class="stat-label">Total (30d)</div>
                <div class="stat-value">${trends.totalErrors || 0}</div>
            </div>
            <div class="stat-card">
                <div class="stat-label">Unresolved</div>
                <div class="stat-value red">${trends.unresolvedCount || 0}</div>
            </div>
            <div class="stat-card">
                <div class="stat-label">Unacknowledged</div>
                <div class="stat-value yellow">${unresolvedCount}</div>
            </div>
        </div>
        ${trendCards ? '<div class="section-header"><h3>Category Breakdown</h3></div><div class="stats-grid" style="margin-bottom:20px">' + trendCards + '</div>' : ''}
        ${trends && trends.dailyTrends && trends.dailyTrends.length > 1 ? `
        <div class="chart-container" style="margin-top:16px">
            <div class="chart-header">
                <h3>Error Trends</h3>
                <div class="chart-tabs">
                    <button class="chart-tab active" data-edays="7" onclick="loadErrorTrendChart(7, this)">7d</button>
                    <button class="chart-tab" data-edays="30" onclick="loadErrorTrendChart(30, this)">30d</button>
                    <button class="chart-tab" data-edays="90" onclick="loadErrorTrendChart(90, this)">90d</button>
                    <span class="chart-tab-sep"></span>
                    <button class="chart-tab active" data-emode="severity" onclick="setErrorTrendMode('severity', this)">Severity</button>
                    <button class="chart-tab" data-emode="source" onclick="setErrorTrendMode('source', this)">By Source</button>
                </div>
            </div>
            <div class="chart-canvas-wrapper">
                <canvas id="errorTrendChart"></canvas>
            </div>
        </div>` : ''}
        ` : ''}
        <div class="search-bar" style="margin-bottom:16px">
            <select id="severityFilter" class="form-select" style="width:auto;margin-right:8px">
                <option value="">All Severities</option>
                <option value="Critical">Critical</option>
                <option value="Error">Error</option>
                <option value="Warning">Warning</option>
                <option value="Info">Info</option>
            </select>
            <select id="sourceFilter" class="form-select" style="width:auto;margin-right:8px">
                <option value="">All Sources</option>
                <option value="Mobile">Mobile</option>
                <option value="WebApi">Web API</option>
                <option value="AdminApi">Admin API</option>
                <option value="BackgroundService">Background</option>
                <option value="FSharpEngine">F# Engine</option>
            </select>
            <select id="statusFilter" class="form-select" style="width:auto;margin-right:8px">
                <option value="">All Statuses</option>
                <option value="Open">Open</option>
                <option value="Fixed">Fixed</option>
            </select>
            <input type="date" id="errorFromDate" class="form-select" style="width:auto;margin-right:8px" title="From date (inclusive)">
            <span style="margin-right:8px;color:#8899b4">\u2192</span>
            <input type="date" id="errorToDate" class="form-select" style="width:auto;margin-right:8px" title="To date (inclusive)">
            <button class="btn btn-sm btn-primary" onclick="applyErrorFilter()">Filter</button>
            <button class="btn btn-sm btn-outline" onclick="clearErrorFilter()">Clear</button>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>Severity</th><th>Source</th><th>Category</th><th>Message</th><th>Correlation ID</th><th>Time</th><th>Time to Fix</th><th>Status</th><th></th></tr></thead>
                <tbody>${rows.length > 0 ? rows : '<tr><td colspan="8" class="text-center text-muted">No error events found</td></tr>'}</tbody>
            </table>
        </div>
        ${renderPagination()}`;

    // Restore the active filter selections (view re-renders keep them).
    const restoredSeverity = document.getElementById('severityFilter');
    if (restoredSeverity) restoredSeverity.value = state.search || '';
    const restoredSource = document.getElementById('sourceFilter');
    if (restoredSource) restoredSource.value = state.source || '';
    const restoredStatus = document.getElementById('statusFilter');
    if (restoredStatus) restoredStatus.value = state.status || '';
    const restoredFrom = document.getElementById('errorFromDate');
    if (restoredFrom) restoredFrom.value = state.errorFromDate || '';
    const restoredTo = document.getElementById('errorToDate');
    if (restoredTo) restoredTo.value = state.errorToDate || '';

    // Auto-load error trend chart on initial view
    if (typeof Chart !== 'undefined' && trends && trends.dailyTrends && trends.dailyTrends.length > 1) {
        setTimeout(() => {
            const firstTab = document.querySelector('.chart-tab[data-edays="7"]');
            if (firstTab) loadErrorTrendChart(7, firstTab);
        }, 200);
    }

    // Auto-refresh error events every 15 seconds while this view is active
    clearAutoRefresh();
    errorEventsRefreshInterval = setInterval(() => {
        const filterParam = '?page=' + state.page + '&pageSize=' + state.pageSize;
        const searchParam = state.search ? '&severity=' + encodeURIComponent(state.search) : '';
        const sourceParam = state.source ? '&source=' + encodeURIComponent(state.source) : '';
        const statusParam = state.status ? '&status=' + encodeURIComponent(state.status) : '';
        const fromParam = state.errorFromDate ? '&fromDate=' + encodeURIComponent(state.errorFromDate + 'T00:00:00Z') : '';
        const toParam = state.errorToDate ? '&toDate=' + encodeURIComponent(state.errorToDate + 'T00:00:00Z') : '';
        apiGet('/error-events' + filterParam + searchParam + sourceParam + statusParam + fromParam + toParam).then(eventsRes => {
            if (!eventsRes || !eventsRes.items) return;
            // Update only the table body and pagination without full re-render
            const newTotalCount = eventsRes.totalCount || 0;
            if (newTotalCount !== state.totalCount) {
                // Count changed — do full refresh
                loadErrorEvents();
            }
        }).catch(() => {});
    }, 15000);
}

function applyErrorFilter() {
    state.search = document.getElementById('severityFilter').value;
    state.source = document.getElementById('sourceFilter') ? document.getElementById('sourceFilter').value : '';
    state.status = document.getElementById('statusFilter') ? document.getElementById('statusFilter').value : '';
    const fromEl = document.getElementById('errorFromDate');
    const toEl = document.getElementById('errorToDate');
    state.errorFromDate = fromEl ? fromEl.value : '';
    state.errorToDate = toEl ? toEl.value : '';
    state.page = 1;
    loadErrorEvents();
}

function clearErrorFilter() {
    state.search = '';
    state.source = '';
    state.status = '';
    state.errorFromDate = '';
    state.errorToDate = '';
    state.page = 1;
    document.getElementById('severityFilter').value = '';
    const sourceEl = document.getElementById('sourceFilter');
    if (sourceEl) sourceEl.value = '';
    const statusEl = document.getElementById('statusFilter');
    if (statusEl) statusEl.value = '';
    const fromEl2 = document.getElementById('errorFromDate');
    if (fromEl2) fromEl2.value = '';
    const toEl2 = document.getElementById('errorToDate');
    if (toEl2) toEl2.value = '';
    loadErrorEvents();
}

// Human time-to-fix: FixedAt − CreatedAt (FixedAt = when the fix landed; falls back
// to ResolvedAt on legacy rows). '-' for unresolved events. Shared by the error-events
// table and the detail modal.
function timeToFix(e) {
    const fixed = e.fixedAt || e.resolvedAt;
    if (e.isResolved && fixed) {
        const ms = new Date(fixed) - new Date(e.createdAt);
        if (ms < 0) return '-';
        const mins = Math.floor(ms / 60000);
        if (mins < 60) return mins + 'm';
        const hrs = Math.floor(mins / 60);
        if (hrs < 48) return hrs + 'h ' + (mins % 60) + 'm';
        const days = Math.floor(hrs / 24);
        return days + 'd ' + (hrs % 24) + 'h';
    }
    return '-';
}

// Marks an error event as Fixed. "Fixed" is only appended when the fix is confirmed —
// the confirming admin and an optional note are recorded in the immutable store.
async function markErrorFixed(id) {
    var note = window.prompt('Confirm the fix — optionally add a resolution note:');
    if (note === null) return; // cancelled

    var res = await apiPost('/error-events/' + id + '/status', { status: 'Fixed', note: note.trim() || null });
    if (res) {
        toast('Error event marked as fixed', 'success');
        loadErrorEvents();
    }
}

// ── Error event detail modal ────────────────────────────────────
async function showErrorEventDetail(id) {
    if (document.getElementById('errorEventDetailModal')) return; // avoid stacking duplicate modals

    // Render immediately from the row data, then enrich with the full detail
    // (including the stack trace) fetched from the detail endpoint.
    var event = (state.errorEventItems || []).find(function(e) { return e.id === id; });
    if (!event) {
        toast('Event not found — refresh the list and try again', 'error');
        return;
    }

    function fieldRow(label, value, mono) {
        if (value === undefined || value === null || value === '') return '';
        return '<div style="display:flex;gap:12px;padding:8px 0;border-bottom:1px solid var(--border);font-size:12px">' +
            '<div style="flex:0 0 130px;color:var(--text-muted);font-weight:600">' + label + '</div>' +
            '<div style="flex:1;word-break:break-word;' + (mono ? 'font-family:monospace;font-size:11px;' : '') + '">' +
            escapeHtml(String(value)) + '</div></div>';
    }

    function renderDetail(e) {
        return fieldRow('Event ID', e.id, true) +
            fieldRow('Severity', e.severity) +
            fieldRow('Source', e.source) +
            fieldRow('Category', e.category) +
            fieldRow('Message', e.message) +
            fieldRow('Exception Type', e.exceptionType, true) +
            fieldRow('HTTP Status', e.httpStatusCode) +
            fieldRow('Correlation ID', e.correlationId, true) +
            fieldRow('User ID', e.userId, true) +
            fieldRow('Occurred At', e.createdAt ? new Date(e.createdAt).toLocaleString() : null) +
            fieldRow('Status', e.status || (e.isResolved ? 'Fixed' : 'Open')) +
            fieldRow('Resolution Note', e.resolutionNote) +
            fieldRow('Fixed At', e.fixedAt ? new Date(e.fixedAt).toLocaleString() : null) +
            fieldRow('Resolved At', e.resolvedAt ? new Date(e.resolvedAt).toLocaleString() : null) +
            fieldRow('Time to Fix', timeToFix(e)) +
            fieldRow('Resolved By', e.resolvedBy) +
            (e.stackTrace ? '<div style="padding:8px 0;border-bottom:1px solid var(--border)">' +
                '<div style="color:var(--text-muted);font-weight:600;margin-bottom:6px">Stack Trace</div>' +
                '<pre style="font-family:monospace;font-size:11px;white-space:pre-wrap;word-break:break-word;background:var(--bg);padding:10px;border-radius:6px;border:1px solid var(--border);margin:0">' +
                escapeHtml(e.stackTrace) + '</pre></div>' : '');
    }

    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.id = 'errorEventDetailModal';
    modal.innerHTML = `
        <div class="modal" style="max-width:680px">
            <div style="display:flex;align-items:flex-start;justify-content:space-between;gap:12px;margin-bottom:4px">
                <h3 style="margin-bottom:4px">Error Event Details</h3>
                <span class="badge badge-${event.severity === 'Critical' || event.severity === 'Error' ? 'red' : event.severity === 'Warning' ? 'yellow' : 'gray'}">${escapeHtml(event.severity)}</span>
            </div>
            <p class="text-muted" style="font-size:13px;margin-bottom:16px">${escapeHtml(event.source)} — ${escapeHtml(event.category)}</p>
            <div id="errorEventDetailBody" style="max-height:60vh;overflow-y:auto;border:1px solid var(--border);border-radius:8px;padding:0 14px;background:var(--bg-card)">${renderDetail(event)}</div>
            <div class="modal-actions" style="margin-top:16px">
                <button class="btn btn-outline" onclick="copyErrorEventDetail('${event.id}')">
                    <svg viewBox="0 0 24 24" style="width:13px;height:13px;fill:none;stroke:currentColor;stroke-width:2;stroke-linecap:round;stroke-linejoin:round;vertical-align:middle;margin-right:4px"><rect x="9" y="9" width="13" height="13" rx="2" ry="2"/><path d="M5 15H4a2 2 0 0 1-2-2V4a2 2 0 0 1 2-2h9a2 2 0 0 1 2 2v1"/></svg>Copy
                </button>
                <button class="btn btn-primary" onclick="this.closest('.modal-overlay').remove()">Close</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', function (e) { if (e.target === modal) modal.remove(); });

    // Enrich with the full detail (stack trace) — best-effort, non-blocking.
    apiGet('/error-events/' + id).then(function(detail) {
        if (!detail) return;
        // Stash the enriched detail so the Copy button includes the stack trace.
        state.errorEventDetail = detail;
        var body = document.getElementById('errorEventDetailBody');
        if (body) body.innerHTML = renderDetail(detail);
    }).catch(function() {});
}

function copyErrorEventDetail(id) {
    // Prefer the enriched detail (includes the stack trace); fall back to the row data.
    var event = (state.errorEventDetail && state.errorEventDetail.id === id) ? state.errorEventDetail
        : (state.errorEventItems || []).find(function(e) { return e.id === id; });
    if (!event) return;
    var lines = [
        'Error Event: ' + event.id,
        'Severity: ' + event.severity,
        'Source: ' + event.source,
        'Category: ' + event.category,
        'Message: ' + event.message,
        'Exception Type: ' + (event.exceptionType || '-'),
        'Correlation ID: ' + (event.correlationId || '-'),
        'HTTP Status: ' + (event.httpStatusCode || '-'),
        'User ID: ' + (event.userId || '-'),
        'Occurred At: ' + (event.createdAt ? new Date(event.createdAt).toLocaleString() : '-'),
        'Status: ' + (event.status || (event.isResolved ? 'Fixed' : 'Open')),
        'Resolution Note: ' + (event.resolutionNote || '-'),
        'Resolved At: ' + (event.resolvedAt ? new Date(event.resolvedAt).toLocaleString() : '-'),
        'Resolved By: ' + (event.resolvedBy || '-')
    ];
    if (event.stackTrace) lines.push('Stack Trace:\n' + event.stackTrace);
    navigator.clipboard.writeText(lines.join('\n')).then(function() {
        toast('Error event copied to clipboard', 'success');
    }).catch(function() {
        // Clipboard API unavailable (non-secure context) — fall back to execCommand.
        var ta = document.createElement('textarea');
        ta.value = lines.join('\n');
        document.body.appendChild(ta);
        ta.select();
        try { document.execCommand('copy'); toast('Error event copied to clipboard', 'success'); } catch (e) { toast('Copy failed', 'error'); }
        ta.remove();
    });
}