// PayGuard Admin — Transactions (A12 parity): list with search/status filter,
// detail modal with the delivery record, payout disclosure and state events.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local, money, moneyValue, shortId } from '../lib/format';
import type { DeliveryRecord, TransactionDetail, TransactionListItem } from '../lib/types';
import { STATUS_BADGE } from '../lib/statusTones';
import { Badge, Modal, Spinner, toast } from '../components/ui';

const STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  { value: 'Created', label: 'Created' },
  { value: 'AwaitingFunding', label: 'Awaiting Funding' },
  { value: 'Funded', label: 'Funded' },
  { value: 'InProgress', label: 'In Progress' },
  { value: 'Delivered', label: 'Delivered' },
  { value: 'Disputed', label: 'Disputed' },
  { value: 'UnderReview', label: 'Under Review' },
  { value: 'Released', label: 'Released' },
  { value: 'Refunded', label: 'Refunded' },
  { value: 'Cancelled', label: 'Cancelled' },
  { value: 'PayoutInitiated', label: 'Payout Initiated (in flight)' },
  { value: 'PayoutSettled', label: 'Payout Settled (landed)' },
  { value: 'PayoutFailed', label: 'Payout Failed (follow-up)' },
];

// STATUS_BADGE now comes from the generated table (src/lib/statusTones.ts, from
// config/delivery-status-tones.json). It used to be a local 13-key map that knew nothing
// about the delivery sub-states, so every delivery badge in this view — and there are four
// on the detail panel alone — fell through to badge-gray.

async function copyId(value: string, role: 'Buyer' | 'Seller') {
  const label = `${role} ID`;
  try {
    await navigator.clipboard.writeText(value);
    toast(`${label} copied`, 'success');
  } catch {
    const input = document.createElement('textarea');
    input.value = value;
    input.setAttribute('readonly', '');
    input.style.position = 'fixed';
    input.style.opacity = '0';
    document.body.appendChild(input);
    input.select();
    try {
      document.execCommand('copy');
      toast(`${label} copied`, 'success');
    } catch {
      toast(`Could not copy ${label.toLowerCase()}`, 'error');
    } finally {
      document.body.removeChild(input);
    }
  }
}

function CopyableId({ id, role }: { id?: string; role: 'Buyer' | 'Seller' }) {
  if (!id) return null;
  return (
    <button
      type="button"
      className="cell-copy"
      title={`Copy ${role.toLowerCase()} ID ${id}`}
      aria-label={`Copy ${role.toLowerCase()} ID ${id}`}
      onClick={() => void copyId(id, role)}
    >
      ID: {esc(shortId(id))}{id.length > 8 ? '…' : ''}
    </button>
  );
}

