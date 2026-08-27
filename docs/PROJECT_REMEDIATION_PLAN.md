# PayGuard Project Remediation Plan

> Created: August 27, 2026
> Scope: User Web API, Admin API, mobile app, shared modules, F# engines, infrastructure, integrations, and operations.
> Status: Immediate remediation in progress.

## Immediate / most pressing

- [x] Fix invalid JSON in `src/PayGuard.Web/appsettings.json`.
- [x] Add CI validation for all tracked `appsettings*.json` configuration files.
- [x] Disable Admin API Swagger registration in production, matching the User API.
- [x] Make Admin API production credential validation fail fast, matching the User API.
- [x] Verify User API and Admin API readiness endpoints return HTTP 200 locally.
- [x] Verify the running local dependency stack individually: PostgreSQL, Redis, RabbitMQ, MinIO, and immudb.
- [ ] Verify the mobile contract-load path and Android emulator API connectivity after the API configuration changes.

## High priority

- [x] Replace direct fire-and-forget immutable audit writes with a durable PostgreSQL outbox and dedicated worker process.
- [x] Add PostgreSQL `FOR UPDATE SKIP LOCKED` claiming, stale-claim recovery, retry backoff, and delivery state.
- [ ] Add worker-level delivery metrics and alerting before production rollout.
- [ ] Add audit-delivery status and alert when PostgreSQL and immudb audit records diverge.
- [ ] Move remaining manual schema bootstrap SQL out of `Program.cs` and into EF Core migrations.
- [ ] Stop applying production database migrations from every application replica at startup; use a deployment migration job.
- [ ] Define and test Redis outage behavior for authentication, sessions, blacklist checks, locks, rate limiting, and SignalR.
- [ ] Replace production in-memory event fallback with an outbox-backed RabbitMQ publishing strategy.
- [ ] Validate RabbitMQ exchanges, queues, bindings, retries, and dead-letter behavior in staging.
- [ ] Verify production PostgreSQL SSL enforcement and PII encryption are actually active.

## Medium priority

- [ ] Reconcile mobile API route versions and document intentional legacy exceptions.
- [ ] Update root and operations documentation from React Native CLI instructions to Expo/EAS instructions.
- [ ] Replace machine-specific mobile LAN IP defaults with environment-specific configuration and a connectivity diagnostic.
- [ ] Test MinIO/S3-compatible uploads, bucket policies, presigned URLs, retention, and production storage-provider configuration.
- [ ] Test Paystack initialization, verification, transfers, webhooks, and idempotency in staging.
- [ ] Test Prembly NIN/BVN/face verification and vendor failure/retry behavior in staging.
- [ ] Test email, SMS, Firebase push, telephony, Asterisk, ARI, and WebRTC integrations where enabled.
- [ ] Add dependency-specific health output and operational dashboards.
- [ ] Repair or explicitly document the remaining skipped backend test.
- [ ] Remove duplicate `AddAuthentication` and `AddSignalR` registrations.
- [ ] Review all fire-and-forget background operations for exception handling and lifecycle safety.

## Before production release

- [ ] Deploy a production-like staging environment with real secret injection.
- [ ] Run the full user journey: contract acceptance, registration, login, KYC, bank linking, payment, escrow, release, refund, and dispute.
- [ ] Run the full admin journey: login, permissions, KYC review, configuration governance, lockdown, break-glass, audit, and session revocation.
- [ ] Run mobile Android and iOS release builds using EAS with production API configuration.
- [ ] Configure Android/iOS signing, release channels, push credentials, crash reporting, and rollback strategy.
- [ ] Verify database backups, object-storage backups, immudb persistence, and restore procedures.
- [ ] Add alerts for dependency failures, background-service termination, queue backlog, payment webhook failures, and audit divergence.
- [ ] Perform security review of production CORS, admin network restrictions, headers, secrets, logs, PII, and provider credentials.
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
