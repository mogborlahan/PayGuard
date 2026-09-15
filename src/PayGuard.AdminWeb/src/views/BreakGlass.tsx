// PayGuard Admin — Break-Glass (A12 parity): time-limited emergency override.

import { useCallback, useEffect, useState, type FormEvent } from 'react';
import { api } from '../lib/api';
import { esc, local } from '../lib/format';
import type { BreakGlassSession } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

const ASPECTS = ['All', 'Registration', 'Transactions', 'Withdrawals', 'KycVendor', 'PaymentVendor', 'IvrVendor', 'LockdownOverride'];

function SessionCard({ s, onRevoked, onOpenAudit }: { s: BreakGlassSession; onRevoked: () => void; onOpenAudit?: (search: string) => void }) {
  const expiresIn = new Date(s.expiresAt || Date.now() + 1).getTime() - Date.now();
  const expiresStr = expiresIn > 0 ? `${Math.ceil(expiresIn / 60000)} min remaining` : 'Expired';
  async function revoke() {
    const reason = window.prompt('Reason for revoking break-glass access:');
    if (!reason) return;
    try {
      await api.post(`/break-glass/${s.id}/revoke`, { reason });
      toast('Break-glass session revoked', 'info', onOpenAudit
        ? { label: 'View audit log', onClick: () => onOpenAudit(s.id) }
        : undefined);
      onRevoked();
    } catch {
      toast('Failed to revoke', 'error');
    }
  }
  return (
    <div className="stat-card" style={{ borderColor: s.isActive ? 'var(--red)' : 'var(--border)', borderWidth: s.isActive ? 2 : 1 }}>
      <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
        <Badge className="badge-red">⚠️ {esc(s.aspect)}</Badge>
        <span>
          {s.status === 'Active' ? <Badge className="badge-green">Active</Badge> : s.status === 'Expired' ? <Badge className="badge-gray">Expired</Badge> : <Badge className="badge-red">Revoked</Badge>}
          {s.isDrill && <Badge className="badge-yellow">DRILL</Badge>}
        </span>
      </div>
      <p style={{ margin: '8px 0', fontSize: 13 }}>{esc(s.reason || '')}</p>
      <div className="stat-sub" style={{ fontSize: 11 }}>
        Started: {local(s.createdAt)}<br />
        Expires: {local(s.expiresAt)} ({expiresStr})
        {s.status === 'Revoked' && <><br />Revoked: {esc(s.revocationReason || '')}</>}
      </div>
      {s.isActive && <button className="btn btn-sm btn-danger" style={{ marginTop: 8 }} onClick={() => void revoke()}>Revoke Access</button>}
    </div>
  );
}

interface BreakGlassProps {
  // Navigate to Audit Logs pre-filtered (wired from App.tsx). Note the server
  // contract (§5.4): ActivateBreakGlass logs EntityId = aspect (a string), while
  // RevokeBreakGlass logs EntityId = session id.
  onOpenAudit?: (search: string) => void;
}

