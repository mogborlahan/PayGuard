# PayGuard Documentation

Everything documentation-related lives under `docs/`, grouped into topic folders. Nothing should sit loose here — new documents go into the folder that matches what they are (or a new folder, when a genuinely new topic appears).

| Folder | What belongs here | Key documents |
|---|---|---|
| `adr/` | Architecture Decision Records | `000-architecture-decision-records.md`, `ADR-006`, `ADR-007` |
| `architecture/` | System-level architecture & project documentation | `SYSTEM_AS_BUILT.md`, `PROJECT_DOCUMENTATION.md` |
| `api/` | API reference, specs, and tooling | `PAYGARD_COMPLETE_REFERENCE.md`, `PAYGARD_SPECIFICATIONS.md`, `swagger-spec.json`, `PayGuard.postman_collection.json` |
| `security/` | Security audits, hardening runbooks, incident & production operations | `SECURITY_AUDIT.md`, `SECURITY_13_LAYER_AUDIT.md`, `PENETRATION_TEST_FRAMEWORK.md`, `INCIDENT_RESPONSE_PLAN.md`, `PRODUCTION_OPERATIONS.md` |
| `escrow-hardening/` | Escrow identity/authorization/delegation spec & living roadmap | `EscrowID_Hardening.md`, `ESCROWID_HARDENING_ROADMAP.md` |
| `ui/` | UI audits, implementation trackers, and admin settings guide (web/mobile/admin) | `WEB_UI_AUDIT.md`, `MOBILE_UI_AUDIT.md`, `MOBILE_UI_IMPLEMENTATION.md` (generated — see `scripts/generate-mobile-ui-doc.sh`), `ADMIN_UI_AUDIT.md`, `ADMIN_UI_IMPLEMENTATION.md`, `UI_AUDIT_SPRINT_PLAN.md`, `DELIVERY_DISPATCH_UI_AUDIT.md` (design-system + delivery/dispatch spec conformance, 2026-09-26), `DELIVERY_DISPATCH_SPRINT_PLAN.md` (its task/subtask plan), `DELIVERY_DISPATCH_PROGRESS.md` (live implementation tracker), `ADMIN_SETTINGS_GUIDE.md` |
| `operations/` | Setup/ops runbooks, master reference, project health & remediation, error-event triage | `PAYGARD_SETUP_AND_OPS.md`, `PAYGUARD_MASTER_REFERENCE.md`, `PROJECT_HEALTH_AUDIT.md`, `PROJECT_REMEDIATION_PLAN.md`, `ERROR_EVENTS_TRIAGE.md` |
| `product/` | Product definition, features, flows, user consent, vendor decisions | `PRODUCT.md`, `features.txt`, `Screen_Flow.yaml`, `ESCROW_MOBILE_DASHBOARD_DESIGN_REVIEW_RESPONSE.md`, `consent`, `KOBO_MONEY_MIGRATION_DECISION.md`, `config-guide.txt` |
| `history/` | Session logs, chat logs, point-in-time audits & archived material | `SESSION_LOG.md`, `CHATLOG.md`, `Suggested Followups.md`, `missing.md`, `audit-outstanding-items.md`, `PAYGARD_ARCHIVED_MAUI.md` |
| `Support/` | Support playbook & quick reference | `PAYGUARD_SUPPORT_PLAYBOOK.md`, `PAYGUARD_QUICK_REFERENCE.md` |
| `System_Specs/` | Implemented subsystem specs (escrow orchestration, trust score, sessions, …) | see `System_Specs/Implemented/` |
| `Dispute/` | Dispute-resolution system docs | see folder |
| `BRD/`, `design system/`, `Prembly/`, `Anchor/`, `Service Documents/` | Business requirements, brand/design assets, vendor KYC material, partner questions, agreements | see folders |
| `reports/` | Generated coverage reports (git-ignored output) | — |
| `sql/` | One-off SQL used by migrations/ops | `migration-username-deviceid.sql` |

## Conventions

- **No loose files in `docs/` root.** When adding a document, place it in the matching topic folder and add a row here if you create a new folder.
- **Cross-links** between documents must use relative paths from the file's own location (e.g. `../operations/PROJECT_HEALTH_AUDIT.md`).
- Referenced by other parts of the repo: `README.md` (setup/API links), `.github/workflows/ci.yml` (QA checklist echo), `scripts/revoke-all-sessions.sh`, `scripts/validate-production-readiness.sh`, `scripts/generate-mobile-ui-doc.sh`, and XML doc comments in `src/PayGuard.Admin/**` (error triage).
