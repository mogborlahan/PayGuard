#!/usr/bin/env python3
"""
Converts SPRINT_PLAN.md to a styled SPRINT_PLAN.html.
Run from the project root: python3 scripts/generate-sprint-html.py
"""
import markdown
import os
import re

PROJECT_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
MD_PATH = os.path.join(PROJECT_ROOT, "SPRINT_PLAN.md")
HTML_PATH = os.path.join(PROJECT_ROOT, "SPRINT_PLAN.html")

# Read the markdown file
with open(MD_PATH, "r", encoding="utf-8") as f:
    md_content = f.read()

# Convert markdown to HTML with extra features
html_body = markdown.markdown(
    md_content,
    extensions=["tables", "fenced_code", "codehilite", "toc", "sane_lists"],
)

# Also convert inline code in markdown output - markdown already handles this

# Build the styled HTML page
html_page = f"""<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="UTF-8">
<meta name="viewport" content="width=device-width, initial-scale=1.0">
<title>PayGuard — Sprint Plan</title>
<style>
  :root {{
    --bg: #0f1117;
    --surface: #1a1d28;
    --surface-hover: #222639;
    --border: #2a2e3f;
    --text: #e1e4ee;
    --text-muted: #8b90a5;
    --accent: #6c8cff;
    --accent-dim: #4a6adf;
    --green: #34d399;
    --yellow: #fbbf24;
    --red: #f87171;
    --cyan: #22d3ee;
    --orange: #fb923c;
    --code-bg: #131722;
  }}
  * {{ margin: 0; padding: 0; box-sizing: border-box; }}
  body {{
    font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, 'Helvetica Neue', Arial, sans-serif;
    background: var(--bg);
    color: var(--text);
    line-height: 1.7;
    padding: 2rem 1rem;
  }}
  .container {{
    max-width: 960px;
    margin: 0 auto;
  }}
  h1 {{ font-size: 2rem; font-weight: 700; margin-bottom: 0.5rem; color: #fff; }}
  h2 {{ font-size: 1.5rem; font-weight: 600; margin-top: 2.5rem; margin-bottom: 1rem;
        padding-bottom: 0.5rem; border-bottom: 1px solid var(--border); color: #fff; }}
  h3 {{ font-size: 1.2rem; font-weight: 600; margin-top: 2rem; margin-bottom: 0.75rem; color: var(--accent); }}
  h4 {{ font-size: 1rem; font-weight: 600; margin-top: 1.5rem; margin-bottom: 0.5rem; color: var(--cyan); }}
  p {{ margin-bottom: 1rem; }}
  a {{ color: var(--accent); text-decoration: none; }}
  a:hover {{ text-decoration: underline; }}
  ul, ol {{ margin-bottom: 1rem; padding-left: 1.5rem; }}
  li {{ margin-bottom: 0.25rem; }}

  /* Tables */
  table {{
    width: 100%;
    border-collapse: collapse;
    margin: 1rem 0 1.5rem;
    font-size: 0.875rem;
    background: var(--surface);
    border-radius: 8px;
    overflow: hidden;
  }}
  th {{
    background: var(--surface-hover);
    color: var(--accent);
    font-weight: 600;
    text-align: left;
    padding: 0.75rem 1rem;
    border-bottom: 2px solid var(--border);
    white-space: nowrap;
  }}
  td {{
    padding: 0.6rem 1rem;
    border-bottom: 1px solid var(--border);
    color: var(--text);
  }}
  tr:last-child td {{ border-bottom: none; }}
  tr:hover td {{ background: var(--surface-hover); }}

  /* Code blocks */
  code {{
    font-family: 'JetBrains Mono', 'Fira Code', 'Cascadia Code', monospace;
    font-size: 0.8rem;
    background: var(--code-bg);
    padding: 0.15rem 0.4rem;
    border-radius: 4px;
    color: var(--cyan);
  }}
  pre {{
    background: var(--code-bg);
    border: 1px solid var(--border);
    border-radius: 8px;
    padding: 1rem;
    overflow-x: auto;
    margin: 1rem 0 1.5rem;
  }}
  pre code {{
    background: none;
    padding: 0;
    color: var(--text);
    font-size: 0.8rem;
    line-height: 1.5;
  }}

  /* Blockquotes */
  blockquote {{
    border-left: 3px solid var(--accent);
    background: var(--surface);
    padding: 0.75rem 1rem;
    margin: 1rem 0;
    border-radius: 0 8px 8px 0;
    color: var(--text-muted);
    font-size: 0.9rem;
  }}

  /* Status badges */
  .status-done {{ color: var(--green); }}
  .status-todo {{ color: var(--yellow); }}

  /* TOC */
  .toc {{
    background: var(--surface);
    border: 1px solid var(--border);
    border-radius: 8px;
    padding: 1.25rem 1.5rem;
    margin: 1.5rem 0;
  }}
  .toc ul {{ list-style: none; padding-left: 0; }}
  .toc li {{ margin-bottom: 0.3rem; }}
  .toc a {{ color: var(--text-muted); font-size: 0.9rem; }}
  .toc a:hover {{ color: var(--accent); }}

  /* Sprint badges */
  .sprint-badge {{
    display: inline-block;
    padding: 0.2rem 0.6rem;
    border-radius: 4px;
    font-size: 0.75rem;
    font-weight: 600;
    margin-right: 0.3rem;
  }}
  .badge-complete {{ background: rgba(52, 211, 153, 0.15); color: var(--green); }}
  .badge-progress {{ background: rgba(251, 191, 36, 0.15); color: var(--yellow); }}

  /* Responsive */
  @media (max-width: 768px) {{
    body {{ padding: 1rem 0.5rem; }}
    h1 {{ font-size: 1.5rem; }}
    h2 {{ font-size: 1.2rem; }}
    table {{ font-size: 0.8rem; }}
    th, td {{ padding: 0.4rem 0.6rem; }}
  }}

  /* Scrollbar */
  ::-webkit-scrollbar {{ width: 8px; height: 8px; }}
  ::-webkit-scrollbar-track {{ background: var(--bg); }}
  ::-webkit-scrollbar-thumb {{ background: var(--border); border-radius: 4px; }}
  ::-webkit-scrollbar-thumb:hover {{ background: var(--text-muted); }}
</style>
</head>
<body>
<div class="container">
  <div style="display:flex;align-items:center;gap:0.75rem;margin-bottom:1.5rem;">
    <svg width="32" height="32" viewBox="0 0 32 32" fill="none">
      <rect width="32" height="32" rx="8" fill="var(--accent)"/>
      <path d="M8 16L14 22L24 10" stroke="#fff" stroke-width="3" stroke-linecap="round" stroke-linejoin="round"/>
    </svg>
    <div>
      <h1 style="margin:0;">PayGuard Sprint Plan</h1>
      <p style="color:var(--text-muted);margin:0;font-size:0.85rem;">Auto-generated from SPRINT_PLAN.md</p>
    </div>
  </div>
  {html_body}
</div>
</body>
</html>
"""

with open(HTML_PATH, "w", encoding="utf-8") as f:
    f.write(html_page)

print(f"[OK] Generated {HTML_PATH}")
print(f"     Source: {MD_PATH}")
