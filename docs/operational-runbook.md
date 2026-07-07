# PayGuard Operational Runbook

> **Sprint 9, Story 9.6** — Deployment, rollback, scaling, backup/restore, incident response, and common alerts.
>
> Last updated: July 7, 2026

---

## Table of Contents

1. [Architecture Overview](#1-architecture-overview)
2. [Deployment](#2-deployment)
3. [Rollback](#3-rollback)
4. [Scaling](#4-scaling)
5. [Backup & Restore](#5-backup--restore)
6. [Monitoring & Alerts](#6-monitoring--alerts)
7. [Incident Response](#7-incident-response)
8. [Common Issues & Troubleshooting](#8-common-issues--troubleshooting)
9. [Security Incidents](#9-security-incidents)
10. [Runbook Automation](#10-runbook-automation)

---

## 1. Architecture Overview

### 1.1 System Components

| Component | Technology | Role | Port |
|-----------|-----------|------|------|
| **Web API** | ASP.NET Core 10.0 | REST + SignalR endpoints | 5000 (HTTPS), 5105 (HTTP dev) |
| **PostgreSQL** | 16 | Primary relational database | 5432 |
| **Redis** | 7 | Session, cache, distributed locks, rate limiting | 6379 |
| **RabbitMQ** | 3.13 | Async event bus (transaction events, notifications) | 5672 (AMQP), 15672 (Management UI) |
| **MinIO** | Latest | S3-compatible object storage (KYC docs, dispute evidence) | 9000 (API), 9001 (Console) |

### 1.2 Service Dependencies

```
Health Probes ← Web API → PostgreSQL
                         → Redis
                         → RabbitMQ (publish events)
                         → MinIO (KYC/dispute file upload)
                         → Paystack API (payments)
                         → Mailgun API (email OTPs)
                         → Termii API (SMS OTPs)
                         → WiFicall.ng API (voice OTPs)
```

### 1.3 Key URLs

| Environment | URL | Notes |
|------------|-----|-------|
| **Production** | `https://api.payguard.com` | Public API endpoint |
| **Staging** | `https://staging-api.payguard.com` | Pre-production testing |
| **Development** | `http://localhost:5105` | Local development |
| **Health (liveness)** | `GET /api/health` | Lightweight, no deps |
| **Health (readiness)** | `GET /api/health/ready` | Checks PostgreSQL + Redis |
| **Swagger UI** | `GET /swagger` | Dev/staging only |

---

## 2. Deployment

### 2.1 CI/CD Pipeline

The CI/CD pipeline runs via GitHub Actions (`.github/workflows/ci.yml`):

1. **Push to `develop`** → builds, runs tests (118+), generates coverage report
2. **Push to `main`** → builds, runs tests, publishes artifacts
3. **Tagged release** (`v*`) → builds, tests, publishes, deploys to production

### 2.2 Manual Deployment Steps

```bash
# 1. Pull latest
git checkout main
git pull origin main

# 2. Build and test
dotnet build -p:TreatWarningsAsErrors=true
dotnet test --no-build

# 3. Publish
dotnet publish src/PayGuard.Web/PayGuard.Web.csproj \
  -c Release \
  -o ./publish

# 4. Apply database migrations
cd src/PayGuard.Web
dotnet ef database update --context IdentityDbContext
dotnet ef database update --context EscrowDbContext
dotnet ef database update --context WalletDbContext
dotnet ef database update --context PaymentDbContext
dotnet ef database update --context KYCDbContext
dotnet ef database update --context DisputeDbContext
dotnet ef database update --context NotificationDbContext
dotnet ef database update --context AdminDbContext

# 5. Copy publish output to server
rsync -avz ./publish/ user@host:/opt/payguard/

# 6. Restart service
ssh user@host "sudo systemctl restart payguard"
```

### 2.3 Docker Deployment

```bash
# Start all infrastructure
docker compose up -d

# Build and run API
cd src/PayGuard.Web
docker build -t payguard-api:latest .
docker run -d \
  --name payguard-api \
  --network payguard_default \
  -p 5000:5000 \
  -e ASPNETCORE_ENVIRONMENT=Production \
  -e ConnectionStrings__Default="Host=postgres;..." \
  -e ConnectionStrings__Redis="redis:6379" \
  -e RabbitMq__Host="rabbitmq" \
  -e RabbitMq__VirtualHost="/" \
  -e RabbitMq__UserName="guest" \
  -e RabbitMq__Password="guest" \
  -e MinIO__Endpoint="minio:9000" \
  -e MinIO__AccessKey="minioadmin" \
  -e MinIO__SecretKey="minioadmin" \
  -e Jwt__Secret="<64-char-hex-secret>" \
  -e Jwt__Issuer="PayGuard" \
  -e Jwt__Audience="PayGuard" \
  payguard-api:latest
```

### 2.4 Environment Variables

| Variable | Required | Description |
|----------|----------|-------------|
| `ASPNETCORE_ENVIRONMENT` | Yes | `Development`, `Staging`, or `Production` |
| `ConnectionStrings__Default` | Yes | PostgreSQL connection string |
| `ConnectionStrings__Redis` | Yes | Redis connection string |
| `Jwt__Secret` | Yes | JWT signing key (min 32 chars, 64+ recommended) |
| `Jwt__Issuer` | Yes | JWT issuer claim |
| `Jwt__Audience` | Yes | JWT audience claim |
| `Paystack__SecretKey` | Conditional | Required for payment processing |
| `Paystack__PublicKey` | Conditional | Required for payment initialization |
| `RabbitMq__Host` | Conditional | Required for event bus |
| `RabbitMq__UserName` | Conditional | RabbitMQ username |
| `RabbitMq__Password` | Conditional | RabbitMQ password |
| `MinIO__Endpoint` | Conditional | Required for file uploads |
| `MinIO__AccessKey` | Conditional | MinIO access key |
| `MinIO__SecretKey` | Conditional | MinIO secret key |
| `EmailProvider__ApiKey` | Conditional | Mailgun API key |
| `EmailProvider__Domain` | Conditional | Mailgun domain |
| `SmsProvider__ApiKey` | Conditional | Termii API key |
| `SmsProvider__SenderId` | Conditional | SMS sender ID |
| `WiFicallNg__ApiKey` | Conditional | Voice OTP API key |

---

## 3. Rollback

### 3.1 Application Rollback

```bash
# Restore previous deployment
ssh user@host "sudo systemctl stop payguard"
ssh user@host "cp -r /opt/payguard /opt/payguard-rollback-$(date +%Y%m%d-%H%M%S)"

# Copy previous version back
rsync -avz ./publish-prev/ user@host:/opt/payguard/
ssh user@host "sudo systemctl start payguard"

# Verify health
curl -f https://api.payguard.com/api/health
```

### 3.2 Database Rollback

```bash
# EF Core migrations are transactional — revert the last migration
cd src/PayGuard.Web
dotnet ef migrations remove --context EscrowDbContext
dotnet ef database update --context EscrowDbContext

# If you need to roll back multiple steps:
dotnet ef database update <PreviousMigrationName> --context EscrowDbContext
```

> **Warning**: Database rollbacks can cause data loss. Prefer forward-fixing with a new migration.

### 3.3 Git Rollback

```bash
# Revert the last commit
git revert HEAD
git push origin main

# Or reset to a specific tag
git checkout v1.0.0
git push -f origin main  # Force push — use with caution
```

---

## 4. Scaling

### 4.1 Horizontal Scaling (Web API)

- The API is **stateless** — all session/state stored in Redis
- Deploy behind a load balancer (e.g., HAProxy, Nginx, AWS ALB)
- SignalR requires **sticky sessions** (or Redis backplane for production)
- Scale out by adding more instances behind the load balancer

### 4.2 Database Scaling

- **Read replicas**: Point read-only queries to PostgreSQL replicas
- **Connection pooling**: Use PgBouncer between API and PostgreSQL
- **Sharding**: Not needed until > 10M escrow transactions

### 4.3 Redis Scaling

- **Redis Cluster** for multi-node sharding
- **Redis Sentinel** for high availability
- Use **Upstash** or **Redis Cloud** for managed scaling

### 4.4 RabbitMQ Scaling

- **Quorum queues** for high availability
- **Federation/Shovel** for multi-region replication
- Use **CloudAMQP** or **Aiven** for managed RabbitMQ

---

## 5. Backup & Restore

### 5.1 PostgreSQL Backup

```bash
# Manual backup
pg_dump -h localhost -U payguard -d payguard \
  --format=custom \
  --file=/backups/payguard-$(date +%Y%m%d-%H%M%S).dump

# Automated backup (cron: daily at 2 AM)
0 2 * * * pg_dump -h localhost -U payguard -d payguard \
  --format=custom \
  --file=/backups/payguard-$(date +\\%Y\\%m\\%d-\\%H\\%M\\%S).dump \
  --compress=9

# Retention: keep last 30 daily backups
find /backups/ -name "payguard-*.dump" -mtime +30 -delete
```

### 5.2 Redis Backup

```bash
# Redis persistence is configured via RDB snapshots
# Manual snapshot
redis-cli SAVE

# For managed Redis (Upstash/Redis Cloud): automated backups are included
```

### 5.3 MinIO Backup

```bash
# Use mc (MinIO Client) to mirror buckets
mc mirror --overwrite myminio/kyc-documents /backups/minio/kyc-documents/
mc mirror --overwrite myminio/dispute-evidence /backups/minio/dispute-evidence/
mc mirror --overwrite myminio/receipts /backups/minio/receipts/
```

### 5.4 Full Restore

```bash
# 1. Restore PostgreSQL
pg_restore -h localhost -U payguard -d payguard \
  --clean --if-exists \
  /backups/payguard-20260706-020000.dump

# 2. Restore Redis (if using RDB)
# Copy dump.rdb to Redis data directory and restart

# 3. Restore MinIO
mc mirror --overwrite /backups/minio/kyc-documents/ myminio/kyc-documents/
```

---

## 6. Monitoring & Alerts

### 6.1 Health Endpoints

| Endpoint | Expected | Frequency | What It Checks |
|----------|----------|-----------|----------------|
| `GET /api/health` | 200 OK | Every 10s | Liveness — always returns 200 |
| `GET /api/health/ready` | 200 or 503 | Every 30s | Readiness — PostgreSQL + Redis connectivity |

### 6.2 Key Metrics (via OpenTelemetry)

| Metric | Alert Threshold | Description |
|--------|----------------|-------------|
| `http.server.request.duration` | p95 > 5s | API response time |
| `http.server.requests` | 5xx rate > 1% | Server error rate |
| `db.client.connections.usage` | > 80% | Database connection pool |
| `kestrel.connection.count` | > 1000 | Active connections |
| `process.runtime.dotnet.gc.heap.size` | > 1GB | Memory pressure |

### 6.3 Log Monitoring (Serilog)

Logs are structured JSON. Key events to monitor:

| Log Level | Event | Action |
|-----------|-------|--------|
| `Error` | `Error occurred while processing pending payment reminders` | Investigate DB/repo layer |
| `Error` | `Failed to send notification {Id}: {Error}` | Check notification service |
| `Warning` | `Paystack SecretKey is not configured` | Missing env var |
| `Warning` | `Paystack webhook received with invalid signature` | Possible fraud |
| `Warning` | `Failed to send email OTP to {Email}` | Check Mailgun |
| `Warning` | `Virtual account funding webhook for unknown customer code` | Investigate mismatch |

### 6.4 Alert Channels

- **PagerDuty/OpsGenie**: Production incidents (5xx > 1%, API down)
- **Slack**: `#payguard-alerts` — warnings, rate limits, slow queries
- **Email**: Daily digest of errors and warnings

---

## 7. Incident Response

### 7.1 Incident Severity Levels

| Level | Definition | Response Time | Example |
|-------|-----------|---------------|---------|
| **SEV1** | Critical — System down or data loss | 15 min | Database unavailable, API returning 500 |
| **SEV2** | High — Major feature broken | 1 hour | Payments failing, login broken |
| **SEV3** | Medium — Minor feature degraded | 4 hours | Notification delay, slow queries |
| **SEV4** | Low — Cosmetic or non-urgent | 1 business day | Swagger not loading, logging missing |

### 7.2 SEV1 Response Procedure

1. **Detect** — Alert from health check or monitoring
2. **Acknowledge** — Respond in Slack `#payguard-incidents`
3. **Assess** — Check `/api/health`, `/api/health/ready`, recent deployments
4. **Contain** — If deployment-related, rollback immediately (see §3)
5. **Mitigate** — Scale up, restart services, failover to replica
6. **Resolve** — Confirm health endpoints return 200
7. **Postmortem** — Document root cause and preventive measures

### 7.3 Database Incident

```bash
# 1. Check connectivity
pg_isready -h localhost -U payguard

# 2. Check connection count
psql -U payguard -c "SELECT count(*) FROM pg_stat_activity;"

# 3. Kill long-running queries
psql -U payguard -c "
  SELECT pg_terminate_backend(pid)
  FROM pg_stat_activity
  WHERE state = 'active'
    AND now() - pg_stat_activity.query_start > interval '5 minutes'
    AND query NOT LIKE '%pg_stat_activity%';
"

# 4. Restart database if needed
docker compose restart postgres
```

### 7.4 Redis Incident

```bash
# 1. Check connectivity
redis-cli ping

# 2. Check memory usage
redis-cli INFO memory | grep used_memory_human

# 3. Clear specific cache patterns (not recommended in production)
redis-cli --scan --pattern "rate_limit:*" | xargs redis-cli DEL

# 4. Restart if needed
docker compose restart redis
```

### 7.5 RabbitMQ Incident

```bash
# 1. Check management UI or CLI
rabbitmqctl status

# 2. Check queue depth
rabbitmqctl list_queues name messages_ready messages_unacknowledged

# 3. Restart
docker compose restart rabbitmq
```

---

## 8. Common Issues & Troubleshooting

### 8.1 Application Won't Start

```bash
# Check logs
docker logs payguard-api --tail 50

# Common causes:
# - Missing environment variables (check §2.4)
# - PostgreSQL not reachable (check host/port/credentials)
# - Redis not reachable
# - Missing EF Core migrations

# Fix migrations:
cd src/PayGuard.Web
dotnet ef database update
```

### 8.2 "No service for type X has been registered"

This occurs when a hosted service resolves a concrete type that isn't registered in DI.

**Solution**: Either:
- Register the concrete type in the module's `DependencyInjection.cs`
- Or refactor the service to resolve via the interface instead

### 8.3 Health Check Shows Unhealthy

```bash
# Check readiness endpoint
curl -s http://localhost:5105/api/health/ready | jq .

# Common causes:
# - PostgreSQL is down: `docker compose restart postgres`
# - Redis is down: `docker compose restart redis`
# - Connection string is wrong: check environment variables
```

### 8.4 Payment Processing Fails

```bash
# 1. Check Paystack configuration
# Verify Paystack:SecretKey and Paystack:PublicKey are set
curl -s http://localhost:5105/api/v1/payments/initialize  # Should not return 500

# 2. Check Paystack API status
# Visit: https://status.paystack.com

# 3. Check webhook processing
# Look for "webhook" in application logs
docker logs payguard-api | grep -i webhook
```

### 8.5 Email/SMS Not Delivering

```bash
# 1. Check Mailgun configuration
# Verify EmailProvider:ApiKey and EmailProvider:Domain

# 2. Check Termii configuration
# Verify SmsProvider:ApiKey

# 3. Check logs for delivery errors
docker logs payguard-api | grep -i "mailgun\|termii\|email\|sms"

# 4. All providers fall back to ILogger when API keys are not configured
# Check for "Falling back to logger" messages
```

### 8.6 SignalR Connection Issues

```bash
# 1. Check that sticky sessions are enabled (required for SignalR)
# Nginx configuration:
#   ip_hash; or
#   sticky cookie srv_id;

# 2. For multi-instance: use Redis backplane
builder.Services.AddSignalR().AddStackExchangeRedis();

# 3. Check CORS configuration (SignalR needs AllowCredentials)
```

### 8.7 OpenTelemetry Metrics Not Appearing

```bash
# 1. Check console exporter in development mode
# Metrics should appear in stdout

# 2. For production: configure OTLP exporter
# Uncomment in Program.cs:
#   metrics.AddOtlpExporter();
#   tracing.AddOtlpExporter();
# Set OTEL_EXPORTER_OTLP_ENDPOINT environment variable
```

---

## 9. Security Incidents

### 9.1 Suspicious Login Attempts

1. Check rate limiting: `GET /api/v1/auth/login` is limited to 10 requests/min
2. Account lockout triggers after 5 failed attempts (15-minute lockout)
3. If needed, admin can revoke all tokens for a user: `POST /api/admin/users/{id}/revoke-tokens`
4. Check VPN/proxy detection headers for flagged sessions

### 9.2 Webhook Signature Validation Failure

1. Paystack webhooks include HMAC-SHA256 signature
2. Invalid signatures are logged as warnings and rejected with 400
3. Verify that `Paystack:SecretKey` matches the key configured in Paystack dashboard

### 9.3 Compromised JWT Secret

```bash
# 1. Generate a new secret
openssl rand -hex 64

# 2. Update Jwt:Secret in all environments
# 3. All existing tokens become invalid immediately
# 4. Users must log in again to receive new tokens
```

### 9.4 Admin Token Revocation

```bash
# Revoke all tokens for a specific user
curl -X POST https://api.payguard.com/api/admin/revoke-tokens \
  -H "Authorization: Bearer <admin-token>" \
  -H "Content-Type: application/json" \
  -d '{"userId": "..."}'
```

---

## 10. Runbook Automation

### 10.1 Health Check Script

For use in monitoring dashboards and CI/CD:

```bash
#!/bin/bash
# health-check.sh — exit 0 if healthy, exit 1 if unhealthy

URL="${1:-http://localhost:5105}"

# Liveness check
LIVENESS=$(curl -s -o /dev/null -w "%{http_code}" "$URL/api/health")
if [ "$LIVENESS" != "200" ]; then
    echo "Liveness check failed: $LIVENESS"
    exit 1
fi

# Readiness check
READINESS=$(curl -s -o /dev/null -w "%{http_code}" "$URL/api/health/ready")
if [ "$READINESS" = "200" ] || [ "$READINESS" = "503" ]; then
    echo "Health check passed"
    exit 0
else
    echo "Readiness check failed: $READINESS"
    exit 1
fi
```

### 10.2 Quick Diagnostics Script

```bash
#!/bin/bash
# diagnose.sh — run this first when investigating any issue

echo "=== API Status ==="
curl -s http://localhost:5105/api/health

echo ""
echo "=== Docker Status ==="
docker compose ps

echo ""
echo "=== PostgreSQL Status ==="
docker exec payguard-postgres pg_isready -U payguard

echo ""
echo "=== Redis Status ==="
docker exec payguard-redis redis-cli ping

echo ""
echo "=== RabbitMQ Status ==="
docker exec payguard-rabbitmq rabbitmqctl status | head -10

echo ""
echo "=== Recent Errors ==="
docker logs payguard-api --tail 20 2>&1 | grep -i "error\|fail\|exception"
```

### 10.3 Database Maintenance Script

```bash
#!/bin/bash
# maintenance.sh — run during low-traffic periods

echo "=== Vacuum Analyze ==="
psql -U payguard -d payguard -c "VACUUM ANALYZE;"

echo ""
echo "=== Connection Count ==="
psql -U payguard -d payguard -c "SELECT count(*) FROM pg_stat_activity;"

echo ""
echo "=== Long-Running Queries ==="
psql -U payguard -d payguard -c "
  SELECT pid, now() - pg_stat_activity.query_start AS duration, query
  FROM pg_stat_activity
  WHERE state = 'active'
    AND now() - pg_stat_activity.query_start > interval '30 seconds'
  ORDER BY duration DESC;
"

echo ""
echo "=== Table Sizes ==="
psql -U payguard -d payguard -c "
  SELECT relname AS table_name, pg_size_pretty(pg_total_relation_size(relid)) AS size
  FROM pg_catalog.pg_statio_user_tables
  ORDER BY pg_total_relation_size(relid) DESC;
"

echo ""
echo "=== Redis Memory ==="
redis-cli INFO memory | grep used_memory_human

echo ""
echo "=== Redis Key Count ==="
redis-cli DBSIZE
```
