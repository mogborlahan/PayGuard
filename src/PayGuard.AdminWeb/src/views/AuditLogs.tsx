// PayGuard Admin — Audit Logs (A12 parity): append-only trail with SHA-256 hash
// chaining — retention + chain-integrity cards, signed export, filters.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local } from '../lib/format';
import type { AuditChainVerification, AuditExportResult, AuditLogEntry, AuditRetention } from '../lib/types';
import { Icon } from '../lib/icons';
import { Spinner, toast } from '../components/ui';

interface AuditLogsProps {
  // Optional search to preload (e.g. a user ID deep-linked from a deletion
  // confirmation toast). Applied once on mount, editable afterwards.
  initialSearch?: string;
}

export default function AuditLogs({ initialSearch = '' }: AuditLogsProps) {
  const [items, setItems] = useState<AuditLogEntry[] | null>(null);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(0);
  const [retention, setRetention] = useState<AuditRetention | null>(null);
  const [verify, setVerify] = useState<AuditChainVerification | null>(null);
  const [search, setSearch] = useState(initialSearch);
  const [actorType, setActorType] = useState('');
  const [entityType, setEntityType] = useState('');
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const pageSize = 20;

  const load = useCallback(async () => {
    setItems(null);
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (search) params.set('search', search);
    if (actorType) params.set('actorType', actorType);
    if (entityType) params.set('entityType', entityType);
    if (fromDate) params.set('fromDate', fromDate);
    if (toDate) params.set('toDate', toDate);
    try {
      const res = await api.get<{ items: AuditLogEntry[]; totalCount: number }>(`/audit-logs?${params.toString()}`);
      setItems(res.items || []);
      setTotal(res.totalCount || 0);
    } catch {
      toast('Failed to load audit logs', 'error');
      setItems([]);
    }
  }, [page, search, actorType, entityType, fromDate, toDate]);

  const loadTools = useCallback(async () => {
    try {
      const [r, v] = await Promise.all([
        api.get<AuditRetention>('/audit-logs/retention'),
        api.get<AuditChainVerification>('/audit-logs/verify-chain'),
      ]);
      setRetention(r);
      setVerify(v);
    } catch {
      /* tools are best-effort */
    }
  }, []);

  useEffect(() => {
    void load();
    void loadTools();
  }, [load, loadTools]);

  async function exportExtract() {
    toast('Generating signed audit export...', 'info');
    try {
      const data = await api.get<AuditExportResult>('/audit-logs/export');
      if (data.chainVerification && !data.chainVerification.isValid) {
        toast(`Chain has ${data.chainVerification.mismatchedRecords} mismatch(es) — investigate before relying on export`, 'error');
      }
      const blob = new Blob([JSON.stringify(data, null, 2)], { type: 'application/json' });
      const url = URL.createObjectURL(blob);
      const a = document.createElement('a');
      a.href = url;
      a.download = `${data.exportId || 'audit-export'}.json`;
      document.body.appendChild(a);
      a.click();
      a.remove();
      URL.revokeObjectURL(url);
      toast(`Exported ${data.recordCount} records (${data.signatureAlgorithm})`, 'success');
    } catch {
      toast('Export failed', 'error');
    }
  }

  async function reVerifyChain() {
    toast('Re-verifying hash chain...', 'info');
    try {
      const v = await api.get<AuditChainVerification>('/audit-logs/verify-chain');
      setVerify(v);
      toast(v.isValid ? `Chain verified — ${v.verifiedRecords}/${v.totalRecords} records OK` : `Chain has ${v.mismatchedRecords} mismatch(es)!`, v.isValid ? 'success' : 'error');
    } catch {
      toast('Chain verification failed', 'error');
    }
  }

  return (
    <div>
      <div className="section-header">
        <h2>Audit Logs</h2>
        <p className="section-subtitle">Append-only trail with SHA-256 hash chaining. Records can never be edited or deleted.</p>
      </div>

      <div className="stats-grid" style={{ marginBottom: 16 }}>
        {retention && (
          <div className="stat-card" style={{ padding: 14 }}>
            <div className="stat-label">Retention Window</div>
            <div className="stat-value" style={{ fontSize: 18 }}>{retention.retentionDays} days</div>
            <div className="stat-sub">Records outside window: <b>{retention.outsideRetentionCount}</b> of {retention.totalRecords} total</div>
          </div>
        )}
        {verify && (
          <div className="stat-card" style={{ padding: 14 }}>
            <div className="stat-label">Hash-Chain Integrity</div>
            <div className="stat-value" style={{ fontSize: 18, color: verify.isValid ? 'var(--green)' : 'var(--red)' }}>
              <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6 }}>
                <Icon name={verify.isValid ? 'verified' : 'mismatch'} size={16} strokeWidth={2.5} />
                {verify.isValid ? 'Verified' : 'MISMATCH'}
              </span>
            </div>
            <div className="stat-sub">{verify.verifiedRecords}/{verify.totalRecords} records verified</div>
          </div>
        )}
        <div className="stat-card" style={{ padding: 14, display: 'flex', flexDirection: 'column', justifyContent: 'center', gap: 8 }}>
          <button className="btn btn-primary btn-sm" onClick={() => void exportExtract()}><Icon name="download" size={13} style={{ marginRight: 6 }} />Export signed extract</button>
          <button className="btn btn-outline btn-sm" onClick={() => void reVerifyChain()}><Icon name="refresh" size={13} style={{ marginRight: 6 }} />Re-verify chain</button>
        </div>
      </div>

      <div className="filter-bar">
        <input
          style={{ flex: 1, minWidth: 180 }}
          placeholder="Search actioned by, action, entity..."
          value={search}
          onChange={(e) => setSearch(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter') { setPage(0); void load(); } }}
        />
        <select style={{ width: 'auto' }} value={actorType} onChange={(e) => { setActorType(e.target.value); setPage(0); }}>
          <option value="">All sources</option>
          <option value="Admin">Admin</option>
          <option value="User">User</option>
        </select>
        <select style={{ width: 'auto' }} value={entityType} onChange={(e) => { setEntityType(e.target.value); setPage(0); }}>
          <option value="">All entities</option>
          <option value="Transaction">Transaction</option>
          <option value="Payment">Payment</option>
          <option value="ApplicationUser">User</option>
          <option value="KYCDocument">KYC</option>
          <option value="Dispute">Dispute</option>
          <option value="SystemConfiguration">Config</option>
          <option value="Lockdown">Lockdown</option>
          <option value="Mock">Mock</option>
          <option value="Adapter">Adapter</option>
        </select>
        <input style={{ width: 150 }} placeholder="From date (e.g. 2026-01-01)" value={fromDate} onChange={(e) => setFromDate(e.target.value)} />
        <input style={{ width: 130 }} placeholder="To date" value={toDate} onChange={(e) => setToDate(e.target.value)} />
        <button className="btn btn-primary" onClick={() => { setPage(0); void load(); }}>Search</button>
        <button className="btn btn-outline" onClick={() => { setSearch(''); setActorType(''); setEntityType(''); setFromDate(''); setToDate(''); setPage(0); }}>Clear</button>
      </div>

      {!items ? <Spinner /> : (
        <>
          <div className="table-container">
            <table>
              <thead><tr><th>Actioned by</th><th>Action</th><th>Entity</th><th>Entity ID</th><th>Source</th><th>Timestamp</th></tr></thead>
              <tbody>
                {items.length === 0 ? (
                  <tr><td colSpan={6} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No audit records found</td></tr>
                ) : items.map((l, i) => (
                  <tr key={i}>
                    <td>{esc(l.adminName || l.userName || l.adminId || l.userId || '-')}</td>
                    <td>{esc(l.action)}</td>
                    <td>{esc(l.entityType || '')}</td>
                    <td>{esc(l.entityId || '-')}</td>
                    <td>{esc(l.actorType || l.source || (l.adminId ? 'Admin' : l.userId ? 'User' : '-'))}</td>
                    <td>{local(l.createdAt)}</td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
          {total > pageSize && (
            <div style={{ display: 'flex', gap: 8, justifyContent: 'flex-end', padding: '12px 0' }}>
              <button className="btn btn-sm btn-outline" disabled={page === 0} onClick={() => setPage((p) => Math.max(0, p - 1))}>Prev</button>
              <span className="text-muted" style={{ fontSize: 12, alignSelf: 'center' }}>Page {page + 1} · {total} total</span>
              <button className="btn btn-sm btn-outline" disabled={(page + 1) * pageSize >= total} onClick={() => setPage((p) => p + 1)}>Next</button>
            </div>
          )}
        </>
      )}
    </div>
  );
}