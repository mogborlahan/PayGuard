"""
Hoist react-native/no-inline-styles warnings out of the mobile app.

For every inline style expression in a .tsx/.ts file:
  - a purely-static `style={{...}}` object literal is moved into the style sheet JSX
    resolves against, deduped by normalized content;
  - static object literals *inside* style arrays (`style={[styles.x, {flex: 1}]}`) are
    replaced with references the same way, keeping the array;
  - objects with dynamic members are left as-is (they cannot move without changing
    behavior);
  - non-object expressions (ternaries, identifiers) are left alone.

The target style sheet is the one `styles.x` refs actually resolve to: themed files bind
`styles = useThemedStyles(makeStyles)`, so entries go into the makeStyles factory's
object; files without a factory get the static `const styles = StyleSheet.create` block.

Usage: python scripts/lint-inline-styles.py src/PayGuard.Mobile/src
Writes files in place. Idempotent.
"""
import os
import re
import sys


def find_matching(src: str, open_idx: int, open_ch: str = "{", close_ch: str = "}") -> int:
    """Index of the bracket matching the one AT open_idx. Nesting- and string-aware:
    find_matching_brace counts the bracket at open_idx as the opener, so callers must
    point it AT the opening bracket, not one past it."""
    depth = 0
    i = open_idx
    in_str = None
    while i < len(src):
        ch = src[i]
        if in_str:
            if ch == "\\":
                i += 2
                continue
            if ch == in_str:
                in_str = None
        elif ch in "'\"`":
            in_str = ch
        elif ch == open_ch:
            depth += 1
        elif ch == close_ch:
            depth -= 1
            if depth == 0:
                return i
        i += 1
    raise ValueError("unbalanced brackets")


def is_static_object(body: str) -> bool:
    """True when the object literal contains no identifiers/expressions — only keys and
    literal values (numbers, strings, percentages). Objects with nested object literals
    (shadowOffset etc.) do not match and are left alone."""
    stripped = re.sub(r"//[^\n]*", "", body)
    stripped = re.sub(r"/\*.*?\*/", "", stripped, flags=re.S)
    vals = re.sub(r"'[^']*'|\"[^\"]*\"", "''", stripped)
    vals = re.sub(r"(?:[A-Za-z_$][\w$]*|'[^']*')\s*:", "", vals)
    remaining = re.sub(r"[\s,]", "", vals)
    return re.fullmatch(r"(?:-?\d+(?:\.\d+)?|''|'[^']*')*", remaining) is not None


def camel_name(path_snippet: str) -> str:
    parts = re.split(r"[^A-Za-z0-9]+", path_snippet)
    parts = [p for p in parts if p]
    out = "".join(p[:1].upper() + p[1:] for p in parts)
    return out or "Style"


def insertion_target(out: str) -> int | None:
    """Offset just past the '{' of the StyleSheet.create block that JSX `styles.x` refs
    resolve to (factory first, static block second), or None if the file has neither."""
    fm = re.search(r"=>\s*StyleSheet\.create\(\{", out)
    if fm:
        return fm.end()
    sm = re.search(r"const styles = StyleSheet\.create\(\{", out)
    if sm:
        return sm.end()
    return None


