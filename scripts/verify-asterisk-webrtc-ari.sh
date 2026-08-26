#!/usr/bin/env bash
set -u

echo "=== WebRTC transport (expect 'ws' on 5061) ==="
docker exec payguard-asterisk asterisk -rx 'pjsip show transports' 2>&1 | grep -iE 'ws|websocket' | head -4

echo
echo "=== WebRTC endpoint ==="
docker exec payguard-asterisk asterisk -rx 'pjsip show endpoint webrtc-rider' 2>&1 | grep -E 'Endpoint|webrtc|avpf|srtp|ice' | head -8

echo
echo "=== ARI monitor connected? (payguard-web logs) ==="
docker logs payguard-web 2>&1 | grep -iE 'ARI|asterisk' | grep -iE 'connected|events|monitor' | head -4

echo
echo "=== Full ARI loop: hangup -> webhook pipeline ==="
# PID suffix so parallel verify runs never collide on the same .call filename
TRACK="$(date +%s | tail -c 7)_$$"
CALL_SID="ASTERISK_TEST_${TRACK}"
docker exec payguard-web sh -c "mkdir -p /var/spool/asterisk/outgoing && chmod 777 /var/spool/asterisk/outgoing && printf 'Channel: Local/s@outbound-voice-otp\nMaxRetries: 0\nWaitTime: 5\nExtension: s\nPriority: 1\nSet: CALL_SID=${CALL_SID}\nSet: ANNOUNCED_CODE=111111\n' > /var/spool/asterisk/.${TRACK}.tmp && mv /var/spool/asterisk/.${TRACK}.tmp /var/spool/asterisk/outgoing/${TRACK}.call" && echo "queued ${TRACK}.call (CALL_SID=${CALL_SID})"
sleep 12
echo "--- payguard-web monitor log ---"
docker logs payguard-web --since 1m 2>&1 | grep -iE 'ARI hangup|webhook=|No delivery record|CALL_SID' | head -6
echo "--- asterisk stasis seen ---"
docker logs payguard-asterisk --since 1m 2>&1 | grep -iE 'Stasis|payguard' | head -6
