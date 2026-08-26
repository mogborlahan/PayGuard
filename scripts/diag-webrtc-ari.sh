#!/usr/bin/env bash
set -u

echo "=== entrypoint in use? ==="
docker inspect payguard-asterisk --format 'ENTRYPOINT={{.Config.Entrypoint}}' 2>/dev/null
docker exec payguard-asterisk sh -c 'head -3 /usr/local/bin/entrypoint.sh 2>/dev/null'

echo
echo "=== websocket transport module ==="
docker exec payguard-asterisk asterisk -rx 'module show like transport_websocket' 2>&1 | grep -E 'transport_websocket|No such' | head -3
docker exec payguard-asterisk asterisk -rx 'pjsip show transports' 2>&1 | head -6

echo
echo "=== pjsip load errors ==="
docker logs payguard-asterisk 2>&1 | grep -iE 'transport|websocket|tls|webrtc|cert' | head -10

echo
echo "=== Set: behavior on Local channels (3 probes) ==="
Q() {
  local name="$1"; local setline="$2"
  docker exec payguard-web sh -c "mkdir -p /var/spool/asterisk/outgoing && chmod 777 /var/spool/asterisk/outgoing && printf 'Channel: Local/s@outbound-voice-otp\nMaxRetries: 0\nWaitTime: 5\nExtension: s\nPriority: 1\n$setline\n' > /var/spool/asterisk/.probe.tmp && mv /var/spool/asterisk/.probe.tmp /var/spool/asterisk/probe_$name.call" && echo "queued probe_$name"
}
Q A 'Set: CALL_SID=ASTERISK_PROBE_A'
Q B 'Set: CALL_SID=ASTERISK_PROBE_B;ANNOUNCED_CODE=111111'
Q C $'Set: CALL_SID=ASTERISK_PROBE_C\nSet: ANNOUNCED_CODE=111111'
sleep 10
echo "--- asterisk log (probes) ---"
docker logs payguard-asterisk --since 30s 2>&1 | grep -E 'GotoIf|SayDigits|Stasis|probe|ASTERISK_PROBE' | head -20
