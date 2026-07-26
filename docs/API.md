# PayGuard API Reference

> **Complete API reference for the PayGuard escrow platform**
>
> Base URL: `http://localhost:5000` (development) | `https://api.payguard.com` (production)
> All API endpoints use the `/api/v1/` prefix (except auth, health, and webhook).

---

## Table of Contents

1. [Authentication](#1-authentication)
2. [Auth API](#2-auth-api)
3. [Transactions API](#3-transactions-api)
4. [Wallet API](#4-wallet-api)
5. [Payments API](#5-payments-api)
6. [Payment Links API](#6-payment-links-api)
7. [KYC API](#7-kyc-api)
8. [Disputes API](#8-disputes-api)
9. [Notifications API](#9-notifications-api)
10. [Admin API](#10-admin-api)
11. [Health API](#11-health-api)
12. [Webhook API](#12-webhook-api)
13. [SignalR Hubs](#13-signalr-hubs)
14. [Common Types](#14-common-types)
15. [Error Handling](#15-error-handling)

---

## 1. Authentication

### 1.1 Getting a JWT Token

Most endpoints require a JWT access token in the `Authorization` header:

```
Authorization: Bearer {access_token}
```

**Token Lifecycle:**
- Access Token: Default 15 minutes (configurable via `Jwt:AccessTokenExpiryMinutes`)
- Refresh Token: 7 days (configurable via `Jwt:RefreshTokenExpiryDays`)
- Step-Up Token: 5 minutes (short-lived, for financial mutations)

### 1.2 Token Refresh

When the access token expires, use the refresh token to get a new pair:

```http
POST /api/auth/refresh
Content-Type: application/json

{
  "refreshToken": "your-refresh-token"
}
```

### 1.3 Token Revocation

Log out from all devices (blacklists current token + deletes all refresh tokens):

```http
POST /api/auth/logout-all
Authorization: Bearer {access_token}
```

### 1.4 Step-Up Authentication

High-risk operations require step-up verification:

```http
# Step 1: Initiate step-up (sends OTP to registered email/phone)
POST /api/auth/step-up/initiate
Authorization: Bearer {access_token}

# Step 2: Verify OTP and receive short-lived step-up token
POST /api/auth/step-up/verify
Authorization: Bearer {access_token}
Content-Type: application/json

{
  "otp": "123456"
}
```

### 1.5 Rate Limiting by Endpoint

| Policy | Limit | Window | Endpoints |
|--------|-------|--------|-----------|
| `Auth` | 10/min | 1 minute | `/api/auth/*` |
| `AuthRegister` | 3/min | 1 minute | `/api/auth/register` |
| `AuthLogin` | 5/min | 1 minute | `/api/auth/login` |
| `AuthForgotPassword` | 3/min | 1 minute | `/api/auth/forgot-password` |
| `AuthResetPassword` | 3/min | 1 minute | `/api/auth/reset-password` |
| `Global` | 200/min | 1 minute | All authenticated endpoints |
| `Admin` | 300/min | 1 minute | `/api/admin/*` |
| `PayLink` | 20/min | 1 minute | Payment link endpoints |
| `Webhook` | 60/min | 1 minute | `/api/payments/webhook` |

---

## 2. Auth API

Base: `/api/auth`

### 2.1 Register

```http
POST /api/auth/register
Content-Type: application/json

{
  "email": "buyer@example.com",
  "phone": "+2348012345678",
  "password": "SecurePass123!",
  "firstName": "John",
  "lastName": "Doe"
}
```

**Response 200:**
```json
{
  "accessToken": "eyJhbGciOi...",
  "refreshToken": "base64-refresh-token",
  "expiresAt": "2026-07-11T14:00:00Z",
  "userId": "guid",
  "email": "buyer@example.com",
  "firstName": "John",
  "lastName": "Doe",
  "roles": ["Buyer"]
}
```

**Response 400:** `{ "error": "Email already registered", "statusCode": 400 }`

### 2.2 Login

```http
POST /api/auth/login
Content-Type: application/json

{
  "email": "buyer@example.com",
  "password": "SecurePass123!"
}
```

**Response 200:** Same structure as register response

**Response 401:** `{ "error": "Invalid email or password", "statusCode": 401 }`

### 2.3 Refresh Token

```http
POST /api/auth/refresh
Content-Type: application/json

{
  "refreshToken": "base64-refresh-token"
}
```

**Response 200:** Same structure as register response

### 2.4 Verify Email

```http
POST /api/auth/verify-email
Content-Type: application/json

{
  "email": "buyer@example.com",
  "otp": "123456"
}
```

**Response 200:** `{ "message": "Email verified successfully" }`

### 2.5 Verify Phone

```http
POST /api/auth/verify-phone
Content-Type: application/json

{
  "phone": "+2348012345678",
  "otp": "123456"
}
```

**Response 200:** `{ "message": "Phone verified successfully" }`

### 2.6 Forgot Password

```http
POST /api/auth/forgot-password
Content-Type: application/json

{
  "email": "buyer@example.com"
}
```

**Response 200:** `{ "message": "If the email exists, a reset code has been sent." }`

### 2.7 Reset Password

```http
POST /api/auth/reset-password
Content-Type: application/json

{
  "email": "buyer@example.com",
  "resetCode": "654321",
  "newPassword": "NewSecurePass456!"
}
```

**Response 200:** `{ "message": "Password reset successfully" }`

### 2.8 Send Voice OTP

```http
POST /api/auth/send-voice-otp
Content-Type: application/json

{
  "phone": "+2348012345678"
}
```

**Response 200:** `{ "message": "If the phone number is registered, an OTP will be delivered via voice call." }`

### 2.9 Initiate Step-Up

```http
POST /api/auth/step-up/initiate
Authorization: Bearer {token}
```

**Response 200:**
```json
{
  "message": "A verification code has been sent to your registered email and phone.",
  "channels": ["email", "phone"]
}
```

### 2.10 Verify Step-Up

```http
POST /api/auth/step-up/verify
Authorization: Bearer {token}
Content-Type: application/json

{
  "otp": "123456"
}
```

**Response 200:**
```json
{
  "stepUpToken": "short-lived-token",
  "expiresInMinutes": 5
}
```

### 2.11 Logout All

```http
POST /api/auth/logout-all
Authorization: Bearer {token}
```

**Response 200:** `{ "message": "Logged out from all devices successfully" }`

### 2.12 Get Profile

```http
GET /api/auth/profile
Authorization: Bearer {token}
```

**Response 200:**
```json
{
  "userId": "guid",
  "email": "buyer@example.com",
  "firstName": "John",
  "lastName": "Doe",
  "phone": "+2348012345678",
  "kycStatus": "Verified",
  "trustScore": 85,
  "emailVerified": true,
  "phoneVerified": true,
  "createdAt": "2026-01-15T10:30:00Z",
  "lastLoginAt": "2026-07-11T09:00:00Z",
  "roles": ["Buyer"]
}
```

---

## 3. Transactions API

Base: `/api/transactions`

### 3.1 Create Transaction

```http
POST /api/transactions
Authorization: Bearer {token}
Content-Type: application/json

{
  "sellerId": "guid-of-seller",
  "amount": 50000.00,
  "currency": "NGN",
  "description": "iPhone 15 Pro Max",
  "timelineDays": 7
}
```

**Response 200:**
```json
{
  "id": "guid",
  "reference": "PG-20260711-A1B2C3",
  "buyerId": "guid",
  "sellerId": "guid",
  "amount": 50000.00,
  "currency": "NGN",
  "description": "iPhone 15 Pro Max",
  "status": "Created",
  "timelineDays": 7,
  "createdAt": "2026-07-11T12:00:00Z",
  "events": [
    {
      "fromStatus": null,
      "toStatus": "Created",
      "actorId": "guid",
      "reason": null,
      "timestamp": "2026-07-11T12:00:00Z"
    }
  ]
}
```

### 3.2 List User Transactions

```http
GET /api/transactions
Authorization: Bearer {token}
```

### 3.3 Get Transaction by ID

```http
GET /api/transactions/{id}
Authorization: Bearer {token}
```

### 3.4 Fund Transaction

```http
POST /api/transactions/{id}/fund
Authorization: Bearer {token}
```

### 3.5 Start Delivery

```http
POST /api/transactions/{id}/start-delivery
Authorization: Bearer {token}
```

### 3.6 Confirm Delivery

```http
POST /api/transactions/{id}/confirm-delivery
Authorization: Bearer {token}
```

### 3.7 Release Funds (requires step-up)

```http
POST /api/transactions/{id}/release
Authorization: Bearer {token}
Content-Type: application/json

{
  "settlementRef": "RLS-001"
}
```

### 3.8 Cancel Transaction (requires step-up)

```http
POST /api/transactions/{id}/cancel
Authorization: Bearer {token}
Content-Type: application/json

{
  "reason": "Changed my mind"
}
```

### 3.9 Dispute Transaction (requires step-up)

```http
POST /api/transactions/{id}/dispute
Authorization: Bearer {token}
```

### 3.10 Auto-Release (requires step-up)

```http
POST /api/transactions/{id}/auto-release
Authorization: Bearer {token}
```

### 3.11 Get Transaction Events

```http
GET /api/transactions/{id}/events
Authorization: Bearer {token}
```

---

## 4. Wallet API

Base: `/api/wallet`

### 4.1 Get Balance

```http
GET /api/wallet/balance
Authorization: Bearer {token}
```

**Response 200:**
```json
{
  "id": "guid",
  "userId": "guid",
  "balance": 150000.00,
  "currency": "NGN",
  "status": "Active",
  "createdAt": "2026-01-15T10:30:00Z"
}
```

### 4.2 Get Transactions

```http
GET /api/wallet/transactions?page=1&pageSize=20
Authorization: Bearer {token}
```

### 4.3 Transfer (requires step-up)

```http
POST /api/wallet/transfer
Authorization: Bearer {token}
Content-Type: application/json

{
  "toUserId": "guid-of-recipient",
  "amount": 10000.00,
  "currency": "NGN",
  "description": "Payment for services"
}
```

### 4.4 Withdraw (requires step-up)

```http
POST /api/wallet/withdraw
Authorization: Bearer {token}
Content-Type: application/json

{
  "amount": 5000.00,
  "currency": "NGN",
  "description": "Bank transfer withdrawal"
}
```

---

## 5. Payments API

Base: `/api/payments`

### 5.1 Initialize Payment

```http
POST /api/payments/initialize
Authorization: Bearer {token}
Content-Type: application/json

{
  "transactionId": "guid",
  "amount": 50000.00,
  "currency": "NGN",
  "email": "buyer@example.com",
  "callbackUrl": "https://app.payguard.com/payment/callback"
}
```

**Response 200:**
```json
{
  "id": "guid",
  "transactionId": "guid",
  "amount": 50000.00,
  "currency": "NGN",
  "status": "Pending",
  "authorizationUrl": "https://paystack.com/pay/ref-123",
  "reference": "paystack-ref-123",
  "createdAt": "2026-07-11T12:00:00Z"
}
```

### 5.2 Verify Payment

```http
POST /api/payments/verify
Authorization: Bearer {token}
Content-Type: application/json

{
  "reference": "paystack-ref-123"
}
```

### 5.3 Get Payment by Transaction

```http
GET /api/payments/{transactionId}
Authorization: Bearer {token}
```

### 5.4 Get Payment Receipt

```http
GET /api/payments/{transactionId}/receipt
Authorization: Bearer {token}
```

**Response 200:**
```json
{
  "receiptReference": "RCP-20260711-ABC123",
  "paymentId": "guid",
  "transactionId": "guid",
  "amount": 50500.00,
  "currency": "NGN",
  "status": "Success",
  "paystackReference": "paystack-ref-123",
  "paidAt": "2026-07-11T12:05:00Z",
  "generatedAt": "2026-07-11T12:06:00Z"
}
```

### 5.5 Assign Virtual Account

```http
POST /api/payments/virtual-account/assign
Authorization: Bearer {token}
Content-Type: application/json

{
  "email": "buyer@example.com",
  "firstName": "John",
  "lastName": "Doe",
  "phone": "+2348012345678"
}
```

**Response 200:**
```json
{
  "id": "guid",
  "userId": "guid",
  "bankName": "Wema Bank",
  "accountNumber": "1234567890",
  "accountName": "PayGuard/John Doe",
  "isActive": true,
  "createdAt": "2026-07-11T12:00:00Z"
}
```

### 5.6 Get Virtual Account

```http
GET /api/payments/virtual-account
Authorization: Bearer {token}
```

### 5.7 Deactivate Virtual Account (requires step-up)

```http
POST /api/payments/virtual-account/deactivate
Authorization: Bearer {token}
```

---

## 6. Payment Links API

Base: `/api/v1/payment-links`

### 6.1 Get Fee Preview (seller)

```http
GET /api/v1/payment-links/fee-preview?unitPrice=50000&quantity=2&currency=NGN
Authorization: Bearer {token}
```

**Response 200:**
```json
{
  "escrowAmount": 100000.00,
  "buyerFee": 1000.00,
  "totalPrice": 101000.00,
  "sellerFee": 1000.00,
  "sellerPayout": 99000.00,
  "totalFee": 2000.00,
  "currency": "NGN"
}
```

### 6.2 Create Payment Link (seller)

```http
POST /api/v1/payment-links
Authorization: Bearer {token}
Content-Type: application/json

{
  "description": "iPhone 15 Pro Max",
  "detailedDescription": "Brand new iPhone 15 Pro Max, 256GB, Deep Purple. Includes original box and charger.",
  "category": "Electronics",
  "quantity": 1,
  "unitPrice": 1200000.00,
  "currency": "NGN",
  "expiresAt": "2026-07-18T12:00:00Z",
  "inspectionWindowHours": 72
}
```

**Response 200:**
```json
{
  "id": "guid",
  "sellerUserId": "guid",
  "description": "iPhone 15 Pro Max",
  "detailedDescription": "Brand new iPhone 15 Pro Max, 256GB, Deep Purple.",
  "category": "Electronics",
  "inspectionWindowHours": 72,
  "quantity": 1,
  "unitPrice": 1200000.00,
  "escrowAmount": 1200000.00,
  "buyerFee": 12000.00,
  "totalPrice": 1212000.00,
  "sellerFee": 12000.00,
  "sellerPayout": 1188000.00,
  "totalFee": 24000.00,
  "currency": "NGN",
  "status": "Active",
  "shareUrl": "https://payguard.com/pay/abc123token",
  "viewCount": 0,
  "createdAt": "2026-07-11T12:00:00Z",
  "expiresAt": "2026-07-18T12:00:00Z"
}
```

### 6.3 Get Link by Token

```http
GET /api/v1/payment-links/{token}
```

### 6.4 Redeem Link (buyer)

```http
POST /api/v1/payment-links/{token}/redeem
Authorization: Bearer {token}
```

**Response 200 (API clients):**
```json
{
  "transactionId": "guid",
  "reference": "PG-20260711-XYZ789",
  "amount": 1200000.00,
  "buyerFee": 12000.00,
  "total": 1212000.00,
  "currency": "NGN",
  "sellerId": "guid",
  "description": "[Electronics] iPhone 15 Pro Max — Brand new iPhone...",
  "status": "awaiting_payment",
  "message": "Escrow created. Please proceed to payment."
}
```

**Response 302 (Browser form post):** Redirects to `/pay/{token}?success=true&txn={id}`

### 6.5 List Seller Links

```http
GET /api/v1/payment-links?status=Active
Authorization: Bearer {token}
```

### 6.6 Get Analytics

```http
GET /api/v1/payment-links/analytics
Authorization: Bearer {token}
```

**Response 200:**
```json
{
  "totalLinks": 10,
  "activeLinks": 5,
  "usedLinks": 3,
  "expiredLinks": 2,
  "totalViews": 45,
  "conversionRate": 30.0,
  "totalVolume": 5000000.00,
  "totalFees": 100000.00,
  "averageLinkValue": 500000.00
}
```

### 6.7 Cancel Link

```http
DELETE /api/v1/payment-links/{id}
Authorization: Bearer {token}
```

### 6.8 Extend Link Expiry

```http
PATCH /api/v1/payment-links/{id}/extend
Authorization: Bearer {token}
Content-Type: application/json

{
  "extensionDays": 7
}
```

### 6.9 Hosted Pages

| Page | Method | Path | Description |
|------|--------|------|-------------|
| Escrow Landing | GET | `/pay/{token}` | Buyer-facing payment link view |
| Seller Dashboard | GET | `/seller/payment-links` | Payment link management |

---

## 7. KYC API

Base: `/api/kyc`

### 7.1 Submit Document

```http
POST /api/kyc/documents
Authorization: Bearer {token}
Content-Type: application/json

{
  "documentType": "NationalId",
  "fileUrl": "https://minio.payguard.com/kyc/user-123/nin-slip.pdf"
}
```

**Document Types:** `NationalId`, `InternationalPassport`, `DriversLicense`, `VotersCard`, `UtilityBill`, `BusinessRegistration`

### 7.2 Get User Documents

```http
GET /api/kyc/documents
Authorization: Bearer {token}
```

### 7.3 Get KYC Status

```http
GET /api/kyc/status
Authorization: Bearer {token}
```

**Response 200:**
```json
{
  "status": "Pending",
  "documents": [
    {
      "id": "guid",
      "documentType": "NationalId",
      "status": "Verified",
      "fileUrl": "https://...",
      "submittedAt": "2026-07-10T10:00:00Z"
    }
  ]
}
```

### 7.4 Resubmit Document

```http
POST /api/kyc/documents/{documentId}/resubmit
Authorization: Bearer {token}
Content-Type: application/json

{
  "documentType": "NationalId",
  "fileUrl": "https://minio.payguard.com/kyc/user-123/nin-slip-v2.pdf"
}
```

### 7.5 Review Document (admin)

```http
POST /api/kyc/review/{documentId}
Authorization: Bearer {token}  # Requires AdminKYC policy
Content-Type: application/json

{
  "approved": false,
  "rejectionReason": "Document is blurry, please resubmit",
  "notes": "Internal review notes"
}
```

### 7.6 Get Pending Reviews (admin)

```http
GET /api/kyc/pending
Authorization: Bearer {token}  # Requires AdminKYC policy
```

---

## 8. Disputes API

Base: `/api/dispute`

### 8.1 Open Dispute

```http
POST /api/dispute/{transactionId}
Authorization: Bearer {token}
Content-Type: application/json

{
  "reason": "Item not as described — received a different model"
}
```

### 8.2 List User Disputes

```http
GET /api/dispute
Authorization: Bearer {token}
```

### 8.3 Get Dispute by ID

```http
GET /api/dispute/{id}
Authorization: Bearer {token}
```

### 8.4 Add Evidence (URL)

```http
POST /api/dispute/{id}/evidence
Authorization: Bearer {token}
Content-Type: application/json

{
  "fileUrl": "https://minio.payguard.com/evidence/dispute-123/receipt.pdf",
  "description": "Payment receipt showing the transaction"
}
```

### 8.5 Upload Evidence (multipart, requires MinIO)

```http
POST /api/dispute/{id}/evidence/upload
Authorization: Bearer {token}
Content-Type: multipart/form-data

file: @receipt.pdf
description: "Payment receipt showing the transaction"
```

### 8.6 List Disputes by Transaction

```http
GET /api/dispute/transaction/{transactionId}
Authorization: Bearer {token}
```

### 8.7 Add Message

```http
POST /api/dispute/{id}/messages
Authorization: Bearer {token}
Content-Type: application/json

{
  "message": "I can confirm the item was delivered on July 10th"
}
```

### 8.8 Get Messages

```http
GET /api/dispute/{id}/messages
Authorization: Bearer {token}
```

### 8.9 Get Pending Disputes (admin)

```http
GET /api/dispute/pending
Authorization: Bearer {token}  # Requires AdminDispute policy
```

### 8.10 Resolve Dispute (admin)

```http
POST /api/dispute/{id}/resolve
Authorization: Bearer {token}  # Requires AdminDispute policy
Content-Type: application/json

{
  "resolution": "Refund to buyer",
  "adminNotes": "Buyer provided valid evidence of defect"
}
```

### 8.11 Dismiss Dispute (admin)

```http
POST /api/dispute/{id}/dismiss
Authorization: Bearer {token}  # Requires AdminDispute policy
Content-Type: application/json

{
  "reason": "No evidence provided",
  "adminNotes": "Buyer failed to respond within 48 hours"
}
```

### 8.12 Escalate Dispute (admin)

```http
POST /api/dispute/{id}/escalate
Authorization: Bearer {token}  # Requires AdminDispute policy
Content-Type: application/json

{
  "notes": "Escalating to senior team for review"
}
```

---

## 9. Notifications API

Base: `/api/notifications`

### 9.1 List Notifications

```http
GET /api/notifications?unreadOnly=true&page=1&pageSize=50
Authorization: Bearer {token}
```

### 9.2 Get Unread Count

```http
GET /api/notifications/unread-count
Authorization: Bearer {token}
```

**Response 200:** `{ "count": 3 }`

### 9.3 Mark as Read

```http
POST /api/notifications/{id}/read
Authorization: Bearer {token}
```

### 9.4 Get Preferences

```http
GET /api/notifications/preferences
Authorization: Bearer {token}
```

### 9.5 Set Preference

```http
PUT /api/notifications/preferences
Authorization: Bearer {token}
Content-Type: application/json

{
  "eventType": "transaction.status_update",
  "channel": "email",
  "isEnabled": true
}
```

### 9.6 Get Notification Digest

```http
GET /api/notifications/digest
Authorization: Bearer {token}
```

### 9.7 Register Device Token (Push)

```http
POST /api/notifications/devices
Authorization: Bearer {token}
Content-Type: application/json

{
  "token": "fcm-device-token-123",
  "platform": "android"
}
```

### 9.8 Unregister Device Token

```http
DELETE /api/notifications/devices/{token}
Authorization: Bearer {token}
```

### 9.9 Unregister All Devices

```http
DELETE /api/notifications/devices
Authorization: Bearer {token}
```

---

## 10. Admin API

Base: `/api/admin`

> All admin endpoints require the `AdminOnly` authorization policy (roles: SuperAdmin, Admin, SupportAgent).

### 10.1 Dashboard Metrics

```http
GET /api/admin/dashboard
Authorization: Bearer {admin-token}
```

**Response 200:**
```json
{
  "totalUsers": 1500,
  "activeUsers": 892,
  "totalTransactions": 3200,
  "completedTransactions": 2100,
  "activeDisputes": 12,
  "pendingKycReviews": 8,
  "totalPayments": 3100,
  "successfulPayments": 2900,
  "totalEscrowVolume": 250000000.00,
  "completedEscrowVolume": 180000000.00,
  "platformRevenue": 5200000.00,
  "timestamp": "2026-07-11T12:00:00Z"
}
```

### 10.2 Dashboard Trends

```http
GET /api/admin/dashboard/trends?days=30
Authorization: Bearer {admin-token}
```

### 10.3 Dashboard SLA Status

```http
GET /api/admin/dashboard/sla
Authorization: Bearer {admin-token}
```

### 10.4 Dashboard Sidebar Counts

```http
GET /api/admin/dashboard/sidebar
Authorization: Bearer {admin-token}
```

### 10.5 List Users

```http
GET /api/admin/users?page=1&pageSize=50&search=john
Authorization: Bearer {admin-token}
```

**Response 200:**
```json
{
  "page": 1,
  "pageSize": 50,
  "total": 1500,
  "items": [
    {
      "id": "guid",
      "email": "john@example.com",
      "phone": "+2348012345678",
      "firstName": "John",
      "lastName": "Doe",
      "kycStatus": "Verified",
      "trustScore": 85,
      "emailVerified": true,
      "phoneVerified": true,
      "isDisabled": false,
      "createdAt": "2026-01-15T10:30:00Z",
      "lastLoginAt": "2026-07-11T09:00:00Z",
      "roles": ["Buyer", "Seller"]
    }
  ]
}
```

### 10.6 Get User

```http
GET /api/admin/users/{id}
Authorization: Bearer {admin-token}
```

### 10.7 Update KYC Status

```http
PUT /api/admin/users/{id}/kyc-status
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "status": "Verified"
}
```

### 10.8 Update Trust Score

```http
PUT /api/admin/users/{id}/trust-score
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "trustScore": 75
}
```

### 10.9 Add User Role

```http
POST /api/admin/users/{id}/roles
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "role": "Seller"
}
```

### 10.10 Remove User Role

```http
DELETE /api/admin/users/{id}/roles/{role}
Authorization: Bearer {admin-token}
```

### 10.11 Revoke User Tokens

```http
POST /api/admin/users/{id}/revoke-tokens
Authorization: Bearer {admin-token}
```

### 10.12 Disable User

```http
POST /api/admin/users/{id}/disable
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Violation of terms of service"
}
```

### 10.13 Enable User

```http
POST /api/admin/users/{id}/enable
Authorization: Bearer {admin-token}
```

### 10.14 List Transactions

```http
GET /api/admin/transactions?page=1&pageSize=50&status=Funded&search=PG-202607
Authorization: Bearer {admin-token}
```

### 10.15 Get Transaction

```http
GET /api/admin/transactions/{id}
Authorization: Bearer {admin-token}
```

### 10.16 Cancel Transaction

```http
POST /api/admin/transactions/{id}/cancel
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Admin-initiated cancellation"
}
```

### 10.17 Refund Transaction

```http
POST /api/admin/transactions/{id}/refund
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Admin-initiated refund"
}
```

### 10.18 Release Transaction Funds

```http
POST /api/admin/transactions/{id}/release
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "settlementRef": "ADM-RLS-001"
}
```

### 10.19 Resolve Dispute for Seller

```http
POST /api/admin/transactions/{id}/disputes/{disputeId}/resolve-seller
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "settlementRef": "ADM-DSR-001"
}
```

### 10.20 Resolve Dispute for Buyer

```http
POST /api/admin/transactions/{id}/disputes/{disputeId}/resolve-buyer
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Refund due to item not as described"
}
```

### 10.21 Get Pending KYC Reviews

```http
GET /api/admin/kyc/pending
Authorization: Bearer {admin-token}  # Requires AdminKYC policy
```

### 10.22 Approve KYC Document

```http
POST /api/admin/kyc/{documentId}/approve
Authorization: Bearer {admin-token}
```

### 10.23 Reject KYC Document

```http
POST /api/admin/kyc/{documentId}/reject
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "rejectionReason": "Document is blurry",
  "notes": "Please upload a clearer image"
}
```

### 10.24 Get Pending Disputes

```http
GET /api/admin/disputes/pending
Authorization: Bearer {admin-token}
```

### 10.25 Get Dispute

```http
GET /api/admin/disputes/{id}
Authorization: Bearer {admin-token}
```

### 10.26 Escalate Dispute

```http
POST /api/admin/disputes/{id}/escalate
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "notes": "Escalating due to complexity"
}
```

### 10.27 Resolve Dispute

```http
POST /api/admin/disputes/{id}/resolve
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "resolution": "Refund to buyer",
  "adminNotes": "Buyer provided valid evidence"
}
```

### 10.28 Dismiss Dispute

```http
POST /api/admin/disputes/{id}/dismiss
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Insufficient evidence",
  "adminNotes": "Buyer failed to provide valid proof"
}
```

### 10.29 List Payments

```http
GET /api/admin/payments?page=1&pageSize=50&status=Success&search=ref-123
Authorization: Bearer {admin-token}
```

### 10.30 Get Payment

```http
GET /api/admin/payments/{id}
Authorization: Bearer {admin-token}
```

### 10.31 List Virtual Accounts

```http
GET /api/admin/virtual-accounts?activeOnly=true
Authorization: Bearer {admin-token}
```

### 10.32 Get Audit Logs

```http
GET /api/admin/audit-logs?page=1&pageSize=50&entityType=Dispute&action=Resolve
Authorization: Bearer {admin-token}
```

### 10.33 Get Configurations

```http
GET /api/admin/config
Authorization: Bearer {admin-token}
```

### 10.34 Get Configuration by Key

```http
GET /api/admin/config/{key}
Authorization: Bearer {admin-token}
```

### 10.35 Set Configuration

```http
PUT /api/admin/config/{key}
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "value": "120",
  "description": "Default escrow timeline in hours"
}
```

### 10.36 Freeze Wallet

```http
POST /api/admin/wallet/{userId}/freeze
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Compliance hold"
}
```

### 10.37 Unfreeze Wallet

```http
POST /api/admin/wallet/{userId}/unfreeze
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Compliance review completed"
}
```

### 10.38 Close Wallet

```http
POST /api/admin/wallet/{userId}/close
Authorization: Bearer {admin-token}
Content-Type: application/json

{
  "reason": "Account closed by user request"
}
```

### 10.39 Broadcast Notification

```http
POST /api/admin/notifications/broadcast
Authorization: Bearer {admin-token}  # Requires SuperAdmin
Content-Type: application/json

{
  "subject": "Scheduled Maintenance",
  "body": "PayGuard will be undergoing maintenance on July 15th from 2-4 AM WAT.",
  "channel": "in-app"
}
```

---

## 11. Health API

### 11.1 Basic Health Check

```http
GET /api/health
```

**Response 200:** `{ "status": "Healthy", "timestamp": "2026-07-11T12:00:00Z" }`

### 11.2 Readiness Check (with dependency verification)

```http
GET /api/health/ready
```

---

## 12. Webhook API

### 12.1 Paystack Webhook

```http
POST /api/payments/webhook
x-paystack-signature: hmac-sha256-signature
Content-Type: application/json

{
  "event": "charge.success",
  "data": {
    "reference": "paystack-ref-123",
    "amount": 5000000,
    "customer": {
      "email": "buyer@example.com",
      "customer_code": "CUS_abc123"
    },
    "metadata": {
      "transactionId": "guid",
      "userId": "guid"
    }
  }
}
```

**Response 200:**
```json
{
  "status": "success",
  "event": "charge.success",
  "reference": "paystack-ref-123",
  "processed": true,
  "message": "Payment processed successfully"
}
```

> **Note:** This endpoint is `[AllowAnonymous]` — authentication is via the HMAC-SHA256 signature in the `x-paystack-signature` header.

---

## 13. SignalR Hubs

### 13.1 Transaction Hub

**Path:** `/hubs/transaction`

**Events:**
| Event Name | Payload | Trigger |
|-----------|---------|---------|
| `TransactionUpdated` | `{ transactionId, eventType, data }` | Any transaction state change |

**Groups:**
- `transaction:{transactionId}` — Receive updates for a specific transaction
- `user:{userId}` — Receive updates for all user's transactions

### 13.2 Notification Hub

**Path:** `/hubs/notification`

**Events:**
| Event Name | Payload | Trigger |
|-----------|---------|---------|
| `NotificationReceived` | `{ id, type, title, body }` | New notification |

### 13.3 Admin Hub

**Path:** `/hubs/admin`

**Events:**
| Event Name | Payload | Trigger |
|-----------|---------|---------|
| `AdminAlert` | `{ type, message, severity }` | Admin-specific alerts |

---

## 14. Common Types

### 14.1 TransactionStatus Enum

| Value | Description |
|-------|-------------|
| `Created` | Transaction initialized, awaiting funding |
| `AwaitingFunding` | Payment initialized, awaiting Paystack confirmation |
| `Funded` | Payment confirmed, funds held in escrow |
| `InProgress` | Seller has started delivery |
| `Delivered` | Buyer confirmed delivery |
| `Released` | Funds released to seller |
| `Cancelled` | Transaction cancelled before funding |
| `Refunded` | Transaction refunded to buyer |
| `Disputed` | Dispute opened by buyer or seller |
| `Resolved` | Dispute resolved by admin |

### 14.2 DisputeStatus Enum

| Value | Description |
|-------|-------------|
| `Open` | Dispute opened, awaiting response |
| `UnderReview` | Escalated for admin review |
| `Resolved` | Resolved with outcome |
| `Dismissed` | Dismissed without action |

### 14.3 KYCStatus Enum

| Value | Description |
|-------|-------------|
| `NotSubmitted` | No documents submitted |
| `Pending` | Documents submitted, awaiting review |
| `Verified` | All documents approved |
| `Rejected` | Document(s) rejected |
| `Expired` | Document(s) expired |

### 14.4 PaymentLinkStatus Enum

| Value | Description |
|-------|-------------|
| `Active` | Link is valid and can be redeemed |
| `Used` | Link has been redeemed |
| `Expired` | Link has passed its expiry date |
| `Cancelled` | Link was cancelled by seller |

### 14.5 WalletStatus Enum

| Value | Description |
|-------|-------------|
| `Active` | Wallet is operational |
| `Frozen` | Wallet frozen by admin (no operations) |
| `Closed` | Wallet permanently closed |

### 14.6 UserRole Enum

| Value | Description |
|-------|-------------|
| `Buyer` | Standard buyer role |
| `Seller` | Standard seller role |
| `Admin` | Admin dashboard access |
| `SuperAdmin` | Full system access |
| `SupportAgent` | Customer support access |
| `FraudAnalyst` | Fraud investigation access |
| `Auditor` | Read-only audit access |

---

## 15. Error Handling

All API errors return a consistent JSON structure:

```json
{
  "error": "Human-readable error message",
  "statusCode": 400
}
```

### HTTP Status Codes

| Code | Meaning | When |
|------|---------|------|
| 200 | Success | Standard success response |
| 400 | Bad Request | Validation failure, business logic error |
| 401 | Unauthorized | Missing/invalid JWT token |
| 403 | Forbidden | Insufficient permissions |
| 404 | Not Found | Resource doesn't exist |
| 409 | Conflict | Idempotency violation (webhook) |
| 429 | Too Many Requests | Rate limit exceeded |
| 500 | Internal Error | Unexpected server error |

### Rate Limit Response

When rate limited, the API returns:

```json
{
  "error": "Rate limit exceeded. Try again in 45 seconds.",
  "statusCode": 429
}
```

Headers include:
- `Retry-After: 45`
- `X-RateLimit-Limit: 10`
- `X-RateLimit-Remaining: 0`
- `X-RateLimit-Reset: 1626000000`

---

---

## 16. Prembly Identity Verification API

> **Source:** `prembly.txt` — KYC identity verification integration

PayGuard integrates with **Prembly** (`prembly.com`) for identity verification (BVN, NIN, etc.).

### 16.1 Test Credentials

| Field | Value |
|-------|-------|
| Email | `hola@null.net` |
| Secret Key | `test_sk_a5cfa8871a284834984cd77d67644cad` |
| Public Key | `test_pk_b356bc3ce4bc42ca89c32c61dc391355` |

### 16.2 Authentication

```bash
curl -X GET https://api.prembly.com/v1/auth/verify \
  -H "x-api-key: test_sk_a5cfa8871a284834984cd77d67644cad" \
  -H "Content-Type: application/json"
```

### 16.3 BVN Verification Example

```bash
curl -X POST https://api.prembly.com/identitypass/verification/bvn \
  -H "x-api-key: test_sk_a5cfa8871a284834984cd77d67644cad" \
  -H "Content-Type: application/json" \
  -d '{
    "number": "12345678901"
  }'
```

**Response:**
```json
{
  "status": true,
  "detail": "Verification Successful",
  "data": {
    "first_name": "JOHN",
    "last_name": "DOE",
    "dob": "1990-01-01",
    "verification_reference": "REF_123456"
  }
}
```

### 16.4 Integration into KYC Module

- KYC document submission triggers Prembly verification
- Verification status updates `ApplicationUser.KYCStatus`
- Failed verification allows resubmission

---

> **Document Version:** 2.0  
> **Last Updated:** July 12, 2026  
> **Interactive Docs:** [Swagger UI](http://localhost:5000/swagger) (development only)  
> **See Also:** `ARCHITECTURE.md` | `RUNBOOK.md`
