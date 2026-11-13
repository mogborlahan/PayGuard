# PayGuard — Regulatory & Standards Landscape

> **IMPLEMENTATION STATUS (2026-09-04):** This is a legal/compliance roadmap, not a
> software spec — "implementation" is counsel engagement + business process, not
> code. Code-adjacent readiness is in place (consent tracking, keyed
> HMAC-SHA256 NIN storage, BVN verification references only, field-level bank-account encryption, configurable retention via `AUDIT_RETENTION_DAYS`). Open
> actions are external: DPO designation, NDPC/DCMI registration, DPCO-conducted
> audit, and counsel opinions on the SCUML, NIMC Relying-Party, and NCC questions.

Not legal advice — this is a map to bring to a Nigerian fintech/data-protection lawyer, not a substitute for one. A few items below are flagged explicitly as things I could not resolve with confidence and that genuinely need a lawyer's read on your specific setup.

## 1. Why "no custody" doesn't mean "no regulation"

Removing the wallet took you out of the CBN's core payment-licensing perimeter (Switching & Processing, Mobile Money Operator, PSSP, etc.) — those categories exist specifically to regulate entities that hold or move money themselves, and their capital/escrow-deposit requirements (which run from tens of millions to billions of naira) are the direct cost of being in that perimeter. Good decision, and it's doing what it was meant to do.

But every other regulator's jurisdiction is triggered by *activity*, not custody: verifying NIN/BVN triggers NIMC/NDPC obligations regardless of whether you touch money; collecting personal data triggers NDPA regardless; sending SMS/making automated calls triggers NCC regardless; running a consumer-facing marketplace triggers FCCPC regardless; and facilitating transactions between parties may trigger AML obligations regardless of custody — that last one is a genuine open question, not a settled one (§6).

## 2. CBN — Payment System Regulation

**This section reads differently for a payment/trust facilitator than it would for a marketplace, and it's worth being direct about that.** PayGuard isn't an e-commerce operator that happens to offer escrow as a feature — facilitating payment and trust between two parties who found each other elsewhere *is the entire business*. That matters, because one of CBN's defined categories, the **Payment Solution Service Provider (PSSP)** license, is described in CBN's own framework as covering companies that facilitate electronic payments, settlements, and transactions for merchants and customers — language that overlaps closely with what PayGuard does in substance, custody question aside. A marketplace using escrow as one feature among many has an easier argument that payment facilitation isn't its core regulated activity; a company whose sole function is facilitating payment and trust between transacting parties has a much thinner version of that argument.

- **Get PSSP specifically checked, not just the general "are we in CBN's perimeter" question.** The custody argument is still your strongest card — CBN's licensing categories are built around who holds and moves money, and you deliberately don't — but "we don't hold funds" and "we're not providing a payment solution service" aren't automatically the same conclusion in CBN's eyes, precisely because PSSP's own definition is activity-based (facilitating transactions) rather than custody-based. Worth a direct, named question to counsel: does orchestrating release/refund decisions on top of a licensed BaaS's rails constitute "facilitating transactions" in the PSSP sense, even without touching the money yourself?
- With no custody, no dedicated virtual accounts issued in PayGuard's own name, and settlement flowing through a licensed BaaS partner's rails, you have a real argument for sitting outside the Switching/Processing, MMO, and PSSP licensing categories — but given the point above, "likely" is doing more work in that sentence than it would for a typical marketplace, and this is the single highest-value confirmation to get before scaling, not a background item.
- Watch for CBN's **Consumer Protection Regulations** for financial services — even as an orchestration layer, if you're presenting yourself as facilitating financial transactions, some of CBN's consumer-facing rules (complaint handling timelines, fee transparency) could apply by extension through your BaaS partner's obligations flowing down to you contractually, even if not directly by law.
- If you ever integrate open banking/account-aggregation features, the CBN Operational Guidelines for Open Banking in Nigeria (2023) become directly relevant.

## 3. Nigeria Data Protection Act 2023 (NDPA) + NDPC

This is very likely your single largest ongoing compliance obligation, and it's not optional at any size — the NDPA applies to every data controller processing Nigerian residents' personal data, full stop, but the compliance burden scales sharply once you cross into "major importance."

