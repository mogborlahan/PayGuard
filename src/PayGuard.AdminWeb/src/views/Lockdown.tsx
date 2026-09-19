// PayGuard Admin — System Lockdown (A12 parity): freeze platform capabilities
// during incidents + emergency override bypass token.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { local } from '../lib/format';
import type { ConfigChangeResponse, LockdownStatus } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

const ASPECTS = [
  { key: 'registration', label: 'User Registration' },
  { key: 'transactions', label: 'New Transactions' },
  { key: 'withdrawals', label: 'Withdrawals' },
];

interface LockdownProps {
  // Navigate to Audit Logs pre-filtered (wired from App.tsx) — toggles log
  // EntityId = "lockdown.{aspect}", so the deep-link search hits the entry.
  onOpenAudit?: (search: string) => void;
}

export default function Lockdown({ onOpenAudit }: LockdownProps = {}) {
  const [status, setStatus] = useState<LockdownStatus | null>(null);
  const [bypassToken, setBypassToken] = useState('');

  const load = useCallback(async () => {
    try {
      const s = await api.get<LockdownStatus>('/lockdown/status');
      setStatus(s);
    } catch {
      toast('Failed to load lockdown status', 'error');
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  async function toggle(aspect: string, enable: boolean) {
    const reason = window.prompt(`Reason for ${enable ? 'enabling' : 'disabling'} lockdown on '${aspect}':`);
    if (reason === null) return;
    try {
      const res = await api.post<{ message?: string }>('/lockdown/toggle', { aspect, enable, reason: reason || 'Toggle via admin panel' });
      toast(
        res?.message || `Lockdown ${enable ? 'activated' : 'deactivated'}`,
        enable ? 'error' : 'success',
        onOpenAudit ? { label: 'View audit log', onClick: () => onOpenAudit(`lockdown.${aspect}`) } : undefined,
      );
      await load();
    } catch {
      toast('Failed to toggle lockdown', 'error');
    }
  }

  // lockdown.bypass_token is Tier 3, so a save does NOT take effect here: it queues a change for
  // a second SuperAdmin. Reporting "saved" would tell an operator the emergency bypass is armed
  // when nothing is live yet, so the response's status is surfaced instead.
  function reportBypassChange(res: ConfigChangeResponse | undefined, applied: string) {
    if (res?.status === 'pending_approval') {
      toast(res.message || 'Change queued — a second SuperAdmin must approve it', 'warning');
    } else {
      toast(applied, 'success');
    }
  }

  async function saveBypass() {
    if (!bypassToken.trim()) { toast('Enter a bypass token', 'error'); return; }
    try {
      const res = await api.put<ConfigChangeResponse>('/config/governance/lockdown.bypass_token', { value: bypassToken.trim(), reason: 'Emergency lockdown bypass token' });
      reportBypassChange(res, 'Bypass token saved');
      setBypassToken('');
    } catch {
      toast('Failed to save bypass token', 'error');
    }
  }

  async function clearBypass() {
    if (!window.confirm('Clear the lockdown bypass token?')) return;
    try {
      const res = await api.put<ConfigChangeResponse>('/config/governance/lockdown.bypass_token', { value: '', reason: 'Emergency lockdown bypass token (cleared)' });
      reportBypassChange(res, 'Bypass token cleared');
    } catch {
      toast('Failed to clear bypass token', 'error');
    }
  }

  if (!status) return <Spinner />;

  return (
    <div>
      <div className="section-header">
        <h2>System Lockdown</h2>
        <p className="section-subtitle">
          Freeze specific platform capabilities during fraud/security incidents.{' '}
          {status.activeAspects > 0
            ? <span style={{ color: '#f59e0b' }}>{status.activeAspects} aspect(s) locked</span>
            : <span style={{ color: '#4ade80' }}>All systems normal</span>}
        </p>
      </div>
      {status.message && <p style={{ marginBottom: 16, fontSize: 13 }}>{status.message}</p>}
      <div className="stats-grid">
        {ASPECTS.map((a) => {
          const aspect = status.aspects ? status.aspects[a.key] : null;
          const isActive = aspect ? aspect.enabled : false;
          return (
            <div key={a.key} className="stat-card" style={{ borderLeft: `4px solid ${isActive ? 'var(--red)' : 'var(--green)'}` }}>
              <div className="stat-label">{a.label}</div>
              <div style={{ margin: '12px 0', display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}>
                <Badge className={isActive ? 'badge-red' : 'badge-green'}>{isActive ? 'ACTIVE' : 'Inactive'}</Badge>
                <label className="switch">
                  <input type="checkbox" checked={isActive} onChange={(e) => void toggle(a.key, e.target.checked)} />
                  <span className="slider" />
                </label>
              </div>
              {aspect?.updatedAt && (
                <p className="text-muted" style={{ fontSize: 11, marginTop: 4 }}>Updated: {local(aspect.updatedAt)}</p>
              )}
            </div>
          );
        })}
      </div>
      <div style={{ marginTop: 16, padding: 16, background: 'var(--bg-card)', borderRadius: 12 }}>
        <h4>Emergency Override</h4>
        <p style={{ fontSize: 13, color: 'var(--text-muted)', marginBottom: 8 }}>
          SuperAdmins can bypass lockdown by sending requests with X-Lockdown-Override header.
        </p>
        <div style={{ display: 'flex', gap: 8, alignItems: 'center' }}>
          <input style={{ flex: 1 }} placeholder="Enter bypass token..." value={bypassToken} onChange={(e) => setBypassToken(e.target.value)} />
          <button className="btn btn-sm btn-outline" onClick={() => void saveBypass()}>Save Token</button>
          <button className="btn btn-sm btn-danger" onClick={() => void clearBypass()}>Clear</button>
        </div>
      </div>
    </div>
  );
}