/* 
   JS  PayGuard Test App  Disputes
    */

// Uploads a file as multipart form data (the app's `api` helper is JSON-only,
// so evidence upload needs its own fetch that lets the browser set the boundary).
async function apiUpload(path, formData) {
    const headers = {};
    if (state.token) headers['Authorization'] = `Bearer ${state.token}`;
    const controller = new AbortController();
    const timeoutId = setTimeout(function() { controller.abort(); }, 60000);
    try {
        const res = await fetch(`${API}${path}`, { method: 'POST', headers, body: formData, signal: controller.signal });
        clearTimeout(timeoutId);
        if (res.status === 401 && state.token) { toast('Step-up authentication required.', 'error'); return null; }
        if (!res.ok) {
            let msg = 'Upload failed ('+res.status+')';
            try { const e = await res.json(); msg = e.message || e.error || msg; } catch {}
            toast(msg, 'error');
            return null;
        }
        return await res.json();
    } catch(e) {
        clearTimeout(timeoutId);
        toast(e.name === 'AbortError' ? 'Upload timed out. Please try again.' : 'Network error: '+e.message, 'error');
        return null;
    }
}

async function loadDisputes() {
    renderLoading();
    const main = $('mainContent');
    main.innerHTML =
    '<div class="section-header"><h2>Disputes</h2><div class="subtitle">Your disputes and their status</div>'+
        '<div class="actions"><button class="btn btn-sm btn-outline" onclick="loadDisputes()">'+iconSvg('refresh')+' Refresh</button></div></div>'+
    '<div class="loading"><div class="spinner"></div></div>';

    var disputes;
    try { disputes = await apiGet('/dispute'); } catch(e) { disputes = null; }
    if (!disputes) { main.innerHTML = '<div class="empty-state"><div class="icon">'+icons['alert-triangle']+'</div><h3>Could not load disputes</h3><p style="font-size:12px">There was an error fetching your disputes. The disputes service might be temporarily unavailable.</p><button class="btn btn-primary" onclick="loadDisputes()">'+iconSvg('refresh')+' Try Again</button></div>'; return; }
    const items = Array.isArray(disputes) ? disputes : [];

    const rows = items.length === 0 ? '<tr><td colspan="5" style="text-align:center;padding:32px;color:var(--text-muted)">No disputes</td></tr>'
        : items.map(d => '<tr><td class="cell-mono">'+shortId(d.id)+'</td>'+
            '<td>'+statusBadge(d.status)+'</td>'+
            '<td>'+esc(trunc(d.reason||'-',40))+'</td>'+
            '<td>'+formatDate(d.createdAt)+'</td>'+
            '<td><button class="btn btn-sm btn-outline" onclick="showDisputeDetail(\''+d.id+'\')">'+iconSvg('eye')+' View</button></td></tr>'
        ).join('');

    main.innerHTML =
        '<div class="section-header"><h2>Disputes</h2><div class="subtitle">Your disputes and their status</div>'+
            '<div class="actions"><button class="btn btn-sm btn-outline" onclick="loadDisputes()">'+iconSvg('refresh')+' Refresh</button></div></div>'+
        '<div class="table-container"><table><thead><tr><th>ID</th><th>Status</th><th>Reason</th><th>Date</th><th></th></tr></thead><tbody>'+rows+'</tbody></table></div>';
}

