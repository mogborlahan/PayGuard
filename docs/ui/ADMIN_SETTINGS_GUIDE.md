# Admin App Settings Guide

## Escrow State Transition Rules

### What are Escrow Rules?
Escrow Rules define the valid state transitions that an escrow transaction can follow through its lifecycle. The F# Escrow Engine (`PayGuard.EscrowEngine`) enforces these transitions at runtime — every "fund", "cancel", "release", etc. action is validated against the rule engine before being applied.

### Why is the Rules Section Empty?
The Escrow Rules section will show data only after:
1. The database table `escrow.rule_definitions` has been bootstrapped (done automatically on Admin API startup)
2. Default rules have been seeded (11 default transitions covering the full lifecycle)
3. An admin has loaded the Escrow Rules view in the admin app

If the section shows "No configurable rules defined", this means either:
- The database migration hasn't created the `escrow.rule_definitions` table yet
- The seed code in `Program.cs` failed to insert the default rules
- The API endpoint `/api/v1/RulesAdmin` returned an empty list

### Default Rules Seeded
The system seeds 11 default rules covering:
- `Created → AwaitingFunding (fund)` — Buyer funds the escrow
- `Funded → InProgress (start_delivery)` — Seller marks item as shipped
- `InProgress → Delivered (confirm_delivery)` — Buyer confirms receipt
- `Delivered → Released (release)` — Funds released to seller
- `Created → Cancelled (cancel)` — Buyer cancels before funding
- `Funded → Refunded (refund)` — Buyer refund request
- `InProgress → Refunded (refund)` — Refund during delivery
- `Funded → Disputed (dispute)` — Buyer opens dispute
- `InProgress → Disputed (dispute)` — Dispute during delivery
- `Delivered → Released (resolve_seller)` — Dispute resolved for seller
- `Delivered → Refunded (resolve_buyer)` — Dispute resolved for buyer

### How to Check
Run the Admin API and watch the startup logs:
```
Default escrow rule definitions seeded (11 rules)
```

If the bootstrap fails, check PostgreSQL connection and ensure the `escrow` schema exists.

---

## Should Adapters and Break-Glass Be Inside Configurations?

### Answer: No, they should remain as separate sections.

**Reasoning:**

1. **Different Access Patterns** — Configurations use a Maker-Checker (two-person approval) governance model for Tier 2/3 changes. Adapters and Break-Glass need immediate activation without waiting for a second approver. An emergency adapter failover or break-glass activation must be instantaneous.

2. **Different Risk Profiles** — Configurations change system parameters (fee rates, timeouts, thresholds). Adapters change which external service provider handles live transactions. Break-Glass bypasses security controls. Combining them creates confusion about which governance model applies.

3. **Different UI Complexity** — The Configurations view already has category filtering, tier badges, version history, rollback, and approval workflows. Adding adapter routing tables, health checks, and break-glass session management would overload the UI.

4. **Operational Clarity** — Adapters and Break-Glass are operational emergency tools. Configurations are system tuning parameters. Keeping them separate (under SETTINGS) follows the principle of separating safety mechanisms from normal operational controls.

### Current Structure (Recommended)
```
SETTINGS
├── Teams              → Admin user management
├── Mock Mode          → Development/testing mode
├── Lockdown           → Security freeze controls
├── Audit Logs         → Activity tracking
├── Configurations     → System parameters (governance)
├── Adapters           → External service providers
├── Break-Glass        → Emergency override mechanism
└── Error Events       → System error monitoring
```
