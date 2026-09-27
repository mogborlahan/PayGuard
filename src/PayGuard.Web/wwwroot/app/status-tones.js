/**
 * GENERATED FILE -- DO NOT EDIT.
 *
 * Produced by scripts/generate-status-tone-tables.mjs from config/delivery-status-tones.json.
 * Edit the source and re-run:  node scripts/generate-status-tone-tables.mjs
 * A test fails if this file and the source disagree.
 *
 * PayGuard.Web — badge colour per status.
 */

const DELIVERY_STATUS_TONES = {
    'Created': "blue",
    'Pending': "yellow",
    'Rejected': "red",
    'AwaitingFunding': "yellow",
    'Funded': {"buyer":"blue","seller":"green"},
    'InProgress': {"buyer":"blue","seller":"green"},
    'Delivered': "yellow",
    'Disputed': "red",
    'UnderReview': "yellow",
    'Released': "green",
    'Refunded': "blue",
    'Cancelled': "gray",
    'PayoutInitiated': "yellow",
    'PayoutSettled': "green",
    'PayoutFailed': "red",
    'Open': "yellow",
    'Resolved': "green",
    'Dismissed': "gray",
    'Escalated': "red",
    'Finalized': "green",
    'AwaitingDispatch': "yellow",
    'DispatchSubmitted': "blue",
    'DeliveryConfirmed': "green",
    'DeliveryOverdue': "red",
    'DeliveryDisputed': "red",
    'DispatchPinIssued': "yellow",
    'DispatchCallInProgress': "yellow",
    'DispatchConfirmed': "blue",
    'DispatchLocked': "red",
    'InTransit': "blue",
    'DeliveryCallInProgress': "yellow",
    'DeliveryLocked': "red",
    'RiderArrived': "yellow",
    'ReturnRequired': "yellow",
    'ReturnDispatchSubmitted': "blue",
    'ReturnReceiptConfirmed': "green",
    'ReturnOverdue': "red",
    'ReturnEscalated': "red",
    'Dispatched': "blue",
    'Completed': "green",
    'Verified': "green",
    'Active': "green",
    'Used': "green",
    'Expired': "gray",
    'Revoked': "gray",
    'NotSubmitted': "gray",
    'Incomplete': "red",
};

const FALLBACK_TONE = 'gray';

/**
 * Resolves a status to its badge colour, honouring the role-adaptive states.
 *
 * `Funded` and `InProgress` are the pair PAYGARD_DESIGN_SYSTEM_WEB.md calls out: blue to
 * the buyer (their money is committed) and green to the seller (the money is theirs and
 * the item still has to move). An unknown status falls back to grey rather than throwing,
 * because this runs while rendering a list and one unknown value must not blank the page.
 */
function statusToneFor(status, role) {
    const entry = DELIVERY_STATUS_TONES[status];
    if (entry === undefined || entry === null) return FALLBACK_TONE;
    if (typeof entry === 'string') return entry;
    const isSeller = String(role).toLowerCase() === 'seller';
    return isSeller ? entry.seller : entry.buyer;
}

if (typeof module !== 'undefined' && module.exports) {
    module.exports = {DELIVERY_STATUS_TONES, statusToneFor, FALLBACK_TONE};
}
