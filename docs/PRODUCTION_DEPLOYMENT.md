# PayGuard Production Deployment Guide

> **Last Updated: July 11, 2026**
> **Pre-deployment checklist for launching PayGuard to production**

---

## 1. Pre-Flight Checks

### 1.1 Source Code

- [ ] `git pull` latest main branch
- [ ] `dotnet build src/PayGuard.Web --nologo` — **0 errors, 0 warnings**
- [ ] `dotnet test tests/PayGuard.Shared.Tests` — **45/45 PASS**
- [ ] `dotnet test tests/PayGuard.EscrowEngine.Tests` — **21/21 PASS**
- [ ] `dotnet test tests/PayGuard.Escrow.Tests` — **43/43 PASS**
- [ ] `dotnet test tests/PayGuard.Identity.Tests` — **15/15 PASS**
- [ ] `dotnet test tests/PayGuard.Dispute.Tests` — **55/55 PASS**
- [ ] `dotnet test tests/PayGuard.Wallet.Tests` — **33/33 PASS**
- [ ] `dotnet test tests/PayGuard.Payments.Tests` — **88/88 PASS**
- [ ] `dotnet test tests/PayGuard.Web.Tests` — **278/280 PASS**
- [ ] `k6 run scripts/e2e-smoke-test.js` — **17/17 PASS**

### 1.2 Security

- [ ] `dotnet list package --vulnerable` — **0 vulnerable packages**
- [ ] JWT secret in `.env` — **at least 32 characters**
- [ ] All API keys for production services set in `.env`:
  - [ ] `Paystack:SecretKey`
  - [ ] `Paystack:PublicKey`
  - [ ] `Jwt:Secret`
  - [ ] `EmailProvider:ApiKey` (Mailgun)
  - [ ] `SmsProvider:ApiKey` (Termii)
  - [ ] `WiFicallNg:ApiKey`
  - [ ] `MinIO:AccessKey` / `MinIO:SecretKey`
- [ ] CORS configured for production origins in `appsettings.Production.json`
- [ ] Rate limiting configured (Global: 200/min, Auth: 10/min, Admin: 300/min)

---

## 2. Infrastructure Setup

### 2.1 PostgreSQL (Managed — Supabase, AWS RDS, or Railway)

- [ ] Database created with SSL enforced
- [ ] Connection string configured in `.env` (`CONNECTIONSTRINGS__DEFAULT`)
- [ ] Connection pooling enabled (recommended: max pool size 20)
- [ ] `prod-ca-2021.crt` deployed for SSL verification
- [ ] Automated backups configured (minimum daily)
- [ ] Retention period set (30 days minimum, 90 days recommended)

### 2.2 Redis (Managed — Upstash, Redis Cloud, or ElastiCache)

- [ ] Redis instance created with TLS enabled
- [ ] Connection string configured in `.env` (`CONNECTIONSTRINGS__REDIS`)
- [ ] Eviction policy set to `allkeys-lru` (for session/token storage)
- [ ] Max memory configured (minimum 256 MB recommended for PayGuard)

### 2.3 RabbitMQ (Managed — CloudAMQP, Aiven, or Confluent Cloud)

- [ ] RabbitMQ instance created with TLS enabled
- [ ] Connection string configured in `.env` (`CONNECTIONSTRINGS__RABBITMQ`)
- [ ] Dead-letter queues configured for failed message retries
- [ ] Exchange `payguard.events` created as topic exchange
- [ ] Queues bound: `transaction.#`, `payment-link.#`

### 2.4 MinIO (or S3-compatible — Supabase Storage, DigitalOcean Spaces)

- [ ] Object storage bucket created
- [ ] Buckets configured:
  - [ ] `payguard-kyc-prod` — KYC documents (private, 5-year retention)
  - [ ] `payguard-evidence-prod` — Dispute evidence (private, case + 90 day retention)
  - [ ] `payguard-receipts-prod` — Payment receipts (private, 7-year retention)
- [ ] Access keys configured in `.env` (`MINIO__ACCESSKEY`, `MINIO__SECRETKEY`)
- [ ] Retention policies set for compliance

---

## 3. Application Configuration

