/* 
   JS  PayGuard Test App  Notifications
    */

async function loadNotifications() {
    renderLoading();
    const main = $('mainContent');
    const notifs = await apiGet('/notifications?unreadOnly=false');
    const items = Array.isArray(notifs) ? notifs : [];
    state._lastNotifications = items;

    main.innerHTML =
    '<div class="section-header"><h2>Notifications</h2><div class="subtitle">Stay informed about your transactions</div>'+
        '<div class="actions">'+
            '<button class="btn btn-sm btn-purple" onclick="showDigest()"> Digest</button>'+
            '<button class="btn btn-sm btn-success" onclick="markAllRead()"> Mark All Read</button>'+
            '<button class="btn btn-sm btn-outline" onclick="loadNotifications()">'+iconSvg('refresh')+' Refresh</button>'+
            '<button class="btn btn-sm btn-outline" onclick="showNotificationPreferences()"> Preferences</button>'+
        '</div></div>'+
    (items.length === 0 ? '<div class="empty-state"><div class="icon" style="font-size:40px"></div><h3>No notifications</h3><p>You\'re all caught up!</p></div>'
        : '<div id="notifList">'+items.map(n =>
            '<div class="card" style="cursor:pointer;padding:14px;'+(n.readAt?'':'border-left:3px solid var(--accent)')+'" onclick="markRead(\''+n.id+'\')">'+
                '<div style="display:flex;justify-content:space-between;align-items:flex-start">'+
                    '<div><strong>'+esc(n.subject||n.type||'Notification')+'</strong>'+
                    '<div style="font-size:12px;color:var(--text-muted);margin-top:2px">'+esc(n.body||'')+'</div></div>'+
                    '<div style="text-align:right;flex-shrink:0;margin-left:12px">'+
                        '<div style="font-size:11px;color:var(--text-dim)">'+formatDateTime(n.createdAt)+'</div>'+
                        '<div style="margin-top:4px">'+statusBadge(n.type||'Info')+'</div></div>'+
                '</div></div>'
        ).join('')+'</div>');
}

//  Mark as Read 
async function markRead(id) {
    await apiPost('/notifications/'+id+'/read');
    loadNotifications();
}

//  Mark All Read 
async function markAllRead() {
    const items = state._lastNotifications || [];
    const ids = items.filter(n => !n.readAt).map(n => n.id);
    if (ids.length === 0) { toast('No unread notifications.', 'info'); return; }
    if (!confirm('Mark '+ids.length+' unread notifications as read?')) return;
    for (const id of ids) {
        await apiPost('/notifications/'+id+'/read');
    }
    toast('Marked '+ids.length+' notifications as read!', 'success');
    loadNotifications();
}

