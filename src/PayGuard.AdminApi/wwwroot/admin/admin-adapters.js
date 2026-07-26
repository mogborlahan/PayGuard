// ── Adapter Provider Management UI ──────────────────────────────
// Runtime-switchable external service providers dashboard.
// Loaded as a separate script after admin.js — extends the global
// namespace with adapter management functions.
//
// Sidebar link is added via DOM injection in renderSidebarExtension(),
// called from admin.js renderSidebar() via the existing sidebar rendering.

(function() {
    'use strict';

    // ── View Routing ─────────────────────────────────────────────
    // Register the 'adapters' view with the existing refreshView system
    // by patching the window's switch state and adding to the view map.

    // ── Sidebar Link Injection ────────────────────────────────────
    // Patches renderSidebar to add an Adapters link under System section.
    // This runs after admin.js's renderSidebar is defined.

    var originalRenderSidebar = window.renderSidebar;
    if (originalRenderSidebar) {
        window.renderSidebar = function() {
            // Call original renderSidebar
            if (originalRenderSidebar.length > 0) {
                // Function has arguments (shouldn't, but just in case)
                originalRenderSidebar.apply(this, arguments);
            } else {
                originalRenderSidebar();
            }

            // Inject Adapters link into the System section
            // Find the System section and add the button before the Mock Mode button
            var systemSection = document.querySelector('.sidebar-section:last-of-type');
            if (systemSection) {
                var adaptersBtn = document.createElement('button');
                adaptersBtn.className = 'sidebar-link';
                adaptersBtn.setAttribute('data-onclick', "window.loadAdaptersView()");
                adaptersBtn.innerHTML = '<span class="icon"><svg width="16" height="16" viewBox="0 0 24 24"><path d="M18.36 6.64a9 9 0 11-12.73 0"/><line x1="12" y1="2" x2="12" y2="12"/></svg></span> Adapters';

                // Insert before Mock Mode or at end of System section
                var mockBtn = systemSection.parentElement.querySelector('[data-onclick*="mock-settings"]');
                if (mockBtn) {
                    mockBtn.parentNode.insertBefore(adaptersBtn, mockBtn);
                } else {
                    systemSection.parentElement.insertBefore(adaptersBtn, systemSection.nextElementSibling);
                }
            }
        };
    }

    // ── View Functions ───────────────────────────────────────────

    window.loadAdaptersView = function() {
        window.state.view = 'adapters';
        window.state.page = 1;
        window.renderSidebar();
        loadAdaptersContent();
    };

    // Patch refreshView to handle 'adapters'
    var originalRefreshView = window.refreshView;
    if (originalRefreshView) {
        window.refreshView = function() {
            if (window.state.view === 'adapters') {
                loadAdaptersContent();
                return;
            }
            if (originalRefreshView.length > 0) {
                originalRefreshView.apply(this, arguments);
            } else {
                originalRefreshView();
            }
        };
    }

    // ── Load Adapters Content ────────────────────────────────────

    async function loadAdaptersContent() {
        var main = $('mainContent');
        if (!main) return;

        main.innerHTML = '<div class="loading"><div class="spinner"></div><p>Loading adapter status...</p></div>';

        var status = await window.apiGet('/adapter/status');
        if (!status) {
            main.innerHTML = '<div class="empty-state"><div class="icon">' + window.icons['alert-triangle'] + '</div><h3>Failed to load adapter status</h3><p>Check that the backend is running.</p></div>';
            return;
        }

        var html = '<div class="section-header"><h2>Adapter Providers</h2>' +
            '<div class="subtitle">Runtime-switchable external service providers — changes take effect within 30 seconds</div></div>';

        // Payment Adapters
        html += renderAdapterGroup('Payment Providers', status.payment, 'payment');

        // Identity/KYC Adapters
        html += renderAdapterGroup('Identity / KYC Vendors', status.identity, 'identity');

        // IVR, SMS, Email, VoiceOTP adapters are managed via Configuration page
        html += '<div class="card" style="margin-top:20px;padding:16px;background:var(--bg-card);border:1px solid var(--border);border-radius:12px">' +
            '<div class="card-title" style="margin-bottom:8px">About Runtime Provider Switching</div>' +
            '<ul style="margin:0 0 0 16px;font-size:13px;color:var(--text-muted);line-height:1.8">' +
            '<li><strong>SingleActive</strong> — One provider handles all new operations. <em>(default)</em></li>' +
            '<li><strong>ManualFailover</strong> — Admin manually flips the active provider.</li>' +
            '<li><strong>AutomaticFailover</strong> — Health checks trigger automatic route-around on failure.</li>' +
            '<li><strong>UserChoice</strong> — User selects a provider at checkout (payment only).</li>' +
            '<li>A transaction\'s provider is <strong>immutable</strong> once set — failover affects only new transactions.</li>' +
            '<li>For IVR, SMS, Email, and Voice OTP providers, configure via the <strong>Configuration</strong> page using keys: <code>ivr.*</code>, <code>sms.*</code>, <code>email.*</code>, <code>voiceotp.*</code></li>' +
            '<li>Provider config is cached with a <strong>30-second TTL</strong>. Changes propagate automatically.</li>' +
            '</ul></div>' +
            '<button class="btn btn-primary btn-sm" style="margin-top:12px" data-onclick="refreshAdapters()" onclick="refreshAdapters()">Refresh Adapter Status</button>';

        main.innerHTML = html;
    }

    function renderAdapterGroup(groupName, groupData, prefix) {
        if (!groupData) return '';

        var providerCards = (groupData.providers || []).map(function(p) {
            var enabled = p.enabled !== false;
            var healthy = p.healthy !== false;
            var isActive = p.name === groupData.activeProvider;

            return '<div class="adapter-card" style="display:flex;align-items:center;justify-content:space-between;padding:12px 16px;margin-bottom:8px;border:1px solid ' +
                (isActive ? 'var(--success)' : 'var(--border)') + ';border-radius:8px;background:var(--bg-card);' +
                'box-shadow:' + (isActive ? '0 0 0 1px var(--success)' : 'none') + ';' +
                'opacity:' + (enabled ? '1' : '0.5') + '">' +
                '<div style="display:flex;align-items:center;gap:8px">' +
                '<span style="display:inline-block;width:8px;height:8px;border-radius:50%;background:' + (healthy ? 'var(--success)' : 'var(--danger)') + '"></span>' +
                '<div><strong>' + window.esc(p.name) + '</strong>' +
                (isActive ? ' <span class="badge badge-green">Active</span>' : '') +
                (enabled ? '' : ' <span class="badge badge-gray">Disabled</span>') +
                '<div style="font-size:11px;color:var(--text-muted);margin-top:2px">Priority: ' + (p.priority || 99) + ' | ' +
                'Health: ' + (healthy ? 'Healthy' : 'Unhealthy') + ' | ' + window.esc(p.status || '') + '</div></div></div>' +
                '<label style="position:relative;display:inline-block;width:44px;height:24px;cursor:pointer">' +
                '<input type="checkbox" ' + (enabled ? 'checked' : '') +
                ' onchange="toggleProvider(\'' + window.esc(prefix) + '\', \'' + window.esc(p.name) + '\', this.checked)"' +
                ' style="opacity:0;width:0;height:0">' +
                '<span style="position:absolute;cursor:pointer;top:0;left:0;right:0;bottom:0;background:' + (enabled ? 'var(--success)' : 'var(--border)') + ';border-radius:12px;transition:0.3s"></span>' +
                '<span style="position:absolute;height:18px;width:18px;left:3px;bottom:3px;background:white;border-radius:50%;transition:0.3s;' + (enabled ? 'transform:translateX(20px)' : '') + '"></span>' +
                '</label></div>';
        }).join('') || '<div style="padding:16px;text-align:center;color:var(--text-muted)">No providers registered</div>';

        var routingMode = groupData.routingMode || 'SingleActive';
        var activeProvider = groupData.activeProvider || '';

        return '<div class="card" style="margin-bottom:16px">' +
            '<div class="card-title">' + window.esc(groupName) + '</div>' +
            '<div style="display:flex;gap:12px;margin-bottom:12px;flex-wrap:wrap">' +
            '<div style="flex:1;min-width:140px"><label style="font-size:11px;color:var(--text-muted);display:block;margin-bottom:4px">Routing Mode</label>' +
            '<select class="form-select" onchange="setRoutingMode(\'' + window.esc(prefix) + '\', this.value)" style="width:100%;padding:6px 8px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:12px">' +
            ['single', 'manual', 'auto', 'user_choice'].map(function(m) {
                var isSelected = routingMode.toLowerCase().includes(m);
                return '<option value="' + m + '" ' + (isSelected ? 'selected' : '') + '>' +
                    m.charAt(0).toUpperCase() + m.slice(1).replace('_', ' ') + '</option>';
            }).join('') +
            '</select></div>' +
            '<div style="flex:1;min-width:140px"><label style="font-size:11px;color:var(--text-muted);display:block;margin-bottom:4px">Active Provider</label>' +
            '<select class="form-select" onchange="setActiveProvider(\'' + window.esc(prefix) + '\', this.value)" style="width:100%;padding:6px 8px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:12px">' +
            (groupData.providers || []).map(function(p) {
                return '<option value="' + window.esc(p.name) + '" ' + (p.name === activeProvider ? 'selected' : '') + '>' +
                    window.esc(p.name) + '</option>';
            }).join('') +
            '</select></div>' +
            '</div>' + providerCards + '</div>';
    }

    // ── Provider Actions ─────────────────────────────────────────

    window.toggleProvider = async function(prefix, name, enabled) {
        var endpoint = prefix === 'payment' ? '/adapter/payment/' + encodeURIComponent(name) + '/toggle'
            : prefix === 'identity' ? '/adapter/identity/' + encodeURIComponent(name) + '/toggle'
            : null;
        if (!endpoint) { window.toast('Toggle not available for ' + prefix, 'error'); return; }

        var res = await window.apiPut(endpoint, { enabled: enabled });
        if (res) {
            window.toast((enabled ? 'Enabled' : 'Disabled') + ' ' + name, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to toggle ' + name, 'error');
        }
    };

    window.setRoutingMode = async function(prefix, mode) {
        var endpoint = prefix === 'payment' ? '/adapter/payment/routing-mode'
            : null;
        if (!endpoint) { window.toast('Routing mode not available for ' + prefix, 'error'); return; }

        var res = await window.apiPut(endpoint, { mode: mode });
        if (res) {
            window.toast('Routing mode set to ' + mode, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set routing mode', 'error');
        }
    };

    window.setActiveProvider = async function(prefix, name) {
        var endpoint = prefix === 'payment' ? '/adapter/payment/active-provider'
            : prefix === 'identity' ? '/adapter/identity/active-provider'
            : null;
        if (!endpoint) { window.toast('Active provider not available for ' + prefix, 'error'); return; }

        var res = await window.apiPut(endpoint, { providerName: name });
        if (res) {
            window.toast('Active provider set to ' + name, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set active provider', 'error');
        }
    };

    window.refreshAdapters = function() {
        loadAdaptersContent();
    };

})();