export default function BreakGlass({ onOpenAudit }: BreakGlassProps = {}) {
  const [active, setActive] = useState<BreakGlassSession[] | null>(null);
  const [history, setHistory] = useState<BreakGlassSession[] | null>(null);
  const [aspect, setAspect] = useState('Registration');
  const [duration, setDuration] = useState(60);
  const [reason, setReason] = useState('');
  const [isDrill, setIsDrill] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const [a, h] = await Promise.all([
        api.get<{ items: BreakGlassSession[] }>('/break-glass/active'),
        api.get<{ items: BreakGlassSession[] }>('/break-glass/history?page=0&pageSize=50'),
      ]);
      setActive(a?.items || []);
      setHistory(h?.items || []);
    } catch {
      toast('Failed to load break-glass sessions', 'error');
      setActive([]);
      setHistory([]);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  async function activate(e: FormEvent) {
    e.preventDefault();
    setError(null);
    if (!reason || reason.trim().length < 10) { setError('Please provide a detailed reason (at least 10 characters)'); return; }
    if (Number.isNaN(duration) || duration < 15 || duration > 480) { setError('Duration must be between 15 and 480 minutes'); return; }
    if (!isDrill && !window.confirm(`Are you sure you want to activate break-glass for ${aspect}? This bypasses normal system controls. All SuperAdmins will be notified.`)) return;
    try {
      await api.post('/break-glass/activate', { aspect, reason: reason.trim(), durationMinutes: duration, isDrill });
      // ActivateBreakGlass logs EntityId = aspect (not the session id) — §5.4 contract.
      toast('Break-glass activated for ' + aspect, 'warning', onOpenAudit
        ? { label: 'View audit log', onClick: () => onOpenAudit(aspect) }
        : undefined);
      setReason('');
      await load();
    } catch {
      toast('Failed to activate break-glass', 'error');
    }
  }

  return (
    <div>
      <div className="section-header">
        <h2>⚠️ Break-Glass Access</h2>
        <p className="section-subtitle">
          Emergency override mechanism. When activated, normal system controls (lockdown, adapter checks, maker-checker) are bypassed for the selected aspect. All activations are time-limited and audited.
        </p>
      </div>

      <div className="outcome-box" style={{ borderColor: 'var(--red)', borderWidth: 2, margin: '0 0 20px' }}>
        <h3 style={{ margin: '0 0 12px' }}>Activate Break-Glass</h3>
        <form onSubmit={activate} style={{ display: 'flex', gap: 12, flexWrap: 'wrap', alignItems: 'flex-end' }}>
          <div style={{ flex: 1, minWidth: 150 }}>
            <label style={{ fontSize: 12, color: 'var(--text-muted)' }}>Aspect</label>
            <select value={aspect} onChange={(e) => setAspect(e.target.value)}>
              {ASPECTS.map((a) => <option key={a} value={a}>{a}</option>)}
            </select>
          </div>
          <div style={{ flex: 1, minWidth: 120 }}>
            <label style={{ fontSize: 12, color: 'var(--text-muted)' }}>Duration (min)</label>
            <input type="number" value={duration} min={15} max={480} onChange={(e) => setDuration(parseInt(e.target.value || '0', 10))} />
          </div>
          <div style={{ flex: 2, minWidth: 250 }}>
            <label style={{ fontSize: 12, color: 'var(--text-muted)' }}>Reason</label>
            <input placeholder="Detailed justification required" value={reason} onChange={(e) => setReason(e.target.value)} />
          </div>
          <label style={{ display: 'flex', alignItems: 'center', gap: 6, paddingBottom: 4, fontSize: 12 }}>
            <input type="checkbox" checked={isDrill} onChange={(e) => setIsDrill(e.target.checked)} style={{ width: 'auto' }} /> Drill
          </label>
          <button type="submit" className="btn btn-danger">Activate</button>
        </form>
        {error && <p style={{ color: 'var(--danger)', fontSize: 12, marginTop: 8 }}>{error}</p>}
      </div>

      <div className="section-header"><h3>Active Sessions</h3></div>
      {!active ? <Spinner /> : active.length === 0 ? (
        <p className="text-muted">No active break-glass sessions</p>
      ) : (
        <div className="stats-grid" style={{ marginBottom: 20 }}>{active.map((s) => <SessionCard key={s.id} s={s} onRevoked={load} onOpenAudit={onOpenAudit} />)}</div>
      )}

      <div className="section-header"><h3>History</h3></div>
      {!history ? <Spinner /> : (
        <div className="table-container">
          <table>
            <thead><tr><th>Aspect</th><th>Status</th><th>Reason</th><th>Activated</th><th>Expires</th><th>Revocation</th></tr></thead>
            <tbody>
              {history.length === 0 ? (
                <tr><td colSpan={6} className="text-muted" style={{ textAlign: 'center', padding: 24 }}>No break-glass history</td></tr>
              ) : history.map((s) => (
                <tr key={s.id}>
                  <td><Badge className="badge-red">{esc(s.aspect)}</Badge></td>
                  <td>{esc(s.status)}</td>
                  <td style={{ maxWidth: 220, overflow: 'hidden', textOverflow: 'ellipsis' }}>{esc(s.reason || '')}</td>
                  <td>{local(s.createdAt)}</td>
                  <td>{s.expiresAt ? local(s.expiresAt) : '-'}</td>
                  <td>{s.status === 'Revoked' ? esc(s.revocationReason || 'Manual revocation') : '-'}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}