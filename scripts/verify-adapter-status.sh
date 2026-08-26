#!/usr/bin/env bash
# Verifies the admin Adapters status endpoint returns 200 (regression check for
# the "Cannot resolve scoped service 'ConfigurationService' from root provider"
# bug that surfaced as 409 CONFLICT on the Adapters page).
set -u

PW=$(docker exec payguard-admin-api printenv Admin__BootstrapPassword | tr -d '\r')
LOGIN=$(curl -s -X POST http://localhost:5002/api/v1/admin/auth/login \
  -H 'Content-Type: application/json' \
  -d "{\"login\":\"admin@payguard.com\",\"password\":\"$PW\"}")
TOKEN=$(echo "$LOGIN" | grep -o '"accessToken":"[^"]*"' | head -1 | sed 's/"accessToken":"//;s/"$//')

if [ -z "$TOKEN" ]; then
  echo "LOGIN FAILED"
  exit 2
fi

RESP=$(curl -s --max-time 120 -w '\nHTTP:%{http_code}' \
  http://localhost:5002/api/v1/adapter/status -H "Authorization: Bearer $TOKEN")

echo "$RESP" | tail -1
echo '--- email group present? ---'
echo "$RESP" | grep -o '"email":{[^}]*}' | head -c 400
echo
echo '--- providers count per group ---'
for g in payment identity ivr email; do
  cnt=$(echo "$RESP" | grep -o "\"$g\":{\"providers\":\[" | wc -l)
  echo "$g: $cnt"
done
