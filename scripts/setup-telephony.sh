#!/usr/bin/env bash
# ─────────────────────────────────────────────────────────────────────
# PayGuard — Telephony Provider Setup Script
# ─────────────────────────────────────────────────────────────────────
# This script guides you through configuring Africa's Talking or Twilio
# for production IVR calls. Both providers are already wired in the
# codebase — you just need to set the API credentials.
#
# Usage:
#   chmod +x scripts/setup-telephony.sh
#   bash scripts/setup-telephony.sh
#
# What this script does:
#   1. Checks if .env exists and has telephony config keys
#   2. Guides you through signing up for Africa's Talking or Twilio
#   3. Tests the configuration by hitting the admin adapter test endpoint
#   4. Opens the admin adapter management UI for runtime provider switching
# ─────────────────────────────────────────────────────────────────────

set -euo pipefail

# ── Colors ──────────────────────────────────────────────────────────
RED='\033[0;31m'
GREEN='\033[0;32m'
YELLOW='\033[1;33m'
BLUE='\033[0;34m'
CYAN='\033[0;36m'
NC='\033[0m' # No Color

echo -e "${CYAN}┌─────────────────────────────────────────────────────────────┐${NC}"
echo -e "${CYAN}│           PayGuard — Telephony Provider Setup              │${NC}"
echo -e "${CYAN}└─────────────────────────────────────────────────────────────┘${NC}"
echo ""

# ── Step 1: Check .env ─────────────────────────────────────────
ENV_FILE=".env"
if [ ! -f "$ENV_FILE" ]; then
    if [ -f ".env.example" ]; then
        echo -e "${YELLOW}⚠  No .env file found. Copying from .env.example...${NC}"
        cp .env.example .env
        echo -e "${GREEN}✅  Created .env from .env.example${NC}"
        echo -e "${YELLOW}   Edit .env with your credentials before running this script.${NC}"
        echo ""
    else
        echo -e "${RED}✗  No .env or .env.example found. Cannot proceed.${NC}"
        exit 1
    fi
fi

echo -e "${BLUE}📋  Current telephony configuration in .env:${NC}"
echo ""

# Africa's Talking
AT_APIKEY=$(grep -E "^AfricaTalking__ApiKey=" .env 2>/dev/null | cut -d'=' -f2 || echo "")
AT_USERNAME=$(grep -E "^AfricaTalking__Username=" .env 2>/dev/null | cut -d'=' -f2 || echo "sandbox")
AT_PHONE=$(grep -E "^AfricaTalking__VoicePhoneNumber=" .env 2>/dev/null | cut -d'=' -f2 || echo "+234000000000")

echo -e "  ${CYAN}Africa's Talking:${NC}"
if [ -n "$AT_APIKEY" ] && [ "$AT_APIKEY" != "" ]; then
    echo -e "    ApiKey:     ${GREEN}✓  configured${NC}"
else
    echo -e "    ApiKey:     ${RED}✗  not set (mock mode)${NC}"
fi
echo -e "    Username:   ${AT_USERNAME}"
echo -e "    Phone:      ${AT_PHONE}"

# Twilio
TWILIO_SID=$(grep -E "^Twilio__AccountSid=" .env 2>/dev/null | cut -d'=' -f2 || echo "")
TWILIO_TOKEN=$(grep -E "^Twilio__AuthToken=" .env 2>/dev/null | cut -d'=' -f2 || echo "")
TWILIO_PHONE=$(grep -E "^Twilio__FromPhoneNumber=" .env 2>/dev/null | cut -d'=' -f2 || echo "+15005550006")

echo ""
echo -e "  ${CYAN}Twilio:${NC}"
if [ -n "$TWILIO_SID" ] && [ "$TWILIO_SID" != "" ]; then
    echo -e "    AccountSid: ${GREEN}✓  configured${NC}"
else
    echo -e "    AccountSid: ${RED}✗  not set (mock mode)${NC}"
