# PayGuard — System As-Built

> **Generated:** July 25, 2026  
> **Last Updated:** July 30, 2026  
> **Scope:** Full PayGuard solution — .NET 10 backend, F# 10 escrow engine, React Native mobile app, HTML/JS admin app  
> **Built to spec:** `docs/System Specs/` (Escrow Orchestration, Dispatch Architecture, Delivery & Return Flow, Session Management, Trust Score System v2)

---

## 1. Repository & Service Map

```
PayGuard.slnx          → Main solution (User API + all modules)
PayGuard.Admin.slnx    → Admin API solution
PayGuard.User.slnx     → User mobile-only solution

src/PayGuard.Web/           → User-facing REST API (port 5001)
src/PayGuard.AdminApi/      → Admin REST API + SPA admin portal (port 5002)
src/PayGuard.Shared/        → Cross-cutting: enums, DTOs, abstractions, result types
src/PayGuard.Identity/      → Auth, sessions, JWT, roles, trust score engine
src/PayGuard.Escrow/        → Escrow state machine, delivery, IVR, rider reputation
src/PayGuard.Payments/      → Paystack integration, payment links, virtual accounts, adapter providers
src/PayGuard.KYC/           → Prembly identity verification, document upload
src/PayGuard.Dispute/       → Dispute lifecycle, fault links, evidence, messages
src/PayGuard.Notifications/ → Email/SMS/push notification delivery
src/PayGuard.Admin/         → Admin-specific entities, audit logs, config management
src/FSharp/PayGuard.EscrowEngine/ → F# state machine for escrow transitions
src/FSharp/PayGuard.Fraud/        → F# risk evaluation engine
```

---

## 2. Data Model — Core Schemas

### 2.1 Identity Schema (`identity.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `AspNetUsers` | User accounts | `Id`, `Email`, `FirstName`, `LastName`, `KYCStatus`, `TrustScore`, `DeviceId`, `EscrowId`, `BuyerEscrowId`, `NinVerified`, `BvnVerified`, `FaceMatched`, `NinNumber`, `BankName`, `BankAccountNumber`, `UserType` |
| `AspNetRoles` | Role definitions | `Id`, `Name` (SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, Buyer, Seller) |
| `user_sessions` | Active/inactive sessions | `Id`, `UserId`, `Status`, `CurrentJti`, `RefreshTokenHash`, `RefreshTokenFamilyId`, `IdleExpiresAt`, `AbsoluteExpiresAt` |
| `session_event_logs` | Append-only session audit | `Id`, `SessionId`, `UserId`, `EventType`, `Metadata`, `CreatedAt` |
| `refresh_token_usage_log` | Append-only token usage audit | `Id`, `SessionId`, `TokenFamilyId`, `Jti`, `UsedAt`, `IpAddress`, `Result` (0=VALID, 1=REUSE_DETECTED) |

### 2.2 Escrow Schema (`escrow.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `transactions` | Escrow transactions | `Id`, `BuyerId`, `SellerId`, `Amount`, `Status`, `Deadline`, `InspectionWindowEnd` |
| `delivery_records` | Delivery tracking | `Id`, `TransactionId`, `Status`, `RiderOrBusName`, `RiderOrBusPhone`, `SellerPin`, `BuyerPin`, `FullCodeHash`, `DispatchCallSid`, `DeliveryCallSid`, `HandoffPhotoUrl`, `ReissueCount` |
| `return_records` | Return flow | `Id`, `TransactionId`, `DisputeId`, `Status`, `FaultParty`, `CostResponsibility`, `ReturnPin`, `HandoffPhotoUrl` |
| `rider_reputation` | Rider history | `PhoneNumber`, `TotalDeliveriesCount`, `DisputedDeliveriesCount` |
| `ivr_call_logs` | Append-only IVR audit | `DeliveryRecordId`, `Leg`, `Direction`, `Result`, `CallDurationMs`, `ProviderCallSid` |
| `ivr_rate_limit_counters` | System-wide call limits | `WindowStart`, `WindowType`, `CallCount`, `MismatchCount` |

