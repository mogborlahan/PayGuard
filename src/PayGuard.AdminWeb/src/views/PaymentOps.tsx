// PayGuard Admin — Payment Ops (A11): outbox operations + reconciliation
// anomalies (spec §9/§10).

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local, shortId } from '../lib/format';
import type { PaymentOp, PaymentOpsHealth, ReconciliationAnomaly } from '../lib/types';
import { Badge, ConfirmButton, Modal, Spinner, toast } from '../components/ui';

function opStatusClass(s: string) {
  if (s === 'Confirmed') return 'badge-green';
  if (s === 'Pending' || s === 'Submitted') return 'badge-yellow';
  return 'badge-red';
}

export default function PaymentOps() {
  const [tab, setTab] = useState<'operations' | 'anomalies'>('operations');
  const [health, setHealth] = useState<PaymentOpsHealth | null>(null);
  const [ops, setOps] = useState<PaymentOp[] | null>(null);
  const [anomalies, setAnomalies] = useState<ReconciliationAnomaly[] | null>(null);
  const [detail, setDetail] = useState<PaymentOp | null>(null);
  const [page, setPage] = useState(0);
  const [total, setTotal] = useState(0);
  const pageSize = 20;

  const loadOps = useCallback(async () => {
    try {
      const [h, l] = await Promise.all([
        api.get<PaymentOpsHealth>('/payment-ops/health'),
        api.get<{ items: PaymentOp[]; total: number }>(`/payment-ops/operations?page=${page}&pageSize=${pageSize}`),
      ]);
      setHealth(h);
      setOps(l.items || []);
      setTotal(l.total || 0);
    } catch {
      toast('Failed to load payment operations', 'error');
      setOps([]);
    }
  }, [page]);

  const loadAnomalies = useCallback(async () => {
    try {
      const a = await api.get<ReconciliationAnomaly[]>('/reconciliation/anomalies?openOnly=true');
      setAnomalies(Array.isArray(a) ? a : []);
    } catch {
      toast('Failed to load reconciliation anomalies', 'error');
      setAnomalies([]);
    }
  }, []);

  useEffect(() => { void (tab === 'operations' ? loadOps() : loadAnomalies()); }, [tab, loadOps, loadAnomalies]);

  const byStatus = (health?.byStatus || []).reduce<Record<string, number>>((m, s) => { m[s.status] = s.count; return m; }, {});
  const failed = byStatus['Failed'] || 0;
  const pending = byStatus['Pending'] || 0;
  const submitted = byStatus['Submitted'] || 0;
  const confirmed = byStatus['Confirmed'] || 0;
  const stale = health?.staleSubmittedCount || 0;

  async function retryOp(id: string) {
    const note = window.prompt('Justification for retrying this failed operation (min 10 chars):');
    if (note === null) return;
    if (note.trim().length < 10) { toast('A justification of at least 10 characters is required', 'warning'); return; }
    try {
      await api.post(`/payment-ops/operations/${id}/retry`, {});
      toast('Operation reset to Pending for retry', 'success');
      await loadOps();
    } catch {
      toast('Failed to reset operation', 'error');
    }
  }

  async function resolveAnomaly(id: string) {
    try {
      await api.post(`/reconciliation/anomalies/${id}/resolve`, {});
      toast('Anomaly resolved', 'success');
      await loadAnomalies();
    } catch {
      toast('Failed to resolve anomaly', 'error');
    }
  }

  return (
    <div>
      <div className="section-header">
        <h2>Payment Operations</h2>
        <p className="section-subtitle">Outbox operations against the payment provider — retry failures and review anomalies (spec §9/§10).</p>
      </div>
      <div style={{ display: 'flex', gap: 8, marginBottom: 16 }}>
        <button className={`btn btn-sm ${tab === 'operations' ? 'btn-primary' : 'btn-outline'}`} onClick={() => setTab('operations')}>Operations</button>
        <button className={`btn btn-sm ${tab === 'anomalies' ? 'btn-primary' : 'btn-outline'}`} onClick={() => setTab('anomalies')}>Reconciliation Anomalies</button>
      </div>

      {tab === 'operations' ? (
        !ops ? <Spinner /> : (
          <>
            <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 14 }}>
              <MiniStat label="Pending" value={pending} />
              <MiniStat label="In Flight" value={submitted} />
              <MiniStat label="Confirmed" value={confirmed} />
              <MiniStat label="Failed" value={failed} danger={failed > 0} />
              <MiniStat label="Stale Submitted (30m+)" value={stale} danger={stale > 0} />
            </div>
            <div className="table-container">
              <table>
                <thead><tr><th>ID</th><th>Scope</th><th>Op Type</th><th>Status</th><th>Provider Ref</th><th>Attempts</th><th></th></tr></thead>
                <tbody>
                  {ops.length === 0 ? (
                    <tr><td colSpan={7} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No payment operations</td></tr>
                  ) : ops.map((op) => (
                    <tr key={op.id}>
                      <td style={{ whiteSpace: 'nowrap' }}><code style={{ fontSize: 11 }}>{shortId(op.id)}</code></td>
                      <td>{op.disputeId ? <Badge className="badge-purple">Dispute</Badge> : <Badge className="badge-blue">Deal</Badge>}</td>
                      <td>{esc(op.opType || '—')}</td>
                      <td><Badge className={opStatusClass(op.status)}>{op.status}</Badge></td>
                      <td className="text-muted" style={{ fontSize: 11 }}>{op.providerReference || '—'}</td>
                      <td className={op.attemptCount >= 5 ? 'text-danger' : 'text-muted'} style={{ fontSize: 12 }}>{op.attemptCount}</td>
                      <td>
                        <button className="btn btn-sm btn-outline" onClick={() => setDetail(op)}>Detail</button>
                        {op.status === 'Failed' && (
                          <button className="btn btn-sm btn-warning" style={{ marginLeft: 6 }} onClick={() => void retryOp(op.id)}>Retry</button>
                        )}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            {total > pageSize && (
              <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', padding: '12px 0' }}>
                <button className="btn btn-sm btn-outline" disabled={page === 0} onClick={() => setPage((p) => Math.max(0, p - 1))}>Prev</button>
                <span className="text-muted" style={{ fontSize: 12, alignSelf: 'center' }}>
                  Page {page + 1} · {total} total
                </span>
                <button className="btn btn-sm btn-outline" disabled={(page + 1) * pageSize >= total} onClick={() => setPage((p) => p + 1)}>Next</button>
              </div>
            )}
          </>
        )
      ) : (
        !anomalies ? <Spinner /> : (
          <div className="table-container">
            <table>
              <thead><tr><th>ID</th><th>Type</th><th>Details</th><th>Transaction / Dispute</th><th>Detected</th><th></th></tr></thead>
              <tbody>
                {anomalies.length === 0 ? (
                  <tr><td colSpan={6} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No open reconciliation anomalies — all clear.</td></tr>
                ) : anomalies.map((a) => {
                  let details = '—';
                  try { details = JSON.stringify(JSON.parse(a.details || '{}')); } catch { details = a.details || '—'; }
                  return (
                    <tr key={a.id}>
                      <td style={{ whiteSpace: 'nowrap' }}><code style={{ fontSize: 11 }}>{shortId(a.id)}</code></td>
                      <td><Badge className="badge-red">{esc(a.anomalyType)}</Badge></td>
                      <td style={{ maxWidth: 360, wordBreak: 'break-word' }}><span className="text-muted" style={{ fontSize: 11 }}>{esc(details)}</span></td>
                      <td style={{ whiteSpace: 'nowrap' }}>{shortId(a.transactionId)} {a.disputeId ? `/ ${shortId(a.disputeId)}` : ''}</td>
                      <td style={{ whiteSpace: 'nowrap' }}>{local(a.detectedAt)}</td>
                      <td>
                        <ConfirmButton
                          message="Mark this anomaly as resolved after investigating? This records the resolution and hides it from the open queue."
                          onConfirm={() => void resolveAnomaly(a.id)}
                          className="btn btn-sm btn-primary"
                        >
                          Resolve
                        </ConfirmButton>
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        )
      )}

      {detail && <OpDetailModal op={detail} onClose={() => setDetail(null)} />}
    </div>
  );
}

function MiniStat({ label, value, danger = false }: { label: string; value: number; danger?: boolean }) {
  return (
    <div className="stat-card mini-stat" style={danger ? { background: 'rgba(239,68,68,0.08)', borderColor: 'rgba(239,68,68,0.4)' } : undefined}>
      <div style={{ fontSize: 11, color: danger ? '#ef4444' : 'var(--text-muted)' }}>{label}</div>
      <div style={{ fontSize: 20, fontWeight: 700, color: danger ? '#ef4444' : 'var(--text)' }}>{value}</div>
    </div>
  );
}

function OpDetailModal({ op, onClose }: { op: PaymentOp; onClose: () => void }) {
  let payload = '';
  try { payload = JSON.stringify(JSON.parse(op.payloadJson || '{}'), null, 2); } catch { payload = op.payloadJson || ''; }
  return (
    <Modal title="Payment Operation" onClose={onClose} width={680}>
      <Row label="ID" value={<code style={{ fontSize: 11 }}>{op.id}</code>} />
      <Row label="Type" value={op.opType} />
      <Row label="Status" value={<Badge className={opStatusClass(op.status)}>{op.status}</Badge>} />
      <Row label="Transaction" value={<code style={{ fontSize: 11 }}>{op.transactionId}</code>} />
      {op.disputeId && <Row label="Dispute" value={<code style={{ fontSize: 11 }}>{op.disputeId}</code>} />}
      <Row label="Attempts" value={String(op.attemptCount)} />
      <Row label="Provider Ref" value={op.providerReference || '—'} />
      <Row label="Idempotency Key" value={<code style={{ fontSize: 10 }}>{esc(op.idempotencyKey || '')}</code>} />
      {op.lastError && <Row label="Last Error" value={<span style={{ color: '#ef4444' }}>{esc(op.lastError)}</span>} />}
      {op.submittedAt && <Row label="Submitted" value={local(op.submittedAt)} />}
      {op.confirmedAt && <Row label="Confirmed" value={local(op.confirmedAt)} />}
      {payload && (
        <div style={{ marginTop: 8 }}>
          <div style={{ fontWeight: 600, fontSize: 12 }}>Payload</div>
          <pre style={{ whiteSpace: 'pre-wrap', wordBreak: 'break-word', background: 'var(--bg-alt)', padding: 10, borderRadius: 8, fontSize: 11, maxHeight: 200, overflow: 'auto' }}>
            {esc(payload)}
          </pre>
        </div>
      )}
      <div className="modal-actions"><button className="btn btn-outline" onClick={onClose}>Close</button></div>
    </Modal>
  );
}

function Row({ label, value }: { label: string; value?: React.ReactNode }) {
  if (value === undefined || value === null || value === '') return null;
  return (
    <div style={{ display: 'flex', gap: 14, padding: '5px 0', fontSize: 13 }}>
      <div style={{ flex: '0 0 140px', color: 'var(--text-muted)', fontWeight: 600 }}>{label}</div>
      <div style={{ flex: 1, wordBreak: 'break-word' }}>{value}</div>
    </div>
  );
}