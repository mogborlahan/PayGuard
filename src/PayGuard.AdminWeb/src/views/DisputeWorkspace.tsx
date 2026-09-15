// PayGuard Admin — dispute mediation workspace (A6–A10).
// Mirrors the vanilla workspace: transaction context, parties, deadlines, risk
// flags, pending-ruling dual control, evidence (open + verify hash), the
// conversation thread with SignalR live chat (A10), and the rule / escalate /
// dismiss / assign / audit / settle-bond flows.

import { useCallback, useEffect, useRef, useState, type FormEvent } from 'react';
import { api } from '../lib/api';
import {
  esc, FAULT_LABELS, local, money,
  RESOLUTION_LABELS, RULE_RUBRIC, SEVERITY_LABELS, shortId, statusBadgeClass,
} from '../lib/format';
import type { ChatMessage, DisputeDetail, EvidenceItem } from '../lib/types';
import { useDisputeChat } from '../hooks/useDisputeChat';
import { Badge, Modal, Spinner, toast } from '../components/ui';

const ACTIVE = ['Open', 'UnderReview', 'Escalated'];
const TERMINAL = ['Resolved', 'Dismissed', 'Finalized'];

function DeadlineChip({ label, iso }: { label: string; iso: string }) {
  const left = new Date(iso).getTime() - Date.now();
  const overdue = left < 0;
  const color = overdue ? '#ef4444' : left < 24 * 3600 * 1000 ? '#f59e0b' : 'var(--text-muted)';
  return (
    <span className="deadline-chip" style={{ borderColor: overdue ? 'rgba(239,68,68,0.4)' : 'var(--border)' }}>
      <span style={{ color: 'var(--text-muted)' }}>{label}</span>{' '}
      <strong style={{ color }}>{local(iso)}</strong>
    </span>
  );
}

function wsRow(label: string, value?: React.ReactNode) {
  if (value === undefined || value === null || value === '') return null;
  return (
    <div style={{ display: 'flex', gap: 14, padding: '5px 0', fontSize: 13 }}>
      <div style={{ flex: '0 0 140px', color: 'var(--text-muted)', fontWeight: 600 }}>{label}</div>
      <div style={{ flex: 1, wordBreak: 'break-word' }}>{value}</div>
    </div>
  );
}

function wsSection(title: string, children: React.ReactNode) {
  return (
    <div style={{ marginBottom: 18 }}>
      <div className="ws-section-title">{title}</div>
      {children}
    </div>
  );
}