### 2.3 Scoring Schema (`scoring.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `trust_score_snapshots` | Current materialized score | `UserId` (PK), `StandingScore` (0-100), `StandingTier`, `DisplayedStandingTier`, `ExperienceLevel`, `Trend`, `TotalCompletedTransactions` |
| `trust_score_event_ledger` | Append-only score events | `UserId`, `EventType`, `RawScoreDelta`, `AppliedScoreDelta`, `RunningStandingScoreAfter`, `DisputeSeverity`, `ScoringConfigVersionId`, `ReasonText` |
| `scoring_config_versions` | Versioned config | `VersionLabel`, all curve params, `EffectiveFrom`, `EffectiveTo`, `ApprovedBy` (two-person approval) |
| `score_appeals` | Score dispute appeals | `UserId`, `RelatedEventId`, `Status`, `UserStatement`, `AdminNotes` |
| `dispute_fault_links` | Links disputes to fault | `DisputeId`, `UserId`, `FaultParty`, `Severity`, `AppliedToScore` |

### 2.4 Admin Schema (`admin.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `audit_logs` | Admin action audit | `AdminId`, `Action`, `EntityType`, `EntityId`, `Details`, `CreatedAt` |
| `system_configurations` | Key-value config store | `Key` (unique), `Value`, `Description`, `UpdatedAt`, `Version` |
| `system_configuration_history` | Config change history | `SystemConfigurationId`, `OldValue`, `NewValue`, `ChangedBy`, `ApprovalStatus` |
| `approval_requests` | Pending approval queue | `RequestType`, `TransactionId`, `Amount`, `Status` |

### 2.5 Other Schemas

- `payments.*` — Payment transactions, payment links, virtual accounts
- `dispute.*` — Disputes, dispute messages, dispute evidence, dispute fault links
- `kyc.*` — KYC documents, verification status
- `notifications.*` — Device tokens, notification preferences, notifications

---

## 3. Transaction & Dispute State Machines

### 3.1 Escrow Transaction States

```
Created → PaymentPending → PaymentConfirmed → PaymentFailed (refund)
                                             → Disputed (from any active state)
PaymentConfirmed → AwaitingDispatch → InTransit → Delivered → BuyerReview
BuyerReview → Released (automatic on inspection window expiry or buyer confirm)
            → InspectionFailed → DisputeOpened
Released → Cancelled (if within cancellation window)
         → Completed (settlement confirmed)
Disputed → UnderReview → Resolved (release to one party or split)
                       → Dismissed (reopen escrow)
```

### 3.2 Delivery States

```
AwaitingDispatch → DispatchPinIssued → DispatchCallInProgress
                 → DispatchConfirmed → InTransit → DeliveryCallInProgress
                 → DeliveryConfirmed
Lockout path at any call leg: DISPATCH_LOCKED / DELIVERY_LOCKED
Overdue path: DeliveryOverdue (from InTransit after grace period)
```

### 3.3 Dispute States

```
Open → UnderReview → Resolved → Closed
                    → Dismissed → Reopened (if new evidence)
```

---

## 4. Money Flow & Fee Logic

### 4.1 Payment Link Flow

```
1. Seller creates PaymentLink with Amount, Description, Category, InspectionWindow
2. Backend calculates: Total = Amount + (Amount × 0.01) buyer fee
3. Seller sees: Item Price + Platform Fee (1%) + Your Payout
4. Buyer opens link → initializes Paystack transaction for Total
5. Paystack webhook → Payment.verify → Escrow.create + Payment.complete
6. On release: PlatformFee = 1% × 2 (buyer + seller), net settlement to seller
```

### 4.2 Escrow Settlement Flow

```
Payment → PaystackInitialized → PaystackWebhook (charge.success)
         → Transaction.Funded → KYC/AML check
         → Transaction.Active → Delivery → Release
         → Wallet.Credit(seller) + PlatformFee deducted
         → Transaction.Completed
```

### 4.3 Double-Charge Risk Analysis

**No double-charge risk identified.** The money flow is single-threaded:
- One Paystack authorization per transaction
- One webhook handler per authorization (`charge.success`)
- Escrow release requires explicit confirmation (automatic or manual)
- Disputed releases are routed through admin review

**Potential gap:** If the Paystack webhook is received twice (Paystack retries with same reference), the idempotency key (`payment.TransactionReference`) prevents double-crediting. Verified in `PaystackWebhookHandler.cs`.

---

## 5. Auth & Session Management

### 5.1 JWT Validation Pipeline

```
Request → JWT signature verification → exp claim check
        → JTI blacklist check (Redis) → Session validation (Redis read-through)
        → Session ACTIVE + not expired → Allow
        → Session REVOKED → 401 "Session terminated"
```

### 5.2 Session Lifecycle

