// PayGuard Admin — sidebar layout + env banner (A3). Nav mirrors the vanilla
// renderSidebar() groups; every section now has a React view (A12 complete).

import type { ReactNode } from 'react';
import { appEnv } from '../lib/format';
import { Icon } from '../lib/icons';
import type { AdminUser } from '../lib/types';

export type ViewId =
  | 'dashboard'
  | 'disputes'
  | 'paymentops'
  | 'audit'
  | 'errorevents'
  | 'config'
  | 'breakglass'
  | 'transactions'
  | 'kyc'
  | 'payments'
  | 'appusers'
  | 'sessions'
  | 'lockdown'
  | 'adapters'
  | 'teams'
  | 'approvals'
  | 'rules'
  | 'kyb'
  | 'mock';

interface NavItem {
  id: ViewId;
  label: string;
  icon: string;
  ported: boolean;
}

const MAIN_NAV: NavItem[] = [
  { id: 'dashboard', label: 'Dashboard', icon: 'dashboard', ported: true },
  { id: 'transactions', label: 'Transactions', icon: 'transactions', ported: true },
  { id: 'kyc', label: 'KYC Reviews', icon: 'kyc', ported: true },
  { id: 'disputes', label: 'Disputes', icon: 'disputes', ported: true },
  { id: 'payments', label: 'Payments', icon: 'payments', ported: true },
  { id: 'paymentops', label: 'Payment Ops', icon: 'paymentops', ported: true },
  { id: 'kyb', label: 'KYB Threshold', icon: 'kyb', ported: true },
  { id: 'approvals', label: 'Approvals', icon: 'approvals', ported: true },
  { id: 'rules', label: 'Escrow Rules', icon: 'rules', ported: true },
];

const USER_NAV: NavItem[] = [
  { id: 'appusers', label: 'App Users', icon: 'appusers', ported: true },
  { id: 'sessions', label: 'Sessions', icon: 'sessions', ported: true },
];

const SETTINGS_NAV: NavItem[] = [
  { id: 'teams', label: 'Teams', icon: 'teams', ported: true },
  { id: 'mock', label: 'Mock Mode', icon: 'mock', ported: true },
  { id: 'lockdown', label: 'Lockdown', icon: 'lockdown', ported: true },
  { id: 'audit', label: 'Audit Logs', icon: 'audit', ported: true },
  { id: 'config', label: 'Configurations', icon: 'config', ported: true },
  { id: 'adapters', label: 'Adapters', icon: 'adapters', ported: true },
  { id: 'breakglass', label: 'Break-Glass', icon: 'breakglass', ported: true },
  { id: 'errorevents', label: 'Error Events', icon: 'errorevents', ported: true },
];

function envBanner(): { text: string; cls: string } {
  const env = appEnv();
  if (env === 'Production') return { text: '⚠️ PRODUCTION — LIVE FUNDS', cls: 'env-production' };
  if (env === 'Staging') return { text: '🟡 STAGING — TEST DATA ONLY', cls: 'env-staging' };
  return { text: '🟢 DEVELOPMENT', cls: 'env-development' };
}

function NavGroup({ title, items, view, onNav }: { title: string; items: NavItem[]; view: ViewId; onNav: (v: ViewId) => void }) {
  return (
    <>
      {title && <div className="sidebar-group-label">{title}</div>}
      {items.map((n) => (
        <button
          key={n.id}
          className={`sidebar-link ${view === n.id ? 'active' : ''}`}
          onClick={() => onNav(n.id)}
          title={n.ported ? '' : 'Port pending — opens the vanilla SPA section'}
        >
          <span className="icon"><Icon name={n.icon} /></span>
          {n.label}
          {!n.ported && <span className="nav-note">vanilla</span>}
        </button>
      ))}
    </>
  );
}

export default function Layout({
  user,
  view,
  onNav,
  onLogout,
  children,
}: {
  user: AdminUser;
  view: ViewId;
  onNav: (v: ViewId) => void;
  onLogout: () => void;
  children: ReactNode;
}) {
  const banner = envBanner();
  const isSenior = (user.roles || []).includes('SuperAdmin');

  return (
    <div className="app-shell">
      <aside className="sidebar">
        <div className={`env-banner ${banner.cls}`}>{banner.text}</div>
        <div className="sidebar-brand">
          <img className="logo-icon" src="favicon.svg" width={32} height={32} alt="" />
          <div>
            <div className="brand-word" style={{ fontWeight: 400, fontSize: 14 }}>payguard</div>
            <div style={{ fontSize: 10, opacity: 0.7 }}>Admin · React</div>
          </div>
        </div>
        <nav className="sidebar-nav">
          <NavGroup title="Main" items={MAIN_NAV} view={view} onNav={onNav} />
          <NavGroup title="Users" items={USER_NAV} view={view} onNav={onNav} />
          <NavGroup title="Settings" items={SETTINGS_NAV} view={view} onNav={onNav} />
        </nav>
        <div className="sidebar-footer">
          <div style={{ fontSize: 12 }}>
            <div style={{ fontWeight: 600 }}>{user.name || user.adminId?.slice(0, 8) || 'Admin'}</div>
            <div className="text-muted" style={{ fontSize: 11 }}>
              {isSenior ? 'SuperAdmin · senior tier' : (user.roles || []).join(', ') || 'Admin'}
            </div>
          </div>
          <button className="btn btn-sm btn-outline" onClick={onLogout}>Sign out</button>
        </div>
      </aside>
      <main className="main" id="mainContent">{children}</main>
    </div>
  );
}