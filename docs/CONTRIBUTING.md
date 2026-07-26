# Contributing to PayGuard

Thank you for your interest in contributing to PayGuard — a transaction protection platform for Nigerian online commerce.

This guide documents the development workflow, coding standards, and automation tools you'll encounter as a contributor.

---

## Table of Contents

1. [Getting Started](#getting-started)
2. [Git Hooks (Automated Quality Gates)](#git-hooks-automated-quality-gates)
3. [Commit Message Convention](#commit-message-convention)
4. [Branch Naming](#branch-naming)
5. [Development Workflow](#development-workflow)
6. [Pull Request Process](#pull-request-process)
7. [Coding Standards](#coding-standards)
8. [Testing](#testing)
9. [Continuous Integration](#continuous-integration)
10. [Architecture Decisions](#architecture-decisions)

---

## Getting Started

### Prerequisites

- [.NET 10.0 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [Docker Desktop](https://www.docker.com/products/docker-desktop/) (for PostgreSQL, Redis, RabbitMQ, MinIO)
- [Git](https://git-scm.com/)

### Local Setup

```bash
# Clone the repository
git clone git@github.com:mogborlahan/PayGuard.git
cd PayGuard

# Start infrastructure services
docker compose up -d

# Restore and build
dotnet restore
dotnet build

# Verify tests pass
dotnet test
```

### GitHub SSH Configuration

Add the following public key to your GitHub account (Settings → SSH and GPG keys → New SSH key):

```
ssh-ed25519 AAAAC3NzaC1lZDI1NTE5AAAAIKb2/G8Ski3X8CLkvjFRmXbnP7/oDjX1Ap5sRXdLdsck mogbolahan@aol.com
```

**To generate a new SSH key (if needed):**
```bash
ssh-keygen -t ed25519 -C "your-email@example.com"
cat ~/.ssh/id_ed25519.pub
```

For detailed setup instructions, see [README.md](README.md#quick-start-local-development).

---

## Git Hooks (Automated Quality Gates)

This project uses **version-controlled Git hooks** to enforce code quality at two points in the development workflow:

### Pre-Push Hook (`.githooks/pre-push`)

Runs automatically when you push to `main`. It executes:

1. **`dotnet restore`** — Ensures packages are available (important for fresh clones)
2. **`dotnet build -p:TreatWarningsAsErrors=true`** — Build fails if any warnings exist
3. **`dotnet test`** — All tests must pass

If any step fails, the push is **blocked** with a clear error message.

### Commit-Msg Hook (`.githooks/commit-msg`)

Validates that every commit message follows the [Conventional Commits](https://www.conventionalcommits.org/) format (see [below](#commit-message-convention)). Non-compliant commits are rejected with guidance on the expected format.

### Enabling the Hooks

The hooks are version-controlled in the `.githooks/` directory. Enable them with:

```bash
git config core.hooksPath .githooks
```

This is a **per-repository** setting. Run it once after cloning.

> **Tip:** You can bypass hooks with `git commit --no-verify` or `git push --no-verify`, but this should only be used in exceptional circumstances (e.g., WIP branches).

---

## Commit Message Convention

All commits must follow the **Conventional Commits** format:

```
<type>(<scope>): <description>
```

### Allowed Types

| Type     | Usage                                  |
|----------|----------------------------------------|
| `feat`   | A new feature                          |
| `fix`    | A bug fix                              |
| `docs`   | Documentation changes                   |
| `style`  | Formatting, white-space (no logic change) |
| `refactor` | Code change that neither fixes nor adds  |
| `perf`   | Performance improvement                |
| `test`   | Adding or updating tests               |
| `build`  | Build system or dependency changes      |
| `ci`     | CI/CD configuration changes            |
| `chore`  | Maintenance tasks                      |
| `revert` | Reverting a previous change            |

### Scope (Optional)

A scope identifies the affected module. Common scopes include:

- `auth`, `escrow`, `wallet`, `payments`, `kyc`, `dispute`, `notifications`, `admin`
- `api`, `web`, `infra`, `deps`, `ci`

### Breaking Changes

Add a `!` before the colon to indicate a breaking change:

```
feat(api)!: change transaction ID type from int to Guid
```

### Examples

```
feat(auth): add password reset endpoint
fix(escrow): resolve race condition in fund release
docs: update README with deployment instructions
refactor(wallet): extract balance calculation helper
ci: add code coverage reporting to workflow
test(api): add integration tests for transaction hub
```

---

## Branch Naming

Use descriptive branch names prefixed by type:

| Prefix   | Purpose                             |
|----------|-------------------------------------|
| `feat/`  | New features                        |
| `fix/`   | Bug fixes                           |
| `refactor/` | Code restructuring                |
| `docs/`  | Documentation                       |
| `test/`  | Test additions or changes           |
| `chore/` | Maintenance, deps, tooling          |

Examples:

```
feat/kyc-file-upload
fix/double-release-lock
refactor/escrow-validation
docs/api-endpoints
test/transaction-hub
chore/update-npgsql
```

---

## Development Workflow

1. **Pick a task** from [SPRINT_PLAN.md](SPRINT_PLAN.md) or the project board
2. **Create a feature branch** from `develop`:
   ```bash
   git checkout develop
   git pull
   git checkout -b feat/your-feature-name
   ```
3. **Make changes** following the [coding standards](#coding-standards)
4. **Commit frequently** with descriptive [conventional commit](#commit-message-convention) messages
5. **Keep your branch up to date**:
   ```bash
   git fetch origin
   git rebase origin/develop
   ```
6. **Verify locally** before pushing:
   ```bash
   dotnet build -p:TreatWarningsAsErrors=true
   dotnet test
   ```
7. **Push and open a pull request** targeting `develop`

---

## Pull Request Process

1. **Title** should follow Conventional Commits format (e.g., `feat(auth): add password reset`)
2. **Description** should include:
   - What the change does
   - Why it's needed (link to issue if applicable)
   - How it was tested
3. **CI checks** must pass (build, tests, code coverage)
4. **Code review** by at least one maintainer is required
5. **Squash merge** into `develop` when approved (keeps history clean)
6. **Releases to `main`** are coordinated by maintainers. The `main` branch is release-gated — only maintainers merge into it, typically after sprint completion or hotfix

---

## Coding Standards

### Architecture

- Follow **Clean Architecture** per module: `Domain → Application → Infrastructure`
- Each module registers its dependencies via a static `AddXxxModule()` extension method
- Keep modules independent — use `PayGuard.Shared` for cross-cutting concerns

### C# Conventions

- **Nullable reference types** are enabled (project-wide via `Directory.Build.props`)
- Use `Result<T>` for domain operations — **do not use exceptions for flow control**
- Use `FluentValidation` for request validation (not Data Annotations)
- Add XML doc comments to all **public** APIs (controllers, services, domain types)
- Prefer `Primary Constructors` for simple DI scenarios
- Use `readonly` fields for injected dependencies
- Follow the existing naming and formatting conventions (enforced by `.editorconfig`)
- **Zero warnings** — any warning is treated as an error

### F# Conventions

- Keep the F# surface area small and test-covered
- Use discriminated unions for state machines and domain events
- Expose a C#-friendly API wrapper for integration (e.g., `applyTransitionByCode`)

### Testing

- Write tests for all new functionality
- Use **xUnit** and **Moq** for mocking
- Prefer `Theory` with `InlineData` for testing multiple cases
- Aim for meaningful test names: `MethodName_Scenario_ExpectedResult`

### Database Migrations

When adding or modifying entities in any module, generate an EF Core migration:

```bash
# From solution root, specifying the target project and startup project
# Example: adding a MigrationName to the Payments module
dotnet ef migrations add <MigrationName> \
    --project src/PayGuard.Payments/PayGuard.Payments.csproj \
    --startup-project src/PayGuard.Web/PayGuard.Web.csproj \
    --output-dir Migrations \
    --context PaymentDbContext
```

If the `--startup-project` has multiple `DbContext` classes, specify the exact context with `--context`.

Available DbContexts for migrations:

| Module | DbContext | Schema | Startup Flags |
|--------|-----------|--------|---------------|
| Identity | `IdentityDbContext` | `identity` | `--context IdentityDbContext` |
| Escrow | `EscrowDbContext` | `escrow` | `--context EscrowDbContext` |
| Wallet | `WalletDbContext` | `wallet` | `--context WalletDbContext` |
| Payments | `PaymentDbContext` | `payments` | `--context PaymentDbContext` |
| KYC | `KYCDbContext` | `kyc` | `--context KYCDbContext` |
| Dispute | `DisputeDbContext` | `dispute` | `--context DisputeDbContext` |
| Notifications | `NotificationDbContext` | `notifications` | `--context NotificationDbContext` |
| Admin | `AdminDbContext` | `admin` | `--context AdminDbContext` |

### Prohibited Patterns

- ❌ `catch (Exception)` without rethrowing or logging
- ❌ Async void (use `async Task`)
- ❌ Magic strings — extract to constants
- ❌ `BypassActorCheck` flags — implement proper authorization

---

## Testing

```bash
# Run all tests
dotnet test

# Run a specific project
dotnet test tests/PayGuard.EscrowEngine.Tests

# Run with code coverage
dotnet test --collect:"XPlat Code Coverage"

# Generate coverage report (requires ReportGenerator)
dotnet tool install -g dotnet-reportgenerator-globaltool
reportgenerator -reports:"**/coverage.cobertura.xml" -targetdir:"coveragereport" -reporttypes:Html
```

### Test Projects

| Project | Focus | Technology |
|---------|-------|-----------|
| `PayGuard.Shared.Tests` | Value objects, enums, shared logic | xUnit |
| `PayGuard.EscrowEngine.Tests` | F# state machine transitions | xUnit + F# |
| `PayGuard.Identity.Tests` | Auth service (JWT, OTP, login) | xUnit + Moq |
| `PayGuard.Escrow.Tests` | Escrow service, event consumers | xUnit + Moq |
| `PayGuard.Payments.Tests` | Payment links (CRUD, expiry, analytics), virtual accounts, webhooks | xUnit + Moq |
| `PayGuard.Web.Tests` | Controllers (unit + integration), hubs, attributes, SignalR | xUnit + Moq |
| `PayGuard.Dispute.Tests` | Auto-escalation service | xUnit + Moq |

---

## Continuous Integration

The project uses **GitHub Actions** for CI. The workflow (`.github/workflows/ci.yml`):

1. **Triggers**: Push to `main`/`develop`, PR to `main`
2. **Setup**: .NET 10 SDK, NuGet package caching
3. **Build**: `dotnet build --configuration Release -p:TreatWarningsAsErrors=true`
4. **Test**: `dotnet test --configuration Release --collect:"XPlat Code Coverage"`
5. **Coverage**: HTML coverage report generated via ReportGenerator and uploaded as artifact

All checks must pass before merging.

---

## Architecture Decisions

See [docs/adr/](docs/adr/) for all Architecture Decision Records (ADRs):

| Document | Topic |
|----------|-------|
| [ADR-000](docs/adr/000-architecture-decision-records.md) | ADR Index & Overview |
| [ADR-001](docs/adr/001-data-architecture-event-broker-and-object-storage.md) | Event Broker & Object Storage Architecture |

---

*PayGuard — Pay First Without Risk.*