async function showDisputeDetail(id) {
    const d = await apiGet('/dispute/'+id);
    if (!d) return;
    state.openDisputeDetailId = id;

    // Evidence items: show description, date, uploader role, content hash and a download link.
    const evidenceCards = (d.evidence?.length
        ? d.evidence.map(e => {
            const mine = sameUser(e.uploadedBy, state.user?.id);
            const who = mine ? 'You' : 'Other party';
            const hashLine = e.fileHash
                ? '<div style="font-size:10px;color:var(--text-muted);font-family:monospace;word-break:break-all">sha256 '+esc(e.fileHash.slice(0,24))+'…</div>'
                : '';
            return '<div style="display:flex;align-items:center;gap:8px;padding:6px 0;font-size:13px;border-bottom:1px solid var(--border);justify-content:space-between">'+
                '<div><div style="color:var(--text)">'+esc(e.description||'Evidence file')+'</div>'+
                '<div style="font-size:11px;color:var(--text-muted)">'+esc(who)+' · '+formatDateTime(e.createdAt||e.uploadedAt)+'</div>'+hashLine+'</div>'+
                (e.fileUrl?'<a class="btn btn-sm btn-outline" href="'+esc(e.fileUrl)+'" target="_blank" rel="noopener noreferrer">Open</a>':'')+
                '</div>';
        }).join('')
        : '<p class="text-muted" style="font-size:12px">No evidence submitted yet.</p>');

    // Evidence upload — only while the dispute is still accepting evidence.
    const canUpload = ['Open','UnderReview','Escalated'].includes(d.status);
    const uploadPanel = canUpload
        ? '<div class="modal-section" style="margin-top:12px">'+
            '<div class="modal-section-title">Add Evidence</div>'+
            '<div style="font-size:12px;color:var(--text-muted);margin-bottom:8px">Attach photos, PDFs or text files (max 25MB). Allowed: JPG, PNG, WebP, PDF, TXT.</div>'+
            '<input type="file" id="evidenceFile" accept="image/jpeg,image/png,image/webp,application/pdf,text/plain" style="margin-bottom:8px">'+
            '<input type="text" id="evidenceDesc" placeholder="Short description (optional)" style="width:100%;padding:8px;border:1px solid var(--border);border-radius:8px;margin-bottom:8px;background:var(--bg);color:var(--text)">'+
            '<button class="btn btn-primary" onclick="uploadDisputeEvidence(\''+d.id+'\')">Upload Evidence</button>'+
            '</div>'
        : '';

    // Appeal — one-time, only after a ruling, never if already appealed.
    const canAppeal = ['Resolved','Dismissed'].includes(d.status) && !d.appealed;
    const appealPanel = canAppeal
        ? '<div class="modal-section" style="margin-top:12px">'+
            '<div class="modal-section-title">Appeal This Ruling</div>'+
            '<div style="font-size:12px;color:var(--text-muted);margin-bottom:8px">You can appeal once within '+formatDuration(d.appealDeadline)+'. An appeal escalates the case to the senior review tier for a final decision.</div>'+
            '<textarea id="appealNotes" rows="2" placeholder="Why are you appealing? (optional)" style="width:100%;padding:8px;border:1px solid var(--border);border-radius:8px;margin-bottom:8px;background:var(--bg);color:var(--text);resize:vertical"></textarea>'+
            '<button class="btn btn-warning" onclick="appealDispute(\''+d.id+'\')">File Appeal</button>'+
            '</div>'
        : '';
    const appealedNote = d.appealed ? '<div class="alert alert-warning" style="margin-top:8px">Appeal already filed — the case is with the senior review tier.</div>' : '';

    openModal(600,
        // Redesigned header with stat cards (Status, Transaction, Opened)
        '<div class="stats-grid" style="grid-template-columns:repeat(3,1fr);margin-bottom:16px">'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('flag')+'<div class="stat-label">Status</div></div><div class="stat-value" style="padding:0">'+statusBadge(d.status)+'</div><div class="stat-sub">Dispute status</div></div>'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('transactions')+'<div class="stat-label">Transaction</div></div><div class="stat-value cell-mono" style="font-size:14px">'+shortId(d.transactionId)+'</div><div class="stat-sub">Transaction ID</div></div>'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('clock')+'<div class="stat-label">Opened</div></div><div class="stat-value" style="font-size:18px">'+formatDateTime(d.createdAt)+'</div><div class="stat-sub">'+(d.resolvedAt?'Resolved: '+formatDateTime(d.resolvedAt):'')+'</div></div>'+
        '</div>'+
        // Reason
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px"><strong>Reason:</strong> '+esc(d.reason||'N/A')+'</p>'+
        (d.resolution ? '<div class="alert alert-success">Resolution: '+esc(d.resolution)+'</div>' : '')+
        (d.adminNotes ? '<div class="alert alert-info" style="margin-top:8px">Admin notes: '+esc(d.adminNotes)+'</div>' : '')+
        // Evidence
        '<div class="modal-section"><div class="modal-section-title">Evidence ('+(d.evidence?.length||0)+')</div>'+evidenceCards+'</div>'+
        uploadPanel+
        appealedNote+
        appealPanel+
        // Conversation (read-only, messages)
        '<div class="modal-section" style="margin-top:12px"><div class="modal-section-title">Conversation ('+(d.messages?.length||0)+')</div>'+
        '<div style="max-height:220px;overflow-y:auto" id="disputeThreadWeb">'+
            ((!d.messages || d.messages.length===0)
                ? '<p class="text-muted" style="font-size:12px">No messages yet.</p>'
                : d.messages.map(m => '<div style="margin-bottom:8px;padding:6px 10px;border-radius:8px;background:'+(m.isAdminMessage?'#000000':'var(--bg-alt)')+';border:'+(m.isAdminMessage?'1.5px solid #d4af37':'1px solid var(--border)')+'">'+
                    '<div style="font-size:11px;margin-bottom:2px"><strong style="color:'+(m.isAdminMessage?'#d4af37':'var(--text)')+'">'+(m.isAdminMessage?'🛡 PayGuard Admin':shortId(m.senderId))+'</strong> <span class="text-muted">'+formatDateTime(m.createdAt)+'</span></div>'+
                    '<div style="font-size:13px;white-space:pre-wrap;word-break:break-word;color:'+(m.isAdminMessage?'#d4af37':'inherit')+'">'+esc(m.message)+'</div>'+
                    (m.flagged?'<div style="font-size:11px;color:#ef4444;margin-top:2px">⚑ Flagged: '+esc(m.flaggedReason||'')+'</div>':'')+
                  '</div>').join(''))+
        '</div></div>'+
        '<div class="modal-actions"><button class="btn btn-outline" onclick="closeModal()">Close</button>'+
        '<button class="btn btn-primary" onclick="openDisputeChat(\''+d.id+'\')">Open Chat</button></div>'
    );
    // R8: live conversation — join the dispute group on the real-time hub (REST fallback).
    wireWebChat(d.id);
}