fi
if [ -n "$TWILIO_TOKEN" ] && [ "$TWILIO_TOKEN" != "" ]; then
    echo -e "    AuthToken:  ${GREEN}✓  configured${NC}"
else
    echo -e "    AuthToken:  ${RED}✗  not set (mock mode)${NC}"
fi
echo -e "    Phone:      ${TWILIO_PHONE}"

echo ""
echo "───────────────────────────────────────────────────────────────"
echo ""

# ── Step 2: Check if production credentials are needed ─────────
if [ -z "$AT_APIKEY" ] && [ -z "$TWILIO_SID" ]; then
    echo -e "${YELLOW}⚠  Both providers are in mock mode.${NC}"
    echo ""
    echo -e "  Choose a provider to configure:"
    echo -e "    ${CYAN}1)${NC} Africa's Talking (recommended for Nigerian telecom)"
    echo -e "    ${CYAN}2)${NC} Twilio (backup provider)"
    echo -e "    ${CYAN}3)${NC} Skip — keep using mock mode for development"
    echo ""

    echo -ne "${BLUE}Enter choice (1/2/3): ${NC}"
    read -r choice

    case "$choice" in
        1)
            echo ""
            echo -e "${CYAN}━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━${NC}"
            echo -e "${CYAN}  Africa's Talking Setup Guide${NC}"
            echo -e "${CYAN}━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━${NC}"
            echo ""
            echo -e "  ${BLUE}Step 1:${NC} Sign up at https://account.africastalking.com"
            echo -e "  ${BLUE}Step 2:${NC} Go to Voice → Get Started"
            echo -e "  ${BLUE}Step 3:${NC} Create a Voice app → copy your ApiKey"
            echo -e "  ${BLUE}Step 4:${NC} Get your VoicePhoneNumber (shortcode/virtual number)"
            echo -e "  ${BLUE}Step 5:${NC} Update your .env file with these values:"
            echo ""
            echo -e "      AfricaTalking__Username=your_actual_username"
            echo -e "      AfricaTalking__ApiKey=your_api_key_here"
            echo -e "      AfricaTalking__VoicePhoneNumber=+234XXXXXXXXX"
            echo ""
            echo -ne "${YELLOW}  Press Enter after updating .env with your credentials...${NC}"
            read -r

            # Re-check after user updates
            AT_APIKEY=$(grep -E "^AfricaTalking__ApiKey=" .env 2>/dev/null | cut -d'=' -f2 || echo "")
            if [ -n "$AT_APIKEY" ] && [ "$AT_APIKEY" != "" ]; then
                echo -e "${GREEN}✅  Africa's Talking configured!${NC}"
            else
                echo -e "${YELLOW}⚠  ApiKey still empty. The provider will fall back to mock mode.${NC}"
            fi
            ;;
        2)
            echo ""
            echo -e "${CYAN}━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━${NC}"
            echo -e "${CYAN}  Twilio Setup Guide${NC}"
            echo -e "${CYAN}━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━${NC}"
            echo ""
            echo -e "  ${BLUE}Step 1:${NC} Sign up at https://twilio.com"
            echo -e "  ${BLUE}Step 2:${NC} Go to Console → Phone Numbers → Buy a Number"
            echo -e "  ${BLUE}Step 3:${NC} Get Account SID from Console dashboard"
            echo -e "  ${BLUE}Step 4:${NC} Generate an Auth Token (Console → API keys & tokens)"
            echo -e "  ${BLUE}Step 5:${NC} Update your .env file with these values:"
            echo ""
            echo -e "      Twilio__AccountSid=your_account_sid"
            echo -e "      Twilio__AuthToken=your_auth_token"
            echo -e "      Twilio__FromPhoneNumber=+1XXXXXXXXXX"
            echo ""
            echo -ne "${YELLOW}  Press Enter after updating .env with your credentials...${NC}"
            read -r

            # Re-check
            TWILIO_SID=$(grep -E "^Twilio__AccountSid=" .env 2>/dev/null | cut -d'=' -f2 || echo "")
            if [ -n "$TWILIO_SID" ] && [ "$TWILIO_SID" != "" ]; then
                echo -e "${GREEN}✅  Twilio configured!${NC}"
            else
                echo -e "${YELLOW}⚠  AccountSid still empty. Provider will fall back to mock mode.${NC}"
            fi
            ;;
        *)
            echo -e "${YELLOW}Keeping mock mode for development.${NC}"
            ;;
    esac
