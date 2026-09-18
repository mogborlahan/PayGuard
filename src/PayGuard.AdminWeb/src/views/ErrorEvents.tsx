// PayGuard Admin — Error Events (A12 parity): system-wide error monitoring with
// trend cards, category breakdown, filters, mark-as-fixed and detail modal.

import { useCallback, useEffect, useState } from 'react';
import { api } from '../lib/api';
import { esc, local } from '../lib/format';
import type { ErrorEvent, ErrorTrends } from '../lib/types';
import { Badge, Modal, Spinner, toast } from '../components/ui';

function sevBadge(s: string) {
  if (s === 'Critical') return <Badge className="badge-red">Critical</Badge>;
  if (s === 'Error') return <Badge className="badge-red" >Error</Badge>;
  if (s === 'Warning') return <Badge className="badge-yellow">Warning</Badge>;
  return <Badge className="badge-gray">{esc(s)}</Badge>;
}

export default function ErrorEvents() {
  const [items, setItems] = useState<ErrorEvent[] | null>(null);
  const [trends, setTrends] = useState<ErrorTrends | null>(null);
  const [total, setTotal] = useState(0);
  const [page, setPage] = useState(0);
  const [severity, setSeverity] = useState('');
  const [source, setSource] = useState('');
  const [status, setStatus] = useState('');
  // Date-range filters ('YYYY-MM-DD' from <input type=date>). fromDate is inclusive;
  // toDate is passed as the picked day (server compares CreatedAt <= toDate).
  const [fromDate, setFromDate] = useState('');
  const [toDate, setToDate] = useState('');
  const [detailId, setDetailId] = useState<string | null>(null);
  const pageSize = 20;

  const load = useCallback(async () => {
    setItems(null);
    const params = new URLSearchParams({ page: String(page), pageSize: String(pageSize) });
    if (severity) params.set('severity', severity);
    if (source) params.set('source', source);
    if (status) params.set('status', status);
    if (fromDate) params.set('fromDate', `${fromDate}T00:00:00Z`);
    if (toDate) params.set('toDate', `${toDate}T23:59:59Z`);
    try {
      const [res, tr] = await Promise.all([
        api.get<{ items: ErrorEvent[]; totalCount: number }>(`/error-events?${params.toString()}`),
        api.get<ErrorTrends>('/error-events/trends?days=30'),
      ]);
      setItems(res.items || []);
      setTotal(res.totalCount || 0);
      setTrends(tr);
    } catch {
      toast('Failed to load error events', 'error');
      setItems([]);
    }
  }, [page, severity, source, status, fromDate, toDate]);

  useEffect(() => { void load(); }, [load]);

  async function markFixed(id: string) {
    const note = window.prompt('Confirm the fix — optionally add a resolution note:');
    if (note === null) return;
    try {
      await api.post(`/error-events/${id}/status`, { status: 'Fixed', note: note.trim() || null });
      toast('Error event marked as fixed', 'success');
      await load();
    } catch {
      toast('Failed to update error event', 'error');
    }
  }

  const unresolvedOnPage = (items || []).filter((e) => !e.isResolved).length;

  return (
    <div>
      <div className="section-header">
        <h2>Error Events</h2>
        <p className="section-subtitle">System-wide error monitoring and trend analysis for all sources (Admin API, User API, Mobile, Background Services).</p>
      </div>

      {trends && (
        <div className="stats-grid" style={{ marginBottom: 20 }}>
          <div className="stat-card"><div className="stat-label">Total (30d)</div><div className="stat-value">{trends.totalErrors || 0}</div></div>
          <div className="stat-card"><div className="stat-label">Unresolved</div><div className="stat-value red">{trends.unresolvedCount || 0}</div></div>
          <div className="stat-card"><div className="stat-label">Unacknowledged</div><div className="stat-value yellow">{unresolvedOnPage}</div></div>
        </div>
      )}
      {trends?.categoryBreakdown && trends.categoryBreakdown.length > 0 && (
        <>
          <div className="section-header"><h3>Category Breakdown</h3></div>
          <div className="stats-grid" style={{ marginBottom: 20 }}>
            {trends.categoryBreakdown.slice(0, 8).map((c) => (
              <div key={c.category} className="stat-card" style={{ textAlign: 'center', padding: 12 }}>
                <div className="stat-label">{esc(c.category)}</div>
                <div className={`stat-value ${c.criticalCount > 0 ? 'red' : ''}`} style={{ fontSize: 18 }}>{c.count}</div>
                {c.criticalCount > 0 && <div className="stat-sub" style={{ color: '#ef4444' }}>{c.criticalCount} critical</div>}
              </div>
            ))}
          </div>
        </>
      )}

      <div className="filter-bar">
        <select style={{ width: 'auto' }} value={severity} onChange={(e) => { setSeverity(e.target.value); setPage(0); }}>
          <option value="">All Severities</option>
          <option value="Critical">Critical</option>
          <option value="Error">Error</option>
          <option value="Warning">Warning</option>
          <option value="Info">Info</option>
        </select>
        <select style={{ width: 'auto' }} value={source} onChange={(e) => { setSource(e.target.value); setPage(0); }}>
          <option value="">All Sources</option>
          <option value="Mobile">Mobile</option>
          <option value="WebApi">Web API</option>
          <option value="AdminApi">Admin API</option>
          <option value="BackgroundService">Background</option>
          <option value="FSharpEngine">F# Engine</option>
        </select>
        <select style={{ width: 'auto' }} value={status} onChange={(e) => { setStatus(e.target.value); setPage(0); }}>
          <option value="">All Statuses</option>
          <option value="Open">Open</option>
          <option value="Fixed">Fixed</option>
        </select>
        <input
          type="date"
          style={{ width: 'auto' }}
          value={fromDate}
          onChange={(e) => { setFromDate(e.target.value); setPage(0); }}
          title="From date (inclusive)"
        />
        <span style={{ color: 'var(--text-muted)' }}>→</span>
        <input
          type="date"
          style={{ width: 'auto' }}
          value={toDate}
          onChange={(e) => { setToDate(e.target.value); setPage(0); }}
          title="To date (inclusive)"
        />
        {(fromDate || toDate) && (
          <button className="btn btn-sm btn-outline" onClick={() => { setFromDate(''); setToDate(''); setPage(0); }}>Clear dates</button>
        )}
      </div>

      {!items ? <Spinner /> : (
        <>
          <div className="table-container">
            <table>
              <thead><tr><th>Severity</th><th>Source</th><th>Category</th><th>Message</th><th>Correlation ID</th><th>Time</th><th>Status</th><th></th></tr></thead>
              <tbody>
                {items.length === 0 ? (
                  <tr><td colSpan={8} className="text-muted" style={{ textAlign: 'center', padding: 32 }}>No error events found</td></tr>
                ) : items.map((e) => {
                  const st = e.status || (e.isResolved ? 'Fixed' : 'Open');
                  return (
                    <tr key={e.id}>
                      <td>{sevBadge(e.severity)}</td>
                      <td>{esc(e.source)}</td>
                      <td>{esc(e.category)}</td>
                      <td style={{ maxWidth: 300, overflow: 'hidden', textOverflow: 'ellipsis', whiteSpace: 'nowrap' }} title={esc(e.message)}>{esc(e.message)}</td>
                      <td>{e.correlationId ? <code style={{ fontSize: 10 }}>{esc(e.correlationId.slice(0, 12))}...</code> : '-'}</td>
                      <td>{local(e.createdAt)}</td>
                      <td>
                        {st === 'Fixed' ? (
                          <Badge className="badge-green" >Fixed</Badge>
                        ) : (
                          <button className="btn btn-sm btn-outline" onClick={() => void markFixed(e.id)}>Mark as Fixed</button>
                        )}
                      </td>
                      <td><button className="btn btn-sm btn-outline" onClick={() => setDetailId(e.id)}>View</button></td>
                    </tr>
                  );
                })}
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

      {detailId && <ErrorEventDetailModal id={detailId} onClose={() => setDetailId(null)} onFixed={load} />}
    </div>
  );
}

function ErrorEventDetailModal({ id, onClose, onFixed }: { id: string; onClose: () => void; onFixed: () => void }) {
  const [e, setE] = useState<ErrorEvent | null>(null);

  useEffect(() => {
    void (async () => {
      try {
        const ev = await api.get<ErrorEvent>(`/error-events/${id}`);
        setE(ev);
      } catch {
        toast('Failed to load error event', 'error');
      }
    })();
  }, [id]);

  if (!e) return <Modal title="Error Event" onClose={onClose}><Spinner /></Modal>;

  const row = (label: string, value?: React.ReactNode) => (
    <div style={{ display: 'flex', gap: 14, padding: '5px 0', fontSize: 13 }}>
      <div style={{ flex: '0 0 140px', color: 'var(--text-muted)', fontWeight: 600 }}>{label}</div>
      <div style={{ flex: 1, wordBreak: 'break-word' }}>{value ?? '-'}</div>
    </div>
  );

  return (
    <Modal title="Error Event Details" onClose={onClose} width={680}>
      {row('Severity', sevBadge(e.severity))}
      {row('Source', esc(e.source))}
      {row('Category', esc(e.category))}
      {row('Message', <span style={{ whiteSpace: 'pre-wrap' }}>{esc(e.message)}</span>)}
      {row('Exception Type', esc(e.exceptionType || ''))}
      {row('Correlation ID', e.correlationId ? <code style={{ fontSize: 11 }}>{esc(e.correlationId)}</code> : '-')}
      {row('User ID', e.userId ? <code style={{ fontSize: 11 }}>{esc(e.userId)}</code> : '-')}
      {row('Time', local(e.createdAt))}
      {row('Status', e.status || (e.isResolved ? 'Fixed' : 'Open'))}
      {e.resolutionNote && row('Resolution Note', esc(e.resolutionNote))}
      {e.stackTrace && (
        <div style={{ marginTop: 8 }}>
          <div style={{ fontWeight: 600, fontSize: 12 }}>Stack Trace</div>
          <pre style={{ whiteSpace: 'pre-wrap', wordBreak: 'break-word', background: 'var(--bg-alt)', padding: 10, borderRadius: 8, fontSize: 11, maxHeight: 240, overflow: 'auto' }}>
            {esc(e.stackTrace)}
          </pre>
        </div>
      )}
      <div className="modal-actions">
        {(e.status || (e.isResolved ? 'Fixed' : 'Open')) !== 'Fixed' && (
          <button
            className="btn btn-primary"
            onClick={() => {
              const note = window.prompt('Confirm the fix — optionally add a resolution note:');
              if (note === null) return;
              void (async () => {
                try {
                  await api.post(`/error-events/${e.id}/status`, { status: 'Fixed', note: note.trim() || null });
                  toast('Error event marked as fixed', 'success');
                  onClose();
                  void onFixed();
                } catch {
                  toast('Failed to update error event', 'error');
                }
              })();
            }}
          >
            Mark as Fixed
          </button>
        )}
        <button className="btn btn-outline" onClick={onClose}>Close</button>
      </div>
    </Modal>
  );
}