#!/bin/sh
# Detects whether all STAGED changes are whitespace-only.
# Used by .githooks/commit-msg to block fix/feat commits that carry no
# functional change (pure whitespace churn) — history noise with no value.
#
# Exit codes:
#   0 - staged changes exist and are ALL whitespace-only (block-worthy)
#   1 - staged changes include real (non-whitespace) differences
#   2 - nothing is staged
#   3 - not inside a git work tree (usage error)

if ! git rev-parse --is-inside-work-tree >/dev/null 2>&1; then
    echo "ERROR: not inside a git work tree" >&2
    exit 3
fi

# Nothing staged at all.
if git diff --cached --quiet; then
    exit 2
fi

# Any non-whitespace differences? -w (--ignore-all-space) ignores in-line
# whitespace and --ignore-blank-lines ignores added/removed blank lines, so a
# clean result here means every staged change is pure whitespace churn.
if git diff --cached --ignore-all-space --ignore-blank-lines --quiet; then
    exit 0
fi

exit 1
