const fs = require('fs');
let content = fs.readFileSync('src/PayGuard.AdminApi/wwwroot/admin/admin.js', 'utf8');

// ── Step 1: Replace renderSidebar() ──
const oldRenderSidebar = 'function renderSidebar() {\n    const nav = [\n        { id: \'dashboard\', label: \'Dashboard\', icon: \'<path d="M3 9l9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><polyline points="9 22 9 12 15 12 15 22"/>\' },\n        { id: \'users\', label: \'Users\', icon: \'<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>\' },\n        { id: \'transactions\', label: \'Transactions\', icon: \'<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/><polyline points="10 9 9 9 8 9"/>\' },\n        { id: \'kyc\', label: \'KYC Reviews\', icon: \'<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>\' },\n        { id: \'disputes\', label: \'Disputes\', icon: \'<circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>\' },\n        { id: \'payments\', label: \'Payments\', icon: \'<line x1="12" y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6"/>\' },\n        { id: \'config\', label: \'Config\', icon: \'<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1 0 2.83 2 2 0 0 1-2.83 0l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-2 2 2 2 0 0 1-2-2v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83 0 2 2 0 0 1 0-2.83l.06-.06A1.65 1.65 0 0 0 4.68 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1-2-2 2 2 0 0 1 2-2h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 0-2.83 2 2 0 0 1 2.83 0l.06.06A1.65 1.65 0 0 0 9 4.68a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 2-2 2 2 0 0 1 2 2v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 0 2 2 0 0 1 0 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 2 2 2 2 0 0 1-2 2h-.09a1.65 1.65 0 0 0-1.51 1z"/>\' },\n        { id: \'kyb\', label: \'KYB Threshold\', icon: \'<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>\' },\n        { id: \'approvals\', label: \'Approvals\', icon: \'<polyline points="9 11 12 14 22 4"/><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11"/>\' },\n        { id: \'adapters\', label: \'Adapters\', icon: \'<path d="M4 9V5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4"/><path d="M2 9h20v6H2z"/><path d="M4 15v4a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4"/>\' },\n        { id: \'rules\', label: \'Escrow Rules\', icon: \'<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="9" y1="15" x2="15" y2="15"/>\' },\n        { id: \'audit\', label: \'Audit Logs\', icon: \'<path d="M12 20h9"/><path d="M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z"/>\' },\n        { id: \'lockdown\', label: \'Lockdown\', icon: \'<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>\' },\n        { id: \'mock\', label: \'Mock Mode\', icon: \'<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>\' },\n    ];\n\n    // Save sidebar scroll position before re-render\n    const oldSidebar = document.querySelector(\'.sidebar-nav\');\n    const savedScrollTop = oldSidebar ? oldSidebar.scrollTop : 0;\n\n    const sidebarHtml = `\n        <aside class="sidebar">\n            <div class="sidebar-logo">PayGuard Admin</div>\n            <div class="sidebar-refresh-row">\n                <button class="sidebar-link" onclick="refreshView()">\n                    ${sidebarIcon(\'<polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>\')} Refresh current view\n                </button>\n            </div>\n            <nav class="sidebar-nav">\n                ${nav.map(n => `\n                    <button class="sidebar-link ${state.view === n.id ? \'active\' : \'\'}"\n                            onclick="switchView(\'${n.id}\')">\n                        ${sidebarIcon(n.icon)} ${n.label}\n                    </button>\n                `).join(\'\')}\n            </nav>\n            <div class="sidebar-footer">\n                <button class="sidebar-link" onclick="handleLogout()">\n                    ${sidebarIcon(\'<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/>\')} Sign Out\n                </button>\n            </div>\n        </aside>\n        <main class="main" id="mainContent"></main>`;\n\n    document.getElementById(\'app\').innerHTML = sidebarHtml;\n\n    // Restore sidebar scroll position after re-render\n    requestAnimationFrame(() => {\n        const newSidebar = document.querySelector(\'.sidebar-nav\');\n        if (newSidebar) newSidebar.scrollTop = savedScrollTop;\n    });\n}';