//  Notification Preferences 
async function showNotificationPreferences() {
    const prefs = await apiGet('/notifications/preferences');
    if (!prefs) return;
    const items = Array.isArray(prefs) ? prefs : [];
    closeModal();

    openModal(520,
        '<h3> Notification Preferences</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Choose which events and channels you want to receive notifications on.</p>'+
        (items.length > 0 ?
            '<div class="table-container"><table><thead><tr><th>Event Type</th><th>Channel</th><th>Status</th><th></th></tr></thead><tbody>'+
            items.map((p, i) =>
                '<tr><td><span class="badge badge-blue">'+esc(p.eventType||'All')+'</span></td>'+
                '<td><span class="badge badge-gray">'+esc(p.channel||'-')+'</span></td>'+
                '<td>'+(p.isEnabled ? '<span class="badge badge-green">Enabled</span>' : '<span class="badge badge-red">Disabled</span>')+'</td>'+
                '<td><button class="btn btn-sm '+(p.isEnabled?'btn-warning':'btn-success')+'" onclick="togglePreference('+i+',\''+esc(p.eventType)+'\',\''+esc(p.channel)+'\','+(''+p.isEnabled).toLowerCase()+')">'+(p.isEnabled?' Disable':' Enable')+'</button></td></tr>'
            ).join('')+'</tbody></table></div>'
            : '<div class="empty-state"><p style="color:var(--text-muted);margin-bottom:16px">No custom preferences set.</p></div>')+
        '<div class="modal-section-title" style="margin-top:16px">Add New Preference</div>'+
        '<div class="form-row">'+
            '<div class="form-group"><label>Event Type</label><div class="select-wrapper"><select id="prefEventType">'+
                '<option value="*">All Events</option>'+
                '<option value="transaction.created">Transaction Created</option>'+
                '<option value="transaction.funded">Transaction Funded</option>'+
                '<option value="transaction.delivered">Transaction Delivered</option>'+
                '<option value="transaction.released">Transaction Released</option>'+
                '<option value="dispute.opened">Dispute Opened</option>'+
                '<option value="dispute.resolved">Dispute Resolved</option>'+
                '<option value="kyc.verified">KYC Verified</option>'+
            '</select></div></div>'+
            '<div class="form-group"><label>Channel</label><div class="select-wrapper"><select id="prefChannel">'+
                '<option value="in-app">In-App</option>'+
                '<option value="email">Email</option>'+
                '<option value="push">Push</option>'+
            '</select></div></div>'+
        '</div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Close</button>'+
            '<button class="btn btn-primary" onclick="addPreference()"> Add Preference</button></div>'
    );
}

async function addPreference() {
    const eventType = $('prefEventType')?.value || '*';
    const channel = $('prefChannel')?.value || 'in-app';
    const isEnabled = $('prefEnabled')?.value === 'true';
    const res = await apiPut('/notifications/preferences', { eventType, channel, isEnabled });
    if (res) { toast('Preference updated!', 'success'); showNotificationPreferences(); }
}

async function togglePreference(index, eventType, channel, currentEnabled) {
    const res = await apiPut('/notifications/preferences', { eventType, channel, isEnabled: !currentEnabled });
    if (res) { toast('Preference toggled!', 'success'); showNotificationPreferences(); }
}

//  Notification Digest 
async function showDigest() {
    const digest = await apiGet('/notifications/digest');
    if (!digest) return;
    closeModal();

    const groups = Array.isArray(digest.groups) ? digest.groups : [];
    const totalUnread = digest.totalUnread || 0;

    if (groups.length === 0) {
        openModal(420,
            '<h3> Notification Digest</h3>'+
            '<div class="empty-state"><div class="icon" style="font-size:40px"></div>'+
            '<h3>All caught up!</h3><p>No unread notifications.</p></div>'+
            '<div class="modal-actions"><button class="btn btn-primary" onclick="closeModal()">Got it</button></div>'
        );
        return;
    }

    let html = '<h3> Notification Digest</h3>'+
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">' + totalUnread + ' unread notifications across ' + groups.length + ' categories.</p>';

    groups.forEach(g => {
        const items = Array.isArray(g.items) ? g.items : [];
        html += '<div class="modal-section">'+
            '<div class="modal-section-title">' + esc(g.displayName||g.category) + ' (' + (g.count||items.length) + ')</div>';

        items.forEach(item => {
            html += '<div class="info-row">'+
                '<span class="label">' + esc(item.subject||item.type||'Notification') +
                '<br><span style="font-size:10px;color:var(--text-dim)">'+esc(item.body?.substring(0,60)||'')+'</span></span>'+
                '<span class="value" style="font-size:11px">'+formatDateTime(item.createdAt)+'</span></div>';
        });
        html += '</div>';
    });

    html += '<div class="modal-actions"><button class="btn btn-primary" onclick="closeModal()">Got it</button></div>';
    openModal(560, html);
}

Object.assign(window, {
    loadNotifications, markRead, markAllRead,
    showNotificationPreferences, addPreference, togglePreference,
    showDigest,
});

// Note: Devices section removed per requirement — app users should not register device tokens.
