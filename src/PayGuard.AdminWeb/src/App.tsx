// PayGuard Admin — React/TS admin (A-series).
//
// A2 auth shell (login + token + route guard) · A3 layout · A4 dashboard ·
// A5 disputes list · A6–A9 mediation workspace (context/parties/deadlines/risk
// flags, evidence verify, ruling dual-control, escalate/dismiss/assign/audit/
// settle-bond) · A10 SignalR live chat · A11 payment ops + reconciliation.
// A12: full parity — this React shell is the only admin UI served at /admin.

import { useCallback, useEffect, useState } from 'react';
import Layout, { type ViewId } from './components/Layout';
import { Toaster, toast } from './components/ui';
import { getToken, setToken, verifyToken, type LoginResponse } from './lib/auth';
import { AUTH_EXPIRED_EVENT } from './lib/api';
import Dashboard from './views/Dashboard';
import Disputes from './views/Disputes';
import DisputeWorkspace from './views/DisputeWorkspace';
import PaymentOps from './views/PaymentOps';
import Transactions from './views/Transactions';
import Kyc from './views/Kyc';
import Payments from './views/Payments';
import Kyb from './views/Kyb';
import Approvals from './views/Approvals';
import Rules from './views/Rules';
import AppUsers from './views/AppUsers';
import Sessions from './views/Sessions';
import Teams from './views/Teams';
import MockMode from './views/MockMode';
import Lockdown from './views/Lockdown';
import AuditLogs from './views/AuditLogs';
import Config from './views/Config';
import Adapters from './views/Adapters';
import BreakGlass from './views/BreakGlass';
import ErrorEvents from './views/ErrorEvents';
import Login from './views/Login';
import type { AdminUser } from './lib/types';

type AuthState =
  | { phase: 'loading' }
  | { phase: 'login' }
  | { phase: 'mustChange' }
  | { phase: 'ready'; user: AdminUser };

export default function App() {
  const [auth, setAuth] = useState<AuthState>({ phase: 'loading' });
  const [view, setView] = useState<ViewId>('dashboard');
  const [openDisputeId, setOpenDisputeId] = useState<string | null>(null);
  // Preloaded filter for the Audit Logs view — set by deep-links such as the
  // "View audit log" action on a user-deletion confirmation toast.
  const [auditInitialSearch, setAuditInitialSearch] = useState<string>('');

  useEffect(() => {
    void (async () => {
      if (!getToken()) { setAuth({ phase: 'login' }); return; }
      const user = await verifyToken();
      if (!user) { setToken(null); setAuth({ phase: 'login' }); return; }
      if (user.mustChangePassword) setAuth({ phase: 'mustChange' });
      else setAuth({ phase: 'ready', user });
    })();

    // Any authed call returning 401 (session revoked/expired) drops the session
    // and returns to the login screen — parity with the vanilla SPA.
    const onAuthExpired = () => {
      setOpenDisputeId(null);
      setAuth({ phase: 'login' });
      toast('Session expired or revoked — please sign in again.', 'error');
    };
    window.addEventListener(AUTH_EXPIRED_EVENT, onAuthExpired);
    return () => window.removeEventListener(AUTH_EXPIRED_EVENT, onAuthExpired);
  }, []);

  const handleLogin = useCallback((res: LoginResponse) => {
    setToken(res.accessToken);
    const user: AdminUser = { adminId: res.userId, roles: res.roles, mustChangePassword: res.mustChangePassword };
    setAuth(res.mustChangePassword ? { phase: 'mustChange' } : { phase: 'ready', user });
    if (res.mustChangePassword) toast('Please set a new password before continuing', 'warning');
    else toast('Logged in successfully', 'success');
  }, []);

  const handleLogout = useCallback(() => {
    setToken(null);
    setOpenDisputeId(null);
    setAuth({ phase: 'login' });
  }, []);

  if (auth.phase === 'loading') {
    return <div className="login-page"><div className="loading"><div className="spinner" /></div></div>;
  }
  if (auth.phase === 'login') return (<><Login onLogin={handleLogin} /><Toaster /></>);
  if (auth.phase === 'mustChange') return (<><ChangePassword onDone={() => setAuth({ phase: 'login' })} /><Toaster /></>);

  const user = auth.user;
  const isSenior = (user.roles || []).includes('SuperAdmin');

  const body = (() => {
    switch (view) {
      case 'dashboard': return <Dashboard onOpenDisputes={() => setView('disputes')} onOpenAudit={() => setView('audit')} onOpenErrors={() => setView('errorevents')} onOpenUsers={() => setView('appusers')} onOpenTransactions={() => setView('transactions')} />;
      case 'disputes': return <Disputes onOpen={setOpenDisputeId} />;
      case 'paymentops': return <PaymentOps />;
      case 'transactions': return <Transactions />;
      case 'kyc': return <Kyc onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }} />;
      case 'payments': return <Payments />;
      case 'kyb': return <Kyb />;
      case 'approvals': return <Approvals />;
      case 'rules': return <Rules />;
      case 'appusers': return <AppUsers isSenior={isSenior} onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }} />;
      case 'sessions': return <Sessions onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }} />;
      case 'teams': return <Teams isSenior={isSenior} onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }} />;
      case 'mock': return <MockMode />;
      // Lockdown view deep-links aspect toggles to lockdown.{aspect}. The global
      // lockdown endpoint (/lockdown/global) is API-only — no admin UI caller — and
      // its GlobalLockdown audit row (EntityId = lockdown.global) is reachable via
      // manual audit search.
      case 'lockdown': return <Lockdown onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }} />;
      case 'audit': return <AuditLogs key={auditInitialSearch} initialSearch={auditInitialSearch} />;
      case 'config': return <Config />;
      case 'adapters': return <Adapters />;
      case 'breakglass': return <BreakGlass onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }} />;
      case 'errorevents': return <ErrorEvents />;
      default: return <Dashboard onOpenDisputes={() => setView('disputes')} onOpenAudit={() => setView('audit')} onOpenErrors={() => setView('errorevents')} onOpenUsers={() => setView('appusers')} onOpenTransactions={() => setView('transactions')} />;
    }
  })();

  return (
    <>
      <Layout user={user} view={view} onNav={setView} onLogout={handleLogout}>
        {body}
      </Layout>
      {openDisputeId && (
        <DisputeWorkspace
          disputeId={openDisputeId}
          adminId={user.adminId}
          isSenior={isSenior}
          onClose={() => setOpenDisputeId(null)}
          onChanged={() => setView('disputes')}
          onOpenAudit={(s) => { setAuditInitialSearch(s); setView('audit'); }}
        />
      )}
      <Toaster />
    </>
  );
}

