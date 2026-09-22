# PayGuard — Incident Response Plan

**Version:** 1.0
**Effective Date:** August 24, 2026
**Review Cycle:** Quarterly
**Owner:** Security Team

---

## 1. Purpose

This document defines PayGuard's procedures for detecting, containing, eradicating, and recovering from security incidents. It covers data breaches, unauthorized access, fraud, system compromise, and service disruptions affecting the escrow platform.

---

## 2. Incident Classification

### Severity Levels

| Level | Name | Response Time | Examples |
|---|---|---|---|
| **SEV-1** | Critical | Immediate (≤15 min) | Active data breach, fund theft, ransomware, full system compromise |
| **SEV-2** | High | ≤1 hour | Unauthorized admin access, SQL injection exploit, JWT secret compromise |
| **SEV-3** | Medium | ≤4 hours | Suspected phishing, failed brute-force campaigns, anomalous fraud patterns |
| **SEV-4** | Low | ≤24 hours | Single account compromise, minor config misconfiguration, vulnerability report |

### Incident Categories

| Category | Description | Primary Owner |
|---|---|---|
| **Data Breach** | Unauthorized access to PII, KYC documents, financial data | Security Lead |
| **Financial Fraud** | Unauthorized escrow manipulation, fund theft, money laundering | Fraud Team |
| **Account Compromise** | Unauthorized access to user/admin accounts | Security Lead |
| **System Compromise** | Server breach, malware, backdoor, container escape | DevOps Lead |
| **Service Disruption** | DDoS, infrastructure failure, database corruption | DevOps Lead |
| **Insider Threat** | Malicious or negligent employee/contractor | Security Lead + HR |

---

## 3. Response Team

### Core Team (Always Contacted)

| Role | Responsibility | Availability |
|---|---|---|
| **Incident Commander (IC)** | Overall coordination, decisions, external comms | 24/7 on-call |
| **Security Lead** | Technical investigation, forensics, vulnerability assessment | 24/7 on-call |
| **DevOps Lead** | Infrastructure isolation, recovery, service restoration | 24/7 on-call |
| **Engineering Lead** | Code fixes, patches, deployment | Business hours + on-call |

### Extended Team (As Needed)

| Role | When Contacted |
|---|---|
| **Legal Counsel** | Data breach, regulatory notification, law enforcement |
| **PR/Comms** | Public-facing incidents, media inquiries |
| **Customer Support** | User-facing incidents, account lockouts |
| **CEO/CTO** | SEV-1 incidents, board notification |

---

## 4. Response Procedures

### Phase 1: Detection & Triage (0-15 minutes)

1. **Alert received** — via monitoring, user report, or security tool
2. **Initial assessment:**
   - What is the affected system/component?
   - Is data at risk? Which data?
   - Is the incident ongoing or historical?
   - What is the blast radius?
3. **Classify severity** (SEV-1 through SEV-4)
4. **Notify appropriate team** per severity matrix
5. **Create incident ticket** with unique ID (INC-YYYY-NNNN)

### Phase 2: Containment (15 min - 2 hours)

**Immediate containment (first 15 min):**
- **SEV-1:** Isolate affected systems immediately
  - Kill switch: `POST /api/v1/admin/lockdown/global` (halts registration, transactions and withdrawals at once; `POST /api/v1/admin/lockdown/toggle` for a single aspect)
  - Revoke all admin sessions: `bash scripts/revoke-all-sessions.sh`, or per-account via `POST /api/v1/admin/users/{id}/revoke-tokens`
  - Block suspicious IPs at load balancer
  - Rotate JWT secret: `bash scripts/rotate-credentials.sh`
- **SEV-2:** Revoke compromised credentials, block attacking IP
- **SEV-3:** Enable enhanced monitoring, review access logs
- **SEV-4:** Document and schedule fix

**Short-term containment:**
- Preserve evidence (logs, snapshots, database dumps)
- Establish clean communication channel (not the compromised system)
- Begin forensic timeline documentation

### Phase 3: Eradication (2-24 hours)

1. **Root cause analysis:**
   - How did the attacker gain access?
   - What vulnerabilities were exploited?
   - What data was accessed/exfiltrated?
   - Are there backdoors or persistence mechanisms?
2. **Remove threat:**
   - Patch vulnerable code
   - Remove unauthorized access
   - Clean compromised systems
   - Reset all potentially compromised credentials
