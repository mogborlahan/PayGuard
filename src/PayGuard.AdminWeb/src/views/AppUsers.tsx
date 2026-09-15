// PayGuard Admin — App Users (A12 parity): searchable user list with actions.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc } from '../lib/format';
import type { AppUser } from '../lib/types';
import UserDetailModal from '../components/UserDetailModal';
import { Badge, Spinner, toast } from '../components/ui';

interface AppUsersProps {
  // True when the signed-in admin holds SuperAdmin — the only role granted
  // Users.Delete (deletion is destructive; SupportAgent/FraudAnalyst only get
  // Users.Suspend and must not even see the control).
  isSenior?: boolean;
  // Navigate to Audit Logs pre-filtered (wired from App.tsx) — used by the
  // deletion confirmation toast's "View audit log" deep-link.
  onOpenAudit?: (search: string) => void;
}

export default function AppUsers({ isSenior = false, onOpenAudit }: AppUsersProps) {
  const [items, setItems] = useState<AppUser[] | null>(null);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(0);
  const [search, setSearch] = useState('');
  const [detailId, setDetailId] = useState<string | null>(null);
  const pageSize = 20;

  const load = useCallback(async () => {
    setItems(null);
    const params = new URLSearchParams({ role: 'app', page: String(page), pageSize: String(pageSize) });
    if (search) params.set('search', search);
    try {
      const res = await api.get<{ items: AppUser[]; totalCount: number }>(`/users?${params.toString()}`);
      setItems(res.items || []);
      setTotal(res.totalCount || 0);
    } catch {
      toast('Failed to load users', 'error');
      setItems([]);
    }
  }, [page, search]);

  useEffect(() => { void load(); }, [load]);

  async function toggleDisabled(u: AppUser) {
    const auditAction = onOpenAudit
      ? { label: 'View audit log', onClick: () => onOpenAudit(u.id) }
      : undefined;
    try {
      if (u.isDisabled) await api.post(`/users/${u.id}/enable`);
      else await api.post(`/users/${u.id}/disable`, { reason: 'Disabled by admin' });
      toast(u.isDisabled ? 'User enabled' : 'User disabled', 'success', auditAction);
      await load();
    } catch {
      toast('Action failed', 'error');
    }
  }

  return (
    <div>
      <div className="section-header"><h2>App Users</h2></div>
      <div className="filter-bar">
        <input style={{ flex: 1, minWidth: 200 }} placeholder="Search by email, name, phone..." value={search} onChange={(e) => setSearch(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') { setPage(0); void load(); } }} />
      </div>
      {!items ? <Spinner /> : (
        <>
          <div className="table-container">
            <table>
              <thead><tr><th>Name</th><th>Email</th><th>Phone</th><th>KYC</th><th>Trust</th><th>Status</th><th>Actions</th></tr></thead>
              <tbody>
                {items.length === 0 ? (
                  <tr><td colSpan={7} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No users found</td></tr>
                ) : items.map((u) => (
                  <tr key={u.id}>
                    <td>{esc(u.firstName)} {esc(u.lastName)}</td>
                    <td>{esc(u.email)}</td>
                    <td>{esc(u.phoneNumber || '-')}</td>
                    <td><Badge className={u.kycStatus === 'Verified' ? 'badge-green' : u.kycStatus === 'Pending' ? 'badge-yellow' : 'badge-gray'}>{esc(u.kycStatus || '-')}</Badge></td>
                    <td>{u.trustScore ?? '-'}</td>
                    <td>{u.isDisabled ? <Badge className="badge-red">Disabled</Badge> : <Badge className="badge-green">Active</Badge>}</td>
                    <td>
                      <button className="btn btn-sm btn-outline" onClick={() => setDetailId(u.id)}>View</button>
                      <button
                        className={`btn btn-sm ${u.isDisabled ? 'btn-primary' : 'btn-danger'}`}
                        style={{ marginLeft: 6 }}
                        onClick={() => void toggleDisabled(u)}
                      >
                        {u.isDisabled ? 'Enable' : 'Disable'}
                      </button>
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
      {detailId && (
        <UserDetailModal
          id={detailId}
          onClose={() => setDetailId(null)}
          onChanged={load}
          isSenior={isSenior}
          onOpenAudit={onOpenAudit}
        />
      )}
    </div>
  );
}
