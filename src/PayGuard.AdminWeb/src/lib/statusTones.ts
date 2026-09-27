/**
 * GENERATED FILE -- DO NOT EDIT.
 *
 * Produced by scripts/generate-status-tone-tables.mjs from config/delivery-status-tones.json.
 * Edit the source and re-run:  node scripts/generate-status-tone-tables.mjs
 * A test fails if this file and the source disagree.
 *
 * PayGuard.AdminWeb — badge class per status.
 */

/** Maps a transaction or delivery status to its badge class. */
export const STATUS_BADGE: Record<string, string> = {
  'Created': 'badge-blue',
  'Pending': 'badge-yellow',
  'Rejected': 'badge-red',
  'AwaitingFunding': 'badge-yellow',
  'Funded': 'badge-blue',
  'InProgress': 'badge-blue',
  'Delivered': 'badge-yellow',
  'Disputed': 'badge-red',
  'UnderReview': 'badge-yellow',
  'Released': 'badge-green',
  'Refunded': 'badge-blue',
  'Cancelled': 'badge-gray',
  'PayoutInitiated': 'badge-yellow',
  'PayoutSettled': 'badge-green',
  'PayoutFailed': 'badge-red',
  'Open': 'badge-yellow',
  'Resolved': 'badge-green',
  'Dismissed': 'badge-gray',
  'Escalated': 'badge-red',
  'Finalized': 'badge-green',
  'AwaitingDispatch': 'badge-yellow',
  'DispatchSubmitted': 'badge-blue',
  'DeliveryConfirmed': 'badge-green',
  'DeliveryOverdue': 'badge-red',
  'DeliveryDisputed': 'badge-red',
  'DispatchPinIssued': 'badge-yellow',
  'DispatchCallInProgress': 'badge-yellow',
  'DispatchConfirmed': 'badge-blue',
  'DispatchLocked': 'badge-red',
  'InTransit': 'badge-blue',
  'DeliveryCallInProgress': 'badge-yellow',
  'DeliveryLocked': 'badge-red',
  'RiderArrived': 'badge-yellow',
  'ReturnRequired': 'badge-yellow',
  'ReturnDispatchSubmitted': 'badge-blue',
  'ReturnReceiptConfirmed': 'badge-green',
  'ReturnOverdue': 'badge-red',
  'ReturnEscalated': 'badge-red',
  'Dispatched': 'badge-blue',
  'Completed': 'badge-green',
  'Verified': 'badge-green',
  'Active': 'badge-green',
  'Used': 'badge-green',
  'Expired': 'badge-gray',
  'Revoked': 'badge-gray',
  'NotSubmitted': 'badge-gray',
  'Incomplete': 'badge-red',
};

/** Unknown statuses render neutral rather than unstyled. */
export function statusBadgeClass(status: string | null | undefined): string {
  return (status && STATUS_BADGE[status]) || 'badge-gray';
}