function ChangePassword({ onDone }: { onDone: () => void }) {
  const [current, setCurrent] = useState('');
  const [next, setNext] = useState('');
  const [confirm, setConfirm] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: React.FormEvent) {
    e.preventDefault();
    setError(null);
    // 12, matching the AdminApi's own check (AdminAuthController.ChangePassword) — an 8-character
    // rule here only produced a server rejection after the user had typed it twice.
    if (next.length < 12) { setError('New password must be at least 12 characters'); return; }
    if (next !== confirm) { setError('Passwords do not match'); return; }
    setBusy(true);
    try {
      const res = await fetch('/api/v1/admin/auth/change-password', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${getToken() || ''}` },
        body: JSON.stringify({ currentPassword: current, newPassword: next }),
      });
      if (!res.ok) throw new Error('Could not update password');
      setToken(null);
      toast('Password updated — please sign in with your new password', 'success');
      onDone();
    } catch {
      setError('Could not update password. Check your current password and try again.');
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login-page">
      <div className="login-card">
        <div className="logo"><img className="logo-icon" src="favicon.svg" width={40} height={40} alt="" /></div>
        <h1>Update Password</h1>
        <p className="subtitle">You must set a new password before continuing</p>
        <form onSubmit={submit}>
          <div className="form-group">
            <label>Current Password</label>
            <input type="password" required value={current} onChange={(e) => setCurrent(e.target.value)} />
          </div>
          <div className="form-group">
            <label>New Password</label>
            <input type="password" required minLength={8} autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} />
          </div>
          <div className="form-group">
            <label>Confirm New Password</label>
            <input type="password" required autoComplete="new-password" value={confirm} onChange={(e) => setConfirm(e.target.value)} />
          </div>
          {error && <p className="form-error">{error}</p>}
          <button type="submit" className="btn btn-primary btn-full" disabled={busy}>{busy ? 'Updating…' : 'Update Password'}</button>
        </form>
      </div>
    </div>
  );
}