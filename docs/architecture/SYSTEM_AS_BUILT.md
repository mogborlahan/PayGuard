# PayGuard — System As-Built

> **Generated:** July 25, 2026  
> **Last Updated:** November 12, 2026 (see the November 12 NIN HMAC addendum at the end of §14)
> **Scope:** Full PayGuard solution — .NET 10 backend, F# 10 escrow engine, React Native mobile app, HTML/JS admin app
> **Validation note:** Latest audit results are in [`PROJECT_HEALTH_AUDIT.md`](../operations/PROJECT_HEALTH_AUDIT.md); implementation descriptions below are not a live deployment sign-off.
> **Built to spec:** `docs/System Specs/` (Escrow Orchestration, Dispatch Architecture, Delivery & Return Flow, Session Management, Trust Score System v2)

---

## 1. Repository & Service Map

```
PayGuard.slnx          → Main solution (User API + all modules)
PayGuard.Admin.slnx    → Admin API solution
PayGuard.User.slnx     → User API/backend solution

src/PayGuard.Web/           → User-facing REST API (port 5001)
src/PayGuard.AdminApi/      → Admin REST API + React admin console (port 5002)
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
| `AspNetUsers` | User accounts | `Id`, `Email`, `FirstName`, `LastName`, `KYCStatus`, `TrustScore`, `DeviceId`, `EscrowIdentityId`, `CredentialVersion`, `NinVerified`, `BvnVerified`, `FaceMatched`, `NinHash`, `BankName`, `BankAccountNumber`, `UserType` |
| `AspNetRoles` | Role definitions | `Id`, `Name` (SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, ConfigApprover, Buyer, Seller) |
| `user_sessions` | Active/inactive sessions | `Id`, `UserId`, `Status`, `CurrentJti`, `RefreshTokenHash`, `RefreshTokenFamilyId`, `ActiveRole` (Buyer/Seller the session was created with), `IdleExpiresAt`, `AbsoluteExpiresAt` |
| `session_event_logs` | Append-only session audit | `Id`, `SessionId`, `UserId`, `EventType`, `Metadata`, `CreatedAt` |
| `refresh_token_usage_log` | Append-only token usage audit | `Id`, `SessionId`, `TokenFamilyId`, `Jti`, `UsedAt`, `IpAddress`, `Result` (0=VALID, 1=REUSE_DETECTED) |

### 2.2 Escrow Schema (`escrow.*`)

| Table | Description | Key Columns |
|-------|-------------|-------------|
| `transactions` | Escrow transactions | `Id`, `BuyerId`, `SellerId`, `Amount`, `Status`, `Deadline`, `InspectionWindowEnd` |
| `delivery_records` | Delivery tracking | `Id`, `TransactionId`, `Status`, `RiderOrBusName`, `RiderOrBusPhone`, `SellerPin`, `BuyerPin`, `FullCodeHash` (persisted only — **never exposed by any client-facing API**; the API projects `DeliveryRecordDetailResult`, which omits it), `DispatchCallSid`, `DeliveryCallSid`, `HandoffPhotoUrl`, `ReissueCount` |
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
| `audit_logs` | Admin action audit | `AdminId`, `Action`, `EntityType`, `EntityId`, `Details`, `CreatedAt`, `ActorType`, `PreviousHash`, `RecordHash` (hash-chaining for tamper detection) |
| `system_configurations` | Key-value config store | `Key` (unique), `Value`, `Description`, `UpdatedAt`, `Version` |
| `system_configuration_history` | Config change history | `Key`, `OldValueMasked`, `NewValueMasked`, `ChangedBy`, `ChangedAt`, `Reason`, `Action`, `NewVersion`, `ApprovalStatus` |
| `approval_requests` | Pending approval queue | `RequestType`, `TransactionId`, `Amount`, `Status` |
| `break_glass_access` | Break-glass access requests | `RequestedBy`, `Aspect`, `Reason`, `Status`, `ExpiresAt`, `IsDrill` |
| `error_events` | Structured error/exception events | `Source`, `Category`, `Severity`, `Message`, `CorrelationId`, `IsResolved` |
| `immutable_audit_outbox` | Durable immutable-audit queue (drained by the audit worker) | `AuditLogId`, `ActorId`, `Action`, `AttemptCount`, `NextAttemptAtUtc`, `ClaimedAtUtc`, `DeliveredAtUtc`, `LastError` |
| `immutable_audit_worker_heartbeat` | Audit-worker health evidence | `Id` (identity-by-default), `LastSeenAtUtc`, `ProcessedCount`, `DeliveredCount`, `FailedCount`, `LastError` |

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
Buyer-rider flow ("Rider is Here"): InTransit → RiderArrived
    (outbound call to rider announces buyer's 6-digit code → buyer enters it in-app)
    RiderArrived → DeliveryConfirmed (same confirm-delivery endpoint as legacy PIN)
Soft re-call: RiderArrived → RiderArrived (re-announce same code — no state change)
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

**Cancelled transaction → link disabled.** Cancelling an escrow transaction cancels
the linked payment link so it can no longer be redeemed/paid:
- Controller cancels call `PaymentLinkService.CancelLinkByTransactionAsync` directly
  (best-effort — link bookkeeping can never fail the cancellation).
- Background auto-cancels (`TransactionAutoCancelService`) publish
  `transaction.cancelled`, which `TransactionCancelledLinkConsumer` (Web host)
  consumes to cancel the link the same way.
- The lazy guard `IsLinkedTransactionCancelled` on both the redeem endpoint and the
  `/pay/{token}` landing page is the safety net for any path that slips through
  (no-op for active/paid/absent links).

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

### 5.5 Active Role — the session's role is the source of truth

Accounts are dual-role (every user holds both `Buyer` and `Seller`). Which role the
JWT's `ClaimTypes.Role` carries is the **active role**, and it is what `RequireRole`
gates on — a UI showing Seller mode with a Buyer JWT gets `403 Access denied.
Required role: Seller`. The active role therefore lives on the **session**, not on
client-side guesses.

| Path | JWT role minted | Session `ActiveRole` |
|------|----------------|----------------------|
| `Login` | `roles.FirstOrDefault()` → **Buyer** (default view) | `primaryRole` (Buyer) |
| `SetupCredentials` (registration) | `Buyer` | `Buyer` |
| `SwitchRole` | requested `newRole` | `newRole` |
| `Refresh` | **`session.ActiveRole`** (fallback: `roles.FirstOrDefault()`) | unchanged (same session) |

Why refresh honors the session:
> Before `AddActiveRoleToUserSession`, refresh minted with `roles.FirstOrDefault()`
> (= Buyer for dual-role accounts). A user in Seller view whose token expired got
> silently demoted to Buyer on refresh → the next seller-gated call 403'd with
> "Access denied. Required role: Seller" even though the UI still showed Seller.

Response contract: every auth response (`login`, `switch-role`, `refresh`) now
includes `activeRole` so clients never guess. Clients must default the UI to
**Buyer** at login (matching the JWT) and only enter Seller view via the role
toggle, which re-mints a proper Seller token through `SwitchRole`.

Migration/backfill: `AddActiveRoleToUserSession` added the column; existing
sessions were backfilled from `session_event_logs` CREATED metadata (`role`).
Sessions with no recoverable role fall back to `roles.FirstOrDefault()` (Buyer).
Concurrency limit (1 active session/user) means `ActiveRole` always reflects the
last login/switch — there is never a stale second session to disagree with.

### 5.6 Session revocation must actually kill the token (jti fixes)

Two pre-existing bugs meant session revocation never invalidated a live access
token; both are fixed as part of the admin Sessions feature:

1. **`CreateSessionAsync`/`RefreshTokenAsync` stored a random GUID as
   `CurrentJti`** instead of the access token's real `jti` (the `jti:{jti}` reverse
   index, the per-request DB fallback `CurrentJti == jti`, and jti blacklisting all
   key off it). Both now derive `CurrentJti` from the actual token
   (`ExtractJti` with a random fallback).
2. **The JWT middleware read the `sub` claim via `FindFirst(JwtRegisteredClaimNames.Sub)`**,
   but the JwtBearer default inbound claim map renames `sub` →
   `ClaimTypes.NameIdentifier`, so the user-blacklist and session-status checks
   never ran — `revoke-tokens` and session revocation had no effect on access
   tokens. Both `PayGuard.Web` and `PayGuard.AdminApi` now read
   `NameIdentifier ?? Sub`.

Admin force-revoke (`POST /api/v1/admin/sessions/{id}/revoke`) therefore: marks
the session Revoked (authoritative), removes the Redis cache entry, **blacklists
the token's jti** (TTL ≥ configured `Jwt:ExpiryMinutes`, so the entry outlives the
token), and publishes `session:revoked` for SignalR force-close. The web app
additionally derives its active role from the token's `active_role` claim on
reload (`decodeJwtRole`), so the UI can never desync from the JWT.

### 5.7 Session cache consistency + legacy-jti visibility

- **Token refresh repoints the Redis indexes.** `RefreshTokenAsync` now removes
the old jti reverse index (`jti:{oldJti}`) and re-caches the session with the new
token's jti before handing the rotated token out, so the per-request session check
matches immediately and the previous token's jti can no longer pass.
- **`CurrentJtiLegacy` flag.** `user_sessions.CurrentJtiLegacy` is set when a
token's jti cannot be parsed (fallback random value) and cleared on any successful
refresh that stores a real jti. The migration backfill flags every ACTIVE session
at deploy time — pre-fix sessions stored a random GUID in the *same format* as a
real jti, so they are not distinguishable in SQL (cross-referencing
`refresh_token_usage_log`/`session_event_logs` yields no discriminator either: the
usage log's Jti column mirrors `session.CurrentJti` and the fix has no timestamp
marker in the data). Two mechanisms keep the badge honest:
  - **Self-heal.** When the per-request session check PASSES for a flagged
  session, the token's real jti just matched the DB — the flag was a false
  positive, so the middleware clears it (`CurrentJtiLegacy` rides in the Redis
  `SessionCacheEntry`, so this fires once the session's cache entry refreshes,
  ≤15 min after deploy, or immediately for runtime parse-failure flags).
  - **Refresh clears.** Storing a real jti on rotation clears the flag.
  In a clean deploy (fix + migration shipped together) every flagged session
  genuinely forces one re-login. The admin Sessions view shows a `legacy jti`
  badge for flagged rows so ops can see which sessions predate the fix.
- **Token rotation kills the previous access token.** Refresh unlinks the old
token's jti (DB `CurrentJti` now points at the rotated token, and the `jti:{oldJti}`
reverse index is dropped), so a refreshed session's previous access token is
rejected immediately instead of lingering until natural expiry. Clients that
auto-refresh on 401 always use the latest token, so this only affects code that
reuses an access token across a refresh.
- **Session self-management API remains backend-only.** `GET /api/v1/auth/sessions` lists the caller's own sessions and `POST /api/v1/auth/sessions/{id}/revoke` revokes a stale session. The user-facing web My Sessions card/modal was removed; operational session management remains in the admin portal.
- **Expiry sweep cleans the jti index.** `SessionExpiryService` (15-min
background sweep, hosted in Web + AdminApi) marks idle/absolute-expired sessions
ExpiredIdle/ExpiredAbsolute with audit events and removes the Redis entry
including the `jti:{jti}` reverse index, so an expired token is rejected without a
DB fallback.
- **Dashboard `ActiveSessions` metric.** The admin dashboard now shows a live
count of sessions with `Status = Active` (click-through to the Sessions view with
the Active filter), giving ops a one-glance read on live sessions that would pass
the session check.

---

## 6. External Integrations — Real vs Mocked

| Integration | Status | Implementation |
|-------------|--------|----------------|
| **Paystack** (payments) | ✅ **Real** | `PaystackClient.cs` — initialize/verify/deactivate transactions, virtual accounts |
| **Prembly** (KYC) | ✅ **Real** | `PremblyIdentityVendor.cs` — BVN, NIN, face match verification |
| **IVR callback endpoint** | ✅ **Implemented** | `IvrWebhookController.cs` — `POST /api/delivery/ivr-webhook` (unversioned; the URL the gateways hand providers). Anonymous, authenticated by signature and fail-closed: Twilio's `X-Twilio-Signature` against `Twilio:AuthToken`, else `X-Payguard-Signature` (HMAC-SHA256 over the raw body) against `Ivr:WebhookSecret`; **503** when neither is configured. Routes DTMF through `VerifyDtmfAsync` and stamps the call log with outcome/duration/recording via `ProcessIvrWebhookAsync`. `Ivr:PublicBaseUrl` makes the callback URL absolute — both providers require it, and Twilio signs that exact URL |
| **Africa's Talking** (voice IVR) | 🔄 **Mock mode** | `AfricaTalkingVoiceGateway.cs` — API wired, uses mock if ApiKey not set |
| **Twilio** (voice IVR) | 🔄 **Mock mode** | `TwilioVoiceGateway.cs` — API wired, uses mock if AuthToken not set; announces the code digit-by-digit when an `announcedPin` is supplied |
| **Asterisk** (voice IVR — self-hosted lab) | ⚠️ **Opt-in, adapter-switchable** | `AsteriskIvrGateway.cs` — writes atomic `.call` files into a shared spool; `payguard-asterisk` compose service + `asterisk-config/` dialplan reads the announced code back digit-by-digit. Activated via Admin → Adapters → IVR (provider `asterisk`); dormant until switched |
| **Asterisk WebRTC** (voice IVR — in-browser riders) | ⚠️ **Opt-in, adapter-switchable** | `AsteriskWebRtcGateway.cs` — same spool mechanics dialing the WS/WebRTC endpoint (`webrtc-rider`, plain `ws://host:5061/ws`). The image's pjproject has no TLS (WSS terminates at an edge proxy in production) **and no SRTP** — the endpoint loads with `media_encryption` unset, so registration/signaling work in-browser but real audio needs an SRTP-enabled Asterisk build (`media_encryption=dtls_srtp` — the line to restore is commented in `pjsip.conf`); dev client at `asterisk-config/webrtc-rider.html` — **outside `wwwroot` on purpose**, so it is not published (DD-T05) |
| **Asterisk ARI** (IVR webhook monitor) | ⚠️ **Opt-in** | `AsteriskAriMonitor.cs` — subscribes to ARI events. The dialplan passes `CALL_SID` as the **Stasis app argument** (`Stasis(payguard,${CALL_SID})` — this build emits no ARI `channelvars`, verified live), the monitor maps `StasisStart` channel-id→SID and **hangs the channel up via `DELETE /ari/channels/{id}`** (Stasis channels are never auto-destroyed), then correlates the `ChannelDestroyed` back to the SID and replays it into `ProcessIvrWebhookAsync` so call logs get real result/duration and cost rows are recalculated |
| **RabbitMQ** (event bus) | ✅ **Real** | `RabbitMqEventBus.cs` — durable queue, retry, dead-letter |
| **Redis** (cache/sessions) | ✅ **Real** | `ConnectionMultiplexer` — session cache, rate limiting, JWT blacklist |
| **PostgreSQL** (database) | ✅ **Real** | EF Core + Npgsql — all schemas |
| **Seq** (logging) | ⚠️ **Optional** | Enabled when `Seq:ServerUrl` is configured |
| **OpenTelemetry** (APM) | ⚠️ **Optional** | Enabled when `Otlp:Endpoint` is configured |
| **MinIO/S3** (storage) | ⚠️ **Implemented, live connectivity unverified** | `IObjectStorageService`/MinIO adapter stores KYC, evidence, and IVR recordings when configured; the Aug 7 audit did not establish a live storage connection |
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
| `TransactionAutoCancelService` | Every 1h | Cancel expired unfunded transactions |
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
| `TransactionCancelledLinkConsumer` | Real-time | On `transaction.cancelled`, cancel the linked payment link (covers background auto-cancels that bypass the controller) |
| `ImmutableAuditOutboxWorker` (dedicated `payguard-audit-worker` process) | Continuous (5s idle poll) | Polls `admin.immutable_audit_outbox` (`FOR UPDATE SKIP LOCKED`, ≤50 rows/batch, stale-claim + retry backoff), writes immutable audit entries to immudb, and maintains an `admin.immutable_audit_worker_heartbeat` row (`LastSeenAtUtc` + processed/delivered/failed counters). Opts into applying `AdminDbContext` migrations at startup when `Database__ApplyMigrationsOnStartup=true` |

