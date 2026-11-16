# Production operations

## Database migrations

Production API containers do not apply EF migrations at startup. Run the migration job during deployment, verify its exit code, then start or roll the APIs:

```bash
export CONNECTIONSTRINGS__DEFAULT='...'
dotnet ef database update --project src/PayGuard.Admin --startup-project src/PayGuard.AuditWorker
```

Alternatively run the worker with `Database__ApplyMigrationsOnStartup=true` as a one-shot migration job, then restart it with the normal worker command. Never enable startup migrations on multiple API replicas.

The `AdminDbContext` migration chain is `InitialCreate` → `AddConfigGovernance` → `AddImmutableAuditOutbox` → `AddImmutableAuditWorkerHeartbeat` → `AddP2AdminSchema`. `AddP2AdminSchema` is deliberately idempotent (`IF NOT EXISTS` DDL plus a guarded identity conversion for `immutable_audit_worker_heartbeat.Id`) so it also applies to databases already shaped by the AdminApi bootstrap. The AdminApi's per-schema raw-SQL bootstrap remains as a self-healing fallback; the admin audit/schema objects are defined in migrations.

The Identity migration `HmacNinHashing` drops the encrypted `NinNumber` column and clears legacy plain-SHA-256 `NinHash` values, because they cannot be re-keyed without the original NIN. New registrations store only the deterministic HMAC-SHA256 hash. Run this migration with `NIN_HMAC_SECRET` already configured.

Add `scripts/validate-production-config.py` to the deploy pipeline — it fails on placeholder secrets, a non-64-hex `PiiEncryption__Key`, a `NIN_HMAC_SECRET` shorter than 32 characters, an in-memory `EventBus__Mode`, or `Database__ApplyMigrationsOnStartup=true` on API containers.

## Immutable audit worker

Run `payguard-audit-worker` independently from both APIs. Monitor its container restart count and the `admin.immutable_audit_worker_heartbeat` row. A stale `LastSeenAtUtc` or increasing `FailedCount` requires investigation of PostgreSQL and immudb connectivity. Read-only verification queries are in `scripts/verify-audit-outbox.sql` (outbox backlog/delivery) and `scripts/verify-audit-worker-claims.sql` (SKIP LOCKED claim correctness).

## Local container networking (Windows/WSL2)

- Image pulls failing with `no such host` for `mcr.microsoft.com`/`docker.io` are a DNS/IPv6 issue, not an outage: pin `"dns": ["8.8.8.8"]` in `~/.docker/daemon.json` and disable IPv6 in WSL2 via `[wsl2] kernelCommandLine = ipv6.disable=1` in `C:\Users\<you>\.wslconfig`.
- The `adminer:latest` image binds IPv6 by default; override its command to `php -S 0.0.0.0:8080` (see `docker-compose.yml`) or it will crash-loop when IPv6 is disabled.

## RabbitMQ

Production uses `EventBus:Mode=rabbitmq` (the default). The in-memory bus is permitted only for development/tests and must not be selected in production. RabbitMQ connection failure is intentionally fatal so the API does not accept requests while durable domain events cannot be published.

## Redis

Redis is a required dependency for sessions, token revocation, rate limiting, and SignalR scale-out. Redis failures make readiness unhealthy; do not route production traffic to an instance whose readiness endpoint reports Redis unhealthy.
