# Escrow Identity, Authorization, Delegation, and Link Security Specification (Hardened Revision)

*This revision incorporates the gaps identified in review: directed vs. open link modeling, corrected rotation terminology, historical-validity guarantees on delegation revocation/expiry, non-transitivity of delegation, delegation issuance governance, credential entropy/rate-limiting/timing requirements, and expanded tests/threat model.*

---

# 1. Purpose

This document defines the required architecture for escrow identity, buyer/seller roles, escrow-link generation, trusted-user delegation, revocation, and redemption.

The system must support a user acting as either:

- Buyer
- Seller
- Both, across different transactions

The system must also support situations where a trusted user explicitly allows another user to create an escrow transaction using the trusted user's reputation or escrow identity.

The implementation must distinguish between:

1. **Identity** — who the user is.
2. **Role** — whether the user is acting as buyer or seller in a transaction.
3. **Authorization** — whether the user is permitted to perform an operation.
4. **Delegation** — whether one user has explicitly authorized another user to act on their behalf for a defined purpose.
5. **Reputation** — the trust/standing associated with a user.
6. **Escrow identity** — the identity used by the underlying escrow system/provider.
7. **Escrow-link credential** — the credential that permits redemption of a particular escrow link.

These concepts MUST NOT be conflated.

---

# 2. Core Architectural Decision

## 2.1 One escrow identity per user

A user MUST have at most one active logical escrow identity.

The system MUST NOT maintain separate permanent escrow identities for:

- Buyer
- Seller

The same user may be a buyer in one transaction and a seller in another transaction without changing escrow identity.

```
User
  |
  +-- escrowIdentity

Transaction A
  |
  +-- buyer = User A
  +-- seller = User B

Transaction B
  |
  +-- buyer = User B
  +-- seller = User C
```

The user's role belongs to the transaction, not to the user identity.

## 2.2 Assumption: Single Escrow Provider Identity per User

This architecture assumes each user maps to exactly one underlying escrow-provider identity at a time. If the platform later needs to support multiple concurrent provider identities per user (e.g., multi-provider settlement), this model MUST be revisited — it is explicitly out of scope here and should not be worked around by reintroducing buyer/seller-specific identities.

---

# 3. Identity Model

```
User
├── id
├── escrowIdentityId
├── reputation
├── credentialVersion
└── ...
```

### 3.1 Internal User ID

`userId` is the application's canonical identity. It MUST be stable. It MUST NOT change merely because the user changes from buyer to seller.

### 3.2 Escrow Identity ID

`escrowIdentityId` identifies the user's persistent escrow identity with the provider. It should normally remain stable. It MUST NOT be treated as a password, secret, authorization token, or bearer credential. Knowledge of an `escrowIdentityId` MUST NOT, by itself, authorize another user to act as that user.

### 3.3 Public User Identity

If users need to reference one another, the system SHOULD provide a public identifier such as:

```
@username
publicUserId
reputationProfileId
```

The underlying escrow-provider identifier SHOULD NOT be unnecessarily exposed to users.

### 3.4 Glossary: Disambiguating Similar Identifiers

Because several identifiers in this system are easy to confuse, implementers MUST treat the following as distinct and non-interchangeable, even where naming is superficially similar:

| Identifier | Scope | Meaning | Lifetime |
|---|---|---|---|
| `escrowIdentityId` | User | The user's persistent identity with the escrow provider | Stable, long-lived |
| `escrowId` (on Transaction) | Transaction | The provider-side reference for one specific escrow transaction | Scoped to one transaction |
| `credentialVersion` | User | Rotation counter invalidating stale authorizations | Increments on rotation |
| `tokenHash` | EscrowLink | Hash of the single-use redemption secret | Scoped to one link |

Code review MUST flag any logic that uses `escrowIdentityId` and `escrowId` interchangeably, or that derives one from the other.

---

# 4. Buyer and Seller Roles

Buyer and seller are transaction roles. They MUST NOT be represented by separate user-level escrow identities.

```
Transaction
├── id
├── buyerUserId
├── sellerUserId
├── escrowId
└── status
```

The same user may appear as:

```
Transaction 1:
    buyerUserId = A

Transaction 2:
    sellerUserId = A
```

without creating a second escrow identity for User A.

---

# 5. Escrow-Link Security Model

## 5.1 Fundamental rule

An escrow link MUST NOT be redeemable merely because the user possesses or knows an escrow ID. The escrow ID identifies an escrow identity. The escrow link credential authorizes access to a specific transaction. These are different concepts.

## 5.2 Link binding

```
EscrowLink
├── id
├── transactionId
├── linkType            (DIRECTED | OPEN)
├── intendedBuyerId      (required for DIRECTED, null for OPEN until claimed)
├── claimedByUserId       (set on redemption for OPEN links)
├── creatorUserId
├── tokenHash
├── authorizationVersion
├── expiresAt
├── redeemedAt
└── status
```

Not every implementation must use exactly these fields, but the same security properties MUST exist.

## 5.3 Directed vs. Open Links

Escrow links MUST be explicitly classified as one of two types, each with distinct security semantics. An implementation MUST NOT leave this classification implicit.

