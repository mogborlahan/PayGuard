#!/usr/bin/env python3
"""
Convert all markdown files in docs/ to self-contained HTML pages.
Usage: PYTHONIOENCODING=utf-8 python scripts/generate-html-docs.py
"""

import os
import markdown
import re
import sys

if hasattr(sys.stdout, 'reconfigure'):
    sys.stdout.reconfigure(encoding='utf-8')

DOCS_DIR = os.path.join(os.path.dirname(os.path.dirname(os.path.abspath(__file__))), "docs")
OUTPUT_DIR = DOCS_DIR

HTML_TEMPLATE = """<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>{title} - PayGuard</title>
    <style>
        :root {{
            --bg: #000000;
            --bg-secondary: #0d1117;
            --bg-tertiary: #161b22;
            --text: #e6edf3;
            --text-secondary: #8b949e;
            --text-muted: #6e7681;
            --accent: #d4af37;
            --accent-hover: #e6c84a;
            --accent-dim: #9a8028;
            --border: #30363d;
            --border-light: #21262d;
            --success: #3fb950;
            --warning: #d29922;
            --danger: #f85149;
            --info: #58a6ff;
            --code-bg: #161b22;
            --radius: 8px;
            --max-width: 960px;
            --font: 'Inter', -apple-system, BlinkMacSystemFont, 'Segoe UI', Roboto, 'Helvetica Neue', sans-serif;
            --mono: 'JetBrains Mono', 'Fira Code', 'Cascadia Code', 'SF Mono', Consolas, monospace;
        }}
        * {{ margin: 0; padding: 0; box-sizing: border-box; }}
        body {{
            font-family: var(--font);
            background: var(--bg);
            color: var(--text);
            line-height: 1.7;
            padding: 0;
            -webkit-font-smoothing: antialiased;
            -moz-osx-font-smoothing: grayscale;
        }}
        .container {{
            max-width: var(--max-width);
            margin: 0 auto;
            padding: 2rem 1.5rem;
        }}
        header {{
            background: linear-gradient(180deg, #000000 0%, #0a0e14 100%);
            color: var(--text);
            padding: 2rem 1.5rem;
            border-bottom: 2px solid var(--accent);
        }}
        header .container {{
            padding: 0;
        }}
        header h1 {{
            font-size: 1.75rem;
            font-weight: 700;
            margin-bottom: 0.5rem;
            letter-spacing: -0.02em;
            color: var(--accent);
        }}
        header p {{
            color: var(--text-secondary);
            font-size: 0.95rem;
        }}
        header a {{
            color: var(--accent);
            text-decoration: none;
        }}
        header a:hover {{
            text-decoration: underline;
        }}
        nav.toc {{
            background: var(--bg-secondary);
            border: 1px solid var(--border);
            border-radius: var(--radius);
            padding: 1.25rem 1.5rem;
            margin-bottom: 1.5rem;
        }}
        nav.toc h2 {{
            font-size: 1rem;
            font-weight: 600;
            margin-bottom: 0.75rem;
            color: var(--accent);
            text-transform: uppercase;
            letter-spacing: 0.05em;
        }}
        nav.toc ul {{
            list-style: none;
            padding: 0;
        }}
        nav.toc li {{
            margin-bottom: 0.3rem;
        }}
        nav.toc a {{
            color: var(--text-secondary);
            text-decoration: none;
            font-size: 0.875rem;
            line-height: 1.5;
        }}
        nav.toc a:hover {{
            color: var(--accent);
            text-decoration: none;
        }}
        .content h1 {{
            font-size: 1.6rem;
            font-weight: 700;
            margin: 2rem 0 1rem;
            padding-bottom: 0.5rem;
            border-bottom: 1px solid var(--border);
            color: var(--accent);
        }}
        .content h2 {{
            font-size: 1.3rem;
            font-weight: 600;
            margin: 1.75rem 0 0.75rem;
            color: var(--text);
        }}
        .content h2::before {{
            content: "";
            display: inline-block;
            width: 4px;
            height: 1.1em;
            background: var(--accent);
            margin-right: 0.6rem;
            vertical-align: middle;
            border-radius: 2px;
        }}
        .content h3 {{
            font-size: 1.1rem;
            font-weight: 600;
            margin: 1.25rem 0 0.5rem;
            color: var(--text);
        }}
        .content h4 {{
            font-size: 1rem;
            font-weight: 500;
            margin: 1rem 0 0.5rem;
            color: var(--text-secondary);
        }}
        .content p {{
            margin-bottom: 1rem;
        }}
        .content a {{
            color: var(--accent);
            text-decoration: none;
        }}
        .content a:hover {{
            text-decoration: underline;
            color: var(--accent-hover);
        }}
        .content ul, .content ol {{
            margin-bottom: 1rem;
            padding-left: 1.5rem;
        }}
        .content li {{
            margin-bottom: 0.3rem;
        }}
        .content ol {{
            list-style: none;
            counter-reset: item;
            padding-left: 0;
        }}
        .content ol > li {{
            counter-increment: item;
            margin-bottom: 0.5rem;
            padding-left: 2.2rem;
            position: relative;
            line-height: 1.6;
        }}
        .content ol > li::before {{
            content: counter(item) ".";
            position: absolute;
            left: 0;
            font-weight: 700;
            color: var(--accent);
            font-size: 0.9em;
        }}
        .content ol ol {{
            counter-reset: subitem;
            margin: 0.4rem 0 0.2rem 0.5rem;
            padding-left: 0;
        }}
        .content ol ol > li {{
            counter-increment: subitem;
            padding-left: 2rem;
            margin-bottom: 0.3rem;
        }}
        .content ol ol > li::before {{
            content: counter(item) "." counter(subitem) ".";
            font-weight: 500;
            font-size: 0.85em;
            color: var(--accent-dim);
        }}
        .content ol ol ol {{
            counter-reset: subsubitem;
        }}
        .content ol ol ol > li {{
            counter-increment: subsubitem;
            padding-left: 2rem;
        }}
        .content ol ol ol > li::before {{
            content: counter(item) "." counter(subitem) "." counter(subsubitem) ".";
            font-weight: 400;
            font-size: 0.8em;
            color: var(--text-muted);
        }}
        .content ul {{
            padding-left: 1.5rem;
            list-style: none;
        }}
        .content ul > li {{
            position: relative;
            padding-left: 1.2rem;
            margin-bottom: 0.35rem;
        }}
        .content ul > li::before {{
            content: "";
            position: absolute;
            left: 0;
            top: 0.65em;
            width: 6px;
            height: 6px;
            background: var(--accent);
            border-radius: 50%;
            opacity: 0.7;
        }}
        .content ul ul > li::before {{
            width: 5px;
            height: 5px;
            border: 1.5px solid var(--accent-dim);
            background: transparent;
        }}
        .content ul ul ul > li::before {{
            width: 4px;
            height: 4px;
            background: var(--text-muted);
            opacity: 0.5;
        }}
        .content li > p {{
            margin-bottom: 0.3rem;
        }}
        .content li > ul,
        .content li > ol {{
            margin-bottom: 0.2rem;
        }}
        .content blockquote {{
            border-left: 4px solid var(--accent-dim);
            padding: 0.75rem 1rem;
            margin: 1rem 0;
            background: var(--bg-secondary);
            border-radius: 0 var(--radius) var(--radius) 0;
        }}
        .content blockquote p {{ margin-bottom: 0; }}
        .content code {{
            background: var(--code-bg);
            padding: 0.2rem 0.45rem;
            border-radius: 4px;
            font-size: 0.85em;
            font-family: var(--mono);
            color: var(--accent);
            border: 1px solid var(--border-light);
        }}
        .content pre {{
            background: var(--code-bg);
            border: 1px solid var(--border);
            border-radius: var(--radius);
            padding: 1rem 1.25rem;
            margin: 1rem 0;
            overflow-x: auto;
            font-size: 0.8rem;
            line-height: 1.6;
            font-family: var(--mono);
        }}
        .content pre code {{
            background: none;
            padding: 0;
            border-radius: 0;
            font-size: inherit;
            color: var(--text);
            border: none;
        }}
        .content table {{
            width: 100%;
            border-collapse: collapse;
            margin: 1rem 0;
            font-size: 0.875rem;
            table-layout: auto;
            word-wrap: break-word;
        }}
        .content th {{
            background: var(--bg-tertiary);
            text-align: left;
            padding: 0.6rem 0.75rem;
            border-bottom: 2px solid var(--accent-dim);
            font-weight: 600;
            color: var(--accent);
        }}
        .content td {{
            padding: 0.5rem 0.75rem;
            border-bottom: 1px solid var(--border);
            vertical-align: top;
        }}
        .content tr:hover td {{
            background: var(--bg-secondary);
        }}
        .content img {{
            max-width: 100%;
            border-radius: var(--radius);
            margin: 1rem 0;
        }}
        .content hr {{
            border: none;
            border-top: 1px solid var(--border);
            margin: 2rem 0;
        }}
        footer {{
            text-align: center;
            padding: 2rem;
            color: var(--text-muted);
            font-size: 0.8rem;
            border-top: 1px solid var(--border);
            margin-top: 2rem;
        }}
        .badge {{
            display: inline-block;
            padding: 0.15rem 0.5rem;
            border-radius: 999px;
            font-size: 0.7rem;
            font-weight: 600;
        }}
        .badge-green {{ background: rgba(63,185,80,0.15); color: var(--success); }}
        .badge-blue {{ background: rgba(88,166,255,0.15); color: var(--info); }}
        .badge-amber {{ background: rgba(210,153,34,0.15); color: var(--warning); }}
        .badge-red {{ background: rgba(248,81,73,0.15); color: var(--danger); }}
        .theme-toggle {{
            position: fixed;
            bottom: 1.25rem;
            right: 1.25rem;
            background: var(--bg-tertiary);
            border: 1px solid var(--border);
            border-radius: 6px;
            padding: 0.5rem 0.75rem;
            cursor: pointer;
            font-size: 0.75rem;
            font-family: var(--font);
            color: var(--text-secondary);
            box-shadow: 0 4px 12px rgba(0,0,0,0.4);
            z-index: 100;
            transition: all 0.2s ease;
        }}
        .theme-toggle:hover {{
            border-color: var(--accent);
            color: var(--accent);
        }}

        /* Print styles */
        @media print {{
            @page {{
                margin: 1.5cm;
                size: A4;
            }}
            body {{
                background: white !important;
                color: black !important;
                font-size: 10pt;
                line-height: 1.5;
            }}
            :root {{
                --bg: #ffffff;
                --bg-secondary: #f5f5f5;
                --bg-tertiary: #f0f0f0;
                --text: #000000;
                --text-secondary: #333333;
                --text-muted: #666666;
                --accent: #b8860b;
                --accent-hover: #b8860b;
                --accent-dim: #daa520;
                --border: #cccccc;
                --border-light: #dddddd;
                --code-bg: #f5f5f5;
            }}
            header {{
                background: white !important;
                border-bottom: 2px solid #b8860b !important;
                padding: 1rem 0 !important;
            }}
            header h1 {{ color: #b8860b !important; }}
            header p {{ color: #666 !important; }}
            header a {{ color: #b8860b !important; }}
            .theme-toggle {{ display: none !important; }}
            nav.toc {{
                background: #f5f5f5 !important;
                border-color: #ccc !important;
                page-break-after: always;
            }}
            .content h1 {{ color: #b8860b !important; border-color: #ccc !important; }}
            .content h2 {{ color: #000 !important; }}
            .content h2::before {{ background: #daa520 !important; }}
            .content a {{ color: #b8860b !important; }}
            .content code {{
                background: #f5f5f5 !important;
                color: #8b4513 !important;
                border-color: #ddd !important;
            }}
            .content pre {{
                background: #f5f5f5 !important;
                border-color: #ccc !important;
                page-break-inside: avoid;
            }}
            .content pre code {{ color: #333 !important; }}
            .content table {{ font-size: 8.5pt; }}
            .content th {{ color: #8b6914 !important; background: #f0f0f0 !important; border-color: #daa520 !important; }}
            .content td {{ border-color: #ccc !important; }}.content tr {{ page-break-inside: avoid; }}
            .content tr:hover td {{
                background: transparent !important;
            }}
            .content blockquote {{ background: #f5f5f5 !important; border-color: #daa520 !important; }}
            .content img {{ max-width: 100% !important; page-break-inside: avoid; }}
            .content hr {{ border-color: #ccc !important; }}
            footer {{ color: #666 !important; border-color: #ccc !important; }}
            .badge-green {{ background: #e8f5e9 !important; color: #2e7d32 !important; }}
            .badge-blue {{ background: #e3f2fd !important; color: #1565c0 !important; }}
            .badge-amber {{ background: #fff8e1 !important; color: #f57f17 !important; }}
            .badge-red {{ background: #ffebee !important; color: #c62828 !important; }}
            a[href^="http"]::after {{
                content: " (" attr(href) ")";
                font-size: 0.75em;
                color: #666;
            }}
        }}

        @media (max-width: 640px) {{
            header h1 {{ font-size: 1.3rem; }}
            .content h1 {{ font-size: 1.2rem; }}
            .container {{ padding: 1rem; }}
            .content table {{ font-size: 0.75rem; }}
            .content th, .content td {{ padding: 0.35rem 0.4rem; }}
            .content pre {{ font-size: 0.7rem; padding: 0.75rem; }}
        }}
    </style>
</head>
<body>
    <header>
        <div class="container">
            <h1>{title}</h1>
            <p><a href="https://github.com/mogborlahan/PayGuard">PayGuard</a> - Transaction Protection Platform</p>
        </div>
    </header>
    <div class="container">
        <div class="content">
            {content}
        </div>
    </div>
    <footer>
        PayGuard - Pay First Without Risk<br>
        Last updated: July 12, 2026 &bull; Generated from markdown documentation
    </footer>
    <button class="theme-toggle" onclick="toggleTheme()" id="themeBtn">Light Mode</button>
    <script>
        function toggleTheme() {{
            var root = document.documentElement;
            var btn = document.getElementById('themeBtn');
            var bg = getComputedStyle(root).getPropertyValue('--bg').trim();
            if (bg === '#000000') {{
                root.style.setProperty('--bg', '#ffffff');
                root.style.setProperty('--bg-secondary', '#f5f5f5');
                root.style.setProperty('--bg-tertiary', '#f0f0f0');
                root.style.setProperty('--text', '#000000');
                root.style.setProperty('--text-secondary', '#333333');
                root.style.setProperty('--text-muted', '#666666');
                root.style.setProperty('--border', '#cccccc');
                root.style.setProperty('--border-light', '#dddddd');
                root.style.setProperty('--code-bg', '#f5f5f5');
                btn.textContent = 'Dark Mode';
            }} else {{
                root.style.setProperty('--bg', '#000000');
                root.style.setProperty('--bg-secondary', '#0d1117');
                root.style.setProperty('--bg-tertiary', '#161b22');
                root.style.setProperty('--text', '#e6edf3');
                root.style.setProperty('--text-secondary', '#8b949e');
                root.style.setProperty('--text-muted', '#6e7681');
                root.style.setProperty('--border', '#30363d');
                root.style.setProperty('--border-light', '#21262d');
                root.style.setProperty('--code-bg', '#161b22');
                btn.textContent = 'Light Mode';
            }}
        }}
    </script>
</body>
</html>"""


