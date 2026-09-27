/**
 * GENERATED FILE -- DO NOT EDIT.
 *
 * Produced by scripts/generate-status-tone-tables.mjs from config/delivery-status-tones.json.
 * Edit the source and re-run:  node scripts/generate-status-tone-tables.mjs
 * A test fails if this file and the source disagree.
 *
 * PayGuard.AdminApi — badge colour per status.
 */

const ADMIN_STATUS_TONES = {
    'Created': 'blue',
    'Pending': 'yellow',
    'Rejected': 'red',
    'AwaitingFunding': 'yellow',
    'Funded': 'blue',
    'InProgress': 'blue',
    'Delivered': 'yellow',
    'Disputed': 'red',
    'UnderReview': 'yellow',
    'Released': 'green',
    'Refunded': 'blue',
    'Cancelled': 'gray',
    'PayoutInitiated': 'yellow',
    'PayoutSettled': 'green',
    'PayoutFailed': 'red',
    'Open': 'yellow',
    'Resolved': 'green',
    'Dismissed': 'gray',
    'Escalated': 'red',
    'Finalized': 'green',
    'AwaitingDispatch': 'yellow',
    'DispatchSubmitted': 'blue',
    'DeliveryConfirmed': 'green',
    'DeliveryOverdue': 'red',
    'DeliveryDisputed': 'red',
    'DispatchPinIssued': 'yellow',
    'DispatchCallInProgress': 'yellow',
    'DispatchConfirmed': 'blue',
    'DispatchLocked': 'red',
    'InTransit': 'blue',
    'DeliveryCallInProgress': 'yellow',
    'DeliveryLocked': 'red',
    'RiderArrived': 'yellow',
    'ReturnRequired': 'yellow',
    'ReturnDispatchSubmitted': 'blue',
    'ReturnReceiptConfirmed': 'green',
    'ReturnOverdue': 'red',
    'ReturnEscalated': 'red',
    'Dispatched': 'blue',
    'Completed': 'green',
    'Verified': 'green',
    'Active': 'green',
    'Used': 'green',
    'Expired': 'gray',
    'Revoked': 'gray',
    'NotSubmitted': 'gray',
    'Incomplete': 'red',
};

/**
 * Named adminStatusTone, not adminStatusColor: admin.js already exports a function called
 * adminStatusColor, and two same-named function declarations in two classic scripts would
 * silently overwrite each other on window. admin.js delegates to this one.
 */
function adminStatusTone(status) {
    return ADMIN_STATUS_TONES[status] || 'gray';
}

if (typeof module !== 'undefined' && module.exports) {
    module.exports = {ADMIN_STATUS_TONES, adminStatusTone};
}
