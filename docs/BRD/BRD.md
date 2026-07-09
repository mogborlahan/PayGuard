Below is a **clear design decision** followed by a **complete, unified, production-ready BRD**.

---

# Design Decision (Explicit)

Use **pure black (`#000000`) as the base background** and pair it with **electric indigo (`#6366F1`) as the primary complementary color**.

This combination:

* Feels **premium and modern**
* Maintains **strong contrast and readability**
* Preserves **fintech trust** when combined with neutral whites and controlled accents

Supporting colors:

* Success: `#10B981` (emerald)
* Warning: `#F59E0B` (amber)
* Danger: `#EF4444` (red)
* Text primary: `#FFFFFF`
* Text secondary: `#C7D2FE`
* Borders: `#1F2937`

---

# BUSINESS REQUIREMENTS DOCUMENT

## Multi-Vendor Escrow Platform (Self-Hosted, Bank-Backed)

---

## 1. System Overview

A self-hosted escrow platform enabling secure transactions between buyers and sellers.

Funds are held by:

* A licensed partner bank (primary custody)
* Payment gateways (Paystack, Flutterwave, Monnify)

The system controls:

* Transaction state
* Escrow logic
* Dispute resolution
* Audit and ledger tracking

---

## 2. Core Actors

* Buyer: Funds escrow
* Seller: Creates payment links and receives funds
* Admin: Manages disputes and system oversight
* Bank: Holds escrow funds
* Payment Gateways: Process payments

---

## 3. Identity and Access Control

### 3.1 User Model

Single account system with dual roles.

```csharp
public class ApplicationUser : IdentityUser<Guid>
{
    public bool IsBuyer { get; set; }
    public bool IsSeller { get; set; }
    public bool IsVerified { get; set; }
}
```

### 3.2 Requirements

* Email verification required
* Password reset flow
* Optional 2FA (mandatory for high-value sellers)
* Session management with secure cookies

---

## 4. Payment Link System

### 4.1 Flow

1. Seller creates link with item details
2. System generates GUID + signed token
3. Buyer accesses `/pay/{guid}?token=...`
4. Buyer logs in or registers
5. Buyer selects payment method
6. Payment processed → escrow funded

---

### 4.2 Security

* HMAC-signed URLs
* Expiry enforcement
* One-time use after payment
* Redis rate limiting

---

### 4.3 Data Model

```sql
CREATE TABLE PaymentLinks (
    Id UUID PRIMARY KEY,
    SellerUserId UUID NOT NULL,
    Description TEXT NOT NULL,
    Quantity INT NOT NULL,
    UnitPrice DECIMAL(18,2) NOT NULL,
    TotalPrice DECIMAL(18,2) NOT NULL,
    Status VARCHAR(20) NOT NULL,
    CreatedAt TIMESTAMP NOT NULL,
    ExpiresAt TIMESTAMP NOT NULL,
    BuyerUserId UUID NULL
);
```

---

## 5. Payment Processing

### 5.1 Methods

* Bank escrow account (primary)
* Virtual accounts (preferred)
* Paystack
* Flutterwave
* Monnify

---

### 5.2 Flow (Virtual Account)

1. Escrow created
2. Virtual account assigned
3. Buyer transfers funds
4. Webhook confirms
5. Escrow marked Funded

---

### 5.3 Flow (Gateway)

1. Buyer selects gateway
2. Redirect to payment page
3. Webhook confirms
4. Escrow marked Funded

---

### 5.4 Webhook Requirements

* Signature validation
* Idempotency (Redis)
* Raw payload storage
* Retry-safe processing

---

## 6. Escrow State Machine (F#)

```fsharp
type EscrowState =
    | Created
    | AwaitingPayment
    | Funded
    | Shipped
    | Delivered
    | Completed
    | Disputed
    | Refunded
    | Cancelled
```

---

### Transitions

```fsharp
let transition state action =
    match state, action with
    | Created, StartPayment -> AwaitingPayment
    | AwaitingPayment, ConfirmPayment -> Funded
    | Funded, Ship -> Shipped
    | Shipped, ConfirmDelivery -> Completed
    | _, RaiseDispute -> Disputed
    | Disputed, ResolveBuyer -> Refunded
    | Disputed, ResolveSeller -> Completed
    | _ -> failwith "Invalid transition"
```

