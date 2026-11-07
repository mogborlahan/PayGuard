/* 
   JS  PayGuard  Transactions
    */

async function loadTransactions() {
    renderLoading();
    const main = $('mainContent');
    const isBuyer = state.activeRole === 'Buyer';

    try {
        // ── Header + Filter bar (shared between loading and final render) ──
        var roleLabel = isBuyer ? 'Purchases' : 'Sales';
        var headerHtml =
        '<div class="section-header"><h2>'+roleLabel+'</h2><div class="subtitle">'+(isBuyer?'Items you are buying':'Items you are selling')+'</div>'+
            '<div class="actions">'+
                (!isBuyer ? '<button class="btn btn-sm btn-primary" onclick="switchView(\'payment-links\')">'+iconSvg('plus-circle')+' New Escrow</button>' : '')+
                '<button class="btn btn-sm btn-outline" onclick="loadTransactions()">'+iconSvg('refresh')+' Refresh</button></div></div>'+
        '<div class="filter-bar">'+
            '<span class="filter-label">Status:</span>'+
            // These are DISPLAY statuses, and the filter below matches on exactly what the
            // list renders. That is the whole point: the old option set was raw statuses,
            // with the label "Dispatched" bolted onto a value of "InProgress". So a funded
            // transaction with an active delivery record displayed "Dispatched" but matched
            // no option at all, while an in-progress transaction with no delivery record
            // matched "Dispatched" and displayed "InProgress". The list and its own filter
            // disagreed, in both directions.
            '<select id="statusFilter" onchange="doFilter()">'+
                '<option value="">All Statuses</option>'+
                '<option value="Created">Created</option><option value="AwaitingFunding">Awaiting Funding</option>'+
                '<option value="Funded">Funded</option><option value="Dispatched">Dispatched</option>'+
                '<option value="InProgress">In Progress</option><option value="Delivered">Delivered</option>'+
                '<option value="Disputed">Disputed</option><option value="UnderReview">Under Review</option>'+
                '<option value="Released">Released</option><option value="Refunded">Refunded</option>'+
                '<option value="Cancelled">Cancelled</option>'+
            '</select>'+
        '</div>';

        var spinnerHtml = '<div class="loading"><div class="spinner"></div></div>';
        main.innerHTML = headerHtml + spinnerHtml;

        // ── Use role-specific endpoint ──
        // Dashboard shows ALL transactions; Transactions page shows only role-specific ones
        var endpoint = isBuyer ? '/escrow/buyer-transactions' : '/escrow/seller-transactions';
        const [txns] = await Promise.all([
            apiGet(endpoint),
        ]);

        const items = Array.isArray(txns) ? txns : [];

        let filtered = items;
        // Filter on the same value the list displays, not on the raw status. See the select
        // above: matching raw status is what made "Dispatched" a filter that never found
        // a dispatched row.
        if (state.statusFilter) filtered = filtered.filter(t => displayTxnStatus(t) === state.statusFilter);

        const totalCount = filtered.length;
        const pages = Math.ceil(totalCount/state.pageSize)||1;
        const paged = filtered.slice((state.page-1)*state.pageSize, state.page*state.pageSize);

        const rows = paged.length === 0 ? '<tr><td colspan="9" style="text-align:center;padding:32px;color:var(--text-muted)">No '+(isBuyer?'purchases':'sales')+' found</td></tr>'
            : paged.map(t => {
                const partyName = isBuyer 
                    ? esc(t.sellerName || t.sellerUsername || shortId(t.sellerId)) + 
                      (t.sellerTrustScore != null ? ' <span style="font-size:11px;font-weight:400;color:var(--text-muted)">'+Math.round(t.sellerTrustScore)+'</span>' : '')
                    : esc(t.buyerName || t.buyerUsername || shortId(t.buyerId)) + 
                      (t.buyerTrustScore != null ? ' <span style="font-size:11px;font-weight:400;color:var(--text-muted)">'+Math.round(t.buyerTrustScore)+'</span>' : '');
                var parsed = parseDescription(t.description);
                var completedDate = (t.status === 'Released' || t.status === 'Completed') ? (t.releasedAt || t.updatedAt || '') : '';

                // Check if mock actions are visible. Both conditions are required: the
                // user-facing toggle AND the server-advertised capability. The toggle alone
                // used to arm M-Fund/M-Dispatch/M-Confirm/M-Release on real rows, which in
                // production are buttons that 404.
                var showMock = state.mockEnabled === true && state.showMockActions === true;

                // Terminal rows (cancelled/refunded) carry NO action buttons — the
                // decision + HTML are built by the pure, unit-tested
                // transaction-row-actions module (refunded → disabled "Refunded"
                // tag, cancelled → disabled "View", active → full action group).
                actionsCellHtml = buildTransactionActionsCell(t, {
                    showMock: showMock,
                    userId: state.user?.id,
                    sameUser: sameUser,
                });

                return '<tr>'+
                    '<td class="cell-mono">'+esc(t.reference||shortId(t.id))+'</td>'+
                    '<td class="dash-txn-item"><span class="dash-txn-name">'+esc(parsed.shortText||shortId(t.id))+'</span></td>'+
                    '<td><strong>'+formatMoney(isBuyer ? t.amount : sellerPayout(t))+'</strong></td>'+
                    '<td>'+statusBadge(displayTxnStatus(t))+'</td>'+
                    '<td class="cell-mono" style="font-size:12px;max-width:120px;overflow:hidden;text-overflow:ellipsis;white-space:nowrap">'+
                        (t.riderName ? esc(t.riderName) + (t.riderPhone ? '<br><span style="font-size:11px;color:var(--text-muted)">'+esc(t.riderPhone)+'</span>' : '') : '<span style="color:var(--text-muted)">—</span>')+
                    '</td>'+
                    '<td>'+partyName+'</td>'+
                    '<td>'+formatDate(t.createdAt)+'</td>'+
                    '<td>'+(completedDate ? formatDate(completedDate) : '-')+'</td>'+
                    '<td>'+actionsCellHtml+'</td>'+
                '</tr>';
            }).join('');

        // Transaction type summary
        const buyerStatuses = () => {
            const received = items.filter(t => t.status === 'Funded').length;
            const released = items.filter(t => t.status === 'Released').length;
            const credited = items.filter(t => t.status === 'Released').length;
            return '<div class="stats-grid" style="grid-template-columns:repeat(3,1fr);margin-bottom:20px">'+
                '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('lock')+'<div class="stat-label">Payment Received</div></div><div class="stat-value blue">'+received+'</div><div class="stat-sub">Received in escrow</div></div>'+
                '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('check-circle')+'<div class="stat-label">Payment Released</div></div><div class="stat-value green">'+released+'</div><div class="stat-sub">Confirmed &amp; released</div></div>'+
                '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('dollar-sign')+'<div class="stat-label">Credited</div></div><div class="stat-value purple">'+credited+'</div><div class="stat-sub">Released to '+(isBuyer?'seller':'your account')+'</div></div>'+
            '</div>';
        };

        const txnTypeSummary = isBuyer ? '' : buyerStatuses();
        const partyHeader = isBuyer ? 'Seller' : 'Buyer';

        // Build content HTML (table + pagination)
        var contentHtml =
            txnTypeSummary +
            '<div class="table-container"><table><thead><tr><th>Reference</th><th>Item</th><th>Amount</th><th>Status</th><th>Rider</th><th>'+partyHeader+'</th><th>Created</th><th>Completed</th><th></th></tr></thead><tbody>'+rows+'</tbody></table></div>'+
            '<div class="pagination"><span class="page-info">'+totalCount+' total  Page '+state.page+' of '+pages+'</span>'+
            '<div class="page-buttons"><button onclick="goPage('+(state.page-1)+')" '+(state.page<=1?'disabled':'')+'>Prev</button>'+
            Array.from({length:pages},(_,i)=>i+1).filter(p=>Math.abs(p-state.page)<=2||p===1||p===pages).map(p=>
                '<button class="'+(p===state.page?'active-page':'')+'" onclick="goPage('+p+')">'+p+'</button>'
            ).join('')+
            '<button onclick="goPage('+(state.page+1)+')" '+(state.page>=pages?'disabled':'')+'>Next</button></div></div>';

        // Replace entire innerHTML with header + content (re-query main to avoid stale element after await)
        const m = $('mainContent');
        if (m) m.innerHTML = headerHtml + contentHtml;
    } catch (e) {
        console.error('loadTransactions error:', e);
        var errIcon = (typeof icons !== 'undefined' && icons.transactions) ? icons.transactions : '<svg viewBox="0 0 24 24"><path d="M14 2H6a2 2 0 00-2 2v16a2 2 0 002 2h12a2 2 0 002-2V8z"/><polyline points="14 2 14 8 20 8"/></svg>';
        var errMain = $('mainContent');
        if (errMain) errMain.innerHTML = '<div class="empty-state"><div class="icon">'+errIcon+'</div>'+
            '<h3>Failed to load '+(isBuyer?'purchases':'sales')+'</h3>'+
            '<p>An unexpected error occurred. Please try refreshing the page.</p>'+
            '<button class="btn btn-primary" onclick="loadTransactions()">Retry</button></div>';
    }
}

// ── Build Counterparty Profile Card ─────────────────────────────────
// Renders a visual profile with circular avatar, trust score ring gauge,
// and name/phone below — used in transaction detail modal.
function buildPartyProfileHTML(name, phone, trustScore) {
    if (!name) return ''; // no data, skip
    var initials = (name || '?').split(' ').filter(function(n){ return n.length > 0; }).map(function(n){ return n[0]; }).join('').toUpperCase().slice(0, 2);
    if (initials.length === 0) initials = '?';
    var trustVal = Math.round(trustScore != null ? trustScore : 0);
    var trustColor = trustVal >= 75 ? '#22c55e' : trustVal >= 40 ? '#f59e0b' : '#f87171';
    var trustLabel = trustVal >= 75 ? 'Verified' : trustVal >= 40 ? 'Average' : 'Low';

    return '<tr class="party-profile-row"><td colspan="2">'+
        '<div class="party-profile">'+
            '<div class="party-profile-badges">'+
                '<div class="party-avatar-circle">'+initials+'</div>'+
                '<div class="party-trust-ring">'+
                    '<svg width="50" height="50" viewBox="0 0 36 36">'+
                        '<circle cx="18" cy="18" r="15.9155" fill="none" stroke="rgba(255,255,255,0.06)" stroke-width="3.5"/>'+
                        '<circle cx="18" cy="18" r="15.9155" fill="none" stroke="'+trustColor+'" stroke-width="3.5" stroke-dasharray="'+trustVal+' 100" stroke-linecap="round" transform="rotate(-90 18 18)"/>'+
                    '</svg>'+
                    '<span class="party-trust-value">'+trustVal+'</span>'+
                '</div>'+
            '</div>'+
            '<div class="party-profile-details">'+
                '<div class="party-profile-name">'+esc(name)+'</div>'+
                (phone ? '<div class="party-profile-phone">'+esc(phone)+'</div>' : '')+
                '<div class="party-profile-trust-label" style="color:'+trustColor+'">'+trustLabel+'</div>'+
            '</div>'+
        '</div>'+
    '</td></tr>';
}

//  Transaction Detail Modal 
// ── Re-send cooldown ────────────────────────────────────────────────
// Module scope, deliberately: the resend handlers that consume these are
// top-level, so declaring them inside showTransactionDetail would make
// every re-send click throw a ReferenceError before it could dial.
// Helper: resend cooldown
var RESEND_COOLDOWN_MS = 60000;
var resendCooldownUntil = 0;

var resendCooldownTicker = null;

function setResendCooldown() {
    resendCooldownUntil = Date.now() + RESEND_COOLDOWN_MS;
    armResendCooldownTicker();
}