### 8.1 On-Demand Infrastructure Services

| Service | Description |
|---------|-------------|
| `EscrowRuleOverrideService` | Admin-overridable state transitions checked before all 12 F# engine transition methods |

The immutable audit pipeline is split between the API (`PayGuard.Web` / `PayGuard.AdminApi`), which enqueue immutable audit rows into `admin.immutable_audit_outbox`, and the dedicated `payguard-audit-worker` process, which drains that outbox into immudb. This removes fire-and-forget writes from the request path and provides durable delivery state plus a heartbeat for operations monitoring.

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
| Sessions | `/admin/sessions` | User sessions: active role, device, IP, lifecycle + force-revoke (`GET/POST /api/v1/admin/sessions`, `POST /sessions/{id}/revoke` → jti blacklist + Redis cache invalidation + `session:revoked` publish; self-revoke blocked) |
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
- Admin host restriction — network-level, deny-by-default over the whole Admin API host
  (loopback + RFC1918); enforced in Production and Staging; the admin port is loopback-bound
  in `docker-compose.prod.yml` (`ADMIN_API_BIND`)
- Input sanitization filter
- JWT blacklist (instant revocation)
- Concurrency limit enforcement (DB-level unique index)

---

## 12. Testing Strategy

Latest full run (September 22, 2026):
- **Backend:** 1,663 passed, 11 skipped, 0 failed across 9 .NET test projects. The 11 skips are one intentional repository test plus the ten opt-in `RealStackGovernanceTests`, which run against real Postgres/Redis in CI and pass 10/10 when enabled.
- **Backend build:** full Release solution build passed with warnings treated as errors (0 warnings, 0 errors).
- **Mobile TypeScript:** passed (0 errors).
- **Mobile Jest:** 209 passed, 2 skipped, 0 failed across 33 suites (plus 1 skipped suite).
- **Mobile ESLint:** 0 errors, 122 warnings (warnings are style-only, mostly inline-style hints).
- **AdminWeb:** `tsc` (both tsconfigs) + `vite build` clean.