export default function DisputeWorkspace({
  disputeId,
  adminId,
  isSenior,
  onClose,
  onChanged,
  onOpenAudit,
}: {
  disputeId: string;
  adminId: string;
  isSenior: boolean;
  onClose: () => void;
  onChanged: () => void;
  // Navigate to Audit Logs pre-filtered (wired from App.tsx) — used by ruling
  // toasts (audit rows log EntityId = dispute id).
  onOpenAudit?: (search: string) => void;
}) {
  const [d, setD] = useState<DisputeDetail | null>(null);
  const [modal, setModal] = useState<
    null | 'rule' | 'escalate' | 'dismiss' | 'assign' | 'audit' | 'settle'
  >(null);
  const [verify, setVerify] = useState<EvidenceItem | null>(null);
  const [verifyResult, setVerifyResult] = useState<{ ok: boolean; text: string } | null>(null);
  const [composer, setComposer] = useState('');
  const [messages, setMessages] = useState<ChatMessage[]>([]);
  const threadRef = useRef<HTMLDivElement>(null);

  const chat = useDisputeChat(disputeId, adminId);
  const { live, locked, typingLine } = chat;

  const load = useCallback(async () => {
    try {
      const detail = await api.get<DisputeDetail>(`/disputes/${disputeId}`);
      setD(detail);
      setMessages(detail.messages || []);
    } catch {
      toast('Failed to load dispute', 'error');
    }
  }, [disputeId]);

  useEffect(() => { void load(); }, [load]);

  // Live messages append to the thread (dedupe against REST echoes).
  useEffect(() => {
    chat.onNewMessage((m) => {
      setMessages((prev) => prev.some((x) => x.id === m.id) ? prev : [...prev, m]);
    });
  }, [chat]);

  useEffect(() => {
    const el = threadRef.current;
    if (el) el.scrollTop = el.scrollHeight;
  }, [messages.length]);

  async function refresh() {
    await load();
    onChanged();
  }

  async function verifyEvidence(ev: EvidenceItem) {
    setVerify(ev);
    setVerifyResult(null);
    try {
      const res = await api.get<{ verified?: boolean; anchored?: boolean; anchorOk?: boolean; contentOk?: boolean; computedHash?: string; detail?: string }>(
        `/disputes/${disputeId}/evidence/${ev.id}/verify`,
      );
      if (res.verified) {
        const text = `Hash verified ✓ — content matches the recorded sha256${res.anchored ? ' and the anchored merkle root' : ''}`;
        setVerifyResult({ ok: true, text });
        toast(text, 'success');
      } else {
        const why = res.anchored && !res.anchorOk
          ? 'the record no longer matches the anchored merkle root'
          : !res.contentOk && res.computedHash
            ? 'content hash mismatch — the stored file differs from what was submitted'
            : res.detail || 'verification failed';
        setVerifyResult({ ok: false, text: `Verification failed — ${why}` });
        toast('Verification failed — ' + why, 'error');
      }
    } catch {
      setVerifyResult({ ok: false, text: 'Verification failed — could not reach the verify endpoint' });
      toast('Verification failed', 'error');
    }
  }

  async function sendMessage(e: FormEvent) {
    e.preventDefault();
    const msg = composer.trim();
    if (!msg) return;
    setComposer('');
    const ok = await chat.send(msg);
    if (ok) return; // live echo arrives via NewMessage
    try {
      await api.post(`/disputes/${disputeId}/messages`, { Message: msg });
      toast('Message sent to the parties', 'success');
      await refresh();
    } catch {
      toast('Failed to send message', 'error');
    }
  }

  if (!d) return (
    <div className="modal-overlay">
      <div className="modal" style={{ width: 980, maxWidth: '97vw', maxHeight: '94vh', display: 'flex', flexDirection: 'column', padding: 0, overflow: 'hidden' }}>
        <Spinner />
      </div>
    </div>
  );

  const active = ACTIVE.includes(d.status);
  const terminal = TERMINAL.includes(d.status);
  const txn = d.transaction;
  const canRule = active && (!d.escalated || isSenior);
  const canEscalate = active && !d.escalated && (d.status === 'Open' || d.status === 'UnderReview');
  const composerEnabled = active && !locked;

  return (
    <div className="modal-overlay" onMouseDown={(e) => { if (e.target === e.currentTarget) onClose(); }}>
      <div className="modal ws-modal">
        <div className="modal-head">
          <div style={{ display: 'flex', alignItems: 'center', gap: 10 }}>
            <h3 style={{ margin: 0 }}>Dispute Mediation</h3>
            <Badge className={statusBadgeClass(d.status)}>{d.status}</Badge>
            {d.escalated && <Badge className="badge-purple">Escalated</Badge>}
            {d.appealed && <Badge className="badge-purple">Appealed</Badge>}
          </div>
          <button className="close-btn" onClick={onClose} title="Close">×</button>
        </div>

        <div className="ws-body ws-split">
          {/* ── LEFT pane: ruling context + live conversation ── */}
          <div className="ws-pane-left">
            <div className="ws-context">
          {/* header actions */}
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', alignItems: 'flex-start', marginBottom: 4 }}>
            <div style={{ flex: 1, minWidth: 220 }}>
              <div style={{ fontSize: 15, fontWeight: 700, marginBottom: 2 }}>
                {esc(d.transactionReference)} <span style={{ fontWeight: 500, color: 'var(--text-muted)' }}>· dispute {shortId(d.id)}</span>
              </div>
              <div className="text-muted" style={{ fontSize: 12 }}>
                Opened {local(d.createdAt)} by <strong>{esc(d.openedByName || shortId(d.openedBy))}</strong>
                {d.openedByEmail ? ` (${esc(d.openedByEmail)})` : ''}
              </div>
            </div>
            {active && (
              <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap' }}>
                {canEscalate && (
                  <button className="btn btn-sm btn-warning" onClick={() => setModal('escalate')}>Escalate · senior review</button>
                )}
                {canRule && <button className="btn btn-sm btn-primary" onClick={() => setModal('rule')}>Rule · move escrow</button>}
                <button className="btn btn-sm btn-danger" onClick={() => setModal('dismiss')}>Dismiss</button>
                <button className="btn btn-sm btn-outline" onClick={() => setModal('assign')}>Assign</button>
              </div>
            )}
            {terminal && (
              <div style={{ display: 'flex', gap: 8 }}>
                <button className="btn btn-sm btn-outline" onClick={() => setModal('audit')}>Audit trail</button>
                {(d.status === 'Resolved' || d.status === 'Finalized') && (
                  <button className="btn btn-sm btn-warning" onClick={() => setModal('settle')}>Settle bond</button>
                )}
              </div>
            )}
            {active && (
              <div style={{ display: 'flex', gap: 8 }}>
                <button className="btn btn-sm btn-outline" onClick={() => setModal('audit')}>Audit trail</button>
              </div>
            )}
          </div>

          {/* senior gate */}
          {d.escalated && active && !isSenior && (
            <div className="senior-banner">
              <strong style={{ color: '#a78bfa' }}>Senior review tier.</strong>{' '}
              This dispute is escalated — its ruling is final and only a senior admin (SuperAdmin) can rule on or approve it. You can still assign, dismiss and post messages.
            </div>
          )}
          {terminal && (
            <p className="text-muted" style={{ fontSize: 12, margin: '8px 0 0' }}>
              Conversation closed — no messages can be added to a {d.status.toLowerCase()} dispute.
            </p>
          )}

          {/* deadlines */}
          <div style={{ display: 'flex', gap: 8, flexWrap: 'wrap', margin: '10px 0 4px' }}>
            {d.evidenceDeadline && <DeadlineChip label="Evidence due" iso={d.evidenceDeadline} />}
            {d.slaDeadline && <DeadlineChip label="SLA ruling due" iso={d.slaDeadline} />}
          </div>

          {/* risk flags */}
          {d.riskFlags && d.riskFlags.length > 0 && (
            <div className="risk-box">
              <div style={{ fontWeight: 700, fontSize: 12, color: '#ef4444', marginBottom: 4 }}>
                ⚠ Risk signals — weigh these before ruling
              </div>
              {d.riskFlags.map((f, i) => <div key={i} style={{ fontSize: 12.5, padding: '2px 0' }}>• {esc(f)}</div>)}
            </div>
          )}

          {/* pending ruling dual control */}
          {d.pendingRuling && (
            <PendingRulingCard pr={d.pendingRuling} escalated={!!d.escalated} isSenior={isSenior} onChanged={refresh} onOpenAudit={onOpenAudit} disputeId={disputeId} />
          )}

          {/* terminal outcome */}
          {terminal && (
            <div className={`outcome-box ${d.status === 'Resolved' || d.status === 'Finalized' ? 'outcome-ok' : 'outcome-dim'}`}>
              <div style={{ fontWeight: 700, fontSize: 13, marginBottom: 6 }}>
                {d.status === 'Resolved' || d.status === 'Finalized' ? 'Resolution' : 'Dismissal'}
              </div>
              {d.resolutionType !== undefined && d.resolutionType !== null && (
                wsRow('Ruling', (
                  <>
                    <strong>{RESOLUTION_LABELS[d.resolutionType] || d.resolutionType}</strong>
                    {d.resolutionBuyerBps != null && d.resolutionSellerBps != null
                      ? ` — buyer ${(d.resolutionBuyerBps / 100).toFixed(1)}% · seller ${(d.resolutionSellerBps / 100).toFixed(1)}%`
                      : ''}
                  </>
                ))
              )}
              {wsRow('Decision', esc(d.resolution))}
              {d.severity !== undefined && d.severity !== null && d.severity > 0 && wsRow('Severity', SEVERITY_LABELS[d.severity] || d.severity)}
              {d.faultParty ? wsRow('Fault', FAULT_LABELS[d.faultParty] || d.faultParty) : null}
              {wsRow('Resolved by', `${esc(d.resolvedByName || shortId(d.resolvedBy))} · ${local(d.resolvedAt)}`)}
              {wsRow('Admin notes', esc(d.adminNotes))}
            </div>
          )}

            </div>

            {/* live conversation */}
            <div className="ws-conversation">
              <div className="ws-section-title">Conversation ({messages.length})</div>
              <div ref={threadRef} className="thread" id="disputeThread">
                {messages.length === 0 ? (
                  <p className="text-muted" style={{ fontSize: 13 }}>No messages yet.</p>
                ) : (
                  messages.map((m) => <MessageBubble key={m.id} m={m} />)
                )}
              </div>
              {typingLine && <div className="typing-line">{esc(typingLine)}</div>}
              {active && (
                <form onSubmit={sendMessage} style={{ display: 'flex', gap: 10, alignItems: 'flex-end', marginTop: 10 }}>
                  <textarea
                    value={composer}
                    onChange={(e) => {
                      setComposer(e.target.value);
                      void chat.typing(e.target.value.trim().length > 0);
                    }}
                    rows={2}
                    placeholder="Message the buyer and seller — they can reply from their app..."
                    disabled={!composerEnabled}
                    style={{ flex: 1 }}
                  />
                  <button type="submit" className="btn btn-primary" disabled={!composerEnabled || !composer.trim()}>
                    {live ? 'Send (live)' : 'Send'}
                  </button>
                </form>
              )}
            </div>
          </div>

          {/* ── RIGHT pane: transaction detail — always visible while chatting ── */}
          <div className="ws-pane-right">
            {wsSection('Why the buyer disputed', (
              <div className="ws-reason-callout">
                {d.reason ? (
                  <div className="ws-reason-text">{esc(d.reason)}</div>
                ) : (
                  <em className="text-muted">No reason was provided when the dispute was opened.</em>
                )}
                <div className="text-muted" style={{ fontSize: 11, marginTop: 8 }}>
                  {d.openedByName ? `Given by ${esc(d.openedByName)}` : 'Given by the buyer'} · {local(d.createdAt)}
                </div>
              </div>
            ))}

            {wsSection('Transaction',
              txn ? (
                <>
                  <div style={{ display: 'flex', gap: 12, flexWrap: 'wrap', marginBottom: 12 }}>
                    <PartyCard role="Buyer" party={{ id: txn.buyerId, name: txn.buyerName, email: txn.buyerEmail }} />
                    <PartyCard role="Seller" party={{ id: txn.sellerId, name: txn.sellerName, email: txn.sellerEmail }} />
                  </div>
                  {wsRow('Item', <span style={{ whiteSpace: 'pre-wrap' }}>{esc(txn.description) || '-'}</span>)}
                  {wsRow('Escrow amount', <strong>{money(txn.escrowAmount ?? txn.amount)}</strong>)}
                  {wsRow('Delivery fee', money(txn.deliveryFee))}
                  {wsRow('Transaction status', <code>{esc(txn.status)}</code>)}
                  {wsRow('Created', local(txn.createdAt))}
                  {txn.fundedAt && wsRow('Funded', local(txn.fundedAt))}
                  {txn.deliveredAt && wsRow('Delivered', local(txn.deliveredAt))}
                </>
              ) : (
                <p className="text-muted" style={{ fontSize: 13 }}>
                  Transaction context unavailable for dispute {esc(d.transactionReference)}
                </p>
              ))}

            {wsSection(
              `Evidence (${d.evidence.length})${d.evidenceMerkleRoot ? ` · merkle ${shortId(d.evidenceMerkleRoot)}` : ''}`,
              d.evidence.length === 0 ? (
                <p className="text-muted" style={{ fontSize: 13 }}>
                  No evidence has been submitted. Ask the parties to upload proof in the conversation.
                </p>
              ) : (
                <div style={{ display: 'flex', gap: 10, flexDirection: 'column' }}>
                  {d.evidence.map((ev) => (
                    <div key={ev.id} className="evidence-card">
                      <div style={{ fontSize: 13, fontWeight: 500 }}>{esc(ev.description) || 'Evidence file'}</div>
                      <div className="text-muted" style={{ fontSize: 11 }}>
                        {ev.uploadedBy === d.openedBy
                          ? `opened by ${esc(d.openedByName || shortId(d.openedBy))}`
                          : 'submitted by the other party'} · {ev.uploadedAt ? local(ev.uploadedAt) : '-'}
                      </div>
                      {ev.fileHash ? (
                        <div className="hash-line">sha256 {esc(ev.fileHash.slice(0, 32))}…</div>
                      ) : (
                        <div className="text-muted" style={{ fontSize: 10.5, marginTop: 3 }}>no content hash recorded</div>
                      )}
                      <div style={{ display: 'flex', gap: 6, marginTop: 6 }}>
                        {ev.fileUrl && (
                          <a className="btn btn-sm btn-outline" href={ev.fileUrl} target="_blank" rel="noopener noreferrer">Open file</a>
                        )}
                        <button className="btn btn-sm btn-outline" onClick={() => void verifyEvidence(ev)}>
                          {verify?.id === ev.id && !verifyResult ? 'Verifying…' : 'Verify hash'}
                        </button>
                      </div>
                      {verify?.id === ev.id && verifyResult && (
                        <div style={{ fontSize: 11, marginTop: 4, color: verifyResult.ok ? '#16a34a' : '#ef4444' }}>
                          {verifyResult.text}
                        </div>
                      )}
                    </div>
                  ))}
                </div>
              ))}
          </div>
        </div>
      </div>

      {modal === 'rule' && <RuleModal disputeId={disputeId} escalated={!!d.escalated} onClose={() => setModal(null)} onDone={refresh} onOpenAudit={onOpenAudit} />}
      {modal === 'escalate' && <EscalateModal disputeId={disputeId} onClose={() => setModal(null)} onDone={refresh} onOpenAudit={onOpenAudit} />}
      {modal === 'dismiss' && <DismissModal disputeId={disputeId} onClose={() => setModal(null)} onDone={refresh} onOpenAudit={onOpenAudit} />}
      {modal === 'assign' && <AssignModal disputeId={disputeId} onClose={() => setModal(null)} onDone={refresh} />}
      {modal === 'audit' && <AuditModal disputeId={disputeId} onClose={() => setModal(null)} />}
      {modal === 'settle' && <SettleBondModal disputeId={disputeId} onClose={() => setModal(null)} onDone={refresh} />}
    </div>
  );
}

