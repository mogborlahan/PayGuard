// PayGuard Admin — formatting + status helpers (parity with admin.js).

export const DISPUTE_STATUS: Record<string, string> = {
  Open: 'Open',
  UnderReview: 'Under review',
  Escalated: 'Escalated',
  Resolved: 'Resolved',
  Dismissed: 'Dismissed',
  Finalized: 'Finalized',
};

export const RESOLUTION_LABELS: Record<number, string> = {
  1: 'Full award',
  2: 'Split award',
  3: 'Refund',
  4: 'Release to seller',
};

export const SEVERITY_LABELS: Record<number, string> = {
  0: 'Low',
  1: 'Medium',
  2: 'High',
  3: 'Critical',
};

export const FAULT_LABELS: Record<number, string> = {
  1: 'Buyer',
  2: 'Seller',
  3: 'Both',
  4: 'Neither',
};

export const RULE_RUBRIC = [
  { key: 'evidence', label: 'Evidence completeness' },
  { key: 'timeline', label: 'Timeline & delivery' },
  { key: 'communication', label: 'Communication quality' },
  { key: 'goodFaith', label: 'Good-faith effort' },
  { key: 'terms', label: 'Agreed terms' },
];

export function moneyValue(n?: number | null): string {
  if (n === undefined || n === null || Number.isNaN(Number(n))) return '0.00';
  return Number(n).toLocaleString(undefined, {
    minimumFractionDigits: 2,
    maximumFractionDigits: 2,
  });
}

export function money(n?: number | null, currency = 'NGN'): string {
  if (n === undefined || n === null || Number.isNaN(Number(n))) return `${currency} 0`;
  return `${currency} ${moneyValue(n)}`;
}

export function shortId(id?: string | null): string {
  return id && id.length > 8 ? id.slice(0, 8) : id || '-';
}

export function disputeAge(iso?: string): string {
  if (!iso) return '';
  const ms = Date.now() - new Date(iso).getTime();
  if (ms < 0) return 'now';
  const mins = Math.floor(ms / 60000);
  if (mins < 1) return 'just now';
  if (mins < 60) return `${mins}m ago`;
  const hrs = Math.floor(mins / 60);
  if (hrs < 24) return `${hrs}h ago`;
  const days = Math.floor(hrs / 24);
  return `${days}d ago`;
}

export function local(iso?: string): string {
  return iso ? new Date(iso).toLocaleString() : '';
}

export function isActiveStatus(status: string): boolean {
  return status === 'Open' || status === 'UnderReview' || status === 'Escalated';
}

export function isTerminalStatus(status: string): boolean {
  return status === 'Resolved' || status === 'Dismissed' || status === 'Finalized';
}

export function statusBadgeClass(status: string): string {
  switch (status) {
    case 'Open': return 'badge-green';
    case 'UnderReview': return 'badge-yellow';
    case 'Escalated': return 'badge-purple';
    case 'Resolved': return 'badge-blue';
    case 'Dismissed': return 'badge-gray';
    case 'Finalized': return 'badge-blue';
    default: return 'badge-gray';
  }
}

export function appEnv(): string {
  return (window as unknown as { APP_ENV?: string }).APP_ENV || 'Development';
}

export function hubBaseUrl(): string {
  const pg = (window as unknown as { PG_WEB_ORIGIN?: string }).PG_WEB_ORIGIN;
  if (pg) return pg.replace(/\/+$/, '');
  const isLocal = location.hostname === 'localhost' || location.hostname === '127.0.0.1';
  if (isLocal && (location.port === '5002' || location.port === '5173')) {
    return `${location.protocol}//${location.hostname}:5001`;
  }
  return location.origin;
}

export function esc(s?: string | null): string {
  if (s === undefined || s === null) return '';
  return String(s)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#39;');
}