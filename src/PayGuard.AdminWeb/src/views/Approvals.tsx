// PayGuard Admin — Pending Approvals (A12 parity): maker-checker queue.
//
// Tier 2/3 configuration changes live here because the maker is a SuperAdmin and the
// checker must be a *different* SuperAdmin. Approving one applies the value, so the
// response's appliedMessage is surfaced verbatim: it is the only proof the change
// actually took effect (approvals used to be recorded without applying anything).
// Transaction approvals (fund releases, refunds) are reviewed in their own flows, so
// they stay read-only here.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local, money, shortId } from '../lib/format';
import type { ApprovalRequest } from '../lib/types';
import { Spinner, toast } from '../components/ui';

function isConfigChange(requestType: string): boolean {
  return /^ConfigChangeTier[23]$/i.test(requestType);
}

export default function Approvals() {
  const [items, setItems] = useState<ApprovalRequest[] | null>(null);
  const [busyId, setBusyId] = useState<string | null>(null);

  const load = useCallback(async () => {
    try {
      const res = await api.get<{ items: ApprovalRequest[] }>('/approvals');
      setItems(res?.items || []);
    } catch {
      setItems([]);
    }
  }, []);

  useEffect(() => {
    void load();
  }, [load]);

  async function review(request: ApprovalRequest, approve: boolean) {
    const reason = approve
      ? 'approve'
      : window.prompt(`Reason for rejecting the change to '${request.configKey}':`);
    if (!approve && reason === null) return;

    setBusyId(request.id);
    try {
      const res = await api.post<ApprovalRequest>(`/config/approvals/${request.id}/review`, {
        reason: reason || 'Rejected via admin panel',
      });

      if (approve) {
        // Report what was applied (e.g. "…and applied (version 3)") rather than a bare
        // "approved" — an approval that did not apply anything is a bug, not a success.
        toast(res?.appliedMessage || 'Config change approved.', 'success');
      } else {
        toast('Config change rejected.', 'info');
      }
      await load();
    } catch (err) {
      toast(err instanceof Error ? err.message : 'Failed to review the approval request', 'error');
    } finally {
      setBusyId(null);
    }
  }

  return (
    <div>
      <div className="section-header">
        <h2>Pending Approvals</h2>
        <p className="section-subtitle">
          Maker-Checker queue — a second, distinct SuperAdmin must approve before a Tier 2/3
          configuration change takes effect.
        </p>
      </div>
      {!items ? (
        <Spinner />
      ) : items.length === 0 ? (
        <p className="text-muted">
          No pending approval requests. Maker-Checker approvals are created when high-value transactions or config changes require a second admin to authorize.
        </p>
      ) : (
        <div className="table-container">
          <table>
            <thead>
              <tr>
                <th>ID</th>
                <th>Type</th>
                <th>Transaction</th>
                <th>Amount</th>
                <th>Config Change</th>
                <th>Requested By</th>
                <th>Reason</th>
                <th>Date</th>
                <th>Action</th>
              </tr>
            </thead>
            <tbody>
              {items.map((a) => (
                <tr key={a.id}>
                  <td><code style={{ fontSize: 11 }}>{shortId(a.id)}</code></td>
                  <td>{esc(a.requestType)}</td>
                  <td>{a.transactionId ? shortId(a.transactionId) : '-'}</td>
                  <td>{money(a.amount)}</td>
                  <td>
                    {a.configKey ? (
                      <code style={{ fontSize: 11 }}>
                        {esc(a.configKey)} → {esc(a.proposedValue ?? '(none)')}
                      </code>
                    ) : (
                      '-'
                    )}
                  </td>
                  <td>{a.requestedBy ? shortId(a.requestedBy) : '-'}</td>
                  <td>{esc(a.reason || '-')}</td>
                  <td>{a.createdAt ? local(a.createdAt).slice(0, 10) : '-'}</td>
                  <td>
                    {isConfigChange(a.requestType) ? (
                      <div style={{ display: 'flex', gap: 6 }}>
                        <button
                          className="btn btn-sm btn-primary"
                          disabled={busyId === a.id}
                          onClick={() => void review(a, true)}>
                          Approve
                        </button>
                        <button
                          className="btn btn-sm btn-danger"
                          disabled={busyId === a.id}
                          onClick={() => void review(a, false)}>
                          Reject
                        </button>
                      </div>
                    ) : (
                      '-'
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </div>
  );
}