// A countdown label only counts down if something repaints it. Without a ticker the
// label freezes on "Re-send in 60s" and, because the link is also made
// pointer-events:none for the whole window, the seller is stranded on an inert link
// for the rest of the session rather than for a minute.
function armResendCooldownTicker() {
    if (resendCooldownTicker !== null) return;
    resendCooldownTicker = setInterval(function () {
        updateResendLinks();
        if (getResendCooldownRemaining() <= 0) {
            clearInterval(resendCooldownTicker);
            resendCooldownTicker = null;
        }
    }, 1000);
}

function getResendCooldownRemaining() {
    var remaining = resendCooldownUntil - Date.now();
    return remaining > 0 ? Math.ceil(remaining / 1000) : 0;
}

function updateResendLinks() {
    var remaining = getResendCooldownRemaining();
    var dispatchLink = document.getElementById('resendDispatchLink');
    if (dispatchLink) {
        var link = dispatchLink.querySelector('a');
        if (link) {
            if (remaining > 0) {
                link.textContent = 'Re-send in ' + remaining + 's';
                link.style.pointerEvents = 'none';
                link.style.opacity = '0.5';
            } else {
                link.textContent = 'Re-send dispatch call to rider';
                link.style.pointerEvents = '';
                link.style.opacity = '';
            }
        }
    }
    var riderLink = document.getElementById('resendRiderLink');
    if (riderLink) {
        var rlink = riderLink.querySelector('a');
        if (rlink) {
            if (remaining > 0) {
                rlink.textContent = 'Re-announce in ' + remaining + 's';
                rlink.style.pointerEvents = 'none';
                rlink.style.opacity = '0.5';
            } else {
                rlink.textContent = 'Re-send rider code';
                rlink.style.pointerEvents = '';
                rlink.style.opacity = '';
            }
        }
    }
}


