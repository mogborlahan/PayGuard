# PayGuard Delivery, Dispatch, and Returns

- **Status:** Implemented, with known gaps
- **Last verified:** 2026-11-14
- **Scope:** Physical delivery, IVR dispatch verification, rider-arrival delivery verification, split codes, reissue, returns, webhook handling, background jobs, admin/UI surfaces, and security controls.

This document describes the behavior implemented in the current codebase. Where an older specification or source comment disagrees with the implementation, both the current behavior and the discrepancy are recorded in [Known Gaps and Source Discrepancies](#17-known-gaps-and-source-discrepancies).

---

## 1. Summary

PayGuard separates formal courier shipments from informal rider / bus-park dispatches:

1. **Informal Courier (`InformalRider`, `BusPark`) — Split-code verification**
   - Submitting dispatch generates a 12-digit verification code split into two 6-digit halves (server-side; never pre-minted or shown in plaintext).
   - On submit, the system places an outbound IVR call to the rider/driver announcing the first 6-digit half (`SellerPin`).
   - The rider reads the dispatch code to the seller, who enters it in the dispatch verification modal (`POST /api/v1/delivery/{transactionId}/verify-dispatch-code`). Verification immediately transitions the delivery to `InTransit` and the transaction to `InProgress` ("Dispatched") for both parties.
   - When the rider reaches the buyer, the buyer clicks **Rider Arrived** (`POST /api/v1/delivery/{transactionId}/rider-is-here`), confirming the on-site safety warning. The system places an outbound call to the rider announcing the second 6-digit half (`BuyerPin`).
   - The rider reads the delivery code to the buyer, who enters it in the delivery verification modal (`POST /api/v1/delivery/{transactionId}/verify-delivery-code` with `CompleteDeliveryOnMatch: true`). Verification immediately updates the delivery to `DeliveryConfirmed` and the transaction to `Delivered` on both profiles, starting the inspection countdown.

2. **Formal Courier (`FormalCourier`) — Direct tracking & delivery confirmation**
   - Seller submits courier service name, drop-off office/branch, tracking number, delivery type (`Pickup` or `DoorDelivery`), and mandatory handover photo.
   - No split codes or IVR calls are generated; submitting immediately moves the delivery to `InTransit` and the transaction to `InProgress` ("Dispatched").
   - Buyer confirms receipt via **Package Received** (`POST /api/v1/delivery/{transactionId}/confirm-delivery`), moving the transaction to `Delivered` and starting the inspection countdown.

3. **Post-delivery inspection & fund release**
   - Upon `Delivered`, the inspection countdown runs for `Math.Max(1, TimelineDays)` days (minimum 24 hours).
   - A non-dismissible buyer inspection notice modal prompts **Upload Before Photos** and **Agree**; buyers can upload before-opening and after-opening package photos (`POST /api/v1/delivery/{transactionId}/inspection-photos`) anytime within the grace period.
   - Both the buyer and seller can trigger **Release Funds** (`POST /api/v1/escrow/{transactionId}/release`) while `Delivered`, even before the countdown expires.

---

## 2. Key Decisions and Invariants

### DEC-4: Handoff photo is mandatory

Every dispatch type requires a handoff photo, including formal courier. The service checks `HandoffPhotoUrl` explicitly and the domain validates it again.

### DEC-5: The split code is minted when the dispatch form opens

The seller must be able to write their 6 digits on a slip and include that slip in the handoff photo. A code created only at submit time could not appear in a photo already being taken.

Implementation:
- `POST /open-dispatch-form` mints the 12-digit split.
- The response contains only the seller's half.
- Reopening within the TTL returns the same half.
- Reopening after the TTL replaces the split and charges the reissue cap.
- Submitting dispatch without opening the form mints a split on submit for backward compatibility.

### DEC-6: The delivery leg is inbound

The rider calls the PayGuard handoff number. The caller ID is matched against `DeliveryRecord.RiderOrBusPhone` as proof that the rider's own SIM is present at handoff.

The buyer's **Rider is Here** action only arms the record. It deliberately does not fabricate a call SID. A buyer cannot unlock code entry without an ANI-matched inbound call.

### Two-step dispatch and delivery

- A correct dispatch code moves to `DispatchConfirmed`, not `InTransit`.
- The seller must call `POST /confirm-dispatch` to move to `InTransit`.
- A correct delivery code moves to `DeliveryConfirmed`, not Delivered.
- The buyer must call `POST /confirm-delivery` with an empty PIN body to mark the transaction delivered.

### No full code at rest

The database stores:
- the seller's 6-digit half in plaintext;
- the buyer's 6-digit half in plaintext;
- the legacy 6-digit `DeliveryPin` in plaintext;
- the SHA-256 hash of the full 12-digit code in `FullCodeHash`.

The full 12-digit code itself is not stored. The halves are stored in plaintext because the service must announce them and project each party's own half. `FullCodeHash` is never projected to client DTOs.

---

## 3. Actors and Terms

| Term | Meaning |
|---|---|
| Seller | Owns the transaction and dispatches the item. |
| Buyer | Funds escrow and confirms receipt. |
| Rider / bus | Person or operator who carries the item. |
| Dispatch leg | Seller-to-rider handoff verification. |
| Delivery leg | Rider-to-buyer handoff verification. |
| Split code | 12 digits: seller's first 6, buyer's last 6. |
| Seller half | First 6 digits, announced during dispatch. |
| Buyer half | Last 6 digits, announced after ANI-bound rider arrival. |
| Legacy PIN | Single 6-digit `DeliveryPin` retained for backward compatibility. |
| IVR | Interactive Voice Response telephony flow. |
| ANI | Automatic Number Identification; the inbound caller's number. |

---

## 4. Lifecycle

### 4.1 Dispatch and delivery state machine

```mermaid
stateDiagram-v2
    [*] --> AwaitingDispatch
    AwaitingDispatch --> DispatchPinIssued: submit dispatch
    DispatchPinIssued --> DispatchCallInProgress: place outbound dispatch call
    DispatchCallInProgress --> DispatchConfirmed: correct seller half
    DispatchCallInProgress --> DispatchLocked: 3 failed attempts
    DispatchConfirmed --> InTransit: seller presses Dispatch
    InTransit --> DeliveryCallInProgress: buyer presses Rider is Here
    DeliveryCallInProgress --> RiderArrived: ANI-matched inbound rider call
    DeliveryCallInProgress --> DeliveryLocked: legacy DTMF delivery path, 3 failed attempts
    RiderArrived --> DeliveryConfirmed: buyer enters correct delivery code
    DeliveryConfirmed --> [*]: buyer presses Package Received
    DispatchLocked --> DispatchPinIssued: reissue
    DeliveryLocked --> DispatchPinIssued: reissue
    AwaitingDispatch --> DeliveryOverdue: background overdue check
    DispatchPinIssued --> DeliveryOverdue: background overdue check
    DispatchConfirmed --> DeliveryOverdue: background overdue check
    InTransit --> DeliveryOverdue: background overdue check
    DeliveryOverdue --> DeliveryDisputed: dispute raised
    DispatchConfirmed --> DeliveryDisputed: dispute raised
    InTransit --> DeliveryDisputed: dispute raised
    DispatchPinIssued --> DeliveryDisputed: dispute raised
```

Important: reissuing a `DeliveryLocked` record resets it to `DispatchPinIssued`, not back to `DeliveryCallInProgress` or `RiderArrived`. The dispatch leg must be repeated.

### 4.2 Delivery status values

| Status | Value | Meaning |
|---|---:|---|
| `AwaitingDispatch` | 0 | Delivery record exists; seller has not submitted dispatch. |
| `DispatchSubmitted` | 1 | Legacy status. Still included in overdue scans. |
| `DeliveryConfirmed` | 2 | Delivery code verified; awaiting buyer's Package Received action. |
| `DeliveryOverdue` | 3 | Grace window expired without confirmation or recent still-waiting ping. |
| `DeliveryDisputed` | 4 | A dispute is active; overdue timers are frozen. |
| `DispatchPinIssued` | 10 | Split code issued; ready for dispatch call. |
| `DispatchCallInProgress` | 11 | Outbound dispatch call placed; awaiting seller-half verification. |
| `DispatchConfirmed` | 12 | Dispatch code verified; awaiting seller's Dispatch action. |
| `DispatchLocked` | 13 | Three failed dispatch attempts. |
| `InTransit` | 14 | Seller confirmed dispatch; item is in transit. |
| `DeliveryCallInProgress` | 15 | Buyer armed the delivery; awaiting inbound rider call. |
| `DeliveryLocked` | 16 | Three failed DTMF delivery attempts on the legacy IVR path. |
| `RiderArrived` | 17 | ANI-matched inbound rider call received; buyer code entry unlocked. |

`DispatchSubmitted=1` is legacy. The current IVR dispatch path starts at `DispatchPinIssued=10`.

The code comments on `DispatchPinIssued` and `DeliveryLocked` are stale and should not be used as documentation.

### 4.3 Return status values

```mermaid
stateDiagram-v2
    [*] --> ReturnRequired
    ReturnRequired --> ReturnDispatchSubmitted: buyer submits return dispatch
    ReturnDispatchSubmitted --> ReturnReceiptConfirmed: seller confirms return PIN
    ReturnRequired --> ReturnOverdue: deadline passes
    ReturnOverdue --> ReturnEscalated: auto-escalation
```

Seller condition disputes do not add a state transition; `SellerDisputedCondition` is set to `true` from `ReturnDispatchSubmitted` or `ReturnReceiptConfirmed`.

| Status | Value | Meaning |
|---|---:|---|
| `ReturnRequired` | 0 | Return record created; buyer must dispatch the item back. |
| `ReturnDispatchSubmitted` | 1 | Buyer submitted return rider details and photo. |
| `ReturnReceiptConfirmed` | 2 | Seller confirmed receipt with the return PIN. |
| `ReturnOverdue` | 3 | Return deadline passed. |
| `ReturnEscalated` | 4 | Overdue return escalated for admin review. |

With `AutoReverseOnReturnOverdue = false`, the deadline service immediately escalates overdue returns, so `ReturnOverdue` is usually transient.

---

## 5. Data Model

### 5.1 `DeliveryRecord`

Key fields:

| Field | Purpose |
|---|---|
| `TransactionId` | One delivery per transaction. |
| `Amount` | Amount captured at delivery-record creation. |
| `Status` | Delivery state. |
| `DispatchType` | `InformalRider`, `BusPark`, or `FormalCourier`. |
| `RiderOrBusName`, `RiderOrBusPhone` | Rider/bus identity; phone is the ANI binding target. |
| `PickupStationName`, `PickupStationAddress` | Optional pickup details. |
| `FormalCourierName`, `FormalCourierTrackingCode` | Formal courier details. |
| `DeliveryPin` | Legacy 6-digit PIN. |
| `FullCodeHash` | SHA-256 of the full 12-digit split code. Never projected. |
| `SellerPin` | Seller's 6-digit half, plaintext. |
| `BuyerPin` | Buyer's 6-digit half, plaintext. |
| `IvrCodeIssuedAt` | Split-code issue timestamp; drives TTL. |
| `DispatchCallSid`, `DeliveryCallSid` | Provider call identifiers. |
| `DispatchCallRecordingUrl`, `DeliveryCallRecordingUrl` | Stored recording URLs. |
| `DispatchConfirmedAt` | Dispatch-code verification timestamp. |
| `LockedReason` | Reason for lockout. |
| `HandoffPhotoUrl`, `HandoffPhotoTakenAt` | Mandatory handoff evidence. |
| `DispatchedAt` | When the seller submitted dispatch. |
| `ConfirmedAt` | When delivery was confirmed. |
| `StillWaitingPings` | JSON array of still-waiting timestamps. |
| `InformalAcknowledged`, `InformalAcknowledgedAt` | Informal-dispatch acknowledgement. |
| `WarningDisplayed`, `WarningDisplayedAt` | Anti-phishing warning evidence. |
| `FlaggedForReview`, `FlaggedReviewReason` | Manual-review flag. |
| `DispatchAttemptCount`, `DeliveryAttemptCount` | IVR attempt counts. |
| `PinAttemptCount` | In-app/legacy PIN attempt count. |
| `ReissueCount`, `ReissuedFromId` | Reissue tracking. |

Constants:

| Constant | Value |
|---|---:|
| `MaxIvAttempts` | 3 |
| `MaxReissues` | 2 |
| `MaxLegacyPinAttempts` | 5 |

### 5.2 `ReturnRecord`

| Field | Purpose |
|---|---|
| `TransactionId` | One return per transaction. |
| `DisputeId` | Linked dispute. |
| `FaultParty` | `SellerFault`, `BuyerRemorse`, `Indeterminate`. |
| `CostResponsibility` | `Seller`, `Buyer`, `Split`. |
| `ReturnDeadline` | Deadline for buyer return dispatch. |
| `RiderOrBusName`, `RiderOrBusPhone` | Return rider identity. |
| `PickupStationName` | Optional pickup station. |
| `ReturnPin` | Plaintext 6-digit PIN used by the seller to confirm receipt. |
| `HandoffPhotoUrl`, `HandoffPhotoTakenAt` | Mandatory return photo. |
| `DispatchedAt`, `ConfirmedAt` | Return timestamps. |
| `SellerDisputedCondition` | Seller disputed the returned item's condition. |
| `WarningDisplayed`, `WarningDisplayedAt` | Anti-phishing warning evidence. |

`ReturnRecord.ConfirmReturnReceipt` only records receipt. It does not call a refund service.

### 5.3 `IvrCallLog`

Tracks:

- delivery record;
- leg: `Dispatch` or `Delivery`;
- direction: `Outbound` or `Inbound`;
- result: `Match`, `Mismatch`, `NoAnswer`, `Dropped`, `Timeout`;
- provider call SID;
- caller/callee numbers;
- disclosure-played flag;
- recording URL;
- DTMF digits entered;
- duration.

The class is described as append-only, but `UpdateResult` and `UpdateIvrCallLogAsync` update result, duration, recording, and DTMF fields. Treat it as an evidence table that is updated as call callbacks arrive, not as strictly immutable.

### 5.4 Split-code schema

Migration `20260806001114_WidenDeliverySplitCodes` and the entity define:

- `SellerPin`: `character varying(6)`
- `BuyerPin`: `character varying(6)`

The startup bootstrap still declares `character varying(4)` in `Program.cs`, but migrations run first and the bootstrap uses `IF NOT EXISTS`; the stale bootstrap declaration has no effect on a migrated database.

---

## 6. Split Code

### 6.1 Format

- 12 decimal digits.
- Seller half: first 6 digits.
- Buyer half: last 6 digits.
- Full-code SHA-256 stored in `FullCodeHash`.
- `PinSplitService.GenerateCode()` generates 12 digits.
- `DeliveryService.GeneratePin()` uses `RandomNumberGenerator.GetInt32(0, 1_000_000)` and formats to 6 digits.
- Legacy PIN generation uses rejection sampling and is not modulo-biased.

### 6.2 Fixed test codes

Fixed codes require **both**:

1. the active IVR gateway is `MockIvrGateway`; and
2. `Delivery:UseFixedTestCodes` is `true`.

When both are true:

- seller half = `111111`;
- buyer half = `111111`;
- legacy `DeliveryPin` = `111111`;
- return PIN = `111111`.

The double gate prevents a real provider or production wiring from silently producing predictable codes.

`appsettings.Development.json` enables fixed test codes. Production and staging do not.

### 6.3 TTL and reissue

- `Delivery:DispatchCodeTtlMinutes` defaults to 60.
- Reopening the form within TTL returns the existing seller half.
- Reopening after TTL replaces the split through `TryReissueExpiredDispatchSplit`.
- Expired-form replacement charges the reissue cap.
- Locked-delivery reissue also uses `TryReissue`.

`TryReissue` behavior:

- allowed only from `DispatchLocked` or `DeliveryLocked`;
- fails if `ReissueCount >= 2`;
- increments `ReissueCount`;
- sets `ReissuedFromId`;
- resets dispatch and delivery attempt counts;
- clears call SIDs;
- clears the split;
- clears `LockedReason`;
- clears `FlaggedForReview` and `FlaggedReviewReason`;
- sets status to `DispatchPinIssued`.

### 6.4 Reissue response

`ReissueDeliveryResult` contains both `SellerPin` and `BuyerPin`. The service also sends each party their own half by notification. Returning both halves to the calling party is a known split-disclosure risk.

Reissue notifications include the actual 6-digit half in the notification body, unlike the pre-issued-code notifications, which deliberately omit digits. Those bodies can appear in lock-screen previews.

---

## 7. Configuration

### 7.1 IVR adapter selection

The IVR gateway is selected through `ConfigDrivenAdapterSelector<IIvrGateway>`.

- Configuration prefix: `ivr`
- Default provider: `africastalking`

Provider names:

| Gateway | Provider name |
|---|---|
| `AfricaTalkingVoiceGateway` | `africastalking` |
| `TwilioVoiceGateway` | `twilio` |
| `AsteriskWebRtcGateway` | `AsteriskWebRtcGateway.ProviderName` |
| `AsteriskIvrGateway` | `asterisk` |
| `MockIvrGateway` | `mock` |

Registration:

- Web: singleton selector in `src/PayGuard.Web/Program.cs`.
- AdminApi: scoped selector in `src/PayGuard.AdminApi/Program.cs`.

Configuration key pattern:

| Key | Purpose |
|---|---|
| `{prefix}.adapter.enabled` | Global adapter enable flag. |
| `{prefix}.adapter.{name}_enabled` | Per-provider enable flag. |
| `{prefix}.adapter.{name}_priority` | Per-provider priority. |
| `{prefix}.routing_mode` | `SingleActive`, `ManualFailover`, `AutomaticFailover`, or `UserChoice`. |
| `{prefix}.active_provider` | Active provider name. |

The selector caches configuration for 30 seconds.

`AsteriskAriMonitor` replays lab ARI hangups into the IVR webhook pipeline. It is dormant unless `Asterisk:Ari:Enabled=true`.

### 7.2 Provider settings

| Provider | Keys |
|---|---|
| Africa's Talking | `AfricaTalking:ApiKey`, `AfricaTalking:Username`, `AfricaTalking:VoicePhoneNumber` |
| Twilio | `Twilio:AccountSid`, `Twilio:AuthToken`, `Twilio:FromPhoneNumber` |
| Asterisk IVR | `Asterisk:SpoolDirectory`, `Asterisk:DefaultEndpoint`, `Asterisk:EndpointOverrides`, `Asterisk:FromDisplayNumber`, `Asterisk:MaxRetries`, `Asterisk:RetryTimeSeconds`, `Asterisk:WaitTimeSeconds` |
| Asterisk ARI monitor | `Asterisk:Ari:Enabled` and related ARI settings |

### 7.3 Delivery and webhook settings

| Key | Default / behavior |
|---|---|
| `Delivery:DispatchCodeTtlMinutes` | 60 |
| `Delivery:UseFixedTestCodes` | Default false; only meaningful with mock gateway. |
| `Ivr:WebhookSecret` | Generic HMAC-SHA256 webhook secret. |
| `Ivr:PublicBaseUrl` | Public base URL used to build absolute callback URLs and signature URLs. |
| `Twilio:AuthToken` | Twilio signature verification secret. |

### 7.4 Current environment state

- `src/PayGuard.Web/appsettings.json` has no IVR, Twilio, or Asterisk section.
- `appsettings.Development.json` sets `Delivery:UseFixedTestCodes=true`.
- `appsettings.Production.json` and `appsettings.Staging.json` contain no IVR configuration.
- No `Ivr__`, `Ivr:`, `TWILIO`, `ASTERISK`, `WIFICAL`, `AT_API`, or `AFRICASTALKING` entries were found in `.env*`, docker-compose, or appsettings files.

Production deployments must supply provider configuration and webhook secrets or the IVR webhook fails closed.

### 7.5 Timing and thresholds

| Setting | Value |
|---|---:|
| DTMF timeout | 8 seconds |
| High-value threshold | 500,000 |
| Bus park grace period | 36 hours |
| Informal rider grace period | 48 hours |
| Formal courier grace period | 72 hours |
| Still-waiting extension | 24 hours |
| Overdue check interval | 1 hour |
| Return deadline check interval | 1 hour |
| Rider reputation rollup interval | 1 day, first run after 5 minutes |

---

## 8. Dispatch Flow

### 8.1 Preconditions

- Transaction exists.
- Caller is the seller.
- Transaction is `Funded`.
- Delivery is `AwaitingDispatch` or does not exist yet.
- Handoff photo is mandatory for all dispatch types (including `FormalCourier`).
- For high-value transactions (`Amount > 500,000`), clients display an advisory recommending Formal Courier with **Continue** and **Switch** actions (informal dispatch is no longer hard-blocked server-side).
- `FormalCourier` additionally requires `FormalCourierName`, `FormalCourierTrackingCode`, and supports `FormalCourierDeliveryType` (`Pickup` or `DoorDelivery`).

### 8.2 Open dispatch form

`POST /api/v1/delivery/{transactionId}/open-dispatch-form`

Behavior:

1. Validate seller ownership.
2. Require transaction `Funded`.
3. Require existing delivery status `AwaitingDispatch`, or no delivery record.
4. If an unexpired split exists, return the seller's half and the same expiry.
5. If the split is expired, replace it, increment reissue count, and return the new seller half.
6. If no split exists, mint one.
7. Notify the buyer that their half is ready.
8. Return `DispatchFormCodeResult`.

Response:

```json
{
  "sellerPin": "123456",
  "reissued": false,
  "expiresAt": "2026-11-14T12:00:00Z",
  "message": "Write these 6 digits on a slip and include the slip in the handoff photo."
}
```

The response deliberately never contains the buyer's half.

### 8.3 Submit dispatch

`POST /api/v1/delivery/{transactionId}/submit-dispatch`

Request:

```json
{
  "dispatchType": "InformalRider",
  "riderOrBusName": "Chidi Okonkwo",
  "riderOrBusPhone": "08031234567",
  "pickupStationName": "Wuse Market",
  "pickupStationAddress": "Zone 5, Wuse",
  "formalCourierName": null,
  "formalCourierTrackingCode": null,
  "handoffPhotoUrl": "https://...",
  "handoffPhotoTakenAt": "2026-11-14T09:30:00Z",
  "informalAcknowledged": true,
  "warningDisplayed": true
}
```

Behavior:

1. Validate seller ownership.
2. Require transaction `Funded`.
3. Require status `AwaitingDispatch` or no record.
4. Parse `DispatchType` case-insensitively.
5. Apply high-value courier rule.
6. Require tracking code for formal courier.
7. Require handoff photo for all dispatch types.
8. Generate legacy PIN.
9. Create or update `DeliveryRecord`.
10. Reuse the pre-minted split if present; otherwise mint one.
11. Upsert rider reputation.
12. Move transaction to `InProgress`.
13. Notify buyer.
14. Return delivery detail projected to the seller's half.

Important: the transaction moves to `InProgress` at dispatch submission, before dispatch confirmation. This appears intentional as "item is being dispatched," but the exact semantic is worth confirming if transaction-state reporting depends on it.

### 8.4 Trigger dispatch call

`POST /api/v1/delivery/{transactionId}/trigger-dispatch-call`

Behavior:

1. Check the IVR rate limiter.
2. Validate seller ownership.
3. Require delivery status `DispatchPinIssued`.
4. Require seller split.
5. Call `IIvrGateway.PlaceOutboundCallAsync` with:
   - rider phone;
   - DTMF timeout 8 seconds;
   - callback URL;
   - seller half as `announcedPin`.
6. Store the expected PIN in mock mode.
7. Move delivery to `DispatchCallInProgress`.
8. Log an IVR call log row.
9. Log estimated telephony cost.
10. Record the call in the rate limiter.
11. Return `DispatchIvrResult`.

Response:

```json
{
  "callSid": "provider-call-id",
  "riderPhone": "08031234567",
  "sellerPin": "123456",
  "dtmfTimeoutSeconds": 8
}
```

### 8.5 Verify dispatch code

There is no seller-facing in-app dispatch-code endpoint. Dispatch verification is currently performed through:

- the telephony webhook's DTMF payload; or
- `POST /api/v1/delivery/mock-enter-dtmf` in mock/test environments.

`VerifyDtmfAsync` derives the active leg from the delivery status:

| Delivery status | Expected code |
|---|---|
| `DispatchCallInProgress` | `SellerPin` |
| `DeliveryCallInProgress` | `BuyerPin` |

For the dispatch leg:

- A correct code calls `TryVerifyDispatchDtmf`, moves to `DispatchConfirmed`, and returns "Tap 'Dispatch' to send the item in transit."
- A wrong code increments `DispatchAttemptCount`.
- On the third wrong attempt, status becomes `DispatchLocked`, `LockedReason` becomes `max_attempts_exceeded:{count}`, and the record is flagged for review.
- Each wrong DTMF entry records a mismatch in the IVR rate limiter.

Important distinction:

- **IVR/DTMF attempts**: 3 attempts, then `DispatchLocked` or `DeliveryLocked`.
- **In-app delivery code attempts**: 5 attempts, then `FlaggedForReview`, but the status remains `RiderArrived`.

### 8.6 Confirm dispatch

`POST /api/v1/delivery/{transactionId}/confirm-dispatch`

- No body.
- Seller-only.
- Requires `DispatchConfirmed`.
- Calls `MarkInTransit`.
- Notifies the buyer.
- Returns delivery detail.

The current notification text still says the system will call the rider when the buyer taps **Rider is Here**. That text is stale relative to the inbound-rider flow.

---

## 9. Delivery Flow

### 9.1 Rider Arrived

`POST /api/v1/delivery/{transactionId}/rider-is-here`

Behavior:

1. Validate buyer ownership.
2. Require a delivery record in `InTransit` (rejected for `FormalCourier`, which uses `Package Received` directly).
3. Require `BuyerPin` to be present.
4. Check IVR rate limit (`IvrRateLimiter`), place an outbound IVR call to `RiderOrBusPhone` announcing `BuyerPin`, and record `DeliveryCallSid` (`RiderArrived`).
5. Log `IvrCallLog` (`Delivery`, `Outbound`) and telephony cost.
6. Notify seller with `delivery.rider_arrived`.
7. Return `{ callSid: "...", riderPhone: "..." }`.

### 9.2 Inbound rider call

The rider dials the handoff number. The provider sends an unknown-SID webhook. The controller distinguishes inbound rider calls by the fact that the call SID is not already attached to a delivery.

The controller calls `HandleInboundRiderCallAsync`:

1. Reject missing call SID.
2. Normalize the caller number to digits only.
3. Reject a caller with no number.
4. Load all `DeliveryCallInProgress` deliveries.
5. Compare normalized caller number to normalized `RiderOrBusPhone` digit-for-digit.
6. On match:
   - call `RecordRiderArrival`;
   - move to `RiderArrived`;
   - record the inbound call SID;
   - add an IVR call log;
   - return the buyer's half.
7. If no armed delivery matches, search `RiderArrived` deliveries for a redial:
   - on match, log a re-announcement call and return the buyer's half;
   - do not change status.
8. If nothing matches, return the same generic rejection used for every failure mode.

Generic rejection message:

```text
This number is not recognised for a delivery handoff. Please contact the buyer.
```

Security properties:

- A number that matches nothing, a number with no armed delivery, and a callback with no number all return the same response.
- The differences are separated in logs, not in the HTTP response.
- National/international formats are deliberately not reconciled. A caller reporting `0801...` and a stored `+234801...` compare unequal. This rejects a legitimate rider rather than risking binding to the wrong SIM.
- `RecordRiderArrival` requires a nonblank call SID.

On a bound inbound call, the webhook sets:

```text
X-Payguard-Announced-Code: <buyer half>
```

The Asterisk dialplan reads this header and announces the buyer's half.

### 9.3 Verify delivery code

`POST /api/v1/delivery/{transactionId}/verify-delivery-code`

Request:

```json
{ "code": "654321" }
```

Behavior:

1. Validate buyer ownership.
2. Require delivery record.
3. Require `CanConfirmDeliveryNow`, which is only `RiderArrived`.
4. Call `TryConfirmDelivery`.
5. Accept either:
   - the 6-digit `BuyerPin`;
   - the legacy 6-digit `DeliveryPin`.
6. On success, move to `DeliveryConfirmed`.
7. On failure, increment `PinAttemptCount`.
8. At 5 failed attempts, set `FlaggedForReview`; status remains `RiderArrived`.
9. Return `DtmfVerificationResult`.

Success message:

```text
✓ Code verified! Tap 'Package Received' to complete the delivery.
```

### 9.4 Confirm delivery / Package Received

`POST /api/v1/delivery/{transactionId}/confirm-delivery`

The public endpoint enforces the two-step flow:

- request body must be present;
- `pin` may be blank or whitespace;
- `pin` must not be non-empty.

Rejected example:

```json
{ "pin": "654321" }
```

Accepted example:

```json
{ "pin": "" }
```

Behavior:

1. Validate buyer ownership.
2. Require delivery record.
3. If status is `DeliveryConfirmed`, skip PIN verification and complete delivery.
4. If status is not `DeliveryConfirmed`, legacy fallback requires `CanConfirmDeliveryNow` and verifies `DeliveryPin` inline.
5. The public controller blocks the legacy fallback by rejecting non-empty PINs.
6. On completion, `transaction.MarkDelivered()` is called.
7. The delivery record remains `DeliveryConfirmed`; only the transaction moves to `Delivered`.
8. Seller is notified.
9. Delivery detail is returned.

The legacy one-shot path remains available to internal service callers but is disabled at the public HTTP boundary.

---

## 10. Returns

### 10.1 Lifecycle

1. A return record is created as `ReturnRequired`.
   - `InitiateReturnAsync` exists but is internal; it has no direct controller endpoint.
2. Buyer submits return dispatch:
   - requires `ReturnRequired`;
   - requires rider name, rider phone, and handoff photo;
   - generates a return PIN;
   - moves to `ReturnDispatchSubmitted`;
   - notifies seller with the return PIN.
3. Seller confirms receipt:
   - requires `ReturnDispatchSubmitted`;
   - compares the supplied PIN to `ReturnRecord.ReturnPin` in plaintext;
   - moves to `ReturnReceiptConfirmed`.
4. Seller may dispute returned-item condition:
   - allowed from `ReturnDispatchSubmitted` or `ReturnReceiptConfirmed`;
   - sets `SellerDisputedCondition = true`;
   - does not change return status.

### 10.2 No automatic refund

`ConfirmReturnReceiptByPinAsync` does not call a refund service. `ReturnRecord` comments say confirmation "finalizes the refund," but no refund is performed in that method. Refund and release remain separate admin actions.

### 10.3 Return deadline

`ReturnDeadlineCheckService`:

- runs hourly;
- loads returns past `ReturnDeadline`;
- marks them overdue;
- because `AutoReverseOnReturnOverdue = false`, immediately escalates them to admin review;
- does not auto-release funds to the seller in the current configuration.

### 10.4 Return access gap

`GET /api/v1/delivery/{transactionId}/return` calls `GetReturnByTransactionAsync` without caller scoping. Any authenticated user who knows the transaction ID can read the return record. `ReturnRecordResult` does not expose `ReturnPin`, but it does expose rider phone and status.

### 10.5 Return PIN gap

Return PIN confirmation has no attempt counter or lockout. It relies on the global API rate limit. The PIN is also stored in plaintext.

---

## 11. API Reference

Base route: `/api/v1/delivery` (controller route is `api/[controller]`; routing is case-insensitive).

All endpoints under `/api/v1/delivery` require authentication. Most use the `Global` rate limit; `mock-enter-dtmf` uses `DtmfMock`. The telephony webhook is outside this base route and anonymous, with signature authentication.

### 11.1 Commands

| Method | Path | Caller | Body | Result |
|---|---|---|---|---|
| `POST` | `/api/v1/delivery/{transactionId}/open-dispatch-form` | Seller | None | `DispatchFormCodeResult` |
| `POST` | `/api/v1/delivery/{transactionId}/submit-dispatch` | Seller | `SubmitDispatchRequest` | `DeliveryRecordDetailResult` |
| `POST` | `/api/v1/delivery/{transactionId}/trigger-dispatch-call` | Seller | None | `DispatchIvrResult` |
| `POST` | `/api/v1/delivery/{transactionId}/verify-dispatch-code` | Seller | `VerifyDeliveryCodeRequest` | `DtmfVerificationResult` |
| `POST` | `/api/v1/delivery/{transactionId}/confirm-dispatch` | Seller | None | `DeliveryRecordDetailResult` |
| `POST` | `/api/v1/delivery/{transactionId}/rider-is-here` | Buyer | None | `DeliveryIvrInitResult` |
| `POST` | `/api/v1/delivery/{transactionId}/verify-delivery-code` | Buyer | `VerifyDeliveryCodeRequest` | `DtmfVerificationResult` |
| `POST` | `/api/v1/delivery/{transactionId}/inspection-photos` | Buyer | `SubmitInspectionPhotosRequest` | `DeliveryRecordDetailResult` |
| `POST` | `/api/v1/delivery/{transactionId}/still-waiting` | Buyer | None | `DeliveryRecordDetailResult` |
| `POST` | `/api/v1/delivery/{transactionId}/confirm-delivery` | Buyer | `ConfirmDeliveryPinRequest` with blank PIN | `DeliveryRecordDetailResult` |
| `POST` | `/api/v1/delivery/{transactionId}/reissue-delivery` | Buyer or seller | None | `ReissueDeliveryResult` |
| `POST` | `/api/v1/delivery/{transactionId}/log-warning-displayed` | Buyer or seller | `LogWarningDisplayedRequest` | `DeliveryRecordDetailResult` |
| `POST` | `/api/v1/delivery/{transactionId}/submit-return` | Buyer | `SubmitReturnDispatchRequest` | `ReturnRecordResult` |
| `POST` | `/api/v1/delivery/{transactionId}/confirm-return` | Seller | `ConfirmReturnPinRequest` | `ReturnRecordResult` |
| `POST` | `/api/v1/delivery/{transactionId}/dispute-return` | Seller | None | `ReturnRecordResult` |
| `POST` | `/api/v1/delivery/mock-enter-dtmf` | Authenticated + mock gate | `MockDtmfEntryRequest` | `DtmfVerificationResult` |

### 11.2 Queries

| Method | Path | Caller | Behavior |
|---|---|---|---|
| `GET` | `/api/v1/delivery/{transactionId}/delivery` | Seller or buyer | Party-scoped delivery detail; `204` for non-party or no record. |
| `GET` | `/api/v1/delivery/{transactionId}/return` | Any authenticated user | Return record; no party scoping. |

### 11.3 Request DTOs

```csharp
public record SubmitDispatchRequest(
    string DispatchType,
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string? PickupStationAddress,
    string? FormalCourierName,
    string? FormalCourierTrackingCode,
    string? HandoffPhotoUrl,
    DateTime? HandoffPhotoTakenAt,
    bool InformalAcknowledged = false,
    bool WarningDisplayed = false,
    string? FormalCourierDeliveryType = null);

public record ConfirmDeliveryPinRequest(string Pin);

public record ConfirmDispatchRequest();

public record VerifyDeliveryCodeRequest(
    string Code,
    bool CompleteDeliveryOnMatch = false);

public record SubmitInspectionPhotosRequest(
    string? BeforeOpeningPhotoUrl,
    string? AfterOpeningPhotoUrl,
    bool Agreed = true);

public record SubmitReturnDispatchRequest(
    string RiderOrBusName,
    string RiderOrBusPhone,
    string? PickupStationName,
    string HandoffPhotoUrl,
    DateTime HandoffPhotoTakenAt,
    bool WarningDisplayed = false);

public record ConfirmReturnPinRequest(string Pin);

public record LogWarningDisplayedRequest(string WarningType);

public record MockDtmfEntryRequest(
    string CallSid,
    string DtmfDigits,
    bool IsDispatchLeg = true);
```

### 11.4 Result DTOs

```csharp
public record DispatchFormCodeResult(
    string SellerPin,
    bool Reissued,
    DateTime ExpiresAt,
    string Message);

public record DispatchIvrResult(
    string CallSid,
    string RiderPhone,
    string SellerPin,
    int DtmfTimeoutSeconds);

public record DeliveryIvrInitResult(
    string CallSid,
    string RiderPhone);

public record DtmfVerificationResult(
    bool IsMatch,
    bool IsDeliveryLocked,
    string Message,
    int AttemptsRemaining);

public record ReissueDeliveryResult(
    bool Success,
    string? SellerPin,
    string? BuyerPin,
    string Message);
```

`DeliveryRecordDetailResult` is party-scoped. It never contains `FullCodeHash`. Seller scope exposes only `SellerPin`; buyer scope exposes only `BuyerPin`; admin scope exposes both.

---

## 12. IVR Webhook

### 12.1 Route

```text
POST /api/delivery/ivr-webhook
```

- Route is unversioned and must remain stable because it is configured in external telephony providers.
- `VersionPrefixConvention` excludes `IvrWebhook`.
- Controller is `[AllowAnonymous]` because telephony providers cannot present a JWT.
- Controller is `[SkipSanitization]`.
- Rate limit: `Webhook`, 100 requests per minute.

### 12.2 Signature verification

The controller fails closed:

- If a Twilio signature header is present, `Twilio:AuthToken` must be configured and the signature must verify.
- Otherwise, `Ivr:WebhookSecret` must be configured and the generic `X-Payguard-Signature` HMAC-SHA256 must verify.
- If neither secret is configured, return `503`.
- Missing signature returns `400`.
- Invalid signature returns `400`.

`Ivr:PublicBaseUrl` is preferred when reconstructing the absolute URL Twilio signed. Without it, the controller uses the request scheme and host.

### 12.3 Processing order

1. Read raw body.
2. Verify signature.
3. Parse payload.
4. If digits are present, call `VerifyDtmfAsync` with `IsDispatchLeg: false`.
5. Call `ProcessIvrWebhookAsync` for recording/duration/outcome.
6. If the call SID is unknown, treat it as a possible inbound rider call.
7. If bound, set `X-Payguard-Announced-Code` to the buyer half.
8. If not bound, acknowledge with `200` and `status=ignored`, so providers stop retrying.

DTMF verification deliberately ignores the caller-supplied leg flag. The delivery status decides which half is expected.

### 12.4 Unknown call SIDs

An unknown call SID is the signal that the call was not placed by PayGuard, which means it is likely the rider dialing the handoff number. This is the only branch that performs the ANI binding.

The unknown-SID test is security-critical. Testing for "has a caller number" instead would be wrong on the dispatch leg, where the caller is the same rider's number.

### 12.5 Provider behavior and gaps

| Provider | Outbound dispatch behavior | Notes |
|---|---|---|
| Mock | No real call; expected PIN stored by call SID. | Use `/mock-enter-dtmf` to simulate. |
| Twilio | Builds TwiML with `<Gather input="dtmf" numDigits="6">`, announces the seller half, and prompts for keypad entry. | The Twilio path is keypad/DTMF-oriented. |
| Africa's Talking | Posts to `/version1/voice/call` with callback URL. | No TwiML/Gather is built in this gateway; the provider-side IVR app is responsible for DTMF/announcement. |
| Asterisk IVR | Writes an atomic `.call` file to the outgoing spool. | The dialplan announces the 6-digit code; comments say the code is entered in the app, not the keypad. |
| Asterisk ARI monitor | Replays hangups into the webhook. | Requires `Asterisk:Ari:Enabled=true`. |

The repository contains two incompatible descriptions:

- Twilio's implementation explicitly prompts for keypad DTMF.
- Several comments and the Asterisk dialplan describe announce-only calls with in-app entry.

There is no seller-facing in-app dispatch-code endpoint. Dispatch confirmation therefore depends on the active provider's DTMF/IVR app path. This is a deployment-level ambiguity that must be resolved before treating the dispatch leg as provider-independent.

There is also an inbound announcement gap: the Asterisk path reads `X-Payguard-Announced-Code` from the webhook response, but Twilio's `<Gather action>` expects TwiML. The webhook returns JSON, not TwiML, so the Twilio inbound handoff is not wired to speak the buyer's code.

---

## 13. Background Services

### 13.1 `DeliveryOverdueCheckService`

- Runs hourly.
- Scans `DispatchSubmitted`, `DispatchPinIssued`, `DispatchConfirmed`, and `InTransit`.
- Uses `DispatchedAt` and the dispatch-type grace period.
- Skips if the most recent still-waiting ping is within 24 hours.
- Skips if the transaction is `Disputed`.
- Calls `MarkOverdue`.

### 13.2 `ReturnDeadlineCheckService`

- Runs hourly.
- Loads returns past deadline.
- `AutoReverseOnReturnOverdue = false`.
- Marks overdue and immediately escalates to admin review.
- No automatic fund release in the current configuration.

### 13.3 `RiderReputationRollupService`

- Starts after 5 minutes.
- Runs daily.
- Intended to recompute disputed delivery counts per rider.
- Current implementation only calls `Touch()` and updates each rider record.
- It does not recompute disputed counts. The XML summary describes a rollup that is not implemented.

### 13.4 `IvrRecordingCleanupService`

Handles recording lifecycle cleanup. See the service source for retention details.

---

## 14. Admin and UI Surfaces

### 14.1 Admin API

| Endpoint | Permission | Behavior |
|---|---|---|
| `GET /api/v1/admin/transactions/{id}/delivery` | `Transactions.View` | Returns delivery detail with both PIN halves. |
| `POST /api/v1/admin/transactions/{id}/still-waiting` | `Transactions.Ping` | Intended to ping on buyer's behalf. |
| `POST /api/v1/admin/transactions/{id}/refund` | `Transactions.Refund` | Admin refund. |
| `POST /api/v1/admin/transactions/{id}/release` | `Transactions.Release` | Admin release. |

Admin delivery detail is one of the two deliberate exceptions to party-scoped PIN projection.

**Known admin bug:** the still-waiting endpoint passes the admin's user ID as `BuyerId` to `PingStillWaitingAsync`, but the service requires the caller to be the transaction buyer. For a normal admin who is not the buyer, this endpoint fails with "Only the buyer can ping still-waiting."

### 14.2 Customer UI

Current UI state:

- Seller sees a Dispatch Code card and enters/records their half.
- Buyer sees a Delivery Code card after rider arrival.
- Buyer has a **Rider is Here** action.
- Buyer should see **Package Received** only after code verification.

Known UI gaps:

| ID | Gap |
|---|---|
| `DD-17` | Client auto-chaining defeats the two-step flow. Mobile buyer auto-confirms at `TransactionDetailScreen.tsx:435`; mobile seller auto-confirms at `:491`; web has both auto-chain and explicit-press paths. `canConfirmDelivery` is unused on web. |
| `DD-18` | Two divergent mobile dispatch forms. The list modal never places the handoff call; high-value lockout only exists in the detail form; pickup-station fields only exist in the list form. |
| `DD-19` | **Still Waiting** has no elapsed-time gate, no visible extension, and disappears after use. Grace periods are not consulted by the client gate. |

### 14.3 Status colors and labels

Brand mappings:

| Status group | Color |
|---|---|
| Cancelled, Rejected, Expired, Overdue | Red `#f87171` |
| Funded, Dispatched | Blue `#60a5fa`; gold in admin |
| AwaitingDispatch, Incomplete | Gray |
| Disputes | Pink `#f472b6` |

Labels:

- `AwaitingFunding` → `Pending`
- `DispatchSubmitted` → `Dispatched`
- `UnderReview` → `Under Review`

IVR-specific states may not have explicit branded mappings.

### 14.4 Admin Web

The live Admin Portal is React in `src/PayGuard.AdminWeb`, built to `src/PayGuard.AdminApi/wwwroot/admin-react`, and served at `/admin`.

`docs/ui/ADMIN_UI_IMPLEMENTATION.md` describes the retired vanilla admin SPA. The old `admin.js`, `admin.css`, and `admin-adapters.js` are not served and must not be restored.

---

## 15. Security and Abuse Controls

### 15.1 Code secrecy

- The full 12-digit value is not stored; its SHA-256 is stored in `FullCodeHash`.
- The separate seller and buyer halves, legacy `DeliveryPin`, and `ReturnPin` are stored in plaintext.
- Customer delivery detail is party-scoped.
- Non-party requests return `204`, indistinguishable from "no delivery record."
- Admin detail is the deliberate both-halves exception.

### 15.2 Reissue risk

`ReissueDeliveryResult` returns both halves to the caller. The caller may be either buyer or seller. This discloses the other party's half.

### 15.3 Return risks

- `ReturnPin` is plaintext.
- The return dispatch notification includes the plaintext return PIN in its body.
- Return confirmation has no attempt cap.
- `GET /return` is unscoped by party.
- Return receipt does not trigger a refund.

### 15.4 ANI binding

- Inbound rider calls are matched against the declared rider phone.
- Formatting is stripped; national/international forms are not reconciled.
- Missing caller number is rejected.
- Rejection responses are deliberately generic.
- Race on double arrival is rejected rather than double-announced.

### 15.5 Webhook

- Fails closed without a secret.
- Supports Twilio signature and generic HMAC-SHA256.
- Unknown SIDs are acknowledged with `200` to stop provider retries.
- DTMF leg is derived from delivery status, not from the caller.
- Rate limited at 100 requests per minute.

### 15.6 IVR rate limiter

| Window | Trigger |
|---|---|
| Per minute | `MismatchCount >= 5` |
| Per hour | `CallCount >= 20` and mismatch rate `> 10%` |

When triggered, new IVR calls are rejected with a generic capacity/activity message.

### 15.7 Anti-phishing evidence

`log-warning-displayed` records that a warning was shown on a dispatch or delivery code screen. It is available to both buyer and seller and sets `WarningDisplayed`/`WarningDisplayedAt` once.

### 15.8 Mock DTMF endpoint

`POST /api/v1/delivery/mock-enter-dtmf`:

- requires authentication;
- is gated by `[MockOnly]`;
- is limited to 30 requests per minute;
- must not be exposed in production without mock gating;
- accepts `IsDispatchLeg`, but `VerifyDtmfAsync` ignores it and derives the leg from delivery status.

### 15.9 Penetration-test controls

Documented controls include:

- `BIZ-07`: release without delivery is rejected.
- `BIZ-08`: delivery code bypass requires two-step completion.
- `MOB-03`: certificate-pinning status is contradictory across security documents.

---

## 16. Test and Verification Runbook

### 16.1 Prerequisites

- Runtime stack running: web, admin API, Postgres, Redis, RabbitMQ, MinIO, ImmuDB, ImmuGuard, audit worker, mailpit.
- `Delivery:UseFixedTestCodes=true`.
- Active IVR gateway is `MockIvrGateway`.

Start at `RC-1` in `docs/RUNTIME_CHECKS.md` for live-stack verification.

### 16.2 Fixed test values

| Value | Code |
|---|---|
| Seller half | `111111` |
| Buyer half | `111111` |
| Legacy delivery PIN | `111111` |
| Return PIN | `111111` |

### 16.3 Mock riders

| Name | Phone | Vehicle |
|---|---|---|
| Chidi Okonkwo | `08031234567` | Motorcycle |
| Fatima Bello | `08041234568` | Bicycle |
| Emeka Nwosu | `08051234569` | Motorcycle |
| Aisha Mohammed | `08061234560` | Car |
| Tunde Balagun | `08071234561` | Motorcycle |

### 16.4 Happy-path check

1. Fund a transaction.
2. Seller opens the dispatch form; confirm seller half.
3. Seller submits dispatch with a handoff photo.
4. Seller triggers the dispatch call; capture `callSid`.
5. Post `mock-enter-dtmf` with `callSid`, `dtmfDigits=111111`, `isDispatchLeg=true`.
6. Confirm response says code verified and delivery is `DispatchConfirmed`.
7. Seller calls `confirm-dispatch`; delivery becomes `InTransit`.
8. Buyer calls `rider-is-here`; delivery becomes `DeliveryCallInProgress`.
9. Simulate inbound rider call through a signed webhook or integration test with the declared rider phone.
10. Confirm delivery becomes `RiderArrived` and buyer half is returned.
11. Buyer calls `verify-delivery-code` with `111111`; delivery becomes `DeliveryConfirmed`.
12. Buyer calls `confirm-delivery` with `{ "pin": "" }`; transaction becomes `Delivered`.

### 16.5 Negative checks

- Seller cannot open dispatch form for another seller's transaction.
- Buyer cannot open the seller dispatch form.
- `submit-dispatch` rejects missing photo.
- High-value transaction rejects non-`FormalCourier`.
- `confirm-dispatch` rejects before dispatch code verification.
- `rider-is-here` cannot unlock code entry by itself.
- `verify-delivery-code` rejects before `RiderArrived`.
- `confirm-delivery` rejects non-empty PIN.
- `confirm-delivery` rejects `null` body.
- Third DTMF dispatch failure locks dispatch.
- Fifth in-app delivery code failure flags for review.
- Reissue fails after two reissues.
- Return confirmation with wrong PIN fails.
- Overdue return escalates rather than auto-refunding.

---

## 17. Known Gaps and Source Discrepancies

### 17.1 Implementation gaps

| Gap | Impact |
|---|---|
| Reissue returns both PIN halves | Split-code disclosure to the requesting party. |
| Reissue exhaustion does not actually escalate | Service returns "escalated for review" but does not create/flag an escalation. |
| Reissuing `DeliveryLocked` resets to `DispatchPinIssued` | The entire dispatch leg must be repeated. |
| Admin still-waiting passes admin ID as buyer ID | Admin ping fails for non-buyer admins. |
| Return PIN has no attempt cap | Return receipt PIN can be attacked within the global rate limit. |
| Return endpoint is unscoped | Any authenticated user can read a return by transaction ID. |
| Return receipt does not refund | UI/support must not treat confirmation as fund release. |
| Rider reputation rollup is a no-op | Disputed counts are not recomputed by the daily job. |
| `IvrCallLog` is not append-only | Updates contradict the documented evidence model. |
| Stale dispatch/delivery notification text | Messages say the system will call the rider; current delivery leg is inbound. |
| Twilio inbound announcement mismatch | Twilio expects TwiML; webhook returns JSON and a header intended for Asterisk. |
| Provider-dependent dispatch verification | No seller-facing in-app dispatch-code endpoint; Twilio uses keypad DTMF while Asterisk comments describe announce-only/in-app entry. |

### 17.2 Stale or contradictory documents

| Source | Discrepancy |
|---|---|
| `docs/operations/PAYGUARD_MASTER_REFERENCE.md` §13 | Says the delivery leg uses an outbound call; current model is inbound rider call. |
| Same §13 | Says seller enters dispatch code in the app; no seller-facing dispatch-code endpoint exists. |
| DEC-6 | Says verification is in-app on both legs; dispatch still uses DTMF. |
| `DeliveryService.cs` comments | Describe an outbound "Rider is Here" call; actual delivery leg is inbound. |
| `DeliveryRecord.cs` comments | Some still describe outbound delivery calls or legacy state windows. |
| `PinSplitService.cs` comments | Say both legs are entered in the app; dispatch is DTMF-dependent. |
| `docs/Support/PAYGUARD_SUPPORT_PLAYBOOK.md` §9 | Describes legacy single delivery PIN, simplified statuses, and 3 attempts; legacy PIN attempts are 5, IVR attempts are 3, status names differ. |
| `docs/api/PAYGARD_COMPLETE_REFERENCE.md` | Omits delivery endpoints. |
| `Screen_Flow.yaml` | Labels `trigger-dispatch-call` as buyer/`DISPATCHED`; code restricts it to seller and `DispatchPinIssued`. |
| `ReturnRecord.cs` comments | Say receipt confirmation finalizes refund; it does not. |
| `DispatchPinIssued` enum comment | Says "8-digit PIN split"; actual split is 12 digits, 6 per half. |
| `DeliveryLocked` enum comment | Says "Rider entered correct buyer PIN — delivery confirmed"; actual meaning is locked after failed attempts. |
| Twilio vs Asterisk comments | Twilio prompts for keypad DTMF; Asterisk/comments describe announce-only with in-app entry. |

### 17.3 Open questions

1. Is `SubmitDispatchAsync` moving the transaction to `InProgress` at dispatch submission intentional, or should that happen at `confirm-dispatch`?
2. Which dispatch verification model is authoritative: keypad DTMF or in-app entry?
3. Should reissuing a `DeliveryLocked` delivery preserve the delivery leg instead of restarting at `DispatchPinIssued`?
4. Should reissue exhaustion persist an escalation/flag rather than only returning a message?
5. Should `RiderReputationRollupService` recompute disputed counts, or be removed as a no-op?
6. Should `GET /return` be party-scoped?
7. Should return PIN attempts be counted and locked?
8. Should admin still-waiting use a buyer-on-behalf command instead of passing the admin ID as buyer?

---

## 18. Source Map

Primary implementation:

| Area | Source |
|---|---|
| Delivery HTTP API | `src/PayGuard.Web/Controllers/DeliveryController.cs` |
| IVR webhook | `src/PayGuard.Web/Controllers/IvrWebhookController.cs` |
| Request DTOs | `src/PayGuard.Web/DTOs/DeliveryRequests.cs` |
| Delivery orchestration | `src/PayGuard.Escrow/Infrastructure/DeliveryService.cs` |
| Delivery domain | `src/PayGuard.Escrow/Domain/DeliveryRecord.cs` |
| Return domain | `src/PayGuard.Escrow/Domain/ReturnRecord.cs` |
| IVR call log and rate counter | `src/PayGuard.Escrow/Domain/IvrCallLog.cs` |
| IVR rate limiter | `src/PayGuard.Escrow/Services/IvrRateLimiter.cs` |
| Split code generation | `src/PayGuard.Escrow/Services/PinSplitService.cs` |
| Application DTOs | `src/PayGuard.Escrow/Application/DTOs.cs` |
| Shared enums | `src/PayGuard.Shared/Enums/EscrowEnums.cs` |
| Web registration/config | `src/PayGuard.Web/Program.cs` |
| AdminApi registration/config | `src/PayGuard.AdminApi/Program.cs` |
| Split-code migration | `src/PayGuard.Escrow/Migrations/20260806001114_WidenDeliverySplitCodes.cs` |
| Provider gateways | `src/PayGuard.Escrow/Services/IvrGateway.cs` (mock), `AfricaTalkingVoiceGateway.cs`, `TwilioVoiceGateway.cs`, `AsteriskIvrGateway.cs`, `AsteriskWebRtcGateway.cs` |
| Overdue checks | `src/PayGuard.Escrow/Infrastructure/{DeliveryOverdueCheckService,ReturnDeadlineCheckService,RiderReputationRollupService}.cs` |
| IVR recording cleanup | `src/PayGuard.Escrow/Infrastructure/IvrRecordingCleanupService.cs` |
| Admin endpoints | `src/PayGuard.AdminApi/Controllers/AdminController.cs` |
| Admin adapter UI/API | `src/PayGuard.AdminApi/Controllers/AdapterController.cs`, `src/PayGuard.AdminWeb` |

Authoritative or historical specifications:

| Document | Use |
|---|---|
| `docs/System_Specs/Implemented/Dispatch Architecture.txt` | DEC-5, DEC-6, IVR architecture, amended verification flow. |
| `docs/System_Specs/Implemented/delivery_and _return_flow.txt` | Original delivery/return data model and lifecycle. |
| `docs/ui/DELIVERY_DISPATCH_PROGRESS.md` | 14/31 implementation tracker. |
| `docs/ui/DELIVERY_DISPATCH_SPRINT_PLAN.md` | Task/subtask plan; draft pending sign-off. |
| `docs/ui/DELIVERY_DISPATCH_UI_AUDIT.md` | UI conformance, `DD-06`, `DD-17`–`DD-19`. |
| `docs/RUNTIME_CHECKS.md` | Live-stack verification, starting at `RC-1`. |
| `docs/operations/PAYGUARD_MASTER_REFERENCE.md` | Transaction/delivery/return states and IVR architecture; §13 has stale delivery-leg text. |
| `docs/Support/PAYGUARD_SUPPORT_PLAYBOOK.md` | Support tracking and rider reputation; §9 is stale/simplified. |
| `docs/api/PAYGARD_COMPLETE_REFERENCE.md` | API overview; omits delivery. |
| `docs/api/swagger-spec.json` | Authoritative endpoint/DTO schema snapshot. |
| `docs/credential-reference.md` | Mock riders and test codes. |
| `docs/product/PRODUCT.md` | Product requirements. |
| `docs/product/Screen_Flow.yaml` | Screen/API mapping; dispatch-call role label is stale. |
| `docs/history/missing.md` | Implementation status and IVR schema notes. |
| `docs/ui/MOBILE_UI_IMPLEMENTATION.md` | Mobile delivery cards and payout formula. |
| `docs/ui/WEB_UI_AUDIT.md` | Web delivery-adjacent findings. |
| `docs/ui/ADMIN_UI_IMPLEMENTATION.md` | Retired vanilla admin SPA reference. |
| `docs/design system/PAYGARD_BRAND_GUIDELINES.md` | Status colors and labels. |
| `docs/design system/PAYGARD_DESIGN_SYSTEM_{WEB,MOBILE,ADMIN}.md` | Component/status mappings. |
| `docs/security/PENETRATION_TEST_FRAMEWORK.md` | Delivery/IVR security controls. |
| `docs/security/SECURITY_13_LAYER_AUDIT.md` | Security posture and certificate-pinning contradiction. |
| `docs/adr/ADR-006-Adapter-Architecture.md` | IVR adapter architecture. |

---

## 19. Document Maintenance

When changing delivery behavior:

1. Update the implementation and tests first.
2. Update this document's state machine and endpoint tables.
3. Move any resolved item out of **Known Gaps**.
4. Keep source-document contradictions explicit until the source documents are corrected.
5. Do not replace historical specs with this document; link them from the source map.
