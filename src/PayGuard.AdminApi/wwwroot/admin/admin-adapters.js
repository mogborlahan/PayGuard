// ── Adapter Provider Management UI ──────────────────────────────
// Runtime-switchable external service providers dashboard.
// Loaded as a separate script after admin.js.
//
// NOTE: admin.js already has a built-in adapters view (loadAdapters())
// with sidebar nav item and full CRUD. This file provides a standalone
// alternative that can be used independently. The built-in admin.js
// version is the primary one; this file is kept for reference/modular use.
//
// API base: adapter routes are at /api/v1/adapter (no /admin/ prefix).
// We use apiRequest() directly (not apiGet/apiPut) to avoid the admin prefix.

(function() {
    'use strict';

    var ADAPTER_API = '/api/v1/adapter';

    // ── View Functions ───────────────────────────────────────────

    window.loadAdaptersView = function() {
        window.state.view = 'adapters';
        window.state.page = 1;
        window.renderSidebar();
        loadAdaptersContent();
    };

    // ── Load Adapters Content ────────────────────────────────────

    async function loadAdaptersContent() {
        var main = document.getElementById('mainContent');
        if (!main) return;

        main.innerHTML = '<div class="loading"><div class="spinner"></div><p>Loading adapter status...</p></div>';

        var status = await window.apiRequest('GET', ADAPTER_API + '/status');
        if (!status) {
            main.innerHTML = '<div class="empty-state"><h3>Failed to load adapter status</h3>' +
                '<p>Check that the backend is running.</p></div>';
            return;
        }

        var html = '<div class="section-header"><h2>Adapter Providers</h2>' +
            '<p class="section-subtitle">Runtime-switchable external service providers — changes take effect within 30 seconds.</p></div>';

        // Payment, Identity, IVR, Email sections
        html += renderAdapterGroup('Payment Providers', status.payment, 'payment');
        html += renderAdapterGroup('Identity / KYC Vendors', status.identity, 'identity');
        html += renderAdapterGroup('IVR / Telephony', status.ivr, 'ivr');
        html += renderAdapterGroup('Email (SMTP / API)', status.email, 'email');

        // Info card
        html += '<div class="card" style="margin-top:20px;padding:16px;background:var(--bg-card);border:1px solid var(--border);border-radius:12px">' +
            '<h4 style="margin-bottom:8px">About Runtime Provider Switching</h4>' +
            '<ul style="margin:0 0 0 16px;font-size:13px;color:var(--text-muted);line-height:1.8">' +
            '<li><strong>SingleActive</strong> — One provider handles all new operations. <em>(default)</em></li>' +
            '<li><strong>ManualFailover</strong> — Admin manually flips the active provider.</li>' +
            '<li><strong>AutomaticFailover</strong> — Health checks trigger automatic route-around on failure.</li>' +
            '<li><strong>UserChoice</strong> — User selects a provider at checkout (payment only).</li>' +
            '<li>A transaction\'s provider is <strong>immutable</strong> once set — failover affects only new transactions.</li>' +
            '<li>For SMS, Email, and Voice OTP providers, configure via the <strong>Configuration</strong> page.</li>' +
            '<li>Provider config is cached with a <strong>30-second TTL</strong>. Changes propagate automatically.</li>' +
            '</ul></div>' +
            '<button class="btn btn-primary btn-sm" style="margin-top:12px" onclick="refreshAdapters()">Refresh Adapter Status</button>';

        main.innerHTML = html;
    }

    function renderAdapterGroup(groupName, groupData, prefix) {
        if (!groupData) {
            return '<div class="card" style="margin-bottom:16px;padding:16px">' +
                '<h4>' + escapeHtml(groupName) + '</h4>' +
                '<p class="text-muted">No providers configured for this type.</p></div>';
        }

        var routingModes = ['SingleActive', 'ManualFailover', 'AutomaticFailover', 'UserChoice'];
        var currentMode = groupData.routingMode || 'SingleActive';
        var activeProvider = groupData.activeProvider || '';

        // Provider rows
        var providerCards = (groupData.providers || []).map(function(p) {
            var enabled = p.enabled !== false;
            var healthy = p.healthy !== false;
            var isActive = p.name === activeProvider;
            var borderColor = isActive ? 'var(--success)' : 'var(--border)';
            var boxShadow = isActive ? '0 0 0 1px var(--success)' : 'none';
            var opacity = enabled ? '1' : '0.5';
            var pName = escapeHtml(p.name);
            var pNameEnc = encodeURIComponent(p.name);

            return '<div class="adapter-card" style="display:flex;align-items:center;justify-content:space-between;padding:12px 16px;margin-bottom:8px;' +
                'border:1px solid ' + borderColor + ';border-radius:8px;background:var(--bg-card);' +
                'box-shadow:' + boxShadow + ';opacity:' + opacity + '">' +
                '<div style="display:flex;align-items:center;gap:8px;flex:1">' +
                '<span style="display:inline-block;width:8px;height:8px;border-radius:50%;background:' + (healthy ? 'var(--success)' : 'var(--danger)') + '"></span>' +
                '<div><strong>' + pName + '</strong>' +
                (isActive ? ' <span class="badge badge-green">Active</span>' : '') +
                (enabled ? '' : ' <span class="badge badge-gray">Disabled</span>') +
                '<div style="font-size:11px;color:var(--text-muted);margin-top:2px">' +
                'Priority: <span id="prio-' + prefix + '-' + pNameEnc + '">' + (p.priority || 99) + '</span> | ' +
                'Health: ' + (healthy ? 'Healthy' : 'Unhealthy') +
                ' | <a href="#" onclick="editPriority(\'' + prefix + '\', \'' + pNameEnc + '\');return false" style="font-size:11px;color:var(--primary)">Edit Priority</a>' +
                '</div></div></div>' +
                '<label style="position:relative;display:inline-block;width:44px;height:24px;cursor:pointer;flex-shrink:0">' +
                '<input type="checkbox" ' + (enabled ? 'checked' : '') +
                ' onchange="toggleAdapterProvider(\'' + prefix + '\', \'' + pNameEnc + '\', this.checked)"' +
                ' style="opacity:0;width:0;height:0">' +
                '<span style="position:absolute;cursor:pointer;top:0;left:0;right:0;bottom:0;background:' + (enabled ? 'var(--success)' : 'var(--border)') + ';border-radius:12px;transition:0.3s"></span>' +
                '<span style="position:absolute;height:18px;width:18px;left:3px;bottom:3px;background:white;border-radius:50%;transition:0.3s;' + (enabled ? 'transform:translateX(20px)' : '') + '"></span>' +
                '</label></div>';
        }).join('') || '<div style="padding:16px;text-align:center;color:var(--text-muted)">No providers registered</div>';

        // Routing mode options
        var routingOptions = routingModes.map(function(m) {
            var sel = (m === currentMode) ? 'selected' : '';
            return '<option value="' + m + '" ' + sel + '>' + m + '</option>';
        }).join('');

        // Active provider options
        var providerOptions = (groupData.providers || []).map(function(p) {
            var sel = (p.name === activeProvider) ? 'selected' : '';
            return '<option value="' + escapeHtml(p.name) + '" ' + sel + '>' + escapeHtml(p.name) + '</option>';
        }).join('');

        return '<div class="card" style="margin-bottom:16px;padding:20px">' +
            '<h4 style="margin-bottom:12px">' + escapeHtml(groupName) + '</h4>' +
            '<div style="display:flex;gap:12px;margin-bottom:12px;flex-wrap:wrap">' +
            '<div style="flex:1;min-width:140px">' +
            '<label class="form-label-compact">Routing Mode</label>' +
            '<div style="display:flex;gap:6px">' +
            '<select id="routing-mode-' + prefix + '" class="form-select" style="flex:1;font-size:12px">' + routingOptions + '</select>' +
            '<button class="btn btn-xs btn-primary" onclick="applyRoutingMode(\'' + prefix + '\')">Apply</button>' +
            '</div></div>' +
            '<div style="flex:1;min-width:140px">' +
            '<label class="form-label-compact">Active Provider</label>' +
            '<div style="display:flex;gap:6px">' +
            '<select id="active-provider-' + prefix + '" class="form-select" style="flex:1;font-size:12px">' + providerOptions + '</select>' +
            '<button class="btn btn-xs btn-primary" onclick="applyActiveProvider(\'' + prefix + '\')">Apply</button>' +
            '</div></div>' +
            '</div>' + providerCards + '</div>';
    }

    // ── Provider Actions ─────────────────────────────────────────

    window.toggleAdapterProvider = async function(prefix, name, enabled) {
        var endpoint = ADAPTER_API + '/' + prefix + '/' + name + '/toggle';
        var res = await window.apiRequest('PUT', endpoint, { enabled: enabled });
        if (res) {
            window.toast((enabled ? 'Enabled' : 'Disabled') + ' provider', 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to toggle provider', 'error');
        }
    };

    window.applyRoutingMode = async function(prefix) {
        var select = document.getElementById('routing-mode-' + prefix);
        if (!select) return;
        var mode = select.value;
        if (!mode) return;
        var endpoint = ADAPTER_API + '/' + prefix + '/routing-mode';
        var res = await window.apiRequest('PUT', endpoint, { mode: mode });
        if (res) {
            window.toast('Routing mode set to ' + mode, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set routing mode', 'error');
        }
    };

    window.applyActiveProvider = async function(prefix) {
        var select = document.getElementById('active-provider-' + prefix);
        if (!select) return;
        var name = select.value;
        if (!name) return;
        var endpoint = ADAPTER_API + '/' + prefix + '/active-provider';
        var res = await window.apiRequest('PUT', endpoint, { providerName: name });
        if (res) {
            window.toast('Active provider set to ' + name, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set active provider', 'error');
        }
    };

    window.editPriority = async function(prefix, name) {
        var currentEl = document.getElementById('prio-' + prefix + '-' + name);
        var current = currentEl ? currentEl.textContent : '99';
        var newPriority = prompt('Enter new priority for this provider (current: ' + current + ', lower = higher priority):', current);
        if (!newPriority || newPriority === current) return;
        var priority = parseInt(newPriority, 10);
        if (isNaN(priority) || priority < 0 || priority > 999) {
            window.toast('Priority must be a number between 0 and 999', 'error');
            return;
        }
        var endpoint = ADAPTER_API + '/' + prefix + '/' + name + '/priority';
        var res = await window.apiRequest('PUT', endpoint, { priority: priority });
        if (res) {
            window.toast('Priority set to ' + priority, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set priority', 'error');
        }
    };

    window.refreshAdapters = function() {
        loadAdaptersContent();
    };

})();