async function showTransactionDetail(id) {
    const t = await apiGet('/escrow/'+id);
    if (!t) return;

    // Role gates use sameUser (case-insensitive) — JWT GUID casing can differ from
    // the transaction DTO, and a strict === would silently flip buyer/seller views.
    const isBuyer = sameUser(t.buyerId, state.user?.id);
    const isSeller = sameUser(t.sellerId, state.user?.id);
    // Action capabilities come from the backend (CanFund/CanCancel/CanDispute/...),
    // with a local fallback for older API responses. Role checks stay client-side.
    const canFund = (t.canFund !== undefined ? t.canFund : t.status === 'AwaitingFunding') && isBuyer && !isSeller;
    const canCancel = (t.canCancel !== undefined ? t.canCancel : (t.status === 'Created' || t.status === 'AwaitingFunding')) && isBuyer;
    // Dispute requires a successful delivery (Delivered) — never before the seller
    // ships, even if the buyer has paid. Backend CanDispute is authoritative.
    const canDispute = (t.canDispute !== undefined ? t.canDispute : t.status === 'Delivered');

    // Load delivery/return records in parallel
    const [delivery, ret] = await Promise.all([
        apiGet('/delivery/'+id+'/delivery'),
        apiGet('/delivery/'+id+'/return'),
    ]);

    const canDispatch = (t.canDispatch !== undefined ? t.canDispatch : t.status === 'Funded') && isSeller && (!delivery || delivery.status === 'AwaitingDispatch');
    // Two-step flow — step 1 for the buyer: the rider has arrived and announced the
    // buyer's 6-digit code, so the buyer can enter it to verify (moves to DeliveryConfirmed).
    const canVerifyDeliveryCode = t.status === 'InProgress' && isBuyer && delivery && delivery.status === 'RiderArrived';
    // Two-step flow — step 2 for the buyer: the code was verified (DeliveryConfirmed),
    // so reveal the "Package Received" button that completes the handoff and releases funds.
    const canConfirmDelivery = t.status === 'InProgress' && isBuyer && delivery && delivery.status === 'DeliveryConfirmed';
    // Rider-arrival flow: the buyer taps "Rider Arrived" while the rider is in
    // transit; that places an outbound call to the rider announcing the buyer's
    // 6-digit delivery code, which the rider then reads to the buyer in person.
    const canRiderIsHere = delivery && delivery.status === 'InTransit' && isBuyer;
    // Soft re-call: the rider missed the first arrival call / the buyer didn't hear
    // the code. Same code, delivery stays RiderArrived — NOT a reissue.
    const canReAnnounceCode = t.status === 'InProgress' && isBuyer && delivery && delivery.status === 'RiderArrived';
    // The code-entry form is leg-owned: only the SELLER enters the dispatch code
    // (announced on the handoff call) and only the BUYER enters the delivery code
    // (announced to the rider on arrival). The backend gates verification the same
    // way, so showing the form to the other party would just burn attempt counters.
    // Dispatch Code card: shown to seller after dispatch submitted, and kept visible
    // through DispatchConfirmed so the seller can act on the IVR's verdict (DD-05).
    //
    // DispatchConfirmed is the state the REAL IVR webhook produces when the rider enters
    // the seller's 6 digits on the call. It was previously outside this gate, which meant
    // the seller was never offered the one step that actually completes dispatch.
    const canShowDispatchCode = isSeller && delivery && (
        delivery.status === 'DispatchPinIssued' ||
        delivery.status === 'DispatchCallInProgress' ||
        delivery.status === 'DispatchConfirmed' ||
        delivery.status === 'DispatchLocked'
    );
    // The IVR has verified the rider entered the code; only "Complete dispatch" is left.
    const dispatchIvrVerified = !!(delivery && delivery.status === 'DispatchConfirmed');
    // Three failed DTMF attempts lock the dispatch. The rider never gave a matching code,
    // so the seller has to start again with a fresh one — see reissueDelivery().
    const dispatchLocked = !!(delivery && delivery.status === 'DispatchLocked');
    // The code-entry form is a DEVELOPMENT affordance. In production the rider types the
    // digits on the IVR call, not the seller in a browser — a seller-side code box would
    // be a second verification path where the seller confirms their own code, which is
    // exactly what the split code exists to prevent.
    const showDispatchCodeEntry = canShowDispatchCode && state.mockEnabled === true;
    // DTMF code entry — only for the buyer's delivery code (seller's dispatch code
    // is handled by the inline Dispatch Code card above)
    const canStillWait = t.status === 'InProgress' && isBuyer && delivery && delivery.status === 'InTransit';
    const canConfirmReturn = ret && ret.status === 'ReturnDispatchSubmitted' && isSeller;
    const canSubmitReturn = ret && ret.status === 'ReturnRequired' && isBuyer;
    const canDisputeReturn = ret && (ret.status === 'ReturnDispatchSubmitted' || ret.status === 'ReturnReceiptConfirmed') && isSeller && !ret.sellerDisputedCondition;
    const canRelease = (t.canRelease !== undefined ? t.canRelease : t.status === 'Delivered') && isSeller;

    // Helper: IVR outcome message
    function getIvrOutcomeMessage(outcome) {
        if (!outcome) return null;
        switch (outcome) {
            case 'NoAnswer':
                return 'Rider unreachable — retry or contact support';
            case 'Dropped':
                return 'Call dropped — call back within 5 minutes to retry, your entry was not recorded';
            case 'Timeout':
                return 'Call timed out — retry or contact support';
            case 'Mismatch':
                return 'Code mismatch — the code entered did not match. A new code reissue is required — contact support';
            default:
                return null;
        }
    }

    // Build delivery info section — show for both roles once dispatch is submitted
    var deliveryHtml = '';
    var hasDelivery = delivery && delivery.status && delivery.status !== 'AwaitingDispatch';
    var canShowDelivery = hasDelivery && (
        isSeller || isBuyer
    );
    if (canShowDelivery) {
        var lastPing = delivery.lastStillWaitingPing ? formatDateTime(delivery.lastStillWaitingPing) : 'None';
        var delLabel = friendlyStatus(delivery.status);
        
        // IVR outcome message
        var ivrOutcomeHtml = '';
        var ivrOutcome = delivery.latestDispatchCallOutcome;
        if (ivrOutcome) {
            var ivrMsg = getIvrOutcomeMessage(ivrOutcome);
            if (ivrMsg) {
                ivrOutcomeHtml = '<tr><td class="dt-label"></td><td class="dt-value" style="color:#f59e0b;padding:8px;background:rgba(245,158,11,0.1);border-radius:6px;border:1px solid rgba(245,158,11,0.3)"><strong>IVR Outcome:</strong> '+esc(ivrMsg)+'</td></tr>';
            }
        }
        
        // Lockout/overdue messages
        var lockoutHtml = '';
        if (delivery.status === 'DispatchLocked' || delivery.status === 'DeliveryLocked') {
            lockoutHtml = '<tr><td class="dt-label"></td><td class="dt-value" style="color:#ef4444;padding:8px;background:rgba(239,68,68,0.1);border-radius:6px;border:1px solid rgba(239,68,68,0.2)"><strong>'+(delivery.status === 'DispatchLocked' ? 'Dispatch Locked' : 'Delivery Locked')+':</strong> A new code reissue is required — contact support</td></tr>';
        } else if (delivery.status === 'DeliveryOverdue') {
            lockoutHtml = '<tr><td class="dt-label"></td><td class="dt-value" style="color:#ef4444;padding:8px;background:rgba(239,68,68,0.1);border-radius:6px;border:1px solid rgba(239,68,68,0.2)"><strong>Delivery Overdue:</strong> This delivery is overdue. You can raise a dispute to resolve this.</td></tr>';
        }
        
        deliveryHtml = '<div class="modal-section"><div class="modal-section-title"> Delivery Details</div>'+
            '<table class="detail-table">'+
                // Split-code readout: the seller's 6 digits are announced on the handoff
                // call (visible to the seller while the dispatch leg is pending); the buyer's
                // 6 digits are announced to the rider on arrival (visible to the buyer from
                // RiderArrived onwards). These match the fixed 111111 test codes in mock mode.
                (isSeller && delivery.status === 'DispatchPinIssued' && delivery.sellerPin ?
                '<tr><td class="dt-label">Dispatch Code (Step 1)</td><td class="dt-value cell-mono" style="font-size:16px;letter-spacing:4px">'+esc(delivery.sellerPin)+' <span style="font-size:11px;color:var(--text-muted);letter-spacing:0">— announced on the handoff call; enter it to verify, then tap “Dispatch”</span></td></tr>' : '')+
                (isBuyer && delivery.status === 'RiderArrived' && delivery.buyerPin ?
                '<tr><td class="dt-label">Delivery Code (Step 2)</td><td class="dt-value cell-mono" style="font-size:16px;letter-spacing:4px">'+esc(delivery.buyerPin)+' <span style="font-size:11px;color:var(--text-muted);letter-spacing:0">— the rider reads this to you; enter it to verify, then tap “Package Received”</span></td></tr>' : '')+
                '<tr><td class="dt-label">Dispatch Type</td><td class="dt-value">'+esc(delivery.dispatchType)+'</td></tr>'+
                '<tr><td class="dt-label">Rider / Bus</td><td class="dt-value">'+esc(delivery.riderOrBusName)+' ('+esc(delivery.riderOrBusPhone)+')</td></tr>'+
                (delivery.pickupStationName ? '<tr><td class="dt-label">Pickup Station</td><td class="dt-value">'+esc(delivery.pickupStationName)+'</td></tr>' : '')+
                (delivery.formalCourierName ? '<tr><td class="dt-label">Courier</td><td class="dt-value">'+esc(delivery.formalCourierName)+' ('+esc(delivery.formalCourierTrackingCode||'')+')</td></tr>' : '')+
                (delivery.handoffPhotoUrl ? '<tr><td class="dt-label">Handoff Photo</td><td class="dt-value"><a href="'+esc(delivery.handoffPhotoUrl)+'" target="_blank">View Photo</a></td></tr>' : '')+
                '<tr><td class="dt-label">Status</td><td class="dt-value">'+statusBadge(delivery.status, delLabel)+'</td></tr>'+
                '<tr><td class="dt-label">Dispatched</td><td class="dt-value">'+formatDateTime(delivery.dispatchedAt)+'</td></tr>'+
                (delivery.confirmedAt ? '<tr><td class="dt-label">Confirmed</td><td class="dt-value">'+formatDateTime(delivery.confirmedAt)+'</td></tr>' : '')+
                '<tr><td class="dt-label">Still Waiting Pings</td><td class="dt-value">'+delivery.stillWaitingPingCount+' (last: '+lastPing+')</td></tr>'+
                ivrOutcomeHtml +
                lockoutHtml +
            '</table></div>';
    }

    // Build return info section — only show when there is an active dispute requiring return
    var returnHtml = '';
    if (ret && ret.faultParty && ret.faultParty !== 'None' && ret.status && ret.status !== 'None') {
        returnHtml = '<div class="modal-section"><div class="modal-section-title"> Return Details</div>'+
            '<table class="detail-table">'+
                '<tr><td class="dt-label">Status</td><td class="dt-value">'+statusBadge(ret.status)+'</td></tr>'+
                '<tr><td class="dt-label">Fault Party</td><td class="dt-value">'+esc(ret.faultParty)+'</td></tr>'+
                '<tr><td class="dt-label">Cost Responsibility</td><td class="dt-value">'+esc(ret.costResponsibility)+'</td></tr>'+
                '<tr><td class="dt-label">Return Deadline</td><td class="dt-value">'+formatDateTime(ret.returnDeadline)+'</td></tr>'+
                (ret.riderOrBusName ? '<tr><td class="dt-label">Rider / Bus</td><td class="dt-value">'+esc(ret.riderOrBusName)+' ('+esc(ret.riderOrBusPhone)+')</td></tr>' : '')+
                (ret.handoffPhotoUrl ? '<tr><td class="dt-label">Handoff Photo</td><td class="dt-value"><a href="'+esc(ret.handoffPhotoUrl)+'" target="_blank">View Photo</a></td></tr>' : '')+
                (ret.dispatchedAt ? '<tr><td class="dt-label">Dispatched</td><td class="dt-value">'+formatDateTime(ret.dispatchedAt)+'</td></tr>' : '')+
                (ret.confirmedAt ? '<tr><td class="dt-label">Confirmed</td><td class="dt-value">'+formatDateTime(ret.confirmedAt)+'</td></tr>' : '')+
                (ret.sellerDisputedCondition ? '<tr><td class="dt-label">Condition Disputed</td><td class="dt-value"><span class="badge badge-red">Yes — Item Condition Disputed</span></td></tr>' : '')+
            '</table></div>';
    }

    const displayStatus = displayTxnStatus(t, delivery);

    // Refund banner — a cancelled-funded transaction must tell the buyer their money
    // is coming back, with the payout transfer reference for tracking.
    const isRefunded = (t.displayStatus || t.status) === 'Refunded' || !!t.refundedAt;
    const refundFailed = isRefunded && !!t.payoutFailedReason;
    const refundHtml = isRefunded ?
        '<div style="display:flex;gap:12px;align-items:flex-start;background:'+(refundFailed?'rgba(245,158,11,0.08)':'rgba(34,197,94,0.08)')+';border:1px solid '+(refundFailed?'rgba(245,158,11,0.30)':'rgba(34,197,94,0.25)')+';border-radius:12px;padding:14px;margin-bottom:16px">'+
            '<div style="flex:1">'+
                '<div style="font-weight:700;color:'+(refundFailed?'#f59e0b':'#22c55e')+';font-size:14px">'+(refundFailed?'Refund failed':(isBuyer?'Refunded to your bank account':'Refunded to the buyer'))+'</div>'+
                '<div style="font-size:12px;color:var(--text-muted);margin-top:2px">'+(refundFailed?(isBuyer?'We could not complete your refund to your registered bank account. Please contact support.':"The buyer's refund could not be completed."):(isBuyer?(t.payoutSettledAt?'Your refund has been paid out to your registered bank account.':'Your refund is being returned to your registered bank account.'):'The buyer has been refunded for this transaction.'))+'</div>'+
                (t.payoutTransferRef?'<div style="font-size:11px;color:var(--text-muted);margin-top:6px;font-family:monospace">Ref: '+esc(t.payoutTransferRef)+'</div>':'')+
                (refundFailed && t.payoutFailedReason?'<div style="font-size:11px;color:#f59e0b;margin-top:2px">'+esc(t.payoutFailedReason)+'</div>':'')+
                (t.refundedAt?'<div style="font-size:11px;color:var(--text-muted);margin-top:2px">Refunded '+formatDate(t.refundedAt)+'</div>':'')+
            '</div>'+
        '</div>' : '';

    openModal(640,
        // Redesigned header with stat cards (Amount, Status, Reference)
        '<div class="stats-grid" style="grid-template-columns:repeat(3,1fr);margin-bottom:16px">'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('dollar-sign')+'<div class="stat-label">Amount</div></div><div class="stat-value blue">'+formatMoney(isBuyer ? t.amount : sellerPayout(t))+'</div><div class="stat-sub">'+(t.currency||'NGN')+'</div></div>'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('flag')+'<div class="stat-label">Status</div></div><div class="stat-value" style="padding:0">'+statusBadge(displayStatus)+'</div><div class="stat-sub">Transaction status</div></div>'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('transactions')+'<div class="stat-label">Reference</div></div><div class="stat-value cell-mono" style="font-size:14px">'+esc(t.reference||shortId(t.id))+'</div><div class="stat-sub">Created '+formatDate(t.createdAt)+'</div></div>'+
        '</div>'+
        // Description
        '<div style="margin-bottom:16px">'+
            (function(){ var dp=parseDescription(t.description); return (dp.category?'<span style="font-size:11px;color:var(--text-muted);display:block">'+esc(dp.category)+'</span>':'')+'<span>'+esc(dp.text)+'</span>'; })()+
        '</div>'+

        // Refund banner
        refundHtml +

        // Counterparty profile cards — circular avatar + trust score ring + name/phone below
        (!isSeller ? '<table class="detail-table" style="margin-bottom:12px">'+buildPartyProfileHTML(t.sellerName, t.sellerPhone, t.sellerTrustScore)+'</table>' : '')+
        (!isBuyer ? '<table class="detail-table" style="margin-bottom:12px">'+buildPartyProfileHTML(t.buyerName, t.buyerPhone, t.buyerTrustScore)+'</table>' : '')+

        // Delivery & Return summary stat cards
        (hasDelivery ? '<div class="stats-grid" style="grid-template-columns:repeat('+((ret && ret.faultParty && ret.faultParty !== 'None' && ret.status && ret.status !== 'None')?3:2)+',1fr);margin-bottom:16px">'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('lock')+'<div class="stat-label">Delivery</div></div><div class="stat-value" style="padding:0;font-size:14px">'+statusBadge(delivery.status, friendlyStatus(delivery.status))+'</div><div class="stat-sub">'+(delivery.riderOrBusName?esc(delivery.riderOrBusName):'')+'</div></div>'+
            '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('clock')+'<div class="stat-label">Elapsed</div></div><div class="stat-value" style="font-size:18px">'+(function(){ if(!delivery.dispatchedAt) return '-'; var d=Math.floor((Date.now()-new Date(delivery.dispatchedAt).getTime())/86400000); return d+' day'+(d!==1?'s':'')+' ago'; })()+'</div><div class="stat-sub">Since dispatch</div></div>'+
            ((ret && ret.faultParty && ret.faultParty !== 'None' && ret.status && ret.status !== 'None') ? '<div class="stat-card dash-redesigned-card"><div class="dash-card-header">'+iconSvg('refresh')+'<div class="stat-label">Return</div></div><div class="stat-value" style="padding:0;font-size:14px">'+statusBadge(ret.status)+'</div><div class="stat-sub">'+(ret.faultParty?'Fault: '+esc(ret.faultParty):'')+'</div></div>' : '')+
        '</div>' : '')+

        // Dispatch Code Card (seller, after dispatch submitted)
        (canShowDispatchCode ?
        '<div class="modal-section dispatch-code-pulse" id="dispatchCodeSection" style="margin-bottom:16px;border-radius:12px;padding:20px">'+
            '<div class="modal-section-title" style="color:var(--accent);margin-bottom:8px">'+
                (dispatchLocked ? 'Dispatch Code Failed' :
                 dispatchIvrVerified ? 'Dispatch Code Verified' : 'Dispatch Code')+'</div>'+

            // ── Locked: three wrong attempts. The only way forward is a fresh code. ──
            (dispatchLocked ?
            '<div style="color:var(--text-muted);font-size:13px;margin-bottom:12px">'+
                'The rider entered the wrong code three times, so the call is locked and the item has not been dispatched. '+
                (delivery.hasReissueAvailable
                    ? 'Issue a new dispatch code and call the rider again.'
                    : 'This transaction has used its re-issues and has been escalated for review.')+'</div>'+
            (delivery.hasReissueAvailable ?
            '<div style="display:flex;gap:12px;margin-top:12px">'+
                '<button class="btn btn-sm btn-primary" id="reissueDispatchBtn" onclick="reissueDelivery(\''+id+'\')"> Issue a new code</button>'+
                '<button class="btn btn-sm btn-outline" onclick="closeModal()">Close</button>'+
            '</div>' :
            '<div style="display:flex;gap:12px;margin-top:12px">'+
                '<button class="btn btn-sm btn-outline" onclick="closeModal()">Close</button>'+
            '</div>') : '') +

            // ── Verified: the IVR accepted the code. Complete the dispatch. ──
            (dispatchIvrVerified && !dispatchLocked ?
            '<div style="color:var(--text-muted);font-size:13px;margin-bottom:12px">'+
                'The rider entered your dispatch code on the call. Complete the dispatch to move the item into transit.</div>'+
            '<div style="display:flex;gap:12px;margin-top:12px">'+
                '<button class="btn btn-sm btn-primary" id="completeDispatchBtn" onclick="completeDispatchAfterIvr(\''+id+'\')"> Complete dispatch</button>'+
                '<button class="btn btn-sm btn-outline" onclick="closeModal()">Close</button>'+
            '</div>' : '') +

            // ── Waiting: the rider is entering the code on the call. ──
            (!dispatchIvrVerified && !dispatchLocked ?
            '<div id="dispatchCallPlacing" style="display:flex;align-items:center;gap:8px;padding:8px 0;color:var(--accent);font-size:13px;font-weight:500">'+
                '<span class="spinner-sm"></span> Calling rider with dispatch code...</div>'+
            '<div id="dispatchCallReady" style="display:none;color:var(--text-muted);font-size:13px;margin-bottom:4px">'+
                'We have called the rider with your dispatch code. They are entering it on the call now.</div>'+
            '<div style="color:var(--text-dim);font-size:12px;margin-bottom:12px">'+
                'PayGuard never shows the code here, and you do not type it in. The rider reads it back on the call, and this page updates when they do.</div>'+

            // ── Development only: simulate the DTMF the IVR would collect. ──
            (showDispatchCodeEntry ?
            '<div class="form-group"><label style="font-size:13px">Dispatch Code (6 digits) — development only</label>'+
            '<input id="dispatchCodeInput" type="text" maxlength="6" pattern="[0-9]{6}" inputmode="numeric" '+
            'style="font-size:24px;letter-spacing:8px;text-align:center;font-family:monospace" placeholder="000000" autocomplete="off">'+
            '</div>'+
            '<div style="display:flex;gap:12px;margin-top:12px">'+
                '<button class="btn btn-sm btn-primary" id="verifyDispatchCodeBtn" onclick="verifyAndConfirmDispatch(\''+id+'\')"> Verify code</button>'+
                '<button class="btn btn-sm btn-outline" onclick="closeModal()">Cancel</button>'+
            '</div>' :
            '<div style="display:flex;gap:12px;margin-top:12px">'+
                '<button class="btn btn-sm btn-outline" onclick="closeModal()">Close</button>'+
            '</div>') +

            '<div style="text-align:center;margin-top:12px" id="resendDispatchLink">'+
                '<a href="#" style="font-size:13px;color:var(--accent)" onclick="resendDispatchCall(\''+id+'\');return false">Re-send dispatch call to rider</a>'+
            '</div>' : '') +
        '</div>' : '')+

        // Delivery Code Card (buyer, rider arrived)
        (isBuyer && delivery && delivery.status === 'RiderArrived' ?
        '<div class="modal-section dispatch-code-pulse" style="margin-bottom:16px;border-radius:12px;padding:20px">'+
            '<div class="modal-section-title" style="color:#22c55e;margin-bottom:8px">Delivery Code</div>'+
            '<div style="color:var(--text-muted);font-size:13px;margin-bottom:4px">'+
                'Enter the 6-digit code the rider read out to you in person.</div>'+
            '<div style="color:var(--text-dim);font-size:12px;margin-bottom:12px">'+
                'PayGuard never shows the code here. Give the rider these digits in person, then enter what they read back.</div>'+
            '<div style="color:#22c55e;font-weight:600;padding:12px;background:rgba(34,197,94,0.1);border-radius:6px;border:1px solid rgba(34,197,94,0.2);margin-bottom:12px;text-align:center">'+
                'Do not let the rider leave until you\'ve given them this code.'+
            '</div>'+
            // IVR outcome message for delivery leg
            (delivery.latestDispatchCallOutcome ?
                (function() {
                    var msg = getIvrOutcomeMessage(delivery.latestDispatchCallOutcome);
                    return msg ? '<div style="color:#f59e0b;padding:8px;background:rgba(245,158,11,0.1);border-radius:6px;border:1px solid rgba(245,158,11,0.3);margin-bottom:12px"><strong>IVR Outcome:</strong> '+esc(msg)+'</div>' : '';
                })() : '') +
            '<div class="form-group"><label style="font-size:13px">Delivery Code (6 digits)</label>'+
            '<input id="deliveryCodeInput" type="text" maxlength="6" pattern="[0-9]{6}" inputmode="numeric" '+
            'style="font-size:24px;letter-spacing:8px;text-align:center;font-family:monospace" placeholder="000000" autocomplete="off">'+
            '</div>'+
            '<div style="display:flex;gap:12px;margin-top:12px">'+
                '<button class="btn btn-sm btn-primary" id="verifyDeliveryCodeBtn" onclick="verifyAndConfirmDelivery(\''+id+'\')"> Verify Code</button>'+
                '<button class="btn btn-sm btn-outline" onclick="closeModal()">Cancel</button>'+
            '</div>'+
            '<div style="text-align:center;margin-top:12px" id="resendRiderLink">'+
                '<a href="#" style="font-size:13px;color:#22c55e" onclick="resendRiderCode(\''+id+'\');return false">Re-send rider code</a>'+
            '</div>'+
        '</div>' : '')+

        // Package Received (buyer, code verified)
        (isBuyer && delivery && delivery.status === 'DeliveryConfirmed' ?
        '<div class="modal-section" style="margin-bottom:16px;border-radius:12px;padding:20px;border:2px solid #22c55e">'+
            '<div class="modal-section-title" style="color:#22c55e;margin-bottom:8px">Package Received</div>'+
            '<div style="color:var(--text-muted);font-size:13px;margin-bottom:12px">'+
                'Delivery code verified! Tap below to confirm receipt and release funds.</div>'+
            '<button class="btn btn-sm btn-success" onclick="confirmDeliveryByPin(\''+id+'\')"> Package Received</button>'+
        '</div>' : '')+

        // Rider Arrived (buyer, above Timeline — matches mobile placement)
        (canRiderIsHere ?
        '<div class="modal-section" style="margin-bottom:16px">'+
            '<button class="btn btn-sm btn-primary" onclick="riderIsHere(\''+id+'\')"> Rider Arrived</button>'+
            (canStillWait ? '<button class="btn btn-sm btn-outline" style="margin-left:8px" onclick="pingStillWaiting(\''+id+'\')"> Still Waiting</button>' : '')+
        '</div>' : '')+

        // Timeline
        '<div class="modal-section"><div class="modal-section-title">Timeline</div>'+
        buildTimelineHtml(t, delivery) +
        '</div>'+

        // Delivery Details
        deliveryHtml +

        // Return Details
        returnHtml +

        // Actions — refunded transactions are archived: NO action buttons at all.
        // The capability flags are already false for Refunded/payout states, but the
        // delivery/return-record shortcuts are transaction-status-independent, so this
        // guard removes every action surface.
        (!isRefunded && (canFund||canDispatch||canRiderIsHere||canReAnnounceCode||canStillWait||canRelease||canCancel||canDispute||canSubmitReturn||canConfirmReturn||canDisputeReturn ?
            '<div class="modal-section"><div class="modal-section-title">Actions</div>'+
            '<div class="btn-group">'+
                (canFund ? '<button class="btn btn-sm btn-primary" onclick="fundTransaction(\''+id+'\')"> Fund Escrow</button>' : '')+
                (canDispatch ? '<button class="btn btn-sm btn-success" onclick="showDispatchForm(\''+id+'\')"> Place Handoff Call</button>' : '')+
                (canReAnnounceCode ? '<button class="btn btn-sm btn-outline" onclick="resendRiderCode(\''+id+'\')"> Re-send rider code</button>' : '')+
                (canRelease ? '<button class="btn btn-sm btn-info" onclick="releaseFunds(\''+id+'\')"> Release Funds</button>' : '')+
                (canCancel ? '<button class="btn btn-sm btn-warning" onclick="cancelTransaction(\''+id+'\')"> Cancel</button>' : '')+
                (canDispute ? '<button class="btn btn-sm btn-danger" onclick="showDisputeForm(\''+id+'\')"> Open Dispute</button>' : '')+
                (canSubmitReturn ? '<button class="btn btn-sm btn-warning" onclick="showReturnDispatchForm(\''+id+'\')"> Submit Return Dispatch</button>' : '')+
                (canConfirmReturn ? '<button class="btn btn-sm btn-success" onclick="showConfirmReturnPinForm(\''+id+'\')"> Enter Return PIN</button>' : '')+
                (canDisputeReturn ? '<button class="btn btn-sm btn-danger" onclick="disputeReturnCondition(\''+id+'\')"> Dispute Item Condition</button>' : '')+
            '</div></div>' : ''))+

        '<div class="modal-actions"><button class="btn btn-outline" onclick="closeModal()">Close</button></div>'+
        // Auto-trigger the dispatch call, and watch for the IVR's verdict.
        //
        // The call is only placed while the code is still unverified: once the IVR has
        // accepted it the record is DispatchConfirmed and re-dialling the rider would be
        // noise. The watcher is what replaces the removed code box — it polls the delivery
        // and re-opens the modal when the rider has entered the code, so the seller is not
        // left staring at a waiting state that never resolves.
        (canShowDispatchCode ? '<script>setTimeout(async function(){'+
            'var p=document.getElementById("dispatchCallPlacing");'+
            'var r=document.getElementById("dispatchCallReady");'+
            'if(p)p.style.display="flex";'+
            (dispatchIvrVerified ? '' :
                'try{await apiPost("/delivery/'+id+'/trigger-dispatch-call");}catch(e){}'+
                'if(p)p.style.display="none";'+
                'if(r)r.style.display="block";'+
                // The DTMF box only exists in a mock-capable environment. Focusing a
                // missing element is a no-op, so only ask for it when it was rendered.
                (showDispatchCodeEntry ?
                    'var i=document.getElementById("dispatchCodeInput");if(i)i.focus();' : '')+
                'startDispatchStatusWatch('+JSON.stringify(id)+');'+
                'if (typeof updateResendLinks === "function") updateResendLinks();'
            ) +
        '},100)<\/script>'
        : '')+
        '<script>if (typeof updateResendLinks === "function") updateResendLinks();<\/script>', id);
}