// ── sub-components ───────────────────────────────────────────────────────────

function PartyCard({ role, party }: { role: string; party: { id?: string; name?: string; email?: string } }) {
  return (
    <div className="party-card">
      <div className="party-role">{role}</div>
      <div style={{ fontWeight: 600, fontSize: 13 }}>{esc(party.name || shortId(party.id))}</div>
      <div className="text-muted" style={{ fontSize: 12 }}>{esc(party.email || '')}</div>
      <code style={{ fontSize: 10 }}>{party.id}</code>
    </div>
  );
}

function MessageBubble({ m }: { m: ChatMessage }) {
  const admin = m.isAdminMessage;
  return (
    <div style={{ display: 'flex', marginBottom: 8 }}>
      <div className={`msg-bubble ${admin ? 'msg-admin' : ''}`}>
        <div style={{ fontSize: 11, marginBottom: 3 }}>
          <span style={{ fontWeight: 700, color: admin ? 'var(--accent, #4f8ef7)' : 'var(--text)' }}>
            {admin ? '🛡 PayGuard Admin' : esc(m.senderName || shortId(m.senderId))}
          </span>
          <span className="text-muted" style={{ marginLeft: 8 }}>{local(m.createdAt)}</span>
        </div>
        <div style={{ fontSize: 13, whiteSpace: 'pre-wrap', wordBreak: 'break-word' }}>{esc(m.message)}</div>
        {m.flagged && <div style={{ fontSize: 11, color: '#ef4444', marginTop: 2 }}>⚑ Flagged: {esc(m.flaggedReason || '')}</div>}
      </div>
    </div>
  );
}

