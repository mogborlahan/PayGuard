/**
 * PayGuard Mobile — Configuration
 *
 * Centralized configuration loaded from environment variables.
 * Uses react-native-config to read from .env files at build time.
 * Falls back to sensible defaults for local development.
 */

import Config from 'react-native-config';

// ── PayGuard Backend API ──────────────────────────────────────────────

/** Base URL of the PayGuard.Web API (without /api suffix) */
export const API_BASE_URL: string =
  Config.PAYGUARD_API_URL ||
  'http://localhost:5000';

// ── Prembly IdentityPass (KYC) ────────────────────────────────────────

/** Prembly configuration ID from dashboard */
export const PREMBLY_CONFIG_ID: string =
  Config.PREMBLY_CONFIG_ID ||
  'YOUR_CONFIG_ID';

/** Prembly widget key from dashboard */
export const PREMBLY_WIDGET_KEY: string =
  Config.PREMBLY_WIDGET_KEY ||
  'YOUR_WIDGET_KEY';