- **Data Controller of Major Importance (DCMI) threshold:** an organization is generally classified as major importance once it processes personal data of 2,000+ data subjects within 12 months, or 1,000+ within 6 months. Given your registration flow collects NIN, BVN, and biometric data on every single user, PayGuard will cross this threshold almost immediately after any real launch — plan as if you're a DCMI from day one rather than treating it as a future milestone.
- **Governing instrument:** the NDPA 2023 plus its General Application and Implementation Directive (GAID), issued March 2025 and effective September 2025, which fully replaced the older NDPR framework — the GAID is now the operative rulebook for registration, audits, and DPO requirements.
- **DCMI obligations, concretely:** register with the NDPC within six months of hitting the threshold; designate a Data Protection Officer with recognized data-protection certification; file an annual Compliance Audit Return (CAR) — due March 31 each year for existing entities, or within 15 months of establishment for new ones — conducted through a licensed Data Protection Compliance Organization (DPCO), not done in-house.
- **Breach notification:** 72 hours to the NDPC, plus notification to affected data subjects for high-risk breaches.
- **Penalties:** up to ₦10,000,000 or 2% of annual gross revenue (whichever is higher) for DCMIs; lower tiers for non-major-importance controllers.
- **Practical priority:** engage a licensed DPCO early — not just for the eventual audit, but because they'll tell you now whether your NIN/BVN/biometric handling design (keyed NIN hashing, BVN verification-reference retention, field-level bank encryption, retention windows, consent flow) actually satisfies the GAID's specifics, which is exactly the kind of detail worth getting right before launch rather than retrofitting.

## 4. NIMC Act 2026 + NIN Verification Framework — read this section carefully, it's new

The National Identity Management Commission Act 2026 was signed into law on June 27, 2026 — a month before this document was written — replacing a framework that hadn't been touched since 2007. It explicitly extends data protection obligations to **any private organization that accesses NIN-linked data through NIMC's verification infrastructure**, with NIMC's Director-General on record stating the commission will intensify audits of enrolment partners and third-party integrators. This is about as directly on-point for PayGuard as a piece of legislation gets, and it's recent enough that a lot of the fintech-legal commentary hasn't fully caught up to it yet — worth having counsel look at this specifically, not just the general data-protection landscape.

Separately, worth knowing as background: in March 2024, NIMC restricted licensed verification agents' database access following a breach where a third party (expressverify.com) obtained NIN data through a licensed agent's credentials being misused. The aftermath was NIMC scrutinizing licensees more closely before allowing continued NIN verification access. The practical lesson: using an accredited vendor (Prembly) doesn't fully insulate you from scrutiny of how NIN data flows downstream to you.

NIMC's own architecture distinguishes a **"Relying Party"** (the entity ultimately verifying someone's identity) from a licensed "Verification Agent" a Relying Party might go through. **Confirm directly with Prembly and, ideally, with NIMC:** does PayGuard need its own Relying Party registration/relationship with NIMC, or does relying entirely on Prembly's own licensed-agent status fully cover you? This is exactly the kind of structural question that determined liability in the 2024 incident, and it's worth resolving explicitly rather than assuming.

## 5. NCC — Telecommunications

Relevant specifically because of your OTP/notification SMS and the delivery-confirmation IVR system:
- **SMS sender ID and message-template registration** with the NCC (and approval across all four network operators — MTN, Airtel, Glo, 9mobile) is required before sending branded SMS.
- **Express consent** is required for SMS, with mandatory opt-out language and respect for the Do-Not-Disturb (2442) registry — this applies most clearly to marketing messages; transactional/OTP messages are generally treated more permissively, but confirm the current line with your SMS aggregator, since the distinction matters for exactly the kind of transactional notifications your platform relies on.
- **Automated/IVR calls are a genuinely less mature regulatory area** than SMS in Nigeria — there isn't the same well-developed robocall framework you'd find in, say, the US. That's not a green light so much as a gap: confirm with your telephony/aggregator partner what registration (toll-free number licensing, call-script approval) applies specifically to an automated verification-call use case, since "less regulated" and "unregulated" aren't the same thing and this is an area worth getting ahead of rather than discovering after the fact.

## 6. AML/CFT — the genuinely open question

This is the one section where I'd push hardest for a direct legal opinion before you treat anything here as settled.

- The **Money Laundering (Prevention and Prohibition) Act 2022 (MLPPA)** governs AML/CFT in Nigeria, enforced by the EFCC, with the **Special Control Unit against Money Laundering (SCUML)** specifically supervising **Designated Non-Financial Businesses and Professions (DNFBPs)** — a defined list that traditionally includes accountants, lawyers, real estate agents, dealers in precious metals/stones, and casinos. A payment/trust facilitation service isn't a named category in that traditional list either.
- That said, this question reads with a bit more weight given what PayGuard actually is, versus how it might read for a marketplace where escrow is one feature among several. The MLPPA's facilitation-liability language is broad — it punishes anyone who aids, abets, or facilitates money laundering "to the same degree and extent as the main offence," and PayGuard's core function is, by design, standing between two parties and controlling when value changes hands between them. That's structurally closer to what AML frameworks are built to watch than a general e-commerce feature would be. Whether PayGuard needs SCUML registration, or whether the relevant AML/CDD burden sits entirely with your licensed BaaS partner (who is already a regulated reporting entity conducting their own CDD), is a real, unresolved question in this document — not something I can responsibly answer for you, and not one I'd deprioritize given the correction above.
- **Get this specifically confirmed with counsel before scaling transaction volume.** It affects whether you need your own SCUML registration, your own formal AML/CFT policy and CDD program, and your own STR (Suspicious Transaction Report) filing relationship with the NFIU — or whether your BaaS partner's existing regulated status covers this by virtue of them being the entity that actually touches the money.

