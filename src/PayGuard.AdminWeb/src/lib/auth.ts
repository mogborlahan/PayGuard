// PayGuard Admin — auth: login, verify, token storage.
// Shares the same sessionStorage key as the vanilla SPA so a session survives
// switching between the two (they are the same app behind the same /admin URL).

import type { AdminUser } from './types';

const TOKEN_KEY = 'pg_admin_token';

export interface LoginResponse {
  accessToken: string;
  userId: string;
  roles: string[];
  mustChangePassword?: boolean;
}

export function getToken(): string | null {
  return sessionStorage.getItem(TOKEN_KEY);
}

export function setToken(token: string | null): void {
  if (token) sessionStorage.setItem(TOKEN_KEY, token);
  else sessionStorage.removeItem(TOKEN_KEY);
}

export async function login(loginId: string, password: string): Promise<LoginResponse> {
  const res = await fetch('/api/v1/admin/auth/login', {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ login: loginId, password }),
  });
  if (!res.ok) {
    let message = 'Invalid credentials or not authorized';
    try {
      const err = (await res.json()) as { message?: string; error?: string };
      message = err.message || err.error || message;
    } catch {
      /* non-JSON body */
    }
    throw new Error(message);
  }
  return (await res.json()) as LoginResponse;
}

export async function verifyToken(): Promise<AdminUser | null> {
  const token = getToken();
  if (!token) return null;
  const res = await fetch('/api/v1/admin/auth/verify', {
    method: 'POST',
    headers: {
      'Content-Type': 'application/json',
      Authorization: `Bearer ${token}`,
    },
  });
  if (!res.ok) return null;
  const body = (await res.json()) as AdminUser;
  return {
    adminId: body.adminId,
    roles: body.roles,
    mustChangePassword: body.mustChangePassword,
    name: body.name,
  };
}