3. **Verify eradication:**
   - Scan for IOCs (Indicators of Compromise)
   - Review all recent changes
   - Verify no persistence mechanisms remain

### Phase 4: Recovery (24-72 hours)

1. **Restore from clean backups** (if needed)
2. **Rebuild compromised systems** from known-good images
3. **Gradually restore service:**
   - Start with read-only operations
   - Enable write operations with enhanced monitoring
   - Monitor for re-compromise
4. **Verify system integrity:**
   - Run full test suite
   - Verify all security controls are functioning
   - Check for data integrity issues

### Phase 5: Post-Incident (1-2 weeks)

1. **Post-mortem meeting** (within 48 hours of resolution)
2. **Incident report** documenting:
   - Timeline of events
   - Root cause
   - Impact assessment
   - Actions taken
   - Lessons learned
3. **Remediation tracking:**
   - Assign owners for each remediation item
   - Track to completion
4. **Update this plan** based on lessons learned
5. **Regulatory notifications** (if required):
   - NDPR: 72-hour notification to NDPC for data breaches
   - CBN: Immediate notification for financial system incidents
   - Users: Notification within 72 hours for personal data breaches

---

## 5. Communication Templates

### Internal Alert (SEV-1)

```
🔴 SEV-1 SECURITY INCIDENT — INC-{ID}

Type: {Data Breach|Financial Fraud|System Compromise}
Status: ACTIVE
Affected: {system/component}
Impact: {description}

Incident Commander: {name}
War Room: {channel/link}

DO NOT discuss on unsecured channels.
DO NOT attempt to fix without IC approval.
```

### User Notification (Data Breach)

```
Subject: Important Security Notice — PayGuard

Dear {User},

We are writing to inform you of a security incident that may have
affected your personal information.

What happened: {brief description}
When: {date range}
What information: {types of data}
What we're doing: {actions taken}
What you can do: {user actions}

We have reported this incident to the Nigeria Data Protection Commission
(NDPC) as required by law.

For questions: security@payguard.com

PayGuard Security Team
```

### Regulatory Notification (NDPC)

```
Data Breach Notification — PayGuard

1. Nature of breach: {description}
2. Categories of data subjects: {e.g., buyers, sellers}
3. Approximate number affected: {number}
4. Categories of personal data: {e.g., NIN, BVN, bank accounts}
5. Likely consequences: {risk assessment}
6. Measures taken: {containment + remediation}
7. Contact: security@payguard.com
```

---

## 6. Playbooks

### Playbook A: JWT Secret Compromise

1. **Detect:** Unusual token patterns, multiple sessions from single account
2. **Contain:**
   ```bash
   # Rotate JWT secret immediately
   bash scripts/rotate-credentials.sh --yes
   
   # This invalidates ALL existing tokens — all users must re-login
   ```
3. **Eradicate:** Rotate all signing keys (JWT, audit export, payment link)
4. **Recover:** Monitor for re-authentication anomalies
5. **Notify:** All users via push notification + email

### Playbook B: Database Breach

1. **Detect:** Anomalous queries, data exfiltration indicators
2. **Contain:**
   - Revoke all database credentials
   - Enable connection logging
   - Block all non-essential database access
3. **Eradicate:** Rotate all credentials, audit stored procedures
4. **Recover:** Restore from last known-good backup
5. **Notify:** NDPC within 72 hours, affected users within 72 hours

### Playbook C: Admin Account Compromise

1. **Detect:** Unusual admin actions, access from unknown IPs
2. **Contain:**
   ```bash
   # Revoke all admin sessions
   # Via admin API or direct Redis command:
   DEL blacklist:user:*
   # Force password change on all admins
   ```
3. **Eradicate:** Reset admin password, review audit logs
4. **Recover:** Verify no unauthorized config changes
5. **Notify:** Internal security team

### Playbook D: Payment Fraud

1. **Detect:** Fraud scoring alerts, unusual transaction patterns
2. **Contain:**
   - Activate the kill switch for money movement: `POST /api/v1/admin/lockdown/toggle` with `{"aspect":"transactions","enable":true}`
   - Freeze affected accounts
   - Flag related transactions
3. **Eradicate:** Review and reverse fraudulent transactions
4. **Recover:** Restore normal operations with enhanced monitoring
5. **Notify:** CBN (if material), affected parties, law enforcement

