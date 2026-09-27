/**
 * Parity guards for the canonical status→tone table (DD-T06).
 *
 * Before this existed, four surfaces each carried their own hand-maintained map of the same
 * thirty-odd states. They had already drifted: `DispatchConfirmed`, `DeliveryConfirmed`,
 * `Completed` and `Disputed` were missing from web and admin entirely, and a fifth
 * hand-maintained map in the React admin knew nothing about any delivery sub-state, so
 * every delivery badge on its detail panel rendered grey.
 *
 * A single source of truth is only worth having if it cannot silently go stale, so these
 * tests assert the things a compiler cannot:
 *
 *   - the four generated files match what the generator would produce right now
 *     (hand-editing a generated file is invisible to `tsc` and to the browser);
 *   - every state the *server* can emit has a row (parsed from the C# enums, so adding an
 *     enum member fails here rather than rendering grey in production);
 *   - every colour and icon each app resolves actually exists in that app's CSS/theme;
 *   - no consumer has re-introduced its own inline map.
 *
 * Run: node --test "tests/web/*.test.mjs"
 */
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {readFileSync, existsSync} from 'node:fs';
import {execFileSync} from 'node:child_process';
import {fileURLToPath} from 'node:url';
import {join} from 'node:path';
import vm from 'node:vm';

const ROOT = fileURLToPath(new URL('../../', import.meta.url));
const read = (...parts) => readFileSync(join(ROOT, ...parts), 'utf8');

/**
 * Evaluates a generated table and returns its CommonJS exports.
 *
 * `require` would be ambiguous here: whether a .js file under wwwroot parses as CommonJS
 * or ESM depends on the nearest package.json "type", and the repo has both conventions in
 * play. A vm context with a `module`/`exports` shim removes the question entirely, and
 * still runs the real shipped code.
 */
function loadGenerated(...parts) {
  const module = {exports: {}};
  vm.runInNewContext(read(...parts), {module, exports: module.exports, console});
  return module.exports;
}

const table = JSON.parse(read('config', 'delivery-status-tones.json'));
const states = table.states;
const stateNames = Object.keys(states);

// ── helpers ───────────────────────────────────────────────────────────────────

/**
 * Extracts the members of a C# enum. Reading the enums rather than hardcoding the state
 * list is the whole point: this test fails when someone adds `DeliveryPanda = 19` and
 * forgets the clients, which is precisely how the four missing states got missing.
 */
function csharpEnumMembers(source, enumName) {
  const start = source.indexOf(`public enum ${enumName}`);
  assert.notEqual(start, -1, `${enumName} not found in the enums file`);
  const body = source.slice(start);
  const members = [];
  for (const line of body.split(/\r?\n/).slice(1)) {
    if (/^\}/.test(line)) break;
    const match = line.match(/^\s*([A-Za-z_]\w*)\s*=\s*-?\d+\s*,?\s*(\/\/.*)?$/);
    if (match) members.push(match[1]);
  }
  return members;
}

const enumSource = read('src', 'PayGuard.Shared', 'Enums', 'EscrowEnums.cs');

const SERVER_ENUMS = {
  TransactionStatus: csharpEnumMembers(enumSource, 'TransactionStatus'),
  DisputeStatus: csharpEnumMembers(enumSource, 'DisputeStatus'),
  DeliveryStatus: csharpEnumMembers(enumSource, 'DeliveryStatus'),
  ReturnStatus: csharpEnumMembers(enumSource, 'ReturnStatus'),
};

// ── 1. the source table itself ────────────────────────────────────────────────

test('every state has a tone and a token for all four consumers', () => {
  for (const [name, row] of Object.entries(states)) {
    assert.ok(row.tone, `${name} has no tone`);
    for (const app of ['web', 'adminApi', 'adminWeb', 'mobile']) {
      assert.ok(row[app] != null, `${name} has no ${app} token`);
    }
    // web may be a role-adaptive {buyer, seller} pair, but nothing else may be.
    if (typeof row.web === 'object') {
      assert.deepEqual(
        Object.keys(row.web).sort(),
        ['buyer', 'seller'],
        `${name} has a role-adaptive web token that is not a buyer/seller pair`,
      );
    }
  }
});