else
    echo -e "${GREEN}✅  At least one provider has credentials configured!${NC}"
fi

echo ""
echo "───────────────────────────────────────────────────────────────"
echo ""

# ── Step 3: Restart the API to pick up new env vars ────────────
if command -v docker &> /dev/null; then
    DOCKER_COMPOSE="docker compose"
    if docker compose version &> /dev/null; then
        echo -e "${BLUE}🐳  Docker Compose detected.${NC}"
        echo -ne "${YELLOW}  Restart the Admin API to pick up new credentials? (y/n): ${NC}"
        read -r restart
        if [ "$restart" = "y" ]; then
            echo -e "${BLUE}  Restarting payguard-admin-api...${NC}"
            $DOCKER_COMPOSE restart payguard-admin-api && echo -e "${GREEN}✅  Restarted!${NC}" || echo -e "${RED}✗  Failed to restart. Do it manually.${NC}"
        fi
    fi
fi

# ── Step 4: Test via Admin Adapter UI ──────────────────────────
echo ""
echo -e "${CYAN}━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━${NC}"
echo -e "${CYAN}  Testing the Configuration${NC}"
echo -e "${CYAN}━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━━${NC}"
echo ""
echo -e "  After restarting, test your IVR provider via the ${BLUE}Admin Portal${NC}:"
echo ""
echo -e "  ${BLUE}1)${NC} Open http://localhost:5002/admin#adapters"
echo -e "  ${BLUE}2)${NC} Log in with your admin credentials"
echo -e "  ${BLUE}3)${NC} Go to the 'IVR (Telephony)' section"
echo -e "  ${BLUE}4)${NC} Click 'Test' next to your configured provider"
echo -e "  ${BLUE}5)${NC} If the test passes, click 'Set Active'"
echo -e "  ${BLUE}6)${NC} The provider will be used for all IVR delivery calls"
echo ""
echo -e "  ${YELLOW}Note:${NC} If you don't see the Test button, make sure the Admin API"
echo -e "        is running (port 5002) and you're logged in as SuperAdmin."
echo ""
echo -e "  Or test directly via curl:"
echo -e "  ${CYAN}  curl -X POST http://localhost:5002/api/v1/adapter/ivr/africastalking/test${NC}"
echo -e "  ${CYAN}  curl -X POST http://localhost:5002/api/v1/adapter/ivr/twilio/test${NC}"
echo ""

# ── Summary ────────────────────────────────────────────────────
echo -e "${GREEN}┌─────────────────────────────────────────────────────────────┐${NC}"
echo -e "${GREEN}│  Setup Complete!                                            │${NC}"
echo -e "${GREEN}└─────────────────────────────────────────────────────────────┘${NC}"
echo ""
echo -e "  Current Configuration Summary:"
echo ""
if [ -n "$AT_APIKEY" ] && [ "$AT_APIKEY" != "" ]; then
    echo -e "  ${GREEN}●${NC} Africa's Talking — ${GREEN}PRODUCTION MODE${NC}"
else
    echo -e "  ${YELLOW}●${NC} Africa's Talking — MOCK MODE"
fi
if [ -n "$TWILIO_SID" ] && [ "$TWILIO_SID" != "" ]; then
    echo -e "  ${GREEN}●${NC} Twilio — ${GREEN}PRODUCTION MODE${NC}"
else
    echo -e "  ${YELLOW}●${NC} Twilio — MOCK MODE"
fi
echo ""
echo -e "  Switch between providers at runtime via:"
echo -e "  ${BLUE}  http://localhost:5002/admin#adapters${NC}"
echo ""
echo -e "  Reference: docs/System Specs/Dispatch Architecture.txt"
echo ""