// Build chained timeline HTML
function buildTimelineHtml(t, delivery) {
    // Define the ordered stages
    const stageDefs = [
        { key: 'Created', label: 'Created', icon: 'file',
            descActive: 'Transaction created by the seller',
            descUpcoming: 'The seller creates an escrow transaction for the item',
            getDetailCompleted: function(evt) {
                const sellerName = t.sellerName || t.sellerUsername || 'Seller';
                return '<div class="tl-detail-row"><span class="tl-detail-label">Created by:</span><span class="tl-detail-value">'+esc(sellerName)+'</span></div>'+
                    '<div class="tl-detail-row"><span class="tl-detail-label">Item:</span><span class="tl-detail-value">'+(function(){ var dp=parseDescription(t.description); return (dp.category?'<div style="font-size:11px;color:var(--text-muted);line-height:1.3">'+esc(dp.category)+'</div>':'')+'<div>'+esc(dp.text)+'</div>'; })()+'</span></div>';
            },
            getDescActiveExtra: function() {
                const sellerName = t.sellerName || t.sellerUsername || 'Seller';
                return 'by '+esc(sellerName);
            }
        },
        { key: 'AwaitingFunding', label: 'Awaiting Funding', icon: 'dollar',
            descActive: 'Buyer needs to deposit funds into escrow to secure the transaction',
            descUpcoming: 'The buyer deposits the full amount into escrow. Once confirmed, the seller can proceed with dispatch.',
            getDetailCompleted: function(evt) {
                return '<div class="tl-detail-row"><span class="tl-detail-label">Funded by:</span><span class="tl-detail-value">'+esc(t.buyerName||t.buyerUsername||'Buyer')+'</span></div>'+
                    '<div class="tl-detail-row"><span class="tl-detail-label">Amount:</span><span class="tl-detail-value">'+formatMoney(isBuyer ? t.amount : sellerPayout(t))+'</span></div>';
            },
            getDescActiveExtra: function() { return ''; }
        },
        { key: 'Funded', label: 'Funded', icon: 'lock',
            descActive: 'Funds secured in escrow! Seller should now dispatch the item',
            descUpcoming: 'The seller dispatches the item to the buyer after funds are secured',
            getDetailCompleted: function(evt) {
                return '<div class="tl-detail-row"><span class="tl-detail-label">Status:</span><span class="tl-detail-value">Funds secured in escrow</span></div>';
            },
            getDescActiveExtra: function() { return ''; }
        },
        { key: 'InProgress', label: 'Dispatched', icon: 'truck',
            descActive: 'Item has been dispatched. Buyer should confirm delivery upon receipt',
            descUpcoming: 'The seller dispatches the item. The buyer inspects and confirms delivery.',
            getDetailCompleted: function(evt) {
                return '<div class="tl-detail-row"><span class="tl-detail-label">Dispatched by:</span><span class="tl-detail-value">'+esc(t.sellerName||t.sellerUsername||'Seller')+'</span></div>';
            },
            getDescActiveExtra: function() { return ''; }
        },
        { key: 'Delivered', label: 'Delivered', icon: 'package',
            descActive: 'Delivery confirmed! Seller can now release funds',
            descUpcoming: 'The buyer confirms delivery. Funds are then released to the seller.',
            getDetailCompleted: function(evt) {
                return '<div class="tl-detail-row"><span class="tl-detail-label">Confirmed by:</span><span class="tl-detail-value">'+esc(t.buyerName||t.buyerUsername||'Buyer')+'</span></div>';
            },
            getDescActiveExtra: function() { return ''; }
        },
        { key: 'Released', label: 'Released', icon: 'check',
            descActive: 'Transaction complete! Funds have been released to the seller',
            descUpcoming: 'Funds are released to the seller, completing the transaction.',
            getDetailCompleted: function(evt) {
                return '<div class="tl-detail-row"><span class="tl-detail-label">Released by:</span><span class="tl-detail-value">'+esc(t.sellerName||t.sellerUsername||'Seller')+'</span></div>';
            },
            getDescActiveExtra: function() { return ''; }
        },
    ];

    const statusOrder = ['Created', 'AwaitingFunding', 'Funded', 'InProgress', 'Delivered', 'Released'];
    // Terminal detection uses the headline displayStatus (covers payout-state
    // refunds whose raw status is PayoutInitiated/Settled/Failed).
    var effStatus = t.displayStatus || t.status;
    // "Dispatched" is the headline displayStatus for any funded/in-progress
    // transaction with an active delivery record (backend ComputeDisplayStatus).
    // It is NOT a stage key in statusOrder — without this normalization the
    // stage index resolves to -1 and the ENTIRE chain renders gray (no green
    // completed dots, no gold/yellow active dot). Map it to the InProgress
    // (Dispatched) stage so the lifecycle colors come back even when the
    // delivery record hasn't loaded yet (delivery param is null).
    if (effStatus === 'Dispatched') effStatus = 'InProgress';
    // UnderReview is the post-dispute admin-review pause (money held, flow frozen)
    // — like Disputed it is NOT in statusOrder, so it must render a terminal-style
    // marker rather than an empty all-gray chain. Amber reads as "paused awaiting
    // admin" (red stays reserved for an actually disputed transaction).
    var isTerminalState = effStatus === 'Cancelled' || effStatus === 'Refunded' || effStatus === 'Disputed' || effStatus === 'UnderReview';
    // Base currentIdx on the effective status, but advance to Dispatched (InProgress)
    // when delivery has been submitted, even if transaction is still 'Funded'.
    // NEVER for terminal states — a cancelled/refunded/disputed transaction must not
    // show an active (pulsing "rolling") stage; its flow is over.
    var currentIdx = statusOrder.indexOf(effStatus);
    var hasActiveDelivery = delivery && delivery.status && delivery.status !== 'AwaitingDispatch';
    if (hasActiveDelivery && currentIdx < 3 && !isTerminalState) {
        currentIdx = 3; // InProgress = Dispatched
    }

    // Build event map: ToStatus -> { actorId, createdAt }
    var eventMap = {};
    if (t.events && Array.isArray(t.events)) {
        t.events.forEach(function(e) {
            if (e.toStatus && !eventMap[e.toStatus]) {
                eventMap[e.toStatus] = { actorId: e.actorId, createdAt: e.createdAt };
            }
        });
    }

    function getEventTime(statusKey) {
        var evt = eventMap[statusKey];
        if (evt && evt.createdAt) return formatDateTime(evt.createdAt);
        // Fallback: use direct fields on the transaction
        if (statusKey === 'Created') return formatDateTime(t.createdAt);
        if (statusKey === 'Funded' && t.fundedAt) return formatDateTime(t.fundedAt);
        if (statusKey === 'Delivered' && t.deliveredAt) return formatDateTime(t.deliveredAt);
        if (statusKey === 'Released' && t.releasedAt) return formatDateTime(t.releasedAt);
        return '';
    }

    var html = '<div class="tl-chain">';

    stageDefs.forEach(function(s, i) {
        var isCompleted = i < currentIdx;
        var isActive = i === currentIdx && currentIdx >= 0;
        var isUpcoming = i > currentIdx;
        var isCancelledOrRefunded = effStatus === 'Cancelled' || effStatus === 'Refunded';

        // For cancelled/refunded transactions, mark stages up to current as completed, everything after as skipped
        var dotClass, itemClass;
        if (isCancelledOrRefunded && i <= currentIdx && currentIdx >= 0) {
            dotClass = 'tl-dot-green';
            itemClass = 'completed';
            isCompleted = true;
            isActive = false;
            isUpcoming = false;
        } else if (isCompleted) {
            dotClass = 'tl-dot-green';
            itemClass = 'completed';
        } else if (isActive) {
            dotClass = 'tl-dot-yellow';
            itemClass = 'active';
        } else if (isCancelledOrRefunded && i > currentIdx) {
            // Skip future stages for cancelled/refunded
            return; // skip this iteration
        } else {
            dotClass = 'tl-dot-gray';
            itemClass = 'upcoming';
        }

        var dotContent = isCompleted ? '<svg viewBox="0 0 24 24"><polyline points="20 6 9 17 4 12"/></svg>' : '';
        var eventTime = getEventTime(s.key);
        var detailId = 'tl-detail-' + i;
        var isViewerBuyer = sameUser(state.user?.id, t.buyerId);

        // Description text (plain text only - no HTML, will be safely escaped)
        var descText = '';
        if (isCompleted) {
            // Show a brief summary inline for completed stages
            if (s.key === 'Created') {
                var sName = t.sellerName || t.sellerUsername || 'Seller';
                var dp = parseDescription(t.description);
                descText = 'by ' + sName + (dp.category ? ' - ' + dp.category : '') + (dp.text && dp.text !== '-' ? ': ' + trunc(dp.text, 30) : '');
            } else if (s.key === 'AwaitingFunding') {
                descText = 'Funded by ' + (t.buyerName || t.buyerUsername || 'Buyer');
            } else if (s.key === 'Funded') {
                descText = 'Funds secured in escrow';
            } else if (s.key === 'InProgress') {
                descText = 'Dispatched by ' + (t.sellerName || t.sellerUsername || 'Seller');
            } else if (s.key === 'Delivered') {
                descText = 'Confirmed by ' + (t.buyerName || t.buyerUsername || 'Buyer');
            } else if (s.key === 'Released') {
                descText = 'Released to seller';
            }
        } else if (isActive) {
            descText = s.descActive;
            var extra = s.getDescActiveExtra ? s.getDescActiveExtra() : '';
            if (extra) descText = descText + ' ' + extra;
        }

        html += '<div class="tl-chain-item '+itemClass+'" onclick="toggleTlDetail(\''+detailId+'\')">'+
            '<div class="tl-chain-dot '+dotClass+'">'+dotContent+'</div>'+
            '<div class="tl-chain-line"></div>'+
            '<div class="tl-chain-content">'+
                '<div class="tl-chain-title">'+esc(s.label)+'</div>'+
                (eventTime ? '<div class="tl-chain-meta">'+eventTime+'</div>' : '')+
                '<div class="tl-chain-desc">'+esc(descText)+'</div>'+
                '<div class="tl-chain-detail'+(isCompleted?' open':'')+'" id="'+detailId+'">'+
                    (isCompleted ? s.getDetailCompleted(eventMap[s.key]) : 
                        '<div class="tl-detail-text">'+
                            (isActive ? getActiveDetailText(s.key, t, isViewerBuyer) : getUpcomingDetailText(s.key, t, isViewerBuyer)) +
                        '</div>')+
                '</div>'+
            '</div>'+
        '</div>';
    });

    // Handle Cancelled/Refunded/Disputed terminal state — the flow is OVER: no
    // active/rolling indicator, and the marker is GRAY + non-clickable for
    // cancelled/refunded (red is reserved for an actually disputed transaction).
    if (isTerminalState) {
        var terminalLabel = effStatus === 'Disputed' ? 'Disputed' : effStatus === 'UnderReview' ? 'Under Review' : effStatus;
        var terminalDesc = effStatus === 'Disputed' ? 'Transaction disputed' : effStatus === 'UnderReview' ? 'Dispute under admin review — funds remain held' : 'Transaction '+effStatus.toLowerCase();
        var terminalDetail = '';
        if (effStatus === 'Disputed') {
            terminalDetail = '<div class="tl-detail-text">A dispute has been opened on this transaction. An admin will review the case.</div>';
        } else if (effStatus === 'UnderReview') {
            terminalDetail = '<div class="tl-detail-text">A dispute is being reviewed by an admin. Funds remain held in escrow until the case is resolved.</div>';
        } else if (effStatus === 'Cancelled') {
            terminalDetail = '<div class="tl-detail-text">The transaction was cancelled. No funds were transferred.</div>';
        } else {
            terminalDetail = '<div class="tl-detail-text">The funds have been refunded to the buyer.</div>';
        }
        // UnderReview uses amber — the dispute marker is red, cancelled/refunded gray.
        var terminalDotClass = effStatus === 'Disputed' ? 'tl-dot-red' : effStatus === 'UnderReview' ? 'tl-dot-yellow' : 'tl-dot-gray';
        var terminalTitleColor = effStatus === 'Disputed' ? 'var(--danger)' : effStatus === 'UnderReview' ? 'var(--warning)' : 'var(--text-dim)';
        // Terminal markers are inert — no onclick, no expandable detail for the
        // cancelled/refunded case (disputed/under-review keep their read-only detail block).
        html += '<div class="tl-chain-item terminal">'+
            '<div class="tl-chain-dot '+terminalDotClass+'"><svg viewBox="0 0 24 24"><line x1="18" y1="6" x2="6" y2="18"/><line x1="6" y1="6" x2="18" y2="18"/></svg></div>'+
            '<div class="tl-chain-content">'+
                '<div class="tl-chain-title" style="color:'+terminalTitleColor+'">'+esc(terminalLabel)+'</div>'+
                '<div class="tl-chain-desc">'+esc(terminalDesc)+'</div>'+
                ((effStatus === 'Disputed' || effStatus === 'UnderReview') ? '<div class="tl-chain-detail open" id="tl-detail-terminal">'+terminalDetail+'</div>' : '')+
            '</div>'+
        '</div>';
    }

    html += '</div>';
    return html;
}