CI runs the client halves of this matrix too (`mobile-client`, `admin-web-build`); both were outside
the pipeline before, along with `api-path-contract`.
- **AdminWeb:** typecheck and production build clean; the served SPA bundle is rebuilt from source.
- **Real-stack governance:** 10/10 against real Postgres and Redis (opt-in `PAYGUARD_TEST_REAL_STACK`); the migration-clone test creates and drops its own database, leaving no scratch schema behind.
- **Web static JavaScript:** syntax checks passed.
- **E2E against the live stack:** smoke 32/32, payment-link 23/23, sessions 11/11, role-switch 14/14, and the mobile QA harness all checks passed. Every harness provisions its own accounts, seeds its own fixtures and deletes them on exit.
- **CI gates:** `endpoint-smoke-e2e` runs the smoke runner against a booted `PayGuard.Web` on every push and PR (route-contract drift fails the build); `deploy-production` depends on it and on `payment-link-e2e`.
- **Coverage:** XPlat Code Coverage → ReportGenerator HTML reports.

---

## 13. Gap Flags

| Gap | Status | Details |
|-----|--------|---------|
| No real telephony provider for IVR | **Medium** | AfricaTalkingVoiceGateway and TwilioVoiceGateway wired but in mock mode; need API credentials for production. Self-hosted **Asterisk** lab provider (`AsteriskIvrGateway`, adapter-switchable from Admin → Adapters → IVR) covers offline/dev voice OTP with zero credentials |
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

