# =============================================================================
# PayGuard Mobile (React Native) — Dockerfile
# =============================================================================
# Multi-stage build:
#   1. base     — Install JS dependencies
#   2. dev      — Metro bundler (hot-reload development server)
#   3. build    — Production JS bundle (for CI/CD or manual deployment)
#
# Usage:
#   docker compose -f docker-compose.mobile.yml up --build
#   # Metro bundler starts on port 8081
#
# For development, source files are mounted into the container so Metro
# detects changes and hot-reloads automatically.
# =============================================================================

# ── Stage 1: Base — Install dependencies ──────────────────────────────
FROM node:20-alpine AS base
WORKDIR /app

# Copy dependency manifests
COPY package.json package-lock.json* ./

# Install all dependencies (including devDependencies for dev builds)
RUN npm ci

# Copy source files that don't change frequently
COPY tsconfig.json babel.config.js app.json index.js ./
COPY App.tsx ./
COPY src/ ./src/

# ── Stage 2: Development — Metro bundler with hot-reload ──────────────
FROM base AS dev

# Install wget for health checks
RUN apk add --no-cache wget

# Expose Metro bundler port
EXPOSE 8081

# Health check — Metro responds to /status on port 8081
HEALTHCHECK --interval=15s --timeout=5s --start-period=10s --retries=3 \
  CMD wget --no-verbose --tries=1 --spider http://localhost:8081/status || exit 1

# Start Metro bundler in development mode
# Source files are mounted into /app/src at runtime for hot reload
CMD ["npx", "react-native", "start", "--port", "8081", "--host", "0.0.0.0"]

# ── Stage 3: Production Build — Generate JS bundle ────────────────────
FROM base AS build

# Build the JavaScript bundle for production (both platforms)
# Cache-busting: use --reset-cache for fresh builds
RUN npx react-native bundle \
        --platform android \
        --dev false \
        --entry-file index.js \
        --bundle-output /app/build/index.android.bundle \
        --assets-dest /app/build/assets && \
    npx react-native bundle \
        --platform ios \
        --dev false \
        --entry-file index.js \
        --bundle-output /app/build/index.ios.bundle \
        --assets-dest /app/build/assets

# Show build artifacts size
RUN du -sh /app/build/*

# ── Stage 4: CI Artifacts ─────────────────────────────────────────────
FROM scratch AS artifacts
COPY --from=build /app/build /build