function getActiveDetailText(key, t, isBuyer) {
    var buyerTexts = {
        'Created': 'The seller created this escrow transaction. You now need to fund the escrow to proceed with the purchase.',
        'AwaitingFunding': 'You need to pay the full amount into escrow to secure this transaction. Once funds are confirmed, the seller will dispatch the item.',
        'Funded': 'Your funds are secured in escrow. The seller has been notified to dispatch the item. You will be able to confirm delivery once it arrives.',
        'InProgress': 'The seller has dispatched the item. Once you receive and inspect the item, please confirm delivery. If the item is not as described, you can open a dispute.',
        'Delivered': 'You have confirmed delivery. The seller will now release the funds to complete this transaction.',
        'Released': 'This transaction is complete. The seller has received the funds.',
    };
    var sellerTexts = {
        'Created': 'This escrow transaction was created. The buyer needs to fund the escrow before you can dispatch the item.',
        'AwaitingFunding': 'The buyer needs to pay the full amount into escrow. You will be notified once funds are confirmed so you can dispatch the item.',
        'Funded': 'The buyer has deposited funds into escrow. You should now dispatch the item to the buyer. Package securely and obtain a delivery receipt.',
        'InProgress': 'You have dispatched the item. The buyer will confirm delivery upon receipt. If there are issues, a dispute may be opened.',
        'Delivered': 'The buyer has confirmed delivery. Release the funds to complete the transaction. Your payout minus the platform fee will be credited to your wallet.',
        'Released': 'This transaction is complete. Funds have been released to your account.',
    };
    return (isBuyer ? buyerTexts : sellerTexts)[key] || 'Awaiting action at this stage.';
}

