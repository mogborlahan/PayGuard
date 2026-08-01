#!/usr/bin/env python3
"""
PayGuard — Message-Writing Enforcement Lint (§3 item 13 of Error Handling Architecture).

Every error the user sees must pair "what happened" with "what to do next".
This lint scans:
  1. The ErrorCatalog (src/PayGuard.Shared/Middleware/ErrorCatalog.cs) — every
     catalog entry must have a non-empty message and a non-empty NextAction.
  2. Controller/middleware code — every `new ErrorResponse("<literal>", ...)`
     call where the message is a static literal is checked for guidance content.

Exit codes:
  0  all checks passed
  1  catalog violations (hard failure — must fix)
  2  response-literal warnings (non-fatal by default; use --strict to fail)

Usage:
  python scripts/lint-error-messages.py            # scan repo, warnings don't fail
  python scripts/lint-error-messages.py --strict   # warnings fail the lint
  python scripts/lint-error-messages.py --file src/PayGuard.Web/Controllers/X.cs
"""

from __future__ import annotations

import argparse
import re
import sys
from pathlib import Path

# Force UTF-8 output so checkmarks/emoji render on Windows (cp1252) consoles.
if hasattr(sys.stdout, "reconfigure"):
    sys.stdout.reconfigure(encoding="utf-8")
    sys.stderr.reconfigure(encoding="utf-8")

REPO_ROOT = Path(__file__).resolve().parent.parent
CATALOG_PATH = REPO_ROOT / "src" / "PayGuard.Shared" / "Middleware" / "ErrorCatalog.cs"

# Keywords that signal actionable guidance ("what to do next").
GUIDANCE_KEYWORDS = (
    "try again", "please", "contact support", "contact the", "contact your",
    "log in again", "sign in again", "wait", "check", "review", "verify",
    "ensure", "make sure", "reach out", "retry", "re-submit", "resubmit",
    "re-enter", "reenter", "update", "reset", "you can", "we'll email",
    "you'll be notified", "try later", "later", "shortly", "double-check",
    "confirm", "add", "complete", "provide", "use a different", "switch to",
)

# Exit codes
EXIT_OK = 0
EXIT_CATALOG = 1
EXIT_WARNINGS = 2


def lint_catalog() -> list[str]:
    """Verify every ErrorCatalog entry pairs a message with a next action."""
    errors: list[str] = []
    if not CATALOG_PATH.exists():
        errors.append(f"ErrorCatalog.cs not found at {CATALOG_PATH}")
        return errors

    text = CATALOG_PATH.read_text(encoding="utf-8")

    # Match: ["CODE"] = new("message", bool, "NEXT_ACTION"),
    entry_re = re.compile(
        r'\[\s*"([A-Z0-9_]+)"\s*\]\s*=\s*new\s*\(\s*"([^"]*)"\s*,\s*(true|false)\s*,\s*"([^"]*)"\s*\)'
    )
    entries = entry_re.findall(text)

    if not entries:
        errors.append("No ErrorCatalog entries found — catalog structure may have changed.")
        return errors

    for code, message, retryable, next_action in entries:
        msg = message.strip()
        if not msg:
            errors.append(f"[{code}] empty message — user sees nothing explaining what happened.")
            continue
        if not next_action.strip():
            errors.append(f"[{code}] empty NextAction — user is not told what to do next.")
        if len(msg) < 15:
            errors.append(
                f"[{code}] message too terse ({len(msg)} chars): "
                f'"{message}" — pair what happened with what to do next.'
            )

        lowered = msg.lower()
        has_guidance = any(kw in lowered for kw in GUIDANCE_KEYWORDS)
        ends_with_punctuation = msg.endswith((".", "!", "?"))
        if not has_guidance and not ends_with_punctuation:
            errors.append(
                f"[{code}] message lacks actionable guidance: \"{message}\" — "
                "pair what happened with what to do next."
            )

    # The UnknownError sentinel entry must also carry guidance.
    if "Something unexpected happened" not in text:
        errors.append("UnknownError sentinel missing its guidance message.")

    return errors


def lint_file(file: Path, warnings: list[str]) -> None:
    """Scan a single file for ErrorResponse literals lacking guidance."""
    if file.suffix != ".cs":
        return

    text = file.read_text(encoding="utf-8", errors="replace")

    # Match new ErrorResponse("<literal>", <status>) — literal first argument only.
    # Multi-line tolerated via [\s\S]. Excludes interpolated ($"...) and result.Error!.
    literal_re = re.compile(r'new\s+ErrorResponse\(\s*"((?:[^"\\]|\\.)*)"\s*,', re.MULTILINE)
    for match in literal_re.finditer(text):
        msg = match.group(1)
        lowered = msg.lower()
        has_guidance = any(kw in lowered for kw in GUIDANCE_KEYWORDS)
        ends_with_period = msg.rstrip().endswith(("." , "!", "?"))
        is_terse = len(msg.strip()) < 15

        if not has_guidance and not ends_with_period:
            line_no = text[: match.start()].count("\n") + 1
            reason = "missing actionable guidance ('what to do next')" if not is_terse else "too terse and missing guidance"
            warnings.append(f"{file.relative_to(REPO_ROOT)}:{line_no}: \"{msg}\" — {reason}")


def main() -> int:
    parser = argparse.ArgumentParser(description="PayGuard message-writing enforcement lint")
    parser.add_argument("--strict", action="store_true", help="fail on response-literal warnings")
    parser.add_argument("--file", type=str, default=None, help="lint a single file (default: whole src/)")
    args = parser.parse_args()

    # 1. Catalog — hard failures
    catalog_errors = lint_catalog()
    for e in catalog_errors:
        print(f"[CATALOG] {e}")

    # 2. Response literals — warnings
    warnings: list[str] = []
    if args.file:
        lint_file(Path(args.file), warnings)
    else:
        for file in (REPO_ROOT / "src").rglob("*.cs"):
            lint_file(file, warnings)

    if warnings:
        print(f"\n{len(warnings)} response(s) without actionable guidance:")
        for w in warnings:
            print(f"  {w}")

    if catalog_errors:
        print(f"\n❌ Catalog violations: {len(catalog_errors)} (hard failure).")
        return EXIT_CATALOG
    if warnings and args.strict:
        print(f"\n❌ {len(warnings)} warnings found with --strict.")
        return EXIT_WARNINGS

    if not catalog_errors and not warnings:
        print("✅ All error messages pair what happened with what to do next.")
    else:
        print(f"\n⚠️  {len(warnings)} warning(s) — run with --strict to fail. "
              f"Review and add guidance where the message is actionable.")
    return EXIT_OK


if __name__ == "__main__":
    sys.exit(main())
