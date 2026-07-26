#!/usr/bin/env python3
"""Generate HTML version of the support playbook."""
import os, re, markdown, sys

if hasattr(sys.stdout, 'reconfigure'):
    sys.stdout.reconfigure(encoding='utf-8')

BASE = os.getcwd()
MD_PATH = os.path.join(BASE, "Support", "PAYGARD_SUPPORT_PLAYBOOK.md")
OUT_PATH = os.path.join(BASE, "Support", "PAYGARD_SUPPORT_PLAYBOOK.html")

with open(MD_PATH, 'r', encoding='utf-8') as f:
    md_content = f.read()

# Convert to HTML
html_body = markdown.markdown(md_content, extensions=['fenced_code', 'tables', 'codehilite', 'sane_lists'], output_format='html5')

# Wrap in template
html = f'''<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>PayGuard Support Playbook</title>
    <style>
        * {{ margin: 0; padding: 0; box-sizing: border-box; }}
        body {{ font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, sans-serif; background: #0a0e14; color: #e6edf3; line-height: 1.7; padding: 2rem; }}
        .container {{ max-width: 960px; margin: 0 auto; }}
        h1 {{ color: #d4af37; font-size: 1.8rem; margin-bottom: 0.5rem; border-bottom: 2px solid #d4af37; padding-bottom: 0.5rem; }}
        h2 {{ color: #d4af37; font-size: 1.4rem; margin: 1.5rem 0 0.75rem; border-bottom: 1px solid #30363d; padding-bottom: 0.3rem; }}
        h2::before {{ content: ""; display: inline-block; width: 4px; height: 1.1em; background: #d4af37; margin-right: 0.6rem; vertical-align: middle; }}
        h3 {{ color: #e6edf3; font-size: 1.1rem; margin: 1.25rem 0 0.5rem; }}
        h4 {{ color: #8b949e; font-size: 1rem; margin: 1rem 0 0.5rem; }}
        p {{ margin-bottom: 0.75rem; }}
        a {{ color: #d4af37; text-decoration: none; }}
        a:hover {{ text-decoration: underline; }}
        ul, ol {{ margin-bottom: 1rem; padding-left: 1.5rem; }}
        li {{ margin-bottom: 0.3rem; }}
        code {{ background: #161b22; padding: 0.2rem 0.4rem; border-radius: 4px; font-size: 0.85em; color: #d4af37; border: 1px solid #21262d; font-family: 'SF Mono', Consolas, monospace; }}
        pre {{ background: #161b22; border: 1px solid #30363d; border-radius: 8px; padding: 1rem; margin: 1rem 0; overflow-x: auto; font-size: 0.8rem; line-height: 1.6; font-family: 'SF Mono', Consolas, monospace; }}
        pre code {{ background: none; padding: 0; border: none; color: #e6edf3; }}
        table {{ width: 100%; border-collapse: collapse; margin: 1rem 0; font-size: 0.875rem; }}
        th {{ background: #161b22; text-align: left; padding: 0.6rem 0.75rem; border-bottom: 2px solid #9a8028; font-weight: 600; color: #d4af37; }}
        td {{ padding: 0.5rem 0.75rem; border-bottom: 1px solid #30363d; }}
        tr:hover td {{ background: #0d1117; }}
        blockquote {{ border-left: 4px solid #9a8028; padding: 0.75rem 1rem; margin: 1rem 0; background: #0d1117; border-radius: 0 8px 8px 0; }}
        hr {{ border: none; border-top: 1px solid #30363d; margin: 2rem 0; }}
        footer {{ text-align: center; padding: 2rem; color: #6e7681; font-size: 0.8rem; border-top: 1px solid #30363d; margin-top: 2rem; }}
        .toc {{ background: #0d1117; border: 1px solid #30363d; border-radius: 8px; padding: 1.25rem 1.5rem; margin-bottom: 1.5rem; }}
        .toc h2 {{ margin-top: 0; border: none; }}
        .toc ul {{ list-style: none; padding: 0; }}
        .toc li {{ margin-bottom: 0.3rem; }}
        .toc a {{ color: #8b949e; font-size: 0.875rem; }}
        .toc a:hover {{ color: #d4af37; }}
        @media (max-width: 640px) {{ body {{ padding: 1rem; }} h1 {{ font-size: 1.3rem; }} }}
    </style>
</head>
<body>
    <div class="container">
        <h1>PayGuard — Holistic Support Playbook</h1>
        <p style="color:#8b949e;margin-bottom:1.5rem">Comprehensive support reference covering every feature. Version 1.0 — July 22, 2026</p>
        {html_body}
        <footer>PayGuard — Pay First Without Risk &bull; Generated from markdown documentation</footer>
    </div>
</body>
</html>'''

with open(OUT_PATH, 'w', encoding='utf-8') as f:
    f.write(html)

print(f"HTML generated: {OUT_PATH}")
