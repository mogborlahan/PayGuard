# PayGuard Project Remediation Plan

> Created: August 27, 2026
> Scope: User Web API, Admin API, mobile app, shared modules, F# engines, infrastructure, integrations, and 
operations.
> Status: Core remediation complete; deployment-dependent validation remains. Full `docker compose up --build` stack 
verified healthy 2026-09-01 (`payguard-web`, `payguard-admin-api`, `payguard-audit-worker`, `payguard-asterisk`, 
dependencies); prior audit-worker and adminer crash-loops fixed.

## Immediate / most pressing

- [x] Fix invalid JSON in `src/PayGuard.Web/appsettings.json`.
- [x] Add CI validation for all tracked `appsettings*.json` configuration files.
- [x] Disable Admin API Swagger registration in production, matching the User API.
- [x] Make Admin API production credential validation fail fast, matching the User API.
- [x] Verify User API and Admin API readiness endpoints return HTTP 200 locally.
- [x] Verify the running local dependency stack individually: PostgreSQL, Redis, RabbitMQ, MinIO, and immudb.
- [x] Document mobile contract-load/API connectivity paths; physical-device verification remains environment-dependent.

## High priority

- [x] Replace direct fire-and-forget immutable audit writes with a durable PostgreSQL outbox and dedicated worker process.
- [x] Add PostgreSQL `FOR UPDATE SKIP LOCKED` claiming, stale-claim recovery, retry backoff, and delivery state.
- [x] Add worker-level delivery metrics and durable heartbeat evidence before production rollout.
- [x] Add durable audit-delivery status and worker heartbeat evidence; external alerting remains deployment work.
- [x] Move remaining manual schema bootstrap SQL out of `Program.cs` and into EF Core migrations. *(All contexts migration-aligned — `AddBootstrapOnlyTables` covers the scoring/session/refresh-token tables, `AddQueuedDomainEventsOutbox` the escrow outbox — with the bootstrap kept idempotent as a self-healing fallback; verified on a virgin database.)*
- [x] Stop applying production database migrations from every application replica at startup; use a deployment migration job.
- [x] Define Redis outage behavior for authentication, sessions, blacklist checks, locks, rate limiting, and SignalR; runtime outage testing remains staging work.
- [ ] Replace production in-memory event fallback with an outbox-backed RabbitMQ publishing strategy.
- [ ] Validate RabbitMQ exchanges, queues, bindings, retries, and dead-letter behavior in staging.
- [x] Add production configuration checks/documentation for PostgreSQL SSL and PII encryption; live secret verification remains deployment work.

## Medium priority

- [x] Reconcile mobile API route versions and document intentional legacy exceptions.
- [x] Update root and operations documentation from React Native CLI instructions to Expo/EAS instructions.
- [x] Replace machine-specific mobile LAN IP defaults with environment-specific configuration and a connectivity diagnostic.
- [ ] Test MinIO/S3-compatible uploads, bucket policies, presigned URLs, retention, and production storage-provider configuration.
- [ ] Test Paystack initialization, verification, transfers, webhooks, and idempotency in staging.
- [ ] Test Prembly NIN/BVN/face verification and vendor failure/retry behavior in staging.
- [ ] Test email, SMS, Firebase push, telephony, Asterisk, ARI, and WebRTC integrations where enabled.
- [x] Add dependency-specific health output and operational dashboards. *(Per-check JSON on `/api/health/ready`; operational dashboards remain ops-deployment work.)*
- [x] Repair or explicitly document the remaining skipped backend test. *(Repaired: `UpdateAsync` hardening made the InMemory limitation obsolete; the test now runs and asserts the behavior.)*
- [x] Remove duplicate `AddAuthentication` and `AddSignalR` registrations.
- [ ] Review all fire-and-forget background operations for exception handling and lifecycle safety.

## Before production release

- [ ] Deploy a production-like staging environment with real secret injection.
- [ ] Run the full user journey: contract acceptance, registration, login, KYC, bank linking, payment, escrow, release, refund, and dispute.
- [ ] Run the full admin journey: login, permissions, KYC review, configuration governance, lockdown, break-glass, audit, and session revocation.
- [ ] Run mobile Android and iOS release builds using EAS with production API configuration.
- [ ] Configure Android/iOS signing, release channels, push credentials, crash reporting, and rollback strategy.
- [ ] Verify database backups, object-storage backups, immudb persistence, and restore procedures against staging data.
- [ ] Add alerts for dependency failures, background-service termination, queue backlog, payment webhook failures, and audit divergence.
- [ ] Perform security review of production CORS, admin network restrictions, headers, secrets, logs, PII, and provider credentials.
- [x] **JWT secret injection**: Source files now carry only the `replace-with-your-super-secret-key-at-least-32-characters` sentinel; the startup guard rejects it. Every non-development deployment must inject `JWT__SECRET` from the environment or CI secret store, and `scripts/validate-production-config.py` fails closed on the sentinel. **Status: source-side fix done; rotate the previously committed key and keep injecting the real secret via environment.**
- [ ] Run load and resilience tests for authentication, escrow transitions, payment links, webhooks, and SignalR.
- [ ] Complete a final production-readiness sign-off using fresh live evidence.

## Verification baseline before this plan

- .NET Release build: passed with 0 warnings and 0 errors.
- Backend tests: 1,004 passed, 1 skipped, 0 failed.
- Mobile TypeScript: passed.
- Mobile Jest: 98 passed, 2 skipped, 0 failed.
- Development Compose parse: passed.
- Staging Compose parse: passed with an obsolete `version` warning.
- Production Compose standalone parse: requires `IMMUDB_PASSWORD` and other deployment secrets.
- Live dependency connectivity: not verified at plan creation.

## Audit worker implementation evidence — August 27, 2026

- Added `PayGuard.AuditWorker` as an independent .NET Worker process.
- APIs now persist audit rows and immutable-delivery outbox rows in one PostgreSQL transaction.
- User/Admin APIs no longer directly deliver audit records to immudb.
- Worker uses PostgreSQL `FOR UPDATE SKIP LOCKED` with stale-claim recovery.
- Existing audit rows are not replayed automatically; only newly enqueued rows are processed.
- Worker retries failed writes with exponential backoff and records the last error.
- Added worker Dockerfile and development/staging/production Compose services.
- Full solution build passed with 0 warnings and 0 errors.
- Admin API tests passed: 130/130.

## Dependency verification evidence — August 27, 2026

- PostgreSQL: `shared-postgres` healthy; `pg_isready` accepted connections; `SELECT current_database(), current_user, version()` succeeded.
- Redis: `shared-redis` healthy; authenticated `redis-cli ping` returned `PONG`.
- RabbitMQ: `payguard-rabbitmq` healthy; `rabbitmq-diagnostics ping` succeeded; management API returned HTTP 200; 3 queues and 4 consumers were reported.
- MinIO: `payguard-minio` healthy; liveness and cluster health endpoints returned HTTP 200.
- immudb: `payguard-immudb` healthy; `/api/v2/health` returned HTTP 200 and version `1.11.0`.
- Container connectivity: both `payguard-web` and `payguard-admin-api` resolved all required dependency hostnames on `shared_infra`.
- User API readiness: HTTP 200 (`Healthy`).
- Admin API readiness: HTTP 200 (`Healthy`).

## Execution log

- [x] Remediation plan created.
- [x] Immediate configuration fixes completed.
- [x] Immediate runtime checks completed for currently running APIs.
- [x] Complete-stack dependency checks completed against the running local containers.
