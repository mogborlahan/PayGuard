// PayGuard Admin — dashboard (A4): stat cards from /dashboard, /dashboard/sla
// and /error-events/trends, plus the degraded-dependencies section.

import { useEffect, useState } from 'react';
import { api } from '../lib/api';
import { money } from '../lib/format';
import type { DashboardMetrics, DashboardTrendResult, ErrorTrends } from '../lib/types';
import { Spinner, toast } from '../components/ui';
import TrendChart from '../components/TrendChart';

const TREND_RANGES = [7, 30, 90] as const;

interface DegradedDep {
  name?: string;
  healthy?: boolean;
  status?: string;
}

// Row of GET /error-events/time-to-fix (per-triage-group time-to-fix stats).
interface TimeToFixGroup {
  group: string;
  avgTimeToFixHours: number | null;
  fixedCount: number;
  openCount: number;
}

// <1h → minutes, <48h → hours, else days.
function formatTimeToFix(hours: number | null): string {
  if (hours == null || !isFinite(hours)) return '—';
  if (hours < 1) return `${Math.max(1, Math.round(hours * 60))}m`;
  if (hours < 48) return `${Math.round(hours * 10) / 10}h`;
  return `${Math.round((hours / 24) * 10) / 10}d`;
}

// Result of GET /audit-logs/verify-chain (AuditChainVerificationResult).
interface ChainStatus {
  isValid: boolean;
  totalRecords: number;
  verifiedRecords: number;
  mismatchedRecords: number;
}

