// PayGuard Admin — Mock Mode (A12 parity): master switch + mock config entries.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc } from '../lib/format';
import type { MockStatus } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

const CONFIG_ENTRIES = [
  { key: 'mock.enabled', label: 'Mock Mode Enabled', type: 'toggle' },
  { key: 'mock.default_buyer_email', label: 'Default Buyer Email', type: 'text' },
  { key: 'mock.default_seller_email', label: 'Default Seller Email', type: 'text' },
  { key: 'mock.default_amount', label: 'Default Amount (NGN)', type: 'number' },
  { key: 'mock.default_description', label: 'Default Description', type: 'text' },
  { key: 'mock.default_rider_name', label: 'Default Rider Name', type: 'text' },
  { key: 'mock.default_rider_phone', label: 'Default Rider Phone', type: 'text' },
  { key: 'mock.step_delay_ms', label: 'Step Delay (ms)', type: 'number' },
  { key: 'mock.auto_refresh', label: 'Auto Refresh Dashboard', type: 'toggle' },
];

export default function MockMode() {
  const [status, setStatus] = useState<MockStatus | null>(null);

  const load = useCallback(async () => {
    try {
      const s = await api.get<MockStatus>('/mock/status');
      setStatus(s);
    } catch {
      toast('Failed to load mock mode status', 'error');
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  async function update(key: string, value: string) {
    try {
      await api.put(`/config/governance/${key}`, { value, reason: 'Mock mode config via admin panel' });
      toast(`${key} updated`, 'success');
      await load();
    } catch {
      toast(`Failed to update ${key}`, 'error');
    }
  }

  if (!status) return <Spinner />;

  const cfgMap: Record<string, string> = {};
  (status.configs || []).forEach((c) => { cfgMap[c.key] = c.value ?? ''; });
  const isMockEnabled = String(cfgMap['mock.enabled'] ?? '') === 'true';

  return (
    <div>
      <div className="section-header">
        <h2>Mock Mode</h2>
        <p className="section-subtitle">
          Simulate complete escrow flows without real payment, IVR, or identity checks.
          <span style={{ marginLeft: 8 }}><Badge className={status.enabled ? 'badge-green' : 'badge-gray'}>{status.enabled ? 'Enabled' : 'Disabled'}</Badge></span>
        </p>
      </div>
      <div className="stats-grid">
        <div
          className="stat-card"
          style={{ padding: 16, gridColumn: '1/-1', border: `2px solid ${isMockEnabled ? 'var(--accent)' : 'var(--border)'}` }}
        >
          <div style={{ display: 'flex', justifyContent: 'space-between', alignItems: 'center' }}>
            <div>
              <div className="stat-label" style={{ fontSize: 15, fontWeight: 600 }}>Mock Mode</div>
              <div className="stat-sub">When enabled, the system uses mock providers for testing</div>
            </div>
            <label className="switch">
              <input
                type="checkbox"
                checked={isMockEnabled}
                onChange={(e) => void update('mock.enabled', e.target.checked ? 'true' : 'false')}
              />
              <span className="slider" />
            </label>
          </div>
        </div>
        {CONFIG_ENTRIES.filter((c) => c.key !== 'mock.enabled').map((c) => {
          const val = cfgMap[c.key];
          const displayVal = val !== undefined && val !== null ? String(val) : '';
          return (
            <div key={c.key} className="stat-card" style={{ padding: 12, opacity: isMockEnabled ? 1 : 0.5 }}>
              <div className="stat-label" style={{ marginBottom: 6 }}>{c.label}</div>
              {c.type === 'toggle' ? (
                <label className="switch">
                  <input type="checkbox" checked={displayVal === 'true'} onChange={(e) => void update(c.key, e.target.checked ? 'true' : 'false')} />
                  <span className="slider" />
                </label>
              ) : (
                <div style={{ display: 'flex', gap: 6 }}>
                  <input
                    type={c.type}
                    defaultValue={esc(displayVal)}
                    onKeyDown={(e) => {
                      if (e.key === 'Enter') void update(c.key, (e.target as HTMLInputElement).value);
                    }}
                    disabled={!isMockEnabled}
                  />
                  <button className="btn btn-sm btn-primary" disabled={!isMockEnabled} onClick={(e) => {
                    const input = (e.currentTarget.parentElement?.querySelector('input'));
                    if (input) void update(c.key, input.value);
                  }}>Save</button>
                </div>
              )}
            </div>
          );
        })}
      </div>
      <p className="text-muted" style={{ marginTop: 14, fontSize: 12 }}>
        Mock transactions so far: {status.mockTransactionCount ?? 0}
      </p>
    </div>
  );
}