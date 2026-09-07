// PayGuard Admin — Payments (A12 parity): paginated payment records.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, money } from '../lib/format';
import type { PaymentRecord } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

export default function Payments() {
  const [items, setItems] = useState<PaymentRecord[] | null>(null);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(0);
  const pageSize = 20;

  const load = useCallback(async () => {
    setItems(null);
    try {
      const res = await api.get<{ items: PaymentRecord[]; totalCount: number }>(`/payments?page=${page}&pageSize=${pageSize}`);
      setItems(res.items || []);
      setTotal(res.totalCount || 0);
    } catch {
      toast('Failed to load payments', 'error');
      setItems([]);
    }
  }, [page]);

  useEffect(() => { void load(); }, [load]);

  return (
    <div>
      <div className="section-header"><h2>Payments</h2></div>
      {!items ? <Spinner /> : (
        <>
          <div className="table-container">
            <table>
              <thead><tr><th>Reference</th><th>Amount</th><th>Currency</th><th>Status</th><th>Date</th></tr></thead>
              <tbody>
                {items.length === 0 ? (
                  <tr><td colSpan={5} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No payments found</td></tr>
                ) : items.map((p) => (
                  <tr key={p.id}>
                    <td>{esc(p.reference || p.id)}</td>
                    <td>{money(p.amount)}</td>
                    <td>{esc(p.currency || 'NGN')}</td>
                    <td>
                      <Badge className={p.status === 'Success' ? 'badge-green' : p.status === 'Pending' ? 'badge-yellow' : 'badge-red'}>
                        {esc(p.status)}
                      </Badge>
                    </td>
                    <td>{p.createdAt ? new Date(p.createdAt).toLocaleDateString() : '-'}</td>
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
    </div>
  );
}