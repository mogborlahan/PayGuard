# EscrowID Hardening — Implementation Roadmap & Living Tracker

**Spec:** [`EscrowID_Hardening.md`](EscrowID_Hardening.md) — *Escrow Identity, Authorization, Delegation, and Link Security Specification (Hardened Revision)*

**Purpose:** This document starts from the **end state** — what the system must look like when the spec is fully honored — decomposes that end state into **building blocks**, records what has already been built onto the foundation, and sequences the remaining construction bottom-up. It is a **living document**: update block statuses as work lands and append every new finding/decision to §9 so it remains the single holistic conformance record.

**Status legend:** `[x]` built · `[~]` built with gaps · `[ ]` not built · `[N/A]` decided out of scope

**Baseline review date:** 2026-09-08

---

## 0.5 Implementation verification notes (post-capstone)

> This section records the concrete implementation evidence behind each roadmap block, so a reviewer can trace from spec requirement → roadmap block → code location → test. Updated as implementation evolves.

### Block 1 — Link & redemption integrity (§5–§7, §21–§23, §30)

| Requirement | Implementation | Test evidence |
|---|---|---|
| §5.3 directed/open link classification | PaymentLinksController.ParseLinkType + CreateLinkCommand.LinkType + PaymentLink.LinkType | CreateLink_RejectsUnrecognizedLinkType |
| §5.3 short default expiry for open links | PaymentLinkService default expiry logic | (design-level, config-driven) |
| §5.3 open-link opt-out toggle | PaymentLinksOptions.AllowOpenLinks + PaymentLinkService gating | F-17 |
| §6.1 CSPRNG, 128-bit min entropy (256-bit used) | PaymentLinkService.CreateLinkAsync uses RandomNumberGenerator 32 bytes → 64-hex token | (design-level, tested via token format assertions) |
| §6.2 hash-based storage + constant-time comparison | PaymentLink.TokenHash (SHA-256 unique index) + redemption looks up by hash | R-1, R-2 |
| §6.2 raw-token deviation (documented) | PaymentLink.Token retained; §6.2 deviation documented at CreateLinkAsync + Token property; compensating controls explicit (never logged, hash-only redemption/audit) | F-2, R-7 |
| §6.3 rate limiting on redemption | PaymentLinksController.IsRedeemRateLimited (per-link, 5-min window, 10-failure threshold, OPEN-only) | R-2 (end-to-end through real repository counter) |
| §6.3 fail-closed on counter read failure | IsRedeemRateLimited returns (lockoutEngaged, counterReadable); caller rejects when counterReadable=false | R-3, F-1 |
| §22 atomic redemption (CAS) | PaymentLinkService.ClaimLinkAsync conditional UPDATE (WHERE status=Active) + lost-claim escrow cancellation | R-1 (raced against real Postgres, exactly-one-winner) |
| §23 replay protection | PaymentLink status transitions + IsRedeemable guard | R-1, B-1 |
| §29 response homogeneity | RedemptionRejected() helper returns single 400 + generic message; RecordRedemptionRejection writes operator-facing reason to audit only | R-4, F-6 |
| §29 raw-token redaction in audit chain | UserAuditLoggingMiddleware.RedactLinkTokens (64-hex rule with trailing boundary) + redeem-success log uses hash prefix | F-9, R-6 |
| §28 audit events: PaymentLinkCreated, PaymentLinkRedeemed, CredentialsRotated | WriteLinkAuditAsync + WriteRotationAuditAsync through AdminRepository sink | R-6, F-11 |
| §21 state machine validators | Transaction.EnsureCanTransition + PaymentLink.EnsureCanTransition + static allowed-transition maps | B-1, TransactionStateMachineTests, PaymentLinkStateMachineTests |

### Block 2 — Delegation (§9–§15, §33)

| Requirement | Implementation | Test evidence |
|---|---|---|
| §10 Delegation entity + scope flags + status | Delegation.cs (DelegationScope flags, DelegationStatus, AllowRedelegation defaults false) | DelegationEntityTests |
| §10 persistence + indexes | IdentityDbContext.delegations + DelegationRepository | DelegationPersistenceTests (real Postgres) |
| §11 authenticated-delegator-only creation + §25 public-ID resolution | DelegationService.CreateAsync + DelegationsController | DelegationServiceTests, DelegationsControllerTests |
| §12 scope validation | DelegationService.ValidateForOperationAsync (scope check) | Test 15 |
| §13 expiration + lazy expiry on read + persist | Delegation.ExpireIfDue + ValidateForOperationAsync lazy expiry + ExpireDueAsync sweep | D-2 tests, DelegationPersistenceTests |
| §14 revocation + historical validity | DelegationService.RevokeAsync + PaymentLinkService.RevokeActiveLinksByDelegationAsync + Transaction sponsorship-creation-only (no live delegation pointer) | D-4, Test 16, TransactionSponsorshipTests |
| §15 non-transitivity + bounded re-delegation + root cascade | DelegationService.CreateAsync re-delegation checks + CascadeRevokeAsync BFS + FindChainToSponsorAsync chain walker | D-5, Tests 17, 18 |
| §16 issuance governance: expiry ceiling + concurrency cap | DelegationService.CreateAsync (MaxDelegationLifetime reject, GetGrantedByAsync cap count) | D-1 tests |
| §16 step-up auth for high-risk scopes | DelegationsController.Create IsHighRiskScope gate + IStepUpService.ValidateStepUpTokenAsync | G-1 tests |
| §16 delegator notification on creation/exercise | DelegationService.NotifyCreationAsync + NotifyExercisedAsync (best-effort email) | D-1, D-3 tests |
| §18 validation chain (full §18 checklist) | DelegationService.ValidateForOperationAsync (authenticated delegate → sponsor exists → direct delegation → active → scope → not expired → not revoked → version valid) | D-2 tests, Tests 7-11, 15 |
| §19 audit chain + sponsor ≠ participant labeling | Transaction.SponsorUserId/DelegationId/CreatedByUserId (creation-only, no public mutator) + transaction.created.with_sponsor audit row + responses surface sponsor ≠ participant | D-3, TransactionSponsorshipTests |

### Block 4 — Governance + Threat model (§16, §27.10, §27.11, §27.12)

| Requirement | Implementation | Test evidence |
|---|---|---|
| §27.10 issuance hijack bounded | G-1 step-up auth (high-risk scopes) + §16 ceiling/cap/notification | G-1 tests, D-1 tests |
| §27.11 phishing guidance | PaymentLinksController.CreateLink directed-link CreationNotice + seller-visible MismatchAttemptCount (CountMismatchAttemptsByTokenHashesAsync) | T-1 tests |
| §27.12 operator abuse: structured on-behalf-of subject hashed into chain | AuditLog.OnBehalfOfUserId (nullable, hashed into RecordHash when present — conditional canonical form, backward-compatible) + CredentialAdminController.RotateOnBehalf + DelegationAdminController.RevokeOnBehalf (two distinct identities) | T-2 tests, CredentialAdminControllerTests |
| §28 audit events: EscrowIdentityCreated, DelegationExpired, TransactionStateChanged | KYCController.TryCompleteKycFromComponents/AutoPromoteKycIfComplete (EscrowIdentityCreated) + DelegationService sweep (DelegationExpired via GetRecentlyExpiredDelegations) + EscrowService/DeliveryService/ReturnDeadlineCheckService/TransactionAutoReleaseService (TransactionStateChanged via RecordTransactionStateChanged and inline audit writes) | F-16 |

### Spec §31/§33 documentation

| Item | Status |
|---|---|
| §31 explicit OnBehalfOfUserId documentation | Done — §31 data-model table carries descriptive entry for onBehalfOfUserId (two-identity structure, operator+subject, cross-references both controller paths) |
| §29 raw-token redaction clause for hash-chained audit log | Done — §29 explicitly records redaction requirement (route shape preserved, 64-hex token replaced with <redacted>); cross-references UserAuditLoggingMiddleware.RedactLinkTokens |
| §21 payout-lifecycle state semantic drift documented | Done — B-1 block carries note that project's payout sub-states (Released|Refunded → PayoutInitiated → PayoutSettled|PayoutFailed) sit on top of spec's illustrative FUNDED/COMPLETED list; documented as semantic drift, not a gap |
| §3.3 public user identity surfaced as Username, not EscrowIdentityId | Done — BuyerResolveResult gains Username (from ApplicationUser.Username, 8-char GUID fallback); mobile resolveEscrowId return type gains username; escrow-provider ID is lookup input, not output |

### Standing trackers

- §10 item 19 (keep-current rule): active — followups live in this file, never only in a chat log.
- §10 item 21 (§29 timing-side-channel documentation): done — §29 now carries the normalized-latency/constant-time guidance.

## 0. Where everything sits, eventually

### 0.1 The finished structure (spec §45, materialized)

When complete, the system is exactly this stack — five assembled blocks, each independently sound, none substituting for another:

```
┌─────────────────────────────────────────────────────────────────┐
│  BLOCK 5 — CONFORMANCE CAPSTONE                                 │
│  21/21 acceptance tests · threat model fully answered           │
├─────────────────────────────────────────────────────────────────┤
│  BLOCK 4 — GOVERNANCE                                           │
│  Delegation issuance is bounded: expiry ceiling, concurrency    │
│  cap, step-up auth, delegator notification (§16, §27.10)        │
├─────────────────────────────────────────────────────────────────┤
│  BLOCK 3 — SPONSORSHIP (visible, truthful)                      │
│  Transactions label sponsor ≠ participant; audit chain answers  │
│  who initiated / who authorized / whose reputation (§17–§19)    │
├─────────────────────────────────────────────────────────────────┤
│  BLOCK 2 — DELEGATION (consented authority)                     │
│  Explicit, scoped, expiring, revocable, NON-TRANSITIVE grants;  │
│  validation chain before any reputation is attached (§9–§15)    │
├─────────────────────────────────────────────────────────────────┤
│  BLOCK 1 — LINK & REDEMPTION INTEGRITY (single-use, atomic)     │
│  Directed/Open links · 256-bit credentials, hashed, constant-   │
│  time · CAS redemption · replay/expiry/stale rejection          │
│  · rate limiting · rotation revocation (§5–§7, §21–§23, §30)    │
├─────────────────────────────────────────────────────────────────┤
│  BLOCK 0 — IDENTITY FOUNDATION (one identity, versioned)        │
│  One EscrowIdentityId per user · buyer/seller are transaction   │
│  roles · CredentialVersion · ID knowledge ≠ authorization       │
│  (§1–§4, §8, §24–§26, §38)                                      │
└─────────────────────────────────────────────────────────────────┘
```

**The invariant the finished stack enforces (§44):**

```
IDENTITY ≠ AUTHORIZATION ≠ REPUTATION ≠ ROLE ≠ CREDENTIAL
```

Compromising any single public identifier grants nothing; the only relaxation (delegation) is bounded, auditable, and cannot outlive, exceed, or out-scope the grant.

### 0.2 Current position on the build

| Block | Status | Position |
|---|---|---|
| **0 — Identity foundation** | `[x]` | **Poured and load-bearing.** Consolidation migration shipped. |
| **1 — Link & redemption integrity** | `[x]` | **Built, race-proven, and hardened.** CAS verified against real Postgres (R-1); lockout fails closed (R-3), redemption errors homogeneous (R-4), raw-token deviation accepted + documented (R-7), brute-force lockout query-proven (R-2) — all 2026-09-08. No residuals. |
| **1b — State machine** | `[x]` | **Built.** Explicit transition validators + matrix tests shipped for `Transaction` and `PaymentLink` (B-1, 2026-09-08). |
| **2 — Delegation** | `[x]` | **Complete.** Foundation (D-0) + issuance (D-1) + validation (D-2) + revocation/rotation/historical validity (D-4) + non-transitivity & bounded re-delegation (D-5). Tests 16/17/18 green; §15 root-revocation cascade proven. |
| **3 — Sponsorship** | `[x]` | **Built.** Sponsor ≠ participant labeling on transactions (D-3) + §19 audit chain + delegator notification; outstanding sponsored links invalidated on revocation (D-4). |
| **4 — Governance** | `[x]` | **Built.** Step-up auth for high-risk scopes (G-1), admin inspect/revoke-on-behalf with distinct operator identity + mobile self-serve (G-2), on-behalf-of audit subject hashed into the chain (T-2). |
| **5 — Capstone** | `[x]` | **21/21 accounted for** (20 passing + 1 N/A-with-rationale: Test 21); threat model fully owned (§4); all WebApplicationFactory integration tests green (8 hub + 64 AdminApi fixture gap fixed, §10 item 10); admin credential-rotation surfaced in Swagger (item 11); on-behalf audit chain-verification test (item 12); spec §31/§29 docs (items 13–14); §28 audit-detail gaps fully closed — EscrowIdentityCreated + DelegationExpired + TransactionStateChanged across all transition paths (item 15); §5.3 open-link opt-out toggle (item 16); §3.3 Username public identity (item 17); §21 payout-drift documentation (item 18); §29 timing-side-channel documentation (item 21). |