function getUpcomingDetailText(key, t, isBuyer) {
    var buyerTexts = {
        'Created': 'The seller initiates an escrow by creating a transaction with item details. You review and decide to fund the escrow.',
        'AwaitingFunding': 'You pay the full amount into escrow. Your funds are held securely by the platform until you confirm satisfactory delivery.',
        'Funded': 'Your funds are confirmed in escrow. The seller prepares and dispatches the item to you.',
        'InProgress': 'The seller has dispatched the item. You receive and inspect it, then confirm delivery. You have an inspection window to verify the item.',
        'Delivered': 'You confirm satisfactory delivery. The seller then releases the funds from escrow to complete the transaction.',
        'Released': 'The transaction is complete. You receive a receipt and the seller gets paid minus platform fees.',
    };
    var sellerTexts = {
        'Created': 'You create an escrow transaction with the item details. The buyer is notified to fund the escrow.',
        'AwaitingFunding': 'The buyer pays the full amount into escrow. Funds are held securely until both parties meet their obligations.',
        'Funded': 'Funds are confirmed in escrow. You prepare and dispatch the item to the buyer. Share tracking information with the buyer.',
        'InProgress': 'You have dispatched the item. The buyer receives and inspects it, then confirms delivery. They have an inspection window to verify.',
        'Delivered': 'The buyer confirms satisfactory delivery. You release the funds from escrow to complete the transaction.',
        'Released': 'The transaction is complete. Funds are transferred to your wallet minus the platform fee. A receipt is available.',
    };
    return (isBuyer ? buyerTexts : sellerTexts)[key] || 'This stage is yet to be reached.';
}

// Toggle timeline detail section visibility
function toggleTlDetail(id) {
    var el = document.getElementById(id);
    if (el) {
        var isOpening = !el.classList.contains('open');
        el.classList.toggle('open');
        toast(isOpening ? 'Details expanded' : 'Details collapsed', 'info');
    }
}

async function fundTransaction(id) {
    toast('Funding escrow...', 'info');
    const res = await apiPost('/escrow/'+id+'/fund');
    if (res) { toast('Escrow funded!', 'success'); closeModal(); loadTransactions(); }
}

// NOTE: the legacy /escrow/{id}/start-delivery endpoint is intentionally NOT
// exposed — it flips a transaction to InProgress without creating a delivery
// record or buyer PIN, which strands the flow. Sellers must use
// /delivery/{id}/submit-dispatch (submitDispatch) instead.

async function confirmDelivery(id) {
    const res = await apiPost('/escrow/'+id+'/confirm-delivery');
    if (res) { toast('Delivery confirmed!', 'success'); closeModal(); loadTransactions(); }
}

async function releaseFunds(id) {
    if (!confirm('Release funds to seller? This cannot be undone.')) return;
    const settlementRef = 'RLS-'+Date.now();
    // Release is step-up protected ([RequireStepUp] → 401 without a valid step-up).
    // Collect the password and send it as X-Step-Up-Password (the step-up alternative
    // path), and keep the session intact on a failed attempt instead of logging out.
    const password = prompt('Confirm your password to authorize this release:');
    if (!password) return;
    const res = await apiPost('/escrow/'+id+'/release', { settlementRef }, {
        headers: { 'X-Step-Up-Password': password },
        skipLogoutOn401: true,
    });
    if (res) { toast('Funds released to seller!', 'success'); closeModal(); loadTransactions(); }
}

async function cancelTransaction(id) {
    const reason = prompt('Reason for cancellation:');
    if (!reason) return;
    const res = await apiPost('/escrow/'+id+'/cancel', { reason });
    if (res) { toast('Transaction cancelled.', 'success'); closeModal(); loadTransactions(); }
}

//  Dispute Form (auto-populated) 
async function showDisputeForm(id) {
    const t = await apiGet('/escrow/'+id);
    if (!t) return;
    const isBuyer = sameUser(t.buyerId, state.user?.id);
    const otherName = isBuyer ? esc(t.sellerUsername||t.sellerName||shortId(t.sellerId)) : esc(t.buyerUsername||t.buyerName||shortId(t.buyerId));

    clearFieldErrors();
    openModal(560,
        '<h3> Open Dispute</h3>'+
        '<div class="alert alert-warning" style="margin-bottom:16px">'+
            'Opening dispute on: <strong>'+esc(t.reference||shortId(t.id))+'</strong>'+
        '</div>'+
        '<div class="modal-section"><div class="modal-section-title">Transaction Details</div>'+
        '<table class="detail-table" style="margin-bottom:16px">'+
            '<tr><td class="dt-label">Amount</td><td class="dt-value">'+formatMoney(isBuyer ? t.amount : sellerPayout(t))+'</td></tr>'+
            '<tr><td class="dt-label">Description</td><td class="dt-value">'+(function(){ var dp=parseDescription(t.description); return (dp.category?'<span style="font-size:11px;color:var(--text-muted);display:block">'+esc(dp.category)+'</span>':'')+'<span>'+esc(dp.text)+'</span>'; })()+'</td></tr>'+
            '<tr><td class="dt-label">Status</td><td class="dt-value">'+statusBadge(t.status)+'</td></tr>'+
            '<tr><td class="dt-label">Counterparty</td><td class="dt-value">'+otherName+'</td></tr>'+
            '<tr><td class="dt-label">Trust Score</td><td class="dt-value">'+(state.user?.trustScore||'?')+'/100</td></tr>'+
        '</table></div>'+
        '<div class="form-group"><label>Reason for Dispute</label>'+
        '<textarea id="disputeReason" rows="3" placeholder="Describe what went wrong..." required></textarea><div class="field-error" id="FE_disputeReason"></div></div>'+
        '<div class="form-group"><label>Confirm Password (authorizes this action)</label>'+
        '<input type="password" id="disputePassword" required autocomplete="current-password" placeholder="Enter your account password"><div class="field-error" id="FE_disputePassword"></div></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-danger" onclick="submitDispute(\''+t.id+'\')"> Open Dispute</button></div>'
    );
}

async function submitDispute(id) {
    clearFieldErrors();
    const reason = $('disputeReason')?.value?.trim();
    if (!reason) { toast('Please describe the reason for the dispute', 'warning'); return; }
    const password = $('disputePassword')?.value;
    if (!password) { toast('Enter your password to authorize opening the dispute', 'warning'); return; }
    // Step-up is REQUIRED for dispute (backend returns 401 otherwise). Sending the
    // password in X-Step-Up-Password satisfies step-up without an OTP round-trip, and
    // skipLogoutOn401 ensures a wrong password never looks like a session expiry.
    const res = await apiPost('/escrow/'+id+'/dispute', { reason }, {
        headers: { 'X-Step-Up-Password': password },
        skipLogoutOn401: true,
    });
    if (res) { toast('Dispute opened! An admin will review it.', 'warning'); closeModal(); loadTransactions(); }
    else if (state.lastValidationErrors) { showFieldErrors(state.lastValidationErrors); }
}

async function openDispute(id) { showDisputeForm(id); }

// ── Dispatch Form ────────────────────────────────────────────────

async function showDispatchForm(id) {
    const t = await apiGet('/escrow/'+id);
    if (!t) return;

    // DEC-5: mint the split before the form renders, so the seller can write their own six
    // digits on the slip the handoff photo must show. Reopening within the TTL returns the
    // same digits; a failed mint means there is nothing to photograph, so do not open an
    // empty form. The buyer's half is never returned by this endpoint.
    const dispatchCode = await apiPost('/delivery/'+id+'/open-dispatch-form', {});
    if (!dispatchCode) {
        toast('Could not open the dispatch form. Please try again.', 'warning');
        return;
    }
    if (dispatchCode.reissued) toast(dispatchCode.message, 'warning');

    clearFieldErrors();
    openModal(580,
        '<h3> Place Handoff Call</h3>'+
        '<div class="alert alert-info" style="margin-bottom:16px">'+
            'Dispatch for: <strong>'+esc(t.reference||shortId(t.id))+'</strong> — '+formatMoney(sellerPayout(t))+'</div>'+
        '<div class="alert alert-success" style="margin-bottom:16px">'+
            '<div style="font-size:11px;letter-spacing:1px;color:var(--text-muted);margin-bottom:4px">YOUR 6-DIGIT HANDOFF CODE</div>'+
            '<div class="cell-mono" style="font-size:24px;letter-spacing:6px">'+esc(dispatchCode.sellerPin)+'</div>'+
            (dispatchCode.reissued ? '<div style="margin-top:8px;font-size:12px;color:var(--warning)">'+esc(dispatchCode.message)+'</div>' : '')+
            '<div class="help-text" style="margin-top:8px">Write the 6 digits shown above on a slip and include it in the photo. '+
                'Give this 6-digit code to your rider only when you hand them the package in person. '+
                'Never read it out over a phone call beforehand.</div>'+
        '</div>'+
        '<div class="form-group"><label>Dispatch Type</label>'+
        '<select id="dispType" onchange="toggleDispatchFields()">'+
            '<option value="InformalRider">Informal Rider (okada/keke)</option>'+
            '<option value="BusPark">Bus Park / Dropoff</option>'+
            '<option value="FormalCourier">Formal Courier (e.g., DHL, GIG)</option>'+
        '</select></div>'+
        '<div id="dispHighValueWarning" class="alert alert-warning" style="display:none;margin-bottom:12px">'+
            '&#9888; This is a high-value transaction. Formal courier with tracking code is required for items ≥ ₦500,000.'+
        '</div>'+
        '<div class="form-group"><label>Rider / Driver Name</label>'+
        '<input id="dispRiderName" required placeholder="e.g., John Doe"><div class="field-error" id="FE_dispRiderName"></div></div>'+
        '<div class="form-group"><label>Rider / Driver Phone</label>'+
        '<input id="dispRiderPhone" required placeholder="e.g., 08012345678"><div class="field-error" id="FE_dispRiderPhone"></div></div>'+
        '<div id="dispPickupFields" style="display:none">'+
            '<div class="form-group"><label>Pickup Station Name</label>'+
            '<input id="dispStationName" placeholder="e.g., Mile 2 Park"></div>'+
            '<div class="form-group"><label>Pickup Station Address</label>'+
            '<input id="dispStationAddr" placeholder="e.g., 123 Lagos Rd"></div></div>'+
        '<div id="dispCourierFields" style="display:none">'+
            '<div class="form-group"><label>Courier Company</label>'+
            '<input id="dispCourierName" placeholder="e.g., DHL, GIG Logistics"></div>'+
            '<div class="form-group"><label>Tracking Code</label>'+
            '<input id="dispTrackingCode" placeholder="Tracking number"></div></div>'+
        '<div class="form-group"><label>Handoff Photo URL</label>'+
        '<input id="dispPhotoUrl" placeholder="https://..."><div class="field-error" id="FE_dispPhotoUrl"></div>'+
        '<div class="help-text">Photo is required for informal rider/bus-park dispatch. The slip in the photo must show the 6-digit handoff code above.</div></div>'+
        '<div class="form-group" id="dispAckGroup" style="display:none">'+
            '<div class="alert alert-warning" style="margin-bottom:8px;font-size:12px">&#9888; Informal riders and bus-park drop-offs have <strong>no tracking</strong>. Delivery status is only verifiable through the buyer\'s confirmation, and PayGuard may not be able to trace the item if it goes missing.</div>'+
            '<label class="checkbox-label"><input type="checkbox" id="dispAck" onchange="updateDispatchSubmitState()"> '+
            'I understand and accept the risk of dispatching without formal tracking.</label></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-success" id="dispSubmitBtn" onclick="submitDispatch(\''+id+'\')"> Place Handoff Call</button></div>'
    );
    toggleDispatchFields();
}

function updateDispatchSubmitState() {
    const type = $('dispType')?.value;
    const isInformalOrBus = type === 'InformalRider' || type === 'BusPark';
    const ack = $('dispAck')?.checked || false;
    const btn = $('dispSubmitBtn');
    if (btn) {
        btn.disabled = isInformalOrBus && !ack;
        btn.style.opacity = (isInformalOrBus && !ack) ? '0.5' : '1';
        btn.style.cursor = (isInformalOrBus && !ack) ? 'not-allowed' : 'pointer';
    }
}

// Dispatch-type switch: show/hide method-specific fields and re-gate the submit button.
function setDispatchTypeFromSelect() { toggleDispatchFields(); }

