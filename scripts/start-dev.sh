#!/usr/bin/env bash
# PayGuard — Development Startup Script
# Kills stale dotnet processes, rebuilds, and starts both User API and Admin API.
# Prevents "address already in use" and "old code serving stale endpoints" issues.
#
# Usage:
#   bash scripts/start-dev.sh          # Start both APIs
#   bash scripts/start-dev.sh user     # Start only User API
#   bash scripts/start-dev.sh admin    # Start only Admin API
#
# Requires: bash 4+, dotnet 10.0 SDK, ports 5001 + 5002 free

set -euo pipefail

RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
CYAN='\033[0;36m'
NC='\033[0m' # No Color

info()  { echo -e "${CYAN}[INFO]${NC} $1"; }
ok()    { echo -e "${GREEN}[OK]${NC}   $1"; }
warn()  { echo -e "${YELLOW}[WARN]${NC} $1"; }
err()   { echo -e "${RED}[ERR]${NC}  $1"; }

MODE="${1:-both}"

# ── Step 1: Kill stale dotnet processes ─────────────────────────
info "Killing stale dotnet processes..."
if command -v taskkill &>/dev/null; then
    # Windows
    taskkill //F //IM dotnet.exe 2>/dev/null || true
    taskkill //F //IM VBCSCompiler.exe 2>/dev/null || true
elif command -v pkill &>/dev/null; then
    # Linux/macOS
    pkill -f "dotnet.*PayGuard" 2>/dev/null || true
fi
sleep 2
ok "Stale processes killed"

# ── Step 2: Check ports ─────────────────────────────────────────
check_port() {
    local port=$1 name=$2
    if command -v netstat &>/dev/null; then
        if netstat -ano 2>/dev/null | grep -q ":$port "; then
            warn "Port $port ($name) is still in use. Trying to force-kill..."
            if command -v taskkill &>/dev/null; then
                local pid
                pid=$(netstat -ano 2>/dev/null | grep ":$port " | awk '{print $NF}' | head -1)
                [ -n "$pid" ] && taskkill //F //PID "$pid" 2>/dev/null || true
            fi
            sleep 1
        fi
    fi
    info "Port $port ($name) is free"
}

check_port 5001 "User API"
check_port 5002 "Admin API"

# ── Step 3: Rebuild ──────────────────────────────────────────────
info "Rebuilding User API..."
dotnet build src/PayGuard.Web/PayGuard.Web.csproj --configuration Release 2>&1 | tail -3
ok "User API built"

if [ "$MODE" = "both" ] || [ "$MODE" = "admin" ]; then
    info "Rebuilding Admin API..."
    dotnet build src/PayGuard.AdminApi/PayGuard.AdminApi.csproj --configuration Release 2>&1 | tail -3
    ok "Admin API built"
fi

# ── Step 4: Start server(s) ──────────────────────────────────────
SCRIPT_DIR="$(cd "$(dirname "$0")/.." && pwd)"
cd "$SCRIPT_DIR"

start_user() {
    info "Starting User API on http://localhost:5001 ..."
    dotnet run --project src/PayGuard.Web --no-build &
    USER_PID=$!
    echo "$USER_PID" > /tmp/payguard_user.pid
    ok "User API starting (PID: $USER_PID)"
}

start_admin() {
    info "Starting Admin API on http://localhost:5002 ..."
    dotnet run --project src/PayGuard.AdminApi --no-build &
    ADMIN_PID=$!
    echo "$ADMIN_PID" > /tmp/payguard_admin.pid
    ok "Admin API starting (PID: $ADMIN_PID)"
}

case "$MODE" in
    user)
        start_user
        ;;
    admin)
        start_admin
        ;;
    both)
        start_user
        start_admin
        ;;
esac

echo ""
echo -e "${GREEN}═══════════════════════════════════════════════${NC}"
echo -e "${GREEN}  PayGuard is starting up                     ${NC}"
echo -e "${GREEN}  User API:  http://localhost:5001             ${NC}"
if [ "$MODE" = "admin" ] || [ "$MODE" = "both" ]; then
    echo -e "${GREEN}  Admin API: http://localhost:5002             ${NC}"
fi
echo -e "${GREEN}  Use 'kill \$(cat /tmp/payguard_*.pid)' to stop${NC}"
echo -e "${GREEN}═══════════════════════════════════════════════${NC}"
echo ""
echo "Waiting for server(s) to become ready..."
sleep 8

# Verify User API is responding
if curl -sf http://localhost:5001/api/health > /dev/null 2>&1; then
    ok "User API is ready"
else
    warn "User API not yet ready (may still be starting up)"
fi

if [ "$MODE" = "admin" ] || [ "$MODE" = "both" ]; then
    if curl -sf http://localhost:5002/api/health/ready > /dev/null 2>&1; then
        ok "Admin API is ready"
    else
        warn "Admin API not yet ready (may still be starting up)"
    fi
fi

echo ""
info "Done! Press Ctrl+C to stop all servers."
wait
