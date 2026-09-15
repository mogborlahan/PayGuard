// PayGuard Admin — KYC Reviews (A12 parity): pending documents + approve/reject.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local } from '../lib/format';
import type { KycDocument } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

interface KycProps {
  // Navigate to Audit Logs pre-filtered (wired from App.tsx) — KYC reviews log
  // EntityId = document id, so the deep-link search hits the entry directly.
  onOpenAudit?: (search: string) => void;
}

export default function Kyc({ onOpenAudit }: KycProps = {}) {
  const [docs, setDocs] = useState<KycDocument[] | null>(null);

  const load = useCallback(async () => {
    try {
      const list = await api.get<KycDocument[]>('/kyc/pending');
      setDocs(Array.isArray(list) ? list : []);
    } catch {
      toast('Failed to load KYC reviews', 'error');
      setDocs([]);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  async function approve(id: string) {
    if (!window.confirm('Approve this KYC document?')) return;
    try {
      await api.post(`/kyc/${id}/approve`);
      toast('KYC approved', 'success', onOpenAudit
        ? { label: 'View audit log', onClick: () => onOpenAudit(id) }
        : undefined);
      await load();
    } catch {
      toast('Failed to approve KYC', 'error');
    }
  }

  async function reject(id: string) {
    const reason = window.prompt('Rejection reason:');
    if (!reason) return;
    try {
      await api.post(`/kyc/${id}/reject`, { approved: false, rejectionReason: reason, notes: reason });
      toast('KYC rejected', 'success', onOpenAudit
        ? { label: 'View audit log', onClick: () => onOpenAudit(id) }
        : undefined);
      await load();
    } catch {
      toast('Failed to reject KYC', 'error');
    }
  }

  return (
    <div>
      <div className="section-header"><h2>KYC Reviews</h2></div>
      {!docs ? <Spinner /> : docs.length === 0 ? (
        <p className="text-muted">No pending KYC reviews</p>
      ) : (
        <div className="table-container">
          <table>
            <thead><tr><th>User ID</th><th>Document Type</th><th>Status</th><th>Submitted</th><th>Actions</th></tr></thead>
            <tbody>
              {docs.map((d) => (
                <tr key={d.id}>
                  <td><code style={{ fontSize: 11 }}>{esc(d.userId)}</code></td>
                  <td>{esc(d.documentType)}</td>
                  <td><Badge className="badge-yellow">{esc(d.status)}</Badge></td>
                  <td>{d.createdAt ? local(d.createdAt).slice(0, 10) : '-'}</td>
                  <td>
                    <button className="btn btn-sm btn-primary" onClick={() => void approve(d.id)}>Approve</button>
                    <button className="btn btn-sm btn-danger" style={{ marginLeft: 6 }} onClick={() => void reject(d.id)}>Reject</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}