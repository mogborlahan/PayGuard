/* 
   JS  PayGuard Test App  Dashboard
    */

async function loadDashboard() {
    renderLoading();
    const main = $('mainContent');
    const isBuyer = state.activeRole === 'Buyer';
    try {
        const [transactions, profile, analyticsData] = await Promise.all([
            apiGet('/escrow'),
            apiGet('/auth/profile').catch(function() { return null; }),
            state.activeRole === 'Seller' ? apiGet('/payment-links/analytics').catch(function() { return null; }) : Promise.resolve(null),
        ]);

        // Refresh profile state so the KYC status card / escrow IDs always
        // reflect the latest verification state (not a stale login snapshot).
        if (profile && state.user) {
            if (profile.kycStatus) state.user.kycStatus = profile.kycStatus;
            if (profile.escrowId) state.user.escrowId = profile.escrowId;
            if (profile.buyerEscrowId) state.user.buyerEscrowId = profile.buyerEscrowId;
        }

        const txns = Array.isArray(transactions) ? transactions : [];
        // Terminal filtering is computed by the backend (IsTerminal) — a funded
        // transaction cancelled & refunded enters an internal payout state while the
        // refund lands and must drop out of "Active Transactions". The local list is
        // only a fallback for older API responses that predate the flag.
        const terminalStatuses = ['Released','Cancelled','Refunded','Closed'];
        const payoutStatuses = ['PayoutInitiated','PayoutSettled','PayoutFailed'];
        const isTerminalTxn = (t) => t.isTerminal !== undefined
            ? t.isTerminal
            : terminalStatuses.includes(t.status) || terminalStatuses.includes(t.displayStatus) || payoutStatuses.includes(t.status);
        const activeTxns = txns.filter(t => !isTerminalTxn(t));
    // Active escrow value = seller payout (amount minus 1% platform fee).
    // The platform charges 1% on the escrow amount as seller fee, so the actual
    // payout to the seller is 99% of the escrow amount.
    const fundsInEscrow = txns
        .filter(t => ['Funded','InProgress','Delivered','Disputed'].includes(t.status))
        .reduce((s,t)=>s+Math.round(Number(t.amount||0)*0.99), 0);
    // Pending Escrow Value = created-but-unfunded escrows (awaiting the buyer's deposit).
    const pendingEscrow = txns
        .filter(t => ['Created','AwaitingFunding'].includes(t.status))
        .reduce((s,t)=>s+Number(t.amount||0), 0);
    const kycStatus = state.user?.kycStatus || 'Incomplete';
    const trustScore = state.user?.trustScore || 0;
    var tierLabel = trustScore >= 75 ? 'Strong' : trustScore >= 55 ? 'Good' : trustScore >= 30 ? 'Fair' : 'Developing';
    var tierColor = trustScore >= 75 ? 'green' : trustScore >= 55 ? 'teal' : trustScore >= 30 ? 'yellow' : 'red';
    var trendDir = trustScore >= 50 ? '&#9650;' : '&#9660;';

    const scoreColor = trustScore >= 75 ? 'green' : trustScore >= 40 ? 'yellow' : 'red';

    var m = $('mainContent');
    if (!m) return;
    m.innerHTML =
    '<div class="section-header"><h2>Dashboard</h2><div class="subtitle">'+new Date().toLocaleDateString('en-US',{weekday:'long',year:'numeric',month:'long',day:'numeric'})+'</div></div>'+

    '<div class="role-banner">'+
        '<span class="role-label"> Active Role: <strong>'+esc(state.activeRole)+'</strong></span>'+
        '<span style="font-size:12px;color:var(--text-muted)">Switch to test the opposite side</span>'+
        '<button class="btn btn-sm '+(isBuyer?'btn-info':'btn-success')+' role-toggle" onclick="switchRole()">'+
            'Switch to '+(isBuyer?'Seller':'Buyer')+
        '</button>'+
    '</div>'+

    '<div class="stats-grid">'+
        // Trust Score Card (clickable modal)
        '<div class="stat-card dash-redesigned-card" style="cursor:pointer" onclick="showTrustScoreModal()">'+
            '<div class="dash-card-header"><div class="stat-icon '+tierColor+'">'+icons.kyc+'</div><div class="stat-label">Trust Score</div></div>'+
            '<div class="stat-value '+(tierColor==='teal'?'green':tierColor)+'"><span class="badge badge-'+tierColor+'">'+esc(tierLabel)+'</span></div>'+
            '<div class="stat-sub">'+trendDir+'</div></div>'+
        // Active Escrow Value Card
        '<div class="stat-card dash-redesigned-card">'+
            '<div class="dash-card-header"><div class="stat-icon purple">'+icons.lock+'</div><div class="stat-label">Active Escrow Value</div></div>'+
            '<div class="stat-value purple">'+formatMoney(fundsInEscrow)+'</div>'+
            '<div class="stat-sub">'+activeTxns.length+' active escrow(s)</div></div>'+
        // Pending Escrow Value Card
        '<div class="stat-card dash-redesigned-card">'+
            '<div class="dash-card-header"><div class="stat-icon yellow">'+icons.clock+'</div><div class="stat-label">Pending Escrow Value</div></div>'+
            '<div class="stat-value yellow">'+formatMoney(pendingEscrow)+'</div>'+
            '<div class="stat-sub">Awaiting funding</div></div>'+
        // Total Transactions Card (clickable routes to Transactions)
        '<div class="stat-card dash-redesigned-card" style="cursor:pointer" onclick="switchView(\'transactions\')">'+
            '<div class="dash-card-header"><div class="stat-icon blue">'+icons.transactions+'</div><div class="stat-label">Total Transactions</div></div>'+
            '<div class="stat-value blue">'+txns.length+'</div>'+
            '<div class="stat-sub">'+activeTxns.length+' active &middot; Click to view</div></div>'+
        // KYC Status Card (hidden if verified)
        (kycStatus === 'Verified' ? '' :
        '<div class="stat-card dash-redesigned-card" style="cursor:pointer" onclick="switchView(\'kyc\')">'+
            '<div class="dash-card-header"><div class="stat-icon '+(kycStatus==='Rejected'?'red':'yellow')+'">'+icons.shield+'</div><div class="stat-label">KYC Status</div></div>'+
            '<div class="stat-value '+(kycStatus==='Rejected'?'red':'yellow')+'">'+(kycStatus==='Pending'?' Pending':kycStatus==='Rejected'?' Rejected':' Incomplete')+'</div>'+
            '<div class="stat-sub">'+(kycStatus==='Pending'?'Under review':'Complete the steps below')+'</div></div>')+
    '</div>'+



    (!isBuyer && analyticsData ? '<div class="stats-grid" style="grid-template-columns:repeat(4,1fr);margin-bottom:20px">'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('payment-links')+'<div class="stat-label">Total</div></div><div class="stat-value blue">'+analyticsData.totalLinks+'</div><div class="stat-sub">All payment links</div></div>'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('check-circle')+'<div class="stat-label">Active</div></div><div class="stat-value green">'+analyticsData.activeLinks+'</div><div class="stat-sub">Currently live links</div></div>'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('trending-up')+'<div class="stat-label">Conversion</div></div><div class="stat-value">'+formatPercent(analyticsData.conversionRate)+'</div><div class="stat-sub">Redeemed / total</div></div>'+
        '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('dollar-sign')+'<div class="stat-label">Volume</div></div><div class="stat-value purple">'+formatMoney(analyticsData.totalVolume)+'</div><div class="stat-sub">Total escrow value</div></div></div>' : '')+

    (isBuyer ? 
    '<div class="quick-actions">'+
        '<div class="quick-action" onclick="showPaymentLinkVerification()">'+
            '<div class="qa-icon blue">'+icons['payment-links']+'</div>'+
            '<div><div class="qa-label">Verify Payment Link</div><div class="qa-desc">Paste a seller link to accept</div></div></div>'+
        '<div class="quick-action" onclick="switchView(\'transactions\')">'+
            '<div class="qa-icon green">'+icons['eye']+'</div>'+
            '<div><div class="qa-label">My Transactions</div><div class="qa-desc">View your escrows</div></div></div>'+
        '<div class="quick-action" onclick="switchView(\'kyc\')">'+
            '<div class="qa-icon yellow">'+icons.shield+'</div>'+
            '<div><div class="qa-label">Complete KYC</div><div class="qa-desc">Verify your identity</div></div></div>'+
    '</div>' :
    '<div class="quick-actions">'+
        '<div class="quick-action" onclick="switchView(\'transactions\')">'+
            '<div class="qa-icon green">'+icons.transactions+'</div>'+
            '<div><div class="qa-label">Transactions</div><div class="qa-desc">View your escrows</div></div></div>'+
        (state.user?.escrowId ? '' : 
        '<div class="quick-action" onclick="switchView(\'kyc\')">'+
            '<div class="qa-icon yellow">'+icons.shield+'</div>'+
            '<div><div class="qa-label">Complete KYC</div><div class="qa-desc">Verify your identity</div></div></div>')+
    '</div>')+

    (activeTxns.length > 0 ? '<div class="card"><div class="card-title">Active Transactions</div>'+
        '<table class="dash-txn-table"><thead><tr><th>Item</th><th>Seller</th><th>Date</th><th>Status</th><th class="dash-txn-amount-head">Amount</th></tr></thead><tbody>'+
        activeTxns.slice(0,5).map(t => {
            var dp=parseDescription(t.description);
            var itemText = esc(dp.shortText||shortId(t.id));
            var sellerName = esc(t.sellerName || t.sellerUsername || shortId(t.sellerId));
            var p = progressFor(t.status);
            return '<tr class="dash-txn-row" onclick="showTransactionDetail(\''+t.id+'\')">'+
            '<td class="dash-txn-item"><span class="dash-txn-name">'+itemText+'</span></td>'+
            '<td style="font-size:13px;color:var(--text)">'+sellerName+'</td>'+
            '<td style="font-size:12px;color:var(--text-muted)">'+formatDate(t.createdAt)+'</td>'+
            '<td>'+statusBadge(t.displayStatus || t.status)+
                // 'Rider is Here' hint — ONLY for transactions where the viewer is the
                // buyer: the dashboard lists both sides of the user's activity (their
                // purchases AND their sales), so a seller-side InTransit transaction
                // must never show buyer actions ("tap to acknowledge arrival", "enter
                // delivery code") even if the role pill is currently set to Buyer.
                // sameUser is case-insensitive (JWT GUID casing can differ from the DTO).
                ((t.deliveryStatus === 'InTransit' && !t.canConfirmDelivery && sameUser(t.buyerId, state.user?.id)) ?
                    '<div class="dash-txn-hint" style="margin-top:4px">Rider on the way — tap to acknowledge arrival</div>' : '')+
                ((t.canConfirmDelivery && sameUser(t.buyerId, state.user?.id)) ?
                    '<div class="dash-txn-hint" style="margin-top:4px">Rider here — enter delivery code</div>' : '')+
                '<div class="dash-txn-progress" role="progressbar" aria-valuemin="0" aria-valuemax="100" aria-valuenow="'+p+'">'+
                    '<div class="dash-txn-progress-fill'+(p>=100?' dash-txn-progress-fill-full':'')+'" style="width:'+p+'%"></div></div></td>'+
            '<td class="dash-txn-amount">'+formatMoney(t.amount)+'</td></tr>';
        }).join('')+
        (activeTxns.length>5?'<tr class="dash-txn-row"><td colspan="5" style="text-align:center;color:var(--accent);cursor:pointer" onclick="event.stopPropagation();switchView(\'transactions\')">View all '+activeTxns.length+' active transactions</td></tr>':'')+
        '</tbody></table>'+
    '</div>' : '');

    if (txns.length === 0 && !isBuyer) {
        main.innerHTML += '<div class="empty-state"><div class="icon">'+icons.transactions+'</div>'+
            '<h3>No escrows yet</h3>'+
            '<p>Create your first escrow transaction or payment link to get started.</p>'+
            '<button class="btn btn-primary" onclick="switchView(\'payment-links\')">New Escrow</button></div>';
    } else if (txns.length === 0) {
        main.innerHTML += '<div class="empty-state"><div class="icon">'+icons.transactions+'</div>'+
            '<h3>No transactions yet</h3>'+
            '<p>Ask a seller for their payment link, or paste one below to get started.</p>'+
            '<button class="btn btn-primary" onclick="showPaymentLinkVerification()">Paste Payment Link</button></div>';
    }
    } catch (e) {
        console.error('loadDashboard error:', e);
        var errMsg = (e && e.message) ? esc(e.message.substring(0,200)) : 'Unknown error';
        var errIcon = (typeof icons !== 'undefined' && icons.transactions) ? icons.transactions : '<svg viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 00-2 2v16a2 2 0 002 2h12a2 2 0 002-2V8z"/><polyline points="14 2 14 8 20 8"/></svg>';
        var m = $('mainContent');
        if (m) m.innerHTML = '<div class="empty-state"><div class="icon">'+errIcon+'</div>'+
            '<h3>Failed to load dashboard</h3>'+
            '<p style="color:var(--danger);font-size:13px;word-break:break-all">'+errMsg+'</p>'+
            '<p>Try refreshing or ensure the API server is running.</p>'+
            '<button class="btn btn-primary" onclick="loadDashboard()">Retry</button></div>';
    }
}

//  Trust Score Modal — reimplemented per Hardened Architecture (v2)
async function showTrustScoreModal() {
    // Fetch live trust score data from the backend
    var ts = await apiGet('/trust-score/me');
    if (!ts) {
        toast('Could not load trust score data', 'error');
        return;
    }

    // Standing tier color mapping
    var tierColor = { 'Poor': 'red', 'Fair': 'yellow', 'Good': 'green', 'Strong': 'teal', 'Excellent': 'purple' };
    var tc = tierColor[ts.standingTier] || 'gray';
    // Experience level color
    var expColor = { 'New': 'gray', 'Developing': 'yellow', 'Experienced': 'blue', 'Veteran': 'purple' };
    var ec = expColor[ts.experienceLevel] || 'gray';
    var trendColor = ts.trend === 'Improving' ? 'var(--success)' : ts.trend === 'Declining' ? 'var(--danger)' : 'var(--text-muted)';

    // Factors list
    var factorsHtml = (ts.factors && ts.factors.length > 0)
        ? ts.factors.map(function(f) {
            var dirClass = f.direction === 'POSITIVE' ? 'green' : f.direction === 'NEGATIVE' ? 'red' : 'gray';
            var dirIcon = f.direction === 'POSITIVE' ? '&#10003;' : f.direction === 'NEGATIVE' ? '&#10007;' : '&#8212;';
            return '<div style="display:flex;align-items:center;gap:8px;padding:6px 0;border-bottom:1px solid var(--border);font-size:13px">' +
                '<span style="width:20px;text-align:center;color:var(--'+dirClass+')">'+dirIcon+'</span>' +
                '<span style="flex:1;color:var(--text)">'+esc(f.label)+'</span>' +
                '<span class="badge badge-'+dirClass+'">'+esc(f.type)+'</span></div>';
        }).join('')
        : '<div style="font-size:13px;color:var(--text-muted);text-align:center;padding:12px">Not enough history yet</div>';

    // Recent changes list
    var changesHtml = (ts.recentChanges && ts.recentChanges.length > 0)
        ? '<div style="margin-top:12px">' + ts.recentChanges.map(function(c) {
            var dirIcon = c.direction === 'UP' ? '&#9650;' : '&#9660;';
            var dirColor = c.direction === 'UP' ? 'var(--success)' : 'var(--danger)';
            var dateStr = new Date(c.date).toLocaleDateString('en-US', { month: 'short', day: 'numeric' });
            var appealBtn = c.appealable ? '<button class="btn btn-sm btn-outline" style="font-size:10px;padding:2px 6px" onclick="showScoreAppeal(\''+c.eventId+'\')">Appeal</button>' : '';
            return '<div style="display:flex;align-items:center;gap:6px;padding:5px 0;border-bottom:1px solid var(--border);font-size:12px">' +
                '<span style="color:'+dirColor+';font-size:10px">'+dirIcon+'</span>' +
                '<span style="color:var(--text-muted);min-width:45px">'+dateStr+'</span>' +
                '<span style="flex:1;color:var(--text)">'+esc(c.label)+'</span>' +
                appealBtn + '</div>';
        }).join('') + '</div>'
        : '<div style="font-size:12px;color:var(--text-muted);text-align:center;padding:8px">No recent changes</div>';

    openModal(540,
        '<h3> Trust Score</h3>' +

        // Two-axis display: Experience + Standing
        '<div class="stats-grid" style="grid-template-columns:1fr 1fr;gap:12px;margin-bottom:16px">' +
            // Experience card
            '<div class="stat-card dash-redesigned-card" style="min-height:100px">' +
                '<div class="dash-card-header">'+iconSvg('users')+'<div class="stat-label">Experience</div></div>' +
                '<div class="stat-value" style="font-size:16px;padding:4px 0">' +
                    '<span class="badge badge-'+ec+'">'+esc(ts.experienceLabel)+'</span></div>' +
                '<div class="stat-sub">'+ts.totalCompletedTransactions+' completed transactions</div>' +
            '</div>' +
            // Standing card
            '<div class="stat-card dash-redesigned-card" style="min-height:100px">' +
                '<div class="dash-card-header">'+iconSvg('shield')+'<div class="stat-label">Standing</div></div>' +
                '<div class="stat-value" style="font-size:16px;padding:4px 0">' +
                    '<span class="badge badge-'+tc+'">'+esc(ts.standingLabel)+'</span></div>' +
                '<div class="stat-sub" style="color:'+trendColor+'">'+(ts.trend==='Improving'?iconSvg('trending-up'):ts.trend==='Declining'?iconSvg('trending-down'):'')+' Trend: '+esc(ts.trend)+'</div>' +
            '</div>' +
        '</div>' +

        // Factors section
        '<div class="modal-section"><div class="modal-section-title">Factors</div>' +
        factorsHtml + '</div>' +

        // Recent Changes section
        '<div class="modal-section"><div class="modal-section-title">Recent Changes</div>' +
        changesHtml + '</div>' +

        '<div class="modal-actions"><button class="btn btn-outline" onclick="closeModal()">Close</button></div>'
    );
}

function showScoreAppeal(eventId) {
    closeModal();
    openModal(420,
        '<h3> Appeal Score Change</h3>' +
        '<p style="color:var(--text-muted);font-size:13px;margin-bottom:16px">Provide a reason for appealing this score change. An admin will review your request.</p>' +
        '<div class="form-group"><label>Reason for Appeal *</label>' +
        '<textarea id="appealReason" rows="3" placeholder="Explain why you believe this score change was incorrect..."></textarea></div>' +
        '<div class="modal-actions">' +
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>' +
            '<button class="btn btn-primary" onclick="submitScoreAppeal(\''+eventId+'\')">Submit Appeal</button></div>'
    );
}

async function submitScoreAppeal(eventId) {
    var reason = $('appealReason')?.value?.trim();
    if (!reason) { toast('Please provide a reason', 'warning'); return; }
    var res = await apiPost('/score-appeal', { eventId: eventId, reason: reason });
    if (res) {
        toast('Appeal submitted. An admin will review it.', 'success');
        closeModal();
        showTrustScoreModal();
    }
}

Object.assign(window, {
    loadDashboard, showTrustScoreModal, showScoreAppeal, submitScoreAppeal,
});