**Directed link**: created with a known, specific intended recipient (`intendedBuyerId` set at creation). Redemption requires the authenticated user's identity to match `intendedBuyerId`. This is the default and preferred mode.

**Open link**: created without a specific recipient (e.g., a seller shares a link publicly and whoever redeems it first becomes the buyer). `intendedBuyerId` is null at creation. Redemption follows "first valid, authenticated claimant" semantics rather than identity match.

Open links carry materially higher risk and MUST additionally satisfy:

- Shorter default expiration than directed links.
- Redemption is still a single atomic claim: exactly one user may transition the link from `ACTIVE` to `REDEEMED`, and `claimedByUserId` MUST be set atomically with that transition.
- Rate limiting on redemption attempts (see §6.3).
- The creator SHOULD be able to configure open links as disabled/opt-out if the business does not require them.

The invariant "a link can only be redeemed by its authorized/intended party" (§41) applies to directed links as identity match, and to open links as exactly-once-claim. An implementation MUST NOT claim conformance with the identity-match invariant for links that are actually open-type.

## 5.4 Link redemption

When a user attempts to redeem an escrow link, the system MUST:

1. Authenticate the user.
2. Validate the link credential.
3. Locate the associated link.
4. Confirm the link is active.
5. Confirm the link has not expired.
6. Confirm the link has not already been redeemed.
7. If `linkType == DIRECTED`: confirm the authenticated user's identity matches `intendedBuyerId`. If `linkType == OPEN`: proceed to atomic claim.
8. Confirm any required authorization/delegation remains valid.
9. Create or associate the transaction.
10. Atomically mark the link as redeemed (and, for OPEN links, atomically set `claimedByUserId`).

These checks are independent preconditions; unless otherwise stated, MUST NOT be assumed to have a required evaluation order — all MUST pass for redemption to succeed, regardless of the order in which they are implemented. (See §22 for a worked example.)

Conceptually, for directed links:

```
authenticatedUser.id
    ==
escrowLink.intendedBuyerId
```

must be true before redemption succeeds.

---

# 6. Link Credentials

## 6.1 Generation

Escrow links MUST use a cryptographically strong, unguessable credential. The credential MUST:

- Be generated using a cryptographically secure random mechanism (CSPRNG).
- Provide a minimum of **128 bits of entropy** (e.g., 256-bit random value encoded, or equivalent). Implementations SHOULD prefer 256 bits where feasible.
- Be treated as a secret.
- Not be derived from predictable user IDs.
- Not be derived directly from escrow IDs.
- Not expose sensitive internal identifiers unnecessarily.

## 6.2 Storage

The database SHOULD store a secure representation of the credential (a salted/keyed hash) rather than the raw credential where practical.

```
generatedToken
    |
    +-- secure hash
            |
            +-- stored in database
```

The raw token is returned only through the intended link.

Comparison of a presented token against stored values MUST use a constant-time comparison (or rely on a lookup mechanism, such as hashing the presented token and querying by hash, that does not leak timing information proportional to partial matches). Naive byte-by-byte string comparison of secrets MUST NOT be used.

## 6.3 Rate Limiting

Redemption endpoints MUST implement rate limiting and/or lockout on repeated invalid-credential attempts, per source (IP, account, or link ID as appropriate). High link entropy is undermined if attackers can make unlimited guesses. This is especially required for **open links** (§5.3), where no identity check backstops a guessed credential.

---

# 7. Authorization Version Rotation