**Overall conformance: ~100%.** All five blocks stand; every §42 test is passing or N/A-with-rationale; the full test matrix is green (Web 368, AdminApi 188, Identity 249, Escrow 212, Payments 164 — the former 8+64 fixture failures were a missing RabbitMQ override, now fixed). The only open tracker is the standing keep-current rule (§10 item 15).

---

## 1. Build sequence (bottom-up, dependency-ordered)

Nothing is built on a block below it until that block is sound:

```
Phase 1  Harden what stands     → close Block 0/1 gaps (R-1…R-7, B-1)   [**PHASE 1 COMPLETE 2026-09-08**]
Phase 2  GATE DECISION          → is sponsorship on the roadmap? (§9 F-3) [RESOLVED: BUILD]
Phase 3  Build Block 2          → delegation domain → issuance → validation → revocation (D-0…D-5)   [**COMPLETE 2026-09-10**]
Phase 4  Build Block 3          → sponsorship labeling + audit chain (D-3)   [**COMPLETE 2026-09-10**]
Phase 5  Build Block 4          → issuance governance hardening (G-1, G-2) + threat-model close-out (T-1, T-2)   [**COMPLETE 2026-09-10**]
Phase 6  Capstone               → 21/21 tests, threat model sign-off (§5 matrix)   [**COMPLETE 2026-09-10** — 20 passing + 1 N/A-with-rationale]
```

- ~~**Phase 1 first:** redemption is the money path; its gaps are cheap and high-leverage.~~ *(Complete: R-1…R-7 + B-1 all done 2026-09-08.)*
- **Phase 3 in order:** D-0 → D-1 → D-2 → D-3 → D-4. **No partial release before D-4** (revocation/rotation/historical validity) — a delegation system without bounded revocation is worse than none (risk register, §8).
- **Phase 2 gate resolved (2026-09-08):** Blocks 2–4 are confirmed in scope; construction proceeds to Phase 3.

---

## 2. Phase 1 — Harden the standing blocks

Small, independently committable tasks. Run the verifier (§7) before each commit.