export default function Dashboard({
  onOpenDisputes,
  onOpenAudit,
  onOpenErrors,
  onOpenUsers,
  onOpenTransactions,
}: {
  onOpenDisputes: () => void;
  onOpenAudit: () => void;
  onOpenErrors?: () => void;
  onOpenUsers: () => void;
  onOpenTransactions: () => void;
}) {
  const [metrics, setMetrics] = useState<DashboardMetrics | null>(null);
  const [errorTrends, setErrorTrends] = useState<ErrorTrends | null>(null);
  const [timeToFix, setTimeToFix] = useState<TimeToFixGroup[]>([]);
  const [degraded, setDegraded] = useState<DegradedDep[]>([]);
  const [chain, setChain] = useState<ChainStatus | null>(null);
  const [trends, setTrends] = useState<DashboardTrendResult[] | null>(null);
  const [trendDays, setTrendDays] = useState<number>(30);

  useEffect(() => {
    void (async () => {
      try {
        const [m, et, ttf] = await Promise.all([
          api.get<DashboardMetrics>('/dashboard'),
          api.get<ErrorTrends>('/error-events/trends?days=30'),
          api.get<{ groups: TimeToFixGroup[] }>('/error-events/time-to-fix'),
        ]);
        setMetrics(m);
        setErrorTrends(et);
        setTimeToFix(ttf?.groups ?? []);
      } catch {
        toast('Failed to load dashboard', 'error');
      }
      try {
        const d = await api.get<{ degraded?: DegradedDep[]; dependencies?: DegradedDep[] }>('/dashboard/degraded-dependencies');
        setDegraded(d?.degraded || d?.dependencies || []);
      } catch {
        /* degraded section is best-effort */
      }
      try {
        // Verifies the full hash chain server-side; requires the AuditView permission,
        // so the card is silently absent for operators without audit access.
        setChain(await api.get<ChainStatus>('/audit-logs/verify-chain'));
      } catch {
        /* chain card is best-effort */
      }
      try {
        setTrends(await api.get<DashboardTrendResult[]>('/dashboard/trends?days=90'));
      } catch {
        /* trend chart is best-effort */
      }
    })();
  }, []);

  if (!metrics) return <Spinner />;

  const dailyTrend = trends?.find((item) => item.period === 'daily')?.data ?? [];

  const stat = (label: string, value: React.ReactNode, sub?: string, color = 'blue', onClick?: () => void) => {
    const content = (
      <>
        <div className="stat-label">{label}</div>
        <div className={`stat-value ${color}`}>{value}</div>
        {sub && <div className="stat-sub">{sub}</div>}
      </>
    );
    if (onClick) {
      return (
        <button type="button" className="stat-card stat-card--clickable" onClick={onClick}>
          {content}
        </button>
      );
    }
    return <div className="stat-card">{content}</div>;
  };

  return (
    <div>
      <div className="section-header">
        <h2>Dashboard Overview</h2>
        <p className="section-subtitle">Platform health, volume and open work.</p>
      </div>
      <div className="stats-grid">
        {stat('Total Users', metrics.totalUsers, `${metrics.activeUsers} active`, 'blue', onOpenUsers)}
        {stat('Active Users', metrics.activeUsers, 'Active in last 30 days', 'green')}
        {stat('Transactions', metrics.totalTransactions, `${metrics.completedTransactions} completed`, 'purple', onOpenTransactions)}
        {stat('Active Disputes', metrics.activeDisputes, 'Open & under review', 'red', onOpenDisputes)}
        {stat('Unresolved Errors', errorTrends?.unresolvedCount ?? '—', errorTrends ? `of ${errorTrends.totalErrors ?? 0} events · last 30d` : 'No trend data', 'red', onOpenErrors)}
        {stat('Pending KYC', metrics.pendingKycReviews, 'Awaiting review', 'yellow')}
        {stat('Escrow Volume', money(metrics.totalEscrowVolume), 'Funded & held in escrow', 'green')}
        {stat('Pending Escrow', money(metrics.pendingEscrowVolume), 'Created, awaiting funding', 'yellow')}
        {stat('Platform Fees (2%)', money(metrics.platformRevenue), 'Total fees collected', 'purple')}
        {stat('Successful Payments', `${metrics.successfulPayments} / ${metrics.totalPayments}`, 'Payment success rate', 'green')}
        {metrics.averageSettlementVelocityHours !== undefined && metrics.averageSettlementVelocityHours !== null && (
          stat('Avg Lifecycle', `${Number(metrics.averageSettlementVelocityHours).toFixed(1)}h`, 'Creation to settlement',
            metrics.averageSettlementVelocityHours < 24 ? 'green' : metrics.averageSettlementVelocityHours < 72 ? 'yellow' : 'red')
        )}
        {stat('Active Sessions', metrics.activeSessions ?? 0, 'Live sessions passing the session check', 'blue')}
        {chain && stat(
          'Audit Chain',
          chain.isValid ? `${chain.verifiedRecords} / ${chain.totalRecords}` : `${chain.mismatchedRecords} mismatched`,
          chain.isValid ? 'Hash-chain verified — no tampering detected' : `of ${chain.totalRecords} records — investigate immediately`,
          chain.isValid ? 'green' : 'red',
          onOpenAudit,
        )}
        {metrics.pendingPayouts !== undefined && metrics.pendingPayouts > 0 && (
          stat('Pending Payouts', metrics.pendingPayouts, `${money(metrics.pendingPayoutVolume)} in flight`, 'yellow')
        )}
      </div>
      {dailyTrend.length > 0 && (
        <div className="chart-container">
          <div className="chart-header">
            <div>
              <h3 style={{ margin: 0 }}>Platform Trend</h3>
              <p className="chart-subtitle">
                Daily transactions, new users and disputes · last {trendDays} days
              </p>
            </div>
            <div className="chart-tabs" role="group" aria-label="Trend range">
              {TREND_RANGES.map((range) => (
                <button
                  key={range}
                  type="button"
                  className={`chart-tab ${trendDays === range ? 'active' : ''}`}
                  aria-pressed={trendDays === range}
                  onClick={() => setTrendDays(range)}
                >
                  {range}d
                </button>
              ))}
            </div>
          </div>
          <TrendChart points={dailyTrend} days={trendDays} />
        </div>
      )}
      {timeToFix.length > 0 && (
        <div className="section-header" style={{ marginTop: 8 }}>
          <h2>Time to Fix by Priority Group</h2>
          <p className="section-subtitle">
            Average of (FixedAt − CreatedAt) over resolved events · groups per docs/operations/ERROR_EVENTS_TRIAGE.md · click a row for open events.
          </p>
        </div>
      )}
      {timeToFix.length > 0 && (
        <div className="table-container">
          <table>
            <thead><tr><th>Group</th><th>Avg Time to Fix</th><th>Fixed</th><th>Open</th></tr></thead>
            <tbody>
              {timeToFix.map((g) => (
                <tr key={g.group} style={{ cursor: g.openCount > 0 ? 'pointer' : 'default' }}
                    onClick={g.openCount > 0 ? onOpenErrors : undefined}
                    title={g.openCount > 0 ? 'Open error events' : undefined}>
                  <td><strong>{g.group}</strong></td>
                  <td className={`stat-value ${g.avgTimeToFixHours == null ? '' : g.avgTimeToFixHours < 24 ? 'green' : g.avgTimeToFixHours < 168 ? 'yellow' : 'red'}`}
                      style={{ fontSize: 15 }}>
                    {formatTimeToFix(g.avgTimeToFixHours)}
                  </td>
                  <td>{g.fixedCount}</td>
                  <td className={g.openCount > 0 ? 'stat-value red' : ''} style={{ fontSize: 15 }}>{g.openCount}</td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {degraded.length > 0 && (
        <div className="degraded-box">
          <div style={{ fontWeight: 700, fontSize: 12, color: '#ef4444', marginBottom: 6 }}>
            ⚠ Degraded dependencies — in fallback state
          </div>
          {degraded.map((d, i) => (
            <div key={i} style={{ fontSize: 12.5, padding: '2px 0' }}>
              • {d.name || d.status || 'Unknown dependency'} — {d.healthy === false ? 'unhealthy' : d.status || 'degraded'}
            </div>
          ))}
        </div>
      )}
    </div>
  );
}