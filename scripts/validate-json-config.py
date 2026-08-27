#!/usr/bin/env python3
"""Validate tracked ASP.NET configuration JSON files."""

from pathlib import Path
import json
import sys

files = sorted(
    path
    for root in (Path("src/PayGuard.Web"), Path("src/PayGuard.AdminApi"))
    for path in root.glob("appsettings*.json")
)

if not files:
    print("No application configuration files found", file=sys.stderr)
    raise SystemExit(1)

failed = False
for path in files:
    try:
        with path.open(encoding="utf-8") as stream:
            json.load(stream)
        print(f"OK {path}")
    except (OSError, json.JSONDecodeError) as exc:
        print(f"INVALID {path}: {exc}", file=sys.stderr)
        failed = True

raise SystemExit(1 if failed else 0)
