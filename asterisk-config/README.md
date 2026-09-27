# PayGuard — Self-Hosted Asterisk Voice OTP (Lab)

A fully offline, zero-cost IVR provider for the **announce-only** delivery-code flow:

- PayGuard mints a **12-digit code**, split **6 + 6** (`PinSplitService`).
- The dispatch leg announces the **seller's first 6** to the rider.
- The rider-arrival leg announces the **buyer's last 6** to the rider.
- The seller/buyer enters the heard code **in the app** — it is never typed on the phone keypad.

The `.NET` side is `src/PayGuard.Escrow/Services/AsteriskIvrGateway.cs` — an `IIvrGateway`
implementation that writes atomic `.call` files into the Asterisk outgoing spool. It is
registered with the IVR adapter selector and is **switchable at runtime** from
**Admin → Adapters → IVR** (provider name `asterisk`). It stays dormant until activated —
the default active provider is unchanged.

## 1. Start the stack

```bash
docker compose up -d asterisk payguard-web
```

- `payguard-asterisk` runs `andrius/asterisk:latest` with this config mounted at
  `/etc/asterisk`.
- The named volume `asterisk_spool` is mounted at `/var/spool/asterisk` in **both**
  `payguard-asterisk` (read) and `payguard-web` (write). The API queues `.call` files;
  Asterisk dials them.
- SIP signaling is on **`5060/udp`**, RTP media on **`10000-10499/udp`** (published ports —
  this works on Docker Desktop for Windows without the host-networking opt-in).

## 2. Register the softphone

Install Linphone or Zoiper on a phone/PC on the same network and register:

| Setting   | Value                    |
|-----------|--------------------------|
| Domain    | `localhost:5060` (or the Docker host IP) |
| Username  | `rider-phone`            |
| Password  | `testpassword`           |

You should see a **Registered / Connected** banner. For a second rider, add another
endpoint in `pjsip.conf` and map a phone number to it via `Asterisk__EndpointOverrides__<phone>`.

## 3. Switch the provider active

Admin → Adapters → **IVR / Telephony** → set **Active Provider** to `asterisk` → Apply.
(Or set the registry key `ivr.activeProvider=asterisk` directly.)

## 4. Walk the flow end-to-end

1. Create + fund an escrow transaction in the app.
2. Seller: submit dispatch → tap **Initiate Handoff Call**. The gateway queues a
   `.call` file; Asterisk rings the softphone and reads the seller's 6-digit half.
3. Seller enters the heard digits in the app → **Dispatch**.
4. Buyer: tap **Rider is Here** → Asterisk calls the softphone and reads the buyer's
   6-digit half → buyer enters them → **Package Received** → funds release.

While the container runs, confirm the spool and the announcement:

```bash
docker exec payguard-asterisk ls -la /var/spool/asterisk/outgoing
docker logs payguard-asterisk --since 5m | grep -i -E "dial|astdigits|playback|rider"
```

## 5. Sounds

The dialplan uses stock core sounds only (`hello-world`, `SayDigits`, `vm-goodbye`).
The upstream image ships none, so `asterisk-config/Dockerfile` derives the image and
installs `asterisk-core-sounds-en-gsm` (copied into `/var/lib/asterisk/sounds`).
This is automatic on `docker compose up -d --build asterisk` — no manual step needed.

## 6. Troubleshooting

| Symptom | Fix |
|---------|-----|
| API returns *"Asterisk spool is not available"* | `docker compose up -d asterisk`; confirm `payguard-web` has the `asterisk_spool` volume |
| Softphone shows *No route / Unregistered* | Check `localhost:5060/udp` reachable; `docker logs payguard-asterisk` for pjsip errors |
| Call rings but nothing is spoken | Sounds missing → section 5 |
| WebRTC rider can't register | Check `pjsip show transports` shows `ws` on 5061; the image's pjproject has no TLS so use `ws://host:5061/ws` (Chrome treats localhost as a secure context) — WSS needs an edge proxy |
| Call logs stay `NoAnswer`, cost 0ms | Start the lab with `Asterisk__Ari__Enabled=true`; confirm `ari.conf` creds match `Asterisk:Ari:*` |
| No call at all | Confirm provider switched active (Admin → Adapters → IVR) and a `.call` file appeared in the spool |

