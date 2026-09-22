#!/bin/bash
# ── PayGuard entrypoint wrapper ───────────────────────────────────────
# The upstream andrius/asterisk image builds pjproject WITHOUT TLS support
# (a wss transport fails to load), so the WebRTC transport is plain `ws` and
# needs no certificate. TLS/WSS termination belongs at an edge proxy in any
# network-reachable deployment, not in the PBX container.
#
# This wrapper exists so compose has a stable mount point; it simply defers to
# the upstream entrypoint (renamed to entrypoint-original.sh by the Dockerfile)
# for the PUID/PGID adaptation, chown and `exec "$@"`.

set -e

exec /usr/local/bin/entrypoint-original.sh "$@"
