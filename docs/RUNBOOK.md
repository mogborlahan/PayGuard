# PayGuard — Local Development Runbook

> **How to run both PayGuard apps (User API + Admin API) on your laptop**
> **Last Updated: July 12, 2026**

---

## Table of Contents

1. [Prerequisites](#1-prerequisites)
2. [Quick Start](#2-quick-start)
3. [Start Infrastructure (Docker)](#3-start-infrastructure-docker)
4. [Run PayGuard.Web (User API)](#4-run-payguardweb-user-api)
5. [Run PayGuard.AdminApi (Admin API)](#5-run-payguardadminapi-admin-api)
6. [Verify Everything Works](#6-verify-everything-works)
7. [Run Tests](#7-run-tests)
8. [Common Commands Reference](#8-common-commands-reference)
9. [Troubleshooting](#9-troubleshooting)
10. [Environment Variables Reference](#10-environment-variables-reference)

---

## 1. Prerequisites

| Tool | Version | Check Command |
|------|---------|---------------|
| .NET SDK | 10.0+ | `dotnet --version` |
| Docker Desktop | Latest | `docker --version` |
| Git | Latest | `git --version` |

### Installing .NET 10 SDK

```bash
# Windows (winget)
winget install Microsoft.DotNet.SDK.10

# macOS (homebrew)
brew install dotnet-sdk

# Ubuntu/Debian
wget https://dot.net/v1/dotnet-install.sh
chmod +x dotnet-install.sh
./dotnet-install.sh --channel 10.0
```

### Installing Docker Desktop

Download from [docker.com/products/docker-desktop](https://www.docker.com/products/docker-desktop/)

---

## 2. Quick Start

One-liner to get everything running:

```bash
# Clone and enter project
git clone git@github.com:mogborlahan/PayGuard.git
cd PayGuard

# Copy environment config
copy .env.example .env

# Start Docker services (PostgreSQL, Redis, RabbitMQ, MinIO)
docker compose up -d

# Wait for services to be healthy (15-30 seconds)
docker compose ps

# Run database migrations
dotnet ef database update --project src/PayGuard.Web

# Build all projects
dotnet build

# Start the User API (in terminal 1)
dotnet run --project src/PayGuard.Web

# Start the Admin API (in terminal 2)
dotnet run --project src/PayGuard.AdminApi

# Run all tests (in terminal 3)
dotnet test
```

---

## 3. Start Infrastructure (Docker)

### 3.1 Start All Services

```bash
cd PayGuard
docker compose up -d
```

This starts:

| Service | Port | Purpose | Default Credentials |
|---------|------|---------|---------------------|
| PostgreSQL 16 | `5432` | Main database | `payguard` / `payguard_dev` |
| Redis 7 | `6379` | Cache, sessions, locks | Password: `payguard_dev` |
| RabbitMQ 3 | `5672` (AMQP), `15672` (UI) | Event bus | `payguard` / `payguard_dev` |
| MinIO | `9000` (S3), `9001` (Console) | File storage | `payguard` / `payguard_dev` |

### 3.2 Verify Services Are Healthy

```bash
docker compose ps
```

All services should show `healthy` status.

### 3.3 View Logs

```bash
# All services
docker compose logs --tail=50

# Specific service
docker compose logs postgres --tail=20
docker compose logs redis --tail=20
```

### 3.4 Stop Infrastructure

```bash
docker compose down
```

To also remove volumes (reset all data):
```bash
docker compose down -v
```

### 3.5 Access Management UIs

| Service | URL | Credentials |
|---------|-----|-------------|
| RabbitMQ Dashboard | http://localhost:15672 | `payguard` / `payguard_dev` |
| MinIO Console | http://localhost:9001 | `payguard` / `payguard_dev` |

---

## 4. Run PayGuard.Web (User API)

The **User API** serves the customer-facing endpoints: auth, escrow, wallet, payments, KYC, disputes, notifications.

### 4.1 Apply Database Migrations

```bash
# This creates all 8 PostgreSQL schemas with EF Core migrations
dotnet ef database update --project src/PayGuard.Web
```

### 4.2 Start the API

```bash
dotnet run --project src/PayGuard.Web
```

The API starts on:
- **HTTP:** `http://localhost:5000`
- **HTTPS:** `http://localhost:5001` (development cert required)

### 4.3 Verify It Works

```bash
# Health check
curl http://localhost:5000/api/health

# Swagger UI (open in browser)
start http://localhost:5000/swagger
```

### 4.4 Important URLs

| Page | URL | Purpose |
|------|-----|---------|
| Swagger UI | `http://localhost:5000/swagger` | Interactive API docs |
| Health Check | `http://localhost:5000/api/health` | Liveness probe |
| Readiness | `http://localhost:5000/api/health/ready` | Readiness probe |
| Escrow Landing | `http://localhost:5000/pay/{token}` | Payment link landing page |

### 4.5 Hot Reload (Optional)

```bash
dotnet watch run --project src/PayGuard.Web
```

---

## 5. Run PayGuard.AdminApi (Admin API)

The **Admin API** serves the admin dashboard and management endpoints on a separate port.

### 5.1 Apply Admin Migrations

```bash
dotnet ef database update --context AdminDbContext --project src/PayGuard.AdminApi
```

### 5.2 Start the Admin API

```bash
dotnet run --project src/PayGuard.AdminApi
```

The Admin API starts on:
- **HTTP:** `http://localhost:5002`### 5.3 Verify It Works

```bash
# Health check (readiness — checks PostgreSQL connectivity)
curl http://localhost:5002/api/health/ready

# Admin dashboard
curl http://localhost:5002/api/admin/dashboard```

### 5.4 Admin Endpoints

All admin endpoints are at `/api/admin/*` and require JWT authentication with an admin role (`SuperAdmin`, `Admin`, `SupportAgent`, etc.).

### 5.5 Admin Host Restriction

The Admin API restricts access to localhost and private networks by default. If you need to access it from another device on your network:

1. Check `appsettings.Development.json` for `AdminAccess:AllowedNetworks`
2. Add your network to the allowed list

---

## 6. Verify Everything Works

### 6.1 Run the E2E Smoke Test

```bash
# Ensure both APIs are running, then:
k6 run scripts/e2e-smoke-test.js
```

### 6.2 Manual Verification Steps

1. **Start Docker services** → `docker compose up -d`
2. **Start User API** → `dotnet run --project src/PayGuard.Web`
3. **Start Admin API** → `dotnet run --project src/PayGuard.AdminApi`
4. **Test User API health** → `curl http://localhost:5000/api/health`
5. **Test Admin API health** → `curl http://localhost:5002/api/health`
6. **View Swagger** → Open `http://localhost:5000/swagger` in browser
7. **Register a test user** → Use Swagger or Postman

### 6.3 All Running Services Summary

| Service | URL | Status |
|---------|-----|--------|
| PostgreSQL | `localhost:5432` | ✅ Docker |
| Redis | `localhost:6379` | ✅ Docker |
| RabbitMQ | `localhost:5672` / `15672` | ✅ Docker |
| MinIO | `localhost:9000` / `9001` | ✅ Docker |
| PayGuard.Web (User API) | `localhost:5000` | ✅ dotnet run |
| PayGuard.AdminApi | `localhost:5002` | ✅ dotnet run |

---

## 7. Run Tests

### 7.1 Run All Tests

```bash
dotnet test
```

### 7.2 Run Specific Test Project

```bash
# User API tests
dotnet test tests/PayGuard.Web.Tests

# Admin API tests  
dotnet test tests/PayGuard.AdminApi.Tests

# Payment tests
dotnet test tests/PayGuard.Payments.Tests

# SignalR hub tests
dotnet test tests/PayGuard.SignalR.Tests
```

### 7.3 Run with Verbose Output

```bash
dotnet test --verbosity detailed
```

### 7.4 Run with Code Coverage

```bash
dotnet test --collect:"XPlat Code Coverage"
```

---

## 8. Common Commands Reference

### Build & Restore

```bash
dotnet restore                          # Restore all packages
dotnet build                            # Build all projects
dotnet build --no-restore               # Build without restore (faster)
dotnet build -p:TreatWarningsAsErrors=true  # Strict build (CI mode)
```

### Docker Management

```bash
docker compose up -d                    # Start infra services
docker compose down                     # Stop infra services
docker compose down -v                  # Stop and delete volumes (data loss!)
docker compose logs -f                  # Follow logs
docker compose ps                       # Check service health
docker compose restart postgres         # Restart a specific service
```

### Database Migrations

```bash
# View pending migrations
dotnet ef migrations list --project src/PayGuard.Web

# Apply all pending migrations
dotnet ef database update --project src/PayGuard.Web

# Add a new migration
dotnet ef migrations add MigrationName --project src/PayGuard.Payments --context PaymentDbContext

# Remove last migration (before committing)
dotnet ef migrations remove --project src/PayGuard.Payments --context PaymentDbContext
```

### Clean Build (Fix Stale Build Issues)

```bash
dotnet clean
dotnet restore
dotnet build
```

---

## 9. Troubleshooting

### 9.1 Port Already in Use

```bash
# Find what's using port 5000
netstat -ano | findstr :5000

# Kill the process (Windows)
taskkill /PID <PID> /F

# Or use a different port
dotnet run --project src/PayGuard.Web --urls "http://localhost:5005"
```

### 9.2 Docker Services Won't Start

```bash
# Check Docker is running
docker info

# Rebuild containers
docker compose up -d --force-recreate

# Check logs
docker compose logs postgres
```

### 9.3 Database Connection Error

```bash
# Check PostgreSQL is running
docker compose ps postgres

# Verify connection string in .env
# Should look like:
# CONNECTIONSTRINGS__DEFAULT=Host=localhost;Port=5432;Database=payguard;Username=payguard;Password=payguard_dev

# Try connecting directly
docker compose exec postgres psql -U payguard -d payguard -c "SELECT 1;"
```

### 9.4 Build Errors

```bash
# Clean and rebuild
dotnet clean && dotnet restore && dotnet build

# If persistent, delete bin/obj folders
dotnet clean
```

### 9.5 Migration Errors

```bash
# Check which migrations have been applied
dotnet ef migrations list --project src/PayGuard.Web

# Roll back the last migration
dotnet ef database update <PreviousMigration> --project src/PayGuard.Web

# If the database is in a bad state, drop and recreate
docker compose down -v  # WARNING: This deletes all data!
docker compose up -d
dotnet ef database update --project src/PayGuard.Web
```

### 9.6 User API Won't Start

```bash
# Check the error logs
dotnet run --project src/PayGuard.Web 2>&1

# Common issues:
# - Missing .env file: copy .env.example to .env
# - Docker not running: start Docker Desktop
# - Wrong .NET version: check with dotnet --version
# - Missing packages: run dotnet restore
```

### 9.7 Admin API Won't Start

```bash
# Same checks as User API
dotnet run --project src/PayGuard.AdminApi 2>&1

# Admin API also needs:
# - The database migrations applied (it shares the same database)
# - Redis running (for token validation)
```

### 9.8 Redis Connection Error

```bash
# Check Redis is running
docker compose ps redis

# Verify connection string in .env
# CONNECTIONSTRINGS__REDIS=localhost:6379,password=payguard_dev

# Test Redis connection
docker compose exec redis redis-cli PING
# Should return: PONG
```

---

## 10. Environment Variables Reference

Copy `.env.example` to `.env` and configure:

| Variable | Required | Default | Description |
|----------|----------|---------|-------------|
| `CONNECTIONSTRINGS__DEFAULT` | ✅ Yes | localhost PG | PostgreSQL connection |
| `CONNECTIONSTRINGS__REDIS` | ✅ Yes | localhost Redis | Redis connection |
| `JWT__SECRET` | ✅ Yes | (min 32 chars) | JWT signing key |
| `JWT__ISSUER` | ✅ Yes | PayGuard | JWT issuer |
| `JWT__AUDIENCE` | ✅ Yes | PayGuard | JWT audience |
| `PAYSTACK__SECRETKEY` | ⬜ No (dev) | — | Paystack secret key |
| `PAYSTACK__PUBLICKEY` | ⬜ No (dev) | — | Paystack public key |
| `RABBITMQ__HOST` | ⬜ No (dev) | localhost | RabbitMQ host |
| `RABBITMQ__USERNAME` | ⬜ No (dev) | guest | RabbitMQ username |
| `RABBITMQ__PASSWORD` | ⬜ No (dev) | guest | RabbitMQ password |
| `MINIO__ENDPOINT` | ⬜ No (dev) | localhost:9000 | MinIO endpoint |
| `MINIO__ACCESSKEY` | ⬜ No (dev) | payguard | MinIO access key |
| `MINIO__SECRETKEY` | ⬜ No (dev) | payguard_dev | MinIO secret key |
| `ASPNETCORE_ENVIRONMENT` | ⬜ No | Development | Environment name |

> **For local development**, most defaults from `.env.example` work out of the box. Only `JWT__SECRET` needs a custom value (at least 32 characters).

---

> **Last Updated:** July 12, 2026
> **See Also:** `README.md` | `ARCHITECTURE.md` | `operational-runbook.md`