---

## 7. Financial Ledger

```sql
CREATE TABLE EscrowTransactions (
    Id UUID PRIMARY KEY,
    EscrowId UUID NOT NULL,
    Type VARCHAR(50) NOT NULL,
    Amount DECIMAL(18,2) NOT NULL,
    Reference VARCHAR(100),
    CreatedAt TIMESTAMP NOT NULL
);
```

Rule:
All financial movements must be recorded.

---

## 8. Fee Model

* Total fee: 2%
* Buyer: 1%
* Seller: 1%
* Charged only on successful completion

---

## 9. Dispute System

```sql
CREATE TABLE Disputes (
    Id UUID PRIMARY KEY,
    EscrowId UUID,
    RaisedBy UUID,
    Reason TEXT,
    Status VARCHAR(20),
    CreatedAt TIMESTAMP
);
```

```sql
CREATE TABLE DisputeMessages (
    Id UUID PRIMARY KEY,
    DisputeId UUID,
    SenderId UUID,
    Message TEXT,
    CreatedAt TIMESTAMP
);
```

---

## 10. File Storage

* Path: `/var/data/escrow/proofs/`
* Organized per escrow
* Daily backup required

---

## 11. Security

* TLS (HTTPS)
* Signed URLs
* Rate limiting
* Role-based access
* File access control

---

## 12. Rate Limiting

```csharp
options.AddFixedWindowLimiter("pay-link", opt =>
{
    opt.PermitLimit = 20;
    opt.Window = TimeSpan.FromMinutes(1);
});
```

---

## 13. Observability

* Serilog logging
* Correlation IDs
* Error tracking

---

## 14. Backup Strategy

* Daily database dump
* File backup
* Offsite copy required

---

## 15. Infrastructure

* ASP.NET Core (Blazor Server)
* PostgreSQL
* Redis
* Hangfire
* Nginx

---

## 16. Admin Access Control

* Not publicly exposed
* Restricted by IP/VPN
* Role-based authorization
* Optional separate port

---

## 17. Admin Dashboard

### Sidebar Sections

* Dashboard
* Users
* Escrows
* Transactions
* Disputes
* Payment Links
* Logs
* Settings

---

### Dashboard Metrics

* Total users
* Active users
* Total escrow volume
* Completed transactions
* Active disputes
* Revenue

---

## 18. User Dashboard

### Sections

* Overview
* My Escrows
* Payment Links
* Transactions

---

## 19. UI Layout

* Top navigation (user)
* Sidebar (admin)
* Card-based dashboard
* Responsive design

---

## 20. Design System

### 20.1 Base Colors

* Background: `#000000`
* Primary: `#6366F1`
* Success: `#10B981`
* Warning: `#F59E0B`
* Danger: `#EF4444`
* Text: `#FFFFFF`
* Secondary text: `#C7D2FE`

---

### 20.2 Typography

* Font: Ubuntu
* H1: 28px
* Body: 16px

---

### 20.3 Spacing

* 4px scale system
* Consistent padding and margins

---

## 21. Glass3D Design System

### Usage

Apply only to:

* Cards
* Panels
* Modals
* Navigation containers

Do not apply to:

* Tables
* Full pages

---

### CSS Standard

```css
.glass3d {
  backdrop-filter: blur(11px) brightness(0.5) saturate(4);
  background: rgba(255,255,255,0.03);
  box-shadow: 0 8px 14px rgba(0,0,0,0.4);
}
```

---

### Performance Rules

* Max 8 glass elements per view
* Disable blur on mobile

---

## 22. UX Requirements

* Clear feedback messages
* Loading indicators
* Confirmation dialogs
* Status timelines

---

## 23. Navigation Rules

* Users see only user features
* Admin UI isolated and hidden

---

## 24. MVP Scope

1. Identity system
2. Payment link creation
3. Escrow lifecycle
4. One payment integration
5. Webhook handling
6. Dashboard views

---

## 25. Scalability Considerations

* Modular architecture
* API-first ready
* Admin panel separable
* Future mobile support