const newRenderSidebar = `function renderSidebar() {
    // Define nav items organized by section
    const mainNav = [
        { id: 'dashboard', label: 'Dashboard', icon: '<path d="M3 9l9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><polyline points="9 22 9 12 15 12 15 22"/>' },
        { id: 'transactions', label: 'Transactions', icon: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/><polyline points="10 9 9 9 8 9"/>' },
        { id: 'kyc', label: 'KYC Reviews', icon: '<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>' },
        { id: 'disputes', label: 'Disputes', icon: '<circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>' },
        { id: 'payments', label: 'Payments', icon: '<line x1="12" y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6"/>' },
        { id: 'config', label: 'Config', icon: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1 0 2.83 2 2 0 0 1-2.83 0l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-2 2 2 2 0 0 1-2-2v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83 0 2 2 0 0 1 0-2.83l.06-.06A1.65 1.65 0 0 0 4.68 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1-2-2 2 2 0 0 1 2-2h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 0-2.83 2 2 0 0 1 2.83 0l.06.06A1.65 1.65 0 0 0 9 4.68a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 2-2 2 2 0 0 1 2 2v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 0 2 2 0 0 1 0 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 2 2 2 2 0 0 1-2 2h-.09a1.65 1.65 0 0 0-1.51 1z"/>' },
        { id: 'kyb', label: 'KYB Threshold', icon: '<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>' },
        { id: 'approvals', label: 'Approvals', icon: '<polyline points="9 11 12 14 22 4"/><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11"/>' },
        { id: 'rules', label: 'Escrow Rules', icon: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="9" y1="15" x2="15" y2="15"/>' },
    ];

    const userNav = [
        { id: 'appusers', label: 'App Users', icon: '<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>' },
    ];

    const settingsNav = [
        { id: 'teams', label: 'Teams', icon: '<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>' },
        { id: 'mock', label: 'Mock Mode', icon: '<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>' },
        { id: 'lockdown', label: 'Lockdown', icon: '<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>' },
        { id: 'audit', label: 'Audit Logs', icon: '<path d="M12 20h9"/><path d="M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z"/>' },
        { id: 'adapters', label: 'Adapters', icon: '<path d="M4 9V5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4"/><path d="M2 9h20v6H2z"/><path d="M4 15v4a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4"/>' },
    ];

    function renderNavGroup(items) {
        return items.map(n => \`
            <button class="sidebar-link \${state.view === n.id ? 'active' : ''}"
                    onclick="switchView('\${n.id}')">
                \${sidebarIcon(n.icon)} \${n.label}
            </button>
        \`).join('');
    }

    // Save sidebar scroll position before re-render
    const oldSidebar = document.querySelector('.sidebar-nav');
    const savedScrollTop = oldSidebar ? oldSidebar.scrollTop : 0;

    const sidebarHtml = \`
        <aside class="sidebar">
            <div class="sidebar-logo">PayGuard Admin</div>
            <div class="sidebar-refresh-row">
                <button class="sidebar-link" onclick="refreshView()">
                    \${sidebarIcon('<polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>')} Refresh current view
                </button>
            </div>
            <nav class="sidebar-nav">
                <div class="sidebar-section">MAIN</div>
                \${renderNavGroup(mainNav)}
                <div class="sidebar-section">USERS</div>
                \${renderNavGroup(userNav)}
                <div class="sidebar-section">SETTINGS</div>
                \${renderNavGroup(settingsNav)}
            </nav>
            <div class="sidebar-footer">
                <button class="sidebar-link" onclick="handleLogout()">
                    \${sidebarIcon('<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/>')} Sign Out
                </button>
            </div>
        </aside>
        <main class="main" id="mainContent"></main>\`;

    document.getElementById('app').innerHTML = sidebarHtml;

    // Restore sidebar scroll position after re-render
    requestAnimationFrame(() => {
        const newSidebar = document.querySelector('.sidebar-nav');
        if (newSidebar) newSidebar.scrollTop = savedScrollTop;
    });
}`;

// Replace renderSidebar
const idx1 = content.indexOf(oldRenderSidebar);
if (idx1 === -1) { console.error('ERROR: Could not find renderSidebar function'); process.exit(1); }
content = content.replace(oldRenderSidebar, newRenderSidebar);

// ── Step 2: Replace switchView() ──
const oldSwitchView = `function switchView(view) {
    state.view = view;
    state.page = 1;
    state.search = '';
    renderSidebar();
    switch (view) {
        case 'dashboard': loadDashboard(); break;
        case 'users': loadUsers(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
    }
}`;

const newSwitchView = `function switchView(view) {
    state.view = view;
    state.page = 1;
    state.search = '';
    renderSidebar();
    switch (view) {
        case 'dashboard': loadDashboard(); break;
        case 'appusers': loadAppUsers(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
        case 'teams': loadTeams(); break;
    }
}`;

