// PayGuard Admin — disputes list (A5): status filter + open the workspace.

import { useEffect, useState } from 'react';
import { api } from '../lib/api';
import { disputeAge, esc, local, statusBadgeClass } from '../lib/format';
import type { DisputeListItem } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

const FILTERS = [
  { value: 'Open,UnderReview,Escalated', label: 'Active (Open + Review + Escalated)' },
  { value: 'Open', label: 'Open' },
  { value: 'UnderReview', label: 'Under Review' },
  { value: 'Escalated', label: 'Escalated' },
  { value: 'Resolved', label: 'Resolved' },
  { value: 'Dismissed', label: 'Dismissed' },
  { value: 'Finalized', label: 'Finalized' },
  { value: 'All', label: 'All statuses' },
];

export default function Disputes({ onOpen }: { onOpen: (id: string) => void }) {
  const [filter, setFilter] = useState('Open,UnderReview,Escalated');
  const [items, setItems] = useState<DisputeListItem[] | null>(null);

  useEffect(() => {
    setItems(null);
    void (async () => {
      try {
        const statusParam = filter === 'All' ? '' : `?status=${encodeURIComponent(filter)}`;
        const list = await api.get<DisputeListItem[]>(`/disputes${statusParam}`);
        setItems(list || []);
      } catch {
        toast('Failed to load disputes', 'error');
        setItems([]);
      }
    })();
  }, [filter]);

  return (
    <div>
      <div className="section-header">
        <h2>Disputes</h2>
        <p className="section-subtitle">
          Review the escrow, evidence and conversation, then mediate — propose a ruling (moves the escrow), escalate or dismiss.
        </p>
      </div>
      <div className="filter-bar">
        <span className="filter-label">Status</span>
        <select value={filter} onChange={(e) => setFilter(e.target.value)}>
          {FILTERS.map((f) => <option key={f.value} value={f.value}>{f.label}</option>)}
        </select>
        {items && <span className="text-muted" style={{ fontSize: 12 }}>{items.length} dispute{items.length === 1 ? '' : 's'}</span>}
      </div>
      {!items ? <Spinner /> : items.length === 0 ? (
        <p className="text-muted">No disputes match this filter</p>
      ) : (
        <div className="table-container">
          <table>
            <thead>
              <tr><th>Transaction</th><th>Status</th><th>Reason</th><th>Opened By</th><th>Age</th><th>Actions</th></tr>
            </thead>
            <tbody>
              {items.map((d) => {
                const active = ['Open', 'UnderReview', 'Escalated'].includes(d.status);
                const reason = (d.reason || '').replace(/\s+/g, ' ').trim();
                const truncated = reason.length > 90 ? reason.slice(0, 90) + '…' : reason;
                return (
                  <tr key={d.id} style={{ cursor: 'pointer' }} onClick={() => onOpen(d.id)} title="Open mediation workspace">
                    <td style={{ whiteSpace: 'nowrap' }}><code style={{ fontSize: 11 }}>{d.transactionReference}</code></td>
                    <td><Badge className={statusBadgeClass(d.status)}>{d.status}</Badge></td>
                    <td style={{ maxWidth: 320 }} title={esc(reason)}>{esc(truncated) || <em className="text-muted">No reason provided</em>}</td>
                    <td style={{ whiteSpace: 'nowrap' }}>
                      {esc(d.openedByName || d.openedBy?.slice(0, 8))}
                      {d.openedByEmail && <><br /><span className="text-muted" style={{ fontSize: 11 }}>{esc(d.openedByEmail)}</span></>}
                    </td>
                    <td style={{ whiteSpace: 'nowrap' }} title={local(d.createdAt)}>{disputeAge(d.createdAt)}</td>
                    <td style={{ whiteSpace: 'nowrap' }}>
                      <button
                        className={`btn btn-sm ${active ? 'btn-primary' : 'btn-outline'}`}
                        onClick={(e) => { e.stopPropagation(); onOpen(d.id); }}
                      >
                        {active ? 'Mediate' : 'View'}
                      </button>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}