export default function Transactions() {
  const [items, setItems] = useState<TransactionListItem[] | null>(null);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(0);
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const [detailId, setDetailId] = useState<string | null>(null);
  const pageSize = 20;

  const load = useCallback(async () => {
    setItems(null);
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (status) params.set('status', status);
    if (search) params.set('search', search);
    try {
      const res = await api.get<{ items: TransactionListItem[]; totalCount: number }>(`/transactions?${params.toString()}`);
      setItems(res.items || []);
      setTotal(res.totalCount || 0);
    } catch {
      toast('Failed to load transactions', 'error');
      setItems([]);
    }
  }, [page, status, search]);

  useEffect(() => { void load(); }, [load]);

  return (
    <div>
      <div className="section-header"><h2>Transactions</h2></div>
      <div className="filter-bar">
        <input
          style={{ flex: 1, minWidth: 200 }}
          placeholder="Search by reference..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') { setPage(0); void load(); } }}
        />
        <select
          style={{ width: 'auto' }}
          value={status}
          onChange={(e) => { setStatus(e.target.value); setPage(0); }}
        >
          {STATUS_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </select>
      </div>
      {!items ? <Spinner /> : (
        <>
          <div className="table-container">
            <table>
              <thead><tr><th>Reference</th><th>Buyer</th><th>Seller</th><th className="amount-col">₦ Amount</th><th>Status</th><th>Date</th><th>Actions</th></tr></thead>
              <tbody>
                {items.length === 0 ? (
                  <tr><td colSpan={7} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No transactions found</td></tr>
                ) : items.map((t) => (
                  <tr key={t.id}>
                    <td>{esc(t.reference)}</td>
                    <td>
                      <div>{esc(t.buyerName || '')}</div>
                      <CopyableId id={t.buyerId} role="Buyer" />
                    </td>
                    <td>
                      <div>{esc(t.sellerName || '')}</div>
                      <CopyableId id={t.sellerId} role="Seller" />
                    </td>
                    <td className="amount-col"><span className="cell-mono">{moneyValue(t.amount)}</span></td>
                    <td><Badge className={STATUS_BADGE[t.status] || 'badge-gray'}>{esc(t.status)}</Badge></td>
                    <td>{t.createdAt ? new Date(t.createdAt).toLocaleDateString() : '-'}</td>
                    <td><button className="btn btn-sm btn-outline" onClick={() => setDetailId(t.id)}>View</button></td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {total > pageSize && (
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', padding: '12px 0' }}>
              <button className="btn btn-sm btn-outline" disabled={page === 0} onClick={() => setPage((p) => Math.max(0, p - 1))}>Prev</button>
              <span className="text-muted" style={{ fontSize: 12, alignSelf: 'center' }}>Page {page + 1} · {total} total</span>
              <button className="btn btn-sm btn-outline" disabled={(page + 1) * pageSize >= total} onClick={() => setPage((p) => p + 1)}>Next</button>
            </div>
          )}
        </>
      )}
      {detailId && <TxDetailModal id={detailId} onClose={() => setDetailId(null)} />}
    </div>
  );
}

function TxDetailModal({ id, onClose }: { id: string; onClose: () => void }) {
  const [tx, setTx] = useState<TransactionDetail | null>(null);
  const [delivery, setDelivery] = useState<DeliveryRecord | null | undefined>(undefined);

  useEffect(() => {
    void (async () => {
      try {
        const [t, d] = await Promise.all([
          api.get<TransactionDetail>(`/transactions/${id}`),
          api.get<DeliveryRecord>(`/transactions/${id}/delivery`).catch(() => null),
        ]);
        setTx(t);
        setDelivery(d);
      } catch {
        toast('Failed to load transaction', 'error');
      }
    })();
  }, [id]);

  if (!tx) return <Modal title="Transaction" onClose={onClose}><Spinner /></Modal>;

  const display = tx.displayStatus || tx.status;
  const stat = (label: string, value: React.ReactNode) => (
    <div className="stat-card"><div className="stat-label">{label}</div><div style={{ fontSize: 14, fontWeight: 600 }}>{value}</div></div>
  );
  const showPayout = tx.payoutTransferRef || ['PayoutInitiated', 'PayoutSettled', 'PayoutFailed', 'Refunded'].includes(tx.status);

  return (
    <Modal title={`Transaction ${esc(tx.reference)}`} onClose={onClose} width={680}>
      <div className="stats-grid" style={{ marginBottom: 16 }}>
        {stat('Amount', money(tx.amount))}
        {stat('Status', <><Badge className={STATUS_BADGE[display] || 'badge-gray'}>{esc(display)}</Badge>{tx.status !== display && <div className="text-muted" style={{ fontSize: 11 }}>Raw: {esc(tx.status)}</div>}</>)}
        {stat('Buyer', esc(tx.buyerName || tx.buyerEmail || tx.buyerPhone || 'Unknown'))}
        {stat('Seller', esc(tx.sellerName || tx.sellerEmail || tx.sellerPhone || 'Unknown'))}
        {stat('Currency', esc(tx.currency || 'NGN'))}
        {stat('Description', esc(tx.description || '-'))}
        {stat('Created', local(tx.createdAt))}
        {tx.fundedAt && stat('Funded', local(tx.fundedAt))}
        {tx.deliveredAt && stat('Delivered', local(tx.deliveredAt))}
        {tx.releasedAt && stat('Released', local(tx.releasedAt))}
        {tx.deliveryStatus && tx.deliveryStatus !== 'AwaitingDispatch' && stat('Delivery', <><Badge className={STATUS_BADGE[tx.deliveryStatus] || 'badge-gray'}>{esc(tx.deliveryStatus)}</Badge>{tx.riderName && <div className="text-muted" style={{ fontSize: 11 }}>{esc(tx.riderName)}{tx.riderPhone ? ` · ${esc(tx.riderPhone)}` : ''}</div>}</>)}
      </div>

      {showPayout && (
        <div className="outcome-box" style={{ margin: '0 0 16px' }}>
          <div style={{ fontWeight: 700, fontSize: 12.5, marginBottom: 6 }}>
            {tx.status === 'PayoutFailed' ? '⚠' : tx.status === 'PayoutSettled' ? '✓' : '⟳'} Payout / Refund
            <span style={{ marginLeft: 8 }}><Badge className={STATUS_BADGE[tx.status] || 'badge-gray'}>{esc(tx.status)}</Badge></span>
          </div>
          {tx.payoutTransferRef && <div style={{ fontSize: 13, padding: '2px 0' }}><span className="stat-label">Transfer Ref</span> <code>{esc(tx.payoutTransferRef)}</code></div>}
          {tx.status === 'PayoutFailed' && tx.payoutFailedReason && (
            <div style={{ fontSize: 13, padding: '2px 0', color: '#ef4444' }}><span className="stat-label">Failure Reason</span> {esc(tx.payoutFailedReason)}</div>
          )}
          {tx.payoutSettledAt && <div style={{ fontSize: 13, padding: '2px 0' }}><span className="stat-label">Settled</span> {local(tx.payoutSettledAt)}</div>}
          {tx.refundedAt && <div style={{ fontSize: 13, padding: '2px 0' }}><span className="stat-label">Refunded</span> {local(tx.refundedAt)}</div>}
        </div>
      )}

      {delivery && delivery.status && delivery.status !== 'AwaitingDispatch' && (
        <div style={{ marginBottom: 16 }}>
          <div className="ws-section-title">Delivery Record</div>
          <div className="table-container" style={{ maxHeight: 260, overflowY: 'auto' }}>
            <table>
              <tbody>
                <tr><td className="text-muted" style={{ width: 200 }}>Status</td><td><Badge className={STATUS_BADGE[delivery.status] || 'badge-gray'}>{esc(delivery.status)}</Badge></td></tr>
                <tr><td className="text-muted">Dispatch Type</td><td>{esc(delivery.dispatchType || '-')}</td></tr>
                <tr><td className="text-muted">Rider / Bus</td><td>{esc(delivery.riderOrBusName || '-')}{delivery.riderOrBusPhone ? ` (${esc(delivery.riderOrBusPhone)})` : ''}</td></tr>
                {delivery.pickupStationName && <tr><td className="text-muted">Pickup Station</td><td>{esc(delivery.pickupStationName)}{delivery.pickupStationAddress ? ` — ${esc(delivery.pickupStationAddress)}` : ''}</td></tr>}
                {delivery.formalCourierName && <tr><td className="text-muted">Courier</td><td>{esc(delivery.formalCourierName)}{delivery.formalCourierTrackingCode ? ` · ${esc(delivery.formalCourierTrackingCode)}` : ''}</td></tr>}
                {delivery.handoffPhotoUrl && <tr><td className="text-muted">Handoff Photo</td><td><a href={delivery.handoffPhotoUrl} target="_blank" rel="noopener noreferrer">View</a></td></tr>}
                <tr><td className="text-muted">Dispatched</td><td>{local(delivery.dispatchedAt)}</td></tr>
                <tr><td className="text-muted">Confirmed</td><td>{local(delivery.confirmedAt)}</td></tr>
                <tr><td className="text-muted">Still-Waiting Pings</td><td>{delivery.stillWaitingPingCount || 0}{delivery.lastStillWaitingPing ? ` (last: ${local(delivery.lastStillWaitingPing)})` : ''}</td></tr>
                {(delivery.pinAttemptCount ?? 0) > 0 || (delivery.deliveryAttemptCount ?? 0) > 0 ? (
                  <tr><td className="text-muted">Failed Code Attempts</td><td>{delivery.pinAttemptCount || 0} legacy / {delivery.deliveryAttemptCount || 0} IVR</td></tr>
                ) : null}
                {delivery.flaggedForReview && <tr><td className="text-muted">Flagged</td><td style={{ color: '#ef4444' }}>⚠ {esc(delivery.flaggedReviewReason || 'Flagged for manual review')}</td></tr>}
                {delivery.lockedReason && <tr><td className="text-muted">Locked</td><td>{esc(delivery.lockedReason)}</td></tr>}
                <tr><td className="text-muted">Reissues</td><td>{delivery.reissueCount || 0}{delivery.hasReissueAvailable ? ' (reissue available)' : ''}</td></tr>
              </tbody>
            </table>
          </div>
        </div>
      )}

      <div>
        <div className="ws-section-title">State Events</div>
        <div className="table-container">
          <table>
            <thead><tr><th>Time</th><th>Transition</th><th>Reason</th></tr></thead>
            <tbody>
              {tx.events && tx.events.length > 0 ? tx.events.map((e, i) => (
                <tr key={i}><td>{local(e.createdAt)}</td><td>{esc(e.fromStatus || '')} → {esc(e.toStatus || '')}</td><td>{esc(e.reason || '-')}</td></tr>
              )) : <tr><td colSpan={3} className="text-muted">No events</td></tr>}
            </tbody>
          </table>
        </div>
      </div>
      <div className="modal-actions"><button className="btn btn-outline" onClick={onClose}>Close</button></div>
    </Modal>
  );
}