## 7. FCCPC — Consumer Protection

**Correction from the earlier version of this document:** PayGuard doesn't host listings, product catalogs, or a buyer/seller discovery experience — it's a trust-and-payment facilitation layer for transactions the two parties already arranged elsewhere. That means the "online marketplace" angle of FCCPC's remit (product misrepresentation, catalog/inventory accountability, the kind of thing that applies to a Jumia-style platform) is largely not the relevant lens here. What still applies:

- The Federal Competition and Consumer Protection Act (FCCPA) 2018 governs consumer-facing services broadly, not just marketplaces — PayGuard is still a consumer-facing digital service handling people's money-adjacent interests, so FCCPC's general fair-dealing, transparency, and complaint-redress provisions still apply. The specific angle is different (you're not accountable for product quality or delivery of goods themselves — that's between buyer and seller), but you are accountable for how transparently and fairly you handle fees, disputes, and the release/refund decisions you're the one making.
- FCCPC has shown a pattern of issuing sector-specific digital regulations when it sees a gap worth closing (the 2025 Digital Lending Regulations being the clearest recent example) — a dedicated payment-facilitation or escrow-specific regulation isn't out of the question as the space matures, worth monitoring rather than assuming the general FCCPA is the final word indefinitely.
- Interestingly, FCCPC's own public consumer guidance already recommends escrow services as a way for consumers to protect themselves in online transactions — a point in your favor for how the regulator likely views what you're building, even without a bespoke rule yet.

## 8. Baseline Corporate & Tax Compliance

- **CAC** (Corporate Affairs Commission): ensure your registered business objects clearly describe the escrow-orchestration/technology-facilitation activity — a generic objects clause is exactly the kind of thing that draws scrutiny later, including from CBN if you ever do seek any licensing category.
- **FIRS**: standard corporate tax and VAT compliance on platform fees — not a security control, but a real obligation worth having an accountant confirm early rather than late.

## 9. ISO & International Standards Worth Adopting

None of these are Nigerian legal requirements — they're voluntary frameworks, but they're the standards a serious BaaS partner, enterprise customer, or investor will eventually ask whether you follow, and building to them now is cheaper than retrofitting later.

- **ISO/IEC 27001** — Information Security Management System. The most broadly relevant one given you're handling biometric data, bank details, and financial transaction records. Worth treating as a target certification once you have the operational maturity to sustain it, and worth adopting its control framework informally well before that.
- **ISO/IEC 27701** — Privacy Information Management, an extension of 27001 specifically for personal-data-handling organizations. Given the sheer sensitivity of what you collect (NIN, BVN, face images), this maps closely to what NDPA/GAID compliance already requires of you in substance, even though it's a separate certification track.
- **ISO 22301** — Business Continuity Management. Directly relevant given the multi-BaaS failover and environment-separation architecture you've already designed — formalizing that under 22301 is a natural next step rather than new work.
- **PCI DSS** — relevant only to the extent any card data ever touches your own systems rather than staying fully within your BaaS/payment provider's hosted checkout. Confirm your PCI scope explicitly with whichever provider(s) you use — if you never see raw card data, your obligation is typically limited to a much lighter self-assessment (commonly referred to as SAQ A), but don't assume that without confirming it against your actual integration method.
- **SOC 2 Type II** — not an ISO standard, but the report enterprise partners and investors most commonly ask for in this space; worth knowing it exists as a parallel track to ISO 27001 rather than a replacement for it.
- **OWASP ASVS / OWASP Top 10** — not a certification, but a solid, free benchmark for your application-security practices specifically; worth using as an internal checklist even without pursuing any formal attestation.

## 10. What I'd genuinely flag as "confirm with a lawyer before you assume anything"

1. Whether PayGuard needs its own SCUML/AML registration, or whether your BaaS partner's regulated status covers the facilitation role (§6).
2. Whether PayGuard needs a direct NIMC Relying Party registration on top of Prembly's licensed-agent status (§4).
3. Whether any of your delivery/return/IVR features touch NCC licensing requirements beyond standard SMS aggregator compliance (§5).
4. The exact NIN/BVN/biometric data retention period — flagged previously in the hardening spec, still unresolved, still needs a specific answer from counsel and from Prembly's data processing agreement.

## 11. Suggested Priority Order

1. **Now, before meaningful scale:** NDPA/DCMI registration path and DPO designation (§3) — the data volume alone makes this unavoidable, and it's the most concretely enforced of everything on this list.
2. **Now, in parallel:** the NIMC Relying Party question and the SCUML/AML question (§10, items 1–2) — both are structural questions that are much cheaper to answer before you've built processes around an assumption than after.
3. **Before scaling transaction volume meaningfully:** NCC confirmation on the IVR use case (§5).
4. **As a maturity target, not a launch blocker:** ISO 27001/27701/22301 adoption (§9) — valuable, but sequenced after the legally mandatory items above.