def slugify(text):
    """Convert text to URL-friendly slug."""
    text = text.lower().strip()
    text = re.sub(r'[^\w\s-]', '', text)
    text = re.sub(r'[-\s]+', '-', text)
    return text


def extract_title(md_content, filename):
    """Extract title from markdown content."""
    match = re.search(r'^#\s+(.+)$', md_content, re.MULTILINE)
    if match:
        return match.group(1).strip()
    name = os.path.splitext(os.path.basename(filename))[0]
    return name.replace('-', ' ').replace('_', ' ').title()


def generate_toc(md_content):
    """Generate a table of contents from headings (no emoji)."""
    toc_entries = []
    for match in re.finditer(r'^(#{2,4})\s+(.+)$', md_content, re.MULTILINE):
        level = len(match.group(1))
        title = match.group(2).strip()
        clean_title = re.sub(r'\[([^\]]+)\]\([^)]+\)', r'\1', title)
        anchor = slugify(clean_title)
        toc_entries.append((level, clean_title, anchor))

    if len(toc_entries) < 3:
        return ""

    html = '<nav class="toc"><h2>Table of Contents</h2><ul>'
    for level, title, anchor in toc_entries:
        indent = "  " * (level - 2)
        href = "#" + anchor
        html += f'{indent}<li><a href="{href}">{title}</a></li>\n'
    html += '</ul></nav>'
    return html


