/**
 * PayGuard Waitlist API — Vercel Serverless Function
 *
 * Endpoint: POST /api/waitlist
 * 
 * ⚠️ STORAGE NOTE:
 * This function currently uses a JSON file at /tmp/payguard-waitlist/data.json
 * for persistence. This is EPHEMERAL — data may be lost on cold starts or
 * instance recycling.
 *
 * FOR PRODUCTION, replace with persistent storage:
 *   - Supabase (already in project stack): https://supabase.com/docs/guides/api
 *   - Vercel KV: https://vercel.com/docs/storage/vercel-kv
 *   - Airtable: https://airtable.com/developers/web/api/introduction
 *   - Resend (email): https://resend.com/docs/api-reference/emails/send-email
 *
 * 1. Install: npm install @supabase/supabase-js
 * 2. Set env vars: SUPABASE_URL, SUPABASE_SERVICE_KEY
 * 3. Replace the loadEntries/saveEntry/sendNotification functions below
 */

import { writeFileSync, readFileSync, existsSync, mkdirSync } from 'fs';
import { join } from 'path';

// Use /tmp — the only writable directory on Vercel's production infrastructure
const DATA_DIR = '/tmp/payguard-waitlist';
const DATA_FILE = join(DATA_DIR, 'data.json');

// ── Validation ────────────────────────────────────────────────────
function validate(data) {
  const errors = [];

  if (!data.firstName || typeof data.firstName !== 'string' || data.firstName.trim().length < 1) {
    errors.push({ field: 'firstName', message: 'First name is required' });
  }
  if (!data.lastName || typeof data.lastName !== 'string' || data.lastName.trim().length < 1) {
    errors.push({ field: 'lastName', message: 'Last name is required' });
  }
  if (!data.email || typeof data.email !== 'string') {
    errors.push({ field: 'email', message: 'Email is required' });
  } else if (!/^[^\s@]+@[^\s@]+\.[^\s@]+$/.test(data.email)) {
    errors.push({ field: 'email', message: 'Invalid email format' });
  }
  if (!data.role || !['buyer', 'seller', 'both', 'business'].includes(data.role)) {
    errors.push({ field: 'role', message: 'Valid role is required' });
  }
  if (data.phone && typeof data.phone === 'string' && data.phone.length > 0) {
    if (!/^[\d\s\-+()]{8,15}$/.test(data.phone)) {
      errors.push({ field: 'phone', message: 'Invalid phone format' });
    }
  }

  return errors;
}

// ── Storage helpers (ephemeral — file-based, /tmp only) ──────────
// For production, replace this section with a real database client.

function loadEntries() {
  try {
    if (existsSync(DATA_FILE)) {
      const raw = readFileSync(DATA_FILE, 'utf-8');
      return JSON.parse(raw);
    }
  } catch (err) {
    console.error('[Waitlist] Error loading entries:', err.message);
  }
  return [];
}

function saveEntry(entry) {
  try {
    if (!existsSync(DATA_DIR)) {
      mkdirSync(DATA_DIR, { recursive: true });
    }
    const entries = loadEntries();
    entries.push(entry);
    writeFileSync(DATA_FILE, JSON.stringify(entries, null, 2), 'utf-8');
    return entries.length;
  } catch (err) {
    console.error('[Waitlist] Error saving entry (filesystem may be read-only):', err.message);
    // Graceful degradation — log the entry at least
    console.log('[Waitlist] Entry data:', JSON.stringify(entry));
    return -1; // Signal that persistence didn't happen
  }
}

