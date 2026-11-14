// PayGuard Admin — login page (A2).

import { useState, type FormEvent } from 'react';
import { login } from '../lib/auth';
import type { LoginResponse } from '../lib/auth';

export default function Login({ onLogin }: { onLogin: (res: LoginResponse) => void }) {
  const [email, setEmail] = useState('');
  const [password, setPassword] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit(e: FormEvent) {
    e.preventDefault();
    setBusy(true);
    setError(null);
    try {
      const res = await login(email, password);
      onLogin(res);
    } catch (err) {
      setError(err instanceof Error ? err.message : 'What happened: Sign-in failed.\nWhy it happened: The admin credentials were not accepted.\nAction: Check your email and password, then try again.');
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="login-page">
      <div className="login-card">
        <div className="logo"><img className="logo-icon" src="favicon.svg" width={40} height={40} alt="" /></div>
        <h1 className="brand-word" style={{ textAlign: 'center' }}>payguard <small>admin</small></h1>
        <p className="subtitle">Sign in to manage the platform</p>
        <form onSubmit={submit}>
          <div className="form-group">
            <label>Email</label>
            <input
              type="email"
              required
              placeholder="admin@payguard.com"
              value={email}
              onChange={(e) => setEmail(e.target.value)}
            />
          </div>
          <div className="form-group">
            <label>Password</label>
            <input
              type="password"
              required
              placeholder="Enter your password"
              value={password}
              onChange={(e) => setPassword(e.target.value)}
            />
          </div>
          {error && <p className="form-error">{error}</p>}
          <button type="submit" className="btn btn-primary btn-full" disabled={busy}>
            {busy ? 'Signing in…' : 'Sign In'}
          </button>
        </form>
      </div>
    </div>
  );
}