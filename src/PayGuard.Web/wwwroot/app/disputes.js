/* 
   JS  PayGuard Test App  Disputes
    */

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
    openModal(560,
        // Redesigned header with stat cards (Status, Transaction, Opened)
        '<div class="stats-grid" style="grid-template-columns:repeat(3,1fr);margin-bottom:16px">'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('flag')+'<div class="stat-label">Status</div></div><div class="stat-value" style="padding:0">'+statusBadge(d.status)+'</div><div class="stat-sub">Dispute status</div></div>'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('transactions')+'<div class="stat-label">Transaction</div></div><div class="stat-value cell-mono" style="font-size:14px">'+shortId(d.transactionId)+'</div><div class="stat-sub">Transaction ID</div></div>'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('clock')+'<div class="stat-label">Opened</div></div><div class="stat-value" style="font-size:18px">'+formatDateTime(d.createdAt)+'</div><div class="stat-sub">'+(d.resolvedAt?'Resolved: '+formatDateTime(d.resolvedAt):'')+'</div></div>'+
        '</div>'+
        // Reason
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px"><strong>Reason:</strong> '+esc(d.reason||'N/A')+'</p>'+
        (d.resolution ? '<div class="alert alert-success">Resolution: '+esc(d.resolution)+'</div>' : '')+
        (d.evidence?.length ? '<div class="modal-section"><div class="modal-section-title">Evidence ('+d.evidence.length+')</div>'+
            d.evidence.map(e => '<div style="padding:4px 0;font-size:13px;color:var(--text-muted)"> '+esc(e.fileUrl)+(e.description?'  '+esc(e.description):'')+'</div>').join('')+'</div>' : '')+
        '<div class="modal-actions"><button class="btn btn-outline" onclick="closeModal()">Close</button></div>'
    );
}

Object.assign(window, {
    loadDisputes, showDisputeDetail,
});