```
Login → CreateSessionAsync
      → Revoke old active sessions (transactional, FOR UPDATE row lock)
      → Cache session in Redis (session:{id}, jti:{jti})
      → Return access_token (15min) + refresh_token (7d)

Refresh → Verify hash → Check reuse (Redis read-through)
        → Rotate tokens → Log to refresh_token_usage_log
        → Reuse detected → Revoke ALL sessions → 401

Logout → RevokeAllUserSessionsAsync
       → Clear Redis cache → Blacklist JWT
       → Clear UserConnectionTracker (SignalR tracking)
```

### 5.3 Concurrency Limit

Enforced at DB level: `UNIQUE INDEX IX_user_sessions_user_id_active WHERE Status = 'Active'`
Application-level: `SELECT ... FOR UPDATE` row lock prevents race conditions.

### 5.4 Step-Up Auth

Required for: fund release, payout changes, dispute actions, password changes.
`IStepUpService` → generates short-lived token (5min, single-use, scoped to action type).

---

## 6. External Integrations — Real vs Mocked

| Integration | Status | Implementation |
|-------------|--------|----------------|
| **Paystack** (payments) | ✅ **Real** | `PaystackClient.cs` — initialize/verify/deactivate transactions, virtual accounts |
| **Prembly** (KYC) | ✅ **Real** | `PremblyIdentityVendor.cs` — BVN, NIN, face match verification |
| **Africa's Talking** (voice IVR) | 🔄 **Mock mode** | `AfricaTalkingVoiceGateway.cs` — API wired, uses mock if ApiKey not set |
| **Twilio** (voice IVR) | 🔄 **Mock mode** | `TwilioVoiceGateway.cs` — API wired, uses mock if AuthToken not set |
| **RabbitMQ** (event bus) | ✅ **Real** | `RabbitMqEventBus.cs` — durable queue, retry, dead-letter |
| **Redis** (cache/sessions) | ✅ **Real** | `ConnectionMultiplexer` — session cache, rate limiting, JWT blacklist |
| **PostgreSQL** (database) | ✅ **Real** | EF Core + Npgsql — all schemas |
| **Seq** (logging) | ⚠️ **Optional** | Enabled when `Seq:ServerUrl` is configured |
| **OpenTelemetry** (APM) | ⚠️ **Optional** | Enabled when `Otlp:Endpoint` is configured |
| **MinIO/S3** (storage) | ⚠️ **Not wired** | Schema has `RecordingUrl` fields but no backend integration |
| **Firebase** (push) | 🔄 **Mock mode** | `FirebasePushService.cs` — logs instead of sending |
| **Email (SendGrid)** | ✅ **Real** | `SendGridEmailService.cs` — templated emails |
| **SMS (Twilio)** | 🔄 **Mock mode** | `TwilioSmsService.cs` — uses mock if credentials not set |

---

## 7. Adapter Provider Architecture

Runtime-switchable multi-provider pattern via `IAdapterSelector<T>`:

| Adapter Type | Providers | Config Prefix | Default |
|-------------|-----------|---------------|---------|
| Payment | Paystack, Flutterwave, Mono, Anchor, SunTrust, Providus, VFD, Mock | `payment` | paystack |
| Identity (KYC) | Prembly, MockIdentity | `identity` | Prembly |
| IVR (Voice) | AfricaTalking, Twilio, Mock | `ivr` | africastalking |

**Routing modes:** SingleActive, ManualFailover, AutomaticFailover, UserChoice  
**Config storage:** `admin.system_configurations` table with TTL cache (30s)  
**Admin UI:** Adapter management tab in admin portal

---

## 8. Background Jobs

| Job | Schedule | Description |
|-----|----------|-------------|
| `TrustScoreCalculationService` | Every 1h | Periodic window rolloff and score recompute |
| `TransactionAutoReleaseService` | Every 5min | Auto-release after inspection window expires |
| `TransactionAutoCancelService` | Every 5min | Cancel expired unfunded transactions |
| `PendingPaymentReminderService` | Every 30min | Remind users of pending/unfunded payments |
| `PaymentLinkExpiryService` | Every 15min | Expire payment links past their deadline |
| `NotificationDigestService` | Every 1h | Batch and send digest notifications |
| `RiderReputationRollupService` | Every 24h | Daily recompute of rider dispute counts |
| `DeliveryOverdueCheckService` | Every 10min | Flag overdue deliveries |
| `ReturnDeadlineCheckService` | Every 10min | Enforce return deadlines |
| `SessionExpiryService` | Every 15min | Expire idle/absolute timed-out sessions; log to session_event_logs; clear Redis cache |
| `KycDocumentExpiryService` | Every 24h | Expire stale KYC documents |
| `IvrRecordingCleanupService` | Every 7d | Clean up old IVR recordings from MinIO storage beyond retention period |
| `ConfigChangeListenerService` | Real-time | Listen for Redis pub/sub config changes |
| `TransactionEventConsumer` | Real-time | Consume and process RabbitMQ events |

