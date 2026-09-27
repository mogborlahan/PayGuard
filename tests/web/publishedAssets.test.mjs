/**
 * Guards what the web app publishes (DD-T05, closing audit P2-02 / W-A2).
 *
 * `dotnet publish` copies `wwwroot` verbatim from the working tree — it does not
 * consult .gitignore and it does not consult this repo's build configuration. So
 * "is it committed?" is the wrong question; the only question that matters is
 * "does it sit under wwwroot?". `edit_add_fns.txt` was gitignored and therefore
 * invisible to `git status`, yet a local publish would have shipped it to
 * customers. W-A2 stripped these files once with nothing to stop them returning.
 *
 * The rule enforced here is an allowlist, not a denylist: a new file that nobody
 * thought about is exactly the case that got through before.
 *
 * Run: node --test "tests/web/*.test.mjs"
 */
import {test} from 'node:test';
import assert from 'node:assert/strict';
import {existsSync, readdirSync, readFileSync, statSync} from 'node:fs';
import {extname, join, relative} from 'node:path';
import {fileURLToPath} from 'node:url';

const ROOT = fileURLToPath(new URL('../../src/PayGuard.Web/wwwroot/', import.meta.url));

/** Everything under wwwroot is public, so the safe default is a closed list. */
const PUBLISHABLE = new Set([
  '.html', '.js', '.mjs', '.css', '.json', '.map',
  '.svg', '.png', '.jpg', '.jpeg', '.gif', '.webp', '.ico',
  '.woff', '.woff2', '.ttf', '.otf', '.eot',
]);

/**
 * Text files are allowed by exact path, not by extension.
 *
 * An extension allowlist for `.txt` is worthless here: the file that got through
 * (`edit_add_fns.txt`) was itself a `.txt`. Only the web standards a crawler is
 * expected to fetch are permitted, and only at the web root.
 */
const PUBLISHABLE_TEXT = new Set(['robots.txt', 'sitemap.txt']);

/** Dev tooling that was published by mistake, named so a regression is legible. */
const KNOWN_DEV_ASSETS = ['webrtc-rider.html', 'edit_add_fns.txt'];

/** The SIP password the dev rider client ships with. Must never reach a customer. */
const DEV_SIP_PASSWORD = 'testpassword';

function walk(dir) {
  return readdirSync(dir).flatMap(entry => {
    const full = join(dir, entry);
    return statSync(full).isDirectory() ? walk(full) : [full];
  });
}

const files = walk(ROOT).map(f => ({full: f, rel: relative(ROOT, f).replaceAll('\\', '/')}));
const read = f => readFileSync(f.full, 'utf8');
const textFiles = files.filter(f => ['.js', '.mjs', '.html', '.css'].includes(extname(f.rel)));

test('every badge class used in the markup exists in the stylesheet', () => {
  // `.badge-teal` was used by escrow.js for the "Directed" payment-link badge and no such
  // class was ever defined, so it rendered as bare unstyled text — a colour that looks
  // like a deliberate choice while conveying nothing. The only way to notice was to look at
  // the page, so this asks the stylesheet instead.
  const css = readFileSync(join(ROOT, 'app/app.css'), 'utf8');
  const defined = new Set([...css.matchAll(/^\.badge-([a-z-]+)\s*[,{]/gm)].map(m => m[1]));

  const used = new Set();
  for (const file of textFiles) {
    if (extname(file.rel) !== '.js') continue;
    for (const m of readFileSync(file.full, 'utf8').matchAll(/badge-([a-z-]+)/g)) used.add(m[1]);
  }
  // `badge-dot` is a structural class with no per-colour variant of its own.
  used.delete('dot');

  assert.ok(defined.size > 0, 'app.css defines no badge classes, so this test would pass vacuously');
  assert.ok(used.size > 0, 'no badge class is used, so this test would pass vacuously');

  const undefinedClasses = [...used].filter(c => !defined.has(c));
  assert.deepEqual(
    undefinedClasses,
    [],
    'badge classes used in the app but not defined in app.css: ' + undefinedClasses.join(', '),
  );
});

test('wwwroot is not empty — the walk actually found something to check', () => {
  assert.ok(files.length > 10, `expected a real asset tree, found ${files.length} files`);
  assert.ok(files.some(f => f.rel === 'app/index.html'), 'the app shell must be present');
});

test('no unpublished file sits under wwwroot', () => {
  const offenders = files
    .filter(f => {
      if (PUBLISHABLE_TEXT.has(f.rel)) return false;
      if (PUBLISHABLE.has(extname(f.rel).toLowerCase())) return false;
      return true;
    })
    .map(f => f.rel);
  assert.deepEqual(offenders, [],
    'these files would be downloadable in production; move them out of wwwroot or publish them on purpose');
});

test('the known dev assets are gone from the published tree', () => {
  for (const asset of KNOWN_DEV_ASSETS) {
    const present = files.filter(f => f.rel === asset || f.rel.endsWith('/' + asset));
    assert.deepEqual(present.map(f => f.rel), [], `${asset} must not be under wwwroot`);
  }
});

test('the Asterisk rider client is kept, but outside the published tree', () => {
  // It is a real dev tool for the opt-in WebRTC IVR adapter, not scratch, so it was
  // moved to asterisk-config/ rather than deleted. The trade is that its default
  // credential is no longer published — which is the whole reason for the move.
  const moved = fileURLToPath(new URL('../../asterisk-config/webrtc-rider.html', import.meta.url));
  assert.ok(existsSync(moved), 'the dev client must still exist, just not under wwwroot');
  assert.match(readFileSync(moved, 'utf8'), new RegExp(DEV_SIP_PASSWORD),
    'sanity: this is the credential-bearing file the move protects');
});

test('no password input is served with a pre-filled value', () => {
  // Attribute order is not guaranteed, so this reads each tag and asks about its parts
  // rather than pattern-matching one ordering — the ordering was exactly what made an
  // earlier version of this test pass vacuously.
  const offenders = [];
  for (const f of textFiles) {
    for (const tag of read(f).match(/<input\b[^>]*>/gi) || []) {
      if (!/type\s*=\s*["']password["']/i.test(tag)) continue;
      if (/\bvalue\s*=/i.test(tag)) offenders.push(f.rel + ' :: ' + tag.slice(0, 80));
    }
  }
  assert.deepEqual(offenders, [],
    'a password field pre-filled with a value hands the credential to every visitor');
});

test('no dev credential literal is served by the web app', () => {
  const hits = textFiles.filter(f => read(f).includes(DEV_SIP_PASSWORD)).map(f => f.rel);
  assert.deepEqual(hits, [], 'the dev SIP password must not appear anywhere under wwwroot');
});

test('no "Test App" branding is served', () => {
  const hits = textFiles.filter(f => /test app/i.test(read(f))).map(f => f.rel);
  assert.deepEqual(hits, [], 'customers must not be told they are using a test app');
});