// ── Email notification helper (stub) ──────────────────────────────
async function sendNotification(entry) {
  /**
   * TODO: Connect to an email/Slack service for new signup notifications.
   *
   * Examples:
   *   // Resend (simple transactional email)
   *   const { Resend } = require('resend');
   *   const resend = new Resend(process.env.RESEND_API_KEY);
   *   await resend.emails.send({
   *     from: 'PayGuard <waitlist@payguard.ng>',
   *     to: 'team@payguard.com',
   *     subject: `New waitlist signup: ${entry.firstName} ${entry.lastName}`,
   *     text: `Email: ${entry.email}\nRole: ${entry.role}\nPhone: ${entry.phone || 'N/A'}`,
   *   });
   *
   *   // Slack webhook
   *   await fetch(process.env.SLACK_WEBHOOK_URL, {
   *     method: 'POST',
   *     headers: { 'Content-Type': 'application/json' },
   *     body: JSON.stringify({
   *       text: `New waitlist signup: ${entry.firstName} ${entry.lastName} (${entry.email})`
   *     }),
   *   });
   *
   *   // Supabase (persistent, recommended)
   *   // const { createClient } = require('@supabase/supabase-js');
   *   // const supabase = createClient(process.env.SUPABASE_URL, process.env.SUPABASE_SERVICE_KEY);
   *   // await supabase.from('waitlist').insert([{ ...entry, created_at: new Date().toISOString() }]);
   */

  console.log(`[Waitlist] New signup: ${entry.firstName} ${entry.lastName} <${entry.email}> (Role: ${entry.role})`);
  return true;
}

// ── Rate limiting (in-memory, per-IP) ─────────────────────────────
const rateLimitMap = new Map();
const RATE_LIMIT_MAX = 5;           // max signups per window
const RATE_LIMIT_WINDOW_MS = 60_000; // 1 minute window

function checkRateLimit(ip) {
  const now = Date.now();
  const entry = rateLimitMap.get(ip);
  if (!entry || now - entry.start > RATE_LIMIT_WINDOW_MS) {
    rateLimitMap.set(ip, { start: now, count: 1 });
    return true;
  }
  entry.count++;
  if (entry.count > RATE_LIMIT_MAX) {
    return false;
  }
  return true;
}

// ── Handler ───────────────────────────────────────────────────────
export default async function handler(req, res) {
  // Handle CORS preflight
  if (req.method === 'OPTIONS') {
    res.status(204).setHeader('Access-Control-Allow-Origin', '*')
      .setHeader('Access-Control-Allow-Methods', 'POST, OPTIONS')
      .setHeader('Access-Control-Allow-Headers', 'Content-Type')
      .end();
    return;
  }

  // Only accept POST
  if (req.method !== 'POST') {
    res.status(405).json({ error: 'Method not allowed' });
    return;
  }

  // Rate limit: 5 signups per IP per minute
  const clientIp = req.headers['x-forwarded-for']?.split(',')[0]?.trim() || 'unknown';
  if (!checkRateLimit(clientIp)) {
    res.status(429).json({ error: 'Too many requests. Please try again in a minute.' });
    return;
  }

  try {
    // Parse body
    const body = typeof req.body === 'string' ? JSON.parse(req.body) : (req.body || {});
    const data = {
      firstName: (body.firstName || '').trim(),
      lastName: (body.lastName || '').trim(),
      email: (body.email || '').trim().toLowerCase(),
      phone: (body.phone || '').trim() || null,
      role: body.role || '',
      source: body.source || 'payguard-landing-page',
      timestamp: new Date().toISOString(),
    };

    // Validate
    const errors = validate(data);
    if (errors.length > 0) {
      res.status(400).json({ error: 'Validation failed', details: errors });
      return;
    }

    // Check for duplicate email
    const existing = loadEntries();
    const duplicate = existing.find(
      (e) => e.email === data.email
    );
    if (duplicate) {
      res.status(200).json({
        message: 'You\'re already on the waitlist! We\'ll notify you at launch.',
        alreadyExists: true,
      });
      return;
    }

    // Save (may fail gracefully on ephemeral filesystem)
    const totalCount = saveEntry(data);

    // Send notification (fire-and-forget, non-blocking)
    sendNotification(data).catch((err) => {
      console.error('[Waitlist] Notification failed:', err.message);
    });

    // Always return success to the user — even if persistence failed
    res.status(201).json({
      message: 'Successfully joined the waitlist!',
      totalSignups: typeof totalCount === 'number' && totalCount > 0 ? totalCount : undefined,
      alreadyExists: false,
    });
  } catch (err) {
    console.error('[Waitlist] Error:', err);
    // Graceful — don't expose internal errors
    res.status(500).json({ error: 'Something went wrong. Please try again.' });
  }
}