async function toggleDispatchFields() {
    const type = $('dispType')?.value;
    const isBus = type === 'BusPark';
    const isCourier = type === 'FormalCourier';
    const isInformal = type === 'InformalRider';
    $('dispPickupFields').style.display = isBus ? 'block' : 'none';
    $('dispCourierFields').style.display = isCourier ? 'block' : 'none';
    $('dispAckGroup').style.display = isInformal || isBus ? 'block' : 'none';
    // Show warning for high-value
    var amount = parseFloat(state._currentTxnAmount || '0');
    $('dispHighValueWarning').style.display = (amount >= 500000 && !isCourier) ? 'block' : 'none';
    updateDispatchSubmitState();
}

async function submitDispatch(id) {
    clearFieldErrors();
    const dispatchType = $('dispType')?.value;
    const riderName = $('dispRiderName')?.value?.trim();
    const riderPhone = $('dispRiderPhone')?.value?.trim();
    const stationName = $('dispStationName')?.value?.trim() || null;
    const stationAddr = $('dispStationAddr')?.value?.trim() || null;
    const courierName = $('dispCourierName')?.value?.trim() || null;
    const trackingCode = $('dispTrackingCode')?.value?.trim() || null;
    const photoUrl = $('dispPhotoUrl')?.value?.trim() || null;
    const ack = $('dispAck')?.checked || false;

    if (!riderName) { toast('Rider name is required', 'warning'); return; }
    if (!riderPhone) { toast('Rider phone is required', 'warning'); return; }
    if (!photoUrl && dispatchType !== 'FormalCourier') { toast('Handoff photo is required for this dispatch type', 'warning'); return; }
    if ((dispatchType === 'InformalRider' || dispatchType === 'BusPark') && !ack) { toast('Please read and confirm the informal dispatch warning before submitting', 'warning'); return; }

    toast('Placing handoff call...', 'info');
    const res = await apiPost('/delivery/'+id+'/submit-dispatch', {
        dispatchType, riderOrBusName: riderName, riderOrBusPhone: riderPhone,
        pickupStationName: stationName, pickupStationAddress: stationAddr,
        formalCourierName: courierName, formalCourierTrackingCode: trackingCode,
        handoffPhotoUrl: photoUrl, informalAcknowledged: ack
    });
    if (res) {
        toast('Handoff call placed! The rider will call you back with the dispatch code.', 'success');
        closeModal();
        // Auto-trigger the dispatch call
        const callRes = await apiPost('/delivery/'+id+'/trigger-dispatch-call');
        showTransactionDetail(id);
    }
}

// ── Delivery PIN Confirmation ──────────────────────────────────────

async function showConfirmDeliveryPinForm(id) {
    openModal(460,
        '<h3> Enter Delivery Code</h3>'+
        '<p style="color:var(--text-muted);margin-bottom:16px">The rider-arrival call announced your 6-digit delivery code. '+
        'Enter it to verify — once verified, a “Package Received” button appears to complete the handoff. '+
        'Only verify when you have inspected the item and it matches the description.</p>'+
        '<div class="form-group"><label>Delivery Code (6 digits)</label>'+
        '<input id="delPin" type="text" maxlength="6" pattern="[0-9]{6}" inputmode="numeric" autocomplete="off" '+
        'style="font-size:24px;letter-spacing:8px;text-align:center;font-family:monospace" placeholder="000000">'+
        '<div class="field-error" id="FE_delPin"></div></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-primary" onclick="verifyDeliveryCode(\''+id+'\')"> Verify Code</button></div>'
    );
}

async function verifyDeliveryCode(id) {
    clearFieldErrors();
    const pin = $('delPin')?.value?.trim();
    if (!pin || !/^[0-9]{6}$/.test(pin)) {
        toast('Please enter a valid 6-digit delivery code', 'warning');
        return;
    }
    const res = await apiPost('/delivery/'+id+'/verify-delivery-code', { code: pin });
    if (res) {
        if (res.isMatch) {
            toast('Code verified! Tap “Package Received” to complete the delivery.', 'success');
            closeModal(); showTransactionDetail(id);
        } else {
            toast(res.message || 'Invalid code', 'warning');
        }
    }
}

async function confirmDeliveryByPin(id) {
    const res = await apiPost('/delivery/'+id+'/confirm-delivery', { pin: '' });
    if (res) { toast('Delivery confirmed! Thank you.', 'success'); showTransactionDetail(id); }
}

async function confirmDispatch(id) {
    toast('Completing dispatch...', 'info');
    const res = await apiPost('/delivery/'+id+'/confirm-dispatch');
    if (res) { toast('Dispatched! Item is now in transit.', 'success'); showTransactionDetail(id); }
}

// ── Still Waiting ─────────────────────────────────────────────────

async function triggerDispatchCall(id) {
    toast('Initiating handoff call to the rider...', 'info');
    const res = await apiPost('/delivery/'+id+'/trigger-dispatch-call');
    if (res) {
        toast('Handoff call placed! The call announces your 6-digit dispatch code — enter it to confirm dispatch.', 'success');
        showTransactionDetail(id);
    }
}

async function riderIsHere(id) {
    toast('Acknowledging rider arrival...', 'info');
    const res = await apiPost('/delivery/'+id+'/rider-is-here');
    if (res) {
        // The tap only arms the leg — it places no call. The rider has to dial the handoff number
        // from their own phone, and that inbound call is what announces the code. Saying "we are
        // calling the rider" here would be the old outbound flow and would be a lie.
        toast('Give the rider the handoff number shown below and ask them to call it. Their call confirms it is them, and it reads out your delivery code.', 'success');
        showTransactionDetail(id);
    }
}

// ── Dispatch Code Verification (seller) ───────────────────────────
//
// The seller never types the dispatch code in production. The rider enters it on the IVR
// call, the webhook at IvrWebhookController runs the same verifier, and the record moves to
// DispatchConfirmed. This watcher is what carries that result back to an open modal.
//
// Only the production path needs it: in development the seller drives the DTMF directly from
// the code box, so there is nothing to wait for.

const DISPATCH_WATCH_INTERVAL_MS = 4000;
const DISPATCH_WATCH_MAX_MS = 5 * 60 * 1000;

let dispatchWatchTimer = null;

function stopDispatchStatusWatch() {
    if (dispatchWatchTimer) {
        clearInterval(dispatchWatchTimer);
        dispatchWatchTimer = null;
    }
}

/**
 * Polls the delivery record while the seller waits on the IVR call, and re-opens the modal
 * once the status changes.
 *
 * Bounded and self-stopping: a seller who leaves the tab open on a call that never connects
 * must not keep a timer running for the life of the page. It also stops on any error, since
 * a watcher that spams a failing endpoint is worse than no watcher — the seller can still
 * reload, and "Re-send dispatch call" is right there.
 */
function startDispatchStatusWatch(id) {
    stopDispatchStatusWatch();

    const startedAt = Date.now();
    dispatchWatchTimer = setInterval(async function () {
        if (Date.now() - startedAt > DISPATCH_WATCH_MAX_MS) {
            stopDispatchStatusWatch();
            return;
        }
        let detail = null;
        try {
            detail = await apiGet('/delivery/' + id + '/delivery');
        } catch (e) {
            stopDispatchStatusWatch();
            return;
        }
        if (!detail || !detail.status) {
            stopDispatchStatusWatch();
            return;
        }

        // Anything past the waiting state means the IVR reached a verdict — confirmed,
        // or locked after three failed attempts. Both need the seller to act, and the
        // re-render is what tells them which happened.
        const verdict = detail.status === 'DispatchConfirmed' || detail.status === 'DispatchLocked';
        if (verdict) {
            stopDispatchStatusWatch();

            // Re-render only if the seller is still looking at this transaction. The
            // modal overlay outlives sidebar navigation (it is only ever removed by
            // closeModal), so without this a seller who wandered off to another view
            // would be yanked back into this modal by a verdict they never saw arrive.
            // Fails safe: if ownership cannot be confirmed, stop rather than interrupt.
            const overlay = document.getElementById('modalOverlay');
            if (!overlay || overlay.dataset.pgOwner !== String(id)) return;
            showTransactionDetail(id);
        }
    }, DISPATCH_WATCH_INTERVAL_MS);
}

/**
 * Completes the dispatch once the IVR has verified the code. Calls the real
 * confirm-dispatch endpoint — this is the one leg that was genuinely unreachable from the
 * web app before, because the only route to it sat behind the mock DTMF endpoint.
 */
async function completeDispatchAfterIvr(id) {
    const btn = $('completeDispatchBtn');
    if (btn) { btn.disabled = true; btn.textContent = ' Completing...'; }
    try {
        const res = await apiPost('/delivery/' + id + '/confirm-dispatch');
        if (res) {
            stopDispatchStatusWatch();
            toast('Dispatch complete! Item is now in transit.', 'success');
            closeModal();
            showTransactionDetail(id);
        }
    } catch (e) {
        toast('Could not complete the dispatch: ' + (e.message || 'Unknown error'), 'warning');
    }
    if (btn) { btn.disabled = false; btn.textContent = ' Complete dispatch'; }
}

/**
 * Issues a fresh dispatch code after the IVR locked the call, and re-arms the waiting state.
 *
 * Without this the web app had no recovery from a locked dispatch at all: the record sat at
 * DispatchLocked with no control anywhere in the UI, and the mobile app — which has had one
 * since the two-step flow landed — was the only place a seller could get unstuck. Re-issuing
 * mints new split codes server-side, so the new halves never pass through the client; this
 * only re-reads the detail and shows the seller their own half, which the card already gates
 * on `isSeller`.
 */
async function reissueDelivery(id) {
    const btn = $('reissueDispatchBtn');
    if (btn) { btn.disabled = true; btn.textContent = ' Issuing...'; }
    try {
        const res = await apiPost('/delivery/' + id + '/reissue-delivery');
        if (res) {
            stopDispatchStatusWatch();
            toast('A new dispatch code has been issued.', 'success');
            closeModal();
            // The re-render places the call to the rider with the new code, which is the
            // whole point of re-issuing.
            showTransactionDetail(id);
        }
    } catch (e) {
        toast('Could not issue a new code: ' + (e.message || 'Unknown error'), 'warning');
    }
    if (btn) { btn.disabled = false; btn.textContent = ' Issue a new code'; }
}

/**
 * Development-only: simulate the DTMF the IVR would collect, then complete the dispatch.
 * Guarded because it posts to the [MockOnly] mock-enter-dtmf route, and because the row is
 * reachable from the console via window even when the card correctly omits the code box.
 */
async function verifyAndConfirmDispatch(id) {
    if (state.mockEnabled !== true) {
        toast('The dispatch code is entered by the rider on the call, not here', 'warning');
        return;
    }
    const codeInput = $('dispatchCodeInput');
    const code = codeInput?.value?.trim();
    if (!code || code.length !== 6 || !/^[0-9]{6}$/.test(code)) {
        toast('Please enter a valid 6-digit dispatch code', 'warning');
        return;
    }
    const btn = $('verifyDispatchCodeBtn');
    if (btn) { btn.disabled = true; btn.textContent = ' Verifying...'; }
    try {
        // First verify the code via the DTMF endpoint (dispatch leg, no callSid needed)
        const res = await apiPost('/delivery/mock-enter-dtmf', {
            callSid: '', dtmfDigits: code, isDispatchLeg: true
        });
        if (res?.isMatch) {
            // Code verified — auto-confirm dispatch
            const confirmRes = await apiPost('/delivery/'+id+'/confirm-dispatch');
            if (confirmRes) {
                toast('Dispatch complete! Item is now in transit.', 'success');
                closeModal();
                showTransactionDetail(id);
            }
        } else {
            toast(res?.message || 'Invalid dispatch code.', 'warning');
        }
    } catch (e) {
        toast('Code verification failed: ' + (e.message || 'Unknown error'), 'warning');
    }
    if (btn) { btn.disabled = false; btn.textContent = ' Verify code'; }
}

