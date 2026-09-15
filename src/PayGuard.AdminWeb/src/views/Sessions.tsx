// PayGuard Admin — User Sessions (A12 parity): active role + device per session,
// revoke logs a device out on its next request.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local } from '../lib/format';
import type { SessionInfo } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

const STATUS_OPTIONS = [
  { value: '', label: 'All statuses' },
  { value: 'Active', label: 'Active' },
  { value: 'Revoked', label: 'Revoked' },
  { value: 'ExpiredIdle', label: 'Expired (idle)' },
  { value: 'ExpiredAbsolute', label: 'Expired (absolute)' },
];

function sessionBadge(status: string) {
  if (status === 'Active') return <Badge className="badge-green">Active</Badge>;
  if (status === 'Revoked') return <Badge className="badge-red">Revoked</Badge>;
  return <Badge className="badge-gray">{esc(status)}</Badge>;
}

export default function Sessions({ onOpenAudit }: { onOpenAudit?: (search: string) => void } = {}) {
  const [items, setItems] = useState<SessionInfo[] | null>(null);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(0);
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const pageSize = 20;

  const load = useCallback(async () => {
    setItems(null);
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (status) params.set('status', status);
    if (search) params.set('search', search);
    try {
      const res = await api.get<{ items: SessionInfo[]; totalCount: number }>(`/sessions?${params.toString()}`);
      setItems(res.items || []);
      setTotal(res.totalCount || 0);
    } catch {
      toast('Failed to load sessions', 'error');
      setItems([]);
    }
  }, [page, status, search]);

  useEffect(() => { void load(); }, [load]);

  async function revoke(s: SessionInfo) {
    if (!window.confirm(`Revoke this session for ${s.email}? The user will be logged out on their next request.`)) return;
    const reason = window.prompt('Reason for revocation (optional):', '') || 'Revoked by admin';
    try {
      await api.post(`/sessions/${s.id}/revoke`, { reason });
      // RevokeUserSession logs EntityId = session id (§5.4 contract) — deep-link hits the entry.
      toast('Session revoked', 'success', onOpenAudit
        ? { label: 'View audit log', onClick: () => onOpenAudit(s.id) }
        : undefined);
      await load();
    } catch {
      toast('Failed to revoke session', 'error');
    }
  }

  return (
    <div>
      <div className="section-header">
        <h2>User Sessions</h2>
        <p className="section-subtitle">
          Active role + device per session. Revoking a session logs that device out on its next request.
        </p>
      </div>
      <div className="filter-bar">
        <input style={{ flex: 1, minWidth: 180 }} placeholder="Search by email, name, device..." value={search} onChange={(e) => setSearch(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') { setPage(0); void load(); } }} />
        <select style={{ width: 'auto' }} value={status} onChange={(e) => { setStatus(e.target.value); setPage(0); }}>
          {STATUS_OPTIONS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </select>
      </div>
      {!items ? <Spinner /> : (
        <>
          <div className="table-container">
            <table>
              <thead><tr><th>User</th><th>Active Role</th><th>Status</th><th>Device</th><th>IP</th><th>Created</th><th>Last Activity</th><th>Expires</th><th>Actions</th></tr></thead>
              <tbody>
                {items.length === 0 ? (
                  <tr><td colSpan={9} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No sessions found</td></tr>
                ) : items.map((s) => (
                  <tr key={s.id}>
                    <td>{esc(s.name)}<br /><span className="text-muted" style={{ fontSize: 12 }}>{esc(s.email || '')}</span></td>
                    <td><Badge className={s.activeRole === 'Seller' ? 'badge-yellow' : 'badge-blue'}>{esc(s.activeRole || 'Buyer')}</Badge></td>
                    <td>
                      {sessionBadge(s.status)}
                      {s.currentJtiLegacy && <Badge className="badge-yellow">legacy jti</Badge>}
                    </td>
                    <td>{esc(s.deviceLabel || '-')}</td>
                    <td>{esc(s.ipAddress || '-')}</td>
                    <td>{local(s.createdAt)}</td>
                    <td>{local(s.lastActivityAt)}</td>
                    <td>{local(s.absoluteExpiresAt)}</td>
                    <td>
                      {s.status === 'Active' ? (
                        <button className="btn btn-sm btn-danger" onClick={() => void revoke(s)}>Revoke</button>
                      ) : <span className="text-muted" style={{ fontSize: 11 }}>{s.revokedBy ? `by ${esc(s.revokedBy)}` : '-'}</span>}
                    </td>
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