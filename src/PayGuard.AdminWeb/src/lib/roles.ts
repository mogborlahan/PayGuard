// Admin role catalogue.
//
// The list of grantable admin roles lives on the server (RolePermissions.AssignableRoles, exposed
// at GET /api/v1/admin/meta/roles) because it is derived from the permission model. The portal used
// to keep its own hardcoded copy, and that copy drifted: it offered "ComplianceOfficer" — a role
// nothing seeds and nothing grants permissions to — and omitted FraudAnalyst.
//
// The fallback keeps the Teams page usable if the request fails; it is deliberately the same set,
// so a failure degrades to "possibly stale" rather than "wrong".

import { api } from './api';

export const FALLBACK_ADMIN_ROLES = [
  'Admin',
  'Auditor',
  'ConfigApprover',
  'FraudAnalyst',
  'SuperAdmin',
  'SupportAgent',
  'Viewer',
];

let cached: string[] | null = null;

/** Fetches the grantable roles once per session. Never throws. */
export async function loadAssignableRoles(): Promise<string[]> {
  if (cached) return cached;
  try {
    const res = await api.get<{ roles: string[] }>('/meta/roles');
    if (res?.roles?.length) {
      cached = res.roles;
      return cached;
    }
  } catch {
    // Fall through to the local copy.
  }
  return FALLBACK_ADMIN_ROLES;
}

/** The roles known so far — the server list once loaded, the local copy before that. */
export function assignableRoles(): string[] {
  return cached ?? FALLBACK_ADMIN_ROLES;
}