async function resendDispatchCall(id) {
    var remaining = getResendCooldownRemaining();
    if (remaining > 0) {
        toast('Please wait ' + remaining + 's before re-sending the call.', 'warning');
        return;
    }
    setResendCooldown();
    updateResendLinks();
    const placing = $('dispatchCallPlacing');
    const ready = $('dispatchCallReady');
    if (placing) placing.style.display = 'flex';
    if (ready) ready.style.display = 'none';
    try {
        await apiPost('/delivery/'+id+'/trigger-dispatch-call');
        toast('Rider called again with the dispatch code.', 'success');
    } catch (e) {
        toast('Re-call failed: ' + (e.message || 'Unknown error'), 'warning');
    }
    if (placing) placing.style.display = 'none';
    if (ready) ready.style.display = 'block';
}

// ── Delivery Code Verification (buyer, auto-confirm) ──────────────
async function verifyAndConfirmDelivery(id) {
    const codeInput = $('deliveryCodeInput');
    const code = codeInput?.value?.trim();
    if (!code || code.length !== 6 || !/^[0-9]{6}$/.test(code)) {
        toast('Please enter a valid 6-digit delivery code', 'warning');
        return;
    }
    const btn = $('verifyDeliveryCodeBtn');
    if (btn) { btn.disabled = true; btn.textContent = ' Verifying...'; }
    try {
        const res = await apiPost('/delivery/'+id+'/verify-delivery-code', { code });
        if (res?.isMatch) {
            // Code verified — auto-confirm delivery to complete the handoff (matching
            // the seller's dispatch-code flow which auto-confirms after verification).
            await apiPost('/delivery/'+id+'/confirm-delivery', { pin: '' });
            toast('Delivery confirmed! Funds will be released to the seller.', 'success');
            closeModal();
            showTransactionDetail(id);
        } else {
            toast(res?.message || 'Invalid delivery code.', 'warning');
        }
    } catch (e) {
        toast('Code verification failed: ' + (e.message || 'Unknown error'), 'warning');
    }
    if (btn) { btn.disabled = false; btn.textContent = ' Verify Code'; }
}

async function resendRiderCode(id) {
    var remaining = getResendCooldownRemaining();
    if (remaining > 0) {
        toast('Please wait ' + remaining + 's before re-announcing.', 'warning');
        return;
    }
    setResendCooldown();
    // Under the inbound handoff (DEC-6) there is nothing for the platform to re-send: no call was
    // ever placed to the rider. The buyer's copy of the code is always available here, and the
    // rider's copy comes from the call they make. So the useful action is to show the buyer where
    // the handoff number is, not to pretend a call went out.
    showTransactionDetail(id);
    toast('Your delivery code is shown above. If the rider has not called the handoff number yet, ask them to dial it.', 'info');
}

async function pingStillWaiting(id) {
    toast('Sending still-waiting ping...', 'info');
    const res = await apiPost('/delivery/'+id+'/still-waiting');
    if (res) { toast('Still waiting recorded. Overdue timer extended.', 'info'); showTransactionDetail(id); }
}

// ── Return Dispatch Form ───────────────────────────────────────────

async function showReturnDispatchForm(id) {
    openModal(560,
        '<h3> Submit Return Dispatch</h3>'+
        '<p style="color:var(--text-muted);margin-bottom:16px">Please submit return dispatch details. A photo of the handoff is mandatory. '+
        'Make sure the item is securely packaged.</p>'+
        '<div class="form-group"><label>Rider / Driver Name</label>'+
        '<input id="retRiderName" required placeholder="e.g., John Doe"><div class="field-error" id="FE_retRiderName"></div></div>'+
        '<div class="form-group"><label>Rider / Driver Phone</label>'+
        '<input id="retRiderPhone" required placeholder="e.g., 08012345678"><div class="field-error" id="FE_retRiderPhone"></div></div>'+
        '<div class="form-group"><label>Pickup Station (optional)</label>'+
        '<input id="retStation" placeholder="e.g., Mile 2 Park"></div>'+
        '<div class="form-group"><label>Handoff Photo URL (required)</label>'+
        '<input id="retPhotoUrl" required placeholder="https://..."><div class="field-error" id="FE_retPhotoUrl"></div>'+
        '<div class="help-text">Include a slip with the return details in the photo.</div></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-warning" onclick="submitReturnDispatch(\''+id+'\')"> Submit Return</button></div>'
    );
}

async function submitReturnDispatch(id) {
    clearFieldErrors();
    const riderName = $('retRiderName')?.value?.trim();
    const riderPhone = $('retRiderPhone')?.value?.trim();
    const station = $('retStation')?.value?.trim() || null;
    const photoUrl = $('retPhotoUrl')?.value?.trim();

    if (!riderName) { toast('Rider name is required', 'warning'); return; }
    if (!riderPhone) { toast('Rider phone is required', 'warning'); return; }
    if (!photoUrl) { toast('Handoff photo is required for returns', 'warning'); return; }

    toast('Submitting return dispatch...', 'info');
    const res = await apiPost('/delivery/'+id+'/submit-return', {
        riderOrBusName: riderName, riderOrBusPhone: riderPhone,
        pickupStationName: station, handoffPhotoUrl: photoUrl,
        handoffPhotoTakenAt: new Date().toISOString()
    });
    if (res) { toast('Return dispatched! PIN sent to seller.', 'success'); closeModal(); showTransactionDetail(id); }
}

// ── Return PIN Confirmation ───────────────────────────────────────

async function showConfirmReturnPinForm(id) {
    openModal(460,
        '<h3> Confirm Return Receipt</h3>'+
        '<p style="color:var(--text-muted);margin-bottom:16px">Enter the 6-digit return PIN you received from the buyer. '+
        'Confirm only after inspecting the returned item.</p>'+
        '<div class="form-group"><label>Return PIN (6 digits)</label>'+
        '<input id="retPin" type="text" maxlength="6" pattern="[0-9]{6}" inputmode="numeric" autocomplete="off" '+
        'style="font-size:24px;letter-spacing:8px;text-align:center;font-family:monospace" placeholder="000000">'+
        '<div class="field-error" id="FE_retPin"></div></div>'+
        '<div class="modal-actions">'+
            '<button class="btn btn-outline" onclick="closeModal()">Cancel</button>'+
            '<button class="btn btn-success" onclick="confirmReturnByPin(\''+id+'\')"> Confirm Receipt</button></div>'
    );
}

async function confirmReturnByPin(id) {
    clearFieldErrors();
    const pin = $('retPin')?.value?.trim();
    if (!pin || pin.length !== 6 || !/^[0-9]{6}$/.test(pin)) {
        toast('Please enter a valid 6-digit PIN', 'warning');
        return;
    }
    const res = await apiPost('/delivery/'+id+'/confirm-return', { pin });
    if (res) { toast('Return confirmed! Refund will proceed.', 'success'); closeModal(); showTransactionDetail(id); }
}

// ── Dispute Return Condition ──────────────────────────────────────

async function disputeReturnCondition(id) {
    if (!confirm('Are you sure? This will flag the returned item for review. An admin will investigate.')) return;
    const res = await apiPost('/delivery/'+id+'/dispute-return');
    if (res) { toast('Return condition disputed. Admin will review.', 'warning'); closeModal(); showTransactionDetail(id); }
}

// ── Mock Action Helpers (single-click mock steps) ──────────────────

// Wraps each mock helper so it refuses to run unless the server advertised mock
// capability. Returns a same-named function that no-ops (with a warning) when the
// capability is absent, rather than calling through to a 404 — and, more importantly,
// rather than being one refactor away from reaching a live endpoint.
function guardMockActions(helpers) {
    const guarded = {};
    for (const [name, fn] of Object.entries(helpers)) {
        guarded[name] = async function (...args) {
            if (state.mockEnabled !== true) {
                toast('Mock ' + name + ' is unavailable in this environment', 'warning');
                return null;
            }
            return fn.apply(this, args);
        };
    }
    return guarded;
}

async function mockFundStep(id) {
    toast('Mock: Funding escrow...', 'info');
    const res = await apiPost('/mock/'+id+'/fund');
    if (res) { toast('Mock: Escrow funded!', 'success'); loadTransactions(); }
  return res;
}

async function mockDispatchStep(id) {
    toast('Mock: Dispatching...', 'info');
    const res = await apiPost('/mock/'+id+'/dispatch');
    if (res) { toast('Mock: Item dispatched!', 'success'); loadTransactions(); }
  return res;
}

async function mockConfirmDeliveryStep(id) {
    toast('Mock: Confirming delivery...', 'info');
    const res = await apiPost('/mock/'+id+'/confirm-delivery');
    if (res) { toast('Mock: Delivery confirmed!', 'success'); loadTransactions(); }
  return res;
}

async function mockReleaseStep(id) {
    toast('Mock: Releasing funds...', 'info');
    const res = await apiPost('/mock/'+id+'/release');
    if (res) { toast('Mock: Funds released!', 'success'); loadTransactions(); }
  return res;
}

async function mockDisputeStep(id) {
    toast('Mock: Opening dispute...', 'info');
    const res = await apiPost('/mock/'+id+'/dispute', { reason: 'Mock test dispute' });
    if (res) { toast('Mock: Dispute opened!', 'warning'); loadTransactions(); }
  return res;
}

async function mockResolveStep(id, inFavor) {
    toast('Mock: Resolving dispute...', 'info');
    const res = await apiPost('/mock/'+id+'/resolve-dispute', { inFavorOf: inFavor || 'buyer' });
    if (res) { toast('Mock: Dispute resolved in '+ (inFavor||'buyer')+'\'s favor', 'success'); loadTransactions(); }
  return res;
}

async function mockReturnStep(id) {
    toast('Mock: Submitting return...', 'info');
    const res = await apiPost('/mock/'+id+'/return');
    if (res) { toast('Mock: Return submitted!', 'success'); loadTransactions(); }
  return res;
}

async function mockRefundStep(id) {
    toast('Mock: Processing refund...', 'info');
    const res = await apiPost('/mock/'+id+'/refund');
    if (res) { toast('Mock: Refund processed!', 'success'); loadTransactions(); }
  return res;
}

Object.assign(window, {
    loadTransactions, showTransactionDetail,
    fundTransaction, releaseFunds, cancelTransaction,
    showDisputeForm, submitDispute, openDispute,
    toggleTlDetail, buildTimelineHtml, buildPartyProfileHTML,
    showDispatchForm, toggleDispatchFields, submitDispatch,
    showConfirmDeliveryPinForm, verifyDeliveryCode, confirmDeliveryByPin, confirmDispatch,
    triggerDispatchCall, riderIsHere,
    verifyAndConfirmDispatch, resendDispatchCall,
    completeDispatchAfterIvr, startDispatchStatusWatch, stopDispatchStatusWatch, reissueDelivery,
    verifyAndConfirmDelivery, resendRiderCode,
    pingStillWaiting,
    updateDispatchSubmitState, setDispatchTypeFromSelect,
    showReturnDispatchForm, submitReturnDispatch,
    showConfirmReturnPinForm, confirmReturnByPin,
    disputeReturnCondition,
    // Mock action helpers. Exported through a capability guard rather than bound
    // directly: these eight functions move real money and real escrow state
    // (M-Dispatch skips the dispatch form, M-Confirm skips IVR verification), and they
    // are reachable from the console via window even when the row buttons that call
    // them are correctly hidden. Guarding the single export point means a new helper
    // cannot be added to this list by accident and ship unguarded.
    ...guardMockActions({
        mockFundStep, mockDispatchStep, mockConfirmDeliveryStep, mockReleaseStep,
        mockDisputeStep, mockResolveStep, mockReturnStep, mockRefundStep,
    }),
});
