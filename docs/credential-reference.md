# PayGuard — Test Credentials Reference

**Uniform password for all mock/test accounts: `PayGuard2024!`**  
12 characters, compliant with Identity password policy (uppercase, lowercase, digit, special character)

---

## Primary Test Users (from seed data)

| Role | Email | Password | NIN | BVN | Phone | Use Case |
|------|-------|----------|-----|-----|-------|----------|
| Admin | admin@payguard.com | PayGuard2024! | — | — | — | Admin dashboard, KYC approval, disputes |
| Buyer | buyer@payguard.com | PayGuard2024! | — | — | — | Create escrows as buyer |
| Seller | seller@payguard.com | PayGuard2024! | — | — | — | Create escrows as seller |
| Support | support@payguard.com | PayGuard2024! | — | — | — | Manage disputes |
| Disputant | disputant@payguard.com | PayGuard2024! | — | — | — | Has open disputes |
| KYC User | kycuser@payguard.com | PayGuard2024! | — | — | — | Pending KYC |

---

## Mock E2E Users (from seed-data-mock-comprehensive.sql)

| Role | Email | Password | NIN | BVN | Phone | Bank Account |
|------|-------|----------|-----|-----|-------|--------------|
| Demo Buyer | alice@test.com | PayGuard2024! | 91234567891 | 22123456781 | 09012345671 | GTBank 0123456789 |
| Demo Seller | bob@test.com | PayGuard2024! | 91234567892 | 22123456782 | 09012345672 | Access Bank 1122334455 |
| Demo Buyer/Seller | charlie@test.com | PayGuard2024! | 91234567893 | 22123456783 | 09012345673 | First Bank 9988776655 |
| Demo Seller | diana@test.com | PayGuard2024! | 91234567894 | 22123456784 | 09012345674 | UBA 1234098765 |
| Demo Buyer | eve@test.com | PayGuard2024! | 91234567895 | 22123456785 | 09012345675 | Zenith 5555444433 |

---

## Mock Riders (for dispatch/delivery testing)

| Name | Phone | Vehicle |
|------|-------|---------|
| Chidi Okonkwo | 08031234567 | Motorcycle |
| Fatima Bello | 08041234568 | Bicycle |
| Emeka Nwosu | 08051234569 | Motorcycle |
| Aisha Mohammed | 08061234560 | Car |
| Tunde Balogun | 08071234561 | Motorcycle |

---

## Mock Flow Users (auto-created by MockFlowController)

| Role | Email | Password |
|------|-------|----------|
| Mock Seller | mock.seller@payguard.test | PayGuard2024! |
| Mock Buyer | mock.buyer@payguard.test | PayGuard2024! |

---

## Delivery Test Codes (Mock Mode)

| Code | Use |
|------|-----|
| 111111 | Legacy delivery PIN (when UseFixedTestCodes=true) |
| 111111 | IVR seller PIN (first 6 digits) |
| 111111 | IVR buyer PIN (last 6 digits) |

---

## OTP Bypass (Development Only)

| Code | Use |
|------|-----|
| 1111 | Universal OTP bypass (only when Otp__AllowMockValidation=true) |

---

## How to Start Testing

```bash
# 1. Start infrastructure
docker compose up -d

# 2. Start the API
cd src/PayGuard.Web && dotnet run

# 3. Run seed script (creates mock users with full KYC)
psql -U payguard -d payguard -f scripts/seed-data-mock-comprehensive.sql

# 4. Run E2E smoke test
k6 run scripts/e2e-smoke-test.js

# 5. Or test the payment-link flow
node scripts/e2e-payment-link-flow-test.js
```

---

## Full Credentials (verified working right now)

| App | URL | Login | Password | Role |
|-----|-----|-------|----------|------|
| Admin portal | http://localhost:5002/ad | admin@payguard.com | PayGuard2024! | SuperAdmin (senior tier) |
| Web test app (buyer) | http://localhost:5001/ | chamanaka.eze@test.com | PayGuard2024! | Buyer — has the open dispute |
| Web test app (seller) | http://localhost:5001/ | adebayo.okafor@test.com | PayGuard2024! | Seller |
| Mailpit (OTP emails: registration, forgot password) | http://localhost:8025/ | — | — | — |

### Profile-to-Credential Mapping (by last digit of NIN/BVN)

| Profile | Name | NIN (last digit) | BVN (last digit) | Email | Phone |
|---------|------|-------------------|-------------------|-------|-------|
| 0 / 5 | Adebayo Okafor | 12345678910 → 0 | 22345678910 → 0 | adebayo.okafor@test.com | 08011111111 |
| 1 / 6 | Chiamaka Eze | 12345678921 → 1 | 22345678921 → 1 | chamaaka.eze@test.com | 08022222222 |
| 2 / 7 | Emeka Okonkwo | 12345678932 → 2 | 22345678932 → 2 | emeka.okonkwo@test.com | 08033333333 |
| 3 / 8 | Funmilayo Balogun | 12345678943 → 3 | 22345678943 → 3 | funmilayo.balogun@test.com | 08044444444 |
| 4 / 9 | Ibrahim Musa | 12345678954 → 4 | 22345678954 → 4 | ibrahim.musa@test.com | 08055555555 |

**NIN: 12345678910 → Adebayo Okafor (profile 0, ends 0) - PayGuard2024!**  
**NIN: 12345678921 → Chiamaka Eze (profile 1, ends 1)**  
**NIN: 12345678932 → Emeka Okonkwo (profile 2, ends 2)**  
**NIN: 12345678943 → Funmilayo Balogun (profile 3, ends 3)**  
**NIN: 12345678954 → Ibrahim Musa (profile 4, ends 4)**

**BVN: 22345678910 → Adebayo Okafor (ends 0)**  
**BVN: 22345678921 → Chiamaka Eze (ends 1)**  
**BVN: 22345678932 → Emeka Okonkwo (ends 2)**  
**BVN: 22345678943 → Funmilayo Balogun (ends 3)**  
**BVN: 22345678954 → Ibrahim Musa (ends 4)**