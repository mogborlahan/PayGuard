# PayGuard — Holistic Support Playbook

> **Comprehensive support reference** covering every feature in the PayGuard platform.
> Use this playbook to diagnose, troubleshoot, and resolve support issues across all modules.
>
> **Version:** 1.0
> **Last Updated:** July 22, 2026

---

## Table of Contents

1. [Platform Overview](#1-platform-overview)
2. [User Registration & Authentication](#2-user-registration--authentication)
3. [KYC & Identity Verification](#3-kyc--identity-verification)
4. [Escrow Transactions](#4-escrow-transactions)
5. [Payment Links](#5-payment-links)
6. [Payment Processing](#6-payment-processing)
7. [Wallet Management](#7-wallet-management)
8. [Dispute Resolution](#8-dispute-resolution)
9. [Delivery & Return Tracking](#9-delivery--return-tracking)
10. [Seller Settlement Rules & KYB](#10-seller-settlement-rules--kyb)
11. [Rider Reputations](#11-rider-reputations)
12. [Notifications](#12-notifications)
13. [Admin Portal](#13-admin-portal)
14. [Growth KYB & Volume Limits](#14-growth-kyb--volume-limits)
15. [Mock Test Mode](#15-mock-test-mode)
16. [Real-Time SignalR](#16-real-time-signalr)
17. [Security & Monitoring](#17-security--monitoring)
18. [Database & Infrastructure](#18-database--infrastructure)
19. [Error Code Reference](#19-error-code-reference)
20. [FAQ & Common Issues](#20-faq--common-issues)

---

## 1. Platform Overview

### 1.1 Architecture

PayGuard is a **modular monolith** — a single .NET 10 ASP.NET Core application with bounded modules:

| Module | Schema | Purpose |
|--------|--------|---------|
| Identity | `identity` | Auth, users, roles, JWT |
| Escrow | `escrow` | Transaction lifecycle |
| Wallet | `wallet` | Balances, transfers |
| Payments | `payments` | Payment processing, Paystack |
| KYC | `kyc` | Identity verification |
| Dispute | `dispute` | Dispute resolution |
| Notifications | `notifications` | In-app, push, email, SMS |
| Admin | `admin` | Audit, config, dashboard |

### 1.2 API URLs

| Environment | User API | Admin API |
|-------------|----------|-----------|
| Local Dev | `http://localhost:5001` | `http://localhost:5002` |
| Swagger UI | `http://localhost:5001/swagger` | — |

### 1.3 Infrastructure Services

| Service | Port | Purpose |
|---------|------|---------|
| PostgreSQL | 5432 | Primary database |
| Redis | 6379 | Caching, locks, token blacklist |
| RabbitMQ | 5672 / 15672 | Event bus (management UI) |
| MinIO | 9000 / 9001 | Object storage (KYC docs, evidence) |

---

## 2. User Registration & Authentication

### 2.1 NIN-Only Registration Flow

Registration is a **4-step process**. Steps 1-3 require only a NIN (11-digit National Identification Number).

#### Step 1: Register with NIN
```
POST /api/v1/auth/register
{ "nin": "91234567891" }
```
**Success Response:** `{ "registrationToken": "abc123..." }`
**Failure Response:** `{ "error": "Invalid NIN format", "statusCode": 400 }`

#### Step 2: Set Email
```
POST /api/v1/auth/set-email
{ "registrationToken": "abc123...", "email": "user@example.com" }
```
An OTP is sent to the email address.

#### Step 3: Verify Email OTP
```
POST /api/v1/auth/verify-email
{ "email": "user@example.com", "otp": "482915" }
```

#### Step 4: Setup Credentials
```
POST /api/v1/auth/setup-credentials
{ "registrationToken": "abc123...", "username": "alicej", "password": "SecurePass123!" }
```
**Success Response:** JWT `accessToken` + `refreshToken`

### 2.2 Login

Users can log in with **either email or username**:
```
POST /api/v1/auth/login
{ "login": "user@example.com", "password": "SecurePass123!" }
```

### 2.3 Common Auth Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"Invalid NIN format"` | NIN not 11 digits | Verify NIN length. Test NINs: 91234567891–91234567895 |
| `"Registration token expired"` | Session timed out (>30 min) | Restart registration from step 1 |
| `"Invalid OTP"` | Wrong or expired OTP | Request new OTP (OTPs expire in 10 min) |
| `"Login field is required"` | Both `login` and `password` required | Ensure `login` field is either email or username |
| `"Invalid credentials"` after many attempts | Account locked (5 failed attempts) | Wait 15 min or contact admin to unlock |
| Registration returns `"Email is invalid"` | Stale server process | Kill all `dotnet.exe` processes and restart (see §20.1) |
| 401 on all endpoints | Expired JWT | Refresh token via `POST /api/v1/auth/refresh` |

### 2.4 Password Requirements

- Minimum 8 characters
- At least 1 uppercase letter
- At least 1 lowercase letter
- At least 1 digit
- At least 1 special character

### 2.5 Token Management

| Action | Endpoint |
|--------|----------|
| Login | `POST /api/v1/auth/login` |
| Refresh Token | `POST /api/v1/auth/refresh` |
| Sign Out (this device) | `POST /api/v1/auth/revoke` — body `{refreshToken}`. Anonymous and always `200`, including for an unknown token (an error code would make it a probe for whether a stolen token is still live). |
| Logout (all devices) | `POST /api/v1/auth/logout-all` — JWT required; revokes every session and blacklists the caller's JWT. |
| Revoke one session | `POST /api/v1/auth/sessions/{id}/revoke` — JWT required; refuses the caller's own session. |
| Forgot Password | `POST /api/v1/auth/forgot-password` |
| Reset Password | `POST /api/v1/auth/reset-password` |
| Verify Token | `POST /api/v1/admin/auth/verify` (admin) |

### 2.6 Single Device Enforcement

Users can only be logged in on **one device at a time**. If a user logs in on a new device:
- The previous session is invalidated
- The old JWT is added to the Redis token blacklist
- The device ID is updated in the user's profile

---

## 3. KYC & Identity Verification

### 3.1 Component-Based Scoring

| Component | Points | Method |
|-----------|--------|--------|
| NIN Verification | 20 | Prembly identity verification |
| Face Match / Liveness | 20 | Prembly liveness check |
| Phone Number | 5 | OTP verification |
| Email | 5 | OTP verification |
| BVN Verification | 10 | Prembly bank verification |
| Bank Account Setup | 5 | Bank account name verification |
| KYB (Seller only) | Additional | Business registration approval |

**Buyer Max Score:** 40 (NIN+Face+Phone+Email)
**Seller Max Score:** 60 (Buyer max + BVN+Bank)
**Seller with KYB:** 60+ (KYB adds compliance but doesn't increase base score)

### 3.2 KYC Status State Machine

```
NotSubmitted → Pending (document uploaded)
    ├── Verified (admin approved) → EscrowID generated
    └── Rejected (admin rejected) → Reset → NotSubmitted
         └── Pending (resubmitted)
```

### 3.3 Verification Endpoints

| Action | Endpoint | Notes |
|--------|----------|-------|
| NIN Verification | `POST /api/v1/kyc/verify-nin` | 
| NIN + Face (combined) | `POST /api/v1/kyc/verify-nin-with-face` | One round trip; preferred for optimization |
| BVN Verification | `POST /api/v1/kyc/verify-bvn` | |
| BVN + Face (combined) | `POST /api/v1/kyc/verify-bvn-with-face` | One round trip; preferred for optimization |
| Face Match | `POST /api/v1/kyc/verify-face` | Liveness check |
| Bank Account | `POST /api/v1/kyc/bank-account` | Settle account name must match BVN/NIN |
| Upload Document | `POST /api/v1/kyc/documents/upload` | Sellers only — buyers skip document upload |
| KYC Status | `GET /api/v1/kyc/status` | Returns current status + component breakdown |

### 3.4 KYC Document Types

| Document Type | Required For | Notes |
|---------------|-------------|-------|
| Business Registration | Sellers (KYB) | CAC certificate, TIN document |
| National ID (NIN Slip) | Both | Auto-verified via Prembly |
| International Passport | Both | Manual review |
| Driver's License | Both | Manual review |
| Voter's Card | Both | Manual review |
| Utility Bill | Both | Proof of address |

### 3.5 Trust Score Formula

**Buyer Trust Score:**
```
BuyerScore = NIN(20) + FaceMatch(20) + PhoneVerified(5) + EmailVerified(5)
            = 50 max
```

**Seller Trust Score:**
```
SellerScore = BuyerScore + BVN(10) + BankAccount(5) + KYB(0)
            = 65 max
```

**Final Score (with trading volume):**
```
Final = (BaseScore × VolumeModifier) - DisputePenalty
```
Where VolumeModifier is capped at 1.0 and DisputePenalty is -20 per active dispute.

### 3.6 Trust Score Color Bands

| Score | Color | Meaning |
|-------|-------|---------|
| 0–39 | Red | CRITICAL: Profile doesn't match transaction value |
| 40–74 | Yellow | NOTICE: Reliable for small trades |
| 75–100 | Green | VERIFIED: Proven track record |

### 3.7 Common KYC Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"NIN verification failed"` | Invalid NIN or Prembly error | Check NIN format (11 digits). Retry. |
| `"BVN verification failed"` | BVN mismatch or bank issue | Ensure BVN matches NIN name exactly |
| `"Face match failed"` | Poor image quality | Retake photo in good lighting |
| `"Bank account name mismatch"` | Account name ≠ BVN/NIN name | Account name must match verified identity |
| `"Only sellers can upload KYC documents"` | Buyer trying to upload documents | Buyers verify via NIN/BVN/Face — no docs needed |
| Document expiry | KYC document >365 days old | Admin must reset KYC, user re-uploads |

---

## 4. Escrow Transactions

### 4.1 Transaction Lifecycle

```
Created → AwaitingFunding → Funded → InProgress → Delivered → Released
                                                ↕           ↕
                                          Disputed     Cancelled/Refunded
```

### 4.2 Transaction Statuses

| Status | Meaning | Who Can Act |
|--------|---------|-------------|
| `Created` | Initial state | Buyer can fund |
| `AwaitingFunding` | Waiting for payment | Buyer must fund via Paystack |
| `Funded` | Payment received | Seller can dispatch |
| `InProgress` | Seller dispatched | Buyer waits for delivery |
| `Delivered` | Buyer confirmed receipt | Buyer/Seller can release or dispute |
| `Released` | Funds sent to seller | — (terminal) |
| `Cancelled` | Cancelled before funding | — (terminal) |
| `Refunded` | Refunded to buyer | — (terminal) |
| `Disputed` | Dispute opened | Admin must resolve |

### 4.3 Transaction Endpoints

| Action | Endpoint |
|--------|----------|
| Create Transaction | `POST /api/v1/escrow` |
| List Transactions | `GET /api/v1/escrow` |
| Buyer's Transactions | `GET /api/v1/escrow/buyer-transactions` |
| Seller's Transactions | `GET /api/v1/escrow/seller-transactions` |
| Get Transaction | `GET /api/v1/escrow/{id}` |
| Transaction Events | `GET /api/v1/escrow/{id}/events` |
| Fund Transaction | `POST /api/v1/escrow/{id}/fund` |
| Start Delivery | `POST /api/v1/escrow/{id}/start-delivery` |
| Confirm Delivery | `POST /api/v1/escrow/{id}/confirm-delivery` |
| Release Funds | `POST /api/v1/escrow/{id}/release` |
| Cancel Transaction | `POST /api/v1/escrow/{id}/cancel` |
| Auto-Release | `POST /api/v1/escrow/{id}/auto-release` |
| Reassign Buyer | `PUT /api/v1/escrow/{id}/buyer` |
| Open Dispute | `POST /api/v1/escrow/{id}/dispute` |

> The resource segment is `escrow`, not `transactions`; the previous revision of this table
> used pre-versioning paths that 404 on the live API.

### 4.4 Timeline & Auto-Cancel

| Service | Action | Schedule |
|---------|--------|----------|
| Auto-Cancel | Cancels unfunded transactions | Runs every 30 min |
| Auto-Release | Releases funds 14 days after delivery | Runs hourly |
| Payment Reminder | Reminds buyers of unpaid transactions | Runs hourly |

### 4.5 CBN Tier 3 Limits (Sellers without KYB)

| Limit | Value |
|-------|-------|
| Per-transaction max | ₦2,000,000 |
| Daily cumulative max | ₦5,000,000 |
| Monthly cumulative max | ₦20,000,000 |

### 4.6 Common Transaction Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"Buyer and seller must be different"` | Same user as buyer/seller | Transactions require two different users |
| `"Buyer identity verification required"` | Buyer hasn't completed KYC | Buyer must verify NIN + Face |
| `"Seller identity verification required"` | Seller hasn't completed KYC | Seller must verify NIN + Face |
| `"Per-transaction limit exceeded"` | Amount > ₦2M without KYB | Seller must complete KYB |
| `"Daily cumulative limit exceeded"` | >₦5M today without KYB | Wait until next day or complete KYB |
| `"Monthly cumulative limit exceeded"` | >₦20M this month without KYB | Seller must complete KYB |
| `"Monthly milestone reached"` | ₦20M monthly threshold hit | Seller must complete KYB to continue |

---

## 5. Payment Links

### 5.1 How Payment Links Work

1. **Seller creates** a payment link tied to a specific buyer
2. **HMAC-SHA256 token** cryptographically binds buyer+seller IDs
3. **Fee preview** shown before generation
4. **Delivery fee** (optional) — exempt from 1% platform fee
5. **Link shared** with buyer via share URL: `{host}/pay/{token}`
6. **Buyer accesses** link → authenticates → checks match → creates escrow

### 5.2 Fee Structure

```
Escrow Amount    = UnitPrice × Quantity
Buyer Fee (1%)   = Escrow Amount × 0.01
Total Price      = Escrow Amount + Buyer Fee + Delivery Fee
Seller Fee (1%)  = Escrow Amount × 0.01
Seller Payout    = (Escrow Amount × 0.99) + Delivery Fee
Platform Revenue = Buyer Fee + Seller Fee
```

### 5.3 Payment Link Statuses

| Status | Meaning |
|--------|---------|
| `Active` | Link is live and redeemable |
| `Used` | Buyer has redeemed the link |
| `Cancelled` | Seller cancelled the link |
| `Expired` | Link passed its expiry date |

### 5.4 Payment Link Endpoints

| Action | Endpoint |
|--------|----------|
| Create Link | `POST /api/v1/payment-links` |
| Get Link | `GET /api/v1/payment-links/{token}` |
| List Links | `GET /api/v1/payment-links` |
| Redeem Link | `POST /api/v1/payment-links/{token}/redeem` |
| Cancel Link | `DELETE /api/v1/payment-links/{id}` |
| Analytics | `GET /api/v1/payment-links/analytics` |
| Fee Preview | `GET /api/v1/payment-links/fee-preview?unitPrice=&quantity=&deliveryFee=` |
| Extend Expiry | `PATCH /api/v1/payment-links/{id}/extend` |

### 5.5 Create Payment Link Request

```json
{
  "description": "iPhone 13 Pro Max",
  "detailedDescription": "Brand new, sealed box. 128GB, Sierra Blue",
  "category": "Electronics",
  "quantity": 1,
  "unitPrice": 500000.00,
  "currency": "NGN",
  "expiresAt": "2026-08-01T00:00:00Z",
  "inspectionWindowHours": 48,
  "buyerPublicId": "PG-ABCD123",
  "deliveryFee": 5000.00
}
```

### 5.6 Delivery Fee Rules

| Rule | Details |
|------|---------|
| Fee exempt from 1% charge | Delivery fee is NOT subject to buyer or seller 1% fee |
| Seller keeps 100% | Seller receives full delivery fee in payout |
| Max value | ₦0 to ₦10,000,000 per link |
| Validation | Must be ≥ 0 |

### 5.7 Common Payment Link Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"A buyer must be locked"` | No `buyerPublicId` provided | Seller must resolve buyer via EscrowID |
| `"Buyer not found"` | Invalid EscrowID | Check EscrowID format (9 chars with checksum) |
| `"Seller must complete KYC"` | Seller not verified | Complete NIN + Face verification |
| `"Buyer must complete KYC"` | Buyer not verified | Buyer must complete NIN + Face |
| `"This payment link cannot be redeemed"` | Redemption rejected (generic — R-4) | True reason (buyer mismatch, own-link, stale, lockout…) is in the LinkAccessAttempt audit row, not the response |
| `"Payment link expired"` | Link past expiry | Seller can extend expiry via `/extend` |

---

## 6. Payment Processing

### 6.1 Paystack Integration

PayGuard uses **Paystack** for payment processing:
- **Initialize Payment:** Creates a Paystack checkout session
- **Verify Payment:** Confirms payment success via Paystack API
- **Webhooks:** Real-time payment notifications
- **Transfer API:** Payout disbursement to sellers
- **Virtual Accounts:** Dedicated NUBAN accounts per user

### 6.2 Payment Flow

```
1. User selects "Pay Now" on a transaction
2. POST /api/v1/payments/initialize → returns Paystack authorization URL
3. User completes payment on Paystack checkout page
4. Paystack sends webhook POST to /api/v1/payments/webhook
5. Webhook verified via HMAC-SHA256 signature
6. Payment status updated → Escrow transaction funded
7. User redirected back to app via callback URL
```

### 6.3 Webhook Processing

Paystack sends webhooks to: `POST /api/v1/payments/webhook`

| Webhook Event | Action |
|---------------|--------|
| `charge.success` | Mark payment as successful, fund escrow |
| `transfer.success` | Mark payout as settled |
| `transfer.failed` | Mark payout as failed, log reason |

### 6.4 Webhook Security

- **HMAC-SHA256 Signature** verified on every webhook
- **Redis Idempotency Check** prevents duplicate processing (24h TTL)
- IP restricted to Paystack's webhook IPs in production

### 6.5 Virtual Accounts

Each user can have a dedicated NUBAN account number for receiving payments:
```
POST /api/v1/payments/virtual-account/assign       # issue a NUBAN
POST /api/v1/payments/virtual-account/deactivate   # step-up protected
```

### 6.6 Mock Payment Mode

When `Paystack:SecretKey` contains "mock" or "test" (case-insensitive):
- All payment initializations return mock success
- All webhooks auto-approve
- Test accounts receive `TEST` receipt codes

### 6.7 Common Payment Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"Payment initialization failed"` | Paystack API error | Check Paystack secret key. Check network. |
| `"Transaction not found"` | Invalid transaction ID | Ensure transaction exists and buyer owns it |
| `"Payment verification failed"` | Reference mismatch | Wait for webhook. Check Paystack dashboard. |
| Webhook not received | Network or Paystack issue | Trigger retry from Paystack dashboard |
| `"Duplicate payment"` | Same reference processed twice | Check idempotency key. Already handled by Redis. |

---

## 7. Wallet Management — REMOVED

> **There is no wallet product.** This section used to document a stored-balance wallet with
> balance lookups, internal transfers, withdrawals, freeze/close states and `/api/wallet/*`
> endpoints. None of it exists: there is no wallet controller, no wallet table, and no
> `/api/wallet/*` route on either host.
>
> PayGuard holds money only as **escrowed funds** on `escrow.transactions`, moved by the
> payment and payout adapters. There is no user-level balance to credit, debit, freeze or
> withdraw.
>
> If a customer asks about a "wallet balance": PayGuard does not hold a balance for them.
> Funds exist only for the duration of an escrow, and are then released to the seller or
> refunded to the buyer. Any wallet URL a client still calls returns 404.

---

## 8. Dispute Resolution

### 8.1 Dispute Lifecycle

```
Open → UnderReview → Resolved (Released to seller / Refunded to buyer)
                   → Dismissed
```

### 8.2 Who Can Dispute

| Role | When |
|------|------|
| **Buyer** | After seller starts delivery (InProgress) |
| **Seller** | After buyer confirms delivery (Delivered) |
| **Admin** | Can escalate/resolve any dispute |

### 8.3 Dispute Endpoints

| Action | Endpoint |
|--------|----------|
| Open Dispute | `POST /api/v1/dispute/{transactionId}` |
| List My Disputes | `GET /api/v1/dispute` |
| Get Dispute | `GET /api/v1/dispute/{id}` |
| Get Dispute for Transaction | `GET /api/v1/dispute/transaction/{transactionId}` |
| List Evidence | `GET /api/v1/dispute/{id}/evidence` |
| Upload Evidence | `POST /api/v1/dispute/{id}/evidence/upload` |
| Delete Evidence | `DELETE /api/v1/dispute/{id}/evidence/{evidenceId}` |
| Send Message | `POST /api/v1/dispute/{id}/messages` |
| Get Messages | `GET /api/v1/dispute/{id}/messages` |
| Appeal (party, one-time) | `POST /api/v1/dispute/{id}/appeal` |
| Pending (admin) | `GET /api/v1/dispute/pending` |
| Escalate | `POST /api/v1/admin/disputes/{id}/escalate` |
| Resolve | `POST /api/v1/admin/disputes/{id}/resolve` |
| Dismiss | `POST /api/v1/admin/disputes/{id}/dismiss` |

> The dispute resource is **singular** (`dispute`) on the Web API and is version-prefixed.
> `POST /api/v1/escrow/{id}/dispute` is the same operation reached through the escrow path.

### 8.4 Auto-Escalation

Disputes left in **Open** status for **7 days** are automatically escalated to `UnderReview`.

### 8.5 Dispute Resolution Types

| Resolution | Action |
|------------|--------|
| **Release to Seller** | Funds sent to seller via Paystack Transfer |
| **Refund to Buyer** | Funds returned to buyer via Paystack Transfer |
| **Dismissed** | Transaction status unchanged, dispute closed |

### 8.6 Common Dispute Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"Only buyer can dispute after delivery"` | Seller trying to dispute | Seller can only dispute after dispatch |
| `"Only seller can dispute after dispatch"` | Buyer trying to dispute | Buyer can only dispute after delivery |
| `"Dispute already exists"` | Transaction already disputed | Check existing dispute. Only one per transaction. |

---

## 9. Delivery & Return Tracking

### 9.1 Delivery Flow

```
Seller dispatches item → Rider/bus/formal courier assigned → Buyer notified with PIN
→ Buyer receives item → Enters PIN → Delivery confirmed
```

### 9.2 Delivery Statuses

| Status | Meaning |
|--------|---------|
| `DispatchSubmitted` | Seller submitted delivery details |
| `InTransit` | Item is with rider/courier |
| `Delivered` | Buyer confirmed receipt |
| `DeliveryOverdue` | Delivery time exceeded |

### 9.3 Delivery PIN System

- Seller generates a **delivery PIN** when dispatching
- Buyer enters the PIN in-app upon receiving the item
- PIN confirms delivery
- Excessive PIN failures → `FlaggedForReview = true` → Admin alert sent

### 9.4 Return Flow

```
Buyer requests return → Seller approves → Buyer dispatches return
→ Seller receives → Enters PIN → Return confirmed → Refund processed
```

### 9.5 Return Statuses

| Status | Meaning |
|--------|---------|
| `ReturnRequired` | Return initiated by buyer |
| `ReturnDispatchSubmitted` | Buyer dispatched the return |
| `ReturnConfirmed` | Seller received the return |
| `ReturnOverdue` | Return deadline exceeded |

### 9.6 Common Delivery/Return Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"Invalid delivery PIN"` | Wrong PIN entered | Check PIN with seller. Max 3 attempts before flag. |
| `"Delivery PIN flagged"` | Excessive wrong attempts | Admin must review and clear flag. |
| `"Return deadline exceeded"` | Return not completed in time | Admin can override or extend deadline |
| `"Delivery overdue"` | Item not delivered on time | Check with rider/courier. Admin can reset. |

---

## 10. Seller Settlement Rules & KYB

### 10.1 KYB (Know Your Business)

Sellers with high transaction volumes must complete **KYB** (business verification):
- Upload **CAC certificate** (Certificate of Incorporation)
- Upload **TIN** (Tax Identification Number)
- Document type: `BusinessRegistration`
- Reviewed by admin via KYB Reviews

### 10.2 CBN Tier 3 Limits

Sellers without KYB are restricted to CBN Tier 3 individual limits:

| Constraint | Limit |
|------------|-------|
| Per-transaction | ₦2,000,000 max |
| Daily cumulative | ₦5,000,000 max |
| Monthly cumulative | ₦20,000,000 max |

### 10.3 Settlement Rule: Bank Name Match

The name on the seller's payout bank account **MUST exactly match** the name on their verified BVN/NIN.
- When the seller sets up their bank account, the system compares:
  - `Prembly-returned account name` vs `user.FirstName + " " + user.LastName`
- Uses **fuzzy word-overlap matching** (≥50% overlap)
- Mismatch → account setup rejected with clear error

### 10.4 Growth KYB Milestone

When a seller's monthly volume hits **₦20,000,000**:
1. New transaction creation is **blocked** with a KYB prompt
2. Payouts on existing transactions are **blocked** with a KYB prompt
3. Admin gets a **real-time alert** via SignalR
4. Listed in **Growth KYB** admin view
5. Admin can verify KYB to lift restrictions

### 10.5 Admin KYB Actions

| Action | Endpoint |
|--------|----------|
| View KYC Reviews | `GET /api/v1/admin/kyc/pending` |
| Approve KYC Document | `POST /api/v1/admin/kyc/{documentId}/approve` |
| Reject KYC Document | `POST /api/v1/admin/kyc/{documentId}/reject` |
| Set KYC Status manually | `PUT /api/v1/admin/users/{id}/kyc-status` |
| View Growth KYB sellers | `GET /api/v1/admin/kyb/threshold-sellers` |

> `POST /api/admin/users/{id}/kyb/verify` does not exist; manual KYC action goes through
> `PUT /api/v1/admin/users/{id}/kyc-status`.

---

## 11. Rider Reputations

### 11.1 Rider Tracking

Each delivery assigns a rider (informal) or courier (formal):

| Field | Description |
|-------|-------------|
| Rider/Bus Name | Name of the rider or transport service |
| Rider/Bus Phone | Contact number |
| Pickup Station | Location where buyer collects (informal) |
| Formal Courier | Company name (DHL, UPS, etc.) |
| Tracking Code | Courier tracking number |
| Handoff Photo | Photo of item handed to rider |

### 11.2 Rider Reputation Scoring

| Factor | Impact |
|--------|--------|
| On-time delivery rate | Positive |
| Lost packages | Negative |
| Customer complaints | Negative |
| Dispute involvement | Negative |

### 11.3 Admin Rider View

- List of all riders with reputation scores
- High-dispute-ratio riders highlighted
- Recently active riders (last 7 days / last 30 days)
- Summary: total riders, high-dispute, recently active

---

## 12. Notifications

### 12.1 Notification Channels

| Channel | Delivery Method | Status |
|---------|----------------|--------|
| In-app | SignalR real-time + Database | Active |
| Email | Mailgun API | Configured |
| SMS | Termii API | Configured |
| Push | Firebase Cloud Messaging | Configured |

### 12.2 Notification Types

| Type | Trigger |
|------|---------|
| `transaction.created` | Escrow created |
| `transaction.funded` | Payment received |
| `transaction.in_progress` | Seller dispatched |
| `transaction.delivered` | Buyer confirmed |
| `transaction.released` | Funds sent to seller |
| `transaction.cancelled` | Transaction cancelled |
| `transaction.refunded` | Transaction refunded |
| `dispute.opened` | Dispute opened |
| `dispute.escalated` | Dispute escalated to review |
| `dispute.resolved` | Dispute resolved |
| `delivery.dispatched` | Item dispatched |
| `delivery.confirmed` | Delivery confirmed |
| `delivery.pin.flagged` | PIN failures flagged |
| `fraud.flagged` | Fraud detection alert |
| `fraud.admin.alert` | Admin fraud notification |
| `growth.kyb.triggered` | ₦20M threshold hit |
| `growth.kyb.payout_blocked` | Payout blocked by KYB |
| `admin.broadcast` | Admin system broadcast |

### 12.3 Notification Endpoints

| Action | Endpoint |
|--------|----------|
| List Notifications | `GET /api/v1/notifications` (supports `?unreadOnly=true&page=&pageSize=`) |
| Unread Count | `GET /api/v1/notifications/unread-count` |
| Mark Read | `POST /api/v1/notifications/{id}/read` |
| Preferences | `GET/PUT /api/v1/notifications/preferences` |
| Digest | `GET /api/v1/notifications/digest` |

> There is no `read-all` and no `notifications/devices` endpoint — marking all read is done
> by the client issuing `{id}/read` per notification, and device tokens are registered through
> the mobile push registration path, not the Web API.

### 12.4 Common Notification Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| Notifications not showing | SignalR disconnected | Check connection. Auto-reconnect (0, 2s, 5s, 10s, 30s). |
| Push not delivered | FCM token expired | Re-register device token |
| Missing email notification | Mailgun quota exceeded | Check Mailgun dashboard. Check spam folder. |
| Digest not sent | Background service issue | Check `NotificationDigestBackgroundService` logs |

---

## 13. Admin Portal

### 13.1 Admin Roles & Permissions

| Role | Permissions |
|------|------------|
| **SuperAdmin** | Full access — manage admins, config, kill switches, all operations |
| **Admin** | Dispute resolution, user management, escrow oversight, payment review |
| **SupportAgent** | View escrows, basic user support, dispute handling, ping still-waiting. Deliberately does **not** hold `Transactions.Manage` — that also gates ledger-split configuration, reconciliation and payment-ops retry, so it stays with SuperAdmin/Admin. |
| **FraudAnalyst** | View transactions, flag accounts, fraud reports |
| **Auditor** | Read-only audit logs, reports, dashboard |
| **Viewer** | Read-only dashboard |
| **ConfigApprover** | Approves Sensitive (Tier 2) configuration changes in the approvals queue. Cannot approve Critical (Tier 3) changes or any money-moving approval, and cannot propose changes of its own. |

### 13.2 Dashboard Cards

| Card | Data Source | Description |
|------|-------------|-------------|
| Total Users | Identity DB | All registered users |
| Active Users | Identity DB | Users not locked out |
| Transactions | Escrow DB | All transactions |
| Completed | Escrow DB | Released transactions |
| Escrow Volume | Escrow DB | Sum of all amounts |
| Pending KYB | KYC DB | Documents pending review |
| Active Disputes | Dispute DB | Open + UnderReview |
| Revenue | Payments DB | 2% platform fee (1% buyer + 1% seller) |

### 13.3 Admin Sections

| Section | URL Path | Function |
|---------|----------|----------|
| Dashboard | `/` | Summary stats, trends, active transactions |
| App Users | `/users` | User management, search, disable, roles |
| Transactions | `/transactions` | List, search, filter, release, cancel, refund |
| KYB Reviews | `/kyc` | Review business registration documents |
| Growth KYB | `/kyb-threshold` | Sellers at ₦20M threshold pending verification |
| Disputes | `/disputes` | Open, escalate, resolve, dismiss |
| Deliveries | `/deliveries` | Track active deliveries, flagged items |
| Returns | `/returns` | Track return items, overdue returns |
| Riders | `/riders` | Rider reputations |
| Payments | `/payments` | Transaction payments |
| Payment Links | `/payment-links` | All seller payment links |
| Wallets | `/wallet` | Freeze/unfreeze/close wallets |
| Configuration | `/config` | System config (SuperAdmin only) |
| Team Members | `/team-members` | Manage admin accounts |
| Broadcast | `/broadcast` | Send system-wide notifications |
| Audit Logs | `/audit` | Immutable action log |

### 13.4 Admin API Endpoints

| Action | Endpoint |
|--------|----------|
| Dashboard | `GET /api/v1/admin/dashboard` |
| Trends | `GET /api/v1/admin/dashboard/trends?days=30` |
| SLA Status | `GET /api/v1/admin/dashboard/sla` |
| Sidebar Counts | `GET /api/v1/admin/dashboard/sidebar` |
| Delivery Stats | `GET /api/v1/admin/dashboard/delivery-stats` |
| List Users | `GET /api/v1/admin/users?page=&search=&role=` |
| Get User | `GET /api/v1/admin/users/{id}` |
| Disable User | `POST /api/v1/admin/users/{id}/disable` |
| Enable User | `POST /api/v1/admin/users/{id}/enable` |
| Revoke Tokens | `POST /api/v1/admin/users/{id}/revoke-tokens` |
| Clear Device | `POST /api/v1/admin/users/{id}/clear-device` |
| Invite User | `POST /api/v1/admin/users/invite` |
| Set KYC Status | `PUT /api/v1/admin/users/{id}/kyc-status` |
| Set Trust Score | `PUT /api/v1/admin/users/{id}/trust-score` |
| List Transactions | `GET /api/v1/admin/transactions?page=&status=` |
| Get Transaction | `GET /api/v1/admin/transactions/{id}` |
| Cancel Transaction | `POST /api/v1/admin/transactions/{id}/cancel` |
| Refund Transaction | `POST /api/v1/admin/transactions/{id}/refund` |
| Release Funds | `POST /api/v1/admin/transactions/{id}/release` |
| KYB Threshold Sellers | `GET /api/v1/admin/kyb/threshold-sellers` |
| Pending KYC Documents | `GET /api/v1/admin/kyc/pending` |
| Approve KYC Document | `POST /api/v1/admin/kyc/{documentId}/approve` |
| Reject KYC Document | `POST /api/v1/admin/kyc/{documentId}/reject` |
| Audit Logs | `GET /api/v1/admin/audit-logs` |
| Verify Audit Chain | `GET /api/v1/admin/audit-logs/verify-chain` |
| Config Governance (read) | `GET /api/v1/admin/config/governance/{key}` |
| Config Governance (edit) | `PUT /api/v1/admin/config/governance/{key}` |
| Config Rollback | `POST /api/v1/admin/config/governance/{key}/rollback` |
| Review Config Approval | `POST /api/v1/admin/config/approvals/{approvalId}/review` |
| System Lockdown Status | `GET /api/v1/admin/lockdown/status` |
| Toggle Lockdown Aspect | `POST /api/v1/admin/lockdown/toggle` |
| Global Lockdown | `POST /api/v1/admin/lockdown/global` |

> Corrections from the previous revision of this table: the whole family is version-prefixed
> (`/api/v1/admin/...`); `users/{id}/rotate-buyer-escrow`, `users/{id}/reset-kyc` and
> `users/{id}/kyb/verify` **do not exist** (KYC status is set through
> `PUT users/{id}/kyc-status`); config lives under `config/governance/{key}`, not `config/{key}`;
> and the kill switch is the `lockdown` controller, not `kill-switch/{action}`.

### 13.5 Maker-Checker Approvals

High-value operations (amount > threshold) require a **second admin approval**:
- Cancel Transaction
- Refund Transaction
- Release Funds
- Resolve Dispute (seller/buyer)

**Flow:** First admin creates the change (e.g. `PUT /api/v1/admin/config/governance/{key}`) →
a second admin with the approve permission clears it via
`POST /api/v1/admin/config/approvals/{approvalId}/review`.

### 13.6 Admin Login

```
POST /api/v1/admin/auth/login
{ "login": "admin@payguard.com", "password": "<Admin__BootstrapPassword>" }
```
The default admin is `admin@payguard.com`, seeded **only on a fresh database** with the
password from `Admin__BootstrapPassword`. If that setting is unset the host generates a strong
random password and logs it **once** at startup. There is no hardcoded fallback: Production
refuses to start without it. The seeded admin carries `MustChangePassword`, so every admin
call returns 403 until the password is rotated via `POST /api/v1/admin/auth/change-password`.

### 13.7 Common Admin Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| `"The Login field is required"` | Wrong field name in request | Use `login` (not `email`/`username`) |
| Dashboard 500 error | Missing DB table (delivery/return) | Run migrations. If table doesn't exist, error is caught. |
| `"Kill switch active"` | System lockdown aspect enabled | SuperAdmin toggles via `/api/v1/admin/lockdown/toggle` (`/status` reads the current state) |
| `"Not authorized"` | Insufficient permissions | Check admin role permissions. Only SuperAdmin can config. |
| User deletion fails | Self-deletion attempt | Admin cannot delete own account |
| `"Maker-checker approval required"` | High-value transaction | Second admin must approve |

---

## 14. Growth KYB & Volume Limits

### 14.1 Growth KYB Trigger Threshold

When a seller's monthly transaction volume reaches **₦20,000,000** without completing KYB:

**What happens:**
1. 🚫 **New transactions blocked** — seller sees: *"You have reached the ₦20M milestone — please complete KYB"*
2. 🚫 **Payouts paused** — existing transactions can't be released
3. 🔔 **Admin alert** — real-time SignalR notification sent to all connected admins
4. 📋 **Listed in Growth KYB** — appears in admin sidebar under "Growth KYB" with count badge

### 14.2 Admin Growth KYB Actions

1. Admin views **Growth KYB** section in sidebar
2. Sees seller name, monthly volume, transaction count, last transaction date
3. Clicks **View** to see user details
4. Checks/KYB reviews section for pending business documents
5. Approves KYB document or manually verifies KYB
6. Seller restrictions lifted immediately

### 14.3 Admin KYB Verification

```
PUT /api/v1/admin/users/{id}/kyc-status
{ "status": "Verified", "reason": "KYB documents reviewed" }
```

This moves the user's KYC status to `Verified` and recalculates their seller trust score.
There is no dedicated `kyb/verify` endpoint — the KYC-status update is the mechanism, and
approving the uploaded business document at `POST /api/v1/admin/kyc/{documentId}/approve`
is the normal route to it.

### 14.4 Monitoring Growth KYB

- **Sidebar count badge** shows number of sellers at threshold
- **SignalR real-time notification** when trigger fires
- **Audit log** records when threshold was hit
- **Dashboard cards** show overall platform health

---

## 15. Mock Test Mode

### 15.1 When Mock Mode Activates

PayGuard enters mock mode when any of the following conditions are met:
- `Paystack:SecretKey` is empty or null
- `Prembly:SecretKey` is empty or null
- Secret keys contain "mock" (case-insensitive)
- Secret keys contain "test" (case-insensitive)

### 15.2 Mock Mode Behavior

| Component | Behavior in Mock Mode |
|-----------|----------------------|
| Prembly NIN | Returns verified for test NINs: 91234567891–91234567895 |
| Prembly BVN | Returns verified for test BVNs: 22123456781–22123456785 |
| Prembly Face Match | Auto-passes (returns success) |
| Paystack Initialize | Returns mock authorization URL |
| Paystack Verify | Returns mock success with TEST receipt |
| Paystack Transfer | Returns mock success |

### 15.3 Test Profiles

The mock providers resolve a NIN/BVN/account/phone by its **last digit** against
`src/PayGuard.Shared/MockData/MockProfiles.cs` (0/5 → profile 1, 1/6 → profile 2, …).Password for all of them is `PayGuard2024!` — 12 characters, compliant with Identity password policy (uppercase, lowercase, digit, special character).

| Name | NIN | BVN | Phone | Email |
|------|-----|-----|-------|-------|
| Adebayo Okafor | 12345678910 | 22345678910 | 08011111111 | adebayo.okafor@test.com |
| Chiamaka Eze | 12345678921 | 22345678921 | 08022222222 | chamaka.eze@test.com |
| Emeka Okonkwo | 12345678932 | 22345678932 | 08033333333 | emeka.okonkwo@test.com |
| Funmilayo Balogun | 12345678943 | 22345678943 | 08044444444 | funmilayo.balogun@test.com |
| Ibrahim Musa | 12345678954 | 22345678954 | 08055555555 | ibrahim.musa@test.com |

All passwords: `PayGuard2024!`

### 15.4 Test Bank Accounts

| # | Account Number | Bank Code | Resolved Name |
|---|---------------|-----------|---------------|
| 1 | 0123456789 | 011 | MOCK ACCOUNT HOLDER |
| 2 | 0234567890 | 058 | MOCK ACCOUNT HOLDER |
| 3 | 0345678901 | 033 | MOCK ACCOUNT HOLDER |
| 4 | 0456789012 | 044 | MOCK ACCOUNT HOLDER |
| 5 | 0567890123 | 011 | MOCK ACCOUNT HOLDER |

---

## 16. Real-Time SignalR

### 16.1 SignalR Hubs

| Hub | Path | Purpose |
|-----|------|---------|
| Transaction Hub | `/hubs/transaction` | Transaction status updates |
| Notification Hub | `/hubs/notification` | Real-time notifications |
| Admin Hub | `/hubs/admin` | Admin alerts + audit stream |

### 16.2 Admin Hub Events

| Event | Trigger | Payload |
|-------|---------|---------|
| `AuditEvent` | POST/PUT/DELETE audit log | `{ action, entityType, entityId, adminId }` |
| `Notify` | Admin broadcast notifications | `{ type, subject, message }` |
| `KybAlert` | Growth KYB threshold hit | `{ sellerId, monthlyVolume }` |

### 16.3 Connection Management

- **Auto-reconnect** on connection loss (0s, 2s, 5s, 10s, 30s intervals)
- Admin hub starts after successful login
- Joins `admin` and `audit-stream` groups
- Disconnected on logout

### 16.4 Common SignalR Issues

| Issue | Cause | Resolution |
|-------|-------|------------|
| Connection failed | Token expired | Re-login to get fresh token |
| `"Negotiate failed"` | Server not running | Check API is running on correct port |
| Events not received | Not subscribed to groups | Check `SubscribeToAuditStream` invoked |
| Disconnects frequently | Network instability | Auto-reconnect handles this |

---

## 17. Security & Monitoring

### 17.1 Security Layers

| Layer | Technology | What It Protects |
|-------|-----------|------------------|
| Rate Limiting | .NET 10 built-in | Auth endpoints, payment links, webhooks |
| JWT Authentication | Bearer token | All authenticated endpoints |
| Role Authorization | Policy + Role-based | Admin sections, operations |
| Token Blacklist | Redis | Revoked JWT enforcement |
| Step-Up Auth | Redis OTP | Financial mutations (release, cancel, dispute) |
| VPN Detection | Middleware | Detects proxy/VPN usage |
| Admin Restriction | Middleware | Whole Admin API host → localhost/VPN only (deny by default; only `/api/health*` exempt) |
| Security Headers | Middleware | CSP, X-Frame-Options, HSTS |
| Input Sanitization | Filter | XSS prevention |
| Idempotency | Redis | Webhook deduplication |
| HMAC Validation | Crypto | Payment link tokens, Paystack webhooks |

### 17.2 Rate Limits

| Policy | Limit | Scope |
|--------|-------|-------|
| Global | 100/min per IP | All endpoints |
| Auth | 20/min per IP | Login, register, forgot-password |
| PayLink | 20/min per token | Payment link access |
| Webhook | 60/min | Paystack webhooks |
| BuyerIdLookup | 30/min per seller | EscrowID resolution |
| Auth-specific | Various | OTP resend (1/60s), verify (5/min) |

### 17.3 Step-Up Authentication

Operations requiring recent OTP verification (within 5 min):
- Release funds
- Cancel transaction
- Open dispute
- Transfer wallet funds
- Withdraw from wallet
- Deactivate virtual account

### 17.4 Monitoring Stack

| Component | Tool | What It Tracks |
|-----------|------|----------------|
| Application Metrics | OpenTelemetry | Request duration, rate, errors |
| Database Queries | EF Core + OTEL | Query duration, N+1 detection |
| HTTP Client | OpenTelemetry | External API calls (Paystack, Prembly) |
| Structured Logs | Serilog | Application events with context |
| Health Checks | ASP.NET Core | PostgreSQL, Redis, RabbitMQ, MinIO |

### 17.5 Audit Logging

Every POST/PUT/DELETE/PATCH request by an admin is logged to **immudb** (immutable database):
- Action type (Create, Update, Delete)
- Entity type (User, Transaction, KYC Document, etc.)
- Entity ID
- Admin who performed the action
- Details/reason
- Timestamp

Admin audit logs are viewable at: `GET /api/v1/admin/audit-logs`

---

## 18. Database & Infrastructure

### 18.1 Database Schemas

| Schema | Module | Tables |
|--------|--------|--------|
| `identity` | Identity | AspNetUsers, AspNetRoles, AspNetUserRoles, etc. |
| `escrow` | Escrow | transactions, transaction_events, ledger_entries, delivery_records, return_records, buyer_reassignments, rider_reputations |
| `wallet` | Wallet | wallets, wallet_transactions |
| `payments` | Payments | payments, payment_links, virtual_accounts, payout_accounts |
| `kyc` | KYC | kyc_documents |
| `dispute` | Dispute | disputes, dispute_messages, dispute_evidence |
| `notifications` | Notifications | notifications, notification_preferences, device_tokens |
| `admin` | Admin | audit_logs, system_configurations, approval_requests, config_change_history |

### 18.2 Infrastructure Health Checks

| Check | Endpoint | What It Verifies |
|-------|----------|------------------|
| Basic Health | `GET /api/health` | API is running |
| Readiness | `GET /api/health/ready` | All services reachable |
| PostgreSQL | Integrated | Can execute SELECT 1 |
| Redis | Custom | Can PING |
| RabbitMQ | Custom | Connection is open |
| MinIO | Custom | Bucket is accessible |

### 18.3 Docker Management

```bash
# Start all services
docker compose up -d

# Check status
docker compose ps

# View logs
docker compose logs --tail=50

# Restart specific service
docker compose restart postgres

# Stop and delete volumes (DATA LOSS)
docker compose down -v
```

### 18.4 Database Migrations

```bash
# Apply all pending migrations
dotnet ef database update --project src/PayGuard.Web

# List migrations
dotnet ef migrations list --project src/PayGuard.Web

# Add new migration (specific DbContext)
dotnet ef migrations add MigrationName --project src/PayGuard.Payments --context PaymentDbContext

# Remove last migration
dotnet ef migrations remove --project src/PayGuard.Payments --context PaymentDbContext
```

### 18.5 Infrastructure Troubleshooting

| Issue | Check | Fix |
|-------|-------|-----|
| PostgreSQL won't start | `docker compose logs postgres` | Check disk space. Recreate volume. |
| Redis won't connect | `docker compose exec redis redis-cli PING` | Ensure Redis is healthy |
| RabbitMQ connection refused | `docker compose logs rabbitmq` | Check port 5672 isn't in use |
| MinIO bucket missing | MinIO Console (port 9001) | Create buckets: `payguard-kyc`, `payguard-evidence`, `payguard-receipts` |
| "relation does not exist" | Missing migration | Run `dotnet ef database update` |

---

## 19. Error Code Reference

### 19.1 HTTP Status Codes

| Code | Meaning | Common Causes |
|------|---------|---------------|
| 200 | Success | Request completed |
| 202 | Accepted | Maker-checker approval required (high-value operation) |
| 400 | Bad Request | Validation error, invalid input, business rule violation |
| 401 | Unauthorized | Missing/expired JWT |
| 403 | Forbidden | Insufficient permissions |
| 404 | Not Found | Resource doesn't exist |
| 409 | Conflict | Duplicate operation, concurrent modification |
| 410 | Gone | Payment link expired |
| 429 | Too Many Requests | Rate limit exceeded |
| 500 | Internal Error | Server error (check logs) |

### 19.2 Common Error Messages

| Error Message | Module | Resolution |
|---------------|--------|------------|
| `"Invalid NIN format"` | Auth | NIN must be exactly 11 digits |
| `"Invalid or expired registration token"` | Auth | Restart registration from step 1 |
| `"The Login field is required"` | Auth | Use `login` field (email or username) |
| `"Invalid credentials"` | Auth | Wrong password or locked account |
| `"Account is locked"` | Auth | 5 failed attempts. Wait 15 min or contact admin. |
| `"Buyer identity verification required"` | Escrow | Buyer must complete NIN+Face |
| `"Seller identity verification required"` | Escrow | Seller must complete NIN+Face |
| `"Per-transaction limit exceeded"` | Escrow | Max ₦2M without KYB |
| `"Monthly cumulative limit exceeded"` | Escrow | Max ₦20M/month without KYB |
| `"You have reached the ₦20M milestone"` | Escrow | Growth KYB triggered |
| `"A buyer must be locked"` | PaymentLinks | Provide `buyerPublicId` |
| `"This link is not provisioned for you"` | PaymentLinks | Wrong buyer accessing link |
| `"Only sellers can upload KYC documents"` | KYC | Buyers verify via NIN/BVN/Face |
| `"Bank account name mismatch"` | KYC | Account name must match BVN/NIN |
| `"Buyer and seller must be different"` | Escrow | Use different accounts |
| `"Invalid delivery PIN"` | Delivery | Wrong PIN. Max attempts: 3. |
| `"Kill switch active"` | System | System-wide halt. Contact SuperAdmin. |

### 19.3 Validation Error Format

```json
{
  "type": "https://tools.ietf.org/html/rfc7231#section-6.5.1",
  "title": "One or more validation errors occurred.",
  "status": 400,
  "errors": {
    "Email": ["Email is required."],
    "Password": ["Password must be at least 8 characters."]
  }
}
```

---

## 20. FAQ & Common Issues

### 20.1 Stale Server Process

**Problem:** Registration/login returns old errors (e.g., "Email is invalid") after code changes.

**Solution:**
```bash
# Kill all stale processes
taskkill /f /im dotnet.exe
# Or on PowerShell:
Get-Process dotnet | Stop-Process -Force

# Restart using the recommended script
bash scripts/start-dev.sh
```

### 20.2 Database Column Missing Error

**Problem:** `column "XyzColumn" does not exist` on startup.

**Solution:**
```bash
# Apply pending migrations
dotnet ef database update --project src/PayGuard.Web

# Or for Payments-specific migrations:
dotnet ef database update --project src/PayGuard.Payments --context PaymentDbContext
```

### 20.3 Admin Login Fails

**Problem:** Admin unable to log in.

**Causes & Solutions:**
1. **Wrong field name** — Use `login` (not `email` or `username`)
2. **Wrong password** — Default: `Admin@123`
3. **Account not seeded** — Admin seed runs on first startup
4. **Stale server** — Kill old processes and restart

### 20.4 Payments Not Working

**Problem:** Payment initialization or verification fails.

**Solutions:**
1. Check `Paystack:SecretKey` in `.env`
2. Ensure mock mode is correctly configured (mock/test keys)
3. Check Paystack dashboard for transaction logs
4. Verify webhook endpoint is publicly accessible
5. Check idempotency - transactions processed only once

### 20.5 Docker Services Won't Start

**Problem:** Docker containers fail to start.

**Solutions:**
```bash
# Check Docker is running
docker info

# Force recreate
docker compose up -d --force-recreate

# Check specific service logs
docker compose logs postgres
docker compose logs redis
```

### 20.6 Slow Dashboard / Sidebar

**Problem:** Admin sidebar loads slowly.

**Cause:** `GetKybThresholdSellersAsync` query runs on every sidebar render.

**Solution:** Results are cached for 1 minute. If still slow, check database performance.

### 20.7 Port Already in Use

**Problem:** Can't start API because port 5001 or 5002 is in use.

**Solution:**
```bash
# Find what's using the port
netstat -ano | findstr :5001
# Kill the process
taskkill /PID <PID> /F
# Or use the startup script (auto-kills)
bash scripts/start-dev.sh
```

### 20.8 E2E Testing

```bash
# Ensure both APIs are running
# Then run:
k6 run scripts/e2e-smoke-test.js
k6 run scripts/e2e-mobile-flow-test.js
k6 run scripts/load-test.js
```

Expected: **17/17 smoke tests pass**, **load test handles 100 concurrent users**.

### 20.9 Backup & Restore

**Database backup:**
```bash
pg_dump -h localhost -U payguard -d payguard > payguard_backup.sql
```

**Database restore:**
```bash
psql -h localhost -U payguard -d payguard < payguard_backup.sql
```

### 20.10 Getting Help

| Resource | Location | Purpose |
|----------|----------|---------|
| Swagger UI | `http://localhost:5001/swagger` | Interactive API testing |
| API Docs | `docs/API.md` | Complete API reference |
| Architecture | `docs/ARCHITECTURE.md` | System design |
| Setup Guide | `docs/operations/PAYGARD_SETUP_AND_OPS.md` | Dev setup, ops runbook |
| Complete Ref | `docs/api/PAYGARD_COMPLETE_REFERENCE.md` | Everything merged |
| Python Docs Generator | `scripts/generate-html-docs.py` | Generate HTML docs from .md |
| Postman Collection | `docs/api/PayGuard.postman_collection.json` | Pre-built API requests |
| Swagger Spec | `docs/api/swagger-spec.json` | OpenAPI specification |

---

> **Document Version:** 1.0
> **Last Updated:** July 22, 2026
> **Maintainer:** PayGuard Engineering Team
> **Next Review:** September 22, 2026
