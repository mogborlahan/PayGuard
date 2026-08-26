# ── PayGuard Asterisk lab image ──────────────────────────────────────
# The upstream andrius/asterisk image is intentionally tiny and ships NO core
# sounds — Playback(hello-world) / SayDigits would be silent. This derived image
# installs the Debian core-sounds package (GSM) and copies it into the image's
# Asterisk data dir (/var/lib/asterisk/sounds) so the announce-only dialplan
# actually reads the code aloud.
#
# It also preserves the upstream entrypoint under a new name so our wrapper
# (asterisk-config/entrypoint.sh, bind-mounted by compose) can defer to the
# original logic. (The image's pjproject has no TLS, so the WebRTC transport is
# plain ws and no cert bootstrap is needed.)
FROM andrius/asterisk:latest

RUN apt-get update \
    && apt-get install -y --no-install-recommends asterisk-core-sounds-en-gsm \
    && rm -rf /var/lib/apt/lists/* \
    && mkdir -p /var/lib/asterisk/sounds \
    && cp -r /usr/share/asterisk/sounds/. /var/lib/asterisk/sounds/ \
    && mv /usr/local/bin/entrypoint.sh /usr/local/bin/entrypoint-original.sh
