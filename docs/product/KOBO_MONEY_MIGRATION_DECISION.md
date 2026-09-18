# Money Column Migration to Integer Kobo — Decision Document

**Status:** ⏳ **Business decision pending** (documented per `docs/api/PAYGARD_SPECIFICATIONS.md` §line 164)
**Date:** August 2, 2026
**Author:** Buffy (AI engineering lead), for PayGuard product/business sign-off

---

## 1. The Question

PayGuard stores money amounts as **decimal NGN** in legacy columns (`Amount`, `EscrowAmount`, `BuyerFee`, etc.), while **all new code** is being written against **integer kobo** (`MIN_TRANSACTION_AMOUNT_KOBO`, `MAX_TRANSACTION_AMOUNT_KOBO` config keys, `*_KOBO` seed values).

**Decision needed:** Do we migrate the money columns from decimal NGN to integer kobo (100 kobo = 1 NGN) repo-wide?

---

## 2. Why This Matters (the two competing designs)

| Aspect | **Decimal NGN (current)** | **Integer kobo (target)** |
|---|---|---|
| Storage | `numeric(19,2)` / `decimal` | `bigint` (kobo units) |
| Precision | Exact at 2dp, but rounding ambiguity (banker's vs half-away, mid-points, fee maths) | Exact integer arithmetic — no floating-point or mid-point issues |
| Fee maths (1%) | `escrowAmount * 0.01m` — floating rounding risk at scale | `amountKobo * 100 / 10000` style integer math — deterministic |
| Postgres | `numeric` is fine | `bigint` is faster, smaller, index-friendly |
| Migration cost | — | High: schema change, all read/write sites, DTOs, reports, exports, API shape |
| Regulator/fintech convention | NGN display standard | Industry standard for money movement (Stripe, Paystack use integer minor units) |

---

## 3. Options

### Option A — Full migration to integer kobo (recommended long-term)
- **Pros:** Correct-by-construction money maths, eliminates a whole class of rounding bugs in fee/settlement/payout paths, aligns with the `*_KOBO` config keys already seeded, matches industry best practice, faster queries.
- **Cons:** Large, breaking change. Touches every `decimal` money field, DTOs, payment-link previews, reports, admin export, Postman collections, and the mobile/web rendering paths. Needs a coordinated data migration (`amount * 100`) with a lock-step deploy (read-path dual support during cutover).
- **Risk:** High if rushed; low once the migration harness is proven.

### Option B — Keep decimal, adopt a "money = decimal with explicit rounding policy" rule
- **Pros:** Zero migration. Spec already notes "existing decimal fields keep explicit rounding policy".
- **Cons:** Perpetuates mid-point/fee-math ambiguity; every new calculation must remember the policy; regulators may require integer-minor-unit accounting; the kobo config keys remain decorative.

### Option C — Hybrid (new tables/features use kobo; legacy stays decimal behind an adapter)
- **Pros:** No mass migration; new money paths are kobo-native.
- **Cons:** Two money types in one codebase — exactly the class of bug this migration exists to prevent. Adapter layer adds complexity. **Not recommended.**

---

## 4. Financial Correctness Argument (the decisive one)

Money arithmetic must be deterministic and auditable. With `0.01m` fee factors:

- `NGN 12,345.67 × 0.01` produces a value with more than 2 decimal places that must then be rounded — *how* (up/down/half-even) is policy, not arithmetic.
- Integer kobo removes the ambiguity: `12_345_670 kobo` (i.e., 12,345.67) fee = `123_456` or `123_457` kobo by an explicit, testable integer rule.

The **payment-link, funding, and payout paths already have concurrency-sensitive money movement** (see the xmin concurrency work). Moving these to integer kobo eliminates rounding as a variable in dispute reconciliation.

---

## 5. Recommendation

**Adopt Option A (full integer-kobo migration)** as a **P1 engineering workstream** with:

1. A single `money-kobo` migration plan doc + migration SQL (`ALTER ... USING amount * 100` with backfill + validation queries).
2. Dual-read cutover: deploy read-path support for both units behind a config flag, flip, then drop legacy columns.
3. Regression gate: existing `PayGuard.Payments.Tests` fee/rounding tests must pass byte-for-byte after migration (update expected values to kobo).
4. API compat: keep API responses in NGN decimal for external consumers; convert at the boundary only.

**Acceptance criteria:** all money stored as `bigint` kobo; zero `decimal` money columns in escrow/payments; fee previews deterministic; settlement reports reconcile to the kobo.

---

## 6. What I Need From You (the decision)

- [ ] **Approve Option A** (full kobo migration) → I'll write the migration plan + SQL + regression gate.
- [ ] **Approve Option B** (stay decimal + rounding policy) → I'll codify the rounding policy and mark the kobo keys as legacy.
- [ ] **Defer** (keep pending) → this doc stays in `docs/` and the item stays flagged in `PAYGARD_SPECIFICATIONS.md`.

*Tracked in `docs/history/SESSION_LOG.md`.*
