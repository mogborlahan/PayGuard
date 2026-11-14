/*
   PayGuard Web — Transaction row actions (pure, unit-testable)

   Builds the actions <div> for a transactions-list row. Extracted from
   transactions.js so the refunded/cancelled/active button decision is a pure
   function: no DOM access, no globals — every helper is injected through ctx.

   Row contract:
     - Refunded  → a single disabled "Refunded" tag (no actions, no View).
     - Cancelled → a disabled "View" tag (kept as the disabled affordance).
     - Active    → the full action button group, role-gated with sameUser.

   ctx = { showMock, userId, sameUser } (isBuyer/esc/formatMoney/statusBadge
   are used by the caller, not here).
*/
(function (global) {
    'use strict';

    // Disputes are only available AFTER a successful delivery (Delivered).
    // A funded-but-undispatched transaction (even after payment) offers no
    // dispute — the buyer's recourse there is cancel/refund.
    function canDisputeFromStatus(s) {
        return s === 'Delivered';
    }

    global.buildTransactionActionsCell = function buildTransactionActionsCell(t, ctx) {
        var sameUser = ctx.sameUser;
        var userId = ctx.userId;
        var showMock = !!ctx.showMock;

        // Terminal rows (cancelled/refunded) carry NO action buttons.
        // Refunded transactions are archived: the row shows a single disabled
        // "Refunded" tag and nothing else (the View button is replaced by a
        // disabled Refunded label). Cancelled keeps the disabled View. This also
        // prevents deliveryStatus-gated shortcuts (Rider Arrived / Enter Delivery
        // Code / Package Received) from leaking onto a refunded row whose delivery
        // record is still mid-flight.
        var isRefundedRow = t.displayStatus === 'Refunded' || t.status === 'Refunded' || !!t.refundedAt;
        var isCancelledRow = t.displayStatus === 'Cancelled' || t.status === 'Cancelled';
        var actionsCellHtml;
        if (isRefundedRow || isCancelledRow) {
            var terminalTitle = isRefundedRow
                ? 'This transaction was refunded — no further action'
                : 'This transaction is ' + (t.displayStatus || t.status) + ' — no further action';
            actionsCellHtml = '<div class="btn-group"><button class="btn btn-sm btn-outline" disabled title="' + terminalTitle + '" style="opacity:0.45;cursor:not-allowed">' + (isRefundedRow ? 'Refunded' : 'View') + '</button></div>';
        } else {
            actionsCellHtml = '<div class="btn-group">' +
                '<button class="btn btn-sm btn-primary" onclick="showTransactionDetail(\'' + t.id + '\')">View</button>' +
                // Role gates use sameUser (case-insensitive — JWT GUID casing
                // can differ from the transaction DTO's), mirroring the mobile app.
                (t.status === 'AwaitingFunding' && sameUser(t.buyerId, userId) ?
                '<button class="btn btn-sm btn-primary" onclick="fundTransaction(\'' + t.id + '\')">Fund</button>' : '') +
                // Dispatch button: active when Funded+no delivery, disabled when already dispatched
                (sameUser(t.sellerId, userId) && (t.status === 'Funded' || t.displayStatus === 'Dispatched') ?
                    (t.displayStatus === 'Dispatched' || t.status === 'InProgress' ?
                        '<button class="btn btn-sm btn-success" disabled title="Dispatch already submitted" style="opacity:0.5;cursor:not-allowed">Dispatched</button>' :
                        '<button class="btn btn-sm btn-success" onclick="showDispatchForm(\'' + t.id + '\')">Dispatch</button>') : '') +
                // List-row buyer quick actions, gated on server-computed delivery
                // state (canConfirmDelivery = delivery is in a confirmable window;
                // deliveryStatus InTransit = rider on the way → acknowledge arrival).
                // The detail modal remains the source of truth for full flows.
                (t.deliveryStatus === 'InTransit' && sameUser(t.buyerId, userId) ?
                '<button class="btn btn-sm btn-primary" onclick="riderIsHere(\'' + t.id + '\')">Rider Arrived</button>' : '') +
                (t.deliveryStatus === 'RiderArrived' && sameUser(t.buyerId, userId) ?
                '<button class="btn btn-sm btn-outline" onclick="showConfirmDeliveryPinForm(\'' + t.id + '\')">Enter Delivery Code</button>' : '') +
                (t.deliveryStatus === 'DeliveryConfirmed' && sameUser(t.buyerId, userId) ?
                '<button class="btn btn-sm btn-success" onclick="confirmDeliveryByPin(\'' + t.id + '\')">Package Received</button>' : '') +
                (t.status === 'InProgress' && sameUser(t.sellerId, userId) ?
                '<button class="btn btn-sm btn-primary" title="Initiate the handoff call to the rider — the call announces your 6-digit dispatch code" onclick="triggerDispatchCall(\'' + t.id + '\')">Initiate Handoff Call</button>' : '') +
                (t.status === 'Delivered' && (sameUser(t.sellerId, userId) || sameUser(t.buyerId, userId)) ?
                '<button class="btn btn-sm btn-info" onclick="releaseFunds(\'' + t.id + '\')">Release</button>' : '') +
                ((t.status === 'Created' || t.status === 'AwaitingFunding') && sameUser(t.buyerId, userId) ?
                '<button class="btn btn-sm btn-warning" onclick="cancelTransaction(\'' + t.id + '\')">Cancel</button>' : '') +
                ((t.canDispute !== undefined ? t.canDispute : canDisputeFromStatus(t.status)) ?
                '<button class="btn btn-sm btn-danger" onclick="showDisputeForm(\'' + t.id + '\')">Dispute</button>' : '') +
                // Mock action buttons (hidden by default, toggle with /mock)
                (showMock && t.status === 'AwaitingFunding' && sameUser(t.buyerId, userId) ?
                '<button class="btn btn-sm btn-purple" onclick="mockFundStep(\'' + t.id + '\')">M-Fund</button>' : '') +
                (showMock && sameUser(t.sellerId, userId) && (t.status === 'Funded' || t.displayStatus === 'Dispatched') ?
                    (t.displayStatus === 'Dispatched' || t.status === 'InProgress' ?
                        '<button class="btn btn-sm btn-purple" disabled style="opacity:0.4;cursor:not-allowed">M-Dispatched</button>' :
                        '<button class="btn btn-sm btn-purple" onclick="mockDispatchStep(\'' + t.id + '\')">M-Dispatch</button>') : '') +
                (showMock && (t.status === 'InProgress' || t.displayStatus === 'Dispatched') && sameUser(t.buyerId, userId) ?
                '<button class="btn btn-sm btn-purple" onclick="mockConfirmDeliveryStep(\'' + t.id + '\')">M-Confirm</button>' : '') +
                (showMock && t.status === 'Delivered' && sameUser(t.sellerId, userId) ?
                '<button class="btn btn-sm btn-purple" onclick="mockReleaseStep(\'' + t.id + '\')">M-Release</button>' : '') +
            '</div>';
        }
        return actionsCellHtml;
    };
})(typeof window !== 'undefined' ? window : globalThis);