function PendingRulingCard({
  pr, escalated, isSenior, onChanged, onOpenAudit, disputeId,
}: {
  pr: DisputeDetail['pendingRuling'] & object;
  escalated: boolean;
  isSenior: boolean;
  onChanged: () => void;
  onOpenAudit?: (search: string) => void;
  disputeId: string;
}) {
  const needed = Math.max(0, pr.requiredApprovals - pr.approvalCount);
  // Rulings audit rows log EntityId = the dispute's id (RulingsController §5.4),
  // so confirm/withdraw toasts deep-link with the dispute id (passed as a prop —
  // the pendingRuling payload doesn't carry it).
  const auditAction = onOpenAudit
    ? { label: 'View audit log', onClick: () => onOpenAudit(disputeId) }
    : undefined;
  async function confirm() {
    if (!window.confirm('Confirm this ruling? Once the required number of distinct admins have approved it, the dispute is resolved and the escrowed money is moved.')) return;
    try {
      const res = await api.post<{ manualStep?: string }>(`/rulings/${pr.id}/confirm`, {});
      toast(res.manualStep ? `Ruling confirmed — ${res.manualStep}` : 'Ruling confirmed — escrow moved and dispute resolved', 'success', auditAction);
      await onChanged();
    } catch {
      toast('Failed to confirm ruling', 'error');
    }
  }
  async function reject() {
    const note = window.prompt('Reason for rejecting/withdrawing this ruling (optional):');
    if (note === null) return;
    try {
      await api.post(`/rulings/${pr.id}/reject`, { Note: note || null });
      toast('Ruling rejected / withdrawn', 'success', auditAction);
      await onChanged();
    } catch {
      toast('Failed to reject ruling', 'error');
    }
  }
  return (
    <div className="pending-ruling-box">
      <div style={{ fontWeight: 700, fontSize: 12.5, marginBottom: 2 }}>
        ⏳ Ruling proposed — {pr.approvalCount}/{pr.requiredApprovals} approvals recorded ({needed} more needed)
      </div>
      <div style={{ fontSize: 12.5, padding: '2px 0' }}>
        <strong>{RESOLUTION_LABELS[pr.resolutionType] || pr.resolutionType}</strong>
        {pr.buyerBps != null && pr.sellerBps != null && ` — buyer ${(pr.buyerBps / 100).toFixed(1)}% · seller ${(pr.sellerBps / 100).toFixed(1)}%`}
        {pr.faultParty ? ` · fault: ${FAULT_LABELS[pr.faultParty]}` : ''}
        {pr.severity ? ` · severity: ${SEVERITY_LABELS[pr.severity]}` : ''}
      </div>
      <div style={{ fontSize: 12.5, padding: '2px 0' }}>{esc(pr.resolution)}</div>
      <div className="text-muted" style={{ fontSize: 11.5, padding: '2px 0' }}>
        Proposed {pr.createdAt ? local(pr.createdAt) : ''}{pr.isMine ? ' — by you' : ''}
      </div>
      <div style={{ display: 'flex', gap: 8, marginTop: 8 }}>          {pr.isMine ? (
            <button className="btn btn-sm btn-outline" onClick={reject}>Withdraw proposal</button>
          ) : escalated && !isSenior ? (
            <span className="text-muted" style={{ fontSize: 12, padding: '6px 0' }}>
              ⏳ Awaiting a senior admin (SuperAdmin) to approve — escalated rulings are senior-only.
            </span>
        ) : (
          <>
            <button className="btn btn-sm btn-primary" onClick={confirm}>
              Confirm ruling (approval {pr.approvalCount + 1} of {pr.requiredApprovals})
            </button>
            <button className="btn btn-sm btn-outline" onClick={reject}>Reject</button>
          </>
        )}
      </div>
    </div>
  );
}

