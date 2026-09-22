#!/usr/bin/env node
/**
 * Fails when a client asks for an API path that no controller serves.
 *
 * Why this exists: controller routes are versioned (`api/x` -> `api/v1/x`) by
 * VersionPrefixConvention, so a client path that forgets the `v1` segment is a
 * production 404 — axios rejects, the screen shows a generic failure, and
 * nothing in the build notices. Fourteen calls were in exactly that state
 * (payments, the mock-flow escrow helpers, score-appeal, and the sign-out
 * endpoint, which did not exist at all), and several sat two lines away from a
 * sibling call that used the correct path.
 *
 * Unlike scripts/generate-api-spec.mjs this needs no running host: it reads the
 * route templates out of controller source and the paths out of client source,
 * so it is fast enough to gate every PR.
 *
 *   node scripts/check-api-path-contract.mjs
 */
import {readFileSync, readdirSync, existsSync, statSync} from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const ROOT = path.join(path.dirname(fileURLToPath(import.meta.url)), '..');

const ROUTE_DIRS = ['src/PayGuard.Web/Controllers', 'src/PayGuard.AdminApi/Controllers'];
// Health readiness is registered as a minimal-API endpoint in Program.cs, not on a
// controller, so it has to be read from there or the check reports a false positive.
const ROUTE_PROGRAMS = ['src/PayGuard.Web/Program.cs', 'src/PayGuard.AdminApi/Program.cs'];
const CLIENT_DIRS = ['src/PayGuard.Mobile/src', 'src/PayGuard.AdminWeb/src'];
const CLIENT_EXTENSIONS = ['.ts', '.tsx', '.js', '.jsx'];

/** Must match VersionPrefixConvention.ExcludedControllers. */
const UNVERSIONED_CONTROLLERS = new Set(['PaystackWebhook', 'Health']);

/**
 * Paths the server declares with an absolute `~/api/...` template, which the
 * versioning convention deliberately skips. Naming them here means adding a new
 * one requires a deliberate edit rather than silently widening the check.
 */
const ALLOWED_UNVERSIONED = ['/api/trust-score/me', '/api/users/{x}/trust-badge'];

/** Sanity floors, so a moved directory fails loudly instead of passing vacuously. */
const MIN_ROUTES = 100;
const MIN_CLIENT_PATHS = 30;

const normalise = s =>
  s
    .replace(/\$\{[^}]*\}/g, '{x}')
    .replace(/\{\{[^}]+\}\}/g, '{x}')
    .replace(/\{[^}]+\}/g, '{x}')
    .replace(/^\/+|\/+$/g, '') // keys are compared without a leading or trailing slash
    .toLowerCase();