### August 6, 2026 — Login clears stale user blacklist (fixes mobile "Incomplete" KYC for verified users)

| Change | Details | Files |
|--------|---------|-------|
| **Login clears the user-level token blacklist** | `RevokeAllUserTokensAsync` (admin revoke-tokens, clear-device, refresh-reuse detection) stores a 7-day `blacklist:user:{id}` entry to kill EXISTING tokens — the documented contract is "the user will need to log in again". But `LoginAsync` never cleared it, so the freshly-minted login token was still rejected by the JWT middleware (`IsUserBlacklistedAsync`) for the full TTL. On mobile this surfaced as a fully-verified user being rendered **"Incomplete"** (every profile/KYC call 401'd → the app's stale-`kycStatus` fallback showed the Complete-KYC banner). `LoginAsync` now clears the blacklist after credentials + device binding verify. Disabled accounts are unaffected: `DisableUser` also sets `LockoutEnd`, which `CheckPasswordSignInAsync` rejects before the clear point. Live-verified: re-set blacklist → login → entry auto-cleared → profile + `/kyc/verification-status` return `Verified` with escrow IDs. 2 regression tests (valid login clears, failed login does not) | `AuthService.cs`, `AuthServiceTests.cs` |

### August 6, 2026 — Dispute step-up fix, Mailpit email adapter, admin UI polish

| Change | Details | Files |
|--------|---------|-------|
| **Step-up no longer auto-logs-out** | Web calls to `[RequireStepUp]`-protected endpoints (open dispute, release funds, change password) returned 401 and the api client treated it as session expiry → logout. `api()` now supports `skipLogoutOn401` (surface the server message, keep the session) and the sensitive actions collect the account password into the `X-Step-Up-Password` header (the step-up alternative path): the dispute form has a dedicated password field, release funds prompts for it, and change-password reuses the current-password input | `app.js`, `transactions.js`, `profile.js` |
| **Mailpit in docker + email adapter** | New `mailpit` container (SMTP sink 1025, web UI 8025) in `docker-compose.yml`; `MailpitEmailService` (SMTP capture, log-stub when `Mailpit:Host` unset) + `SelectorRoutingEmailService` route `IEmailService` through a new `email` adapter selector (providers `mailgun`, `sendgrid`, `mock`, `mailpit`) registered in both Web + AdminApi; the Adapters UI gains an **Email** group (status, active provider, routing, priority, toggle) | `docker-compose.yml`, `.env.example`, `MailpitEmailService.cs`, `SelectorRoutingEmailService.cs`, `Identity/DependencyInjection.cs`, `Web/Program.cs`, `AdminApi/Program.cs`, `AdapterController.cs`, `admin.js`, `admin-adapters.js` |
| **Admin: error event detail modal** | Each row in the Error Events table has a **View** button opening a detailed modal (severity badge, source, message, exception type, HTTP status, correlation ID, user ID, timestamps, full **stack trace** from the new `GET /api/v1/admin/error-events/{id}` detail endpoint) with **Copy** (clipboard with execCommand fallback) and **Close** buttons | `admin.js`, `AdminController.cs`, `ErrorEventsService.cs`, `ErrorEventDTOs.cs` |
| **Admin: audit-log SVG icons** | The Hash-Chain Integrity card's ✓/✗ glyphs and the export-card CTA emojis (⬇ export, 🔎 verify, ⟳ re-verify, plus 📂/♻ in the verify modal) replaced with stroke SVG icons matching the app's icon scheme | `admin.js` |
| **Admin: adapters edit-priority icon** | The ✏️ emoji button on the Adapters priority column replaced with a matching SVG pencil icon (13px, `currentColor`) | `admin.js` |

### August 6, 2026 — Registration flow polish, web forgot-password reset step, mobile KYC self-heal