### 3.1 Docker Deployment

```yaml
# docker-compose.prod.yml
services:
  payguard-api:
    image: payguard/api:latest
    ports:
      - "5000:5000"
    environment:
      - CONNECTIONSTRINGS__DEFAULT=${CONNECTIONSTRINGS__DEFAULT}
      - CONNECTIONSTRINGS__REDIS=${CONNECTIONSTRINGS__REDIS}
      - CONNECTIONSTRINGS__RABBITMQ=${CONNECTIONSTRINGS__RABBITMQ}
      - JWT__SECRET=${JWT__SECRET}
      - PAYSTACK__SECRETKEY=${PAYSTACK__SECRETKEY}
      - PAYSTACK__PUBLICKEY=${PAYSTACK__PUBLICKEY}
      - ASPNETCORE_ENVIRONMENT=Production
    healthcheck:
      test: ["CMD", "curl", "-f", "http://localhost:5000/api/v1/health"]
      interval: 30s
      timeout: 10s
      retries: 3
      start_period: 40s
```

### 3.2 Environment Variables (.env)

```
# Required
CONNECTIONSTRINGS__DEFAULT=Host=...;Database=payguard;...
CONNECTIONSTRINGS__REDIS=...:6379,ssl=True
CONNECTIONSTRINGS__RABBITMQ=amqps://...:...@...cloudamqp.com/...
JWT__SECRET=<replace-with-64-char-hex-or-random-string>

# Payments
PAYSTACK__SECRETKEY=sk_live_...
PAYSTACK__PUBLICKEY=pk_live_...

# Optional (with fallbacks)
EMAILPROVIDER__APIKEY=...
EMAILPROVIDER__DOMAIN=mg.yourdomain.com
SMSPROVIDER__APIKEY=...
WIFICALLNG__APIKEY=...
```

### 3.3 Monitoring & Logging

- [ ] Seq configured (`Seq:ServerUrl`)
- [ ] OpenTelemetry OTLP exporter configured (`Otlp:Endpoint`)
- [ ] Health alerts configured for:
  - [ ] PostgreSQL connectivity
  - [ ] Redis connectivity
  - [ ] RabbitMQ connectivity
  - [ ] P95 response time > 2 seconds
  - [ ] Error rate > 1%

---

## 4. CI/CD Pipeline

### 4.1 GitHub Actions

The `.github/workflows/ci.yml` pipeline:
1. **Build**: `dotnet build --nologo -p:TreatWarningsAsErrors=true`
2. **Test**: `dotnet test` with XPlat Code Coverage
3. **Coverage**: `dotnet tool run reportgenerator` for coverage reports
4. **Vulnerability Scan**: `dotnet list package --vulnerable`
5. **Deploy**: Triggered on push to `main` branch

### 4.2 Deployment Steps

```bash
# 1. Build Docker image
docker build -t payguard/api:latest -f Dockerfile .

# 2. Push to registry
docker tag payguard/api:latest registry.example.com/payguard/api:latest
docker push registry.example.com/payguard/api:latest

# 3. Deploy on server
docker pull registry.example.com/payguard/api:latest
docker compose -f docker-compose.prod.yml up -d

# 4. Verify deployment
curl https://payguard.com/api/v1/health
k6 run scripts/e2e-smoke-test.js
```

---

## 5. Post-Deployment Verification

- [ ] Health check returns 200
- [ ] Health/ready returns 200 (all dependencies healthy)
- [ ] User registration works
- [ ] User login works with JWT
- [ ] Transaction creation and lifecycle works
- [ ] Email/SMS delivery works (test with a real user)
- [ ] Payment flow works end-to-end (sandbox → production)
- [ ] KYC document upload works
- [ ] Admin dashboard loads
- [ ] Monitoring shows the application as healthy

---

## 6. Rollback Plan

### 6.1 Standard Rollback

```bash
# Revert to previous Docker image
docker compose -f docker-compose.prod.yml down
docker pull registry.example.com/payguard/api:previous-tag
docker compose -f docker-compose.prod.yml up -d

# Verify
curl https://payguard.com/api/v1/health
```

### 6.2 Database Rollback

