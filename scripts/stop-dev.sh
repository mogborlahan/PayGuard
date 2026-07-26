#!/usr/bin/env bash
# PayGuard — Development Stop Script
# Kills PayGuard servers using PID files created by scripts/start-dev.sh.
# Cleans up PID files afterward.
#
# Usage:
#   bash scripts/stop-dev.sh              # Kill both servers
#   bash scripts/stop-dev.sh user         # Kill only User API
#   bash scripts/stop-dev.sh admin        # Kill only Admin API
#
# Companion to: scripts/start-dev.sh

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

USER_PID_FILE="/tmp/payguard_user.pid"
ADMIN_PID_FILE="/tmp/payguard_admin.pid"

kill_pid() {
    local pid_file=$1 name=$2
    if [ ! -f "$pid_file" ]; then
        warn "No PID file found for $name ($pid_file)"
        return
    fi

    local pid
    pid=$(cat "$pid_file" 2>/dev/null || echo "")

    if [ -z "$pid" ]; then
        warn "Empty PID in $pid_file for $name"
        rm -f "$pid_file"
        return
    fi

    # Check if process is still running
    if kill -0 "$pid" 2>/dev/null; then
        info "Stopping $name (PID: $pid)..."
        if command -v taskkill &>/dev/null; then
            # Windows
            taskkill //F //PID "$pid" 2>/dev/null || true
        else
            # Linux/macOS
            kill "$pid" 2>/dev/null || true
            sleep 1
            # Force kill if still running
            kill -9 "$pid" 2>/dev/null || true
        fi
        ok "$name stopped"
    else
        info "$name (PID: $pid) is not running"
    fi

    rm -f "$pid_file"
    ok "PID file cleaned: $pid_file"
}

# Also kill any remaining dotnet processes that look like PayGuard servers
kill_stray() {
    local port=$1 name=$2
    if command -v netstat &>/dev/null; then
        local existing
        existing=$(netstat -ano 2>/dev/null | grep ":$port " | awk '{print $NF}' | head -1)
        if [ -n "$existing" ] && [ "$existing" != "0" ]; then
            warn "Stray process on port $port ($name) — killing PID $existing"
            if command -v taskkill &>/dev/null; then
                taskkill //F //PID "$existing" 2>/dev/null || true
            else
                kill -9 "$existing" 2>/dev/null || true
            fi
        fi
    fi
}

echo ""
echo -e "${CYAN}═══════════════════════════════════════════════${NC}"
echo -e "${CYAN}  PayGuard — Stopping Servers                 ${NC}"
echo -e "${CYAN}═══════════════════════════════════════════════${NC}"
echo ""

case "$MODE" in
    user)
        kill_pid "$USER_PID_FILE" "User API"
        kill_stray 5001 "User API"
        ;;
    admin)
        kill_pid "$ADMIN_PID_FILE" "Admin API"
        kill_stray 5002 "Admin API"
        ;;
    both)
        kill_pid "$USER_PID_FILE" "User API"
        kill_pid "$ADMIN_PID_FILE" "Admin API"
        kill_stray 5001 "User API"
        kill_stray 5002 "Admin API"
        ;;
    *)
        err "Unknown mode: $MODE. Use: user, admin, or both (default)"
        exit 1
        ;;
esac

echo ""
ok "Done"
echo ""
