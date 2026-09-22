#!/usr/bin/env node
/**
 * Regenerates docs/api/swagger-spec.json.
 *
 * PayGuard serves two OpenAPI documents — PayGuard.Web on :5001 and
 * PayGuard.AdminApi on :5002 — each documenting only its own controllers. The
 * committed spec is a single combined file, so it cannot be produced by either
 * app alone: dumping only the Web document silently drops every /api/v1/admin/*
 * path. This script fetches both and merges them.
 *
 * Both documents are served in Development only (Program.cs gates UseSwagger on
 * `!IsProduction()`), so start the stack first:
 *
 *   docker compose up -d
 *
 * Then:
 *
 *   node scripts/generate-api-spec.mjs                  # write the file
 *   node scripts/generate-api-spec.mjs --check          # verify it is current, exit 1 if not
 *   node scripts/generate-api-spec.mjs --check-coverage # every path a reachable app serves is in it
 *                                                       # (works with either app alone — for CI)
 *
 * Override the sources when the apps are somewhere else (a locally-run Web host
 * on a spare port, a remote dev box):
 *
 *   WEB_SWAGGER=http://localhost:5108/swagger/v1/swagger.json \
 *   ADMIN_SWAGGER=http://localhost:5002/swagger/v1/swagger.json \
 *   node scripts/generate-api-spec.mjs
 */
import {writeFileSync, readFileSync, existsSync} from 'node:fs';
import path from 'node:path';
import {fileURLToPath} from 'node:url';

const OUT = path.join(
  path.dirname(fileURLToPath(import.meta.url)),
  '..',
  'docs',
  'api',
  'swagger-spec.json',
);

const SOURCES = {
  'PayGuard.Web': process.env.WEB_SWAGGER || 'http://localhost:5001/swagger/v1/swagger.json',
  'PayGuard.AdminApi':
    process.env.ADMIN_SWAGGER || 'http://localhost:5002/swagger/v1/swagger.json',
};

/**
 * The apps do not configure an OpenAPI info block, so whatever they emit would
 * otherwise be thrown away on every regeneration. This is the curated one.
 */
const INFO = {
  title: 'PayGuard API',
  description:
    'Escrow payment platform API — manages escrow transactions, disputes, KYC verification, ' +
    'delegations, payments and admin operations.\n\n' +
    'Served by two hosts: PayGuard.Web (the /api/v1/admin/* paths live on PayGuard.AdminApi; ' +
    'everything else on PayGuard.Web). Controller routes are versioned — `/api/x` becomes ' +
    '`/api/v1/x` — except the Paystack webhook and the health endpoints, which must keep stable ' +
    'URLs for external systems and monitoring. Paths are case-insensitive in ASP.NET routing, so ' +
    'the PascalCase segments below (`/api/v1/Auth/...`) match `/api/v1/auth/...`.',
  contact: {name: 'PayGuard Support', email: 'support@payguard.com'},
  version: 'v1',
};

const SERVERS = [
  {url: 'http://localhost:5001', description: 'User API (local development)'},
  {url: 'http://localhost:5002', description: 'Admin API (local development)'},
];

const check = process.argv.includes('--check');
const checkCoverage = process.argv.includes('--check-coverage');

/**
 * One-way containment check: every path the reachable app(s) serve must already be in
 * the committed file. Unlike --check this does not need both apps, so a CI job that
 * boots only PayGuard.Web can still catch the spec sliding behind the API — which is
 * how it fell 73 endpoints behind without anyone noticing.
 */
if (checkCoverage) {
  if (!existsSync(OUT)) fail(`no spec at ${OUT} to compare against`);
  const committed = new Set(Object.keys(JSON.parse(readFileSync(OUT, 'utf8')).paths));
  let missing = 0;

  for (const [label, url] of Object.entries(SOURCES)) {
    let spec;
    try {
      spec = await fetchSpec(label, url);
    } catch {
      console.log(`skipped ${label} (${url} unreachable)`);
      continue;
    }
    const absent = Object.keys(spec.paths).filter(p => !committed.has(p));
    console.log(`${label}: ${Object.keys(spec.paths).length} paths served, ${absent.length} missing`);
    for (const p of absent.slice(0, 20)) console.log(`    ${p}`);
    if (absent.length > 20) console.log(`    … and ${absent.length - 20} more`);
    missing += absent.length;
  }

  if (missing) {
    fail(
      `${missing} path(s) are served but absent from ${path.relative(process.cwd(), OUT)}.\n` +
        `  Regenerate with: node scripts/generate-api-spec.mjs`,
    );
  }
  console.log(`covered: ${path.relative(process.cwd(), OUT)} documents everything served`);
  process.exit(0);
}