const idx2 = content.indexOf(oldSwitchView);
if (idx2 === -1) { console.error('ERROR: Could not find switchView function'); process.exit(1); }
content = content.replace(oldSwitchView, newSwitchView);

// ── Step 3: Replace refreshView() ──
const oldRefreshView = `function refreshView() {
    switch (state.view) {
        case 'dashboard': loadDashboard(); break;
        case 'users': loadUsers(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'rules': loadRules(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
    }
}`;

const newRefreshView = `function refreshView() {
    switch (state.view) {
        case 'dashboard': loadDashboard(); break;
        case 'appusers': loadAppUsers(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'rules': loadRules(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
        case 'teams': loadTeams(); break;
    }
}`;

const idx3 = content.indexOf(oldRefreshView);
if (idx3 === -1) { console.error('ERROR: Could not find refreshView function'); process.exit(1); }
content = content.replace(oldRefreshView, newRefreshView);

// ── Step 4: Rename loadUsers to loadAppUsers and update title ──
const oldLoadUsersTitle = '<div class="section-header"><h2>Users</h2></div>';
content = content.replace(oldLoadUsersTitle, '<div class="section-header"><h2>App Users</h2></div>');

// The loadUsers function is called from disableUser and enableUser - update those references
const oldDisableUser = `async function disableUser(id) {
    if (!confirm('Disable this user?')) return;
    await apiPost(\`/users/\${id}/disable\`, { reason: 'Disabled by admin' });
    toast('User disabled', 'success');
    loadUsers();
}`;

const newDisableUser = `async function disableUser(id) {
    if (!confirm('Disable this user?')) return;
    await apiPost(\`/users/\${id}/disable\`, { reason: 'Disabled by admin' });
    toast('User disabled', 'success');
    loadAppUsers();
}`;

content = content.replace(oldDisableUser, newDisableUser);

const oldEnableUser = `async function enableUser(id) {
    await apiPost(\`/users/\${id}/enable\`);
    toast('User enabled', 'success');
    loadUsers();
}`;

const newEnableUser = `async function enableUser(id) {
    await apiPost(\`/users/\${id}/enable\`);
    toast('User enabled', 'success');
    loadAppUsers();
}`;

content = content.replace(oldEnableUser, newEnableUser);

// Rename the function declaration
content = content.replace('async function loadUsers() {', 'async function loadAppUsers() {');

