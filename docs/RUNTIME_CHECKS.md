# Runtime checks — work that only a live stack can close

> **Companion to** `docs/ui/DELIVERY_DISPATCH_PROGRESS.md` (the scoreboard) and
> `docs/ui/DELIVERY_DISPATCH_SPRINT_PLAN.md` (the per-task detail).
>
> **What this file is for:** every `[needs runtime check]` marker across the sprint plan is
> collected here, so a session picking this up cold can see the whole outstanding verification
> list in one place instead of grepping the plan. Each item is verification of code that is
> **already written and unit-tested** — none of it needs a design decision, and none of it is
> blocked on a human.

## Status

| | |
|---|---|
| **Engine** | ✅ **UP as of 2026-09-28 06:05.** `com.docker.service` was never started (it needs admin) and is not needed — the backend runs fine as a user process. All 12 services healthy. |
| **Stack** | `payguard-web` (:5001) and `payguard-admin-api` (:5002) both answering HTTP 200, plus postgres, redis, rabbitmq, minio, immudb, immuguard, asterisk (healthy), audit-worker, mailpit, adminer. |
| **Workable now** | Everything below. Start at **RC-1**. |
| **Reopen condition** | If the engine drops, see *Bringing the engine back up* — the failure is not obvious and does not present as an error. |

### The startup trap worth knowing

Bringing the engine back up on a machine with a stale Docker install **does not fail loudly**,
and the symptom points somewhere other than the cause:

- The GUI starts and looks fine, but its backend dies with `exit status 0xffffffff`. The GUI then
  polls a dead engine for hours (`GET /networks: No response from server`, every few minutes).
- `docker version` **hangs** rather than erroring, so it reads as "still booting" if you are not
  watching closely, and as a broken CLI if you are. Neither is true.
- The real state is that the engine comes up **fine** — the backend logs port-forwarding for ~30
  live containers. The CLI works too. Both were simply checked too early.
- **`docker ps` is the check that settles it**, and it is fast.

One genuine follow-on: killing the backend to clear stale processes kills its containers. On the
next `docker compose up -d`, `rabbitmq`, `minio`, `immudb` and `immuguard` came back **`Exited (255)`
with no log output at all** — they died against a half-initialised engine and did not recover on
their own. `payguard-web` and `payguard-admin-api` crash-looped on
`BrokerUnreachableException: Name or service not known` because the `rabbitmq` hostname did not
resolve, which looks like an app bug and is not. A second `docker compose up -d` once the engine is
stable fixes all of it.

So: if the apps are crash-looping on a name-resolution error, check `docker compose ps -a` for
exited dependencies **before** reading any application code.

---

## RC-1 · Inbound delivery handoff, end to end (from DD-T28) — **highest value**

The delivery-leg possession proof. Every security assertion about it today rests on unit tests over
a **mocked** repository and a **never-executed** dialplan. This is the one that would be
embarrassing to get wrong in production, because the failure mode is a silent non-completion: every
real rider is rejected and handoffs never happen, with nothing in the UI to say why.

**Setup:** dispatch a transaction through to `InTransit`, buyer's phone `08012345678` on the record.

| # | Check | Pass condition |
|---|---|---|
| 1.1 | Arm the leg: `POST /api/v1/delivery/{id}/rider-is-here` as the buyer | `200`, status → `DeliveryCallInProgress`, **no** `.call` file spooled, **no** telephony-cost row, **no** rate-limit counter change |
| 1.2 | Place a real inbound call to the handoff number from `08012345678` | Rider hears the buyer's 6 digits **twice**; record → `RiderArrived`; one `IvrCallLog` row with `Direction = Inbound` |
| 1.3 | Same call, but from a different number | Generic rejection, **no** code spoken, record stays `DeliveryCallInProgress` |
| 1.4 | Call again from a withheld/blocked caller ID | Rejected. **This is the case worth proving** — it confirms a provider that omits the ANI cannot bind |
| 1.5 | Redial from `08012345678` after a successful arrival | Code re-announced, state **unchanged**, `DeliveryCallSid` still the first call's |
| 1.6 | Before the inbound call, attempt buyer code entry | Refused — `DeliveryCallInProgress` is not confirmable |

**The two assumptions that may fail** (both flagged in `asterisk-config/extensions.conf`):