| Change | Details | Files |
|--------|---------|-------|
| **Web forgot-password reset step** | The web flow only sent the reset code with nowhere to enter it. `forgotPassword()` now moves straight into a reset step (code + new password) calling `POST /auth/reset-password` (`ResetPasswordRequest` = `email`/`resetCode`/`newPassword`) with an in-flight guard — reset codes are single-use server-side, so a double-click can't burn the code | `app.js` |
| **Mobile reset-password wire fix** | Mobile `auth.ts` `resetPassword` sent `code`; the DTO requires `resetCode` — reset was silently broken on mobile. Now sends `resetCode` | `auth.ts` |
| **Reset code is the FULL Identity token, not 6 digits** | `GeneratePasswordResetTokenAsync` returns a ~240-char token and the email template renders it verbatim (`{{RESET_CODE}}`) — but the web reset modal (`maxlength=6 pattern=[0-9]{6}`) and the mobile `ResetPasswordScreen` (`keyboardType=number-pad maxLength=6`) both rejected it, so the reset could never complete. Both inputs are now free-text "paste the code from your email". Live-verified: forgot → read real token from Redis (240 chars) → reset 200 → old password 401 / new password 200. 3 endpoint regression tests + 3 wire-contract tests (`email`/`resetCode`/`newPassword`, legacy `code` key 400s) lock the contract | `app.js`, `ResetPasswordScreen.tsx`, `auth.ts`, `types/index.ts`, `AuthControllerTests.cs`, `PasswordResetWireContractTests.cs` |
| **Admin user view self-heals KYC status** | `AdminController.MapUser` now derives the effective status from components (BVN + payout bank ⇒ `Verified`), mirroring the user-facing self-heal — ops never sees a stale "Incomplete" for an actually-verified user. Never demotes admin-set status. Live-verified (demoted stored status → admin API reported Verified → restored) + 2 regression tests | `AdminController.cs`, `AdminControllerTests.cs` |
| **KYC self-heal on `/kyc/verification-status`** | The endpoint returned the raw stored `KYCStatus` while `/auth/profile` self-healed — a fully-verified user (BVN + payout bank account) with a stale stored status showed **Incomplete** in the mobile app but **Verified** in web. Now mirrors the profile self-heal: derives the effective status from components and persists via the write path's `TryCompleteKycFromComponents`, which also mints the single `EscrowIdentityId` (a self-healed user is never "Verified but ID-less"). Never demotes admin-granted `Verified`; best-effort persist can never fail the read. 2 regression tests added | `KYCController.cs`, `KYCControllerTests.cs` |
| **Mobile KYC component fallback** | `KycScreen` derives verified from components (`bvnVerified && bank account`, or disclosed escrow IDs) matching the backend definition, so a lagging/cached status never renders the banner as Incomplete | `KycScreen.tsx` |
| **Registration flow polish** | Web step counters aligned to "Step X of 6"; mobile steps gained back links, Start Over, and AsyncStorage resume (saved wizard cleared on successful completion) — the NIN → photo → email+OTP → phone+OTP → username/password order was already correct on both platforms | `auth.js`, `RegisterScreen.tsx` |
| **Web Forgot Password link on first load** | Browser E2E found `renderLogin()` (the FIRST login render) omitted the Forgot Password button that `showLoginForm()` (post-tab-click) had — a user who loaded the page cold could never reach password reset. Now both render paths include it. Live browser-verified end-to-end: link click → forgot modal → email submit → reset modal (free-text "Paste the code from your email") → Redis minted a 240-char token → pasted + new password → "Password reset successfully" → login with new password 200 | `auth.js` |
| **Registration wire-contract tests** | `RegistrationWireContractTests` (+12) lock the exact camelCase bodies the TypeScript clients POST to `register`/`set-email`/`verify-email`/`set-phone`/`verify-phone`/`setup-credentials` — key names AND camelCase binding (e.g. `setup-credentials` binds `username`-before-`password` order), so a DTO rename fails loudly instead of silently 400ing the mobile app | `RegistrationWireContractTests.cs` |
| **Mobile auth wire-contract jest tests** | `AuthWireContract.test.ts` (+8) assert the mobile `authApi` posts the exact payloads (incl. `resetCode` never the legacy `code`); `AuthResetLive.test.ts` (+2, guarded by `RUN_LIVE_TESTS=1` + `/health` reachability, skipped otherwise) exercises forgot/reset against the real backend | `AuthWireContract.test.ts`, `AuthResetLive.test.ts` |
| **Unified reset copy** | Mobile Reset/Forgot screens now use the same phrasing as the web modal ("Enter the reset code from the email sent to … and choose a new password") | `ResetPasswordScreen.tsx`, `ForgotPasswordScreen.tsx` |

### August 6, 2026 — Two-step delivery, link cancellation on cancel, register consent gate