### 8.1 On-Demand Infrastructure Services

| Service | Description |
|---------|-------------|
| `EscrowRuleOverrideService` | Admin-overridable state transitions checked before all 12 F# engine transition methods |

---

## 9. Mobile App (React Native)

### Screens

| Screen | Description |
|--------|-------------|
| `AuthScreen` | Login/register with NIN-first flow |
| `DashboardScreen` | Overview stats, active escrows, quick actions |
| `TransactionsScreen` | List of transactions with search/filter |
| `TransactionDetailScreen` | Transaction detail with timeline, deadline timer, receipt |
| `WalletScreen` | Balance, holds, transaction history |
| `KycScreen` | Identity verification, document upload, status |
| `DisputesScreen` | Open disputes list |
| `DisputeDetailScreen` | Dispute evidence, messages, resolution |
| `NotificationsScreen` | Notification list, preferences (rename "Devices" → "Preferences") |
| `ProfileScreen` | User profile with avatar, escrow ID, phone number |
| `TrustScoreScreen` | Two-axis display: Experience Level + Standing Tier |
| `TrustScoreDetailsScreen` | Factor breakdown, recent changes, appeal |
| `PaymentLinkScreen` | Payment link creation (fee visibility) |

---

## 10. Admin App (SPA)

### Pages

| Page | Endpoint | Description |
|------|----------|-------------|
| Dashboard | `/admin/` | KPIs, trends, SLA metrics |
| Users | `/admin/users` | User list, details, role assignment, device binding |
| Transactions | `/admin/transactions` | Transaction oversight, manual release |
| Disputes | `/admin/disputes` | Dispute resolution, evidence review |
| KYC | `/admin/kyc` | Identity verification review, document approval |
| Rider Reputation | `/admin/riders` | Rider performance metrics |
| Payment Links | `/admin/payment-links` | Link analytics, management |
| Pending Approvals | `/admin/approvals` | Approval queue, release authorization |
| Audit Logs | `/admin/audit` | Admin action audit trail |
| Configuration | `/admin/config` | System configuration management |
| Mock Settings | `/admin/mock` | Mock mode toggle + E2E test runner |
| Adapters | `/admin/adapters` | Provider routing management |

---

## 11. Security Practices

- JWT short-lived (10-15min) + refresh token rotation + reuse detection
- Session read-through cache (Redis + DB fallback)
- Device binding (hardware-bound DeviceId)
- Step-up auth for sensitive actions
- Rate limiting (Global, Auth, Webhook tiers)
- CORS restricted in production
- Security headers middleware (HSTS, XSS, CSP)
- VPN/proxy detection middleware
- Admin host restriction (localhost/VPN only)
- Input sanitization filter
- JWT blacklist (instant revocation)
- Concurrency limit enforcement (DB-level unique index)

---

## 12. Testing Strategy

- **578+ automated tests** across 10+ test projects
- **Unit tests:** Service-layer logic, state machines, scoring engine
- **Integration tests:** Controller endpoints via `CustomWebApplicationFactory`
- **E2E smoke tests:** k6 scripts (`scripts/e2e-smoke-test.js`, `scripts/e2e-mobile-flow-test.js`)
- **E2E payment-link flow test:** Node script (`scripts/e2e-payment-link-flow-test.js`) — verifies, declines, redeems, and funds a payment link end-to-end against a live backend
- **Coverage:** XPlat Code Coverage → ReportGenerator HTML reports

---

## 13. Gap Flags