*(Previously "Escrow Identity Rotation" — renamed to avoid implying that the user's escrow identity itself changes.)*

## 7.1 Purpose

Authorization version rotation exists as an emergency response to suspected unauthorized use. It is NOT intended to represent:

- Buyer status
- Seller status
- Normal transaction creation
- Reputation changes
- Role changes

It also does NOT, by itself, change the user's `escrowIdentityId` (see §2.1, §3.2). Rotating the escrow identity itself is a separate, rarer operation reserved for provider-level compromise, and is out of scope for routine emergency response.

## 7.2 Rotation requirement

A user MUST be able to invalidate credentials associated with their previous authorization state. The preferred mechanism is a monotonically increasing or otherwise unique authorization/credential version.

```
credentialVersion = 14
```

User requests emergency rotation:

```
credentialVersion = 15
```

Any authorization or credential explicitly associated with version 14 can then be invalidated.

## 7.3 Important distinction

Changing the credential/authorization version does not require changing the underlying escrow identity.

```
Stable:
    userId
    escrowIdentityId

Rotatable:
    credentialVersion
    active authorizations
    link credentials
    delegation credentials
```

This allows emergency revocation without unnecessarily creating a new logical escrow identity.

## 7.4 Existing transactions

Rotation MUST NOT automatically corrupt or invalidate legitimate historical transactions. The implementation MUST define which objects are invalidated by rotation. At minimum, newly generated unauthorized credentials MUST NOT remain usable after the user has rotated/revoked them. Existing completed or already-authorized transactions should remain governed by their existing transaction state, not by the current authorization version.

---

# 8. Reputation

Reputation belongs to the user. It MUST NOT be treated as proof of authorization.

```
User A
reputation = exceptional
```

does NOT mean:

```
User B
may act as User A
```

Reputation answers "How trusted is this user?" Authorization answers "Is this user permitted to perform this operation?" These must remain separate.

---

# 9. Trusted-User Delegation

## 9.1 Problem

The platform may allow users to leverage the reputation of exceptionally trusted users. This creates a major security requirement.

The system MUST NOT implement this as:

```
"Anyone who knows Bob's escrow ID can use Bob."
```

That would turn the escrow ID into a bearer authorization credential. Instead, the trusted user must explicitly delegate authority.

---

# 10. Delegation Model

```
Delegation
├── id
├── delegatorUserId
├── delegateUserId
├── purpose
├── scope
├── allowRedelegation      (default: false)
├── createdAt
├── expiresAt
├── revokedAt
├── authorizationVersion
└── status
```

- `delegatorUserId` = trusted user
- `delegateUserId` = person receiving permission
- `purpose` = why permission exists
- `scope` = exactly what the delegate may do
- `allowRedelegation` = whether the delegate may further delegate (default MUST be false — see §15)
- `expiresAt` = maximum lifetime
- `revokedAt` = emergency/manual revocation
- `authorizationVersion` = version against which authorization was issued

---

# 11. Delegation Must Be Explicit

A delegation MUST be created through an authenticated action by the delegator.

```
Bob
  |
  | explicitly authorizes
  v
Alice
```

The system records:

```
delegator = Bob
delegate = Alice
scope = allowed operation
expiry = defined time
status = active
```

Knowing Bob's user ID, escrow ID, username, reputation, or public profile MUST NOT create delegation automatically.

---

# 12. Delegation Scope

Delegation SHOULD be narrowly scoped. Avoid:

```
"Alice can act as Bob."
```

Prefer:

```
"Alice may create escrow links using Bob's reputation
 for transaction creation until 20:00."
```

Possible scopes include:

```
CREATE_ESCROW
CREATE_ESCROW_LINK
USE_REPUTATION
SPECIFIC_TRANSACTION
SPECIFIC_COUNTERPARTY
```

The exact permission set is implementation-dependent. The principle is: **grant the minimum authority required.**

Any operation attempted outside the granted scope MUST be rejected, even if the delegation is otherwise active, unexpired, and unrevoked (see Test 15, §42).

---

# 13. Delegation Expiration

Delegations SHOULD expire automatically. A delegation MUST NOT remain valid indefinitely unless there is an explicit business requirement, and any such exception MUST be documented and separately approved. For high-risk operations, short-lived authorization is preferable.

```
Created: 18:00
Expires: 20:00
```

After expiration:

```
delegation.status = EXPIRED
```

and all operations *newly relying* upon it MUST fail.

**Historical-validity clause:** Expiration MUST NOT retroactively invalidate a transaction, escrow, or link that was already validly created while the delegation was active. Expiration governs the ability to *initiate new* operations under that delegation; it does not, by itself, unwind or corrupt objects already legitimately created. The implementation MUST explicitly define which downstream artifacts (e.g., in-progress but not-yet-redeemed links created under the delegation) survive expiration versus are auto-invalidated, and this definition MUST be consistent with §7.4.

---

# 14. Delegation Revocation

The delegator MUST be able to revoke a delegation. After revocation:

```
delegation.revokedAt != null
```

or equivalent status MUST cause future operations using that delegation to fail. Revocation should take effect immediately according to the system's consistency guarantees.

**Historical-validity clause:** As with expiration (§13) and rotation (§7.4), revocation MUST NOT automatically corrupt or reverse transactions that were already completed, or in an already-authorized state, under that delegation prior to revocation. The implementation MUST explicitly define the disposition of:

- Links already issued but not yet redeemed under the revoked delegation (default recommendation: these SHOULD be invalidated, since redemption is a future operation).
- Transactions already created and in progress under the revoked delegation (default recommendation: these continue to be governed by their own transaction state machine, not by the delegation's status — revocation prevents *new* delegated operations, it does not unilaterally cancel an in-flight transaction).

This distinction MUST be documented per-deployment and covered by tests (§42).

---

# 15. Delegation Non-Transitivity

Delegation MUST NOT be transitive by default. If Bob delegates to Alice, Alice MUST NOT thereby gain the ability to delegate Bob's authority/reputation to a third party (e.g., Carol), unless:

- The delegation explicitly sets `allowRedelegation = true`, AND
- The resulting scope of any re-delegation MUST be a strict subset of the original delegation's scope, AND
- The re-delegation's `expiresAt` MUST NOT exceed the original delegation's `expiresAt`, AND
- Revocation of the original delegation MUST cascade to invalidate any re-delegations derived from it.

Absent explicit support for the above, the system MUST reject any attempt to delegate authority that the delegate itself only holds via delegation. This directly mitigates the reputation-laundering risk described in §18: without this rule, a single compromised or malicious delegate could fan out a trusted user's reputation to an unbounded set of unauthorized third parties.

---

# 16. Delegation Issuance Governance

Creating a delegation is itself a security-sensitive action and MUST be governed, not merely its consumption. At minimum, the implementation SHOULD enforce:

- **Maximum expiry ceiling**: a delegation MUST NOT be created with an `expiresAt` further in the future than a configured maximum (e.g., 24 hours for high-risk scopes), regardless of what the delegator requests.
- **Cap on concurrent active delegations** per delegator, to bound blast radius if the delegator's account is compromised.
- **Step-up authentication** (e.g., re-entry of credentials, MFA challenge) required to create a delegation involving high-risk scopes (`USE_REPUTATION`, unrestricted `CREATE_ESCROW`), separate from the session authentication already in place.
- **Notification to the delegator** (e.g., email/push) whenever a delegation is created, and whenever it is exercised, so that unauthorized creation via a hijacked session is more likely to be detected quickly.

These controls reduce the risk that delegation — the mechanism intended to make reputation sponsorship *safe* — becomes itself the path of least resistance for an attacker who has momentarily compromised a trusted user's session.

---

# 17. Reputation Sponsorship

If the system allows a trusted user to sponsor or lend reputation to an escrow transaction, the resulting transaction MUST clearly distinguish:

```
Actual participant
Reputation sponsor
Delegating user
Delegated user
```

```
Transaction
    Buyer: Alice
    Seller: Charlie
    Reputation Sponsor: Bob
    Authorized By: Bob
    Created By: Alice
```

This prevents the system from misleading participants into believing Bob personally participated in the transaction when Bob merely authorized use of his reputation.

---

# 18. Reputation Laundering Protection

The system MUST assume that reputation sponsorship can be abused. A malicious user may attempt to make a transaction appear trustworthy by attaching the identity of a highly trusted user without that user's actual authorization.

```
reputationUserId != authorization proof
```

The system must validate the authorization chain:

```
Alice wants to use Bob's reputation.

Verify:
    Alice is authenticated
    Bob exists
    Bob explicitly delegated permission to Alice (directly, not via re-delegation unless allowed — see §15)
    delegation is active
    delegation has sufficient scope
    delegation has not expired
    delegation has not been revoked
    delegation's authorization version is valid
```

Only then may Bob's reputation be attached to the permitted transaction.

---

# 19. Authorization Chain

For operations involving another user's reputation or escrow identity, the system should be able to answer:

```
Who initiated the operation?
Who authorized it?
Whose reputation was used?
What permission allowed it?
When was it authorized?
When does that authorization expire?
Has it been revoked?
Was it re-delegated, and if so, through what chain?
```

Example audit record:

```
Actor:
    Alice

Reputation owner:
    Bob

Authorization:
    Delegation #123

Scope:
    CREATE_ESCROW

Transaction:
    Transaction #456

Time:
    <timestamp>
```

This information should be retained for auditing and dispute resolution.

---

# 20. Transaction Authorization

Every transaction operation MUST be authorized based on the authenticated actor and the transaction's state. Do not authorize operations using only:

```
escrowId
userId in URL
public username
reputation score
link ID
```

The system must evaluate:

```
authenticated identity
    +
requested operation
    +
transaction state
    +
applicable authorization/delegation
    +
ownership/role
```

---

# 21. State Machines

Transactions and links SHOULD have explicit state machines.

Example transaction states:

```
CREATED
AWAITING_BUYER
ACTIVE
FUNDED
COMPLETED
CANCELLED
DISPUTED
EXPIRED
```

Example link states:

```
ACTIVE
REDEEMED
EXPIRED
REVOKED
```

Transitions MUST be validated. For example:

```
REDEEMED -> REDEEMED
```

should not result in another successful redemption.

---

# 22. Atomic Redemption

Escrow-link redemption MUST be protected against race conditions. Two simultaneous requests must not both successfully redeem the same single-use link.

```
Request A ─┐
           ├── authorization + state check + state transition
Request B ─┘
```

must be performed atomically according to the guarantees of the underlying persistence system.

**Non-normative implementation hint:** a common correct pattern is a single conditional update (compare-and-swap) such as `UPDATE escrow_link SET status = 'REDEEMED', redeemed_at = now() WHERE id = :id AND status = 'ACTIVE'`, treating an affected-row-count of zero as "redemption failed / already redeemed," combined with re-checking all other preconditions (expiry, identity match, delegation validity) either inside the same transaction or immediately prior to the conditional write under a row lock. A read-then-write pattern without such a condition or lock is NOT sufficient and MUST be rejected in code review.

The final result must be exactly one successful redemption for a single-use link, and — for open links — exactly one recorded `claimedByUserId`.

---

# 23. Replay Protection

A previously redeemed or revoked link credential MUST NOT be reusable. The system should maintain:

```
redeemedAt
revokedAt
expiration
status
```

or an equivalent mechanism. The system MUST reject:

- Expired links
- Revoked links
- Already redeemed links
- Invalid credentials
- Credentials associated with invalid authorization versions

---

# 24. Do Not Trust Client-Supplied Roles

The client MUST NOT be allowed to determine authorization simply by submitting `role = SELLER` or `role = BUYER`. The server must determine the user's role from the transaction and authenticated identity:

```
transaction.sellerUserId == authenticatedUser.id
```

determines that the user is the seller for that transaction. The client may request an operation, but the server determines whether that operation is authorized.

---

# 25. Do Not Trust Client-Supplied Escrow Identity

The client should not be allowed to arbitrarily specify `escrowIdentityId = Bob` and cause the backend to act as Bob. If an operation involves another user's escrow identity, the server must resolve the identity from an authorized relationship:

```
authenticatedUser
    |
    +-- active delegation
            |
            +-- authorized delegator
                    |
                    +-- escrow identity
```

---

# 26. Public Escrow IDs

If an escrow ID must be displayed publicly, the implementation should assume that it will eventually be copied and shared.

```
Public escrow ID = identifier
```

NOT:

```
Public escrow ID = authorization
```

Anyone discovering it should not automatically gain authority.

---

# 27. Threat Model

The implementation MUST consider at least the following threats.

## 27.1 Escrow ID theft
Attacker obtains a trusted user's escrow ID. Expected: attacker cannot create authorized operations as that user.

## 27.2 Link theft
Attacker obtains an escrow link. Expected: attacker cannot redeem it unless they satisfy the intended redemption authorization (identity match for directed links; still subject to rate limiting and single-claim atomicity for open links).

## 27.3 Link replay
Attacker reuses an already redeemed link. Expected: redemption fails.

## 27.4 Delegation theft
Attacker obtains information about a delegation. Expected: information alone must not permit unauthorized modification or creation of another delegation.

## 27.5 Delegation replay
An expired/revoked delegation is reused. Expected: operation fails.

## 27.6 Trusted-user impersonation
Attacker claims to represent a highly trusted user. Expected: operation fails without explicit valid authorization from the trusted user.

## 27.7 Race-condition redemption
Two parties attempt to redeem the same link simultaneously. Expected: at most one succeeds.

## 27.8 Stale authorization
An authorization existed before the user revoked/rotated it. Expected: operations requiring the revoked authorization fail.

## 27.9 Delegation fan-out / laundering via re-delegation
A delegate attempts to re-delegate a trusted user's authority to an unauthorized third party. Expected: rejected unless `allowRedelegation` was explicitly granted, and even then bounded by scope/expiry inheritance (§15).

## 27.10 Delegation-issuance hijack
An attacker who has briefly hijacked a trusted user's session attempts to create a broad, long-lived delegation to an account they control. Expected: bounded by issuance governance (§16) — expiry ceiling, concurrent-delegation cap, step-up auth, and delegator notification limit the damage and increase detection likelihood.

## 27.11 Social engineering / phishing around shared links
An attacker convinces a legitimate intended buyer to forward a directed link, or tricks a seller into generating an open link and sharing it broadly. Expected: this is not fully preventable by the system, but directed links MUST still enforce identity match (limiting the value of a forwarded directed link to a non-intended recipient), and open links MUST carry the tighter controls in §5.3. This threat SHOULD be acknowledged in user-facing guidance even though it is only partially mitigable at the protocol level.

## 27.12 Insider / operator abuse of rotation and audit tooling
A privileged operator misuses rotation, revocation, or audit-log access (e.g., to selectively erase evidence of unauthorized action, or to rotate a victim's credentials as a denial-of-service). Expected: audit logs must be tamper-resistant (§28) and administrative rotation/revocation actions performed on behalf of a user MUST themselves be logged with the acting operator's identity, distinct from user-initiated rotation.

---

# 28. Audit Logging

Security-sensitive operations SHOULD generate immutable or tamper-resistant audit records. At minimum, record:

```
Actor
Target
Operation
Transaction
Delegation
Authorization version
Timestamp
Result
Reason for failure where applicable
```

Important events include:

- Escrow identity creation
- Authorization creation
- Authorization revocation
- Credential/authorization-version rotation
- Delegation creation
- Delegation revocation
- Delegation expiration
- Re-delegation (if supported)
- Escrow-link creation (including link type: directed/open)
- Escrow-link redemption (including, for open links, the claimant)
- Escrow-link expiration
- Failed redemption attempts
- Reputation sponsorship
- Transaction creation
- Transaction state changes
- Administrative/operator actions performed on behalf of a user (§27.12)

---

# 29. Sensitive Data Handling

The implementation MUST avoid logging:

- Raw escrow-link tokens
- Secrets
- Authentication credentials
- Private authorization credentials

Logs should contain safe identifiers and hashes where appropriate.

```
GOOD:
    linkId = 123
    tokenHash = ...
    actor = user456

BAD:
    token = eyJhbGciOi...
```

Additionally, the hash-chained audit log (§28) is tamper-resistant and append-only:
raw payment-link tokens MUST be redacted from audit action strings before a row is
written — e.g. `POST /api/v1/payment-links/<redacted>/redeem` — because a leaked token
in the chain could not be edited out afterwards. The route shape (which is what operators
need) is preserved; only the 64-hex token is replaced with `<redacted>`. See
UserAuditLoggingMiddleware.RedactLinkTokens.

Additionally, the implementation MUST avoid designs where response **timing** leaks information equivalent to the content it otherwise withholds — e.g., a redemption endpoint that returns quickly for "link does not exist" but slowly (due to a hash comparison or delegation lookup) for "link exists but belongs to someone else" allows an attacker to distinguish these cases via timing even if the response bodies are identical. Constant-time or normalized-latency handling SHOULD be applied to authentication/authorization failure paths for security-sensitive endpoints.

---

# 30. Emergency Rotation Flow

```
User suspects unauthorized use
            |
            v
User initiates rotation
            |
            v
Increment authorization version
            |
            v
Invalidate applicable credentials
            |
            v
Revoke applicable delegations
            |
            v
Future unauthorized operations fail
```

The implementation MUST clearly define which credentials and delegations are invalidated. Rotation MUST NOT accidentally make completed historical transactions inconsistent (§7.4).

---

# 31. Recommended Conceptual Data Model

```
USER

    id
    escrowIdentityId
    credentialVersion
    reputation
    createdAt
    updatedAt

TRANSACTION

    id
    buyerUserId
    sellerUserId
    escrowId
    status
    createdAt
    updatedAt

ESCROW_LINK

    id
    transactionId
    linkType                 -- DIRECTED | OPEN
    creatorUserId
    intendedBuyerId           -- required if DIRECTED
    claimedByUserId            -- set on redemption if OPEN
    tokenHash
    authorizationVersion
    status
    expiresAt
    redeemedAt
    createdAt

DELEGATION

    id
    delegatorUserId
    delegateUserId
    purpose
    scope
    allowRedelegation
    parentDelegationId        -- non-null if created via re-delegation
    authorizationVersion
    status
    createdAt
    expiresAt
    revokedAt

AUDIT_EVENT

    id
    actorUserId
    onBehalfOfUserId          -- for administrative actions performed on behalf of a user (§27.12, T-2).
            Hash-chained audit rows carry BOTH the acting operator (AdminId) and the subject
            (OnBehalfOfUserId) — two distinct, tamper-evident identities. User self-initiated
            rotations are attributed to the user directly (ActorType="User", no on-behalf subject).
            See CredentialAdminController.RotateOnBehalf and DelegationAdminController.RevokeOnBehalf.
    operation
    targetType
    targetId
    transactionId
    delegationId
    result
    timestamp
    metadata
```

Actual field names may differ.

---

# 32. Escrow Creation Flow

```
Authenticate user
        |
        v
Determine transaction role
        |
        v
Determine buyer and seller
        |
        v
Validate transaction rules
        |
        v
Determine escrow identity/identities
        |
        v
Create escrow
        |
        v
Persist transaction
        |
        v
Create link if required (choose DIRECTED or OPEN explicitly)
        |
        v
Return safe link
```

The system MUST NOT select an escrow identity merely because the client submitted an arbitrary ID.

---

# 33. Delegated Escrow Creation Flow

```
Alice authenticates
        |
        v
Alice requests escrow creation
        |
        v
System identifies Bob as reputation sponsor
        |
        v
System finds Bob -> Alice delegation (direct, or valid re-delegation chain per §15)
        |
        v
Validate delegation
        |
        +-- active?
        +-- not expired?
        +-- not revoked?
        +-- correct scope?
        +-- correct authorization version?
        +-- if via re-delegation: chain fully valid and within bounds?
        |
        v
Create escrow
        |
        v
Attach sponsorship metadata
        |
        v
Create audit event
```

If any authorization check fails, the operation MUST fail.

---

# 34. Directed Link Creation Flow

```
Seller authenticates
        |
        v
Seller creates transaction
        |
        v
Seller specifies intended buyer -> linkType = DIRECTED
        |
        v
Generate cryptographically random link credential (>=128 bits entropy)
        |
        v
Store secure hash of credential
        |
        v
Associate:
    transaction
    intended buyer
    creator
    authorization version
        |
        v
Return link
```

The link MUST NOT be constructed from predictable identifiers.

---

# 35. Directed Link Redemption Flow

```
Buyer opens link
        |
        v
Authenticate buyer
        |
        v
Extract link credential
        |
        v
Resolve link via hash lookup (constant-time)
        |
        v
Check status / expiration / authorization version
        |
        v
Check: authenticatedUser == intendedBuyer
        |
        v
Atomically redeem (conditional update, see §22)
        |
        v
Associate buyer with transaction
        |
        v
Continue escrow process
```

Any failed check MUST terminate the redemption attempt. All checks MUST be evaluated; no ordering may be relied upon to skip a later check.

---

# 36. Open Link Redemption Flow

```
User opens link
        |
        v
Authenticate user
        |
        v
Extract link credential
        |
        v
Resolve link via hash lookup (constant-time)
        |
        v
Check status / expiration / authorization version
        |
        v
Check rate limit for this link / source
        |
        v
Atomically claim:
    conditional update status ACTIVE -> REDEEMED
    set claimedByUserId = authenticatedUser.id
    (exactly one request may succeed)
        |
        v
Associate claimant as buyer
        |
        v
Continue escrow process
```

Because there is no pre-known intended buyer, the atomic claim step (§22) is the sole integrity control preventing two parties from both becoming the buyer. This step MUST be implemented with the same rigor as directed-link redemption's identity check.

---

# 37. Error Handling

Security-sensitive failures should not unnecessarily reveal information. Avoid responses that allow an attacker to distinguish:

```
"This link exists but belongs to Bob"
```

from:

```
"This link does not exist."
```

Where appropriate, return a generic invalid/unavailable response with normalized response latency (§29). Internally, detailed reasons may be recorded in audit logs.

---

# 38. Migration From the Existing Model

The existing implementation reportedly has:

```
User
  buyerEscrowId
  sellerEscrowId
```

Target:

```
User
  escrowIdentityId
  credentialVersion
```

## Migration principles

1. Identify which existing escrow identity is the canonical identity.
2. Determine whether the buyer and seller IDs actually represent separate provider accounts or merely application-level roles.
3. If they are only application-level role identifiers, consolidate them.
4. Preserve transaction history.
5. Preserve completed escrow records.
6. Introduce explicit transaction buyer/seller relationships.
7. Introduce explicit link ownership/binding, including explicit `linkType` (directed/open) — audit any existing links to classify them correctly rather than defaulting all to one type.
8. Introduce delegation if reputation sponsorship is supported, including non-transitivity and issuance governance from day one rather than retrofitting later.
9. Introduce authorization-version/rotation handling.
10. Remove authorization decisions based solely on escrow IDs.
11. Update clients to stop submitting arbitrary escrow identities.
12. Add audit logging, including administrative/operator actions.
13. Add race-condition protection to link redemption (conditional update / row locking).
14. Add rate limiting and constant-time comparison to redemption endpoints.

---

# 39. Existing Codebase Audit

The engineering team should search the existing codebase for every location where:

- Buyer escrow IDs are created.
- Seller escrow IDs are created.
- Escrow IDs are rotated.
- Escrow IDs are accepted from clients.
- Escrow IDs are used to authorize operations.
- Escrow links are generated (and whether the code distinguishes directed vs. open, even implicitly).
- Escrow links are redeemed.
- Users are assigned buyer/seller roles.
- Reputation is attached to transactions.
- A user can act on behalf of another user.
- Delegation is created or inferred.
- Delegation is re-delegated or chained (intentionally or accidentally).
- Transaction ownership is checked.
- Link ownership is checked.
- Link expiration is checked.
- Link redemption is performed, and whether it uses a true atomic conditional update or a read-then-write pattern.
- Credentials are logged.
- Escrow IDs are exposed in URLs.
- Escrow IDs are exposed in API responses.
- Token comparison is performed (constant-time vs. naive).

Every occurrence should be classified as: Identity / Role / Authorization / Delegation / Reputation / Credential / Transaction state. If one value is serving multiple categories, it should be reviewed.

---

# 40. Code Review Rules

The implementation should be rejected during review if it contains logic equivalent to:

```
"User knows escrow ID -> user is authorized"
"Client supplies sellerEscrowId -> backend acts as seller"
"Client supplies buyerEscrowId -> backend identifies authorized buyer"
"User has high reputation -> other users may act using it"
"Link ID alone -> redeem escrow"
"Delegate holds a delegation -> delegate may grant equivalent delegation to someone else"
"Read current status, then write new status" (non-atomic redemption)
"String equality comparison of raw secret token"
```

These are authorization vulnerabilities.

---

# 41. Required Invariants

### Identity
A user has one logical escrow identity.

### Role
Buyer/seller status is transaction-specific.

### Authorization
Escrow identity knowledge does not grant authorization.

### Link redemption
A directed link can only be redeemed by its intended party; an open link can only be redeemed by exactly one first valid claimant.

### Single-use links
A single-use link cannot be successfully redeemed twice.

### Delegation
A user can only act using another user's reputation when valid delegation exists.

### Delegation scope
Delegated authority cannot exceed its defined scope.

### Delegation expiration
Expired delegation cannot authorize new operations; already-completed operations under it remain valid unless explicitly defined otherwise.

### Delegation revocation
Revoked authorization cannot authorize new operations; disposition of in-flight objects created under it MUST be explicitly defined (§14).

### Delegation non-transitivity
A delegate cannot re-delegate received authority unless explicitly permitted, scope- and time-bounded to no more than the original grant.

### Delegation issuance
Delegation creation itself is bounded (expiry ceiling, concurrency cap, step-up auth for high-risk scopes).

### Rotation
Credentials covered by an invalidated authorization version cannot be used for new operations; historical transactions remain unaffected.

### Reputation
Reputation does not equal authorization.

### Server authority
The server determines authorization; the client cannot grant itself permissions by submitting IDs or roles.

### Credential strength
Link credentials carry at least 128 bits of entropy and are compared in constant time.

### Rate limiting
Redemption endpoints resist brute-force guessing.

---

# 42. Acceptance Tests

## Test 1 — Buyer/Seller switching
Given User A is a buyer in Transaction 1, then User A becomes a seller in Transaction 2. Expected: same user identity, same escrow identity, different transaction role.

## Test 2 — Escrow ID disclosure
User A's escrow identity is publicly known. User B attempts to create an authorized operation as User A. Expected: rejected.

## Test 3 — Directed link, wrong recipient
A directed link is created for User A. User B attempts redemption. Expected: rejected.

## Test 4 — Directed link, correct buyer
A directed link is created for User A. User A authenticates and redeems it. Expected: succeeds.

## Test 5 — Link replay
User A successfully redeems a single-use link. User A attempts redemption again. Expected: rejected.

## Test 6 — Expired link
A link has expired. The intended buyer attempts redemption. Expected: rejected.

## Test 7 — Trusted-user delegation
Bob explicitly delegates permission to Alice. Alice performs an operation within the permitted scope. Expected: succeeds.

## Test 8 — No delegation
Alice attempts to use Bob's reputation without Bob's authorization. Expected: rejected.

## Test 9 — Expired delegation
Bob delegates to Alice. The delegation expires. Alice attempts to use it. Expected: rejected.

## Test 10 — Revoked delegation
Bob delegates to Alice. Bob revokes the delegation. Alice attempts to use it. Expected: rejected.

## Test 11 — Credential rotation
A user rotates their authorization credentials. A credential covered by the old authorization version is used for a new operation. Expected: rejected.

## Test 12 — Concurrent redemption (directed or open)
Two requests attempt to redeem the same single-use link simultaneously. Expected: exactly one succeeds.

## Test 13 — Fake client role
A buyer submits `role = SELLER`. Expected: server ignores the claimed role and evaluates the actual transaction relationship.

## Test 14 — Fake escrow identity
A client submits another user's escrow identity. Expected: rejected.

## Test 15 — Delegation scope violation *(new)*
Bob delegates to Alice with scope `CREATE_ESCROW_LINK` only. Alice attempts an operation requiring `USE_REPUTATION`. Expected: rejected, even though the delegation itself is active/unexpired/unrevoked.

## Test 16 — Delegation revoked mid-flight, historical validity preserved *(new)*
Bob delegates to Alice. Alice creates Transaction #1 using the delegation, which completes successfully. Bob later revokes the delegation. Expected: Transaction #1 remains valid and unaffected; Alice can no longer initiate a new Transaction #2 using the same (revoked) delegation.

## Test 17 — Delegation non-transitivity *(new)*
Bob delegates to Alice without `allowRedelegation`. Alice attempts to delegate the same authority to Carol. Expected: rejected.

## Test 18 — Bounded re-delegation (if supported) *(new)*
Bob delegates to Alice with `allowRedelegation = true`, scope = {A, B}, expiry = 20:00. Alice attempts to re-delegate to Carol with scope = {A, B, C} or expiry = 21:00. Expected: rejected (exceeds parent bounds). Alice re-delegates with scope ⊆ {A, B} and expiry ≤ 20:00. Expected: succeeds. Bob then revokes the original delegation. Expected: Carol's re-delegation is also invalidated.

## Test 19 — Open link, single claim *(new)*
An open link is created with no intended buyer. Two different authenticated users attempt to redeem it concurrently. Expected: exactly one succeeds and is recorded as `claimedByUserId`; the other is rejected as already redeemed.

## Test 20 — Redemption brute-force resistance *(new)*
An attacker submits many invalid link credentials in rapid succession against the redemption endpoint. Expected: requests are rate-limited/locked out well before exhausting a meaningful fraction of the credential space, and no successful redemption results from guessing.

## Test 21 — Timing side-channel *(new)*
Requests for a non-existent link and requests for an existent-but-unauthorized link are measured for response latency. Expected: no statistically significant, exploitable timing difference that would let an attacker distinguish the two cases.

---

# 43. Non-Goals

This architecture does NOT require:

- Separate buyer and seller escrow identities.
- Changing escrow identity when switching roles.
- Using escrow IDs as secrets.
- Using reputation as authorization.
- Allowing users to impersonate trusted users.
- Permanent delegation unless explicitly required and separately approved.
- Unbounded re-delegation chains.
- Exposing provider-specific IDs to clients unnecessarily.
- Supporting multiple concurrent escrow-provider identities per user (§2.2).

---

# 44. Design Principle

```
IDENTITY ≠ AUTHORIZATION ≠ REPUTATION ≠ ROLE ≠ CREDENTIAL
```

A user's identity tells the system who they are. A transaction tells the system whether they are acting as buyer or seller. A credential proves possession of a particular authorization artifact. A delegation grants one user limited, non-transitive, time- and scope-bounded permission to act in relation to another user's authority or reputation. Reputation describes trust. None of these concepts should silently substitute for another.

---

# 45. Final Target Architecture

```
USER
  |
  +-- stable user identity
  |
  +-- stable escrow identity
  |
  +-- reputation
  |
  +-- rotatable authorization version
  |
  +-- delegations (issued, bounded, non-transitive by default)
```

```
TRANSACTION
  |
  +-- buyer
  +-- seller
  +-- escrow
  +-- state
```

```
ESCROW LINK
  |
  +-- transaction
  +-- type (directed | open)
  +-- intended buyer (directed) / claimant (open)
  +-- creator
  +-- secure credential (>=128 bits, hashed, constant-time compared)
  +-- expiration
  +-- redemption state (atomically transitioned)
```

```
DELEGATION
  |
  +-- trusted user
  +-- authorized user
  +-- scope
  +-- expiration (bounded by issuance ceiling)
  +-- revocation (with defined effect on in-flight objects)
  +-- re-delegation policy (default: none)
  +-- authorization version
```

```
AUDIT
  |
  +-- actor
  +-- authorization
  +-- operation
  +-- transaction
  +-- result
  +-- timestamp
```

The system should be designed so that compromising or discovering a single public identifier does not automatically grant the ability to impersonate a user, spend their reputation, create transactions on their behalf, or redeem another user's escrow — and so that the mechanisms designed to relax this rule under explicit consent (delegation) are themselves bounded, auditable, and cannot be abused to exceed, extend, or outlive the authority actually granted.