| Change | Details | Files |
|--------|---------|-------|
| **Two-step delivery (verify → confirm)** | Code entry now stops at `DispatchConfirmed`/`DeliveryConfirmed`; a separate Dispatch / Package Received step completes the leg. New `ConfirmDispatchAsync` + `VerifyDeliveryCodeAsync`; `confirm-delivery` is the completion step (legacy one-shot PIN still works) | `DeliveryService.cs`, `DeliveryController.cs`, `MockController.cs`, web `transactions.js`/`app.js`, mobile `escrow.ts`/`TransactionDetailScreen.tsx`/`StatusBadge.tsx` |
| **Cancelled transaction cancels linked payment link** | `CancelLinkByTransactionAsync` + controller hook + `TransactionCancelledLinkConsumer` for background auto-cancels + lazy guard on redeem/landing | `PaymentLinkService.cs`, `TransactionsController.cs`, `PaymentLinksController.cs`, `TransactionCancelledLinkConsumer.cs` |
| **Mobile register consent gate** | "Continue" is disabled until the NIN-authorization checkbox is ticked (with an inline hint) | `RegisterScreen.tsx` |
| **Web register consent gate** | Same gating on the web auth register step — Continue stays disabled until the NIN-authorization checkbox is ticked | `auth.js` |
| **Admin App Users action buttons** | Icon-only action buttons replaced with icon + text labeled buttons (View / Enable / Disable) with intent-colored borders and hover states — the icons alone were too faint against dark rows | `admin.js`, `admin.css` |
| **Auto-cancel event coverage** | `TransactionAutoCancelServiceTests` (3 tests) assert the sweep publishes `transaction.cancelled`; `TransactionCancelledLinkConsumerTests` (3 tests) assert the consumer cancels the linked link, survives service failures, and that bus-serialized JSON round-trips. `transaction.refunded` needs no consumer: a funded escrow's link is already Paid (no-op by design) | `TransactionAutoCancelServiceTests.cs`, `TransactionCancelledLinkConsumerTests.cs` |
| **Consumer DI wiring tests** | `TransactionCancelledLinkConsumerDiTests` (2 tests, dedicated factory that re-adds the consumer after the standard factory strips hosted services) verify the consumer is registered as a hosted service and is constructed with the app's own `IServiceScopeFactory`, resolving the same scoped `PaymentLinkService` the controllers use | `TransactionCancelledLinkConsumerDiTests.cs` |
| **Web register consent hint** | Step 1 now shows "Tick the box above to authorize NIN verification and continue" while the consent checkbox is unchecked, matching the mobile screen | `auth.js` |
| **KYC consent gates (BVN + bank account)** | `verify-bvn`, `verify-bvn-with-face`, and `bank-account` now require explicit authorization (`ConsentToBvnVerification` / `ConsentToBankVerification`); declined without it (400) and the grant is recorded in structured audit logs. Mobile + web KYC UIs gate the Verify BVN / Save Account buttons on a consent checkbox with the hint pattern | `KYCController.cs`, `kyc.ts`, `KycScreen.tsx`, `kyc.js` |

### September 1, 2026 — JWT-scheme fix (AdminApi + Web), error-events persistence, LockedBuyerId migration, registration auto-login

| Change | Details | Files |
|--------|---------|-------|
| **JWT Bearer re-asserted as default scheme (AdminApi + Web)** | `AddIdentity` (inside `AddIdentityModule`) registers the `Identity.Application` cookie scheme and, unless re-asserted, makes it the DEFAULT scheme — so every `[Authorize]` endpoint challenged with cookies and ignored the Bearer JWT, 401ing every authenticated request. Both hosts now re-assert JWT Bearer defaults (`DefaultScheme`/`DefaultAuthenticateScheme`/`DefaultChallengeScheme`) AFTER `AddIdentityModule`. Live-verified: admin dashboard/SLA/trends and Web `POST /api/v1/kyc/verify-bvn` now respond `WWW-Authenticate: Bearer` (correct Bearer challenge) instead of a cookie redirect | `PayGuard.AdminApi/Program.cs`, `PayGuard.Web/Program.cs` |
| **Registration auto-login** | `SetupCredentialsAsync` issued a JWT + refresh token but never created a session, so `OnTokenValidated` rejected the fresh token ("session not found") and the app dropped to manual login. It now clears stale user blacklist and calls `CreateSessionAsync` (mirroring `LoginAsync`) so the token is valid immediately; `DeviceId` added to `SetupCredentialsCommand`/`SetupCredentialsRequest`/controller for session device labeling | `AuthService.cs`, `DTOs.cs`, `AuthRequests.cs`, `AuthController.cs` |
| **Error Events persist every logged error** | Previously `error_events` only captured unhandled HTTP middleware exceptions. New Serilog `ErrorEventSink` captures every `Error`/`Fatal` log event into an in-memory `ConcurrentQueue`; `ErrorEventPersistWorker` (hosted service) drains it to `admin.error_events` every 2s (batch ≤200) via `AdminRepository.PersistErrorEvents`. Recursion-guarded (writes directly via repo, logs failures at `Warning`); truncation `Message` 2000 / `ExceptionType` 200 / `CorrelationId` 64. Wired in `PayGuard.Web` (`ErrorSource.WebApi`) + `PayGuard.AdminApi` (`ErrorSource.AdminApi`); uses `ErrorCategoryMapper` so classification matches the exception middleware. Verified `error_events` 0 → 6 | `src/PayGuard.Admin/Infrastructure/Logging/{ErrorEventSink,ErrorEventPersistWorker,ErrorLogEntry,ErrorCategoryMapper}.cs`, `AdminRepository.cs`, `DependencyInjection.cs`, `Directory.Packages.props` |
| **LockedBuyerId migration** | `PaymentLink.LockedBuyerId` existed in the entity/snapshot but no migration ever created it → `42703 column p.LockedBuyerId does not exist`. Removed from snapshot, regenerated `20260901145814_AddPaymentLinkLockedBuyerId` (`payments.payment_links.LockedBuyerId uuid NULL` + index), applied, hosts rebuilt | `PayGuard.Payments/Migrations/20260901145814_AddPaymentLinkLockedBuyerId.cs` |
| **Admin SPA 401 race hardening** | `apiRequest` captures the token each request is sent with; a 401 from a stale in-flight request can't clobber a token refreshed mid-flight (only clears session if the 401's token is still current) | `admin/admin.js` |
| **AdminApi auth diagnostics** | JWT validation failures emit structured `PG_AUTHREJECT` (missing/blacklisted jti, user-blacklisted, session-not-found/invalid) and `PG_CRYPTOFAIL` warnings with path/reason for 401 root-causing | `PayGuard.AdminApi/Program.cs` |

### September 3–18, 2026 — Hardening, error-triage closure, unified stack, docs reorganization

> This addendum records implementation changes shipped after the September 1 section above. Per-session detail lives in `docs/history/SESSION_LOG.md`; the escrow-hardening workstream's own tracker is `docs/escrow-hardening/ESCROWID_HARDENING_ROADMAP.md` (items 22–37).