async function fetchSpec(label, url) {
  let res;
  try {
    res = await fetch(url);
  } catch (err) {
    throw new Error(
      `could not reach ${label} at ${url} — ${err.message}\n` +
        `  Swagger is served in Development only. Start the stack (docker compose up -d) ` +
        `or point WEB_SWAGGER / ADMIN_SWAGGER at a running host.`,
    );
  }
  if (!res.ok) throw new Error(`${label} at ${url} returned HTTP ${res.status}`);
  const text = await res.text();
  try {
    return JSON.parse(text);
  } catch {
    throw new Error(`${label} at ${url} did not return JSON (got ${text.slice(0, 120)}…)`);
  }
}

function fail(message) {
  console.error(`\nerror: ${message}\n`);
  process.exit(1);
}

/** Merge a keyed collection, refusing silently-different definitions under one key. */
function mergeByKey(label, maps, collect) {
  const out = {};
  for (const [source, map] of maps) {
    for (const [key, value] of Object.entries(map ?? {})) {
      if (key in out && JSON.stringify(out[key]) !== JSON.stringify(value)) {
        collect.push({label, key, source});
        continue;
      }
      out[key] = value;
    }
  }
  return out;
}

const specs = [];
for (const [label, url] of Object.entries(SOURCES)) {
  try {
    specs.push([label, await fetchSpec(label, url)]);
  } catch (err) {
    fail(err.message);
  }
}

const versions = [...new Set(specs.map(([, s]) => s.openapi))];
if (versions.length !== 1) {
  fail(`the apps disagree on the OpenAPI version: ${versions.join(', ')}`);
}

const conflicts = [];
const paths = mergeByKey('path', specs.map(([l, s]) => [l, s.paths]), conflicts);
const schemas = mergeByKey(
  'schema',
  specs.map(([l, s]) => [l, s.components?.schemas]),
  conflicts,
);

if (conflicts.length) {
  const lines = conflicts.map(c => `  ${c.label} "${c.key}" differs in ${c.source}`).join('\n');
  fail(
    `the two documents define the same ${conflicts[0].label} differently:\n${lines}\n\n` +
      `  Merging would silently prefer one definition and produce a spec that is wrong about ` +
      `the other. Give the shared type distinct names, or split this file into one spec per app.`,
  );
}

const tags = [
  ...new Set(specs.flatMap(([, s]) => (s.tags ?? []).map(t => t.name))),
]
  .sort((a, b) => a.localeCompare(b))
  .map(name => ({name}));

const merged = {
  openapi: versions[0],
  info: INFO,
  servers: SERVERS,
  paths: Object.fromEntries(Object.entries(paths).sort(([a], [b]) => a.localeCompare(b))),
  components: {schemas},
  tags,
};

const json = JSON.stringify(merged, null, 2) + '\n';

const counts = specs
  .map(([label, s]) => `${label} ${Object.keys(s.paths).length} paths`)
  .join(', ');
console.log(
  `merged ${counts} -> ${Object.keys(paths).length} paths, ${Object.keys(schemas).length} schemas`,
);

if (check) {
  const current = existsSync(OUT) ? readFileSync(OUT, 'utf8') : null;
  if (current === json) {
    console.log(`up to date: ${path.relative(process.cwd(), OUT)}`);
    process.exit(0);
  }
  console.error(
    `\nstale: ${path.relative(process.cwd(), OUT)} does not match the running apps.\n` +
      `  Regenerate with: node scripts/generate-api-spec.mjs\n`,
  );
  process.exit(1);
}

writeFileSync(OUT, json);
console.log(`wrote ${path.relative(process.cwd(), OUT)}`);