## 7. WebRTC — riders verify in-browser (no softphone install)

The same announce-only flow can ring a **browser** instead of a SIP softphone:

- `pjsip.conf` defines a **WS transport** (`ws://host:5061/ws`) and the
  `webrtc-rider` endpoint (opus/SRTP/ICE, `webrtc=yes`).
- **Why not WSS?** The `andrius/asterisk` image builds pjproject **without TLS
  support** — a `wss` transport fails to load (`tlscertfile` is not a known option,
  verified empirically on Asterisk 22.10.1). Plain `ws` is fine for the dev lab:
  Chrome treats `localhost` as a secure context, so WebRTC media works from
  `http://localhost`. For any network-reachable deployment, terminate WSS at an
  edge proxy (nginx/caddy doing `wss -> ws` with `Upgrade` headers) and keep
  Asterisk on plain `ws`.
- The `webrtc` IVR provider (`AsteriskWebRtcGateway`) is the same call-file mechanism
  dialing `PJSIP/webrtc-rider`. Switch it active in Admin → Adapters → IVR.
- Rider client: `webrtc-rider.html`, in **this** directory (SIP.js from CDN). Serve the
  directory from any static server and open `/webrtc-rider.html` — e.g.
  `npx serve asterisk-config`. It is deliberately **not** under `PayGuard.Web/wwwroot`:
  it ships with a default SIP password, so keeping it in the web root would publish it
  to customers (DD-T05, audit P2-02). Register, then answer when PayGuard calls and read
  the announced code to the seller/buyer.

Mobile-native riders would integrate `react-native-webrtc` against the same WS
endpoint — same server, new client.

## 8. ARI — call logs + cost get real hangups

Asterisk cannot POST the `ivr-webhook` callback like Twilio/Africa's Talking, so without
this integration call logs stay `NoAnswer` with zero-duration cost rows. The **ARI monitor**
fixes that:

- `http.conf`/`ari.conf` enable ARI on `8088` (user `payguard`).
- The gateway stamps every `.call` file with `Set: CALL_SID=<callSid>`.
- The dialplan enters the `payguard` Stasis app **with the call SID as its argument**
  (`Stasis(payguard,${CALL_SID})`, gated on `CALL_SID`). This Asterisk build emits no ARI
  `channelvars` (verified live), so the arg is the correlation key — NOT channel vars.
- `AsteriskAriMonitor` (Web API hosted service, `Asterisk:Ari:Enabled=true`) subscribes to
  the ARI events WebSocket, remembers each `StasisStart`'s channel-id → SID, and **hangs the
  channel up via `DELETE /ari/channels/{id}`** — a channel parked in Stasis is never destroyed
  by Asterisk on its own, and the DELETE is what fires the `ChannelDestroyed` the monitor
  correlates (replays are deduped per call SID — both halves of a Local channel enter Stasis).
- The correlated hangup is replayed into `ProcessIvrWebhookAsync` → the call log gets `Dropped`
  + real duration, and the telephony-cost row is recalculated.

  **Duration basis:** the monitor reports the channel's full lifetime (ring + talk), because
  `ChannelDestroyed.timestamp − creationtime` is all ARI exposes for spool-dialed channels.
  Twilio-style cost rows (answer→hangup only) would be slightly lower; accept the
  channel-lifetime basis for the lab or adjust `TelephonyCostLog.CalculateCost` if exact
  talk-time billing matters.

Enable in `.env` (`Asterisk__Ari__Enabled=true`) when the lab runs; it is a no-op otherwise.

## 9. Production caveats (lab-only by design)

- MD5 auth + shared `testpassword` + `bind=0.0.0.0` is only acceptable **air-gapped**.
- Real riders will not install softphones — the `webrtc` provider (section 7) lets in-app
  riders verify in a browser, and the `IIvrGateway` + adapter-selector pattern means a
  future phone-company IVR slots in with one class + one registry entry.
- Asterisk does not POST the `ivr-webhook`; the ARI monitor (section 8) replays hangups so
  call logs and cost rows carry real data. Call **recordings** (MinIO) are not yet captured
  — that would need `MixMonitor` + a file-to-MinIO step. In-app two-step verification is
  unaffected by either.