def convert_md_to_html(md_path):
    """Convert a markdown file to HTML content."""
    with open(md_path, 'r', encoding='utf-8') as f:
        md_content = f.read()

    toc = generate_toc(md_content)

    def add_anchor(match):
        level = len(match.group(1))
        title = match.group(2).strip()
        clean_title = re.sub(r'\[([^\]]+)\]\([^)]+\)', r'\1', title)
        anchor = slugify(clean_title)
        return f'<h{level} id="{anchor}">{title}</h{level}>'

    md_content = re.sub(r'^(#{2,4})\s+(.+)$', add_anchor, md_content, flags=re.MULTILINE)

    html_content = markdown.markdown(
        md_content,
        extensions=['fenced_code', 'tables', 'codehilite', 'sane_lists'],
        output_format='html5'
    )

    return toc + html_content


def main():
    if not os.path.exists(DOCS_DIR):
        print(f"Error: docs directory not found at {DOCS_DIR}")
        return 1

    # Only process consolidated PAYGARD_*.md files (the old individual .md files
    # were merged into these consolidated documents on July 20, 2026)
    md_files = [f for f in os.listdir(DOCS_DIR)
                if f.startswith('PAYGARD_') and f.endswith('.md')]

    if not md_files:
        print("No PAYGARD_*.md files found in docs/")
        return 0

    print(f"Found {len(md_files)} consolidated documentation files in docs/")

    for filename in sorted(md_files):
        md_path = os.path.join(DOCS_DIR, filename)
        html_filename = os.path.splitext(filename)[0] + '.html'
        html_path = os.path.join(OUTPUT_DIR, html_filename)

        print(f"  Converting: {filename}")

        with open(md_path, 'r', encoding='utf-8') as f:
            md_content = f.read()

        title = extract_title(md_content, filename)
        content_html = convert_md_to_html(md_path)

        html = HTML_TEMPLATE.format(title=title, content=content_html)

        with open(html_path, 'w', encoding='utf-8') as f:
            f.write(html)

    print(f"\nGenerated {len(md_files)} HTML files in {OUTPUT_DIR}")
    return 0


if __name__ == '__main__':
    exit(main())
