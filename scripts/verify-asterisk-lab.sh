#!/usr/bin/env bash
# Verify the self-hosted Asterisk IVR lab end-to-end.
#
# SPOOL_WRITER_CONTAINER — container used to write .call files into the shared spool
#   (default payguard-web in dev; CI uses the lightweight payguard-spool-writer sidecar).
set -u

WRITER="${SPOOL_WRITER_CONTAINER:-payguard-web}"
RUNNING=$(docker ps --format '{{.Names}}' | grep -c "^${WRITER}$" || true)

echo "=== 1. PJSIP endpoints ==="
docker exec payguard-asterisk asterisk -rx 'pjsip show endpoints' 2>&1 | grep -E '^ *Endpoint:' | head -6

echo
echo "=== 2. Dialplan (outbound-voice-otp) ==="
docker exec payguard-asterisk asterisk -rx 'dialplan show outbound-voice-otp' 2>&1 | grep -E 'Answer\(|SayDigits|Stasis|Hangup|GotoIf' | head -14

echo
echo "=== 3. Core sounds present ==="
docker exec payguard-asterisk sh -c 'ls /var/lib/asterisk/sounds/en_US_f_Allison/hello-world.gsm /var/lib/asterisk/sounds/en_US_f_Allison/digits 2>&1 | head -3'

echo
if [ "$RUNNING" = "1" ]; then
  echo "=== 4. Shared spool visible in ${WRITER} ==="
  docker exec "$WRITER" sh -c 'ls -ld /var/spool/asterisk/outgoing 2>&1 | head -2'
else
  echo "=== 4. Shared spool check skipped (${WRITER} not running) ==="
fi

echo
if [ "$RUNNING" = "1" ]; then
  echo "=== 5. Spool pickup: queue a real .call from ${WRITER} ==="
  TRACK=$(date +%s | tail -c 9)
  # Mirror the gateway's atomic pattern: temp file in the spool's PARENT dir, rename into outgoing.
  docker exec "$WRITER" sh -c "mkdir -p /var/spool/asterisk/outgoing && chmod 777 /var/spool/asterisk/outgoing && printf 'Channel: PJSIP/rider-phone\nMaxRetries: 0\nWaitTime: 10\nContext: outbound-voice-otp\nExtension: s\nPriority: 1\nSet: ANNOUNCED_CODE=111111\n' > /var/spool/asterisk/.${TRACK}.tmp && mv /var/spool/asterisk/.${TRACK}.tmp /var/spool/asterisk/outgoing/${TRACK}.call" && echo "queued ${TRACK}.call"
  echo "--- asterisk reaction (12s) ---"
  sleep 12
  docker logs payguard-asterisk --since 1m 2>&1 | grep -iE 'pjsip/rider-phone|unreachable|no such|hangup' | head -8
  docker exec payguard-asterisk sh -c 'ls /var/spool/asterisk/outgoing/ 2>/dev/null | wc -l' | sed 's/^/files remaining in spool: /'
else
  echo "=== 5. Spool pickup skipped (${WRITER} not running) ==="
fi

echo
if [ "$RUNNING" = "1" ]; then
  echo "=== 6. Dialplan execution + audio resolution (headless Local channel) ==="
  TRACK2=$(date +%s | tail -c 9)
  # No CALL_SID here → the stasis gate is skipped and the call still hangs up cleanly.
  docker exec "$WRITER" sh -c "mkdir -p /var/spool/asterisk/outgoing && chmod 777 /var/spool/asterisk/outgoing && printf 'Channel: Local/s@outbound-voice-otp\nMaxRetries: 0\nWaitTime: 5\nExtension: s\nPriority: 1\nSet: ANNOUNCED_CODE=111111\n' > /var/spool/asterisk/.${TRACK2}.tmp && mv /var/spool/asterisk/.${TRACK2}.tmp /var/spool/asterisk/outgoing/${TRACK2}.call" && echo "queued ${TRACK2}.call (Local channel)"
  sleep 8
  docker logs payguard-asterisk --since 1m 2>&1 | grep -iE "Playing '|Unable to open|saydigits|digits/" | head -12
else
  echo "=== 6. Audio check skipped (${WRITER} not running) ==="
fi

echo
echo "=== 7. WebRTC + ARI availability ==="
docker exec payguard-asterisk asterisk -rx 'pjsip show transports' 2>&1 | grep -E '^ *Transport|^ *Transport-|ws |5061' | head -5
docker exec payguard-asterisk asterisk -rx 'pjsip show endpoints' 2>&1 | grep -E 'webrtc-rider' | head -2
docker exec payguard-asterisk asterisk -rx 'module show like res_ari.so' 2>&1 | grep -E 'res_ari.so' | head -2

echo
if [ "$RUNNING" = "1" ]; then
  echo "=== 8. ARI correlation contract: Stasis receives CALL_SID as its app argument ==="
  # CI runs no .NET monitor, so this asserts the ASTERISK side of the correlation:
  # a .call stamped with CALL_SID must reach the dialplan's Stasis(payguard,<SID>)
  # gate — the payload the ARI monitor pairs with the later ChannelDestroyed.
  TRACK3=$(date +%s | tail -c 7)_$$
  docker exec "$WRITER" sh -c "mkdir -p /var/spool/asterisk/outgoing && chmod 777 /var/spool/asterisk/outgoing && printf 'Channel: Local/s@outbound-voice-otp\nMaxRetries: 0\nWaitTime: 5\nExtension: s\nPriority: 1\nSet: CALL_SID=ASTERISK_SMOKE_${TRACK3}\nSet: ANNOUNCED_CODE=111111\n' > /var/spool/asterisk/.${TRACK3}.tmp && mv /var/spool/asterisk/.${TRACK3}.tmp /var/spool/asterisk/outgoing/${TRACK3}.call" && echo "queued ${TRACK3}.call (CALL_SID=ASTERISK_SMOKE_${TRACK3})"
  sleep 18
  # Dialplan logs the app argument inside quotes: Stasis("...", "payguard,ASTERISK_SMOKE_x")
  docker logs payguard-asterisk --since 2m 2>&1 | grep -E "payguard,ASTERISK_SMOKE_${TRACK3}" | head -1
else
  echo "=== 8. ARI correlation contract skipped (${WRITER} not running) ==="
fi