### Playbook E: Ransomware

1. **Detect:** File encryption, ransom note, system degradation
2. **Contain:**
   - Isolate ALL systems immediately
   - Disconnect from network
   - Do NOT pay ransom
3. **Eradicate:** Rebuild from clean images
4. **Recover:** Restore from offline backups
5. **Notify:** Law enforcement, NDPC, all users

---

## 7. Tools & Resources

| Tool | Purpose | Access |
|---|---|---|
| **Redis CLI** | Session/token inspection, revocation | `docker exec payguard-redis redis-cli` |
| **PostgreSQL** | Database forensics, credential rotation | `docker exec payguard-postgres psql` |
| **Docker** | Container isolation, log collection | `docker logs <container>` |
| **PayGuard Admin API** | Kill switch, session revocation, config | Admin JWT required |
| **scripts/rotate-credentials.sh** | Secret rotation | Production access required |
| **scripts/revoke-all-sessions.sh** | Mass session revocation | Production access required |
| **scripts/validate-production-readiness.sh** | Pre-deployment security check | CI/CD pipeline |

---

## 8. Contact Information

| Role | Name | Phone | Email |
|---|---|---|---|
| Incident Commander | {TBD} | {TBD} | security@payguard.com |
| Security Lead | {TBD} | {TBD} | security@payguard.com |
| DevOps Lead | {TBD} | {TBD} | devops@payguard.com |
| Legal Counsel | {TBD} | {TBD} | legal@payguard.com |
| NDPC | — | — | info@ndpc.gov.ng |
| CBN | — | — | cBSD@cbn.gov.ng |

---

## 9. Review & Updates

| Review | Frequency | Owner |
|---|---|---|
| Full plan review | Quarterly | Security Lead |
| Playbook testing | Semi-annually | DevOps Lead |
| Contact list update | Monthly | IC |
| Post-incident updates | After every SEV-1/SEV-2 | IC |

---

## 10. Appendices

### A. Kill Switch Commands

The kill switch is the lockdown endpoint. The only valid aspects are `registration`,
`transactions` and `withdrawals`; `global`, `releases` and `disputes` are retired and are
rejected with a 400.

```bash
# Halt all three aspects at once
curl -X POST https://api.payguard.com/api/v1/admin/lockdown/global \
  -H "Authorization: Bearer $ADMIN_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"enable": true, "reason": "Security incident INC-YYYY-NNNN"}'

# Halt one aspect (repeat for registration / withdrawals)
curl -X POST https://api.payguard.com/api/v1/admin/lockdown/toggle \
  -H "Authorization: Bearer $ADMIN_TOKEN" \
  -H "Content-Type: application/json" \
  -d '{"aspect": "transactions", "enable": true, "reason": "Security incident INC-YYYY-NNNN"}'

# Confirm what is actually live
curl -X GET https://api.payguard.com/api/v1/admin/lockdown/status \
  -H "Authorization: Bearer $ADMIN_TOKEN"
```

> **Maker-checker applies.** `lockdown.*` is a Tier 2 configuration key, so a toggle
> returns `{"pendingApproval": true, "enabled": <unchanged>}` and does **not** take
> effect until a second SuperAdmin approves it. Treat `pendingApproval: true` as
> **not contained** — escalate to the second approver immediately, and verify with
> `/lockdown/status` rather than trusting the 200 OK.

### B. Emergency Credential Rotation

```bash
# Rotate JWT secret (invalidates all tokens)
bash scripts/rotate-credentials.sh --yes

# Revoke all sessions
bash scripts/revoke-all-sessions.sh --yes --force-rotation

# Rotate admin bootstrap password
# 1. Generate new password
NEW_PWD=$(openssl rand -base64 24)
# 2. Update .env
echo "Admin__BootstrapPassword=$NEW_PWD" >> .env
# 3. Restart services
docker compose restart payguard-admin-api
```

### C. Log Collection

```bash
# Collect all container logs
docker compose logs --since="1h" > incident-logs-$(date +%Y%m%d-%H%M).txt

# Collect Redis state
docker exec payguard-redis redis-cli KEYS '*' > redis-keys-$(date +%Y%m%d).txt

# Database snapshot
docker exec payguard-postgres pg_dump -U payguard payguard > db-backup-$(date +%Y%m%d-%H%M).sql
```
