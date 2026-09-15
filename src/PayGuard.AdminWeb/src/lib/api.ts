// API client (used from A2 onward: auth, disputes, rulings, ...).
//
// In dev the Vite proxy forwards /api to the AdminApi (:5002); in the served
// build the AdminApi itself is same-origin, so requests are relative either way.
// Requests are authenticated with the session token from auth.ts (same key as
// the vanilla SPA).

import { getToken, setToken } from './auth';

// Session revocation / expiry signal. Emitted when an authed call returns 401 so
// the app can drop the token and show the login screen (parity with the vanilla
// SPA, which clears the session and re-renders login on any 401).
export const AUTH_EXPIRED_EVENT = 'pg:auth-expired';

export const apiBase = '/api/v1/admin';

export class ApiError extends Error {
  readonly status: number;
  readonly payload: unknown;

  constructor(status: number, message: string, payload: unknown) {
    super(message);
    this.status = status;
    this.payload = payload;
  }
}

export async function apiFetch<T>(
  path: string,
  init: RequestInit = {},
): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  if (init.body !== undefined && !headers.has('Content-Type')) {
    headers.set('Content-Type', 'application/json');
  }
  const token = getToken();
  if (token) headers.set('Authorization', `Bearer ${token}`);

  const res = await fetch(`${apiBase}${path}`, { ...init, headers });
  if (res.status === 204) return undefined as T;
  if (res.status === 401 && token) {
    // Session revoked or expired — force re-login (do not clobber a fresh token
    // that may have been written by a concurrent login; re-check before clearing).
    if (getToken() === token) {
      setToken(null);
      window.dispatchEvent(new Event(AUTH_EXPIRED_EVENT));
    }
    throw new ApiError(401, 'Session expired or revoked — please sign in again.', null);
  }
  if (!res.ok) {
    let message = `Request failed (${res.status})`;
    let payload: unknown = null;
    try {
      payload = await res.json();
      const p = payload as { message?: string };
      if (p?.message) message = p.message;
    } catch {
      /* non-JSON error body */
    }
    throw new ApiError(res.status, message, payload);
  }
  return (await res.json()) as T;
}

export const api = {
  get: <T>(path: string) => apiFetch<T>(path),
  post: <T>(path: string, body?: unknown) =>
    apiFetch<T>(path, { method: 'POST', body: body !== undefined ? JSON.stringify(body) : undefined }),
  put: <T>(path: string, body?: unknown) =>
    apiFetch<T>(path, { method: 'PUT', body: body !== undefined ? JSON.stringify(body) : undefined }),
  del: <T>(path: string, body?: unknown) =>
    apiFetch<T>(path, { method: 'DELETE', body: body !== undefined ? JSON.stringify(body) : undefined }),
};