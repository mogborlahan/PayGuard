#!/usr/bin/env bash
echo "=== image entrypoint/cmd ==="
docker inspect payguard-asterisk --format 'ENTRYPOINT={{.Config.Entrypoint}} CMD={{.Config.Cmd}}' 2>/dev/null
echo "=== image ref ==="
docker inspect payguard-asterisk --format '{{.Config.Image}}' 2>/dev/null
echo "=== openssl present? ==="
docker exec payguard-asterisk sh -c 'which openssl || echo NO_OPENSSL'
echo "=== websocket/ari modules loaded? ==="
docker exec payguard-asterisk asterisk -rx 'module show like http_websocket' 2>&1 | head -4
docker exec payguard-asterisk asterisk -rx 'module show like res_ari' 2>&1 | head -6
echo "=== http.conf / ari.conf default presence ==="
docker exec payguard-asterisk sh -c 'ls /etc/asterisk/ 2>/dev/null | head -20'
