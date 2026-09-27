#!/usr/bin/env node
/**
 * Generates the four per-app status→tone tables from config/delivery-status-tones.json.
 *
 * Why a generator rather than a shared import: the four consumers are three different
 * stacks (vanilla ES-module-ish scripts served as static files, a Vite/TS app, and a
 * React Native app) with no common module system, no common build step, and one of them
 * living in a separate git repository. A single runtime import is not available to all of
 * them, so the table is generated instead and a test proves the generated copies are in
 * sync with the source.
 *
 *   node scripts/generate-status-tone-tables.mjs           # write the files
 *   node scripts/generate-status-tone-tables.mjs --check   # fail if any file is stale
 *
 * --check is what CI and tests/web/deliveryStatusTones.test.mjs use. Hand-editing a
 * generated file is not an error that TypeScript or the browser can catch, so it must be
 * caught here instead.
 */
import {readFileSync, writeFileSync, mkdirSync} from 'node:fs';
import {dirname, join} from 'node:path';
import {fileURLToPath} from 'node:url';

const ROOT = join(dirname(fileURLToPath(import.meta.url)), '..');
const SOURCE_PATH = join(ROOT, 'config', 'delivery-status-tones.json');

const table = JSON.parse(readFileSync(SOURCE_PATH, 'utf8'));
const states = table.states;
const stateNames = Object.keys(states);

const BANNER = (source, purpose) => `/**
 * GENERATED FILE -- DO NOT EDIT.
 *
 * Produced by scripts/generate-status-tone-tables.mjs from config/delivery-status-tones.json.
 * Edit the source and re-run:  node scripts/generate-status-tone-tables.mjs
 * A test fails if this file and the source disagree.
 *
 * ${purpose}
 */
`;

// ── web (PayGuard.Web, plain JS object) ───────────────────────────────────────

const webEntries = stateNames
  .map(name => {
    const row = states[name];
    return `    '${name}': ${JSON.stringify(row.web)},`;
  })
  .join('\n');

const webTable = `${BANNER('config/delivery-status-tones.json', 'PayGuard.Web — badge colour per status.')}
const DELIVERY_STATUS_TONES = {
${webEntries}
};

const FALLBACK_TONE = 'gray';

/**
 * Resolves a status to its badge colour, honouring the role-adaptive states.
 *
 * \`Funded\` and \`InProgress\` are the pair PAYGARD_DESIGN_SYSTEM_WEB.md calls out: blue to
 * the buyer (their money is committed) and green to the seller (the money is theirs and
 * the item still has to move). An unknown status falls back to grey rather than throwing,
 * because this runs while rendering a list and one unknown value must not blank the page.
 */
function statusToneFor(status, role) {
    const entry = DELIVERY_STATUS_TONES[status];
    if (entry === undefined || entry === null) return FALLBACK_TONE;
    if (typeof entry === 'string') return entry;
    const isSeller = String(role).toLowerCase() === 'seller';
    return isSeller ? entry.seller : entry.buyer;
}

if (typeof module !== 'undefined' && module.exports) {
    module.exports = {DELIVERY_STATUS_TONES, statusToneFor, FALLBACK_TONE};
}
`;

// ── adminApi (PayGuard.AdminApi, plain JS object) ─────────────────────────────

const adminApiEntries = stateNames
  .map(name => `    '${name}': '${states[name].adminApi}',`)
  .join('\n');

const adminApiTable = `${BANNER('config/delivery-status-tones.json', 'PayGuard.AdminApi — badge colour per status.')}
const ADMIN_STATUS_TONES = {
${adminApiEntries}
};

/**
 * Named adminStatusTone, not adminStatusColor: admin.js already exports a function called
 * adminStatusColor, and two same-named function declarations in two classic scripts would
 * silently overwrite each other on window. admin.js delegates to this one.
 */
function adminStatusTone(status) {
    return ADMIN_STATUS_TONES[status] || 'gray';
}

if (typeof module !== 'undefined' && module.exports) {
    module.exports = {ADMIN_STATUS_TONES, adminStatusTone};
}
`;

// ── adminWeb (Vite + TypeScript record) ───────────────────────────────────────

const adminWebEntries = stateNames
  .map(name => `  '${name}': '${states[name].adminWeb}',`)
  .join('\n');

const adminWebTable = `${BANNER('config/delivery-status-tones.json', 'PayGuard.AdminWeb — badge class per status.')}
/** Maps a transaction or delivery status to its badge class. */
export const STATUS_BADGE: Record<string, string> = {
${adminWebEntries}
};

/** Unknown statuses render neutral rather than unstyled. */
export function statusBadgeClass(status: string | null | undefined): string {
  return (status && STATUS_BADGE[status]) || 'badge-gray';
}
`;

// ── mobile (TypeScript record) ───────────────────────────────────────────────

const mobileEntries = stateNames
  .map(name => {
    const m = states[name].mobile;
    return `  '${name}': {bg: '${m.bg}', text: '${m.text}', icon: '${m.icon}' as IconName},`;
  })
  .join('\n');

const mobileTable = `${BANNER('config/delivery-status-tones.json', 'PayGuard.Mobile — background, text and icon per status.')}
import {IconName} from '../icons';

/**
 * Mobile pairs every status with an icon as well as a colour, so a status is never
 * communicated by colour alone. \`bg\` and \`text\` are theme token *names*; StatusBadge
 * resolves them against the active theme, which is what makes them work in dark mode.
 */
export type StatusTone = {bg: string; text: string; icon: IconName};

export const DELIVERY_STATUS_TONES: Record<string, StatusTone> = {
${mobileEntries}
};

/** Unknown statuses render neutral rather than unstyled. */
export function statusToneFor(status: string | null | undefined): StatusTone {
  return (status && DELIVERY_STATUS_TONES[status]) || {
    bg: 'accentLight',
    text: 'textSecondary',
    icon: 'Info' as IconName,
  };
}
`;

const TARGETS = [
  {
    path: join(ROOT, 'src', 'PayGuard.Web', 'wwwroot', 'app', 'status-tones.js'),
    content: webTable,
  },
  {
    path: join(ROOT, 'src', 'PayGuard.AdminApi', 'wwwroot', 'admin', 'status-tones.js'),
    content: adminApiTable,
  },
  {
    path: join(ROOT, 'src', 'PayGuard.AdminWeb', 'src', 'lib', 'statusTones.ts'),
    content: adminWebTable,
  },
  {
    path: join(ROOT, 'src', 'PayGuard.Mobile', 'src', 'constants', 'statusTones.ts'),
    content: mobileTable,
  },
];

const check = process.argv.includes('--check');
let stale = 0;

for (const {path, content} of TARGETS) {
  const relative = path.slice(ROOT.length + 1).replace(/\\/g, '/');
  let existing = null;
  try {
    existing = readFileSync(path, 'utf8');
  } catch {
    /* not generated yet */
  }
  if (existing === content) continue;
  stale++;
  if (check) {
    console.error(`stale: ${relative}`);
  } else {
    mkdirSync(dirname(path), {recursive: true});
    writeFileSync(path, content, 'utf8');
    console.log(`wrote  ${relative}`);
  }
}

if (check && stale > 0) {
  console.error(
    `\n${stale} generated file(s) are out of date with config/delivery-status-tones.json.\n` +
      `Run: node scripts/generate-status-tone-tables.mjs`,
  );
  process.exit(1);
}

if (!check) console.log(`\n${TARGETS.length} table(s) generated from ${stateNames.length} states.`);
