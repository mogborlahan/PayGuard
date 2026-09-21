// PayGuard Admin — Teams (A12 parity): admin team members, create admin user.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local } from '../lib/format';
import type { AppUser } from '../lib/types';
import UserDetailModal from '../components/UserDetailModal';
import { Badge, Modal, Spinner, toast } from '../components/ui';
import { FALLBACK_ADMIN_ROLES, assignableRoles, loadAssignableRoles } from '../lib/roles';

function roleBadge(roles?: string[]) {
  const known = assignableRoles();
  const role = (roles || []).find((r) => known.includes(r)) || (roles || [])[0] || 'User';
  const cls = role === 'SuperAdmin' ? 'badge-purple' : role === 'Admin' ? 'badge-blue' : role === 'SupportAgent' ? 'badge-yellow' : 'badge-gray';
  return <Badge className={cls}>{role}</Badge>;
}

interface TeamsProps {
  // True when the signed-in admin holds SuperAdmin — gates the Delete action in
  // the shared user detail modal (same policy as App Users).
  isSenior?: boolean;
  // Navigate to Audit Logs pre-filtered (wired from App.tsx) — used by the
  // deletion confirmation toast's "View audit log" deep-link.
  onOpenAudit?: (search: string) => void;
}

export default function Teams({ isSenior = false, onOpenAudit }: TeamsProps = {}) {
  const [items, setItems] = useState<AppUser[] | null>(null);
  const [detailId, setDetailId] = useState<string | null>(null);
  const [showCreate, setShowCreate] = useState(false);
  // Grantable roles come from the server (see lib/roles.ts) so the dropdown cannot offer a role
  // the API will reject.
  const [roles, setRoles] = useState<string[]>(FALLBACK_ADMIN_ROLES);

  const load = useCallback(async () => {
    setItems(null);
    try {
      const res = await api.get<{ items: AppUser[] }>('/users?role=team');
      setItems(res?.items || []);
    } catch {
      toast('Failed to load team members', 'error');
      setItems([]);
    }
  }, []);

  useEffect(() => {
    void load();
    void loadAssignableRoles().then(setRoles);
  }, [load]);

  return (
    <div>
      <div className="section-header">
        <h2>Team Members</h2>
        <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'flex-end', gap: 12 }}>
          <p className="section-subtitle" style={{ margin: 0 }}>Manage admin team members and their roles.</p>
          <button className="btn btn-primary btn-sm" onClick={() => setShowCreate(true)}>+ Create Admin User</button>
        </div>
      </div>
      {!items ? <Spinner /> : (
        <div className="table-container">
          <table>
            <thead><tr><th>Name</th><th>Email</th><th>Role</th><th>Status</th><th>Last Login</th><th>Actions</th></tr></thead>
            <tbody>
              {items.length === 0 ? (
                <tr><td colSpan={6} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No admin team members found</td></tr>
              ) : items.map((m) => (
                <tr key={m.id}>
                  <td>{esc(m.firstName)} {esc(m.lastName)}</td>
                  <td>{esc(m.email)}</td>
                  <td>{roleBadge(m.roles)}</td>
                  <td>{m.isDisabled ? <Badge className="badge-red">Disabled</Badge> : <Badge className="badge-green">Active</Badge>}</td>
                  <td>{m.lastLoginAt ? local(m.lastLoginAt) : 'Never'}</td>
                  <td><button className="btn btn-sm btn-outline" onClick={() => setDetailId(m.id)}>Manage</button></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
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
      {showCreate && <CreateTeamMemberModal roles={roles} onClose={() => setShowCreate(false)} onCreated={load} />}
    </div>
  );
}

function CreateTeamMemberModal({ roles, onClose, onCreated }: { roles: string[]; onClose: () => void; onCreated: () => void }) {
  const [firstName, setFirstName] = useState('');
  const [lastName, setLastName] = useState('');
  const [email, setEmail] = useState('');
  const [phone, setPhone] = useState('');
  const [role, setRole] = useState(roles.includes('Admin') ? 'Admin' : roles[0]);
  const [result, setResult] = useState<{ email: string; temporaryPassword: string; role: string; userId: string } | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    if (!firstName.trim()) { toast('First name is required', 'error'); return; }
    if (!email.trim()) { toast('Email is required', 'error'); return; }
    setBusy(true);
    setResult(null);
    try {
      const res = await api.post<{ email: string; temporaryPassword: string; role: string; userId: string }>('/users/create-admin', {
        firstName: firstName.trim(),
        lastName: lastName.trim() || 'Admin',
        email: email.trim(),
        phoneNumber: phone.trim() || null,
        role,
      });
      setResult(res);
      toast('Admin user created: ' + res.email, 'success');
      onCreated();
    } catch {
      toast('Failed to create admin user', 'error');
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title="Create Admin User" onClose={onClose} width={560}>
      {result ? (
        <div className="outcome-box outcome-ok">
          <strong>Admin user created successfully!</strong>
          <div style={{ background: 'var(--bg)', padding: 12, borderRadius: 8, margin: '8px 0' }}>
            <div><strong>Email:</strong> {esc(result.email)}</div>
            <div style={{ margin: '6px 0' }}>
              <strong>Temporary Password:</strong>{' '}
              <code style={{ fontSize: 14, userSelect: 'all' }}>{esc(result.temporaryPassword)}</code>
            </div>
            <div><strong>Role:</strong> {esc(result.role)}</div>
            <div><strong>User ID:</strong> <code style={{ fontSize: 10 }}>{result.userId}</code></div>
            <em style={{ fontSize: 12, color: '#f59e0b' }}>⚠️ The user will be required to change this password on first sign-in.</em>
          </div>
          <div className="modal-actions"><button className="btn btn-outline" onClick={onClose}>Close</button></div>
        </div>
      ) : (
        <form onSubmit={submit}>
          <div style={{ display: 'flex', gap: 12 }}>
            <div className="form-group" style={{ flex: 1 }}>
              <label>First Name *</label>
              <input value={firstName} onChange={(e) => setFirstName(e.target.value)} />
            </div>
            <div className="form-group" style={{ flex: 1 }}>
              <label>Last Name</label>
              <input value={lastName} onChange={(e) => setLastName(e.target.value)} />
            </div>
          </div>
          <div className="form-group">
            <label>Email *</label>
            <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} />
          </div>
          <div style={{ display: 'flex', gap: 12 }}>
            <div className="form-group" style={{ flex: 1 }}>
              <label>Phone</label>
              <input value={phone} onChange={(e) => setPhone(e.target.value)} />
            </div>
            <div className="form-group" style={{ flex: 1 }}>
              <label>Role</label>
              <select value={role} onChange={(e) => setRole(e.target.value)}>
                {roles.map((r) => <option key={r} value={r}>{r}</option>)}
              </select>
            </div>
          </div>
          <div className="modal-actions">
            <button type="button" className="btn btn-outline" onClick={onClose}>Cancel</button>
            <button type="submit" className="btn btn-primary" disabled={busy}>{busy ? 'Creating…' : 'Create Admin User'}</button>
          </div>
        </form>
      )}
    </Modal>
  );
}