test('the role-adaptive pair is the one the web design system names', () => {
  const adaptive = stateNames.filter(n => typeof states[n].web === 'object');
  // PAYGARD_DESIGN_SYSTEM_WEB.md: "Funded/InProgress → blue (buyer) / green (seller)".
  assert.deepEqual(adaptive.sort(), ['Funded', 'InProgress']);
  for (const name of adaptive) {
    assert.equal(states[name].web.buyer, 'blue', `${name}: buyer must read as blue`);
    assert.equal(states[name].web.seller, 'green', `${name}: seller must read as green`);
  }
});

test('the four states that were missing everywhere are now all present', () => {
  // DD-11's finding, named in the plan. Each of these rendered grey on web or admin.
  for (const name of ['DispatchConfirmed', 'DeliveryConfirmed', 'Completed', 'Disputed']) {
    assert.ok(states[name], `${name} is missing from the table`);
  }
});

// ── 1b. the tone → token rule (DD-T07) ────────────────────────────────────────

const rule = table.toneTokens;
const COLOUR_ONLY_APPS = ['web', 'adminApi', 'adminWeb'];

test('the tone vocabulary is complete and every tone has tokens for every consumer', () => {
  const tones = new Set(Object.values(states).map(r => r.tone));
  for (const tone of tones) {
    assert.ok(rule[tone], `tone "${tone}" has no entry in toneTokens`);
    for (const app of COLOUR_ONLY_APPS) {
      assert.ok(rule[tone][app], `tone "${tone}" has no ${app} token`);
    }
    assert.ok(rule.mobile[tone], `tone "${tone}" has no mobile token`);
  }
  // The rule must be load-bearing: a state that took no part in the DD-T07 reconciliation
  // has to satisfy it too, or the rule only describes the rows someone happened to touch.
  assert.ok(Object.keys(states).length > 20);
});

test('no state deviates from the tone→token rule without declaring an exception', () => {
  const undeclared = [];
  for (const [name, row] of Object.entries(states)) {
    const exceptions = row.exceptions || [];
    for (const app of COLOUR_ONLY_APPS) {
      const expected = rule[row.tone][app];
      // The role-adaptive web states are an object, not a string, and are declared.
      if (typeof row[app] === 'object') continue;
      if (row[app] !== expected && !exceptions.includes(app)) {
        undeclared.push(`${name} (${row.tone}): ${app} is ${row[app]}, rule says ${expected}`);
      }
    }
    const expectedMobile = rule.mobile[row.tone];
    if (
      (row.mobile.bg !== expectedMobile.bg || row.mobile.text !== expectedMobile.text) &&
      !exceptions.includes('mobile')
    ) {
      undeclared.push(
        `${name} (${row.tone}): mobile is ${row.mobile.bg}/${row.mobile.text}, ` +
          `rule says ${expectedMobile.bg}/${expectedMobile.text}`,
      );
    }
  }
  assert.deepEqual(undeclared, [], `undeclared deviations from the rule:\n  ${undeclared.join('\n  ')}`);
});

test('every declared exception explains itself', () => {
  for (const [name, row] of Object.entries(states)) {
    if (!row.exceptions || row.exceptions.length === 0) continue;
    assert.ok(row.note, `${name} declares exceptions but has no note saying why`);
    for (const app of row.exceptions) {
      assert.ok(COLOUR_ONLY_APPS.includes(app) || app === 'mobile', `${name}: unknown app "${app}"`);
    }
  }
});

test('the states DD-T07 reconciled now agree across all four apps', () => {
  // Each of these had at least two apps disagreeing. The reconciliation is the deliverable;
  // this is the assertion that it stuck.
  const reconciled = {
    Delivered: {tone: 'waiting', mobile: 'warningLight'},
    Refunded: {tone: 'refunded', mobile: 'muted'},
    Cancelled: {tone: 'cancelled', mobile: 'muted'},
    Rejected: {tone: 'problem', mobile: 'dangerLight'},
    Dismissed: {tone: 'cancelled', mobile: 'muted'},
    InTransit: {tone: 'moving', mobile: 'infoLight'},
    Dispatched: {tone: 'moving', mobile: 'infoLight'},
    DispatchConfirmed: {tone: 'moving', mobile: 'infoLight'},
    InProgress: {tone: 'secured', mobile: 'infoLight'},
  };
  for (const [name, expected] of Object.entries(reconciled)) {
    const row = states[name];
    assert.equal(row.tone, expected.tone, `${name}: tone changed`);
    assert.equal(row.adminApi, rule[expected.tone].adminApi, `${name}: adminApi`);
    assert.equal(row.adminWeb, rule[expected.tone].adminWeb, `${name}: adminWeb`);
    assert.equal(row.mobile.bg, expected.mobile, `${name}: mobile background`);
  }
  // Green is now reserved for `done`: nothing in motion is green anywhere.
  for (const name of ['InTransit', 'Dispatched', 'DispatchConfirmed']) {
    assert.ok(
      states[name].web !== 'green' && states[name].adminApi !== 'green',
      `${name} is green again, which reads as finished`,
    );
  }
});

