// PayGuard Admin — Pending Approvals (A12 parity): maker-checker queue.

import { useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local, money, shortId } from '../lib/format';
import type { ApprovalRequest } from '../lib/types';
import { Spinner } from '../components/ui';

export default function Approvals() {
  const [items, setItems] = useState<ApprovalRequest[] | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const res = await api.get<{ items: ApprovalRequest[] }>('/approvals');
        setItems((res?.items) || []);
      } catch {
        setItems([]);
      }
    })();
  }, []);

  return (
    <div>
      <div className="section-header"><h2>Pending Approvals</h2></div>
      {!items ? <Spinner /> : items.length === 0 ? (
        <p className="text-muted">
          No pending approval requests. Maker-Checker approvals are created when high-value transactions or config changes require a second admin to authorize.
        </p>
      ) : (
        <div className="table-container">
          <table>
            <thead><tr><th>ID</th><th>Type</th><th>Transaction</th><th>Amount</th><th>Requested By</th><th>Reason</th><th>Date</th></tr></thead>
            <tbody>
              {items.map((a) => (
                <tr key={a.id}>
                  <td><code style={{ fontSize: 11 }}>{shortId(a.id)}</code></td>
                  <td>{esc(a.requestType)}</td>
                  <td>{a.transactionId ? shortId(a.transactionId) : '-'}</td>
                  <td>{money(a.amount)}</td>
                  <td>{a.requestedBy ? shortId(a.requestedBy) : '-'}</td>
                  <td>{esc(a.reason || '-')}</td>
                  <td>{a.createdAt ? local(a.createdAt).slice(0, 10) : '-'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}