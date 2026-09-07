// PayGuard Admin — Escrow Rules (A12 parity): state-transition override toggles.

import { useCallback, useEffect, useState } from 'react';
import { esc } from '../lib/format';
import type { EscrowRule } from '../lib/types';
import { Badge, Spinner, toast } from '../components/ui';

const STATUS_MAP: Record<number, string> = {
  0: 'Created', 1: 'AwaitingFunding', 2: 'Funded', 3: 'InProgress',
  4: 'Delivered', 5: 'Disputed', 6: 'UnderReview', 7: 'Released',
  8: 'Refunded', 9: 'Cancelled', 10: 'PayoutInitiated',
  11: 'PayoutSettled', 12: 'PayoutFailed',
};

const API = '/api/v1/RulesAdmin';

export default function Rules() {
  const [rules, setRules] = useState<EscrowRule[] | null>(null);

  const load = useCallback(async () => {
    try {
      const res = await fetch(API, { headers: { Authorization: `Bearer ${sessionStorage.getItem('pg_admin_token') || ''}` } });
      if (!res.ok) throw new Error(String(res.status));
      const list = (await res.json()) as EscrowRule[];
      setRules(Array.isArray(list) ? list : []);
    } catch {
      toast('Failed to load escrow rules', 'error');
      setRules([]);
    }
  }, []);

  useEffect(() => { void load(); }, [load]);

  async function toggle(id: string, enabled: boolean) {
    try {
      const res = await fetch(`${API}/${id}/toggle`, {
        method: 'PUT',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${sessionStorage.getItem('pg_admin_token') || ''}` },
        body: JSON.stringify({ enabled }),
      });
      if (!res.ok) throw new Error(String(res.status));
      toast(`Rule ${enabled ? 'enabled' : 'disabled'}`, 'success');
    } catch {
      toast('Failed to toggle rule', 'error');
    }
    await load();
  }

  return (
    <div>
      <div className="section-header">
        <h2>Escrow State Transition Rules</h2>
        <p className="section-subtitle">
          Override rules allow specific state transitions that the F# engine would otherwise reject.
          Toggle a rule on to bypass the hardcoded flow for that specific path.
        </p>
      </div>
      {!rules ? <Spinner /> : rules.length === 0 ? (
        <p className="text-muted">No configurable rules defined. The F# engine default transitions apply.</p>
      ) : (
        <div className="table-container">
          <table>
            <thead><tr><th>Rule</th><th>From State</th><th>Transition</th><th>To State</th><th>Enabled</th><th>Type</th><th>Notes</th></tr></thead>
            <tbody>
              {rules.map((r) => (
                <tr key={r.id}>
                  <td>{esc(r.label)}</td>
                  <td><Badge className="badge-blue">{STATUS_MAP[r.fromStatusCode] || r.fromStatusCode}</Badge></td>
                  <td><code>{esc(r.transitionName)}</code></td>
                  <td><Badge className="badge-blue">{STATUS_MAP[r.toStatusCode] || r.toStatusCode}</Badge></td>
                  <td>
                    <label className="switch">
                      <input type="checkbox" checked={r.isEnabled} onChange={(e) => void toggle(r.id, e.target.checked)} />
                      <span className="slider" />
                    </label>
                  </td>
                  <td>{r.isOverride ? <Badge className="badge-yellow">Override</Badge> : <Badge className="badge-gray">Default</Badge>}</td>
                  <td>{esc(r.notes || '-')}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}