test('no note still advertises a divergence that has been reconciled', () => {
  // The notes are the human-readable record; a stale "DIVERGENCE" note is how the next
  // person re-investigates something that is already decided.
  const stale = [];
  for (const [name, row] of Object.entries(states)) {
    if (row.note && /\bDIVERGENCE\b/.test(row.note)) stale.push(name);
  }
  assert.deepEqual(stale, [], `notes still calling something a divergence: ${stale.join(', ')}`);
});

// ── 2. coverage of what the server can actually emit ──────────────────────────
test('every state the server can emit has a row', () => {  const missing = [];
  for (const [enumName, members] of Object.entries(SERVER_ENUMS)) {
    for (const member of members) {
      if (!states[member]) missing.push(`${enumName}.${member}`);
    }
  }
  assert.deepEqual(missing, [], `server states with no tone: ${missing.join(', ')}`);
});

test('the C# enums were actually parsed, so the coverage test cannot pass vacuously', () => {
  // Without this, a failed regex would yield zero members and the test above would pass
  // while proving nothing.
  for (const [enumName, members] of Object.entries(SERVER_ENUMS)) {
    assert.ok(members.length >= 5, `${enumName} parsed only ${members.length} members`);
  }
  assert.ok(SERVER_ENUMS.DeliveryStatus.includes('DispatchLocked'));
  assert.ok(SERVER_ENUMS.TransactionStatus.includes('PayoutSettled'));
});

test('every state any consumer used to map by hand is still mapped', () => {
  // The four hand-maintained maps this table replaced, transcribed. A state dropped here
  // would not fail any build — it would simply start rendering grey.
  const legacy = [
    // web app.js statusBadge
    'Released', 'Verified', 'Active', 'Resolved', 'Funded', 'Delivered', 'Dispatched',
    'InTransit', 'Used', 'Pending', 'AwaitingFunding', 'InProgress', 'UnderReview', 'Open',
    'DispatchPinIssued', 'DispatchCallInProgress', 'DeliveryCallInProgress',
    'PayoutInitiated', 'RiderArrived', 'Cancelled', 'Refunded', 'Rejected', 'Dismissed',
    'Expired', 'Revoked', 'DispatchLocked', 'DeliveryLocked', 'DeliveryOverdue',
    'DeliveryDisputed', 'PayoutFailed', 'Incomplete', 'PayoutSettled', 'Created',
    'AwaitingDispatch', 'NotSubmitted',
    // mobile StatusBadge
    'DeliveryConfirmed', 'DispatchConfirmed', 'Completed', 'Disputed',
    // adminApi adminStatusColor
    'DispatchSubmitted',
  ];
  const missing = legacy.filter(name => !states[name]);
  assert.deepEqual(missing, [], `regressed to the grey fallback: ${missing.join(', ')}`);
});

test('computeDisplayStatus headlines are in the table', () => {
  // EscrowService.ComputeDisplayStatus layers "Dispatched" on top of a funded or
  // in-progress transaction that has an active delivery record. It is not an enum member,
  // so nothing else would catch it being absent.
  const service = read('src', 'PayGuard.Escrow', 'Infrastructure', 'EscrowService.cs');
  assert.match(service, /return "Dispatched";/);
  assert.ok(states.Dispatched, '"Dispatched" is not in the table');
});

// ── 3. the generated files are not stale ─────────────────────────────────────