```bash
# Revert to previous migration
dotnet ef database update PreviousMigrationName
```

---

## 7. Incident Response

| Severity | Response Time | Escalation |
|----------|--------------|------------|
| Critical (site down) | 15 minutes | CTO + DevOps Lead |
| High (feature broken) | 1 hour | Feature Lead |
| Medium (non-critical) | 4 hours | Squad Lead |
| Low (cosmetic) | Next sprint | Team discussion |

---

## 10. High-Availability Infrastructure

> **Source:** `infrastructure.txt` — Multi-VPS architecture for zero-downtime operations

For an escrow app, financial data integrity and zero-downtime availability are the highest priorities. This section describes a horizontally-scalable multi-VPS architecture.

### 10.1 Architecture Overview

```
[ Web Traffic / AI Agent ]
           │
           ▼
[ Reverse Proxy / Load Balancer ]
           │
   ┌───────┼───────┐
   ▼       ▼       ▼
[ VPS 1 ] [ VPS 2 ] [ VPS 3 ]
  App       App       App
  PG Prim.  PG Repl.  PG Repl.
  Redis M.  Redis R.  Redis R.
  MinIO     MinIO     MinIO
```

### 10.2 PostgreSQL High Availability

- **Strategy:** Streaming Replication (1 primary, 2 read replicas)
- **Failover:** Patroni or PgBouncer — promotes replica to primary in seconds
- **Impact:** Prevents double-spending or lost transaction states

### 10.3 Redis High Availability

- **Strategy:** Redis Sentinel
- **Failover:** Sentinel monitors primary Redis; auto-elevates replica on failure
- **Impact:** Keeps distributed locks active, preventing race conditions

### 10.4 MinIO High Availability

- **Strategy:** MinIO Distributed Mode with erasure coding
- **Failover:** Lose up to half of drives/nodes and files remain accessible

### 10.5 Automated Backup Strategy

> Never rely solely on live replication. Corruption replicates instantly.

| Backup Type | Schedule | Storage |
|-------------|----------|---------|
| PostgreSQL `pg_dump` | Nightly cron | Offsite (Backblaze B2, 10GB free) |
| Retention: Daily 7d | Weekly 4w | Monthly 1y |

```bash
# Nightly cron example
0 2 * * * pg_dump -h localhost -U payguard -d payguard \
  --format=custom --compress=9 \
  --file=/backups/payguard-$(date +\%Y\%m\%d).dump
```

### Common Incidents

| Issue | Symptoms | Immediate Action | Root Fix |
|-------|----------|-----------------|----------|
| PostgreSQL down | Health check fails, 500 on all requests | Restart DB, verify connection string | Add connection pooling, increase max connections |
| Redis down | Login failures, rate limiting broken | Restart Redis | Enable Redis persistence, configure sentinel |
| RabbitMQ down | Notifications delayed, payment webhooks not processing | Restart RabbitMQ | Configure mirror queues, add dead-letter retry |
| JWT auth failures | All API calls return 401 | Check JWT secret matches across services | Rotate JWT secret, verify env config |

---

## 8. Performance Baseline

| Endpoint | P50 | P95 | P99 |
|----------|-----|-----|-----|
| `GET /api/v1/health` | <10ms | <50ms | <100ms |
| `POST /api/v1/auth/register` | <100ms | <500ms | <1000ms |
| `POST /api/v1/auth/login` | <50ms | <200ms | <500ms |
| `POST /api/v1/transactions` | <100ms | <300ms | <800ms |
| `GET /api/v1/transactions` | <50ms | <200ms | <500ms |
| `GET /api/v1/wallet/balance` | <30ms | <100ms | <300ms |
| `POST /api/v1/payments/initialize` | <500ms | <2000ms | <5000ms |

*Baseline measured with 50 concurrent users (see `scripts/load-test.js`)*

---

## 9. Key Contacts

| Role | Person | Contact |
|------|--------|---------|
| DevOps Lead | [TBD] | [TBD] |
| Backend Lead | [TBD] | [TBD] |
| Frontend Lead | [TBD] | [TBD] |
| On-call Rotation | [TBD] | [TBD] |
