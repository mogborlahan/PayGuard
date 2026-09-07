// Shared user detail modal (App Users + Teams). Actions mirror the vanilla SPA:
// enable/disable, KYC status, trust score, add role, revoke tokens, clear device.

import { useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local, shortId } from '../lib/format';
import type { AppUser } from '../lib/types';
import { Badge, Modal, Spinner, toast } from './ui';

export default function UserDetailModal({ id, onClose, onChanged }: { id: string; onClose: () => void; onChanged: () => void }) {
  const [u, setU] = useState<AppUser | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const user = await api.get<AppUser>(`/users/${id}`);
        setU(user);
      } catch {
        toast('Failed to load user', 'error');
      }
    })();
  }, [id]);

  async function act(fn: () => Promise<unknown>, msg: string) {
    try {
      await fn();
      toast(msg, 'success');
      const user = await api.get<AppUser>(`/users/${id}`);
      setU(user);
      onChanged();
    } catch {
      toast('Action failed', 'error');
    }
  }

  if (!u) return <Modal title="User" onClose={onClose}><Spinner /></Modal>;

  const stat = (label: string, value: React.ReactNode) => (
    <div className="stat-card"><div className="stat-label">{label}</div><div style={{ fontSize: 13, wordBreak: 'break-all' }}>{value}</div></div>
  );

  return (
    <Modal
      title={<>
        {esc(u.firstName)} {esc(u.lastName)}{' '}
        <Badge className={u.isDisabled ? 'badge-red' : 'badge-green'}>{u.isDisabled ? 'Disabled' : 'Active'}</Badge>
        <span style={{ marginLeft: 4 }}><Badge className="badge-blue">{(u.roles || []).join(', ') || 'User'}</Badge></span>
      </>}
      onClose={onClose}
      width={700}
    >
      <div className="stats-grid" style={{ marginBottom: 16 }}>
        {stat('Email', esc(u.email))}
        {stat('Phone', esc(u.phoneNumber || '-'))}
        {stat('Trust Score', u.trustScore ?? 'N/A')}
        {stat('KYC', esc(u.kycStatus || '-'))}
        {stat('Joined', u.createdAt ? local(u.createdAt).slice(0, 10) : '-')}
        {stat('Last Login', u.lastLoginAt ? local(u.lastLoginAt) : 'Never')}
        {stat('User ID', <code style={{ fontSize: 10 }}>{u.id}</code>)}
      </div>
      <div style={{ borderTop: '1px solid var(--border)', paddingTop: 14, marginBottom: 8 }}>
        <h4 style={{ margin: '0 0 10px', fontSize: 14 }}>Account Actions</h4>
        <div style={{ display: 'flex', gap: 6, flexWrap: 'wrap' }}>
          {u.isDisabled ? (
            <button className="btn btn-sm btn-primary" onClick={() => void act(() => api.post(`/users/${u.id}/enable`), 'User enabled')}>Enable User</button>
          ) : (
            <button className="btn btn-sm btn-danger" onClick={() => void act(() => api.post(`/users/${u.id}/disable`, { reason: 'Disabled by admin' }), 'User disabled')}>Disable User</button>
          )}
          <button className="btn btn-sm btn-outline" onClick={() => {
            const statuses = ['Unverified', 'Pending', 'Verified', 'Rejected'];
            const v = window.prompt(`Enter new KYC status (${statuses.join(', ')}):`, 'Verified');
            if (v && statuses.includes(v)) void act(() => api.put(`/users/${u.id}/kyc-status`, { kycStatus: v }), 'KYC status updated');
          }}>KYC Status</button>
          <button className="btn btn-sm btn-outline" onClick={() => {
            const v = window.prompt('Enter new trust score (0-100):', '50');
            const n = v ? parseInt(v, 10) : NaN;
            if (!Number.isNaN(n) && n >= 0 && n <= 100) void act(() => api.put(`/users/${u.id}/trust-score`, { trustScore: n }), 'Trust score updated');
          }}>Trust Score</button>
          <button className="btn btn-sm btn-outline" onClick={() => {
            const v = window.prompt('Enter role to add (SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, User):', '');
            if (v) void act(() => api.post(`/users/${u.id}/roles`, { role: v }), 'Role added');
          }}>Add Role</button>
          <button className="btn btn-sm btn-danger" onClick={() => {
            if (window.confirm('Revoke ALL tokens for this user? They will be logged out everywhere.'))
              void act(() => api.post(`/users/${u.id}/revoke-tokens`), 'All tokens revoked');
          }}>Revoke Tokens</button>
          <button className="btn btn-sm btn-danger" onClick={() => {
            if (window.confirm('Clear all registered devices for this user?'))
              void act(() => api.post(`/users/${u.id}/clear-device`), 'Device(s) cleared');
          }}>Clear Device</button>
        </div>
        <p className="text-muted" style={{ fontSize: 11, marginTop: 8 }}>ID: {shortId(u.id)}</p>
      </div>
      <div className="modal-actions"><button className="btn btn-outline" onClick={onClose}>Close</button></div>
    </Modal>
  );
}