| Gap | Status | Details |
|-----|--------|---------|
| No real telephony provider for IVR | **Medium** | AfricaTalkingVoiceGateway and TwilioVoiceGateway wired but in mock mode; need API credentials for production |
| WebSocket force-close on session revocation | ✅ **Implemented** | `AuthService.RevokeAllUserSessionsAsync()` publishes JSON payload with embedded connection IDs to Redis `session:revoked` channel; `AdminSessionRevocationListener`/`WebSessionRevocationListener` subscribe and force-close via `IHubContext` |
| IVR recording storage in MinIO | ✅ **Implemented** | `IvrRecordingService.cs` downloads provider recordings and re-uploads to MinIO; `IvrRecordingCleanupService` handles retention |
| Configurable rules engine | ✅ **Implemented** | `RuleDefinition` entity + `EscrowRuleOverrideService` — admin can override any F# transition via admin UI/API; 11 default transitions seeded |
| Session expiry background job | ✅ **Implemented** | `SessionExpiryService.cs` — 15min interval, expires idle/absolute sessions, logs to `session_event_logs`, clears Redis |
| No multi-party release (royalty splits) | **Low** | Single buyer → single seller only |
| No daily WINDOW_ROLLOFF job | **Low** | Handled by periodic TrustScoreCalculationService |
| Device fingerprint beyond DeviceId | **Low** | Spec calls for user-agent + TLS fingerprinting |

---

## 14. Changelog — Recent Changes (July 2026)

### July 30, 2026 — Mock Flow, Delivery PIN, Mobile Alignment

| Change | Details | Files |
|--------|---------|-------|
| **Mock dispatch PIN fixed** | Changed from random GUID-based PIN to hardcoded `111111` for predictable mock testing | `MockFlowController.cs` |
| **Mock confirm-delivery** | Rewrote to use raw SQL (bypasses EF Core change-tracking issues causing `DbUpdateException`) | `MockFlowController.cs` |
| **Web: Confirm Delivery button** | Added inline "Confirm" button in buyer's transaction list when dispatch is submitted | `transactions.js` |
| **Web: Rider column** | Added Rider name/phone column to transaction list table | `transactions.js`, `DTOs.cs`, `EscrowService.cs` |
| **Web: Buyer/seller transaction views** | Split into role-specific endpoints (`buyer-transactions`, `seller-transactions`) with role-based labels | `transactions.js`, `TransactionsController.cs` |
| **Web: Dispatch button greyed out** | After dispatch, button shows disabled "Dispatched" instead of hiding | `transactions.js` |
| **Web: Delivery PIN shown** | Mock dispatch returns PIN `111111` in response for UI display | `MockFlowController.cs` |
| **Web: Mock action buttons** | Added M-Fund, M-Dispatch, M-Confirm, M-Release buttons (toggled via `/mock` chat) | `transactions.js`, `mock-flow.js` |
| **Web: Role-based transaction counts** | Dashboard shows "Purchases" for buyers, "Sales" for sellers | `transactions.js`, `dashboard.js` |
| **Web: Security headers** | CSP, HSTS, XSS protection middleware added to both APIs | `SecurityHeadersMiddleware.cs` |
| **Admin: User enrichment** | Transaction lists now show real buyer/seller names instead of raw IDs | `AdminController.cs` |
| **Admin: Lockdown retirement** | Removed deprecated `global`, `releases`, `disputes` lockdown aspects | `LockdownController.cs` |
| **Admin: Mock auto-create users** | Mock escrow runner auto-creates buyer/seller if they don't exist | `MockController.cs` |
| **Admin: KYC dashboard filter** | Dashboard only counts `BusinessRegistration` documents for pending KYC | `DashboardService.cs` |
| **Admin: Font refresh** | Switched from Geist to Comfortaa (UI) + JetBrains Mono (code) | `admin.css`, `admin.js`, `index.html` |
| **Admin: Kill script fix** | Rewrote `kill-ports.ps1` to find processes by port (netstat) instead of broken process-name matching | `kill-ports.ps1`, `kill-port-5002.ps1` |
| **Startup: Double-instance fix** | Replaced broken PowerShell kill script with direct port-based process killing in `start.bat` | `start.bat` |
| **Mobile: Rider info** | Added rider name/phone display in transaction list cards | `TransactionsScreen.tsx` |
| **Mobile: displayStatus** | Uses `displayStatus` for StatusBadge (shows "Dispatched" instead of "InProgress") | `TransactionsScreen.tsx` |
| **Mobile: Mock flow endpoints** | Added 8 mock API endpoints to escrow service | `escrow.ts` |
| **Mobile: Type updates** | Added `displayStatus`, `riderName`, `riderPhone`, `buyerPhone`, `sellerPhone` to TransactionResult | `types/index.ts` |