// ── modals ───────────────────────────────────────────────────────────────────

function RuleModal({ disputeId, escalated, onClose, onDone, onOpenAudit }: { disputeId: string; escalated: boolean; onClose: () => void; onDone: () => void; onOpenAudit?: (search: string) => void }) {
  const [type, setType] = useState(1);
  const [buyerPct, setBuyerPct] = useState(50);
  const [sellerPct, setSellerPct] = useState(50);
  const [severity, setSeverity] = useState(0);
  const [fault, setFault] = useState(2);
  const [rationale, setRationale] = useState('');
  const [notes, setNotes] = useState('');
  const [rubric, setRubric] = useState<Record<string, boolean>>({});
  const [busy, setBusy] = useState(false);

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (rationale.trim().length < 20) { toast('Write a full rationale (min 20 characters) before ruling', 'warning'); return; }
    if (type === 2 && buyerPct + sellerPct !== 100) { toast('Split percentages must sum to 100', 'warning'); return; }
    const rubricChecked = RULE_RUBRIC.filter((r) => rubric[r.key]);
    const rubricJson = rubricChecked.length
      ? JSON.stringify(Object.fromEntries(rubricChecked.map((r) => [r.label, 'Reviewed'])))
      : null;
    setBusy(true);
    try {
      const res = await api.post<{ disputeId?: string; manualStep?: string; id?: string; requiredApprovals?: number; approvalCount?: number }>(
        `/rulings/disputes/${disputeId}`,
        {
          Resolution: rationale,
          Severity: severity,
          FaultParty: fault,
          ResolutionType: type,
          BuyerBps: type === 2 ? buyerPct * 100 : null,
          SellerBps: type === 2 ? sellerPct * 100 : null,
          RubricJson: rubricJson,
          AdminNotes: notes.trim() || null,
        },
      );
      if (res.disputeId) {
        toast(res.manualStep ? `Ruling applied — ${res.manualStep}` : 'Ruling applied — escrow money moved', 'success', onOpenAudit
          ? { label: 'View audit log', onClick: () => onOpenAudit(disputeId) }
          : undefined);
      } else if (res.id) {
        const needed = Math.max(0, (res.requiredApprovals || 2) - (res.approvalCount || 1));
        toast(`Ruling proposed — ${needed} more approval${needed === 1 ? '' : 's'} required before it applies`, 'info');
      }
      onClose();
      await onDone();
    } catch {
      toast('Failed to propose ruling', 'error');
    } finally {
      setBusy(false);
    }
  }

  return (
    <Modal title={`Rule on dispute${escalated ? ' · senior tier (final ruling)' : ''}`} onClose={onClose} width={640}>
      <form onSubmit={submit}>
        <div className="form-group">
          <label>Resolution type</label>
          <select value={type} onChange={(e) => setType(parseInt(e.target.value, 10))}>
            <option value={1}>Full award</option>
            <option value={2}>Split award</option>
            <option value={3}>Refund</option>
            <option value={4}>Release to seller</option>
          </select>
        </div>
        {type === 2 && (
          <div style={{ display: 'flex', gap: 14 }}>
            <div className="form-group" style={{ flex: 1 }}>
              <label>Buyer %</label>
              <input type="number" min={0} max={100} value={buyerPct} onChange={(e) => setBuyerPct(parseInt(e.target.value || '0', 10))} />
            </div>
            <div className="form-group" style={{ flex: 1 }}>
              <label>Seller %</label>
              <input type="number" min={0} max={100} value={sellerPct} onChange={(e) => setSellerPct(parseInt(e.target.value || '0', 10))} />
            </div>
          </div>
        )}
        <div style={{ display: 'flex', gap: 14 }}>
          <div className="form-group" style={{ flex: 1 }}>
            <label>Severity</label>
            <select value={severity} onChange={(e) => setSeverity(parseInt(e.target.value, 10))}>
              <option value={0}>Low</option><option value={1}>Medium</option><option value={2}>High</option><option value={3}>Critical</option>
            </select>
          </div>
          <div className="form-group" style={{ flex: 1 }}>
            <label>Fault party</label>
            <select value={fault} onChange={(e) => setFault(parseInt(e.target.value, 10))}>
              <option value={1}>Buyer</option><option value={2}>Seller</option><option value={3}>Both</option><option value={4}>Neither</option>
            </select>
          </div>
        </div>
        <div className="form-group">
          <label>Rationale (min 20 characters)</label>
          <textarea rows={3} value={rationale} onChange={(e) => setRationale(e.target.value)} />
        </div>
        <div className="form-group">
          <label>Rubric review (optional)</label>
          {RULE_RUBRIC.map((r) => (
            <label key={r.key} style={{ display: 'block', fontSize: 13, padding: '2px 0' }}>
              <input type="checkbox" checked={!!rubric[r.key]} onChange={(e) => setRubric((p) => ({ ...p, [r.key]: e.target.checked }))} /> {r.label}
            </label>
          ))}
        </div>
        <div className="form-group">
          <label>Admin notes (optional)</label>
          <input value={notes} onChange={(e) => setNotes(e.target.value)} />
        </div>
        <div className="modal-actions">
          <button type="button" className="btn btn-outline" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn btn-primary" disabled={busy}>{busy ? 'Submitting…' : 'Propose ruling'}</button>
        </div>
      </form>
    </Modal>
  );
}

