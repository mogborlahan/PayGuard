# PayGuard — Quick Reference Troubleshooting Card

> **Top 10 most common issues** — Print or save for quick access.

---

## 1 Stale Server Process
**Symptom:** Registration/login returns old errors (e.g., "Email is invalid") after code changes.
**Fix:**
```bash
taskkill /f /im dotnet.exe
bash scripts/start-dev.sh
```

## 2 Database Column Missing
**Symptom:** `column "XyzColumn" does not exist` on startup.
**Fix:**
```bash
dotnet ef database update --project src/PayGuard.Web
```

## 3 Admin Login Fails
**Symptom:** "The Login field is required" or "Invalid credentials".
**Fix:** Use field name `login` (not `email`). Default: `admin@payguard.com` / `Admin@123`.

## 4 User Registration Fails
**Symptom:** "Invalid NIN format" or step gets stuck.
**Fix:** NIN must be exactly 11 digits. Test NINs: 91234567891–91234567895. If stale server (see #1).

## 5 Transaction Limit Blocked
**Symptom:** "Per-transaction limit exceeded" or "Monthly cumulative limit exceeded".
**Fix:** Seller needs KYB (business verification). Max without KYB: ₦2M/tx, ₦5M/day, ₦20M/month.

## 6 Payment Link Access Denied
**Symptom:** "This link is not provisioned for you".
**Fix:** Payment links are locked to a specific buyer. The buyer must log in with the correct account.

## 7 Docker Won't Start
**Symptom:** Containers fail or ports in use.
**Fix:**
```bash
docker compose up -d --force-recreate
docker compose logs postgres
```

## 8 Port Already in Use
**Symptom:** "Unable to bind to port 5001".
**Fix:**
```bash
netstat -ano | findstr :5001
taskkill /PID <PID> /F
bash scripts/start-dev.sh
```

## 9 KYC / Bank Account Rejected
**Symptom:** "Bank account name mismatch".
**Fix:** Bank account name must exactly match BVN/NIN verified name. Fuzzy match allows minor variations.

## 10 Stale Admin Dashboard
**Symptom:** Dashboard shows 500 error or sidebar counts wrong.
**Fix:** Check server logs. Run `dotnet ef database update`. Refresh page. Cache clears in 1 minute.

---

> **Full support playbook:** `Support/PAYGARD_SUPPORT_PLAYBOOK.md`
> **Last updated:** July 22, 2026