| Change | Details | Files |
|--------|---------|-------|
| **Error-event triage: 1,377 → 0 unresolved** | All events classified into 11 groups (P1–P11) in `docs/operations/ERROR_EVENTS_TRIAGE.md` and every group fixed/verified/resolved. Real code fixes: P1 audit-chain `CreatedAt` re-stamp under the append lock (`StampAppendedAtUtc`); P2 negative-OFFSET clamps at 4 sites + `AdminRepository` chokepoints; P5 reconciler PK-name tolerance (`<table>_pkey`); P6 `ErrorEventSink` recursive unwrap of EF query-iteration wrappers; P8 `FormatException` → 400 with 4xx at Warning (no stack traces); P11-A `NullByteSanitizingInterceptor` on all 7 module DbContexts (strips NUL from string command parameters; bytea untouched) + `TextInputSanitizer.CleanIdentifier` at the login boundary. Environmental groups (P3 credential storm, P4 immudb stall, P9 reconnects) extinguished by the compose merge and bulk-resolved with true fix dates | `ErrorEventTriageClassifier.cs`, `ErrorEventsService.cs`, `AdminController.cs`, `AuditLog.cs`, `ImmuDbHealthCheck.cs`, `ExceptionHandlingMiddleware.cs`, `ErrorEventSink.cs`, `NullByteSanitizingInterceptor.cs`, `AuthService.cs`, `AdminService.cs`, `UserSessionAdminService.cs`, `PaymentOpsController.cs`, `NotificationService.cs`, `AdminRepository.cs`, `DatabaseMigrationService.cs` |
| **FixedAt trackability + time-to-fix widget** | `ErrorEvent.FixedAt` domain field + PG migration + immutable immudb `fixed_at` column (additive bootstrap); `fixedAt` accepted on both resolve endpoints; admin UI shows fixed date + computed time-to-fix; `GET /error-events/time-to-fix` widget (React + vanilla fallback) using `ErrorEventTriageClassifier` (durable structural predicates, 19 tests) | `ErrorEvent.cs`, `ErrorEventStatusChangeStore.cs`, `ErrorEventsService.cs`, `AdminController.cs`, `ErrorEventTriageClassifier.cs`, `Dashboard.tsx`, `admin/admin.js` |
| **Unified Docker stack** | `payguard-staging` compose project merged into the single `payguard` stack (`652af6b`) — ended the recurring host-port collisions (redis 6379, RabbitMQ 5672, MinIO 9000); Mailpit wired on both API containers; `docker-compose.staging.yml` deleted; E2E scripts updated to single-stack ports | `docker-compose.yml`, `scripts/staging-*` |
| **Migration reconciler hardening** | Existence checks tolerate Postgres-default PK names (`dispute_rulings_pkey` as well as EF-canonical `PK_dispute_rulings`) so out-of-band tables baseline instead of wedging migrations pending forever; user_sessions fresh-DB gap and ConsolidateEscrowIdentity backfill gating fixed (roadmap items 22–23) | `DatabaseMigrationService.cs`, `Migrations/20260804000000_AddMissingUserSessionsTable.cs` |
| **Delegation & audit deep-link program** | Delegation audit rows (Create/Revoke/Expired) with E2E contract verification on staging (`scripts/staging-delegation-e2e.sh` + mobile-contract harness `scripts/mobile-delegation-e2e.cjs`); audit deep-links wired into every destructive-action toast (user delete, session revoke, KYC, rulings, break-glass, disputes escalate/dismiss); SuperAdmin-only app-user deletion (self/last-SuperAdmin guards, reason capture); async-hygiene sweep (no fire-and-forget EF tasks remain) | `DelegationService.cs`, `DelegationRepository.cs`, `AdminController.cs`, admin React/vanilla views, tests |
| **Escrow hardening (roadmap items 22–37)** | Explicit transition validators, directed/open link model with atomic claim + rate limiting, delegation issuance governance (expiry ceiling, concurrency cap, step-up), authorization-version rotation, hash-chained audit for all §28 events, timing-homogenized redemption responses — full trail in the roadmap | see `docs/escrow-hardening/` |
| **Documentation reorganization** | All docs grouped into topic folders (api, operations, security, escrow-hardening, ui, architecture, product, history) with `docs/README.md` as the index; no loose documents anywhere; all referencing paths updated (README, CI, scripts, code XML docs, admin widgets) | `docs/**`, `README.md`, `.github/`, `scripts/` |
| **Health-check fail-fast** | `ImmuDbHealthCheck` bounds the connection phase (not just response) via a linked CTS with a 5s ceiling — stalled checks previously ran ~98s and amplified one immudb stall into 359 error events | `ImmuDbHealthCheck.cs` |

### November 10-11, 2026 - Break-glass expiry fix, P12 triage, error-event backlog cleanup

> This addendum records the November error-event work. Per-session detail lives in `docs/history/SESSION_LOG.md`; the group history and current reviewed remainder live in `docs/operations/ERROR_EVENTS_TRIAGE.md`.

| Change | Details | Files |
|--------|---------|-------|
| **Break-glass expiry fix** | `ExpireStaleBreakGlassSessionsAsync` replaced the failing raw SQL with EF `ExecuteUpdateAsync` against `admin.break_glass_access`, updating only stale Active sessions and stamping `ResolvedAt`/`UpdatedAt`. A real-Postgres regression test seeds stale, future, and expired sessions and asserts only the stale row changes. The 30-minute zero-recurrence gate passed | `AdminRepository.cs`, `BreakGlassExpiryRealStackTests.cs` |
| **Database error classification** | EF command failures without an inner exception now classify as `Database` instead of `Unknown`; `ErrorEventSink` falls back to the inner exception message when the outer message is generic | `ErrorCategoryMapper.cs`, `ErrorEventSink.cs` |
| **P12 triage group** | Added `P12 break-glass-expiry` for `UPDATE BreakGlassAccess` and `relation "breakglassaccess" does not exist`. The classifier checks both `Message` and `StackTrace`, so one event with only a correlation-id message was correctly moved out of `P11 residual` | `ErrorEventTriageClassifier.cs`, `ErrorEventTriageClassifierTests.cs` |
| **Dry-run backlog resolver** | `scripts/resolve-error-backlog.ps1` reads open events through the admin API, groups by known signatures, prints counts/samples in dry-run mode, throttles writes, retries transient failures, and applies through the audited per-event status endpoint with true `FixedAt` values. Pagination stops on a short page instead of relying on the immudb `totalCount` | `scripts/resolve-error-backlog.ps1` |
| **immudb count fallback** | `ImmuDbErrorEventStore.QueryAsync` returns null when the correlated `COUNT(*)` query fails (immudb cannot resolve the `event_id` reference) so `ErrorEventsService` falls back to PostgreSQL instead of returning an empty list | `ImmuDbErrorEventStore.cs`, `ImmuDbErrorEventStoreTests.cs` |
| **Backlog cleanup result** | 5,036 rows resolved through the audited endpoint: break-glass 2,222, outbox missing 1,830, outbox loop 915, Sep-29 outage 50, wrapper 18, mobile 1. Final state is 31 open, 6,420 fixed, 6,451 total; the 31 are the reviewed historical `other` remainder. The immutable status store matches PostgreSQL with 6,420 distinct fixed ids and 0 missing Fixed rows | `docs/operations/ERROR_EVENTS_TRIAGE.md`, `.tasks/error-events-backlog.md` |

