// PayGuard Admin — Adapter Providers (A12 parity): runtime-switchable external
// service providers per segment (payment, identity/KYC, IVR, email). Mirrors the
// vanilla loadAdapters() surface: health, enable/disable, active provider,
// routing mode and per-provider priority.

import { useCallback, useEffect, useState } from 'react';
import type { AdapterGroup, AdapterStatus } from '../lib/types';
import { Icon } from '../lib/icons';
import { Badge, Spinner, toast } from '../components/ui';

// Display title → URL-safe API segment (mirrors vanilla adapterSegment()).
const GROUPS: { title: string; seg: string; key: keyof AdapterStatus }[] = [
  { title: 'Payment', seg: 'payment', key: 'payment' },
  { title: 'Identity (KYC)', seg: 'identity', key: 'identity' },
  { title: 'IVR (Telephony)', seg: 'ivr', key: 'ivr' },
  { title: 'Email', seg: 'email', key: 'email' },
];

const ROUTING_MODES = ['SingleActive', 'ManualFailover', 'AutomaticFailover', 'UserChoice'];

function token() {
  return sessionStorage.getItem('pg_admin_token') || '';
}

async function adapterFetch(method: string, path: string, body?: unknown): Promise<boolean> {
  const res = await fetch(`/api/v1/adapter${path}`, {
    method,
    headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${token()}` },
    body: body !== undefined ? JSON.stringify(body) : undefined,
  });
  if (!res.ok) {
    let message = `Request failed (${res.status})`;
    try {
      const p = (await res.json()) as { message?: string };
      if (p?.message) message = p.message;
    } catch { /* non-JSON */ }
    throw new Error(message);
  }
  return true;
}

export default function Adapters() {
  const [status, setStatus] = useState<AdapterStatus | null>(null);

  const load = useCallback(async () => {
    try {
      const res = await fetch('/api/v1/adapter/status', { headers: { Authorization: `Bearer ${token()}` } });
      if (!res.ok) throw new Error(String(res.status));
      setStatus((await res.json()) as AdapterStatus);
    } catch {
      toast('Failed to load adapter status', 'error');
      setStatus({});
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const act = useCallback(async (label: string, method: string, path: string, body?: unknown) => {
    try {
      await adapterFetch(method, path, body);
      toast(label, 'success');
      await load();
    } catch (err) {
      toast(`Failed: ${(err as Error).message}`, 'error');
    }
  }, [load]);

  if (!status) return <Spinner />;

  return (
    <div>
      <div className="section-header">
        <h2>Adapter Providers</h2>
        <p className="section-subtitle">Manage runtime-switchable external service providers. Changes take effect within 30 seconds.</p>
      </div>
      {GROUPS.map(({ title, seg, key }) => (
        <ProviderGroup
          key={seg}
          title={title}
          group={status[key]}
          onToggle={(name, enable) => void act(
            `Provider ${name} ${enable ? 'enabled' : 'disabled'}`,
            'PUT', `/${seg}/${encodeURIComponent(name)}/toggle`, { enabled: enable })}
          onSetActive={(name) => void act(
            `Active ${seg} provider set to ${name}`,
            'PUT', `/${seg}/active-provider`, { providerName: name })}
          onSetRouting={(mode) => void act(
            `${seg} routing mode set to ${mode}`,
            'PUT', `/${seg}/routing-mode`, { mode })}
          onSetPriority={(name, priority) => void act(
            `Priority for ${name} set to ${priority}`,
            'PUT', `/${seg}/${encodeURIComponent(name)}/priority`, { priority })}
        />
      ))}
    </div>
  );
}

function ProviderGroup({ title, group, onToggle, onSetActive, onSetRouting, onSetPriority }: {
  title: string;
  group?: AdapterGroup;
  onToggle: (name: string, enable: boolean) => void;
  onSetActive: (name: string) => void;
  onSetRouting: (mode: string) => void;
  onSetPriority: (name: string, priority: number) => void;
}) {
  const [pendingActive, setPendingActive] = useState<string | null>(null);
  const [pendingRouting, setPendingRouting] = useState<string | null>(null);
  const [priorityEdit, setPriorityEdit] = useState<string | null>(null);
  const [priorityVal, setPriorityVal] = useState('');

  if (!group || !group.providers || group.providers.length === 0) {
    return (
      <div>
        <div className="section-header" style={{ marginTop: 20 }}><h3>{title}</h3></div>
        <p className="text-muted">No providers configured</p>
      </div>
    );
  }

  return (
    <div className="card" style={{ marginBottom: 20, padding: 20 }}>
      <div className="section-header"><h3>{title}</h3></div>
      <div style={{ display: 'flex', gap: 16, flexWrap: 'wrap', marginBottom: 16 }}>
        <div style={{ flex: 1, minWidth: 200 }}>
          <label className="form-label-compact">Active Provider</label>
          <div style={{ display: 'flex', gap: 8 }}>
            <select
              className="form-select"
              style={{ flex: 1 }}
              value={pendingActive ?? group.activeProvider ?? ''}
              onChange={(e) => setPendingActive(e.target.value)}
            >
              {group.providers.map((p) => (
                <option key={p.name} value={p.name}>{p.name}</option>
              ))}
            </select>
            <button className="btn btn-sm btn-primary" onClick={() => pendingActive && onSetActive(pendingActive)}>Apply</button>
          </div>
        </div>
        <div style={{ flex: 1, minWidth: 200 }}>
          <label className="form-label-compact">Routing Mode</label>
          <div style={{ display: 'flex', gap: 8 }}>
            <select
              className="form-select"
              style={{ flex: 1 }}
              value={pendingRouting ?? group.routingMode ?? ''}
              onChange={(e) => setPendingRouting(e.target.value)}
            >
              {ROUTING_MODES.map((m) => <option key={m} value={m}>{m}</option>)}
            </select>
            <button className="btn btn-sm btn-primary" onClick={() => pendingRouting && onSetRouting(pendingRouting)}>Apply</button>
          </div>
        </div>
      </div>
      <div className="table-container">
        <table>
          <thead><tr><th>Provider</th><th>Enabled</th><th>Priority</th><th>Health</th><th>Actions</th></tr></thead>
          <tbody>
            {group.providers.map((p) => (
              <tr key={p.name}>
                <td><Badge className={p.healthy ? 'badge-green' : 'badge-red'}>{p.name}</Badge></td>
                <td><Badge className={p.enabled ? 'badge-green' : 'badge-gray'}>{p.enabled ? 'Yes' : 'No'}</Badge></td>
                <td>
                  {priorityEdit === p.name ? (
                    <span style={{ display: 'inline-flex', gap: 4 }}>
                      <input
                        type="number"
                        autoFocus
                        value={priorityVal}
                        min={0}
                        max={999}
                        onChange={(e) => setPriorityVal(e.target.value)}
                        onKeyDown={(e) => {
                          if (e.key === 'Enter') {
                            const v = parseInt(priorityVal, 10);
                            if (!Number.isNaN(v) && v >= 0 && v <= 999) onSetPriority(p.name, v);
                            else toast('Priority must be a number between 0 and 999', 'error');
                            setPriorityEdit(null);
                          }
                          if (e.key === 'Escape') setPriorityEdit(null);
                        }}
                        style={{ width: 64, padding: '2px 6px', borderRadius: 4, border: '1px solid var(--border)', background: 'var(--bg)', color: 'var(--text)', fontSize: 13 }}
                      />
                      <button className="btn btn-xs btn-outline" onClick={() => {
                        const v = parseInt(priorityVal, 10);
                        if (!Number.isNaN(v) && v >= 0 && v <= 999) onSetPriority(p.name, v);
                        else toast('Priority must be a number between 0 and 999', 'error');
                        setPriorityEdit(null);
                      }}>OK</button>
                    </span>
                  ) : (
                    <span style={{ display: 'inline-flex', alignItems: 'center', gap: 4 }}>
                      {p.priority}
                      <button
                        className="btn-icon-muted"
                        title="Edit priority"
                        aria-label="Edit priority"
                        onClick={() => { setPriorityEdit(p.name); setPriorityVal(String(p.priority)); }}
                      >
                        <Icon name="edit" size={13} />
                      </button>
                    </span>
                  )}
                </td>
                <td><Badge className={p.healthy ? 'badge-green' : 'badge-red'}>{p.healthy ? 'Healthy' : 'Unhealthy'}</Badge></td>
                <td>
                  <button
                    className={`btn btn-sm ${p.enabled ? 'btn-danger' : 'btn-primary'}`}
                    onClick={() => { if (window.confirm(`${p.enabled ? 'Disable' : 'Enable'} ${p.name}?`)) onToggle(p.name, !p.enabled); }}
                  >
                    {p.enabled ? 'Disable' : 'Enable'}
                  </button>
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </div>
  );
}
