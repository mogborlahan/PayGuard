# G8b — `escrow_app_role` Production Swap Runbook

**Status:** Script + this runbook shipped (2026-09-04). Execution is a production
SQL/secrets change — run it during a maintenance window, not in a migration.

**Goal:** the application connects to Postgres as a least-privilege role that can
`SELECT`/`INSERT`/`UPDATE` business tables but never `DELETE`/DDL — so a compromised
app credential cannot drop or mutate the append-only ledger/approval tables even by
accident. The append-only triggers (`escrow.prevent_mutation`,
`dispute.prevent_mutation`) already block `UPDATE`/`DELETE` on those tables
regardless of role; this swap is defence-in-depth on top of the triggers.

## Prerequisites

- `scripts/escrow-app-role.sql` (role + grants — already committed)
- `scripts/admin-audit-append-only.sql` (INSERT-only on `admin.audit_logs` for the
  app role — committed with this round)
- Access to the deployment secrets store (`.env` / GitHub environment secrets /
  your secrets manager) and the DB owner/superuser connection.

## Steps

1. **Back up** the database (or at least snapshot the roles/grants):
   `pg_dump --roles-only -d payguard > /tmp/payguard-roles-backup.sql`

2. **Create the role + grants** as the DB owner:
   ```bash
   psql -U <owner> -d payguard -v ON_ERROR_STOP=1 -f scripts/escrow-app-role.sql
   ```
   The script is idempotent (guarded `CREATE ROLE`); re-runs are safe.

3. **Rotate the password** to a strong, unique secret:
   ```bash
   psql -U <owner> -d payguard -c "ALTER ROLE escrow_app_role PASSWORD '<STRONG>'"
   ```
   Never keep the script's `CHANGE_ME_STRONG_PASSWORD` placeholder.

4. **Append-only hardening for the audit mirror** (new this round):
   ```bash
   psql -U <owner> -d payguard -v ON_ERROR_STOP=1 -f scripts/admin-audit-append-only.sql
   ```

5. **Point the app at the role** — set in the deployment secrets:
   ```
   ConnectionStrings__Default=Host=...;Database=payguard;Username=escrow_app_role;Password=<STRONG>;SSL Mode=VerifyFull
   ```
   Keep a **separate ops/migration connection string** on the owner role for EF
   migrations and scaffolding — the app role intentionally cannot run DDL.

6. **Rolling-restart** the API containers so all instances pick up the new
   connection string (`docker compose up -d --no-deps payguard-web payguard-admin-api`
   or your orchestrator's rolling update).

7. **Verify** — run the sanity checks as the app role:
   ```sql
   -- No DELETE/UPDATE anywhere the app works:
   SELECT has_table_privilege('escrow_app_role', 'escrow.ledger_entries', 'DELETE');   -- false
   SELECT has_table_privilege('escrow_app_role', 'escrow.ledger_entries', 'UPDATE');  -- true
   SELECT has_table_privilege('escrow_app_role', 'dispute.dispute_resolution_approvals', 'DELETE'); -- false
   SELECT has_table_privilege('escrow_app_role', 'admin.audit_logs', 'UPDATE');       -- false (admin-audit script)
   SELECT has_table_privilege('escrow_app_role', 'admin.audit_logs', 'INSERT');       -- true
   ```
   ```bash
   psql "postgres://escrow_app_role:<STRONG>@<host>/payguard" \
     -c "DELETE FROM escrow.ledger_entries LIMIT 1;"          # must fail (permission denied)
   psql "postgres://escrow_app_role:<STRONG>@<host>/payguard" \
     -c "DELETE FROM escrow.pending_payment_operations;"      # must fail
   ```
   Then exercise one real flow end-to-end (open a dispute, post an evidence upload,
   send a chat message) and confirm writes still succeed.

## Rollback

- Point `ConnectionStrings__Default` back at the owner role and rolling-restart.
- The role + grants are additive and harmless to leave in place.

## Notes

- **Migrations stay on the owner role.** The app role must never receive
  `CREATE`/`ALTER`/`DROP` privileges; `ALTER DEFAULT PRIVILEGES` in the script
  only affects objects the app role itself creates (none).
- The **immutable source of truth remains immudb** — this script hardens the
  Postgres mirror, not the immudb write path (already append-only by design).
- Audit role hardening (`scripts/admin-audit-append-only.sql`) can be run at any
  time, before or after the main swap.