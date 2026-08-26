#!/usr/bin/env bash
# Empirical probe: how does this Asterisk 22 build apply Set: lines in .call files?
#   A: single Set: line (control)
#   B: CALL_SID LAST, ANNOUNCED_CODE first
#   C: CALL_SID FIRST, ANNOUNCED_CODE last   <- what the gateway currently writes
#   D: single Set: line with semicolon-separated pair  (documented legacy form)
# We detect what got applied by watching the dialplan outcome:
#   - SayDigits fires  -> ANNOUNCED_CODE was set
#   - Stasis(payguard) -> CALL_SID was set
set -u

mkdir -p /tmp/pgprobe

Q() {
  local name="$1" content="$2"
  docker exec payguard-web sh -c "mkdir -p /var/spool/asterisk/outgoing && chmod 777 /var/spool/asterisk/outgoing && printf '%b' \"$content\" > /var/spool/asterisk/.$name.tmp && mv /var/spool/asterisk/.$name.tmp /var/spool/asterisk/outgoing/$name.call" \
    && echo "queued $name"
}

BASE='Channel: Local/s@outbound-voice-otp\nMaxRetries: 0\nWaitTime: 5\nExtension: s\nPriority: 1\n'

Q probe_a "${BASE}Set: CALL_SID=ASTERISK_PROBE_A\n"
Q probe_b "${BASE}Set: ANNOUNCED_CODE=111111\nSet: CALL_SID=ASTERISK_PROBE_B\n"
Q probe_c "${BASE}Set: CALL_SID=ASTERISK_PROBE_C\nSet: ANNOUNCED_CODE=222222\n"
Q probe_d "${BASE}Set: CALL_SID=ASTERISK_PROBE_D;ANNOUNCED_CODE=333333\n"

sleep 14
echo "--- spool leftovers (consumed = moved out) ---"
docker exec payguard-asterisk sh -c 'ls /var/spool/asterisk/outgoing/ 2>/dev/null | head -6'

echo "--- dialplan outcomes per probe ---"
docker logs payguard-asterisk --since 1m 2>&1 | grep -E 'SayDigits|Stasis\(|no_stasis|playback.*hello|GotoIf' | head -30