class Hoister:
    """Collects deduped StyleSheet entries and rewrites inline style expressions."""

    def __init__(self, src: str):
        self.out = src
        # Keys from both conventions, any indent, lowercased — a generated name must
        # never collide with an existing key (duplicate keys are a TS error).
        self.existing = {k.lower() for k in re.findall(r"^\s+([a-zA-Z][\w]*)\s*:\s*\{", src, re.M)}
        self.by_norm: dict[str, str] = {}
        self.entries: dict[str, str] = {}
        self.changes = 0

    def name_for(self, inner: str) -> str:
        norm = re.sub(r"\s+", " ", inner)
        if norm in self.by_norm:
            return self.by_norm[norm]
        first_key = re.match(r"([A-Za-z_$][\w$]*)", inner)
        base = camel_name(first_key.group(1)) if first_key else "Style"
        name = base
        n = 2
        while name.lower() in self.existing:
            name = f"{base}{n}"
            n += 1
        self.existing.add(name.lower())
        self.by_norm[norm] = name
        self.entries[name] = inner
        return name

    def pass_bare_objects(self) -> None:
        """<anyStyle>={{ ... }} — replace the whole expression with styles.X. Matches any
        prop ending in 'style' (style, contentContainerStyle, titleStyle, ...): the lint
        rule reports ALL bare object literals in style props, whatever the prop name."""
        search_from = 0
        while True:
            m = re.compile(r"\b(\w*[sS]tyle)=\{\{").search(self.out, search_from)
            if not m:
                break
            # point at the object-literal '{' (m.end() - 1): starting a level shallow
            # makes the first '}' take depth negative and the scan swallow the file.
            open_idx = m.end() - 1
            try:
                close_idx = find_matching(self.out, open_idx)
            except ValueError:
                search_from = m.end()
                continue
            inner = self.out[open_idx + 1 : close_idx].strip()
            if not inner or not is_static_object(inner):
                search_from = close_idx + 1
                continue
            # close_idx closes the object literal; step to the outer JSX brace so the
            # replacement covers both brace pairs.
            outer_close = find_matching(self.out, m.start() + len(m.group(1)) + 1)
            name = self.name_for(inner)
            self.out = self.out[: m.start()] + f"{m.group(1)}={{styles.{name}}}" + self.out[outer_close + 1 :]
            self.changes += 1
            search_from = m.start() + 1

    def pass_array_members(self) -> None:
        """<anyStyle>={[ ... ]} — replace each STATIC top-level member object with styles.X,
        keeping the array. Dynamic members stay. Only direct members are considered:
        nested objects (shadowOffset: {width, height}) are skipped with their parent."""
        search_from = 0
        while True:
            m = re.compile(r"\b\w*[sS]tyle=\{\[").search(self.out, search_from)
            if not m:
                break
            arr_open = m.end() - 1
            try:
                arr_close = find_matching(self.out, arr_open, "[", "]")
            except ValueError:
                search_from = m.end()
                continue
            i = arr_open + 1
            while i < arr_close:
                brace = self.out.find("{", i, arr_close)
                if brace == -1:
                    break
                try:
                    close = find_matching(self.out, brace)
                except ValueError:
                    i = brace + 1
                    continue
                inner = self.out[brace + 1 : close].strip()
                if inner and is_static_object(inner):
                    name = self.name_for(inner)
                    ref = f"styles.{name}"
                    self.out = self.out[:brace] + ref + self.out[close + 1 :]
                    arr_close += len(ref) - (close + 1 - brace)
                    self.changes += 1
                    i = brace + len(ref)
                else:
                    i = close + 1
            search_from = arr_close + 1

    def finish(self) -> bool:
        if not self.changes:
            return False
        out = self.out
        im = re.search(r"import \{[^}]*\} from 'react-native'", out)
        if im and "StyleSheet" not in im.group(0):
            out = out.replace("from 'react-native'", ", StyleSheet } from 'react-native'", 1)
        insert_at = insertion_target(out)
        block = "".join(f"\n  {k}: {{ {v} }}," for k, v in self.entries.items())
        if insert_at is not None:
            out = out[:insert_at] + block + out[insert_at:]
        else:
            out = out.rstrip() + "\n\nconst styles = StyleSheet.create({" + block + "\n});\n"
        self.out = out
        return True


def process_file(path: str) -> int:
    src = open(path, encoding="utf-8").read()
    h = Hoister(src)
    h.pass_bare_objects()
    h.pass_array_members()
    if h.changes and h.finish() and h.out != src:
        open(path, "w", encoding="utf-8", newline="").write(h.out)
    return h.changes


def main():
    total = 0
    for root in sys.argv[1:]:
        for dirpath, _dirs, files in os.walk(root):
            if "node_modules" in dirpath:
                continue
            for f in files:
                if f.endswith((".tsx", ".ts")) and not f.endswith(".d.ts"):
                    p = os.path.join(dirpath, f)
                    try:
                        n = process_file(p)
                        if n:
                            print(f"{p}: {n} hoisted")
                            total += n
                    except Exception as e:  # noqa: BLE001
                        print(f"{p}: SKIPPED ({e})")
    print(f"total hoisted: {total}")


if __name__ == "__main__":
    main()