// ── R8: Live dispute chat (SignalR /hubs/dispute-chat) ───────────────────
// The G5 conversation panel goes live: new messages, typing and chat locks stream
// in without refreshing. If the hub/CDN is unavailable everything degrades to the
// REST send+refresh behaviour that already existed.
const webChat = {
    hub: null,
    disputeId: null,
    live: false,
    typingTimer: null,
    lastTypingAt: 0,
};

function webChatLib() { return typeof signalR !== 'undefined' && signalR.HubConnectionBuilder; }

async function ensureWebChatHub() {
    if (!webChatLib()) return null;
    if (webChat.hub) return webChat.hub;
    const hub = new signalR.HubConnectionBuilder()
        .withUrl('/hubs/dispute-chat', {
            accessTokenFactory: () => state.token,
        })
        .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
        .configureLogging(signalR.LogLevel.Warning)
        .build();

    hub.on('NewMessage', m => onWebNewMessage(m));
    hub.on('userTyping', t => onWebTyping(t));
    hub.on('chat:locked', () => onWebLocked());
    hub.on('messageFlagged', f => onWebFlagged(f));
    hub.on('Error', err => { if (err && !/too quickly|empty|locked|authorized|authenticated/i.test(String(err))) toast(String(err), 'error'); });

    hub.onreconnected(async () => {
        if (webChat.disputeId) {
            try { await hub.invoke('JoinDisputeGroup', webChat.disputeId); webChat.live = true; } catch { webChat.live = false; }
        }
    });
    hub.onclose(() => { webChat.live = false; });

    webChat.hub = hub;
    try { await hub.start(); } catch { /* REST fallback */ }
    return hub;
}

async function wireWebChat(id) {
    if (!webChatLib() || !id) return;
    if (webChat.disputeId && webChat.disputeId !== id) {
        const old = webChat.hub;
        if (old && old.state === signalR.HubConnectionState.Connected) {
            try { await old.invoke('LeaveDisputeGroup', webChat.disputeId); } catch {}
        }
    }
    webChat.disputeId = id;
    const hub = await ensureWebChatHub();
    if (!hub || hub.state !== signalR.HubConnectionState.Connected) { webChat.live = false; return; }
    try { await hub.invoke('JoinDisputeGroup', id); webChat.live = true; } catch { webChat.live = false; }
}