// ── authoritative routes from controller source ─────────────────────────────
const routes = new Map();
for (const dir of ROUTE_DIRS) {
  const abs = path.join(ROOT, dir);
  if (!existsSync(abs)) continue;
  for (const file of readdirSync(abs).filter(f => f.endsWith('.cs'))) {
    const source = readFileSync(path.join(abs, file), 'utf8');
    const controller = file.replace(/Controller\.cs$/, '');
    const slug = controller.toLowerCase();

    const declared = source.match(/\[Route\("([^"]+)"\)\]/);
    let base = (declared ? declared[1] : `api/[controller]`).replace(/\[controller\]/gi, slug);
    if (!base.startsWith('api/')) base = `api/${base}`;
    if (!UNVERSIONED_CONTROLLERS.has(controller) && !base.startsWith('api/v')) {
      base = `api/v1/${base.slice(4)}`;
    }

    for (const m of source.matchAll(/\[Http(Get|Post|Put|Patch|Delete)(?:\("([^"]*)"\))?\]/g)) {
      const template = m[2] ?? '';
      // A leading ~/ is an absolute override: it replaces the controller template.
      const full = template.startsWith('~/')
        ? template.slice(2)
        : [base, template].filter(Boolean).join('/');
      routes.set(normalise(full), `${m[1].toUpperCase()} ${file}`);
    }
  }
}

for (const file of ROUTE_PROGRAMS) {
  const abs = path.join(ROOT, file);
  if (!existsSync(abs)) continue;
  const source = readFileSync(abs, 'utf8');
  // MapHealthChecks("/x"), MapGet("/x"), MapPost("/x"), ...
  for (const m of source.matchAll(/Map(?:HealthChecks|Get|Post|Put|Delete)\(\s*"([^"]+)"/g)) {
    routes.set(normalise(m[1]), `MINIMAL api ${path.basename(file)}`);
  }
}

// ── client-referenced paths ─────────────────────────────────────────────────
function walk(dir, out = []) {
  for (const entry of readdirSync(dir)) {
    const abs = path.join(dir, entry);
    if (statSync(abs).isDirectory()) walk(abs, out);
    else if (CLIENT_EXTENSIONS.includes(path.extname(abs))) out.push(abs);
  }
  return out;
}

const clients = [];
for (const dir of CLIENT_DIRS) {
  const abs = path.join(ROOT, dir);
  if (!existsSync(abs)) continue;
  for (const file of walk(abs)) {
    const source = readFileSync(file, 'utf8');
    for (const m of source.matchAll(/['"`](\/api\/[^'"`\s]*)/g)) {
      clients.push({
        raw: m[1],
        key: normalise(m[1]),
        file: path.relative(ROOT, file).replace(/\\/g, '/'),
      });
    }
  }
}

const isReal = key => {
  if (routes.has(key)) return true;
  for (const route of routes.keys()) if (route.startsWith(`${key}/`)) return true;
  return false;
};

const allowed = key => ALLOWED_UNVERSIONED.some(a => normalise(a) === key);

const problems = [];
for (const {raw, key, file} of clients) {
  if (allowed(key)) continue;
  if (isReal(key)) continue;

  // A URL whose only variable is the trailing segment (the admin UI composes
  // `/api/v1/adapter${path}`) cannot be resolved statically. Check the static prefix
  // instead, so the dynamic form does not have to be allow-listed wholesale.
  const variableAtEnd = /\$\{[^}]*\}$/.test(raw);
  if (variableAtEnd && isReal(normalise(raw.slice(0, raw.indexOf('${'))))) continue;

  // Suggest the live routes under the same top-level segment so the fix is obvious.
  const prefix = key.split('/').slice(0, 2).join('/');
  const near = [...routes.keys()].filter(r => r.startsWith(prefix)).slice(0, 4);
  problems.push({raw, file, near});
}

console.log(
  `routes parsed from controller source: ${routes.size}\n` +
    `client-referenced /api paths: ${clients.length} (${new Set(clients.map(c => c.key)).size} distinct)`,
);

if (routes.size < MIN_ROUTES || clients.length < MIN_CLIENT_PATHS) {
  console.error(
    `\n::error::the scan found too little to be meaningful (routes=${routes.size}, ` +
      `client paths=${clients.length}). Did a controller or client directory move?\n`,
  );
  process.exit(1);
}

if (problems.length === 0) {
  console.log('OK — every client path matches a route');
  process.exit(0);
}

console.error(`\n::error::${problems.length} client path(s) match no controller route\n`);
for (const {raw, file, near} of problems) {
  console.error(`  ${raw}`);
  console.error(`    used by: ${file}`);
  console.error(
    `    live under that segment: ${near.length ? near.join(' | ') : '(nothing)'}`,
  );
  console.error('');
}
console.error(
  'Controller routes are versioned (`api/x` -> `api/v1/x`) except the Paystack webhook and the\n' +
    'health endpoints. Add the missing `v1` segment, or fix the route — and if the path is a real\n' +
    'absolute `~/api/...` route, add it to ALLOWED_UNVERSIONED in this script with a reason.\n',
);
process.exit(1);
