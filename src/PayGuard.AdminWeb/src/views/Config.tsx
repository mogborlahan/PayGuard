// PayGuard Admin — Configuration Governance (A12 parity): tiered config browser
// with version history, secret masking, inline edits (T1) and approval-gated
// modal edits for sensitive/critical tiers (T2/T3).

import { useCallback, useEffect, useMemo, useState } from 'react';
import { api } from '../lib/api';
import { esc } from '../lib/format';
import { Icon } from '../lib/icons';
import { CONFIG_CATEGORIES, TIER_COLORS, TIER_LABELS, configDescription, configDisplayName, maskSecretValue } from '../lib/configMeta';
import type { ConfigHistoryEntry, ConfigItem } from '../lib/types';
import { Modal, Spinner, toast } from '../components/ui';

export default function Config() {
  const [configs, setConfigs] = useState<ConfigItem[] | null>(null);
  const [restricted, setRestricted] = useState(false);
  const [category, setCategory] = useState('All');
  const [search, setSearch] = useState('');
  const [revealed, setRevealed] = useState<Record<string, boolean>>({});
  const [editing, setEditing] = useState<ConfigItem | null>(null);
  const [historyKey, setHistoryKey] = useState<ConfigItem | null>(null);
  const [collapsed, setCollapsed] = useState<Record<string, boolean>>({});

  const load = useCallback(async () => {
    try {
      const list = await api.get<ConfigItem[]>('/config/governance');
      setConfigs(list || []);
      setRestricted(false);
    } catch (err) {
      const status = (err as { status?: number })?.status;
      if (status === 403 || status === 401) setRestricted(true);
      else {
        toast('Failed to load configurations', 'error');
        setConfigs([]);
      }
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  const filtered = useMemo(() => {
    if (!configs) return [];
    return configs.filter((c) => {
      if (category !== 'All' && c.category !== category) return false;
      if (search) {
        const q = search.toLowerCase();
        const friendly = configDisplayName(c.key).toLowerCase();
        if (!c.key.toLowerCase().includes(q) && !friendly.includes(q) && !(c.description || '').toLowerCase().includes(q)) return false;
      }
      return true;
    });
  }, [configs, category, search]);

  if (restricted) {
    return (
      <div>
        <div className="section-header"><h2>System Configuration</h2></div>
        <div className="card restricted-state" style={{ textAlign: 'center', padding: 40 }}>
          <div style={{ display: 'flex', justifyContent: 'center' }}><Icon name="lock" size={40} style={{ color: 'var(--accent)', marginBottom: 12 }} /></div>
          <h3 style={{ marginBottom: 8 }}>Access Restricted</h3>
          <p className="text-muted" style={{ marginBottom: 16 }}>
            Your current role does not have the <strong>SystemConfig.View</strong> permission.
            This section requires <strong>SuperAdmin</strong> role.
          </p>
        </div>
      </div>
    );
  }

  if (!configs) return <Spinner />;

  const tierCounts: Record<number, number> = { 1: 0, 2: 0, 3: 0 };
  filtered.forEach((c) => { tierCounts[c.tier] = (tierCounts[c.tier] || 0) + 1; });

  const grouped = CONFIG_CATEGORIES.filter((c) => c !== 'All')
    .map((cat) => ({ cat, items: filtered.filter((c) => (c.category || 'Money') === cat) }))
    .filter((g) => g.items.length > 0);

  async function saveValue(c: ConfigItem, newValue: string, reason?: string) {
    try {
      const res = await api.put<{ status?: string }>(`/config/governance/${encodeURIComponent(c.key)}`, {
        value: newValue,
        reason: reason || 'Updated via admin config UI',
        expectedVersion: c.version,
        tier: c.tier,
        isSecret: c.isSecret,
      });
      if (res?.status === 'pending_approval') toast('Change submitted for approval. Awaiting second SuperAdmin review.', 'info');
      else toast(`${c.key} updated successfully`, 'success');
      await load();
    } catch {
      toast(`Failed to update ${c.key}`, 'error');
    }
  }

  return (
    <div>
      <div className="section-header" style={{ display: 'flex', gap: 8, alignItems: 'center', flexWrap: 'wrap' }}>
        <h2>System Configuration</h2>
        <select className="form-select" value={category} onChange={(e) => setCategory(e.target.value)}>
          {CONFIG_CATEGORIES.map((c) => <option key={c} value={c}>{c}</option>)}
        </select>
        <input
          type="text"
          placeholder="Search keys..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          style={{ padding: '6px 10px', borderRadius: 6, border: '1px solid var(--border)', background: 'var(--bg)', color: 'var(--text)', fontSize: 13, width: 180 }}
        />
      </div>

      <div style={{ display: 'flex', gap: 12, marginBottom: 16, flexWrap: 'wrap', fontSize: 12, color: 'var(--text-muted)' }}>
        <span>{filtered.length} configs</span>
        <span style={{ color: TIER_COLORS[1] }}>● {tierCounts[1]} Standard</span>
        <span style={{ color: TIER_COLORS[2] }}>● {tierCounts[2]} Sensitive</span>
        <span style={{ color: TIER_COLORS[3] }}>● {tierCounts[3]} Critical</span>
      </div>

      {filtered.length === 0 && <div className="restricted-state text-muted">No configurations found</div>}

      {grouped.map(({ cat, items }) => (
        <div key={cat} className="card" style={{ marginBottom: 16 }}>
          <div
            className="card-title"
            style={{ cursor: 'pointer', display: 'flex', alignItems: 'center', justifyContent: 'space-between' }}
            onClick={() => setCollapsed((prev) => ({ ...prev, [cat]: !prev[cat] }))}
          >
            <span>{cat}</span>
            <span style={{ fontSize: 12, color: 'var(--text-muted)' }}>{items.length} items</span>
          </div>
          {!collapsed[cat] && items.map((c) => (
            <ConfigRow
              key={c.id}
              config={c}
              revealed={!!revealed[c.id]}
              onToggleReveal={() => setRevealed((prev) => ({ ...prev, [c.id]: !prev[c.id] }))}
              onEdit={() => setEditing(c)}
              onHistory={() => setHistoryKey(c)}
              onSave={async (v, reason) => { await saveValue(c, v, reason); setEditing(null); }}
            />
          ))}
        </div>
      ))}

      {editing && (
        <ConfigEditModal
          config={editing}
          onClose={() => setEditing(null)}
          onSave={async (value, reason) => { await saveValue(editing, value, reason); setEditing(null); }}
        />
      )}

      {historyKey && (
        <ConfigHistoryModal config={historyKey} onClose={() => setHistoryKey(null)} />
      )}
    </div>
  );
}

function ConfigRow({ config: c, revealed, onToggleReveal, onEdit, onHistory, onSave }: {
  config: ConfigItem;
  revealed: boolean;
  onToggleReveal: () => void;
  onEdit: () => void;
  onHistory: () => void;
  onSave: (value: string, reason: string) => Promise<void>;
}) {
  const [inline, setInline] = useState<string | null>(null);
  const [saving, setSaving] = useState(false);
  const color = TIER_COLORS[c.tier] || TIER_COLORS[1];
  const label = TIER_LABELS[c.tier] || 'Standard';
  const display = c.isSecret && !revealed ? maskSecretValue(c.value) : c.value;
  const canEdit = true; // route is SuperAdmin-gated server-side (403 → restricted panel)

  async function commitInline() {
    if (inline === null || inline === c.value) { setInline(null); return; }
    setSaving(true);
    try { await onSave(inline, 'Updated via admin config UI'); } finally { setSaving(false); }
  }

  return (
    <div style={{ display: 'flex', alignItems: 'center', gap: 12, padding: '10px 16px', borderBottom: '1px solid var(--border)', flexWrap: 'wrap' }}>
      <div style={{ flex: 1, minWidth: 200, maxWidth: 320 }}>
        <div style={{ fontSize: 13, fontWeight: 500 }} title={c.key}>{esc(configDisplayName(c.key))}</div>
        {configDescription(c.key, c.description) && (
          <div style={{ fontSize: 11, color: 'var(--text-muted)', marginTop: 2 }}>{esc(configDescription(c.key, c.description))}</div>
        )}
      </div>
      <div style={{ flex: 1, minWidth: 120, maxWidth: 260 }}>
        {inline !== null ? (
          <div style={{ display: 'flex', gap: 4, flexWrap: 'wrap' }}>
            <input
              type="text"
              autoFocus
              value={inline}
              onChange={(e) => setInline(e.target.value)}
              onKeyDown={(e) => { if (e.key === 'Enter') void commitInline(); if (e.key === 'Escape') setInline(null); }}
              style={{ padding: '4px 8px', borderRadius: 4, border: '1px solid var(--primary)', background: 'var(--bg)', color: 'var(--text)', fontSize: 13 }}
            />
            <button className="btn btn-primary" style={{ fontSize: 11, padding: '2px 8px' }} disabled={saving} onClick={() => void commitInline()}>Save</button>
            <button className="btn btn-outline" style={{ fontSize: 11, padding: '2px 8px' }} onClick={() => setInline(null)}>Cancel</button>
          </div>
        ) : (
          <span style={{ fontSize: 13 }}>{esc(display)}</span>
        )}
        {c.isSecret && (
          <button className="btn-icon-muted" title="Toggle visibility" onClick={onToggleReveal}><Icon name="eye" size={14} /></button>
        )}
      </div>
      <div style={{ display: 'flex', gap: 6, alignItems: 'center', flexWrap: 'wrap' }}>
        <span style={{ fontSize: 10, padding: '2px 8px', borderRadius: 10, background: `${color}22`, color, border: `1px solid ${color}44`, fontWeight: 500 }}>{label}</span>
        <span style={{ fontSize: 10, color: 'var(--text-muted)' }}>v{c.version}</span>
        <span style={{ fontSize: 10, padding: '2px 6px', borderRadius: 4, background: 'var(--bg)', color: 'var(--text-muted)', border: '1px solid var(--border)' }}>{c.valueType}</span>
      </div>
      <div style={{ display: 'flex', gap: 6, alignItems: 'center' }}>
        <button className="btn btn-outline" style={{ fontSize: 11, padding: '3px 8px' }} title="Version History" onClick={onHistory}><Icon name="history" size={13} /></button>
        {canEdit && (
          c.tier === 1
            ? <button className="btn btn-outline" style={{ fontSize: 11, padding: '3px 8px' }} onClick={() => setInline(c.value)}>Edit</button>
            : <button className="btn btn-outline" style={{ fontSize: 11, padding: '3px 8px' }} onClick={onEdit}>Edit</button>
        )}
      </div>
    </div>
  );
}

function ConfigEditModal({ config: c, onClose, onSave }: {
  config: ConfigItem;
  onClose: () => void;
  onSave: (value: string, reason: string) => Promise<void>;
}) {
  const [value, setValue] = useState(c.value);
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  const color = TIER_COLORS[c.tier] || TIER_COLORS[1];
  const label = TIER_LABELS[c.tier] || 'Standard';

  async function submit() {
    if (!value.trim()) { toast('Value is required', 'error'); return; }
    if (!reason.trim()) { toast('Reason is required for Tier 2/3 changes', 'error'); return; }
    setBusy(true);
    try { await onSave(value.trim(), reason.trim()); } finally { setBusy(false); }
  }

  return (
    <Modal title="Edit Configuration" onClose={onClose} width={520}>
      <div style={{ marginBottom: 12 }}>
        <div className="form-label">Setting</div>
        <div style={{ fontSize: 14, fontWeight: 500 }}>{esc(configDisplayName(c.key))}</div>
        <div className="text-dim" style={{ fontSize: 11, marginTop: 2 }}>{esc(configDescription(c.key, c.description))}</div>
      </div>
      <div style={{ display: 'flex', gap: 12, marginBottom: 12 }}>
        <div style={{ flex: 1 }}>
          <div className="form-label">Tier</div>
          <span style={{ fontSize: 10, padding: '2px 8px', borderRadius: 10, background: `${color}22`, color, border: `1px solid ${color}44`, fontWeight: 500 }}>{label}</span>
        </div>
        <div style={{ flex: 1 }}>
          <div className="form-label">Current Version</div>
          <span style={{ fontSize: 12 }}>v{c.version}</span>
        </div>
      </div>
      <div style={{ marginBottom: 12 }}>
        <div className="form-label">Current Value</div>
        <div style={{ fontSize: 13, padding: 8, background: 'var(--bg)', borderRadius: 6, border: '1px solid var(--border)' }}>{esc(c.isSecret ? maskSecretValue(c.value) : c.value)}</div>
      </div>
      <div style={{ marginBottom: 12 }}>
        <label className="form-label">New Value *</label>
        <input type="text" value={value} onChange={(e) => setValue(e.target.value)} style={{ width: '100%', padding: 8, borderRadius: 6, border: '1px solid var(--border)', background: 'var(--bg)', color: 'var(--text)', fontSize: 13, boxSizing: 'border-box' }} />
      </div>
      <div style={{ marginBottom: 16 }}>
        <label className="form-label">Reason for Change *</label>
        <textarea rows={2} value={reason} onChange={(e) => setReason(e.target.value)} placeholder="Explain why this change is needed..." style={{ width: '100%', padding: 8, borderRadius: 6, border: '1px solid var(--border)', background: 'var(--bg)', color: 'var(--text)', fontSize: 13, boxSizing: 'border-box', resize: 'vertical' }} />
      </div>
      <div className="alert alert-warning">
        This is a <strong>{label}</strong> tier configuration. Changes require approval from a second SuperAdmin before taking effect.
      </div>
      <div style={{ display: 'flex', justifyContent: 'flex-end', gap: 8 }}>
        <button className="btn btn-outline" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" onClick={() => void submit()} disabled={busy}>{busy ? 'Submitting…' : 'Submit for Approval'}</button>
      </div>
    </Modal>
  );
}

function ConfigHistoryModal({ config: c, onClose }: { config: ConfigItem; onClose: () => void }) {
  const [history, setHistory] = useState<ConfigHistoryEntry[] | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const h = await api.get<ConfigHistoryEntry[]>(`/config/governance/${encodeURIComponent(c.key)}/history`);
        setHistory(h || []);
      } catch {
        setHistory([]);
      }
    })();
  }, [c.key]);

  return (
    <Modal title={<>{esc(configDisplayName(c.key))} <span className="text-muted" style={{ fontSize: 12, fontWeight: 'normal' }}>History</span></>} onClose={onClose} width={640}>
      {!history ? <Spinner /> : history.length === 0 ? (
        <div className="text-center text-muted" style={{ padding: 16 }}>No history found</div>
      ) : (
        <div className="table-container">
          <table>
            <thead><tr><th>Ver</th><th>Old</th><th>New</th><th>Action</th><th>Status</th><th>Date</th><th>Reason</th></tr></thead>
            <tbody>
              {history.map((h, i) => (
                <tr key={i}>
                  <td style={{ fontSize: 12 }}>v{h.newVersion}</td>
                  <td style={{ fontSize: 12 }}>{esc(h.oldValueMasked || '-')}</td>
                  <td style={{ fontSize: 12 }}>{esc(h.newValueMasked || '-')}</td>
                  <td style={{ fontSize: 12 }}>{esc(h.action || '-')}</td>
                  <td style={{ fontSize: 12 }}>{esc(h.approvalStatus || '-')}</td>
                  <td style={{ fontSize: 12 }}>{h.changedAt ? new Date(h.changedAt).toLocaleString() : '-'}</td>
                  <td style={{ fontSize: 12 }}>{esc(h.reason || '-')}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </Modal>
  );
}