function webLiveMsg(m) { // camelCase (SignalR default) / PascalCase defensive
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

function webThread() {
    const el = document.getElementById('disputeThreadWeb');
    return el && document.getElementById('modalOverlay') ? el : null;
}

function webMsgBubble(m) {
    const isMe = sameUser(m.senderId, state.user?.id);
    return '<div class="webLiveMsg" data-msg-id="'+esc(m.id)+'" style="margin-bottom:8px;padding:6px 10px;border-radius:8px;background:'+(m.isAdminMessage?'#000000':'var(--bg-alt)')+';border:'+(m.isAdminMessage?'1.5px solid #d4af37':'1px solid var(--border)')+'">'+
        '<div style="font-size:11px;margin-bottom:2px"><strong style="color:'+(m.isAdminMessage?'#d4af37':'var(--text)')+'">'+(m.isAdminMessage?'🛡 PayGuard Admin':isMe?'You':'Party '+shortId(m.senderId))+'</strong> <span class="text-muted">'+formatDateTime(m.createdAt)+'</span></div>'+
        '<div style="font-size:13px;white-space:pre-wrap;word-break:break-word;color:'+(m.isAdminMessage?'#d4af37':'inherit')+'">'+esc(m.message)+'</div>'+
        (m.flagged?'<div style="font-size:11px;color:#ef4444;margin-top:2px">⚑ Flagged: '+esc(m.flaggedReason||'')+'</div>':'')+
        '</div>';
}

function onWebNewMessage(raw) {
    const m = webLiveMsg(raw);
    if (m.disputeId && m.disputeId !== webChat.disputeId) return;
    const thread = webThread();
    if (!thread || !m.id) return;
    if (thread.querySelector('[data-msg-id="'+CSS.escape(m.id)+'"]')) return;
    thread.insertAdjacentHTML('beforeend', webMsgBubble(m));
    thread.scrollTop = thread.scrollHeight;
}

function onWebTyping(raw) {
    const t = webLiveMsg(raw);
    const thread = webThread();
    if (!thread) return;
    const isMe = sameUser(t.senderId, state.user?.id);
    if (isMe) return;
    let el = document.getElementById('webTypingLine');
    if (webChat.typingTimer) { clearTimeout(webChat.typingTimer); webChat.typingTimer = null; }
    if (!t.isTyping) { if (el) el.remove(); return; }
    if (!el) {
        el = document.createElement('div');
        el.id = 'webTypingLine';
        el.style.cssText = 'font-size:11px;color:var(--text-muted);font-style:italic;padding:2px';
        thread.appendChild(el);
    }
    el.textContent = '… ' + (t.isAdminMessage ? 'PayGuard is' : 'the other party is') + ' typing';
    thread.scrollTop = thread.scrollHeight;
    webChat.typingTimer = setTimeout(() => { el.remove(); webChat.typingTimer = null; }, 4000);
}

function onWebLocked() {
    const thread = webThread();
    if (!thread) return;
    const composer = document.getElementById('disputeChatComposer');
    if (composer) composer.remove();
    if (!document.getElementById('webLockedLine')) {
        const line = document.createElement('div');
        line.id = 'webLockedLine';
        line.style.cssText = 'font-size:12px;color:#ef4444;font-weight:600;padding:4px 2px 8px';
        line.textContent = '🔒 Conversation closed — this dispute has been resolved.';
        thread.insertAdjacentElement('afterbegin', line);
    }
}

function onWebFlagged(raw) {
    const thread = webThread();
    if (!thread) return;
    const id = raw.messageId ?? raw.MessageId ?? null;
    if (!id || thread.querySelector('[data-msg-id="'+CSS.escape(id)+'"]')) return;
    const reason = raw.flaggedReason ?? raw.FlaggedReason ?? '';
    const note = document.createElement('div');
    note.style.cssText = 'font-size:11px;color:#ef4444;padding:2px';
    note.textContent = '⚑ A message was flagged by moderation' + (reason ? ': ' + reason : '') + '.';
    thread.appendChild(note);
}

// Broadcast typing intent (throttled) while the user types in the composer.
function onWebChatInput() {
    if (!webChat.live || !webChat.hub) return;
    const now = Date.now();
    if (now - webChat.lastTypingAt > 2500 && webChat.disputeId) {
        webChat.lastTypingAt = now;
        webChat.hub.invoke('Typing', webChat.disputeId, true).catch(() => {});
        if (webChat.typingTimer) clearTimeout(webChat.typingTimer);
        webChat.typingTimer = setTimeout(() => {
            if (webChat.hub && webChat.disputeId) webChat.hub.invoke('Typing', webChat.disputeId, false).catch(() => {});
        }, 3000);
    }
}

// Opens a chat composer for the dispute (send a message to the admin).
function openDisputeChat(id) {
    const box = document.getElementById('disputeChatInput');
    if (box) { box.focus(); return; }
    const existing = document.getElementById('disputeChatComposer');
    if (existing) return;
    const thread = document.getElementById('disputeThreadWeb');
    if (!thread) return;
    const composer = document.createElement('div');
    composer.id = 'disputeChatComposer';
    composer.style.cssText = 'display:flex;gap:8px;margin-top:10px';
    composer.innerHTML = '<input type="text" id="disputeChatInput" placeholder="Message the admin..." style="flex:1;padding:8px;border:1px solid var(--border);border-radius:8px;background:var(--bg);color:var(--text)">'+
        '<button class="btn btn-primary" onclick="sendDisputeMessage(\''+id+'\')">Send</button>';
    thread.appendChild(composer);
    const input = document.getElementById('disputeChatInput');
    if (input) input.addEventListener('input', onWebChatInput);
    input?.focus();
}

async function sendDisputeMessage(id) {
    const input = document.getElementById('disputeChatInput');
    const msg = (input?.value||'').trim();
    if (!msg) { toast('Type a message first', 'warning'); return; }
    // R8: live send through the hub when connected (echo re-appends below); REST is fallback.
    if (webChat.live && webChat.hub && webChat.hub.state === signalR.HubConnectionState.Connected) {
        try {
            await webChat.hub.invoke('SendMessage', id, msg);
            input.value = '';
            return;
        } catch (e) {
            toast('Live send failed — retrying…', 'warning');
        }
    }
    const res = await apiPost('/dispute/'+id+'/messages', { message: msg });
    if (res) { toast('Message sent to the admin', 'success'); await showDisputeDetail(id); }
}

async function uploadDisputeEvidence(id) {
    const fileEl = document.getElementById('evidenceFile');
    const descEl = document.getElementById('evidenceDesc');
    const file = fileEl?.files?.[0];
    if (!file) { toast('Choose a file first', 'warning'); return; }
    // Client-side mirror of the server caps (spec §11.7): 25MB + MIME allowlist.
    if (file.size > 25 * 1024 * 1024) { toast('File exceeds the 25MB limit', 'error'); return; }
    const allowed = ['image/jpeg', 'image/png', 'image/webp', 'application/pdf', 'text/plain'];
    if (file.type && !allowed.includes(file.type)) { toast('Type not allowed — use JPG, PNG, WebP, PDF or TXT', 'error'); return; }
    const desc = (descEl?.value||'').trim();
    const form = new FormData();
    form.append('file', file);
    if (desc) form.append('description', desc);
    const res = await apiUpload('/dispute/'+id+'/evidence/upload', form);
    if (res) { toast('Evidence uploaded', 'success'); await showDisputeDetail(id); }
}

async function appealDispute(id) {
    const notes = (document.getElementById('appealNotes')?.value||'').trim();
    const res = await apiPost('/dispute/'+id+'/appeal', notes ? { notes } : undefined);
    if (res) { toast('Appeal filed — the case is now with senior review', 'success'); await showDisputeDetail(id); }
}

// Human-readable appeal deadline countdown (best-effort).
function formatDuration(when) {
    if (!when) return 'the appeal window';
    const ms = new Date(when) - Date.now();
    if (ms <= 0) return 'the appeal window (closing)';
    const h = Math.floor(ms / 3600000), d = Math.floor(h / 24);
    if (d >= 1) return d + ' day' + (d > 1 ? 's' : '');
    if (h >= 1) return h + ' hour' + (h > 1 ? 's' : '');
    return 'under an hour';
}

Object.assign(window, {
    loadDisputes, showDisputeDetail, apiUpload, uploadDisputeEvidence,
    appealDispute, openDisputeChat, sendDisputeMessage,
    wireWebChat, onWebChatInput,
});