test('all four generated tables are in sync with the source', () => {
  // `--check` is the same code path CI uses; a non-zero exit means someone hand-edited a
  // generated file (or added a state without regenerating).
  let output = '';
  let failed = false;
  try {
    output = execFileSync(
      process.execPath,
      [join(ROOT, 'scripts', 'generate-status-tone-tables.mjs'), '--check'],
      {cwd: ROOT, encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe']},
    );
  } catch (e) {
    failed = true;
    output = `${e.stdout || ''}${e.stderr || ''}`;
  }
  assert.equal(failed, false, `generated tables are stale — re-run the generator.\n${output}`);
});

test('every generated file exists and says it is generated', () => {
  const files = [
    ['src', 'PayGuard.Web', 'wwwroot', 'app', 'status-tones.js'],
    ['src', 'PayGuard.AdminApi', 'wwwroot', 'admin', 'status-tones.js'],
    ['src', 'PayGuard.AdminWeb', 'src', 'lib', 'statusTones.ts'],
    ['src', 'PayGuard.Mobile', 'src', 'constants', 'statusTones.ts'],
  ];
  for (const parts of files) {
    const full = join(ROOT, ...parts);
    assert.ok(existsSync(full), `${parts.join('/')} does not exist`);
    assert.match(readFileSync(full, 'utf8'), /GENERATED FILE -- DO NOT EDIT/);
  }
});

// ── 4. the tokens resolve to things that exist ───────────────────────────────

const WEB_BADGE_CLASSES = new Set(
  [...read('src', 'PayGuard.Web', 'wwwroot', 'app', 'app.css').matchAll(
    /^\.badge-([a-z]+)\s*\{/gm,
  )].map(m => m[1]),
);

const ADMIN_BADGE_CLASSES = new Set(
  [...read('src', 'PayGuard.AdminApi', 'wwwroot', 'admin', 'admin.css').matchAll(
    /^\.badge-([a-z]+)\s*[,{]/gm,
  )].map(m => m[1]),
);

test('every web token is a badge class that exists in app.css', () => {
  const bad = [];
  for (const [name, row] of Object.entries(states)) {
    const values = typeof row.web === 'object' ? Object.values(row.web) : [row.web];
    for (const value of values) {
      if (!WEB_BADGE_CLASSES.has(value)) bad.push(`${name} → .badge-${value}`);
    }
  }
  assert.deepEqual(bad, [], `web tokens with no CSS class: ${bad.join(', ')}`);
});

test('every adminApi token is a badge colour that exists in admin.css', () => {
  const bad = [];
  for (const [name, row] of Object.entries(states)) {
    if (!ADMIN_BADGE_CLASSES.has(row.adminApi)) bad.push(`${name} → ${row.adminApi}`);
  }
  assert.deepEqual(bad, [], `adminApi tokens with no CSS class: ${bad.join(', ')}`);
});

const ICON_NAMES = new Set(
  [...read('src', 'PayGuard.Mobile', 'src', 'icons.tsx').matchAll(/^ {2}(\w+): createIcon/gm)].map(
    m => m[1],
  ),
);

const THEME_COLOR_NAMES = (() => {
  // Top-level keys of `export const Colors` only. The `light`/`dark` sub-palettes are not
  // colour strings and must never be handed to a backgroundColor prop.
  const source = read('src', 'PayGuard.Mobile', 'src', 'theme', 'index.ts');
  const start = source.indexOf('export const Colors = {');
  const names = new Set();
  let depth = 0;
  for (const line of source.slice(start).split(/\r?\n/).slice(1)) {
    if (/^\};/.test(line)) break;
    if (depth === 0) {
      const match = line.match(/^ {2}(\w+):/);
      if (match) names.add(match[1]);
    }
    depth += (line.match(/[{[(]/g) || []).length - (line.match(/[}\])]/g) || []).length;
  }
  return names;
})();

/** Token names StatusBadge.tsx resolves specially, rather than as a Colors key. */
const MOBILE_ALIASES = new Set(['muted', 'textMuted', 'textSecondary']);

test('every mobile icon exists in the icon set', () => {
  const bad = [];
  for (const [name, row] of Object.entries(states)) {
    if (!ICON_NAMES.has(row.mobile.icon)) bad.push(`${name} → ${row.mobile.icon}`);
  }
  assert.deepEqual(bad, [], `mobile icons that do not exist: ${bad.join(', ')}`);
});

test('every mobile colour token resolves to a real theme colour', () => {
  const bad = [];
  for (const [name, row] of Object.entries(states)) {
    for (const token of [row.mobile.bg, row.mobile.text]) {
      if (!THEME_COLOR_NAMES.has(token) && !MOBILE_ALIASES.has(token)) {
        bad.push(`${name} → ${token}`);
      }
    }
  }
  assert.deepEqual(bad, [], `mobile colour tokens that resolve to nothing: ${bad.join(', ')}`);
});

test('the theme and icon sets were actually parsed', () => {
  assert.ok(THEME_COLOR_NAMES.has('warningLight'), 'theme parse produced no light tokens');
  assert.ok(THEME_COLOR_NAMES.has('infoLight'));
  assert.ok(THEME_COLOR_NAMES.has('successLight'));
  assert.ok(THEME_COLOR_NAMES.has('dangerLight'));
  assert.ok(ICON_NAMES.has('Clock') && ICON_NAMES.has('AlertTriangle'));
});

// ── 5. the consumers really consume it ───────────────────────────────────────

test('no consumer still carries its own status→colour map', () => {
  // The drift this task exists to stop starts with someone adding "just one more state"
  // to a local switch. These assertions are what make that visible in review.
  const webApp = read('src', 'PayGuard.Web', 'wwwroot', 'app', 'app.js');
  const badge = webApp.slice(webApp.indexOf('function statusBadge'));
  assert.ok(
    !/AwaitingFunding\s*:\s*['"]/.test(badge.slice(0, 600)),
    'statusBadge has an inline map again — it should call statusToneFor()',
  );
  assert.match(badge.slice(0, 600), /statusToneFor\(/);

  const admin = read('src', 'PayGuard.AdminApi', 'wwwroot', 'admin', 'admin.js');
  const adminFn = admin.slice(admin.indexOf('function adminStatusColor'));
  assert.match(adminFn.slice(0, 300), /adminStatusTone\(/);
  assert.ok(
    !/PayoutFailed\s*\|\|/.test(adminFn.slice(0, 300)),
    'adminStatusColor has an inline chain again',
  );

  const mobile = read('src', 'PayGuard.Mobile', 'src', 'components', 'StatusBadge.tsx');
  assert.match(mobile, /from '\.\.\/constants\/statusTones'/);
  const getConfig = mobile.slice(mobile.indexOf('const getConfig'));
  assert.ok(
    !/case 'DispatchPinIssued'/.test(getConfig),
    'StatusBadge has a switch statement again — it should call statusToneFor()',
  );

  const adminWeb = read('src', 'PayGuard.AdminWeb', 'src', 'views', 'Transactions.tsx');
  assert.match(adminWeb, /from '\.\.\/lib\/statusTones'/);
  assert.ok(
    !/const STATUS_BADGE: Record<string, string> = \{/.test(adminWeb),
    'Transactions.tsx defines its own STATUS_BADGE again',
  );
});

test('the generated web table honours the role, not just the state', () => {
  // Executes the real generated file. A string-matching test would pass even if
  // statusToneFor ignored its second argument.
  const {statusToneFor} = loadGenerated(
    'src', 'PayGuard.Web', 'wwwroot', 'app', 'status-tones.js',
  );

  assert.equal(statusToneFor('Funded', 'Buyer'), 'blue');
  assert.equal(statusToneFor('Funded', 'Seller'), 'green');
  assert.equal(statusToneFor('InProgress', 'buyer'), 'blue');
  assert.equal(statusToneFor('InProgress', 'SELLER'), 'green');
  // Non-adaptive states ignore the role entirely.
  assert.equal(statusToneFor('DispatchLocked', 'Buyer'), 'red');
  assert.equal(statusToneFor('DispatchLocked', 'Seller'), 'red');
  // And an unknown state must not blank a list page.
  assert.equal(statusToneFor('Status(99)', 'Buyer'), 'gray');
  assert.equal(statusToneFor(undefined, 'Buyer'), 'gray');
});

test('the generated admin table resolves and defaults rather than returning blue', () => {
  // The old adminStatusColor returned blue for anything unrecognised, which meant a typo
  // or a new state silently read as "in progress" instead of "unknown".
  const {adminStatusTone} = loadGenerated(
    'src', 'PayGuard.AdminApi', 'wwwroot', 'admin', 'status-tones.js',
  );
  assert.equal(adminStatusTone('PayoutFailed'), 'red');
  assert.equal(adminStatusTone('Status(99)'), 'gray');
});
