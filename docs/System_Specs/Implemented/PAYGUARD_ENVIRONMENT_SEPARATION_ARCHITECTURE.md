# PayGuard — Hardened Environment Separation Architecture

> **IMPLEMENTATION STATUS (2026-09-04):** Implemented. Separate dev/staging/prod
> compose files, the admin environment banner ("PRODUCTION — LIVE FUNDS" etc.),
> break-glass access (`BreakGlassService` + auto-expiry + admin UI), staging
> anonymization (`scripts/anonymize-for-staging.sql`), the in-app
> `ProductionCredentialValidator` startup assertion (both hosts refuse to boot in
> Production with test/sandbox keys), `validate-production-config.py` +
> `validate-production-readiness.sh`, and the CI production deploy gate (protected
> environment + credential validation). Remaining items are operational/process:
> network-segment tests, the named-human deploy approval wiring, and the quarterly
> break-glass review.

Addendum to `PAYGUARD_UNIFIED_HARDENING_SPEC_v4.md`. This matters more than usual for PayGuard for two specific reasons: real BaaS and identity-vendor credentials are involved (a leak or mix-up has direct financial/compliance consequences, not just a bug), and much of the implementation is being done by an AI coding agent — which needs the same discipline about "which environment am I touching" that a careless human would, possibly more.

## 1. Principle

**No environment below Production should be able to touch a real bank account, a real NIN/BVN record, or a real phone number — ever, by design, not by discipline.** Every safeguard below exists to make a mistake here structurally impossible rather than merely against policy.

## 2. Environments

| Environment | Purpose | Real external calls? |
|---|---|---|
| **Local/Dev** | Individual development | Never — mocked/stubbed adapters only for BaaS, identity vendor, IVR |
| **Staging** | Integration testing, agent-driven QA | Sandbox/test credentials only, for every external dependency |
| **Production** | Real users, real money | Live credentials |

There is no "shared" environment that blurs these — each has its own database, its own Redis, its own secrets store, its own deployment.

## 3. Credential Isolation

- **Every external dependency has entirely separate credentials per environment**: BaaS (Paystack/Anchor/VFD/etc.) test vs. live API keys, identity vendor (Prembly) sandbox vs. production keys, IVR/telephony sandbox numbers vs. the real toll-free line, notification providers (SMS/push) sandboxed so staging activity never reaches a real phone number.
- **Startup assertion, not just configuration discipline:** the application should refuse to start in Production if any configured credential is detectably a test/sandbox key. Many providers prefix keys distinctly (e.g. `sk_test_` vs `sk_live_` patterns are common in this space) — build a startup check against known prefixes/patterns for every integrated provider, and fail loudly rather than silently running live traffic through a sandbox key or vice versa.
- Secrets are injected per-environment via the secrets manager (per unified spec §11) — never baked into a container image, never committed, never shared as a "default" value across environments even temporarily.

## 4. Data Isolation

- **No real production data flows into Staging or Dev in identifiable form, ever** — this applies with zero exceptions to NIN, BVN, biometric images, phone numbers, bank account numbers, and payment-link tokens. If staging needs realistic data volume, generate synthetic data or irreversibly anonymize (not just mask a few digits) before it leaves Production.
- Backups of Production data are encrypted and access-restricted independently of Staging/Dev backups — a compromised staging credential should not be a path to a production data dump.

## 5. Network & Access Isolation

- Staging/Dev infrastructure has no network path to Production databases, queues, or secrets store, and vice versa — enforced at the network layer (security groups/VPC boundaries), not just application configuration.
- **No standing direct production database access for any human or automated process.** Where direct access is genuinely needed (an incident, a one-off data fix), use time-boxed, logged, break-glass access — request, approval, automatic expiry — rather than an always-on credential sitting in someone's laptop config. This access itself is a sensitive action for the audit trail addendum.
- Visual/technical unmistakability: the admin UI shows an unambiguous environment banner (color and text — "PRODUCTION — LIVE FUNDS" vs. "STAGING — TEST DATA ONLY") so nobody, human or agent reviewing a screenshot, mistakes one for the other.

## 6. CI/CD & Deployment Discipline

- Environment promotion is linear and gated: Dev → Staging → Production, no skipping, no direct-to-production deploys outside a defined hotfix process that still requires the same approval gate.
- **A deploy to Production requires an explicit, named human approval** — this is the deployment-pipeline equivalent of maker-checker, and it's non-negotiable given real money and real identity data are on the other side of that button. An AI agent should never hold the credential to trigger a production deploy unassisted.
- The same migration set, in the same order, is what runs against every environment — no manual, out-of-band schema changes anywhere (this is also flagged in the unified spec as an existing anti-pattern to clean up; environment separation is the other reason to fix it, not just migration hygiene).
- CI itself is configured to reject a build from a non-main/non-release branch attempting to target the Production deploy pipeline.

## 7. Configuration Scoping

- The SuperAdmin Configuration System (unified spec §13) is entirely environment-scoped — a config change (including Tier 2/3 changes, kill switches, BaaS routing mode) made in Staging has zero effect on Production and is stored in a completely separate configuration database, not just a different row with an environment flag that could be queried across environments by mistake.
- Kill-switch state, provider routing mode, and maker-checker thresholds are independently set per environment — Staging should be free to run in whatever configuration is useful for testing without any risk of that leaking into how Production behaves.

## 8. Guardrails Specific to AI-Agent-Driven Development

Given an agent is doing much of the implementation work here:
- Connection strings/credentials for different environments should be **visually and structurally distinguishable** in any config file or `.env` template the agent works with (e.g., obviously labeled, not just differing in one character) — reduce the chance of a copy-paste or context-confusion error propagating a Staging value into a Production file or vice versa.
- Any script the agent writes that could run against a database (seed scripts, migration scripts, one-off data fixes) should require an explicit environment-name argument with no default value — force an explicit choice rather than letting an unspecified parameter silently fall through to whatever the ambient environment happens to be.
- The agent's own task instructions (see the "full implementation prompt" addendum) should never include live production credentials — the agent works against Staging exclusively; Production changes go through the human-gated deployment pipeline described in §6, not agent-initiated runtime access.

## 9. Testing

- CI includes an explicit test asserting the application refuses to boot in Production if any known test-credential pattern is detected among its configured secrets.
- A test confirming Staging's database connection string cannot resolve to any host within the Production network segment (infra-level test, not just application-level).
- A deployment-pipeline test confirming a build lacking the required named approval cannot reach the Production deploy step.
- Periodic (e.g. quarterly) manual review confirming no standing break-glass credentials have been left active past their intended expiry.

## 10. Priority

1. **P0** — Credential isolation and the Production startup assertion (§3) — this is the single check that prevents the most catastrophic possible mistake (live traffic on sandbox keys, or worse, sandbox behavior silently affecting real money).
2. **P0** — Production deploy approval gate (§6).
3. **P1** — Data isolation/anonymization pipeline (§4), network isolation (§5), config scoping (§7).
4. **P2** — Environment-banner UI, break-glass access tooling, full test suite (§9).