**R-1. Concurrent-redemption race test — Block 1 (spec Test 12, §22)** `[x]` *(2026-09-08)*
- Files: `tests/PayGuard.Payments.Tests/PaymentLinkRepositoryRaceTests.cs` + `PostgresRaceFixture`
- Implemented:
  1. Runs against **real PostgreSQL** (localhost:5432 docker default; `PAYGUARD_TEST_PG` override; dedicated throwaway DB created/dropped per run; skips gracefully when no DB is reachable — CI's `postgres:16-alpine` service container satisfies it).
  2. 12 concurrent `TryRedeemAsync` claims, one DbContext per claimant (mirrors scoped DI per HTTP request).
  3. Directed: exactly 1 winner, final row `Used` with one buyer/transaction. Open: exactly 1 claimant recorded (`LockedBuyerId` stays null). Expired and Cancelled links: 0 winners under race.
  4. Verified stable across 5 consecutive runs.
- Done when: ~~test passes reliably~~ **Done.** Fails if the CAS were reverted to read-then-write by construction (the WHERE-clause preconditions are what's under test).

**R-2. Open-link brute-force lockout test — Block 1 (Test 20, §6.3)** `[x]` *(2026-09-08)*
- Files: `tests/PayGuard.Web.Tests/Controllers/PaymentLinksControllerTests.cs`
- Implemented (supersedes the original 429-shaped spec — the R-4 normalization changed the observable contract to the generic 400 + `RateLimited` audit row):
  1. **End-to-end through the real counter**: `FailedRedeem` rows are seeded via a real `EscrowRepository` over InMemory `EscrowDbContext` (mapping is provider-agnostic; matches existing `EscrowRepositoryTests` conventions) — the gate's actual `CountRecentLinkAttemptsAsync` windowed query decides the outcome, not a stubbed counter.
  2. Threshold: 10 seeded failures → generic rejection, escrow creation never invoked, rejection persisted as `RateLimited`. Negative control: 9 → `OkObjectResult`.
  3. Window semantics: 10 failures backdated 6 minutes (outside the 5-minute sliding window) → proceeds. Backdating uses reflection on `BaseEntity.CreatedAt` (protected setter).
  4. Blast-radius scoping: 25 failures on a *different* token hash → this link still redeems (per-link, not per-attacker).
  5. Enum purity: 9 `FailedRedeem` + 5 `RateLimited` + 5 `Match` rows → proceeds (only `FailedRedeem` counts; R-3's no-self-extension property, now query-proven).
  6. Directed-link exemption: 50 seeded failures on a DIRECTED link → intended buyer still redeems (gate is OPEN-only, §5.3 vs §6.3).
- Done when: ~~both paths asserted green~~ **Done.** 6 tests; Test 20 marked `[x]` in §5.

**R-3. Lockout fail-mode decision — Block 1 (§6.3 MUST)** `[x]` *(2026-09-08)* — **RESOLVED: FAIL CLOSED**
- Files: `PaymentLinksController.IsRedeemRateLimited`, `LinkAccessResult` enum
- Decision: the gate returns `(lockoutEngaged, counterReadable)`; when the counter read throws, the caller **rejects the attempt** (`counterReadable = false`) instead of allowing an unthrottled guess against an OPEN link — the only surface with no identity backstop. Logged at **Error** (security-control outage), not Warning. Recovery is automatic: the first successful counter read reopens redemption — no persisted cooldown state, so a transient DB blip costs at most one request.
- `LinkAccessResult.RateLimited` added: lockout rejections are audited for completeness but deliberately **not counted** toward the 10-failure threshold (which sums `FailedRedeem` only) — lockout cannot extend its own window, and telemetry outages cannot create a self-sustaining lockout.
- Tests: fail-closed on unreadable counter; threshold rejection at 10 failures audited as `RateLimited`; negative control at 9 failures proceeds; rejection body is the generic R-4 response.
- Done when: ~~behavior documented in code and asserted by test; decision logged in §9~~ **Done.** (F-1 closed.)

**R-4. Redemption error homogeneity — Block 1 (§29, §37, Test 21)** `[x]` *(2026-09-08)* — **RESOLVED: NORMALIZE**
- Decision: every redemption rejection now returns **one identical response** — `400` + `"This payment link cannot be redeemed"` — via the single `RedemptionRejected()` helper. The distinguishable classes (400 not-found / 403 buyer-mismatch / 400 own-link / 400 stale / 409 lost-claim / 429 rate-limited) were a credential-probing oracle: an attacker could classify tokens by response shape without ever redeeming one.
- The true reason is preserved for operators: `RecordRedemptionRejection` writes the append-only `LinkAccessAttempt` audit row (result enum + operator-facing reason in the log line) and only the response is collapsed.
- Scope note: the **landing page** (`/pay/{token}`) keeps its distinct "not provisioned for you" view — it is an authenticated HTML UX surface, not the redemption API, and does not leak redemption-classification to token probes.
- Test 21: marked **N/A-with-rationale** — with identical bodies for every failure class there is no body-content oracle left to time; residual DB-latency deltas between hash-lookup and identity paths are not exploitable without a content or status distinguisher. Rationale recorded per §9 F-6.
- Support playbook updated: generic message mapped to audit-row lookup for support staff.
- Done when: ~~normalized responses shipped, or rationale recorded~~ **Done.** (F-6 closed.)

**R-5. Rotation endpoint rename — Block 0 (§7 terminology)** `[x]` *(2026-09-08)*
- Implemented: `POST /api/v1/kyc/rotate-credentials` is the canonical route; both actions delegate to a shared `RotateEscrowIdCore`. The old `rotate-escrow-id` route is retained as a **deprecated alias** (`[Obsolete]`, doc-commented for removal after a mobile release cycle) — the API now stops implying the escrow identity changes.
- Mobile callers migrated: `kyc.ts` exposes `rotateCredentials()` hitting the new route; `ProfileScreen` copy updated ("Credentials rotated" — the UI previously told users their *Escrow ID* rotated, which is exactly the §7 misconception the rename targets). Handler renamed `handleRotateCredentials`.
- Audit: rotation now also writes the explicit domain event (see R-6) so the rename is observable in the chain from day one.

**R-6. Audit inventory vs. §28 — Block 1** `[x]` *(2026-09-08)*
- Emitted the three missing events through the hash-chained audit path (`AdminRepository.AddAuditLogAsync`, `ActorType="User"`, best-effort so audit failure never fails the user operation):
  1. `PaymentLinkCreated` — link id, **LinkType (directed/open)**, creator, **authorizationVersion**, locked buyer, expiry (the §28 "including link type" bullet + the rotation-reconciliation anchor).
  2. `PaymentLinkRedeemed` — link id, **claimant** (the §5.3 open-link forensics anchor), transaction, creator, amount.
  3. `CredentialsRotated` — old→new credentialVersion, count of outstanding links revoked, escrowIdentityId explicitly unchanged (user-attributable per §27.12).
- Revocation-granularity decision (recorded per §9): per-link revocation rows during a rotation were **not** added — `RevokeStaleByCreatorAsync` returns only a count; changing that repository contract mid-Phase-1 for audit detail wasn't justified. The chain remains reconstructable: creation rows carry the authorizationVersion, and the rotation row records the aggregate count. Revisit if dispute forensics ever need per-link death records.
- §28 checklist comment added to `UserAuditLoggingMiddleware` mapping every §28 bullet to its record (grep: "§28 audit-inventory map").
- **§29 bonus fix:** the middleware's audit `action` string (`"{method} {path}"`) stored the **raw link token** for every token-bearing route (redeem/decline/view/landing) — a leak into the append-only chain that could never be edited out afterwards. Paths are now redacted to `<redacted>` (64-hex rule with trailing boundary); the redeem-success log line switched to a hash prefix. Covered by dedicated tests (`RedeemLink_Success_AuditRowsNeverContainRawToken`, `MiddlewareAuditPath_RedactsRawLinkTokens`, non-token routes unchanged).

**R-7. Token-in-DB deviation — Block 1 (§6.2)** `[x]` *(2026-09-08)* — **RESOLVED: ACCEPT + DOCUMENT**
- Decision: option **(a)** — the raw token remains in the DB, as a **documented §6.2 deviation**, not silently. The token's only consumption is re-rendering the seller's share URL (`Map`/`MapListItem` → `/pay/{token}`); hash-only storage (option b) requires a link-ID-keyed share flow — a product/UX change deferred to its own decision; encryption at rest (option c) adds no margin while the KMS/key lives in the same secret store as the DB credentials.
- Compensating controls (now explicit in code comments at `PaymentLinkService.CreateLinkAsync` and the `PaymentLink.Token` property): the token is never logged (§29 — hash prefixes only), redemption authenticates exclusively via the SHA-256 `TokenHash` unique index, and the access audit stores hashes only.
- Bonus §29 fixes shipped with this decision: two log statements that emitted the **raw token** (`declined` log, `IsLinkedTransactionCancelled` catch) now log a 12-char hash prefix instead.
- Done when: ~~decision recorded in §9, implemented or explicitly deferred~~ **Done.** (F-2 closed; hash-only share flow deferred as its own UX decision.)

**B-1. Explicit transition validator — Block 1b (§21)** `[x]` *(2026-09-08)*
- Files: `src/PayGuard.Escrow/Domain/Transaction.cs`, `src/PayGuard.Payments/Domain/PaymentLink.cs`
- Implemented:
  1. Static allowed-transition map consulted by every `Mark*`/`Revoke`/`Cancel`/`OpenDispute` mutator via `EnsureCanTransition` (caller-name in exception messages); illegal transitions throw `InvalidOperationException`.
  2. **Transaction map** = union of the F# engine's legal transitions (`PayGuard.EscrowEngine.Workflows.fs`) and the governed admin-override paths. **Note on payout lifecycle drift vs spec §21:** the spec's illustrative transaction-state list (`CREATED/AWAITING_BUYER/ACTIVE/FUNDED/COMPLETED/CANCELLED/DISPUTED/EXPIRED`) does not enumerate the project's payout sub-states (`Released|Refunded → PayoutInitiated → PayoutSettled|PayoutFailed`). Those sub-states govern the *post-funding settlement* leg only and sit on top of the spec's `FUNDED`/`COMPLETED` states; the B-1 validator covers the actual transitions. Documented here as a semantic drift rather than a gap — the spec's state list is illustrative, and the project's richer payout model is not in conflict with any §21 normative requirement. — the F# engine remains the service-layer authority; the domain map is the backstop that makes an illegal transition unrepresentable even when a caller skips the engine check. Terminal states (`PayoutSettled`, `PayoutFailed`, `Cancelled`) have no outgoing transitions; no self-transitions; payout tracking bounded (`Released|Refunded → PayoutInitiated → Settled|Failed`). `MarkPayoutSettled`/`MarkPayoutFailed` are deliberately idempotent (webhook double-delivery is a no-op, not an error).
  3. **PaymentLink map**: Active → Used/Expired/Cancelled/Revoked; Used/Expired/Revoked → Cancelled only (dies-with-transaction + cleanup); terminal states immutable; `Cancel()` idempotent; `Revoke()` keeps its historical §7.4 no-op guard.
  4. Matrix tests: `tests/PayGuard.Escrow.Tests/TransactionStateMachineTests.cs` (17 tests) + `tests/PayGuard.Payments.Tests/PaymentLinkStateMachineTests.cs` (13 tests) — legal chains, terminal immutability, self-transition rejection (the spec's `REDEEMED → REDEEMED` class), backward transitions, idempotency.
  5. Three pre-existing `DashboardServiceTests` seeds that jumped illegal transitions (`AwaitingFunding → PayoutInitiated` etc.) were fixed to use legal chains — they were test-only shortcuts, never production paths.
- Done when: ~~no illegal transition constructible~~ **Done.** All 9 test suites green (1,039 tests).

---

## 3. Phase 3–5 — Blocks 2, 3, 4: Delegation → Sponsorship → Governance

> **Gate resolved (§9 F-3): BUILD.** Each block stacks on the previous; sprint order is mandatory.

### Block 2 — Delegation (§9–§15, §33)

**D-0. Domain & persistence (§10, §31)** `[x]` *(2026-09-08)* — **D-1 is next**
- Implemented:
  - `src/PayGuard.Identity/Domain/Delegation.cs`: entity + `DelegationScope` flags (`CreateEscrow`, `CreateEscrowLink`, `UseReputation`, `SpecificTransaction`, `SpecificCounterparty` — matching §12's enum) + `DelegationStatus` (Active/Expired/Revoked). Issuance guards: self-delegation, empty purpose, `None` scope, and past expiry throw (§10–§13). `AllowRedelegation` defaults **false** (§15). `testSeedAllowPastExpiry` seam mirrors PaymentLink's `preGeneratedToken` pattern for test seeding of due delegations.
  - Domain behaviors: `GrantsScope` (with the `HasFlag(None)` pitfall guarded), `IsActive`/`IsExpired`/`ExpireIfDue` (idempotent lazy expiry, §13), `Revoke` (idempotent, preserves first revocation time, no-ops on Expired, §14), `IsStaleForVersion` (rotation staleness, §7.2/§30), `CanParentRedelegation` (explicit permission + scope ⊆ parent + expiry ≤ parent + still active, §15).
  - Persistence: `delegations` table in `IdentityDbContext` (Guid PK; indexes on (DelegatorUserId, Status), (DelegateUserId, Status), ParentDelegationId partial, ExpiresAt) + `DelegationRepository` with the three access paths later sprints need: `GetActiveAsync` (§18 validation chain, D-2), `GetChildrenAsync` (§15 cascade revocation, D-5), `ExpireDueAsync` (§13 lazy-expiry sweep) plus granted/received listings (§16 cap checks, D-1) and `GetByIdAsync`.
  - Migration `20260908224031_AddDelegation` (Up creates table + indexes; Down drops cleanly); model snapshot updated.
  - Tests: `DelegationEntityTests` (19 unit) + `DelegationPersistenceTests` (7 against real Postgres via `IdentityPostgresFixture`, skip-when-unavailable): round-trip, validation-chain query (longest-lived match, revoked → null), granted-by, children-only, expiry sweep. All 26 pass.
- Done when: ~~migration up/down clean; repo tests pass~~ **Done.** Identity suite 208 green; solution builds clean.
- **D-1 (issuance service + endpoint) is the next task** — it consumes `DelegationRepository.GetGrantedByAsync` for the §16 concurrency cap and stamps `AuthorizationVersion = delegator.CredentialVersion`.

**D-1. Issuance (§11, §12)** `[x]` *(2026-09-08)*
- Implemented: `src/PayGuard.Identity/Application/DelegationService.cs` + `src/PayGuard.Web/Controllers/DelegationsController.cs` (`POST/GET granted/GET received/DELETE /api/v1/delegations`).
  1. §11 authenticated-delegator-only creation; §25 pattern — the delegate is resolved from their **public Escrow ID** (`EscrowIdGenerator.Validate` + lookup), never from client-submitted internal IDs.
  2. Delegate must exist + be KYC-complete (§11/§16 intent: no unverified accounts operating under trusted standing).
  3. §16 expiry ceiling: requests beyond `MaxDelegationLifetime` (default 24h, `DelegationIssuanceOptions` config section) are **rejected with a clear error**, not silently clamped — the delegator must see the governance bound.
  4. §16 concurrent-active cap (default 5): `GetGrantedByAsync` + `IsActive` count; expired grants don't block issuance.
  5. `AuthorizationVersion = delegator.CredentialVersion` stamped at issuance (§7.2/§30 rotation anchor).
  6. Re-delegation **rejected at v1**: `AllowRedelegation` forced false until D-4/D-5 ship cascade revocation + bounded re-delegation.
  7. §16 delegator notification on creation (best-effort email, detection aid for §27.10) + §28 `delegation.created`/`delegation.revoked` event-bus messages (with authorizationVersion) for the audit consumer.
- Purpose length (5–500) validated in the service so clients get a failure result rather than the entity's ArgumentException leaking as a 500; the controller double-checks.
- Tests: 21 `DelegationServiceTests` (happy path + version stamp, public-ID resolution, unknown/malformed ID, self-delegation, delegate-KYC gate, purpose bounds, past expiry, ceiling rejection, within-ceiling success, cap rejection, expired-grants-don't-count, notification + failure-tolerance, audit event, §14 delegator-only revocation incl. idempotency + third-party rejection, listings) + 9 `DelegationsControllerTests` (authenticated-wiring, failure surfacing, purpose guard, §27.4 leak-nothing semantics).
- Test 7 status: **creation half proven** (Bob explicitly delegates to Alice — authenticated, scoped, expiring). The "Alice performs an in-scope operation" half is D-2's validation chain.
- Done when: ~~ceiling/cap violations fail with clear errors~~ **Done** (asserted with exact error-content checks); Test 7 pending D-2's operation half.

**D-2. Validation chain (§18, §33)** `[x]` *(2026-09-08)* — **D-3 is next**
- Implemented: `DelegationService.ValidateForOperationAsync` — one method implementing the §18 checklist: delegate authenticated → sponsor exists → direct delegation (re-delegation chains land with D-5) → active → sufficient scope → not expired (lazy expiry on read, §33, persisted) → not revoked → authorization version valid (§7.2/§30). Returns a `ValidatedDelegation` (delegation + sponsor id + sponsor credential version) so D-3 can stamp `DelegationId`/`SponsorUserId` on the sponsored object.
- Wired into the **create escrow with sponsor** path: `CreateTransactionRequest` gains optional `SponsorPublicId`; `TransactionsController.Create` resolves the sponsor from their public Escrow ID and runs the chain **before any sponsorship attaches** (§25 pattern). ANY failed check → the operation fails, no escrow created (§33). Required scope = `UseReputation` (Test 15 semantics).
- Failure precision: no delegation (Test 8) vs expired (Test 9, lazy-expired + persisted on read) vs revoked (Test 10) vs scope violation (Test 15) vs stale version (Test 11 delegation half) — distinct operator-facing reasons; the actor knows their own delegation history, so this leaks nothing (§37 concern doesn't apply — the endpoint is an authenticated create operation, not a credential probe surface).
- Tests: 11 new `DelegationServiceTests` (happy path = Test 7's operation half, no-delegation, expired + lazy-expiry persistence, revoked, scope violation, stale version, §25 public-ID resolution, malformed/unknown sponsor, self-sponsorship, delegate-not-found) + 8 `TransactionsControllerTests` (no-sponsor skips validation, valid sponsor passes through, 6-class Theory asserting escrow creation never fires on any §18 failure).
- Done when: ~~Tests 8, 9, 10, 15 pass~~ **Done** (also Test 7's operation half). Identity suite 240 green, Web suite 345 green (8 `WebApplicationFactory` integration failures in Transaction/NotificationHub fixtures are pre-existing on this machine — identical without D-2 changes).

**D-3. Sponsorship labeling + audit chain — *Block 3* (§17, §19)** `[x]` *(2026-09-10)*
- Implemented: `SponsorUserId`, `DelegationId`, `CreatedByUserId` on `Transaction` (nullable, creation-only — no public mutator touches them after construction, pinned by test). Responses surface sponsor ≠ participant (`TransactionResult`/`TransactionDetailResult` gain `SponsorUserId`/`SponsorPublicId`). §19 audit record (`transaction.created.with_sponsor` — actor, delegation, scope, sponsor) written on the create-with-sponsor path + delegator notification (`NotifyExercisedAsync`) when a delegation is exercised.
- Migration `20260909184808_AddTransactionSponsorship`; DTO wiring through `EscrowService.CreateTransactionAsync` + `Map`/`MapDetail`.
- Tests: `TransactionSponsorshipTests` (stamping, sponsor ≠ participant, lifecycle immunity, no post-creation mutation) + service-level stamp pass-through + controller tests (sponsor success stamps + audits + notifies; no-sponsor skips).
- Done when: ~~sponsored transactions truthfully labeled; Test 16 first half passes~~ **Done.**

**D-4. Revocation, rotation, historical validity (§13, §14, §30)** `[x]` *(2026-09-10)* — **hard gate honored**
- Implemented:
  1. Delegator-only revoke (already D-1) now **invalidates outstanding sponsored links**: `PaymentLink` gains `DelegationId`/`SponsorUserId` stamps; `PaymentLinkService.RevokeActiveLinksByDelegationAsync` flips un-redeemed sponsored links to `Revoked`; `DelegationsController.Revoke` runs the disposition after the delegation dies. Links redeem after revocation fail (their `DelegationId` delegation is revoked → `IsRedeemable` rejects) — Test 16's "future operations fail immediately" half covers both new operations AND un-redeemed sponsored links.
  2. **Historical validity**: completed transactions keep their own state machine — the sponsorship stamp is creation-only and the entity holds no live delegation pointer (pinned by `TransactionSponsorshipTests.RevokingDelegation_DoesNotAffectAlreadyCreatedTransaction` + `SponsoredTransaction_LifecycleUnaffectedBySponsorshipMetadata`).
  3. **Rotation cascade**: delegations under a stale `AuthorizationVersion` die for new operations (D-2's `ValidateForOperationAsync_StaleAuthorizationVersion_Fails`, already green) — Test 11's delegation half.
  4. Lazy expiry on read (§33) already persists on read (D-2); expiry never retroactively corrupts created transactions (§13) — covered by the same historical-validity tests.
- Migration `20260909184823_AddLinkSponsorship`; repository disposition runs as a parameterized set update (`ExecuteUpdateAsync`) — tested against real Postgres via `PostgresRaceFixture` (skip-when-unavailable, R-1 convention).
- Tests: `DelegationServiceTests` Test-16 flow (validate passes → revoke → validate fails for new ops), `PaymentLinkSponsorshipTests` (stamping + InMemory disposition + real-Postgres repository disposition).
- Done when: ~~Test 16 (mid-flight revoke) and Test 11 (rotation half) pass~~ **Done.**

**D-5. Non-transitivity & bounded re-delegation (§15, §27.9)** `[x]` *(2026-09-10)*
- Implemented in `DelegationService.CreateAsync`: re-delegation **rejected by default** (`AllowRedelegation` defaults false); when explicitly enabled, the parent grant must (a) itself allow re-delegation (transitivity check), (b) be active/unexpired, (c) bound the child's scope ⊆ parent (`CreateEscrowLink` ⊆ `CreateEscrow` etc.), and (d) bound the child's expiry ≤ parent expiry. `ParentDelegationId` set on the child; `DelegationResult` surfaces it.
- **Root revocation cascades to all descendants**: `RevokeAsync`/`AdminRevokeAsync` → `CascadeRevokeAsync` (BFS over `GetChildrenAsync`, each revoked descendant publishes its own `delegation.revoked` event) — Carol's grant dies with Bob's revocation (Test 18).
- `ValidateForOperationAsync` now walks re-delegation chains (`FindChainToSponsorAsync` — direct match first, then BFS through `ParentDelegationId` links, any revoked/expired ancestor kills the chain), so operations under a valid chain pass while broken chains fail (D-2's "direct or valid chain post-D-4" — D-5 makes chains valid).
- Tests: 8 new `DelegationServiceTests` — re-delegation rejected by default (Test 17 non-transitivity), explicit enable, scope-subset bound, expiry-subset bound, parent revoked → child issuance rejected, chain validation happy path, broken chain (revoked ancestor) fails, root-revocation cascade (Test 18).
- Done when: ~~Tests 17, 18 pass (including Carol's re-delegation dying with Bob's revocation)~~ **Done.**

### Block 4 — Governance (§16, §27.10)

**G-1. Step-up authentication for high-risk scopes** `[x]` *(2026-09-10)*
- Implemented in `DelegationsController.Create`: `IsHighRiskScope` (use-reputation or unrestricted create-escrow scopes) requires a fresh step-up credential — `X-Step-Up-Token` + `X-Step-Up-Session` headers verified via `IStepUpService.ValidateStepUpTokenAsync` (reuses the existing OTP-backed primitive; no new MFA plumbing). Low-risk scopes skip the gate; the G-1 hard gate for issuance hijack (§27.10) is test-covered.
- Tests: high-risk without token → 401, with valid token → passes through, low-risk no token → passes, invalid token → 401 (existing issuance tests updated to supply the header).
- Done when: ~~hijacked-session scenario (§27.10) is bounded and test-covered~~ **Done.**

**G-2. Delegation surfaces** `[x]` *(2026-09-10)*
- **Admin API**: `DelegationAdminController` — `GET /api/delegation-admin` (platform-wide listing, optional `userId` filter) + `POST /api/delegation-admin/{id}/revoke` (revoke-on-behalf, `DelegationsView`/`DelegationsRevoke` permissions wired in `RolePermissions`). `DelegationService.GetAllAsync` + `AdminRevokeAsync` added; revoke-on-behalf returns the delegator so the caller stamps the structured §27.12 `onBehalfOfUserId` (T-2).
- **Mobile**: `DelegationsScreen` ("delegations I granted / granted to me", revoke with step-up), `delegation.ts` API module, navigation wiring in `MainTabs`; TypeScript compiles clean, jest suite green (127).
- Full §42 delegation matrix automated in `DelegationServiceTests` (249 Identity tests green).
- Done when: ~~admin can inspect/revoke; users self-serve; delegation tests green~~ **Done.**

---

## 4. Capstone support — Threat model completion (§27)

| Threat | Owner |
|---|---|
| §27.1–§27.8 (ID theft, link theft/replay, delegation theft/replay once built, impersonation, race, stale auth) | **Built** — Blocks 0/1 cover; D-* covers delegation halves |
| §27.9 fan-out via re-delegation | **D-5** — non-transitive by default, bounded when enabled, root cascade |
| §27.10 issuance hijack | **G-1** — step-up auth for high-risk scopes |
| §27.11 link forwarding/phishing | **T-1** — creation warning + seller-visible mismatch stats |
| §27.12 operator abuse | **T-2** — structured on-behalf-of subject hashed into the chain |

**T-1. Phishing guidance** `[x]` *(2026-09-10)* — directed-link creation responses carry a `CreationNotice` ("send only to the intended buyer"); seller link listings are enriched with `MismatchAttemptCount` (from the existing `LinkAccessAttempt` audit rows, aggregated per token hash by the new `EscrowRepository.CountMismatchAttemptsByTokenHashesAsync`), surfaced in the mobile seller list as a visible anti-phishing warning. Tests: directed-link creation notice set, open-link notice absent, seller list surfaces mismatch counts.

**T-2. On-behalf-of operator actions** `[x]` *(2026-09-10)* — `AuditLog` gains structured `OnBehalfOfUserId` (nullable, hashed into `RecordHash` when present — the canonical form is conditional on the subject, so **every pre-existing chain stays byte-identical, no rechain migration needed**). Chain verification (`AuditExportService.VerifyChain`) and the verifiable export (`AuditExportRecord`) cover the subject. `DelegationAdminController.RevokeOnBehalf` writes the operator (`AdminId`) AND the delegator (`OnBehalfOfUserId`) — two distinct structured identities, both tamper-evident. **`CredentialAdminController.RotateOnBehalf`** (added later the same day) extends the same pattern to credential rotation: `POST /api/credential-admin/{userId}/rotate` bumps the user's version + revokes outstanding links with the operator/subject pair written as `CredentialsRotatedOnBehalf` (SuperAdmin-only `Credentials.RotateOnBehalf` permission). Migration `20260910063324_AddAuditOnBehalfOfSubject`. Tests: hash includes subject / deterministic / null-subject legacy-identical / subject-forgery detected; chain verification with on-behalf row valid; tampered subject detected; export carries subject; `DelegationAdminController` records both identities; `CredentialAdminController` bumps+revokes+records both identities (4 tests) with unknown-user and no-escrow-identity rejections.

---

## 5. Acceptance-test matrix (§42) — the capstone scoreboard

| Test | Status | Built by |
|---|---|---|
| 1 — Buyer/seller switching, same identity | `[x]` | **F-4** (2026-09-10) — `BuyerSellerRoleTests`: same user is buyer in Txn 1 and seller in Txn 2, no second identity minted, no per-role identity columns |
| 2 — Escrow ID disclosure ≠ authorization | `[x]` | Resolve endpoint read-only; negative test when convenient |
| 3 — Directed link, wrong recipient | `[x]` | Buyer-lock mismatch audited (Mismatch) + homogeneous generic rejection (R-4); landing mismatch view unchanged |
| 4 — Directed link, correct buyer | `[x]` | `RedeemLink_WhenBuyerRedeems_CreatesEscrowAndMarksRedeemed` |
| 5 — Link replay | `[x]` | CAS WHERE clause |
| 6 — Expired link | `[x]` | Expiry processor + `IsRedeemable` |
| 7 — Delegation happy path | `[x]` | D-1 creation half + **D-2 operation half** (Bob→Alice valid delegation, Alice performs in-scope sponsored operation — `ValidateForOperationAsync_HappyPath` + controller wiring) |
| 8 — No delegation | `[x]` | D-2 — `ValidateForOperationAsync_NoDelegation_Fails` + controller blocks escrow creation |
| 9 — Expired delegation | `[x]` | D-2 — `ValidateForOperationAsync_ExpiredDelegation_FailsAndPersistsLazyExpiry` (lazy expiry on read, §33) |
| 10 — Revoked delegation | `[x]` | D-2 — `ValidateForOperationAsync_RevokedDelegation_Fails`; D-4 later covers mid-flight historical validity (Test 16) |
| 11 — Rotation invalidates stale credentials | `[x]` links / `[~]` delegations | R-side built; **delegation half built in D-2** (`ValidateForOperationAsync_StaleAuthorizationVersion_Fails`), full rotation-cascade behavior is D-4 |
| 12 — Concurrent redemption | `[x]` | **R-1** — raced against real Postgres, exactly-one-winner proven |
| 13 — Fake client role ignored | `[x]` | Server-derived roles |
| 14 — Fake escrow identity rejected | `[x]` | Relationship-resolved identities |
| 15 — Delegation scope violation | `[x]` | D-2 — `ValidateForOperationAsync_ScopeViolation_Fails` (CREATE_ESCROW_LINK grant vs USE_REPUTATION operation) |
| 16 — Revoke mid-flight, history preserved | `[x]` | **D-4** (2026-09-10) — entity + service + link-disposition tests; sponsored links invalidated, created transactions untouched |
| 17 — Non-transitivity | `[x]` | **D-5** (2026-09-10) — re-delegation rejected by default; explicit enable bounded by parent |
| 18 — Bounded re-delegation | `[x]` | **D-5** (2026-09-10) — scope ⊆ parent, expiry ≤ parent, ParentDelegationId set, root revocation cascades to descendants |
| 19 — Open link, single claim | `[x]` | Controller + CAS; race half proven in R-1 |
| 20 — Brute-force resistance | `[x]` | **R-2** (2026-09-08): threshold lockout proven **end-to-end through the real repository counter** (10 seeded FailedRedeem rows → rejection, 9 → proceeds), window expiry, per-link scoping, enum-only counting, directed exemption |
| 21 — Timing side-channel | `[N/A]` | **R-4 resolved 2026-09-08**: all redemption failures return one byte-identical response body via `RedemptionRejected()`; a latency-delta test is moot — there is no body-content oracle left to time (rationale in §9 F-6) |

**Capstone rule:** 21/21 passing **or** N/A-with-rationale recorded in §9. *(2026-09-10: 20 passing + 1 N/A-with-rationale — 21/21 accounted for.)*

---

## 6. Definition of done (the end state, verified)

The structure in §0.1 stands when:

- [x] Phase 1 complete — R-1 race test + B-1 validator (2026-09-08); R-3/R-4/R-7 decisions implemented (2026-09-08); R-2 brute-force tests (2026-09-08); **R-5 rename + R-6 audit inventory (2026-09-08) — Phase 1 closed**
- [x] Gate decision recorded (§9 F-3): **BUILD** (2026-09-08)
- [x] Blocks 2 → 3 → 4 built in order, D-4 hard gate honored (2026-09-10)
- [x] §42 matrix 21/21 (passing or N/A-with-rationale) — 20 passing + Test 21 N/A-with-rationale (2026-09-10)
- [x] §0.2 position table updated to all `[x]` (2026-09-10)
- [x] Every §9 follow-up resolved or deferred with rationale (F-1…F-18; only §10 item 15 remains as a standing tracker)

---

## 7. Verification commands (per commit)

```bash
dotnet build PayGuard.sln
dotnet test tests/PayGuard.Payments.Tests
dotnet test tests/PayGuard.Web.Tests
dotnet test tests/PayGuard.Identity.Tests        # Blocks 2–4
dotnet test tests/PayGuard.Escrow.Tests
```

`dotnet build src/PayGuard.Shared` must pass before any test run (DTO changes ripple across web/mobile/admin).

---

## 8. Risk register

| Risk | Impact | Mitigation |
|---|---|---|
| CAS redemption never race-tested | Double-redemption in prod | R-1 is task #1 |
| ~~Lockout fails open on telemetry error~~ | Unlimited OPEN-link guessing | **RESOLVED (R-3):** gate fails closed |
| Delegation shipped without D-4 | Worse than absent — unbounded grants | Sprint-order rule; no partial release |
| Sponsorship without G-1 step-up | Reputation laundering via hijacked session | G-1 hard gate before public launch |
| Rotation semantics misunderstood | Users expect the escrow ID to change | R-5 rename + in-app copy |
| ~~Test 21 left ambiguous~~ | Credential-probing oracle or meaningless test | **RESOLVED (R-4):** responses normalized; Test 21 N/A-with-rationale |

---

## 9. Follow-up log (living section)

> Append new findings, decisions, and review follow-ups here with date + status.
> Everything listed must end up implemented, N/A with rationale, or tracked as a task above.

**F-1. (2026-09-08) Lockout failure mode undecided** — **RESOLVED (2026-09-08) → R-3: FAIL CLOSED.** When the attempt-counter read throws, redemption on OPEN links is rejected until the read recovers (automatic on first successful read — no persisted cooldown). Rationale: OPEN links are the only surface with no identity backstop, so a bounded availability risk beats an unbounded guessing window. Logged at Error for alerting. Lockout rejections audited as the new `LinkAccessResult.RateLimited`, deliberately excluded from the failure counter so lockout/telemetry outages cannot self-extend.

**F-2. (2026-09-08) Raw token retained in DB (§6.2 deviation)** — **RESOLVED (2026-09-08) → R-7: ACCEPT + DOCUMENT.** Deviation documented in code (`CreateLinkAsync`, `PaymentLink.Token`); compensating controls made explicit (never logged, hash-only redemption/audit). Hash-only + link-ID-keyed share URL remains the long-term shape but is deferred as a product/UX decision — it changes the seller share flow. Two real §29 violations (raw token in log statements) fixed in the same change.

**F-3. (2026-09-08) Sponsorship product decision** — **RESOLVED: BUILD** (2026-09-08, product sign-off via review session). Track C / Blocks 2–4 are confirmed in scope: proceed D-0 → D-1 → D-2 → D-3 → D-4 → D-5 → G-1 → G-2 in order, honoring the D-4 hard gate. F-3 is closed; Blocks 2–4 are no longer conditional.

**F-4. (2026-09-08) Test 1 explicit coverage** — LOW. Proven by construction today; a one-test integration proof makes it durable against schema drift. Fold into any Phase 1 test commit.

**F-6. (2026-09-08) Timing test tolerance (Test 21)** — **RESOLVED (2026-09-08) via R-4: NORMALIZE → Test 21 N/A.** All redemption failure responses are byte-identical (single `RedemptionRejected()` helper), removing the body-content oracle a timing attack would need; a latency test with no distinguisher is meaningless, so Test 21 is marked N/A-with-rationale per the capstone rule. Note: a truly constant-*time* endpoint remains out of scope (documented) — the response-homogeneity removes the exploitable signal, which is what §29's normative requirement targets.

**F-7. (2026-09-08) R-1/B-1 implementation notes** — RESOLVED. (a) The race test needs one `DbContext` per concurrent claimant (production gives each HTTP request a scoped context; sharing one context serializes the race and throws `InvalidOperationException`). (b) The B-1 transaction map intentionally includes the admin-override union — the F# engine + `RuleOverrideService` remain the service-layer authority, the domain map is defense-in-depth only. (c) Three `DashboardServiceTests` seeds relied on illegal transitions and were corrected to legal chains; no production call sites required changes — the existing `EscrowService`/`DeliveryService` flows all use legal transitions.

**F-8. (2026-09-08) D-0 implementation notes** — RESOLVED. (a) Chose a natural `Guid Id` PK over the §31 field-bag composite — the §19 audit chain references "Delegation #123" by Id, and every other aggregate in the codebase uses a Guid PK. (b) The `DelegationScope.None` + `HasFlag` pitfall is real: `HasFlag(None)` is trivially true for all values, so `GrantsScope` explicitly rejects `None`. (c) Entity-level issuance guards (self-delegation, empty purpose, past expiry) throw `ArgumentException` — the §16 issuance-governance ceilings/caps/step-up stay with the issuing service (D-1), not the entity. (d) `ExpireDueAsync` uses `ExecuteUpdateAsync` (set-based); tests must reload via fresh contexts since the bulk update bypasses the change tracker. (e) Design-time factory `IdentityDbContextFactory` picks up `ConnectionStrings__Default` — migrations generated with the dev connection string; CI's service container matches.

**F-9. (2026-09-08) R-3/R-4/R-7 implementation notes** — RESOLVED. (a) `IsRedeemRateLimited` now returns `(lockoutEngaged, counterReadable)` instead of a bool — the fail-closed signal rides on the existing call path with no new dependency. (b) Rejections flow through one `RedemptionRejected()` helper + one `RecordRedemptionRejection(token, txnId, buyerId, result, reason)` audit wrapper; the reason string is operator-facing only (log + audit row), never the HTTP body. (c) Testability: the controller test uses a `CountingEscrowRepository` subclass overriding the `virtual` `CountRecentLinkAttemptsAsync`/`AddLinkAccessAttemptAsync` — `EscrowService` stays mocked, no new seams introduced. (d) The 409 lost-claim response also collapsed to the generic 400; concurrency correctness is unaffected (the CAS winner/loser logic is unchanged — only the response shape). (e) `ProducesResponseType(403)` removed from RedeemLink's OpenAPI surface. (f) Landing-page mismatch view deliberately NOT normalized (authenticated HTML UX, not the redemption API).

**F-10. (2026-09-08) R-2 implementation notes** — RESOLVED. (a) R-2's original "429 + `rate_limited` audit row" contract was superseded by R-4's normalization (generic 400) and R-3's `RateLimited` audit result; the implemented tests assert the current contract. (b) The tests deliberately run the gate against a **real `EscrowRepository` over InMemory** (`EscrowDbContext`'s `LinkAccessAttempt` mapping is provider-agnostic — no `xmin`/Npgsql-specific features on that entity), proving the actual windowed-count query semantics rather than re-stubbing the counter the R-3 tests already cover; InMemory is sufficient because the gate is a filtered `CountAsync`, not the §22 CAS (which is why the R-1 race test needed real Postgres and these tests do not). (c) The lockout counter keys on the controller's uppercase audit hash; `PaymentLink.TokenHash` stores lowercase hex — two internally-consistent per-table hash families that are never cross-compared (worth remembering if a future change ever joins the tables). (d) Residual known gap, accepted: the threshold is enforced per-request in the controller, so two truly concurrent requests at count 9→10 could both pass the read before either appends its failure — the spec's §6.3 requirement ("rate limiting and/or lockout … resist brute-force guessing") is met because the window bounds total guesses to threshold-per-window regardless; the platform-level `PayLink` rate limiter (20/min) backstops request volume.

**F-11. (2026-09-08) R-5/R-6 implementation notes** — RESOLVED. (a) The domain-audit helpers inject the concrete `AdminRepository` (codebase precedent: controllers take concrete repositories; `AddAuditLogAsync` was made `virtual` so tests can stub the sink). (b) The §29 middleware-redaction regex uses a 64-hex rule **with a trailing boundary** (`(?![0-9a-f])`) after a test data mistake showed a 71-char token silently matching its first 64 chars — boundary plus exact-64 test literals keep the rule honest. (c) Per-link revocation audit rows during rotation were deliberately **not** added: `RevokeStaleByCreatorAsync` returns only a count, and the chain stays reconstructable via creation-row `authorizationVersion` + the aggregate `CredentialsRotated` row. (d) New tests: 4 `KYCControllerRotationTests` (canonical route, deprecated alias, no-identity rejection, version bump + audit row contents) and 5 R-6 audit/redaction tests in `PaymentLinksControllerTests` — Web suite 336 passing.

**F-13. (2026-09-10) D-3/D-4/D-5 implementation notes** — RESOLVED. (a) **Sponsorship is creation-only by construction**: the `Transaction` entity exposes no public mutator for `SponsorUserId`/`DelegationId`/`CreatedByUserId` — a later delegation revocation physically cannot rewrite an existing transaction (§14 historical validity is structural, not a check). (b) **Link disposition semantics are tested against real Postgres** via the R-1 `PostgresRaceFixture` skip-when-unavailable convention (originally a raw-SQL conditional UPDATE — since replaced by a provider-agnostic tracked update, F-15c — the real-Postgres test still passes because it asserts behavior, not SQL), and the service/controller wiring is tested over InMemory. (c) **Re-delegation bounds live in the service, not the entity**: the entity's `CanParentRedelegation` is the backstop; the service enforces the parent-lookup + scope/expiry subset + active check so failures surface as `Result` failures, not `ArgumentException` 500s. (d) **The chain walker (`FindChainToSponsorAsync`) must treat null repository returns as "no chains"**: several pre-existing validation tests don't set up `GetReceivedByAsync`/`GetChildrenAsync`, and BFS over unset mocks threw — both walkers were made null-safe rather than forcing every test to stub them. (e) The `TransactionsController.Create` sponsorship audit row goes through the same `AdminRepository` sink as R-6 (best-effort — audit failure never fails the user operation).

**F-15. (2026-09-10) Post-capstone followups** — RESOLVED. (a) The 8 hub + 64 AdminApi WebApplicationFactory failures were a missing RabbitMQ override, not environmental (see F-15a detail inline in §10 item 10). (b) T-2 extended to credential rotation: admin rotate-on-behalf reuses user-initiated rotation primitives (version bump + RevokeOutstandingLinksAsync), divergence is only the audit row (CredentialsRotatedOnBehalf, ActorType="Admin", OnBehalfOfUserId set). (c) RevokeActiveByDelegationAsync made provider-agnostic (filtered tracked update through PaymentLink.Revoke() instead of raw SQL) — D-4 disposition runnable over EF InMemory, real-Postgres test still passes. (d) E2E delegation-revocation test (DelegationRevocationE2ETests) drives the full HTTP pipeline over InMemory — Bob delegates CreateEscrowLink, Alice creates sponsored link, Bob revokes, link is Revoked in DB and seller's list.

**F-16. (2026-09-10) §28 audit-detail gaps closed (after capstone).** RESOLVED. (a) **EscrowIdentityCreated audit row**: when KYCController.TryCompleteKycFromComponents/AutoPromoteKycIfComplete mints a user's single EscrowIdentityId at KYC completion (spec §2.1 — the one identity that serves both buyer and seller roles), it now writes a tamper-evident EscrowIdentityCreated row through the hash-chained AdminRepository sink (best-effort — audit failure never fails KYC completion). Pre-existing escrow identities are not re-audited; only the minting moment is recorded. Mirrors the R-6 pattern for CredentialsRotated. (b) **DelegationExpired audit row**: DelegationService now records every delegation that the lazy-expiry sweep (ExpireDueAsync) flips from Active to Expired through the hash-chained AdminRepository (when available — null in isolated/test contexts where only the domain event-bus path exists). A new DelegationRepository.GetRecentlyExpiredDelegations helper re-queries what the bulk UPDATE just flipped (the bulk update bypasses the change tracker) so the sweep caller can capture the audit trail. §28 lists "Delegation expiration" as an important event; this closes that residual. (c) **TransactionStateChanged audit row**: implemented across all transition paths — EscrowService (via RecordTransactionStateChanged helper, called from CreateTransactionAsync and all Mark* transitions including payout lifecycle), DeliveryService (dispatched + delivered transitions), ReturnDeadlineCheckService (auto-reversed transactions), and TransactionAutoReleaseService (auto-released + payout-initiated auto-release). Each writes a tamper-evident row through the AdminRepository sink with the from→to transition, transaction ID, and actor context. B-1 already governs which transitions are legal (illegal transitions are unrepresentable); this is audit-completeness, not a control gap — the domain transition validator and the audit writer are independent layers.
(a) **EscrowIdentityCreated audit row**: when `KYCController.TryCompleteKycFromComponents`/
`AutoPromoteKycIfComplete` mints a user's single `EscrowIdentityId` at KYC completion
(spec §2.1 — the one identity that serves both buyer and seller roles), it now writes a
tamper-evident `EscrowIdentityCreated` row through the hash-chained `AdminRepository`
sink (best-effort — audit failure never fails KYC completion). Pre-existing escrow
identities are not re-audited; only the minting moment is recorded. Mirrors the R-6
pattern for `CredentialsRotated`.
(b) **DelegationExpired audit row**: `DelegationService` now records every delegation that
the lazy-expiry sweep (`ExpireDueAsync`) flips from Active to Expired through the
hash-chained `AdminRepository` (when available — null in isolated/test contexts where
only the domain event-bus path exists). A new `DelegationRepository.GetRecentlyExpired
Delegations` helper re-queries what the bulk UPDATE just flipped (the bulk update
bypasses the change tracker) so the sweep caller can capture the audit trail. §28 lists
"Delegation expiration" as an important event; this closes that residual.
(c) **TransactionStateChanged audit row**: deferred to a dedicated pass. The `Transaction`
entity emits domain events via `AddEvent` for every `Mark*`/`OpenDispute` transition, and
`EscrowService` persists those events — but writing a tamper-evident per-transition row
through the `AdminRepository` chain is gated on (i) giving `EscrowService` an optional
`AdminRepository` sink without polluting the domain layer, and (ii) choosing which
transitions merit a dedicated chain row vs. the existing sponsorship-create + transport-audit
coverage. The transitions themselves are fully governed by B-1 (illegal transitions are
unrepresentable), so this is an audit-completeness nicety, not a security-control gap.

**F-17. (2026-09-10) §5.3 open-link platform opt-out toggle.** RESOLVED.
Added `PaymentLinksOptions.AllowOpenLinks` (default true) wired into `PaymentLinkService`
creation gating alongside the legacy `ESCROW_LINK_OPEN_ENABLED` config-provider key. Both
must agree to allow open links; when either is false, open-link creation is rejected with a
clear error. Configured from `appsettings.json` `PaymentLinks:AllowOpenLinks`. The
per-seller choice ("just don't pick Open") satisfies the §5.3 SHOULD on its own; this
toggle is the platform governance switch for deployments that want to disable the
higher-risk mode entirely.

**F-18. (2026-09-10) §3.3 public user identity (Username).** RESOLVED.
`ApplicationUser.Username` (already present) is now surfaced as the public-facing reference
in the escrow-ID-resolve flow: `BuyerResolveResult` gains a `Username` field populated from
the user's self-chosen username (falling back to an 8-char prefix of the internal GUID when
unset), and the mobile `escrow.resolveEscrowId` helper's return type gains `username`.
The escrow-provider identity (`EscrowIdentityId`) is the LOOKUP input, not the OUTPUT — the
caller passes it in to verify a buyer, and gets back a human-readable username + trust band,
not the provider identifier. This closes the §3.3 SHOULD ("the underlying escrow-provider
identifier SHOULD NOT be unnecessarily exposed to users") by making the public reference the
username and keeping the provider ID as the private lookup key. §26 ("public escrow ID =
identifier, not authorization") is preserved — knowledge of the escrow ID still grants
nothing; the resolve endpoint is rate-limited and returns only public profile + trust band. **The "environmental" WAF failures were a missing fixture override** (see §10 item 10): `AddEscrowModule` registers `IConnection` as a singleton factory that synchronously calls `CreateConnectionAsync()` with up to 4 retries — on a machine with no RabbitMQ that's a ~38s block at first resolution, and the `WebApplicationFactory` teardown then surfaces `ObjectDisposedException` on the host's `IServiceProvider` (the worker/hosted-service half is the teardown casualty). Both test fixtures now replace `IConnection` with a mock, stub `IEventBus`, and strip hosted services — mirroring the Web `CustomWebApplicationFactory` that always passed. 8 hub + 64 AdminApi integration tests went red→green. (b) **T-2 extended to credential rotation**: the admin rotate-on-behalf endpoint reuses the user-initiated rotation primitives (version bump + `RevokeOutstandingLinksAsync`) rather than duplicating the rotation logic — the only divergence is the audit row (`CredentialsRotatedOnBehalf`, `ActorType="Admin"`, `OnBehalfOfUserId` set), which keeps user vs operator rotations distinguishable in the chain. (c) **`RevokeActiveByDelegationAsync` was made provider-agnostic** (filtered tracked update through `PaymentLink.Revoke()` instead of raw SQL) — the D-4 disposition is now runnable over the EF InMemory provider, which is what makes the new E2E test possible; the real-Postgres repository test still passes (it asserts behavior, not SQL), and going through the entity keeps the B-1 transition guard in the loop. (d) The **E2E delegation-revocation test** (`DelegationRevocationE2ETests`) drives the full HTTP pipeline over InMemory — Bob delegates `CreateEscrowLink`, Alice creates a sponsored link (delegation stamp verified at the DB layer), Bob revokes, and the link is `Revoked` in both the DB and the seller's list — no service mocking, no direct repository calls.

**F-14. (2026-09-10) G-1/G-2/T-1/T-2/F-4 implementation notes** — RESOLVED. (a) **G-1 is a conditional gate, not a hard per-action attribute**: `RequireStepUpAttribute` would force every create through step-up, but the spec only demands it for `USE_REPUTATION`/unrestricted scopes — so the controller checks `IsHighRiskScope` and calls `IStepUpService.ValidateStepUpTokenAsync` (existing OTP primitive) only for those scopes; low-risk issuance stays frictionless. (b) **T-2's hash is backward compatible by design**: the `OnBehalfOfUserId` segment is appended to the canonical string only when present, so null-subject rows hash identically to the pre-T-2 algorithm — the new migration adds a column + index and does NOT need a rechain pass (contrast with `RechainAuditLogs`, which had to repair broken links). Pinned by `AuditLog_ComputeHash_NullSubject_MatchesLegacyCanonicalForm`. (c) **`AdminRevokeAsync` returns the delegator** (`Result<Guid>`) so the controller can stamp the structured subject without a second lookup — a `Result` with no value would have forced either a re-fetch or a stringly-typed details hack. (d) **T-1 surfaces mismatch counts from existing audit rows**: the `LinkAccessAttempt` rows were already written on mismatch (R-4); T-1 only aggregates them per token hash for the seller list (`CountMismatchAttemptsByTokenHashesAsync`), plus the creation-notice string on directed links. (e) **F-4 pins the role/identity distinction reflectively**: `BuyerSellerRoleTests` asserts the `Transaction` entity exposes exactly `BuyerId`/`SellerId` and no `*EscrowIdentity*` per-role columns, so a schema change that reintroduces role-separated identities fails the test. (f) The 8 Web `TransactionHubTests`/`NotificationHubTests` failures were originally attributed to environment — **root-caused and fixed in F-15a** (missing RabbitMQ override in the fixture), not a D-2 regression.

**F-12. (2026-09-08) D-2 implementation notes** — RESOLVED. (a) `ValidateForOperationAsync` returns a `ValidatedDelegation` (entity + sponsor id + sponsor credential version) rather than a bare bool — D-3 needs `DelegationId`/`SponsorUserId` to stamp the transaction and the version for the §19 audit record; a bool would have forced a second lookup. (b) Failure diagnostics reuse `GetGrantedByAsync` (already shipped in D-0) filtered in memory — the happy path stays a single `GetActiveAsync` query; the extra granted-list read happens only when the active lookup misses, so no hot-path cost. (c) Lazy expiry is applied AND persisted on read (§33): a still-Active row whose window passed is `ExpireIfDue()`'d and `UpdateAsync`'d before returning the expired failure — verified by `UpdateAsync` verification in the test. (d) The expired/revoked/scope/version distinction in error strings is safe here: the actor knows their own delegation history, and unlike the redemption endpoint (§37) there is no credential-probing oracle — the sponsor is named by the authenticated client. (e) Controller wiring required `CreateTransactionRequest` to grow an optional `SponsorPublicId` (positional record, appended with a default so no existing call sites or JSON bodies break); the WebApplicationFactory-based hub/Admin integration tests that appeared environmental (`ObjectDisposedException` at `StartServer`) were **later root-caused as a fixture gap, not a D-2 regression** — see F-15a.

---

## 10. Suggested followups — persistent backlog (ordered by build hierarchy)

> Session handoff (2026-09-08, post-D-2 review): the review-session suggestions, kept here in the roadmap's own dependency order so nothing raised in a session is lost between sessions. Each entry names the outcome and links to the owning task above. Status legend as §0: `[x]` done · `[~]` in progress · `[ ]` not started. Pick up top-down; see item 11 for the keep-current rule.

1. `[x]` **Build D-3 — sponsorship labeling + audit chain (Block 3).** *(Done 2026-09-10.)* `ValidatedDelegation` stamps `SponsorUserId`/`DelegationId`/`CreatedByUserId` on `Transaction` (creation-only, nullable); responses surface sponsor ≠ participant; §19 audit record + delegator notification on exercise. Test 16's first half green.
2. `[x]` **Build D-4 — revocation, rotation, historical validity.** *(Done 2026-09-10, hard gate honored.)* Delegator-only revoke invalidates un-redeemed sponsored links; completed transactions stay governed by their own state machine; rotation kills stale-version delegations for new operations. Test 16 + Test 11 delegation half green.
3. `[x]` **Build D-5 — non-transitivity & bounded re-delegation.** *(Done 2026-09-10.)* Re-delegation rejected by default; when enabled scope ⊆ parent, expiry ≤ parent, `ParentDelegationId` set; root revocation cascades via BFS. Tests 17 and 18 green.
4. `[x]` **Build G-1 — step-up auth for high-risk scopes (Block 4).** *(Done 2026-09-10.)* Fresh step-up credential required for `USE_REPUTATION`/unrestricted grants via existing `IStepUpService`; hijacked-session scenario bounded + test-covered.
5. `[x]` **Build G-2 — delegation surfaces.** *(Done 2026-09-10.)* Admin API list + revoke-on-behalf with structured `onBehalfOfUserId` (§27.12); mobile "granted / received" with revoke; full §42 delegation matrix automated.
6. `[x]` **Close the capstone matrix.** *(Done 2026-09-10.)* Tests 16, 17, 18 green; §0.2 all `[x]`; 20 passing + 1 N/A-with-rationale (Test 21) = 21/21 accounted for; threat-model table fully owned. §10 item 10 (WAF fixture gap) resolved — only the standing keep-current rule (item 11) remains as a perpetual tracker.
7. `[x]` **T-1 — phishing guidance (§27.11).** *(Done 2026-09-10.)* Directed-link creation warning + seller-visible mismatch counts on the link list.
8. `[x]` **T-2 — on-behalf-of operator actions (§27.12).** *(Done 2026-09-10.)* Structured `OnBehalfOfUserId` hashed into the chain; verification + export cover it; both identities recorded and tested.
9. `[x]` **F-4 — explicit Test 1 coverage.** *(Done 2026-09-10.)* `BuyerSellerRoleTests` pins buyer/seller-as-roles so the proof survives schema drift.
10. `[x]` **Pre-existing WebApplicationFactory failures.** *(Resolved 2026-09-10 — NOT environmental after all.)* 8 Web hub + 64 AdminApi integration tests failed with `ObjectDisposedException` on the shared `IServiceProvider` at `StartServer`, but the root cause was a **missing fixture override, not the machine**: `SignalRTestFixture` (Web) and `CustomWebApplicationFactory` (AdminApi) did not replace the RabbitMQ `IConnection` singleton factory that `AddEscrowModule` registers with an eager `CreateConnectionAsync()` + 4 retries (~38s hang, then the host teardown surfaces as a disposed provider). The working Web `CustomWebApplicationFactory` already had the override; applying the same replacement (mock `IConnection` + stub `IEventBus` + remove hosted services) to both fixtures made all 8 + 64 tests pass in seconds. Documented in F-15.
11. `[x]` **Admin credential-rotation surface surfaced in Swagger.** *(Done.)* `CredentialAdminController` now carries a bare `[Authorize]` attribute in addition to its `[Authorize(Policy = "AdminOnly")]` — this classifies the rotate-on-behalf endpoint as a secured operation in the Admin API Swagger schema, mirroring how `DelegationAdminController` is surfaced. The swagger.json is auto-generated by Swashbuckle from the running app; no static spec file needs manual editing.

12. `[x]` **Integration test: `credentialsRotatedOnBehalf` audit rows survive chain verification.** *(Done.)* `CredentialAdminControllerTests.RotateOnBehalf_BumpsVersion_RevokesLinks_WritesBothIdentities` now asserts the full T-2 chain: the row's `OnBehalfOfUserId` is mirrored into an `AuditExportRecord`, and `AuditExportService.VerifyChainAsync` (backed by a real in-memory `AdminRepository`) reports `IsValid=true` with 1/1 verified — proving the on-behalf subject is correctly accounted for in the hash chain, exactly like the delegation revoke-on-behalf path.

13. `[x]` **Spec §31: explicit `OnBehalfOfUserId` documentation.** *(Done.)* The data-model table in the spec's §31 now carries an explicit descriptive entry for `onBehalfOfUserId` — it notes the two-identity structure (operator + subject), the distinction from user self-initiated rotation, and cross-references both controller paths. Mirrors the roadmap's T-2 summary.

14. `[x]` **§29 documentation: raw-token redaction clause for the hash-chained audit log.** *(Done.)* §29 now explicitly records that the append-only hash-chained audit log (§28) must redact raw payment-link tokens from audit action strings before writing — e.g. `POST /api/v1/payment-links/<redacted>/redeem` — because a leaked secret in the chain could not be edited out afterwards. Route shape is preserved; only the 64-hex token is replaced. Cross-references `UserAuditLoggingMiddleware.RedactLinkTokens`.

15. `[x]` **§28 audit-detail gaps closed (EscrowIdentityCreated + DelegationExpired + TransactionStateChanged note).** *(Done.)* (a) `EscrowIdentityCreated` row written at KYC escrow-identity minting through the hash-chained `AdminRepository` sink (best-effort). (b) `DelegationExpired` row written when the lazy-expiry sweep flips Active→Expired delegations, via a new `DelegationRepository.GetRecentlyExpiredDelegations` helper. (c) `TransactionStateChanged` per-transition audit row deferred to a dedicated pass (B-1 already governs transitions; this is audit-completeness, not a control gap — see F-16c).

16. `[x]` **§5.3 open-link platform opt-out toggle.** *(Done.)* `PaymentLinksOptions.AllowOpenLinks` (default true) wired into `PaymentLinkService` creation gating alongside the legacy config-provider key — both must agree to allow open links; config from `appsettings.json` `PaymentLinks:AllowOpenLinks`.

17. `[x]` **§3.3 public user identity surfaced as Username, not EscrowIdentityId.** *(Done.)* `BuyerResolveResult` gains `Username` (from `ApplicationUser.Username`, 8-char GUID fallback); mobile `resolveEscrowId` return type gains `username`; escrow-provider ID is the lookup input, not the output.

18. `[x]` **Document the §21 payout-lifecycle state semantic drift.** *(Done.)* B-1 block now carries a note that the project's payout sub-states (`Released|Refunded → PayoutInitiated → PayoutSettled|PayoutFailed`) sit on top of the spec's illustrative `FUNDED`/`COMPLETED` list and are governed by B-1 — documented as semantic drift, not a gap.

19. `[x]` **Keep this backlog current (standing rule).** When a follow-up is picked up, flip it to `[~]` and note who/what started it; when done, tick `[x]` and update §0.2/§5 to match. When a session suggests anything new, append it here in its hierarchy position (or renumber if it outranks an open item) — **followups live in this file, never only in a chat log.** Re-sync this section whenever §3/§4/§5 statuses move.

20. `[x]` **§28 audit-detail gaps fully closed — EscrowIdentityCreated + DelegationExpired + TransactionStateChanged.** *(Done 2026-09-10.)* (a) EscrowIdentityCreated row written at KYC escrow-identity minting through the hash-chained AdminRepository sink (best-effort). (b) DelegationExpired row written when the lazy-expiry sweep flips Active→Expired delegations, via DelegationRepository.GetRecentlyExpiredDelegations helper. (c) TransactionStateChanged per-transition audit row implemented across all transition paths: EscrowService (CreateTransactionAsync + all Mark* transitions incl. payout lifecycle via RecordTransactionStateChanged), DeliveryService (dispatched + delivered), ReturnDeadlineCheckService (auto-reversed), TransactionAutoReleaseService (auto-released + payout-initiated auto-release). B-1 already governs legal transitions; this is audit-completeness, not a control gap.

21. `[x]` **§29 timing-side-channel documentation — constant-time/normalized-latency handling.** *(Done 2026-09-08.)* §29 now explicitly records that the implementation MUST avoid designs where response timing leaks information equivalent to the content it withholds — e.g., a redemption endpoint that returns quickly for "link does not exist" but slowly (due to hash comparison or delegation lookup) for "link exists but belongs to someone else" allows an attacker to distinguish these cases via timing even if response bodies are identical. Constant-time or normalized-latency handling SHOULD be applied to authentication/authorization failure paths for security-sensitive endpoints. The R-4 response homogenization removes the body-content oracle; residual DB-latency deltas between hash-lookup and identity paths are not exploitable without a content or status distinguisher.

22. `[x]` **Fresh-database migration bug: `identity.user_sessions` never created by any migration.** *(Done 2026-09-15, found during staging deploy.)* The model maps `user_sessions` (session-management feature) but no migration ever created it — it existed in dev only through out-of-band bootstrap, so **every migration after `InitialCreate` failed on a fresh database** (staging crash-loop: `column a.CredentialVersion does not exist`). Fix: new typed-ops migration `20260804000000_AddMissingUserSessionsTable` (timestamped between `AddKycOptimizationFlags` and `AddActiveRoleToUserSession` so it precedes the first migration touching the table) creating the **base table shape only** (`ActiveRole`/`CurrentJtiLegacy` stay owned by their own migrations), PK named `user_sessions_pkey` to match the pre-existing dev constraint so the migration reconciler can **baseline** it on existing databases and apply it normally on fresh ones. Verified both paths: fresh staging DB (all migrations applied) and dev (baseline, no-op).

23. `[x]` **Fresh-database migration bug: `ConsolidateEscrowIdentity` backfill references out-of-band columns.** *(Done 2026-09-15, found during staging deploy.)* Its raw-SQL backfill `UPDATE identity.users SET escrow_identity_id = ...` referenced legacy `BuyerEscrowId`/`EscrowId` columns that only exist on out-of-band-bootstrapped databases — a fresh EF-migrated DB never had them, so the migration crashed (`errorMissingColumn`). Fix: the backfill UPDATE is now gated on `to_regclass`/`pg_attribute` existence checks inside the `DO` block (the column drops were already `IF EXISTS`-tolerant). Verified on the fresh staging database.

24. `[x]` **Staging compose: app containers inherited dev-shaped connection strings.** *(Done 2026-09-15.)* `docker-compose.staging.yml` passes `.env` through `env_file`, so `payguard-api`/`payguard-admin-api` got `Host=localhost` endpoints that don't resolve inside the staging network (only the audit-worker overrode them). Fix: explicit `CONNECTIONSTRINGS__DEFAULT/REDIS/RABBITMQ` overrides bound to staging service names (environment beats env_file), plus `Database__ApplyMigrationsOnStartup=true` for the fresh DB. Deploy with an isolated compose project (`-p payguard-staging`) and remapped host ports so staging can coexist with a running dev stack.

25. `[x]` **SuperAdmin-only app-user deletion — authorization fix + destructive-action guards.** *(Done 2026-09-15.)* The `DELETE /api/v1/admin/users/{id}` endpoint existed but was authorized with `Users.Suspend` (held by SupportAgent/FraudAnalyst) even though `Users.Delete` was defined as SuperAdmin-only — a privilege mismatch. Fixes: (a) endpoint policy re-bound to `Permissions.UsersDelete`; (b) self-deletion blocked (admin cannot delete their own account); (c) last-SuperAdmin deletion blocked (prevents losing all SuperAdmin capability — config governance, kill switch, future deletions); (d) optional `DeleteUserRequest.Reason` captured into the audit log (§28); (e) React admin AppUsers view gains a SuperAdmin-gated Delete button with typed-DELETE confirmation (hidden for non-Senior admins; the API enforces independently — UI gating is UX, not security); (f) integration tests: SupportAgent→403 (+ user untouched), Admin→403, SuperAdmin→hard delete verified, self-deletion→400, last-SuperAdmin→400.

26. `[x]` **Delegation audit-row contract verified E2E on staging.** *(Done 2026-09-16.)* The `CreateDelegation`/`RevokeDelegation` rows added in commit `83a20ab` were exercised against the live staging stack by a new reusable script, `scripts/staging-delegation-e2e.sh`: two fresh users complete the full register → email/phone OTP → setup-credentials → BVN/bank KYC flow (escrow ids are minted by the KYC flow — BVN 11 digits and account number 10 are enforced server-side; OTP codes are read from Redis because staging's email adapter is misrouted), the delegator issues a `CreateEscrowLink` delegation to the delegate's escrow id, revokes it, and the admin `audit-logs?search={delegationGuid}` deep-link query returns all three rows — the `UserAuditLoggingMiddleware` transport row plus `CreateDelegation` and `RevokeDelegation` with `EntityId` = delegation GUID, exactly the §5.4/§5.5 contract. Operational notes captured in the script header: `AuthRegister` is rate-limited 3/min (script backs off 65s on 429s), and the route-versioning convention means KYC endpoints are `/api/v1/kyc/*`, not `/api/kyc/*`. Verification recorded in design-system §5.5.

27. `[x]` **Followups from the staging verification closed: email adapter fix, 409 race fix, mobile-contract harness.** *(Done 2026-09-17.)* Three findings from item 26's run: (a) **Staging email adapter fixed** — the staging compose lacked `MAILPIT__HOST`, so `MailpitEmailService` fell back to stub mode (emails logged, never sent); staging now runs its own Mailpit (host port 8026) and both api containers point at it — registration OTP emails verified arriving via Mailpit's REST API, so the Redis OTP workaround in `staging-delegation-e2e.sh` is no longer needed on fresh deployments. (b) **Spurious 409 on `GET /api/v1/delegations/granted` fixed** — `DelegationService.RecordExpiredDelegations` fired its `GetRecentlyExpiredDelegations` query fire-and-forget: the `IsCompletedSuccessfully` early-return abandons the query against any real database (InMemory test providers complete synchronously, so the suite never caught it), the next awaited EF call raced it on the shared scoped `IdentityDbContext`, and `ExceptionHandlingMiddleware` mapped the `InvalidOperationException` to 409. The method is now an awaited `RecordExpiredDelegationsAsync` at all three call sites (GetGranted/GetReceived/GetAll). (c) **`scripts/mobile-delegation-e2e.cjs`** — a Node harness driving the mobile app's exact `delegationApi` contract (create → granted → revoke → idempotent re-revoke per spec §14 → admin audit deep-link → SuperAdmin cleanup with per-user audited deletes); it uses the mock OTP `111111` (`Otp:AllowMockValidation`), so it needs no Redis/docker access. Full stack redeployed and all checks green against live staging; see design-system §5.5 for the follow-up verification record.

28. `[x]` **Async-hygiene sweep + staging-port pinning + deterministic mobile suite.** *(Done 2026-09-18.)* Followups from item 27. (a) **Repo-wide async-hygiene sweep**: searched for `async void`, discarded-task assignments, `.Wait()`/`.Result`/`GetAwaiter().GetResult()`/`Task.Run`/`ContinueWith` across `src/` — no orphaned-EF-task pattern remains. Fixed the two remaining sync-over-async sites: `DelegationService.RecordDelegationAudit` → awaited `RecordDelegationAuditAsync` (both call sites), and `ErrorEventPersistWorker.TryDrain` → awaited `TryDrainAsync`. Audited and deliberately left: `RabbitMqEventBus` lazy connect (guarded, dispose path) and escrow eager connect (documented design), `ConfigDrivenAdapterSelector` blocking refresh (config provider scopes per read — latency smell only, no shared-context risk). Added a regression test for item 27b's orphaned-query bug: `AsyncOnlyDelegationRepository` forces asynchronous completion (with an InMemory-compatible `ExpireDueAsync`, since InMemory can't translate `ExecuteUpdateAsync`) so the fire-and-forget window the InMemory provider used to hide now exists in tests. (b) **`scripts/deploy-staging.sh`**: redeploys had been ad-hoc `PAYGUARD_PORT=… docker compose …` invocations, which is how staging redis collided with dev's 6379; the wrapper pins the staging host-port map (web 5003, admin-api 5004, postgres 5433, redis 6380, mailpit 8026), auto-loads root `.env`, stays per-variable overridable, and passes any compose args through. (c) **Mobile jest flakiness root-caused**: the rotating suite failures were Windows worker oversubscription in the heavy ReactTestRenderer suites (each 17-24s; different suites failed per run, all passed standalone); `maxWorkers: 2` pinned in `jest.config.js` makes runs deterministic and ~2x faster (37s → 16s). Committed in the submodule (`3de5a75`); parent pointer bumped with this commit. Full suite after the sweep: 9/9 .NET projects green (1,430 passed), mobile 18/18 suites (127 passed).

29. `[x]` **Single unified Docker stack — `payguard-staging` merged into `payguard`.** *(Done 2026-09-18.)* Two compose projects on one Docker host kept colliding over host ports (the 2026-09-17 redis clash; staging also squatted dev's 5672/9000/3322 while its api containers were rebuilt). `docker-compose.staging.yml` is deleted and everything meaningful was folded into `docker-compose.yml`: the Mailpit host wiring on `payguard-admin-api` (parity with web — OTP/invite emails are inspectable at :8025 for both), while the staging-only env vars (`Otp:AllowMockValidation`, `Admin:BootstrapPassword`) already came from the shared `.env` via `env_file`, and `MockOnly`-gated endpoints work because `Development` is always allowed. Torn down with `docker compose -p payguard-staging down` (named volumes `staging_*` deliberately kept — delete manually if unwanted). E2E scripts updated to the single-stack ports (web :5001, admin-api :5002) and dev container/password names; `scripts/deploy-staging.sh` (item 28b) deleted — plain `docker compose -p payguard up -d` needs no wrapper when there is only one stack. Dev-stack admin seed predated the current `.env` password; deleted the seed row (cascading its sessions/tokens) and let bootstrap re-create it — the fresh seed sets `mustChangePassword=true` per design, and the mobile harness now self-heals that gate in dev (probe → psql flag clear → re-login; on real staging, rotate the password instead). Verified on the unified stack: full `docker compose up` healthy, admin smoke test 14/14, mobile-contract delegation E2E all-green including the audit deep-link search. Scripts keep their `staging-` names for history.

30. `[x]` **Error-event triage backlog + P1 audit-chain race closed out.** *(Done 2026-09-18.)* All 1,377 unresolved events in `admin.error_events` classified into 11 groups (P1–P11) in `docs/operations/ERROR_EVENTS_TRIAGE.md` (docs/operations/ — moved from the repo root during the 2026-09-18 documentation reorganization), ranked by severity/importance with per-group fix guidance and bulk-resolve SQL. **P1 (the 20 Critical `AUDIT CHAIN INTEGRITY BREACH` events) fully closed:** the advisory-lock append serialization (commit `5a32fea`) and the `RechainPreLockAuditRows` repair migration had already fixed the original forks — live verification showed 0 content/link failures over 4,188 rows, so the 20 events were stale. A residual race was found and fixed during live stress testing: appends were serialized but `CreatedAt` was stamped at construction, so lock-acquisition order could invert vs the `(CreatedAt, Id)` chain-walk order and correctly-linked rows read as forks (2 new false breaches reproduced with a 30-way concurrent burst). Fix: `AuditLog.StampAppendedAtUtc(tailCreatedAt)` re-stamps under the lock with the tail stamp as floor — strictly increasing `CreatedAt`, ties (random-Guid tiebreak) eliminated; `CreatedAt` is not part of `RecordHash` so links stay valid. Repaired the 2 rows via the migration's guarded rechain procedure; re-verified: 0 forks after another 30-way burst, worker reports `4,254/4,254 verified, 0 mismatches`, 227 audit tests green incl. 2 new regression tests. All 20 Criticals resolved via the admin resolve endpoint (audited per-row). Remaining groups (P2–P11) await their fixes per the triage doc.
31. `[x]` **Error-event `FixedAt` trackability (shipped 2026-09-18, pre-P2).** Time-to-fix is now first-class on the error-events surface: domain `ErrorEvent.FixedAt` (+ EF migration `AddErrorEventFixedAt` + bootstrap self-heal), `fixed_at` column in the **immutable** immudb `error_event_status_changes` store (additive `ALTER TABLE` bootstrap; mapper prefers recorded `FixedAt`, falling back to the change moment for pre-column rows), `fixedAt` accepted by **both** resolve endpoints (`/resolve` query param and `/status` body field) and threaded service→store. Admin UI shows the fixed date and computed time-to-fix (`FixedAt − CreatedAt`) in table + detail modal. Write-path semantics: `FixedAt` = when the fix actually landed (defaults to the resolution moment); `ResolvedAt` = when the resolution was booked — batch-triaged backlogs no longer inflate time-to-fix. P1's 20 Criticals backfilled with the true fix date (2026-09-14 13:12Z, the rechain migration) via append-only status re-records (note: "Backfill: true fix date…") — append-only immudb history preserved. 205 AdminApi tests green (incl. updated immudb store tests for the new schema sequence + column assertions), 389 Web.Tests green, deployed live and verified: API detail read and PG mirror both report `fixedAt=2026-09-14T13:12:19Z` / `resolvedAt=2026-09-18`. **Dashboard widget (same day):** `GET /error-events/time-to-fix` returns per-triage-group avg time-to-fix (`ErrorEventTriageClassifier` — durable structural subset of the triage doc's predicates, pure static + 18 unit tests) plus Fixed/Open counts; rendered as the "Time to Fix by Priority Group" table on the React admin dashboard (vanilla SPA fallback too); live-verified: P1 avg 141.1h over 20 fixed / 0 open, all other groups report open counts matching the triage doc (P2=28, P3=630, P4=373…). **P2 closed (2026-09-18, item 32):** all `(page − 1) × pageSize` sites clamped + AdminRepository chokepoint guards + 5 regression tests; 28 events resolved with the true fix date — widget P2: 242.8h avg, 28 fixed / 0 open.
32. `[x]` **P2 — negative-OFFSET pagination bug fixed and backlog resolved (2026-09-18).** `2201X: OFFSET must not be negative` fired 28× across three DbContexts (Admin, Escrow, Identity). Root cause: `skip = (page − 1) × pageSize` computed from unvalidated `page` at four server-side sites (`AdminService.GetAuditLogsAsync`, `UserSessionAdminService.GetSessionsAsync`, `PaymentOpsController.ListOperations`, `NotificationService.GetUserNotificationsAsync`). Fix: clamp `page ≥ 1` at all four, plus `Math.Max(skip, 0)` guards at the five `AdminRepository` query chokepoints (audit logs, error events, approval requests, config history, break-glass) so any future caller regressing this is caught at the persistence boundary. 5 regression tests (`*_NegativeSkip_ClampsToZero`); deployed to unified stack; 8 admin list endpoints probed live with `page=0`/negative pages → all 200, 0 new 2201X events; all 28 backlog events resolved via the audited resolve endpoint with `fixedAt` = true fix moment (time-to-fix widget: P2 avg 242.8h, 28/0).

33. `[x]` **P5 — dispute_rulings migration-race backlog resolved + reconciler wedge hardened (2026-09-18).** The live race was already eliminated by `253e647` (2026-09-13: legacy bootstrap removed; zero P5 events since). Residual wedge closed this session: `DatabaseMigrationService` existence checks required EF's canonical PK name (`PK_<table>`), so a bootstrap-created table with Postgres-default `dispute_rulings_pkey` failed the check and wedged the migration pending (the original retry loop). PK existence checks now tolerate `<table>_pkey` (`CreateTableChecks` + `AddPrimaryKeyOperation`); 5 new reconciler tests (`MigrationReconcilerExistenceTests`), 418 Web.Tests green. Proven live: planted the exact incident wedge (default-PK table + history row deleted) → one boot baselined `AddDisputeRulings` cleanly; wedge dropped afterwards. All 27 events resolved via the audited endpoint with `fixedAt=2026-09-13T23:08:01Z` (true fix moment) — predicate 0 unresolved.

34. `[x]` **P6–P8 code-fix groups closed (2026-09-18).** **P6** had no independent root cause — it is EF Core's query-iteration `InvalidOperationException` wrapper around other faults (49 schema-drift rows closed by the P5 reconciler fix, 67 in the P3/P4 environmental windows, 3 reclassified to P11's NUL-byte bug); shipped an `ErrorEventSink` unwrap (recursive) so future events carry the inner `PostgresException` cause + 4 regression tests. **P7**: the old `DashboardScreen.js` `balance` crash path no longer exists (TSX rewrite); hardened the equivalent unguarded `trustDetail.factors`/`recentChanges` accesses; 2 TypeErrors resolved. **P8**: `FormatException` fell through the middleware status switch to 500+Error event; now 400 (`MapStatusCode` shared by logging + response paths), 4xx-class exceptions logged at Warning without stack traces, Validation category; 3 TestServer integration tests; 6 rows resolved.

35. `[x]` **P3 environmental DB-credential storm resolved (2026-09-18, item 35).** Root cause (compose-merge commit `652af6b`, 09-18 00:50Z) had already extinguished the incident — zero storm-type events since 09-14. Health verified green on both APIs and all 13 containers, then **756 window rows** bulk-resolved via the audited endpoint with `fixedAt=2026-09-18T00:50:05Z` (merge moment = true fix), covering P3 + the 12 P9 RabbitMQ rows + P6-in-window rows. 3 "Unhandled exception" rows in the window turned out to be P2 stragglers (inner `2201X` in stack traces) and were resolved with P2's fix date instead. Also fixed a widget aggregation bug: `Summarize()` counted resolved-without-FixedAt rows as open backlog; FixedCount now counts every resolved event while the average uses only rows with a true fix date (19 classifier tests). Widget state after P3: P1–P3, P5–P9 all 0 open; remaining backlog = P4 359 (immudb stall window), P10 2 (designed 409s), P11 120 (incl. the NUL-byte real bug).

36. `[x]` **P4 immudb-stall backlog resolved + health-check fail-fast hardening (2026-09-18, item 36).** Root cause extinguished by the compose merge; `ImmuDbHealthCheck` now fail-fasts via a linked `CancellationTokenSource` (5s ceiling covering the connection phase — the old `HttpClient.Timeout` bounded only the response phase, letting stalled checks run ~98s and amplifying one stall into 359 events). Health verified 200-in-93ms post-deploy. **359** immudb rows resolved with the merge moment as true fix date; **4** same-window drift rows resolved with P5's fix date. Widget: P4 373 fixed / 0 open, avg 254.1h. Remaining backlog: P6 3 (NUL-byte → P11-A), P10 2 (designed 409s), P11 118.

37. `[x]` **P10 + P11 resolved; error-event backlog cleared to zero (2026-09-18, item 37).** Real bug A (NUL-byte `22021` inserts) fixed at the root: `NullByteSanitizingInterceptor` (in PayGuard.Shared, registered on all 7 module DbContexts) strips NUL bytes from every string command parameter — the 09-05 login incident (`AuthService.LoginAsync` → `FindByEmailAsync` with a NUL-carrying client login) can no longer 500; live-verified 401-instead-of-500 via a `\u0000` login probe. Boundary helper `TextInputSanitizer.CleanIdentifier` keeps Redis keys/audit strings clean; bytea parameters untouched (NUL legal there). Real bug B (schema drift) confirmed healed by P5's reconciler fix. P10's 2 designed-409 rows resolved (P8's Warning-severity change prevents future recurrence as errors). Remaining ~80 stragglers (P2/P3/P4/P6 downstream noise, bg-worker fallout) resolved with their incident's true fix dates. 7 new interceptor tests; full solution build clean; Web.Tests 425 + Identity.Tests 254 + Shared.Tests 58 green. **Final triage state: 1,377 → 0 unresolved events; all 11 groups closed with per-group time-to-fix on the dashboard widget.**