// ── Step 5: Add loadTeams() function before loadLockdown ──
const teamsFunction = `
// ── Teams (Admin Team Management) ──────────────────────────
async function loadTeams() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const res = await apiGet('/users?page=1&pageSize=100');
    if (!res) { main.innerHTML = '<p>Failed to load team members</p>'; return; }

    // Filter to admin team members (users with admin roles)
    const adminRoles = ['SuperAdmin', 'Admin', 'SupportAgent', 'Viewer', 'Auditor', 'ComplianceOfficer'];
    const adminMembers = res.items.filter(u =>
        u.roles && u.roles.some(r => adminRoles.includes(r))
    );

    const rows = adminMembers.map(m => \`
        <tr>
            <td>\${escapeHtml(m.firstName)} \${escapeHtml(m.lastName)}</td>
            <td>\${escapeHtml(m.email)}</td>
            <td>\${m.roles.map(r => '<span class="badge badge-blue">\${escapeHtml(r)}</span>').join(' ')}</td>
            <td><span class="badge badge-\${m.isDisabled ? 'red' : 'green'}">\${m.isDisabled ? 'Disabled' : 'Active'}</span></td>
            <td>
                <button class="btn btn-sm btn-outline" onclick="showTeamMemberDetail('\${m.id}')">Manage</button>
            </td>
        </tr>\`).join('');

    main.innerHTML = \`
        <div class="section-header"><h2>Team Members</h2>
            <div>
                <p class="section-subtitle" style="margin-bottom:0">Manage admin team members and their roles. Admins have access to the PayGuard Admin Portal.</p>
            </div>
            <div>
                <button class="btn btn-primary btn-sm" onclick="showInviteTeamMember()">+ Invite Admin</button>
            </div>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>Name</th><th>Email</th><th>Roles</th><th>Status</th><th>Actions</th></tr></thead>
                <tbody>\${rows.length > 0 ? rows : '<tr><td colspan="5" class="text-center text-muted">No admin team members found</td></tr>'}</tbody>
            </table>
        </div>
        <div class="card" style="margin-top:20px">
            <h4 style="margin-bottom:12px">Admin Roles Reference</h4>
            <div style="display:grid;grid-template-columns:repeat(auto-fill,minmax(200px,1fr));gap:8px;font-size:13px">
                <div><span class="badge badge-blue">SuperAdmin</span> — Full access to all features</div>
                <div><span class="badge badge-blue">Admin</span> — Platform management access</div>
                <div><span class="badge badge-blue">SupportAgent</span> — Support/dispute resolution</div>
                <div><span class="badge badge-blue">Viewer</span> — Read-only dashboard access</div>
                <div><span class="badge badge-blue">Auditor</span> — Audit log and report access</div>
                <div><span class="badge badge-blue">ComplianceOfficer</span> — KYC/KYB review access</div>
            </div>
        </div>\`;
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
        '<div class="stat-card"><div class="stat-label">KYC Status</div>' + (user.kycStatus || 'Unverified') + '</div>' +
        '<div class="stat-card"><div class="stat-label">Joined</div>' + (user.createdAt ? new Date(user.createdAt).toLocaleDateString() : '-') + '</div>' +
        '<div class="stat-card"><div class="stat-label">User ID</div><code style="font-size:11px">' + user.id + '</code></div>' +
        '</div>' +
        '<div style="border-top:1px solid var(--border);padding-top:16px;margin-bottom:16px">' +
        '<h4 style="margin-bottom:8px">Team Member Actions</h4>' +
        '<div style="display:flex;gap:6px;flex-wrap:wrap">' +
        (user.isDisabled
            ? '<button class="btn btn-sm btn-primary" onclick="enableUser(\\'' + user.id + '\\');this.closest(\\'.modal-overlay\\').remove()">Enable User</button>'
            : '<button class="btn btn-sm btn-danger" onclick="disableUser(\\'' + user.id + '\\');this.closest(\\'.modal-overlay\\').remove()">Disable User</button>') +
        '<button class="btn btn-sm btn-outline" onclick="manageUserRoles(\\'' + user.id + '\\', \\'' + escapeHtml(currentRoles) + '\\')">Manage Roles</button>' +
        '<button class="btn btn-sm btn-danger" onclick="revokeUserTokens(\\'' + user.id + '\\')">Revoke Tokens</button>' +
        '<button class="btn btn-sm btn-danger" onclick="clearUserDevice(\\'' + user.id + '\\')">Clear Device</button>' +
        '</div>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline" onclick="this.closest(\\'.modal-overlay\\').remove()">Close</button>' +
        '</div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}

async function showInviteTeamMember() {
    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML =
        '<div class="modal" style="max-width:500px">' +
        '<h3>Invite Team Member</h3>' +
        '<p class="section-subtitle">Send an invitation to join the admin team. The invitee will receive an email with setup instructions.</p>' +
        '<div class="form-group">' +
        '<label>Email Address</label>' +
        '<input type="email" id="inviteEmail" placeholder="admin@example.com" style="width:100%">' +
        '</div>' +
        '<div class="form-group">' +
        '<label>Role</label>' +
        '<select id="inviteRole" style="width:100%">' +
        '<option value="Admin">Admin</option>' +
        '<option value="SupportAgent">Support Agent</option>' +
        '<option value="Viewer">Viewer</option>' +
        '<option value="Auditor">Auditor</option>' +
        '<option value="ComplianceOfficer">Compliance Officer</option>' +
        '</select>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline" onclick="this.closest(\\'.modal-overlay\\').remove()">Cancel</button>' +
        '<button class="btn btn-primary" onclick="inviteTeamMember()">Send Invitation</button>' +
        '</div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}

async function inviteTeamMember() {
    const email = document.getElementById('inviteEmail').value.trim();
    const role = document.getElementById('inviteRole').value;
    if (!email) { toast('Email is required', 'error'); return; }
    const res = await apiPost('/users/invite', { email, role, isAdmin: true });
    if (res) {
        toast('Invitation sent to ' + email, 'success');
        document.querySelector('.modal-overlay').remove();
        loadTeams();
    }
}
`;

// Insert loadTeams before loadLockdown
const lockdownMarker = 'async function loadLockdown()';
const idx4 = content.indexOf(lockdownMarker);
if (idx4 === -1) { console.error('ERROR: Could not find loadLockdown function'); process.exit(1); }
content = content.slice(0, idx4) + teamsFunction + '\n\n' + content.slice(idx4);

// Write result
fs.writeFileSync('src/PayGuard.AdminApi/wwwroot/admin/admin.js', content);
console.log('All replacements complete. File written successfully.');