### November 11, 2026 - Mobile OTP verification and 7-day activity chart

> Mobile submodule commits `ebde6fd` (OTP/dashboard) and `3cbac2b` (button shadows); parent pointer `6471b8e` covers the shadow cleanup. Per-session detail lives in `docs/history/SESSION_LOG.md`.

| Change | Details | Files |
|--------|---------|-------|
| **Animated OTP entry** | Register verification now uses borderless digit tiles over a soft gold/iridescent wash. Reanimated drives digit entrance, active lift, completion/success styling, and an error shake with reduced-motion handling. A hidden input preserves OS SMS/email autofill, with platform-specific hints | `OtpInput.tsx`, `babel.config.js`, `jest.setup.js`, `package.json` |
| **Six-digit register verification** | Email and phone OTP steps require exactly six digits, auto-focus the input, disable Verify until complete, clear stale errors while editing, and use shorter "Verify email"/"Verify phone" copy | `RegisterScreen.tsx` |
| **Dashboard 7-day activity** | Replaced the static Transaction Trends block with `WeeklyActivityChart`. The chart derives local calendar-day keys from the full transaction list, counts escrows created per day for the last seven days, highlights today, shows a total, and exposes an accessibility summary. A regression test proves it counts all transactions, not only the recent five | `DashboardScreen.tsx`, `WeeklyActivityChart.tsx`, `DashboardReleaseAndAnalytics.test.tsx` |
| **Button shadow cleanup** | Removed shadows from 11 mobile button styles for a flatter look; OTP tiles and cards retain their elevation | mobile button styles across auth/dashboard/transaction screens |

**Verification:** `npm run typecheck -- --pretty false` passes with 0 errors. The changed suites (`OtpInput`, `RegisterScreen`, `DashboardReleaseAndAnalytics`) pass 12/12. The full mobile Jest run reports 241 passed, 2 skipped, and 6 failed; all six failures are in the pre-existing stale `SettingsServerUrl.test.tsx`, which still expects a `server-editor-input` inside `SettingsScreen` after `04ea124` removed the embedded `ServerAddressEditor`.

### November 12, 2026 - NIN HMAC hardening

> Raw NIN is no longer persisted or cached. Per-session detail lives in `docs/history/SESSION_LOG.md`.

| Change | Details | Files |
|--------|---------|-------|
| **Deterministic NIN lookup/storage** | Registration normalizes the NIN to exactly 11 ASCII digits (spaces/dashes/dots accepted as formatting) and stores only an uppercase hex HMAC-SHA256 in `AspNetUsers.NinHash`. Lookup and duplicate checks use the same deterministic hash, backed by a unique filtered index. `NIN_HMAC_SECRET` must be at least 32 characters and stable | `NinHashingService.cs`, `AuthService.cs`, `IdentityDbContext.cs`, `ApplicationUser.cs` |
| **Legacy NIN schema migration** | `HmacNinHashing` drops `AspNetUsers.NinNumber`, alters `NinHash` to `varchar(64)`, clears legacy plain-SHA-256 hashes (they cannot be re-keyed without the original NIN), then creates `IX_AspNetUsers_NinHash` with a `WHERE "NinHash" IS NOT NULL` filter | `20261112103625_HmacNinHashing.cs`, migration snapshot |
| **Unique-index bootstrap** | Web and Admin API startup bootstrap the same filtered unique index so databases shaped outside EF migrations converge on the same constraint. Failures are caught by the existing bootstrap try/catch | `PayGuard.Web/Program.cs`, `PayGuard.AdminApi/Program.cs` |
| **KYC queue and client cache scrub** | `PendingVerification` carries `NinHash` instead of raw NIN. Web registration sessionStorage and the mobile AsyncStorage draft retain only `ninLast4`; legacy saved `nin` keys are removed. API responses do not expose NIN | `IdentityVerificationService.cs`, web `auth.js`, mobile `RegisterScreen.tsx` |
| **Configuration and docs** | Added `NIN_HMAC_SECRET` to environment examples, CI, production config validation, readiness checks, and compose. Production operators are warned that rotating it invalidates every stored NIN hash | `.env.example`, `.github/workflows/ci.yml`, `scripts/validate-production-config.py`, `scripts/validate-production-readiness.sh`, `docker-compose.prod.yml`, `docs/security/PRODUCTION_OPERATIONS.md` |

**Verification:** `dotnet build PayGuard.slnx` passes with 0 warnings/0 errors. Identity tests 270/270, Web tests 535/535, Shared tests 92/92. The EF-generated SQL was inspected and includes `DROP COLUMN "NinNumber"`, `ALTER COLUMN "NinHash" TYPE varchar(64)`, `UPDATE ... SET "NinHash" = NULL`, and the filtered unique index. `20261112103625_HmacNinHashing` was applied to local Docker Postgres on 2026-11-13; post-migration checks confirm `NinNumber` is gone, `NinHash` is `varchar(64)`, the unique filtered index exists, and the 4 existing users have 0 legacy hashes. Stale pre-change app containers re-created `NinNumber` through their old bootstrap; they were stopped and the column was dropped again, and the current bootstrap no longer adds it.