- **`${CALLERID(num)}` shape.** The ANI comparison is an exact digit match that does *not* reconcile
  national vs international forms. If the carrier hands back a national form against a stored
  international one, **every legitimate rider is rejected**. If 1.2 fails while 1.1 is green, this is
  almost certainly the cause.
- **`${header(...)}` in `CURLOPT_HEADERLINE`.** If the build does not populate the channel variable,
  `BOUND_CODE` is empty and the dialplan always takes the `reject` branch — a bound call announces
  nothing. Symptom: record reaches `RiderArrived` but the rider hears no code.

Both fail *toward rejection*, never toward a false bind. That asymmetry is deliberate and is why
these are safe to test against a real stack.

## RC-2 · Armed/arrived repository queries (from DD-T28)

`GetDeliveriesAwaitingInboundCallAsync` and `GetRiderArrivedDeliveriesAsync` are mocked in the
service tests, so the SQL has never run.

- Confirm the armed query returns exactly the `DeliveryCallInProgress` rows and nothing else.
- Confirm the re-announce query does not widen visibility — a rider's phone number must not be
  reachable through a path that is not scoped to that rider.
- Confirm a rider with two concurrent armed deliveries is bound to the right one (the lookup breaks
  on first match; check that is acceptable or add a discriminator).

## RC-3 · Serialized response DTO contract (from DD-T27)

The known caveat on the party-scoped split-code projection. Client and service assertions exist, but
no test asserts the **wire** shape.

- Serialize a `GetDeliveryForCallerAsync` response and assert the non-party case is `204` with **no
  body** — not `200` with a null, and not a body carrying both halves.
- Assert `sellerPin` / `buyerPin` never appear in a response the caller is not entitled to.
- Wire this into the `api-path-contract` / endpoint-smoke CI job so it cannot regress silently.

## RC-4 · Mock-gateway pass for the security tasks (from DD-T01…T05, T10, T11, T15)

The plan is explicit that these were verified against a mock gateway rather than by reading code, and
that every `[needs runtime check]` in the audit must close before those tasks are considered verified
in the strong sense.

- Run the mock IVR gateway end to end and confirm the audit's findings do not reproduce.
- Re-confirm the `MockOnly` gate: a `[MockOnly]` route answers `404` outside Dev/Staging, and stays
  `404` (not `200`) with `Mock:Enabled=true`.

---

## Bringing the engine back up

`com.docker.service` is `Manual`/`Stopped` and starting it needs an elevated prompt. It is **not
required** — the backend runs correctly as a user process without it, which is what happened on
2026-09-28. Don't spend time on the service.

```powershell
# 1. Clear stale processes first. A leftover backend from a previous session looks like
#    "Docker is running" while the engine is actually down, and it will not recover.
Get-Process -Name "Docker Desktop","com.docker.backend","com.docker.build" -EA SilentlyContinue |
  Stop-Process -Force -EA SilentlyContinue
wsl.exe --shutdown

# 2. Launch as a tracked background process (not Start-Process from the shell tool).
& "C:\Program Files\Docker\Docker\resources\com.docker.backend.exe"

# 3. VERIFY WITH `docker ps`, NOT `docker version` — `docker version` hangs while the engine
#    boots, which reads as a failure but is not one. `docker ps` answers fast and tells the truth.
docker ps

# 4. The engine restart killed four containers. Bring them back and WAIT — a single
#    `up -d` after the kill leaves them Exited (255) with no logs.
docker compose up -d
Start-Sleep -Seconds 60
docker compose ps -a          # every service must be Up; the four above need a healthy check

# 5. Confirm the apps actually serve.
Invoke-WebRequest http://localhost:5001/health -UseBasicParsing   # payguard-web
Invoke-WebRequest http://localhost:5002/health -UseBasicParsing   # payguard-admin-api
```

**Diagnostic order that actually worked:** `docker ps` (is the engine alive) → `docker compose ps -a`
(are dependencies up) → app logs (only once the first two are clean). Going straight to app logs
sends you into `Name or service not known` and looks like an application bug.

## Once the engine is up

Work the items **in order**: RC-1 first, because it is the only one where a latent failure is silent,
and RC-1's findings may change the dialplan before RC-4 is worth running. Record the real output in
`DELIVERY_DISPATCH_PROGRESS.md` next to the task it closes — the tracker's rule is that a box is
only ticked when the verifier has actually been run.