function EscalateModal({ disputeId, onClose, onDone, onOpenAudit }: { disputeId: string; onClose: () => void; onDone: () => void; onOpenAudit?: (search: string) => void }) {
  const [notes, setNotes] = useState('');
  const [busy, setBusy] = useState(false);
  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    try {
      await api.post(`/disputes/${disputeId}/escalate`, { Notes: notes });
      toast('Dispute escalated — senior review tier. Its ruling is final and requires a senior admin.', 'success', onOpenAudit
        ? { label: 'View audit log', onClick: () => onOpenAudit(disputeId) }
        : undefined);
      onClose();
      await onDone();
    } catch {
      toast('Failed to escalate dispute', 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <Modal title="Escalate · senior review" onClose={onClose} width={520}>
      <p style={{ fontSize: 13, marginTop: 0 }}>
        Escalation moves this dispute to the <strong>senior review tier</strong>. Its ruling becomes <strong>final</strong> —
        it can only be ruled on or approved by a senior admin (SuperAdmin), and the escrowed money moves on approval.
      </p>
      <form onSubmit={submit}>
        <div className="form-group">
          <label>Notes (why is senior review needed?)</label>
          <textarea rows={3} value={notes} onChange={(e) => setNotes(e.target.value)} />
        </div>
        <div className="modal-actions">
          <button type="button" className="btn btn-outline" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn btn-warning" disabled={busy}>{busy ? 'Escalating…' : 'Escalate'}</button>
        </div>
      </form>
    </Modal>
  );
}

function DismissModal({ disputeId, onClose, onDone, onOpenAudit }: { disputeId: string; onClose: () => void; onDone: () => void; onOpenAudit?: (search: string) => void }) {
  const [reason, setReason] = useState('');
  const [busy, setBusy] = useState(false);
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (reason.trim().length < 10) { toast('Provide a dismissal reason (min 10 characters)', 'warning'); return; }
    setBusy(true);
    try {
      await api.post(`/disputes/${disputeId}/dismiss`, { Reason: reason, Notes: reason });
      toast('Dispute dismissed', 'success', onOpenAudit
        ? { label: 'View audit log', onClick: () => onOpenAudit(disputeId) }
        : undefined);
      onClose();
      await onDone();
    } catch {
      toast('Failed to dismiss dispute', 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <Modal title="Dismiss dispute" onClose={onClose} width={520}>
      <form onSubmit={submit}>
        <div className="form-group">
          <label>Reason (min 10 characters)</label>
          <textarea rows={3} value={reason} onChange={(e) => setReason(e.target.value)} />
        </div>
        <div className="modal-actions">
          <button type="button" className="btn btn-outline" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn btn-danger" disabled={busy}>{busy ? 'Dismissing…' : 'Dismiss'}</button>
        </div>
      </form>
    </Modal>
  );
}

function AssignModal({ disputeId, onClose, onDone }: { disputeId: string; onClose: () => void; onDone: () => void }) {
  const [adminId, setAdminId] = useState('');
  const [busy, setBusy] = useState(false);
  async function submit(e: FormEvent) {
    e.preventDefault();
    if (!adminId.trim()) { toast('Enter the admin id to assign', 'warning'); return; }
    setBusy(true);
    try {
      await api.post(`/disputes/${disputeId}/assign`, { AdminId: adminId.trim() });
      toast('Dispute assigned', 'success');
      onClose();
      await onDone();
    } catch {
      toast('Failed to assign dispute', 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <Modal title="Assign admin" onClose={onClose} width={480}>
      <form onSubmit={submit}>
        <div className="form-group">
          <label>Admin ID</label>
          <input value={adminId} onChange={(e) => setAdminId(e.target.value)} placeholder="GUID of the admin to assign" />
        </div>
        <div className="modal-actions">
          <button type="button" className="btn btn-outline" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn btn-primary" disabled={busy}>{busy ? 'Assigning…' : 'Assign'}</button>
        </div>
      </form>
    </Modal>
  );
}

function AuditModal({ disputeId, onClose }: { disputeId: string; onClose: () => void }) {
  const [timeline, setTimeline] = useState<{ id: string; action?: string; actorName?: string; createdAt?: string; details?: string }[] | null>(null);
  useEffect(() => {
    void (async () => {
      try {
        const t = await api.get(`/disputes/${disputeId}/audit`);
        setTimeline(Array.isArray(t) ? t : []);
      } catch {
        toast('Failed to load audit trail', 'error');
        setTimeline([]);
      }
    })();
  }, [disputeId]);
  return (
    <Modal title="Dispute audit trail" onClose={onClose} width={640}>
      {!timeline ? <Spinner /> : timeline.length === 0 ? (
        <p className="text-muted">No audit events recorded for this dispute.</p>
      ) : (
        <div style={{ maxHeight: '60vh', overflowY: 'auto' }}>
          {timeline.map((t) => (
            <div key={t.id} style={{ padding: '7px 0', borderBottom: '1px solid var(--border)' }}>
              <div style={{ fontSize: 13 }}>
                <strong>{esc(t.action || t.id)}</strong>
                <span className="text-muted" style={{ marginLeft: 8, fontSize: 11 }}>{local(t.createdAt)}</span>
              </div>
              {t.actorName && <div className="text-muted" style={{ fontSize: 11 }}>{esc(t.actorName)}</div>}
              {t.details && <div style={{ fontSize: 12 }}>{esc(t.details)}</div>}
            </div>
          ))}
        </div>
      )}
    </Modal>
  );
}

function SettleBondModal({ disputeId, onClose, onDone }: { disputeId: string; onClose: () => void; onDone: () => void }) {
  const [amount, setAmount] = useState('');
  const [busy, setBusy] = useState(false);
  async function submit(e: FormEvent) {
    e.preventDefault();
    const parsed = parseFloat(amount);
    if (Number.isNaN(parsed) || parsed <= 0) { toast('Enter a valid bond amount', 'warning'); return; }
    setBusy(true);
    try {
      await api.post(`/reconciliation/disputes/${disputeId}/settle-bond`, { Amount: parsed, Reason: 'Manual bond settlement' });
      toast('Bond settled', 'success');
      onClose();
      await onDone();
    } catch {
      toast('Failed to settle bond', 'error');
    } finally {
      setBusy(false);
    }
  }
  return (
    <Modal title="Settle bond" onClose={onClose} width={480}>
      <form onSubmit={submit}>
        <div className="form-group">
          <label>Bond amount (₦)</label>
          <input type="number" step="0.01" value={amount} onChange={(e) => setAmount(e.target.value)} />
        </div>
        <div className="modal-actions">
          <button type="button" className="btn btn-outline" onClick={onClose}>Cancel</button>
          <button type="submit" className="btn btn-warning" disabled={busy}>{busy ? 'Settling…' : 'Settle bond'}</button>
        </div>
      </form>
    </Modal>
  );
}