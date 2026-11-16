# PayGuard Admin SPA — Full UI Implementation

> **Generated:** July 27, 2026
> **Total:** 4 files, ~4,905 lines
> **Purpose:** Complete reference for re-implementing the Admin Portal SPA if lost or corrupted.

> **Retired 2026-11-07.** The vanilla `admin.js` / `admin.css` / `admin-adapters.js` SPA documented
> here is no longer served. The live Admin Portal is the React app in `src/PayGuard.AdminWeb`, built
> into `src/PayGuard.AdminApi/wwwroot/admin-react` and served at `/admin`. Keep this document as the
> historical record of the original design; do not restore these files or their routes.

---

# File: index.html
```html
<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <title>PayGuard Admin Portal</title>
    <link rel="icon" type="image/svg+xml" href="favicon.svg">
    <link rel="preconnect" href="https://fonts.googleapis.com">
    <link rel="preconnect" href="https://fonts.gstatic.com" crossorigin>
    <link href="https://fonts.googleapis.com/css2?family=Comfortaa:wght@300;400;500;600;700&family=JetBrains+Mono:wght@400;500;600&display=swap" rel="stylesheet">
    <link rel="stylesheet" href="admin.css">
    <script src="https://cdn.jsdelivr.net/npm/chart.js@4.4.7/dist/chart.umd.min.js"></script>
    <script src="https://cdn.jsdelivr.net/npm/@microsoft/signalr@8.0.0/dist/browser/signalr.min.js"></script>
</head>
<body>
    <div id="app"></div>
    <script src="admin.js"></script>
    <script src="admin-adapters.js"></script>
</body>
</html>
```

# File: admin.css
```css
/* ═══════════════════════════════════════════════
   CSS — PayGuard Admin Portal
   Refined design system: deep dark palette,
   Comfortaa typography, gold admin accent, premium
   admin dashboard feel.
   ═══════════════════════════════════════════════ */

/* ── Design Tokens ──────────────────────── */
:root {
    /* Background layers — intentional depth, not flat */
    --bg: #080c18;
    --bg-surface: #0f1525;
    --bg-elevated: #161e30;
    --bg-hover: #1a2338;
    --bg-input: #0a0f1e;
    --bg-sidebar: #060a14;
    --bg-card: #0f1525;
    --bg-card-hover: #161e30;

    /* Borders — subtle, never harsh */
    --border: #1e2a45;
    --border-light: #2a3a5c;

    /* Text — high contrast on dark */
    --text: #f0f4fc;
    --text-muted: #8899b4;
    --text-dim: #7a8ba8;

    /* Accent — gold for admin (distinct from user app) */
    --accent: #F5A623;
    --accent-hover: #d4941f;
    --accent-active: #b8831a;
    --accent-light: rgba(245, 166, 35, 0.10);
    --accent-glow: rgba(245, 166, 35, 0.18);
    --accent-text: #F5A623;

    /* Semantic colors — fintech-appropriate saturation */
    --success: #22c55e;
    --success-bg: rgba(34, 197, 94, 0.10);
    --warning: #f59e0b;
    --warning-bg: rgba(245, 158, 11, 0.10);
    --danger: #f87171;
    --danger-bg: rgba(248, 113, 113, 0.10);
    --danger-btn: #ef4444;
    --info: #60a5fa;
    --info-bg: rgba(96, 165, 250, 0.10);
    --info-btn: #3b82f6;
    --purple: #a78bfa;
    --purple-bg: rgba(167, 139, 250, 0.10);
    --pink: #f472b6;
    --pink-bg: rgba(244, 114, 182, 0.10);
    --pink-btn: #ec4899;

    /* Legacy aliases — keep for backward compat with selector rules */
    --danger-text: var(--danger);
    --info-text: var(--info);
    --pink-text: var(--pink);
    --pink-text-bg: var(--pink-bg);

    /* Theme overrides — maps to admin accent for components referencing --theme-* */
    --theme-primary: #F5A623;
    --theme-bg: #080c18;
    --theme-accent: #F5A623;
    --theme-accent-dark: #d4941f;
    --theme-accent-light: rgba(245, 166, 35, 0.10);
    --theme-glow: rgba(245, 166, 35, 0.18);

    /* Shape — one unified radius scale */
    --radius-sm: 6px;
    --radius: 8px;
    --radius-lg: 12px;
    --radius-xl: 16px;

    /* Shadows — tinted to background, never pure black */
    --shadow-sm: 0 1px 2px rgba(0, 0, 0, 0.35);
    --shadow: 0 2px 8px rgba(0, 0, 0, 0.40);
    --shadow-lg: 0 8px 32px rgba(0, 0, 0, 0.50);
    --shadow-xl: 0 16px 48px rgba(0, 0, 0, 0.60);

    /* Motion — restrained, purposeful */
    --transition: 0.15s ease;
}

/* ── Base Reset ─────────────────────────── */
*,
*::before,
*::after {
    margin: 0;
    padding: 0;
    box-sizing: border-box;
}

body {
    font-family: 'Comfortaa', sans-serif;
    background: var(--bg);
    color: var(--text);
    line-height: 1.5;
    font-size: 14px;
    -webkit-font-smoothing: antialiased;
    -moz-osx-font-smoothing: grayscale;
}

::selection {
    background: var(--accent);
    color: #121212;
}

/* ── Scrollbar ──────────────────────────── */
::-webkit-scrollbar { width: 5px; height: 5px; }
::-webkit-scrollbar-track { background: transparent; }
::-webkit-scrollbar-thumb { background: var(--border-light); border-radius: 3px; }
::-webkit-scrollbar-thumb:hover { background: var(--text-dim); }

/* ── Layout ─────────────────────────────── */
#app { display: flex; min-height: 100vh; }

/* ── Sidebar ────────────────────────────── */
.sidebar {
    width: 240px;
    background: var(--bg-sidebar);
    border-right: 1px solid var(--border);
    padding: 0;
    display: flex;
    flex-direction: column;
    flex-shrink: 0;
    position: sticky;
    top: 0;
    height: 100vh;
    overflow: hidden;
}

.sidebar-logo {
    padding: 18px 18px 14px;
    display: flex;
    align-items: center;
    gap: 10px;
    border-bottom: 1px solid var(--border);
    margin-bottom: 6px;
}

.sidebar-logo-icon {
    width: 32px;
    height: 32px;
    background: var(--accent);
    border-radius: var(--radius);
    display: flex;
    align-items: center;
    justify-content: center;
    font-weight: 800;
    font-size: 13px;
    color: #121212;
    letter-spacing: -0.02em;
}

.sidebar-logo-text {
    font-size: 16px;
    font-weight: 700;
    color: var(--text);
    letter-spacing: -0.02em;
}

.sidebar-logo-badge {
    font-size: 9px;
    background: var(--accent-light);
    color: var(--accent);
    padding: 1px 5px;
    border-radius: 4px;
    font-weight: 600;
}

.sidebar-nav {
    display: flex;
    flex-direction: column;
    gap: 1px;
    padding: 4px 8px;
    flex: 1;
    overflow-y: auto;
    overflow-x: hidden;
}

.sidebar-section {
    font-size: 9px;
    text-transform: uppercase;
    letter-spacing: 0.8px;
    color: var(--text-dim);
    padding: 10px 10px 3px;
    font-weight: 600;
}

.sidebar-link {
    display: flex;
    align-items: center;
    gap: 10px;
    padding: 8px 10px;
    color: var(--text-muted);
    text-decoration: none;
    border-radius: var(--radius);
    font-size: 13px;
    cursor: pointer;
    border: none;
    background: none;
    width: 100%;
    text-align: left;
    transition: background var(--transition), color var(--transition);
    position: relative;
    font-family: inherit;
}

.sidebar-link:hover {
    background: var(--bg-hover);
    color: var(--text);
}

.sidebar-link.active {
    background: var(--accent-light);
    color: var(--accent);
    font-weight: 600;
}

.sidebar-link .icon {
    width: 20px;
    height: 20px;
    flex-shrink: 0;
    display: flex;
    align-items: center;
    justify-content: center;
}

.sidebar-link .icon svg {
    width: 18px;
    height: 18px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2;
    stroke-linecap: round;
    stroke-linejoin: round;
}

.sidebar-link .badge-count {
    margin-left: auto;
    background: var(--danger);
    color: #fff;
    font-size: 10px;
    font-weight: 700;
    padding: 1px 6px;
    border-radius: 10px;
    min-width: 18px;
    text-align: center;
}

.sidebar-refresh-row {
    padding: 6px 14px;
    border-bottom: 1px solid var(--border);
}

.sidebar-refresh-row .sidebar-link {
    font-size: 12px;
    color: var(--accent);
    font-weight: 500;
}

.sidebar-refresh-row .sidebar-link:hover {
    background: var(--accent-light);
}

.sidebar-footer {
    padding: 10px 14px;
    border-top: 1px solid var(--border);
    margin-top: auto;
}

.sidebar-footer .sidebar-link {
    font-size: 13px;
}

.main {
    flex: 1;
    padding: 28px 32px;
    overflow-y: auto;
    max-width: 1400px;
    display: flex;
    flex-direction: column;
}

.main > .loading {
    flex: 1;
    min-height: 0;
    height: auto;
}

/* ── Login Page ──────────────────────────── */
.login-page {
    display: flex;
    align-items: center;
    justify-content: center;
    min-height: 100vh;
    width: 100%;
    background:
        radial-gradient(ellipse at 50% 0%, rgba(245, 166, 35, 0.06), transparent 50%),
        var(--bg);
}

.login-card {
    background: var(--bg-surface);
    border: 1px solid var(--border);
    border-radius: var(--radius-xl);
    padding: 44px 40px;
    width: 420px;
    max-width: 92vw;
    box-shadow: var(--shadow-xl);
}

.login-card .logo {
    display: flex;
    align-items: center;
    gap: 10px;
    margin-bottom: 20px;
}

.login-card .logo-icon {
    width: 40px;
    height: 40px;
    background: var(--accent);
    border-radius: var(--radius-lg);
    display: flex;
    align-items: center;
    justify-content: center;
    font-weight: 800;
    font-size: 15px;
    color: #121212;
}

.login-card h1 {
    font-size: 20px;
    font-weight: 700;
    letter-spacing: -0.02em;
}

.login-card .subtitle {
    color: var(--text-muted);
    font-size: 14px;
    margin-bottom: 8px;
}

/* ── Forms ───────────────────────────────── */
.form-group {
    margin-bottom: 16px;
}

.form-group label {
    display: block;
    font-size: 11px;
    font-weight: 600;
    margin-bottom: 5px;
    color: var(--text-muted);
    text-transform: uppercase;
    letter-spacing: 0.4px;
}

.form-group input,
.form-group select,
.form-group textarea {
    width: 100%;
    padding: 9px 12px;
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: var(--radius);
    color: var(--text);
    font-size: 13px;
    outline: none;
    transition: border-color var(--transition), box-shadow var(--transition);
    font-family: inherit;
}

.form-group input:focus,
.form-group select:focus,
.form-group textarea:focus {
    border-color: var(--accent);
    box-shadow: 0 0 0 3px var(--accent-glow);
}

.form-group textarea {
    resize: vertical;
    min-height: 70px;
}

/* ── Inline Field Validation ────────────── */
.field-error {
    display: none;
    font-size: 11px;
    color: var(--danger);
    margin-top: 4px;
    padding-left: 2px;
    line-height: 1.4;
}
.field-error.visible {
    display: block;
}
.form-group.input-error input,
.form-group.input-error select,
.form-group.input-error textarea {
    border-color: var(--danger);
    box-shadow: 0 0 0 2px rgba(248, 113, 113, 0.15);
}

.form-row {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 12px;
}

.select-wrapper {
    position: relative;
}

.select-wrapper select {
    appearance: none;
    padding-right: 30px;
}

.select-wrapper::after {
    content: '';
    position: absolute;
    right: 12px;
    top: 50%;
    transform: translateY(-50%);
    width: 0;
    height: 0;
    border-left: 4px solid transparent;
    border-right: 4px solid transparent;
    border-top: 5px solid var(--text-dim);
    pointer-events: none;
}

/* ── Buttons ─────────────────────────────── */
.btn {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 6px;
    padding: 9px 18px;
    border-radius: var(--radius);
    font-size: 13px;
    font-weight: 600;
    cursor: pointer;
    border: none;
    text-align: center;
    transition: background var(--transition), transform var(--transition), box-shadow var(--transition);
    text-decoration: none;
    white-space: nowrap;
    font-family: inherit;
    user-select: none;
}

.btn:active {
    transform: scale(0.97);
}

.btn-primary {
    background: var(--accent);
    color: #121212;
}

.btn-primary:hover {
    background: var(--accent-hover);
    box-shadow: 0 0 20px var(--accent-glow);
}

.btn-primary:active {
    background: var(--accent-active);
    box-shadow: 0 0 10px var(--accent-glow);
}

.btn-primary:disabled {
    background: #333;
    color: #666;
    cursor: not-allowed;
    transform: none;
    box-shadow: none;
}

.btn-danger {
    background: var(--danger-btn);
    color: #fff;
}

.btn-danger:hover {
    box-shadow: 0 0 20px rgba(239, 68, 68, 0.25);
}

.btn-success {
    background: #15803d;
    color: #fff;
}

.btn-success:hover {
    box-shadow: 0 0 20px rgba(34, 197, 94, 0.25);
}

.btn-warning {
    background: var(--warning);
    color: #000;
}

.btn-info {
    background: var(--info-btn);
    color: #fff;
}

.btn-info:hover {
    box-shadow: 0 0 20px rgba(59, 130, 246, 0.25);
}

.btn-purple {
    background: var(--pink-btn);
    color: #fff;
}

.btn-purple:hover {
    box-shadow: 0 0 20px rgba(236, 72, 153, 0.25);
}

.btn-outline {
    background: transparent;
    border: 1px solid var(--border);
    color: var(--text);
}

.btn-outline:hover {
    background: var(--bg-hover);
    border-color: var(--border-light);
}

.btn-ghost {
    background: transparent;
    color: var(--text-muted);
}

.btn-ghost:hover {
    background: var(--bg-hover);
    color: var(--text);
}

.btn-sm {
    padding: 5px 10px;
    font-size: 11px;
    border-radius: var(--radius-sm);
}

.btn-lg {
    padding: 12px 24px;
    font-size: 15px;
}

.btn-full {
    width: 100%;
}

.btn:disabled {
    opacity: 0.4;
    cursor: not-allowed;
}

.btn:disabled:active {
    transform: none;
}

.btn .spinner-sm {
    width: 14px;
    height: 14px;
    border: 2px solid rgba(255, 255, 255, 0.3);
    border-top-color: #fff;
    border-radius: 50%;
    animation: spin 0.6s linear infinite;
    display: inline-block;
}

.btn-group {
    display: flex;
    gap: 6px;
    flex-wrap: wrap;
}

/* ── Section Header ──────────────────────── */
.section-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 20px;
    flex-wrap: wrap;
    gap: 12px;
}

.section-header h2 {
    font-size: 20px;
    font-weight: 700;
    letter-spacing: -0.02em;
}

.section-header .subtitle {
    font-size: 13px;
    color: var(--text-muted);
    margin-top: 2px;
}

.section-header .actions {
    display: flex;
    gap: 8px;
    flex-wrap: wrap;
}

/* ── Stats Grid ─────────────────────────── */
/* Clickable stat cards — cursor on any element with data-onclick */
[data-onclick]:hover {
    cursor: pointer;
}

.stats-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(220px, 1fr));
    gap: 14px;
    margin-bottom: 20px;
}

.stat-card {
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 18px;
    text-align: center;
    display: flex;
    flex-direction: column;
    transition: border-color var(--transition), background var(--transition);
}

.stat-card:hover {
    border-color: var(--border-light);
    background: var(--bg-card-hover);
}

.stat-card .stat-icon {
    width: 32px;
    height: 32px;
    border-radius: var(--radius);
    display: flex;
    align-items: center;
    justify-content: center;
    margin-bottom: 10px;
}

.stat-icon svg {
    width: 16px;
    height: 16px;
    stroke-width: 2;
    stroke-linecap: round;
    stroke-linejoin: round;
    fill: none;
}

.stat-icon.blue { background: var(--info-bg); }     .stat-icon.blue svg { stroke: var(--info); }
.stat-icon.green { background: var(--success-bg); }  .stat-icon.green svg { stroke: var(--success); }
.stat-icon.yellow { background: var(--warning-bg); } .stat-icon.yellow svg { stroke: var(--warning); }
.stat-icon.red { background: var(--danger-bg); }    .stat-icon.red svg { stroke: var(--danger); }
.stat-icon.purple { background: var(--purple-bg); }  .stat-icon.purple svg { stroke: var(--purple); }

.stat-label {
    font-size: 11px;
    color: var(--text-muted);
    text-transform: uppercase;
    letter-spacing: 0.5px;
    margin-bottom: 4px;
    font-weight: 600;
}

.stat-value {
    font-size: 22px;
    font-weight: 700;
    line-height: 1.2;
    letter-spacing: -0.02em;
}

.stat-value.green { color: var(--success); }
.stat-value.yellow { color: var(--warning); }
.stat-value.red { color: var(--danger-text); }
.stat-value.blue { color: var(--info-text); }
.stat-value.purple { color: var(--purple); }

.stat-sub {
    font-size: 12px;
    color: var(--text-muted);
    margin-top: 6px;
}

.stat-progress {
    margin-top: 10px;
    height: 4px;
    background: var(--border);
    border-radius: 2px;
    overflow: hidden;
}

.stat-progress-bar {
    height: 100%;
    border-radius: 2px;
    transition: width 0.5s ease;
}

.stat-progress-bar.green { background: var(--success); }
.stat-progress-bar.yellow { background: var(--warning); }
.stat-progress-bar.red { background: var(--danger); }

/* ── Cards ───────────────────────────────── */
.card {
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 20px;
    margin-bottom: 16px;
}

.card-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 16px;
}

.card-header h3 {
    font-size: 15px;
    font-weight: 600;
}

.card-title {
    font-size: 15px;
    font-weight: 600;
    color: var(--text);
}

/* ── Charts Row — 3-column layout ─────────── */
.charts-row {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 16px;
    margin-bottom: 12px;
}

@media (max-width: 1024px) {
    .charts-row { grid-template-columns: 1fr 1fr; }
}

@media (max-width: 768px) {
    .charts-row { grid-template-columns: 1fr; }
}

/* ── Chart Container ─────────────────────── */
.chart-container {
    background: var(--bg-card);
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    padding: 20px;
    margin-bottom: 20px;
}

.chart-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    margin-bottom: 16px;
}

.chart-header h3 {
    font-size: 15px;
    font-weight: 600;
}

.chart-tabs {
    display: flex;
    gap: 4px;
}

.chart-tab {
    padding: 4px 12px;
    border-radius: var(--radius-sm);
    font-size: 11px;
    font-weight: 600;
    cursor: pointer;
    border: none;
    background: transparent;
    color: var(--text-muted);
    transition: background var(--transition), color var(--transition);
    font-family: inherit;
}

.chart-tab:hover {
    color: var(--text);
    background: var(--bg-hover);
}

.chart-tab.active {
    background: var(--accent-light);
    color: var(--accent);
}

.chart-canvas-wrapper {
    position: relative;
    height: 280px;
}

.chart-canvas-wrapper canvas {
    width: 100% !important;
    height: 100% !important;
}

/* ── Table ──────────────────────────────── */
.table-container {
    overflow-x: auto;
    border: 1px solid var(--border);
    border-radius: var(--radius-lg);
    background: var(--bg-card);
    margin-bottom: 16px;
}

table {
    width: 100%;
    border-collapse: collapse;
    font-size: 13px;
}

thead {
    background: var(--bg);
}

th {
    padding: 10px 12px;
    text-align: left;
    font-weight: 600;
    font-size: 10px;
    text-transform: uppercase;
    letter-spacing: 0.5px;
    color: var(--text-dim);
    border-bottom: 1px solid var(--border);
    white-space: nowrap;
    user-select: none;
}

td {
    padding: 10px 12px;
    border-bottom: 1px solid var(--border);
    vertical-align: middle;
}

tr:last-child td {
    border-bottom: none;
}

tr:hover td {
    background: var(--bg-hover);
}

td .cell-secondary {
    font-size: 11px;
    color: var(--text-dim);
    margin-top: 1px;
}

td .cell-mono {
    font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
    font-size: 12px;
}

/* ── Badges ──────────────────────────────── */
.badge {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    gap: 4px;
    padding: 2px 8px;
    border-radius: 12px;
    font-size: 11px;
    font-weight: 600;
    white-space: nowrap;
    text-align: center;
}

.badge-green { background: var(--success-bg); color: var(--success); }
.badge-yellow { background: var(--warning-bg); color: var(--warning); }
.badge-red { background: var(--danger-bg); color: var(--danger-text); }
.badge-blue { background: var(--info-bg); color: var(--info-text); }
.badge-gray { background: rgba(148, 163, 184, 0.10); color: var(--text-muted); }
.badge-purple { background: var(--purple-bg); color: var(--purple); }
.badge-pink { background: var(--pink-bg); color: var(--pink); }

.badge-dot {
    width: 6px;
    height: 6px;
    border-radius: 50%;
    display: inline-block;
    flex-shrink: 0;
}

.badge-dot.green { background: var(--success); }
.badge-dot.yellow { background: var(--warning); }
.badge-dot.red { background: var(--danger); }
.badge-dot.blue { background: var(--info); }

/* ── Pagination ─────────────────────────── */
.pagination {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 12px 16px;
    font-size: 13px;
    border-top: 1px solid var(--border);
    background: var(--bg);
    border-radius: 0 0 var(--radius-lg) var(--radius-lg);
}

.pagination .page-info {
    color: var(--text-muted);
}

.pagination .page-buttons {
    display: flex;
    gap: 4px;
}

.pagination button {
    padding: 5px 10px;
    border: 1px solid var(--border);
    border-radius: var(--radius-sm);
    background: var(--bg-card);
    color: var(--text);
    cursor: pointer;
    font-size: 11px;
    font-weight: 500;
    transition: background var(--transition), border-color var(--transition);
    font-family: inherit;
}

.pagination button:hover:not(:disabled) {
    background: var(--bg-hover);
    border-color: var(--text-dim);
}

.pagination button:disabled {
    opacity: 0.3;
    cursor: not-allowed;
}

.pagination button.active-page {
    background: var(--accent);
    border-color: var(--accent);
    color: #121212;
}

/* ── Modal ───────────────────────────────── */
.modal-overlay {
    position: fixed;
    top: 0;
    left: 0;
    right: 0;
    bottom: 0;
    background: rgba(0, 0, 0, 0.7);
    display: flex;
    align-items: center;
    justify-content: center;
    z-index: 100;
    backdrop-filter: blur(6px);
    animation: fadeIn 0.15s ease;
}

.modal {
    background: var(--bg-surface);
    border: 1px solid var(--border);
    border-radius: var(--radius-xl);
    padding: 24px;
    width: 560px;
    max-width: 92vw;
    max-height: 85vh;
    overflow-y: auto;
    box-shadow: var(--shadow-xl);
    animation: slideUp 0.2s ease;
}

.modal h3 {
    font-size: 17px;
    font-weight: 700;
    margin-bottom: 16px;
    display: flex;
    align-items: center;
    justify-content: center;
    gap: 8px;
    letter-spacing: -0.02em;
    text-align: center;
}

.modal .close-btn {
    margin-left: auto;
    background: none;
    border: none;
    color: var(--text-muted);
    cursor: pointer;
    font-size: 20px;
    padding: 4px;
    border-radius: var(--radius-sm);
    transition: color var(--transition), background var(--transition);
}

.modal .close-btn:hover {
    color: var(--text);
    background: var(--bg-hover);
}

.modal-section {
    margin-bottom: 16px;
}

.modal-section-title {
    font-size: 10px;
    font-weight: 600;
    color: var(--text-dim);
    text-transform: uppercase;
    letter-spacing: 0.4px;
    margin-bottom: 8px;
    padding-bottom: 6px;
    text-align: center;
    border-bottom: 1px solid var(--border);
}

.modal-detail-grid {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 12px;
}

.modal-detail-item label {
    display: block;
    font-size: 11px;
    color: var(--text-dim);
    margin-bottom: 2px;
}

.modal-detail-item span {
    font-size: 14px;
    font-weight: 500;
}

.modal-actions {
    display: flex;
    gap: 8px;
    justify-content: flex-end;
    margin-top: 20px;
    padding-top: 16px;
    border-top: 1px solid var(--border);
}

/* ── Tabs ───────────────────────────────── */
.tabs {
    display: flex;
    gap: 2px;
    border-bottom: 1px solid var(--border);
    margin-bottom: 18px;
}

.tab {
    padding: 8px 16px;
    font-size: 13px;
    font-weight: 500;
    cursor: pointer;
    border: none;
    background: transparent;
    color: var(--text-muted);
    border-bottom: 2px solid transparent;
    transition: color var(--transition), border-color var(--transition);
    margin-bottom: -1px;
    font-family: inherit;
}

.tab:hover {
    color: var(--text);
}

.tab.active {
    color: var(--accent);
    border-bottom-color: var(--accent);
    font-weight: 600;
}

/* ── Modern Timeline Chain ──────────────── */
.tl-chain {
    position: relative;
    padding: 4px 0 4px 32px;
}

.tl-chain::before {
    content: '';
    position: absolute;
    left: 14px;
    top: 4px;
    bottom: 4px;
    width: 2px;
    background: var(--border);
    border-radius: 1px;
}

.tl-chain-item {
    position: relative;
    padding-bottom: 20px;
    cursor: pointer;
}

.tl-chain-item:last-child {
    padding-bottom: 0;
}

.tl-chain-item:last-child .tl-chain-line {
    display: none;
}

.tl-chain-dot {
    position: absolute;
    left: -24px;
    top: 2px;
    width: 18px;
    height: 18px;
    border-radius: 50%;
    display: flex;
    align-items: center;
    justify-content: center;
    transition: transform 0.2s ease, box-shadow 0.2s ease;
    z-index: 2;
    cursor: pointer;
}

.tl-chain-dot svg {
    width: 10px;
    height: 10px;
    stroke-width: 3;
    fill: none;
    stroke: currentColor;
}

.tl-chain-dot.tl-dot-green {
    background: var(--success);
    border: 2px solid var(--success);
    color: #fff;
    box-shadow: 0 0 0 3px rgba(34, 197, 94, 0.20);
}

.tl-chain-dot.tl-dot-yellow {
    background: var(--warning);
    border: 2px solid var(--warning);
    color: #000;
    box-shadow: 0 0 0 3px rgba(245, 158, 11, 0.25);
    animation: tl-pulse 2s ease-in-out infinite;
}

.tl-chain-dot.tl-dot-gray {
    background: var(--bg-card);
    border: 2px solid var(--border);
    color: var(--text-dim);
}

.tl-chain-dot.tl-dot-red {
    background: var(--danger);
    border: 2px solid var(--danger);
    color: #fff;
    box-shadow: 0 0 0 3px rgba(239, 68, 68, 0.20);
}

.tl-chain-dot:hover {
    transform: scale(1.2);
}

.tl-chain-dot.tl-dot-green:hover {
    box-shadow: 0 0 0 5px rgba(34, 197, 94, 0.35);
}

.tl-chain-dot.tl-dot-yellow:hover {
    box-shadow: 0 0 0 5px rgba(245, 158, 11, 0.40);
}

.tl-chain-dot.tl-dot-gray:hover {
    box-shadow: 0 0 0 5px rgba(148, 163, 184, 0.20);
}

@keyframes tl-pulse {
    0%, 100% { box-shadow: 0 0 0 3px rgba(245, 158, 11, 0.25); }
    50% { box-shadow: 0 0 0 6px rgba(245, 158, 11, 0.15), 0 0 12px rgba(245, 158, 11, 0.10); }
}

.tl-chain-line {
    position: absolute;
    left: -16px;
    top: 18px;
    width: 2px;
    bottom: 0;
    background: var(--border);
}

.tl-chain-item.completed .tl-chain-line {
    background: var(--success);
}

.tl-chain-item.active .tl-chain-line {
    background: linear-gradient(to bottom, var(--warning), var(--border));
}

.tl-chain-content {
    padding-left: 4px;
}

.tl-chain-title {
    font-size: 13px;
    font-weight: 600;
    color: var(--text);
    display: flex;
    align-items: center;
    gap: 6px;
}

.tl-chain-item.completed .tl-chain-title {
    color: var(--success);
}

.tl-chain-item.active .tl-chain-title {
    color: var(--warning);
}

.tl-chain-item.upcoming .tl-chain-title {
    color: var(--text-dim);
}

.tl-chain-meta {
    font-size: 11px;
    color: var(--text-dim);
    margin: 1px 0 2px;
}

.tl-chain-desc {
    font-size: 12px;
    color: var(--text-muted);
    line-height: 1.4;
}

.tl-chain-detail {
    margin-top: 6px;
    padding: 8px 10px;
    border-radius: var(--radius);
    background: var(--bg);
    border: 1px solid var(--border);
    font-size: 12px;
    line-height: 1.5;
    color: var(--text-muted);
    display: none;
    animation: tl-fadeIn 0.2s ease;
}

.tl-chain-detail.open {
    display: block;
}

.tl-detail-row {
    margin-bottom: 3px;
    display: flex;
    gap: 6px;
}

.tl-detail-row:last-child {
    margin-bottom: 0;
}

.tl-detail-row .tl-detail-label {
    font-weight: 600;
    color: var(--text-dim);
    min-width: 70px;
    flex-shrink: 0;
}

.tl-detail-row .tl-detail-value {
    color: var(--text);
}

.tl-detail-text {
    color: var(--text-muted);
    line-height: 1.5;
}

@keyframes tl-fadeIn {
    from { opacity: 0; transform: translateY(-4px); }
    to { opacity: 1; transform: translateY(0); }
}

/* ── Empty State ────────────────────────── */
.empty-state {
    text-align: center;
    padding: 48px 20px;
    color: var(--text-muted);
}

.empty-state .icon {
    width: 48px;
    height: 48px;
    margin: 0 auto 16px;
    opacity: 0.4;
    display: flex;
    align-items: center;
    justify-content: center;
}

.empty-state .icon svg {
    width: 40px;
    height: 40px;
    stroke: currentColor;
    stroke-width: 1.5;
    fill: none;
    stroke-linecap: round;
    stroke-linejoin: round;
}

.empty-state h3 {
    font-size: 16px;
    color: var(--text);
    margin-bottom: 6px;
}

.empty-state p {
    font-size: 13px;
    max-width: 360px;
    margin: 0 auto 20px;
}

/* ── Toast ───────────────────────────────── */
.toast-container {
    position: fixed;
    top: 20px;
    right: 20px;
    z-index: 200;
    display: flex;
    flex-direction: column;
    gap: 8px;
    max-width: 380px;
}

.toast {
    padding: 12px 18px;
    border-radius: var(--radius);
    font-size: 13px;
    font-weight: 500;
    box-shadow: var(--shadow-lg);
    animation: slideIn 0.25s ease;
    display: flex;
    align-items: center;
    gap: 8px;
    line-height: 1.4;
}

.toast.success { background: var(--success); color: #fff; }
.toast.error { background: var(--danger-btn); color: #fff; }
.toast.info { background: var(--info-btn); color: #fff; }
.toast.warning { background: var(--warning); color: #000; }

/* ── Loading ─────────────────────────────── */
.loading {
    display: flex;
    flex-direction: column;
    align-items: center;
    justify-content: center;
    padding: 48px;
    color: var(--text-muted);
    gap: 10px;
}

.spinner {
    width: 28px;
    height: 28px;
    border: 2px solid var(--border);
    border-top-color: var(--accent);
    border-radius: 50%;
    animation: spin 0.6s linear infinite;
}

.spinner-sm {
    width: 14px;
    height: 14px;
    border-width: 2px;
}

.loading p {
    font-size: 13px;
}

/* ── Search Bar ──────────────────────────── */
.search-bar {
    display: flex;
    gap: 8px;
    margin-bottom: 14px;
}

.search-bar input {
    flex: 1;
    padding: 8px 12px;
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: var(--radius);
    color: var(--text);
    font-size: 13px;
    outline: none;
    transition: border-color var(--transition), box-shadow var(--transition);
    font-family: inherit;
}

.search-bar input:focus {
    border-color: var(--accent);
    box-shadow: 0 0 0 3px var(--accent-glow);
}

/* ── Filter Bar ──────────────────────────── */
.filter-bar {
    display: flex;
    gap: 10px;
    margin-bottom: 14px;
    flex-wrap: wrap;
    align-items: center;
}

.filter-bar select {
    padding: 6px 28px 6px 10px;
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: var(--radius);
    color: var(--text);
    font-size: 12px;
    outline: none;
    appearance: none;
    cursor: pointer;
    font-family: inherit;
    background-image: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' width='10' height='6' fill='%238899b4'%3E%3Cpath d='M0 0l5 6 5-6z'/%3E%3C/svg%3E");
    background-repeat: no-repeat;
    background-position: right 10px center;
}

.filter-bar select:focus {
    border-color: var(--accent);
}

.filter-bar .filter-label {
    font-size: 12px;
    color: var(--text-dim);
    font-weight: 500;
}

/* ── Admin Dashboard Transaction Table ──── */
.admin-dash-txn-table {
    width: 100%;
    border-collapse: collapse;
    font-size: 13px;
}

.admin-dash-txn-table thead th {
    padding: 8px 10px;
    text-align: left;
    font-weight: 600;
    font-size: 10px;
    text-transform: uppercase;
    letter-spacing: 0.5px;
    color: var(--text-dim);
    border-bottom: 1px solid var(--border);
}

.admin-dash-txn-table th.admin-dash-txn-amount-head {
    text-align: right;
}

.admin-dash-txn-row {
    cursor: pointer;
    transition: background var(--transition);
}

.admin-dash-txn-row:hover td {
    background: var(--bg-hover);
}

.admin-dash-txn-row td {
    padding: 8px 10px;
    border-bottom: 1px solid var(--border);
    vertical-align: middle;
}

.admin-dash-txn-row:last-child td {
    border-bottom: none;
}

.admin-dash-txn-amount {
    text-align: right;
    font-weight: 600;
    font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
    font-size: 13px;
    color: var(--text);
}

.admin-dash-txn-item {
    max-width: 180px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
}

.admin-dash-txn-name {
    font-weight: 500;
    color: var(--text);
}

/* ── Payment Links Stats Grid ────────────── */
.payment-links-stats {
    grid-template-columns: repeat(auto-fill, minmax(200px, 1fr));
}

.payment-links-stats .stat-card .stat-value {
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
}

/* ── Toggle Switch ───────────────────────── */
.toggle-switch {
    position: relative;
    display: inline-block;
    width: 44px;
    height: 24px;
    flex-shrink: 0;
    cursor: pointer;
}

.toggle-switch input {
    opacity: 0;
    width: 0;
    height: 0;
    position: absolute;
}

.toggle-switch .toggle-slider {
    position: absolute;
    top: 0;
    left: 0;
    right: 0;
    bottom: 0;
    background: var(--border);
    border-radius: 24px;
    transition: background var(--transition);
}

.toggle-switch .toggle-slider::before {
    content: '';
    position: absolute;
    height: 18px;
    width: 18px;
    left: 3px;
    bottom: 3px;
    background: var(--text);
    border-radius: 50%;
    transition: transform 0.2s ease, background var(--transition);
}

.toggle-switch input:checked + .toggle-slider {
    background: var(--success);
}

.toggle-switch input:checked + .toggle-slider::before {
    transform: translateX(20px);
    background: #fff;
}

.toggle-switch input:disabled + .toggle-slider {
    opacity: 0.4;
    cursor: not-allowed;
}

.toggle-switch input:focus-visible + .toggle-slider {
    box-shadow: 0 0 0 3px var(--accent-glow);
}

/* ── Config Service Grid ─────────────────── */
.config-services-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(340px, 1fr));
    gap: 12px;
}

.config-service-card {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 14px 16px;
    background: var(--bg);
    border: 1px solid var(--border);
    border-radius: var(--radius);
    gap: 16px;
    transition: border-color var(--transition), background var(--transition);
}

.config-service-card:hover {
    border-color: var(--border-light);
    background: var(--bg-hover);
}

.config-service-info {
    flex: 1;
    min-width: 0;
}

.config-service-name {
    font-size: 13px;
    font-weight: 600;
    color: var(--text);
    margin-bottom: 2px;
}

.config-service-desc {
    font-size: 11px;
    color: var(--text-dim);
    line-height: 1.4;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
}

/* ── Config List ─────────────────────────── */
.config-section {
    margin-bottom: 20px;
}

.config-section:last-child {
    margin-bottom: 0;
}

.config-section-body > .config-row:last-child {
    border-bottom: none;
}

.config-category-header {
    font-size: 10px;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.8px;
    color: var(--text-dim);
    padding: 8px 14px 6px;
    border-bottom: 1px solid var(--border);
    display: flex;
    align-items: center;
    gap: 8px;
}

.config-category-count {
    font-size: 10px;
    color: var(--text-dim);
    font-weight: 400;
    background: var(--bg);
    padding: 1px 6px;
    border-radius: 8px;
}

.config-item {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 10px 14px;
    border-bottom: 1px solid var(--border);
    gap: 12px;
    transition: background var(--transition);
}

.config-item:hover {
    background: var(--bg-hover);
}

.config-item:last-child {
    border-bottom: none;
}

.config-item .config-key {
    font-family: 'JetBrains Mono', 'SF Mono', 'Fira Code', monospace;
    font-size: 11px;
    color: var(--accent);
    min-width: 140px;
    max-width: 220px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    flex-shrink: 0;
}

.config-item .config-value {
    flex: 1;
    font-size: 13px;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    min-width: 0;
}

.config-item .config-desc {
    font-size: 11px;
    color: var(--text-dim);
    max-width: 200px;
    min-width: 0;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
}

.config-item .config-item-actions {
    display: flex;
    gap: 4px;
    flex-shrink: 0;
}

/* ── Config Search ───────────────────────── */
.config-search-wrapper {
    position: relative;
    margin-bottom: 16px;
}

.config-search-wrapper input {
    width: 100%;
    padding: 10px 14px 10px 36px;
    background: var(--bg-input);
    border: 1px solid var(--border);
    border-radius: var(--radius);
    color: var(--text);
    font-size: 13px;
    outline: none;
    transition: border-color var(--transition), box-shadow var(--transition);
    font-family: inherit;
}

.config-search-wrapper input:focus {
    border-color: var(--accent);
    box-shadow: 0 0 0 3px var(--accent-glow);
}

.config-search-wrapper .config-search-icon {
    position: absolute;
    left: 12px;
    top: 50%;
    transform: translateY(-50%);
    color: var(--text-dim);
    width: 16px;
    height: 16px;
    pointer-events: none;
}

.config-search-wrapper .config-search-icon svg {
    width: 16px;
    height: 16px;
    fill: none;
    stroke: currentColor;
    stroke-width: 2;
    stroke-linecap: round;
    stroke-linejoin: round;
}

.config-no-results {
    text-align: center;
    padding: 32px 16px;
    color: var(--text-muted);
    font-size: 13px;
}

.config-empty-icon {
    margin-bottom: 8px;
    opacity: 0.3;
}

.config-empty-icon svg {
    width: 32px;
    height: 32px;
    fill: none;
    stroke: currentColor;
    stroke-width: 1.5;
}

/* ── Redesigned Dashboard Stat Cards ──────── */
/* Icon + label on same line, value centered big, description bottom-center */
.dash-redesigned-card {
    display: flex;
    flex-direction: column;
    padding: 20px 16px;
    min-height: 140px;
    position: relative;
}

.dash-redesigned-card .dash-card-header {
    display: flex;
    align-items: center;
    gap: 8px;
    margin-bottom: 0;
    flex-shrink: 0;
}

.dash-redesigned-card .dash-card-header .stat-icon {
    margin-bottom: 0;
    width: 28px;
    height: 28px;
    flex-shrink: 0;
}

.dash-redesigned-card .dash-card-header .stat-icon svg {
    width: 15px;
    height: 15px;
}

.dash-redesigned-card .dash-card-header .stat-label {
    margin-bottom: 0;
    font-size: 10px;
}

.dash-redesigned-card .stat-value {
    flex: 1;
    display: flex;
    align-items: center;
    justify-content: center;
    font-size: 32px;
    font-weight: 800;
    letter-spacing: -0.03em;
    text-align: center;
}

.dash-redesigned-card .stat-sub {
    text-align: center;
    font-size: 11px;
    color: var(--text-dim);
    margin-top: 0;
    flex-shrink: 0;
    padding-top: 4px;
    line-height: 1.3;
}

/* ── Animations ─────────────────────────── */
@keyframes spin {
    to { transform: rotate(360deg); }
}

@keyframes slideIn {
    from { transform: translateX(100%); opacity: 0; }
    to { transform: translateX(0); opacity: 1; }
}

@keyframes fadeIn {
    from { opacity: 0; }
    to { opacity: 1; }
}

@keyframes slideUp {
    from { transform: translateY(10px); opacity: 0; }
    to { transform: translateY(0); opacity: 1; }
}

/* ── Audit pulse indicator ──────────────── */
.sidebar-audit-pulse {
    display: inline-block;
    width: 8px;
    height: 8px;
    border-radius: 50%;
    background: var(--accent);
    margin-left: auto;
    animation: auditPulse 1.5s ease-out;
    box-shadow: 0 0 6px var(--accent);
}

@keyframes auditPulse {
    0% { transform: scale(0.3); opacity: 0; }
    20% { transform: scale(1.2); opacity: 1; }
    40% { transform: scale(0.9); opacity: 0.9; }
    60% { transform: scale(1.1); opacity: 0.8; }
    100% { transform: scale(1); opacity: 0; }
}

/* ── Responsive ─────────────────────────── */
@media (max-width: 1024px) {
    .main { padding: 20px; }
    .modal-detail-grid { grid-template-columns: 1fr; }
    .detail-grid { grid-template-columns: 1fr; }
}

@media (max-width: 768px) {
    .sidebar { display: none; }
    .main { padding: 16px; }
    .stats-grid { grid-template-columns: 1fr 1fr; }
    .form-row { grid-template-columns: 1fr; }
    .form-row-3 { grid-template-columns: 1fr; }
    .section-header { flex-direction: column; align-items: flex-start; }
    .chart-canvas-wrapper { height: 200px; }
    .pagination { flex-direction: column; gap: 8px; }
}

@media (max-width: 480px) {
    .stats-grid { grid-template-columns: 1fr; }
    .modal { padding: 16px; }
}

/* ── Environment Banner ──────────────────────── */
.env-banner {
    padding: 8px 12px;
    font-size: 11px;
    font-weight: 700;
    text-align: center;
    letter-spacing: 0.5px;
    text-transform: uppercase;
    flex-shrink: 0;
    line-height: 1.3;
}

.env-production {
    background: linear-gradient(90deg, #7f1d1d, #991b1b, #7f1d1d);
    color: #fecaca;
    border-bottom: 2px solid #ef4444;
    animation: envPulse 2s ease-in-out infinite;
}

.env-staging {
    background: linear-gradient(90deg, #713f12, #854d0e, #713f12);
    color: #fef9c3;
    border-bottom: 2px solid #eab308;
}

.env-development {
    background: linear-gradient(90deg, #064e3b, #065f46, #064e3b);
    color: #a7f3d0;
    border-bottom: 2px solid #22c55e;
}

@keyframes envPulse {
    0%, 100% { opacity: 1; }
    50% { opacity: 0.85; }
}

/* ── Alert Banners ───────────────────────── */
.alert {
    padding: 10px 14px;
    border-radius: var(--radius);
    font-size: 13px;
    margin-bottom: 14px;
    display: flex;
    align-items: center;
    justify-content: center;
    text-align: center;
    gap: 8px;
}

.alert-info { background: var(--info-bg); border: 1px solid rgba(96, 165, 250, 0.20); color: var(--info-text); }
.alert-success { background: var(--success-bg); border: 1px solid rgba(34, 197, 94, 0.20); color: var(--success); }
.alert-warning { background: var(--warning-bg); border: 1px solid rgba(245, 158, 11, 0.20); color: var(--warning); }
.alert-danger { background: var(--danger-bg); border: 1px solid rgba(248, 113, 113, 0.20); color: var(--danger-text); }

/* ── Detail Sidebar / Table ──────────────── */
.detail-table {
    width: 100%;
    border-collapse: collapse;
    margin-bottom: 16px;
    font-size: 13px;
}

.detail-table tr td {
    padding: 6px 0;
    border: none;
    vertical-align: top;
}

.detail-table tr + tr td {
    border-top: 1px solid var(--border);
}

.dt-label {
    width: 110px;
    font-size: 10px;
    text-transform: uppercase;
    letter-spacing: 0.4px;
    color: var(--text-dim);
    font-weight: 600;
    padding-right: 12px;
    white-space: nowrap;
    background: var(--bg);
}

.dt-value {
    font-size: 13px;
    font-weight: 500;
    background: var(--bg);
}

.detail-sidebar {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 12px;
    padding: 16px;
    background: var(--bg);
    border: 1px solid var(--border);
    border-radius: var(--radius);
    margin-bottom: 16px;
}

.detail-item {
    display: flex;
    flex-direction: column;
    gap: 2px;
}

.detail-item .detail-label {
    font-size: 10px;
    text-transform: uppercase;
    letter-spacing: 0.4px;
    color: var(--text-dim);
    font-weight: 600;
}

.detail-item .detail-value {
    font-size: 13px;
    font-weight: 500;
}

/* ── User Avatar Circle ──────────────────── */
.avatar-circle {
    width: 36px;
    height: 36px;
    border-radius: 50%;
    display: flex;
    align-items: center;
    justify-content: center;
    font-weight: 700;
    font-size: 13px;
    flex-shrink: 0;
}

.avatar-circle.blue { background: var(--info-bg); color: var(--info); }
.avatar-circle.green { background: var(--success-bg); color: var(--success); }
.avatar-circle.purple { background: var(--purple-bg); color: var(--purple); }
.avatar-circle.red { background: var(--danger-bg); color: var(--danger); }
.avatar-circle.gold { background: var(--accent-light); color: var(--accent); }

/* ── File Link (truncated, clickable) ─────── */
.file-link {
    color: var(--accent);
    text-decoration: none;
    font-size: 12px;
    max-width: 200px;
    display: inline-block;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
    vertical-align: middle;
    transition: color var(--transition);
}

.file-link:hover {
    color: var(--accent-hover);
    text-decoration: underline;
}

/* ── User Row ────────────────────────────── */
.user-row {
    display: flex;
    align-items: center;
    gap: 10px;
}

.user-row .user-info .user-name {
    font-weight: 600;
    font-size: 13px;
}

.user-row .user-info .user-email {
    font-size: 11px;
    color: var(--text-dim);
}

/* ── Utility Classes ──────────────────────── */
.text-muted { color: var(--text-muted); }
.text-dim { color: var(--text-dim); }
.text-center { text-align: center; }

.flex-row {
    display: flex;
    gap: 8px;
    flex-wrap: wrap;
    align-items: center;
}

.flex-between {
    display: flex;
    justify-content: space-between;
    align-items: center;
}

.section-subtitle {
    font-size: 13px;
    color: var(--text-muted);
    margin-bottom: 16px;
    line-height: 1.5;
}

.btn-xs {
    font-size: 11px;
    padding: 2px 8px;
    border-radius: var(--radius-sm);
}

.stat-card--clickable {
    cursor: pointer;
}

.stat-icon--lg svg {
    width: 20px;
    height: 20px;
}

.modal-header {
    display: flex;
    justify-content: space-between;
    align-items: center;
    margin-bottom: 16px;
}

.modal-actions {
    display: flex;
    gap: 8px;
    justify-content: flex-end;
    margin-top: 20px;
}

.tier-badge {
    font-size: 10px;
    padding: 2px 8px;
    border-radius: 10px;
    display: inline-flex;
    align-items: center;
    gap: 4px;
    font-weight: 600;
    white-space: nowrap;
}

.form-label {
    font-size: 11px;
    color: var(--text-muted);
    display: block;
    margin-bottom: 4px;
    font-weight: 500;
}

.form-label-compact {
    font-size: 12px;
    font-weight: 600;
    color: var(--text-muted);
    display: block;
    margin-bottom: 4px;
}

.btn-icon-muted {
    background: none;
    border: none;
    cursor: pointer;
    font-size: 12px;
    margin-left: 4px;
    color: var(--text-muted);
    transition: color var(--transition);
}

.btn-icon-muted:hover {
    color: var(--text);
}

.restricted-state {
    text-align: center;
    padding: 32px;
}

.restricted-state .lock-icon {
    font-size: 40px;
    margin-bottom: 8px;
}
```

# File: admin.js
```javascript
// ── State ──────────────────────────────────────────────
let state = {
    token: null,
    view: 'login',
    page: 1,
    pageSize: 20,
    search: '',
    data: null,
    totalCount: 0,
    user: null,
};

const API_BASE = '/api/v1/admin';
const AUTH_API = '/api/v1/admin/auth';
let toastContainer = null;

// ── Init ──────────────────────────────────────────────
document.addEventListener('DOMContentLoaded', () => {
    toastContainer = document.createElement('div');
    toastContainer.className = 'toast-container';
    document.body.appendChild(toastContainer);

    // Check for stored session
    const token = localStorage.getItem('pg_admin_token');
    if (token) {
        state.token = token;
        verifyToken().then(valid => {
            if (valid) renderApp();
            else { state.token = null; localStorage.removeItem('pg_admin_token'); renderLogin(); }
        });
    } else {
        renderLogin();
    }
});

// ── Toast ────────────────────────────────────────────
function toast(message, type = 'info') {
    const el = document.createElement('div');
    el.className = `toast ${type}`;
    el.textContent = message;
    toastContainer.appendChild(el);
    setTimeout(() => el.remove(), 3000);
}

// ── Loading ──────────────────────────────────────────
function renderLoading() {
    document.getElementById('app').innerHTML = '<div class="loading"><div class="spinner"></div></div>';
}

// ── API ───────────────────────────────────────────────
async function apiRequest(method, url, body = null) {
    const headers = { 'Content-Type': 'application/json' };
    if (state.token) headers['Authorization'] = `Bearer ${state.token}`;

    const res = await fetch(url, { method, headers, body: body ? JSON.stringify(body) : null });
    if (res.status === 403) {
        const text = await res.text();
        try { const err = JSON.parse(text); toast(err.message || 'Forbidden', 'error'); }
        catch { toast('Access denied from external IP', 'error'); }
        return null;
    }
    if (!res.ok) {
        const text = await res.text();
        try { const err = JSON.parse(text); toast(err.message || err.error || 'Request failed', 'error'); }
        catch { toast(`Request failed (${res.status})`, 'error'); }
        return null;
    }
    return res.status === 204 ? true : res.json();
}

function apiGet(path) { return apiRequest('GET', `${API_BASE}${path}`); }
function apiPost(path, body) { return apiRequest('POST', `${API_BASE}${path}`, body); }
function apiPut(path, body) { return apiRequest('PUT', `${API_BASE}${path}`, body); }
function apiDel(path) { return apiRequest('DELETE', `${API_BASE}${path}`); }
function authPost(path, body) { return apiRequest('POST', `${AUTH_API}${path}`, body); }

// ── Auth ───────────────────────────────────────────────
async function verifyToken() {
    const res = await authPost('/verify');
    if (res) { state.user = res; return true; }
    return false;
}

// ── Render: Login ──────────────────────────────────────
function renderLogin() {
    state.view = 'login';
    document.getElementById('app').innerHTML = `
        <div class="login-page">
            <div class="login-card">
                <div class="logo"><div class="logo-icon">PG</div></div>
                <h1>PayGuard Admin</h1>
                <p class="subtitle">Sign in to manage the platform</p>
                <form id="loginForm">
                    <div class="form-group">
                        <label>Email</label>
                        <input type="email" id="loginEmail" required placeholder="admin@payguard.com">
                    </div>
                    <div class="form-group">
                        <label>Password</label>
                        <input type="password" id="loginPassword" required placeholder="Enter your password">
                    </div>
                    <button type="submit" class="btn btn-primary btn-full">Sign In</button>
                </form>
                <p id="loginError" style="color:var(--danger);font-size:13px;margin-top:12px;display:none"></p>
            </div>
        </div>`;

    document.getElementById('loginForm').addEventListener('submit', async (e) => {
        e.preventDefault();
        const email = document.getElementById('loginEmail').value;
        const password = document.getElementById('loginPassword').value;
        const errorEl = document.getElementById('loginError');
        errorEl.style.display = 'none';

        renderLoading();
        const res = await authPost('/login', { login: email, password });
        if (res) {
            state.token = res.accessToken;
            localStorage.setItem('pg_admin_token', res.accessToken);
            state.user = { adminId: res.userId, roles: res.roles };
            renderApp();
            toast('Logged in successfully', 'success');
        } else {
            errorEl.textContent = 'Invalid credentials or not authorized';
            errorEl.style.display = 'block';
            renderLogin();
        }
    });
}

// ── Render: App ────────────────────────────────────────
function renderApp() {
    state.view = 'dashboard';
    renderSidebar();
    loadDashboard();
}

// ── SVG icon helper ──
function sidebarIcon(svgContent) {
    return `<span class="icon"><svg viewBox="0 0 24 24">${svgContent}</svg></span>`;
}

function renderSidebar() {
    // Define nav items organized by section
    const mainNav = [
        { id: 'dashboard', label: 'Dashboard', icon: '<path d="M3 9l9-7 9 7v11a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2z"/><polyline points="9 22 9 12 15 12 15 22"/>' },
        { id: 'transactions', label: 'Transactions', icon: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="16" y1="13" x2="8" y2="13"/><line x1="16" y1="17" x2="8" y2="17"/><polyline points="10 9 9 9 8 9"/>' },
        { id: 'kyc', label: 'KYC Reviews', icon: '<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>' },
        { id: 'disputes', label: 'Disputes', icon: '<path d="m16 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="m2 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="M7 21h10"/><path d="M12 3v18"/><path d="M3 7h2c2 0 5-1 7-2 2 1 5 2 7 2h2"/>' },
        { id: 'payments', label: 'Payments', icon: '<line x1="12" y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6"/>' },
        { id: 'kyb', label: 'KYB Threshold', icon: '<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>' },
        { id: 'approvals', label: 'Approvals', icon: '<polyline points="9 11 12 14 22 4"/><path d="M21 12v7a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h11"/>' },
        { id: 'rules', label: 'Escrow Rules', icon: '<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/><line x1="9" y1="15" x2="15" y2="15"/>' },
    ];

    const userNav = [
        { id: 'appusers', label: 'App Users', icon: '<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>' },
    ];

    const settingsNav = [
        { id: 'teams', label: 'Teams', icon: '<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>' },
        { id: 'mock', label: 'Mock Mode', icon: '<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>' },
        { id: 'lockdown', label: 'Lockdown', icon: '<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>' },
        { id: 'audit', label: 'Audit Logs', icon: '<path d="M12 20h9"/><path d="M16.5 3.5a2.121 2.121 0 0 1 3 3L7 19l-4 1 1-4L16.5 3.5z"/>' },
        { id: 'config', label: 'Configurations', icon: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.65 1.65 0 0 0 .33 1.82l.06.06a2 2 0 0 1 0 2.83 2 2 0 0 1-2.83 0l-.06-.06a1.65 1.65 0 0 0-1.82-.33 1.65 1.65 0 0 0-1 1.51V21a2 2 0 0 1-2 2 2 2 0 0 1-2-2v-.09A1.65 1.65 0 0 0 9 19.4a1.65 1.65 0 0 0-1.82.33l-.06.06a2 2 0 0 1-2.83 0 2 2 0 0 1 0-2.83l.06-.06A1.65 1.65 0 0 0 4.68 15a1.65 1.65 0 0 0-1.51-1H3a2 2 0 0 1-2-2 2 2 0 0 1 2-2h.09A1.65 1.65 0 0 0 4.6 9a1.65 1.65 0 0 0-.33-1.82l-.06-.06a2 2 0 0 1 0-2.83 2 2 0 0 1 2.83 0l.06.06A1.65 1.65 0 0 0 9 4.68a1.65 1.65 0 0 0 1-1.51V3a2 2 0 0 1 2-2 2 2 0 0 1 2 2v.09a1.65 1.65 0 0 0 1 1.51 1.65 1.65 0 0 0 1.82-.33l.06-.06a2 2 0 0 1 2.83 0 2 2 0 0 1 0 2.83l-.06.06a1.65 1.65 0 0 0-.33 1.82V9a1.65 1.65 0 0 0 1.51 1H21a2 2 0 0 1 2 2 2 2 0 0 1-2 2h-.09a1.65 1.65 0 0 0-1.51 1z"/>' },
        { id: 'adapters', label: 'Adapters', icon: '<path d="M4 9V5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v4"/><path d="M2 9h20v6H2z"/><path d="M4 15v4a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4"/>' },
        { id: 'breakglass', label: 'Break-Glass', icon: '<circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>' },
        { id: 'errorevents', label: 'Error Events', icon: '<path d="M10.29 3.86L1.82 18a2 2 0 0 0 1.71 3h16.94a2 2 0 0 0 1.71-3L13.71 3.86a2 2 0 0 0-3.42 0z"/><line x1="12" y1="9" x2="12" y2="13"/><line x1="12" y1="17" x2="12.01" y2="17"/>' },
    ];

    function renderNavGroup(items) {
        return items.map(n => `
            <button class="sidebar-link ${state.view === n.id ? 'active' : ''}"
                    onclick="switchView('${n.id}')">
                ${sidebarIcon(n.icon)} ${n.label}
            </button>
        `).join('');
    }

    // Save sidebar scroll position before re-render
    const oldSidebar = document.querySelector('.sidebar-nav');
    const savedScrollTop = oldSidebar ? oldSidebar.scrollTop : 0;

    const env = window.APP_ENV || 'Development';
    const envHtml = env === 'Production'
        ? '<div class="env-banner env-production">\u26A0\uFE0F PRODUCTION — LIVE FUNDS</div>'
        : env === 'Staging'
        ? '<div class="env-banner env-staging">\uD83D\uDFE1 STAGING — TEST DATA ONLY</div>'
        : '<div class="env-banner env-development">\uD83D\uDFE2 DEVELOPMENT</div>';
    const sidebarHtml = `
        <aside class="sidebar">
            ${envHtml}
            <div class="sidebar-logo">PayGuard Admin</div>
            <div class="sidebar-refresh-row">
                <button class="sidebar-link" onclick="refreshView()">
                    ${sidebarIcon('<polyline points="23 4 23 10 17 10"/><polyline points="1 20 1 14 7 14"/><path d="M3.51 9a9 9 0 0 1 14.85-3.36L23 10M1 14l4.64 4.36A9 9 0 0 0 20.49 15"/>')} Refresh current view
                </button>
            </div>
            <nav class="sidebar-nav">
                <div class="sidebar-section">MAIN</div>
                ${renderNavGroup(mainNav)}
                <div class="sidebar-section">USERS</div>
                ${renderNavGroup(userNav)}
                <div class="sidebar-section">SETTINGS</div>
                ${renderNavGroup(settingsNav)}
            </nav>
            <div class="sidebar-footer">
                <button class="sidebar-link" onclick="handleLogout()">
                    ${sidebarIcon('<path d="M9 21H5a2 2 0 0 1-2-2V5a2 2 0 0 1 2-2h4"/><polyline points="16 17 21 12 16 7"/><line x1="21" y1="12" x2="9" y2="12"/>')} Sign Out
                </button>
            </div>
        </aside>
        <main class="main" id="mainContent"></main>`;

    document.getElementById('app').innerHTML = sidebarHtml;

    // Restore sidebar scroll position after re-render
    requestAnimationFrame(() => {
        const newSidebar = document.querySelector('.sidebar-nav');
        if (newSidebar) newSidebar.scrollTop = savedScrollTop;
    });
}

function switchView(view) {
    state.view = view;
    state.page = 1;
    state.search = '';
    renderSidebar();
    switch (view) {
        case 'dashboard': loadDashboard(); break;
        case 'appusers': loadAppUsers(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
        case 'teams': loadTeams(); break;
        case 'breakglass': loadBreakGlass(); break;
        case 'errorevents': loadErrorEvents(); break;
    }
}

async function handleLogout() {
    state.token = null;
    localStorage.removeItem('pg_admin_token');
    renderLogin();
    toast('Logged out', 'info');
}

// ── Helpers ────────────────────────────────────────────
function escapeHtml(str) {
    if (!str) return '';
    return String(str).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;');
}

function renderPagination() {
    const totalPages = Math.ceil(state.totalCount / state.pageSize) || 1;
    return `
        <div class="pagination">
            <button onclick="prevPage()" ${state.page <= 1 ? 'disabled' : ''}>Previous</button>
            <span class="page-info">Page ${state.page} of ${totalPages} (${state.totalCount} total)</span>
            <button onclick="nextPage()" ${state.page >= totalPages ? 'disabled' : ''}>Next</button>
        </div>`;
}

function prevPage() { if (state.page > 1) { state.page--; refreshView(); } }
function nextPage() { state.page++; refreshView(); }
function doSearch() {
    state.search = document.getElementById('searchInput')?.value || '';
    state.page = 1;
    refreshView();
}

function refreshView() {
    switch (state.view) {
        case 'dashboard': loadDashboard(); break;
        case 'appusers': loadAppUsers(); break;
        case 'transactions': loadTransactions(); break;
        case 'kyc': loadKyc(); break;
        case 'disputes': loadDisputes(); break;
        case 'payments': loadPayments(); break;
        case 'config': loadConfig(); break;
        case 'kyb': loadKybThreshold(); break;
        case 'approvals': loadApprovals(); break;
        case 'adapters': loadAdapters(); break;
        case 'rules': loadRules(); break;
        case 'audit': loadAuditLogs(); break;
        case 'lockdown': loadLockdown(); break;
        case 'mock': loadMockMode(); break;
        case 'teams': loadTeams(); break;
        case 'breakglass': loadBreakGlass(); break;
        case 'errorevents': loadErrorEvents(); break;
    }
}

// ── Adapters ──────────────────────────────────────────
const ADAPTER_API = '/api/v1/adapter';

// Maps display titles to URL-safe segments for the adapter API routes
function adapterSegment(title) {
    var map = {
        'payment': 'payment',
        'payment gateway': 'payment',
        'payments': 'payment',
        'identity (kyc)': 'identity',
        'identity': 'identity',
        'kyc': 'identity',
        'ivr (telephony)': 'ivr',
        'ivr': 'ivr',
        'telephony': 'ivr',
        'sms': 'sms',
        'email': 'email',
        'voiceotp': 'voiceotp',
        'storage': 'storage'
    };
    return map[title.toLowerCase().trim()] || title.toLowerCase().replace(/[^a-z0-9]/g, '');
}
const TITLE_TO_SEGMENT = {}; // Deprecated — use adapterSegment(title) instead

async function loadAdapters() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const status = await apiRequest('GET', `${ADAPTER_API}/status`);
    if (!status) { main.innerHTML = '<p>Failed to load adapter status</p>'; return; }

    function renderProviderGroup(title, group) {
        if (!group || !group.providers || group.providers.length === 0) {
            return `<div class="section-header" style="margin-top:20px"><h3>${title}</h3></div><p class="text-muted">No providers configured</p>`;
        }
        const seg = adapterSegment(title) || title.toLowerCase();
        const providerNames = group.providers.map(p => escapeHtml(p.name)).join(',');
        const options = group.providers.map(p =>
            `<option value="${escapeHtml(p.name)}" ${p.name === group.activeProvider ? 'selected' : ''}>${escapeHtml(p.name)}</option>`
        ).join('');
        const routingOptions = ['SingleActive', 'ManualFailover', 'AutomaticFailover', 'UserChoice']
            .map(m => `<option value="${m}" ${m === group.routingMode ? 'selected' : ''}>${m}</option>`)
            .join('');

        const rows = group.providers.map(p => `
            <tr>
                <td><span class="badge badge-${p.healthy ? 'green' : 'red'}">${escapeHtml(p.name)}</span></td>
                <td><span class="badge badge-${p.enabled ? 'green' : 'gray'}">${p.enabled ? 'Yes' : 'No'}</span></td>
                <td>
                    <span id="priority-${seg}-${escapeHtml(p.name)}">${p.priority}</span>
                    <button class="btn btn-xs btn-outline" style="margin-left:4px;padding:2px 6px;font-size:11px" onclick="editAdapterPriority('${seg}', '${escapeHtml(p.name)}')">✏️</button>
                </td>
                <td><span class="badge badge-${p.healthy ? 'green' : 'red'}">${p.healthy ? 'Healthy' : 'Unhealthy'}</span></td>
                <td>
                    <button class="btn btn-sm btn-${p.enabled ? 'danger' : 'primary'}" onclick="toggleAdapter('${seg}', '${escapeHtml(p.name)}', ${!p.enabled})">
                        ${p.enabled ? 'Disable' : 'Enable'}
                    </button>
                </td>
            </tr>`).join('');

        return `
            <div class="card" style="margin-bottom:20px;padding:20px">
                <div class="section-header"><h3>${title}</h3></div>
                <div style="display:flex;gap:16px;flex-wrap:wrap;margin-bottom:16px">
                    <div style="flex:1;min-width:200px">
                        <label class="form-label-compact">Active Provider</label>
                        <div style="display:flex;gap:8px">
                            <select id="active-provider-${seg}" class="form-select" style="flex:1">
                                ${options}
                            </select>
                            <button class="btn btn-sm btn-primary" onclick="setActiveAdapterProvider('${seg}')">Apply</button>
                        </div>
                    </div>
                    <div style="flex:1;min-width:200px">
                        <label class="form-label-compact">Routing Mode</label>
                        <div style="display:flex;gap:8px">
                            <select id="routing-mode-${seg}" class="form-select" style="flex:1">
                                ${routingOptions}
                            </select>
                            <button class="btn btn-sm btn-primary" onclick="setAdapterRoutingMode('${seg}')">Apply</button>
                        </div>
                    </div>
                </div>
                <div class="table-container">
                    <table>
                        <thead><tr><th>Provider</th><th>Enabled</th><th>Priority</th><th>Health</th><th>Actions</th></tr></thead>
                        <tbody>${rows}</tbody>
                    </table>
                </div>
            </div>`;
    }

    main.innerHTML = `
        <div class="section-header"><h2>Adapter Providers</h2>
            <p class="section-subtitle">Manage runtime-switchable external service providers. Changes take effect within 30 seconds.</p>
        </div>
        ${renderProviderGroup('Payment', status.payment)}
        ${renderProviderGroup('Identity (KYC)', status.identity)}
        ${renderProviderGroup('IVR (Telephony)', status.ivr)}`;
}

async function toggleAdapter(type, providerName, enable) {
    const action = enable ? 'enable' : 'disable';
    if (!confirm(`${action.charAt(0).toUpperCase() + action.slice(1)} ${providerName}?`)) return;
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/${providerName}/toggle`, { enabled: enable });
    if (res) {
        toast(`Provider ${providerName} ${action}d`, 'success');
        loadAdapters();
    }
}

async function setActiveAdapterProvider(type) {
    const select = document.getElementById(`active-provider-${type}`);
    if (!select) return;
    const providerName = select.value;
    if (!providerName) return;
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/active-provider`, { providerName });
    if (res) {
        toast(`Active ${type} provider set to ${providerName}`, 'success');
        loadAdapters();
    }
}

async function setAdapterRoutingMode(type) {
    const select = document.getElementById(`routing-mode-${type}`);
    if (!select) return;
    const mode = select.value;
    if (!mode) return;
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/routing-mode`, { mode });
    if (res) {
        toast(`${type} routing mode set to ${mode}`, 'success');
        loadAdapters();
    }
}

async function editAdapterPriority(type, providerName) {
    const current = document.getElementById(`priority-${type}-${providerName}`)?.textContent || '99';
    const newPriority = prompt(`Enter new priority for ${providerName} (current: ${current}, lower = higher priority):`, current);
    if (!newPriority || newPriority === current) return;
    const priority = parseInt(newPriority, 10);
    if (isNaN(priority) || priority < 0 || priority > 999) {
        toast('Priority must be a number between 0 and 999', 'error');
        return;
    }
    const res = await apiRequest('PUT', `${ADAPTER_API}/${type}/${encodeURIComponent(providerName)}/priority`, { priority });
    if (res) {
        toast(`Priority for ${providerName} set to ${priority}`, 'success');
        loadAdapters();
    }
}

// ── Trend Chart ─────────────────────────────────────────
let trendChartInstance = null;
let trendChartInitialized = false;
let errorTrendChartInstance = null;

async function loadTrendChart(days, btn) {
    // Update active tab styling
    document.querySelectorAll('.chart-tab[data-days]').forEach(t => t.classList.remove('active'));
    if (btn) btn.classList.add('active');

    const data = await apiGet(`/dashboard/trends?days=${days}`);
    if (!data || data.length === 0) return;

    const labels = data.map(d => d.date ? new Date(d.date).toLocaleDateString('en-GB', {day:'numeric', month:'short'}) : '');
    const values = data.map(d => d.count || d.volume || 0);

    const canvas = document.getElementById('trendChart');
    if (!canvas) return;

    if (trendChartInstance) trendChartInstance.destroy();

    const ctx = canvas.getContext('2d');
    trendChartInstance = new Chart(ctx, {
        type: 'line',
        data: {
            labels,
            datasets: [{
                label: 'Transactions',
                data: values,
                borderColor: '#F5A623',
                backgroundColor: 'rgba(245, 166, 35, 0.08)',
                fill: true,
                tension: 0.3,
                pointRadius: 3,
                pointHoverRadius: 5,
                borderWidth: 2,
            }]
        },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            plugins: { legend: { display: false } },
            scales: {
                x: {
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                },
                y: {
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                }
            }
        }
    });
}

// ── Escrow Rules ───────────────────────────────────────
const RULES_STATUS_MAP = {
    0: 'Created', 1: 'AwaitingFunding', 2: 'Funded', 3: 'InProgress',
    4: 'Delivered', 5: 'Disputed', 6: 'UnderReview', 7: 'Released',
    8: 'Refunded', 9: 'Cancelled', 10: 'PayoutInitiated',
    11: 'PayoutSettled', 12: 'PayoutFailed'
};

async function loadRules() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const rules = await apiRequest('GET', '/api/v1/rules-admin');
    if (!rules) { main.innerHTML = '<p>Failed to load escrow rules</p>'; return; }

    if (rules.length === 0) {
        main.innerHTML = `
            <div class="section-header"><h2>Escrow State Transition Rules</h2>
            <p class="section-subtitle">No configurable rules defined. The F# engine default transitions apply.</p></div>`;
        return;
    }

    const rows = rules.map(r => `
        <tr>
            <td>${escapeHtml(r.label)}</td>
            <td><span class="badge badge-blue">${RULES_STATUS_MAP[r.fromStatusCode] || r.fromStatusCode}</span></td>
            <td><code>${escapeHtml(r.transitionName)}</code></td>
            <td><span class="badge badge-blue">${RULES_STATUS_MAP[r.toStatusCode] || r.toStatusCode}</span></td>
            <td>
                <label class="switch">
                    <input type="checkbox" ${r.isEnabled ? 'checked' : ''} onchange="toggleRule('${r.id}', this.checked)">
                    <span class="slider"></span>
                </label>
            </td>
            <td>${r.isOverride ? '<span class="badge badge-yellow">Override</span>' : '<span class="badge badge-gray">Default</span>'}</td>
            <td>${escapeHtml(r.notes || '-')}</td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Escrow State Transition Rules</h2>
            <p class="section-subtitle">
                Override rules allow specific state transitions that the F# engine would otherwise reject.
                Toggle a rule on to bypass the hardcoded flow for that specific path.
            </p>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>Rule</th><th>From State</th><th>Transition</th><th>To State</th><th>Enabled</th><th>Type</th><th>Notes</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

async function toggleRule(id, enabled) {
    const res = await apiRequest('PUT', `/api/v1/rules-admin/${id}/toggle`, { enabled });
    if (res) {
        toast(`Rule ${enabled ? 'enabled' : 'disabled'}`, 'success');
    } else {
        loadRules(); // Reload to reset the toggle if the API call failed
    }
}

// ── Dashboard ─────────────────────────────────────────
async function loadDashboard() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const [metrics, sla] = await Promise.all([
        apiGet('/dashboard'),
        apiGet('/dashboard/sla'),
    ]);

    if (!metrics) { main.innerHTML = '<p>Failed to load dashboard</p>'; return; }

    function statIcon(svgBody, colorClass) {
        return `<div class="stat-icon ${colorClass}"><svg viewBox="0 0 24 24">${svgBody}</svg></div>`;
    }

    main.innerHTML = `
        <div class="section-header"><h2>Dashboard Overview</h2></div>
        <div class="stats-grid">
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/>', 'blue')}<span class="stat-label">Total Users</span></div>
                <div class="stat-value blue">${metrics.totalUsers}</div>
                <div class="stat-sub">Registered accounts</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="M17 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="9" cy="7" r="4"/><path d="M23 21v-2a4 4 0 0 0-3-3.87"/><path d="M16 3.13a4 4 0 0 1 0 7.75"/>', 'green')}<span class="stat-label">Active Users</span></div>
                <div class="stat-value green">${metrics.activeUsers}</div>
                <div class="stat-sub">Active in last 30 days</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="M14 2H6a2 2 0 0 0-2 2v16a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2V8z"/><polyline points="14 2 14 8 20 8"/>', 'purple')}<span class="stat-label">Transactions</span></div>
                <div class="stat-value">${metrics.totalTransactions}</div>
                <div class="stat-sub">${metrics.completedTransactions} completed</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="m16 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="m2 16 3-8 3 8c-.87.65-1.92 1-3 1s-2.13-.35-3-1Z"/><path d="M7 21h10"/><path d="M12 3v18"/><path d="M3 7h2c2 0 5-1 7-2 2 1 5 2 7 2h2"/>', 'red')}<span class="stat-label">Active Disputes</span></div>
                <div class="stat-value red">${metrics.activeDisputes}</div>
                <div class="stat-sub">Open & under review</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<rect x="3" y="11" width="18" height="11" rx="2" ry="2"/><path d="M7 11V7a5 5 0 0 1 10 0v4"/>', 'yellow')}<span class="stat-label">Pending KYC</span></div>
                <div class="stat-value yellow">${metrics.pendingKycReviews}</div>
                <div class="stat-sub">Awaiting review</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<line x1="12" y1="1" x2="12" y2="23"/><path d="M17 5H9.5a3.5 3.5 0 0 0 0 7h5a3.5 3.5 0 0 1 0 7H6"/>', 'green')}<span class="stat-label">Escrow Volume</span></div>
                <div class="stat-value green">₦${Number(metrics.totalEscrowVolume).toLocaleString()}</div>
                <div class="stat-sub">Total value in escrow</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<polyline points="22 12 18 12 15 21 9 3 6 12 2 12"/>', 'purple')}<span class="stat-label">Platform Revenue</span></div>
                <div class="stat-value">₦${Number(metrics.platformRevenue).toLocaleString()}</div>
                <div class="stat-sub">Total fees collected</div>
            </div>
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="M4 7V5a2 2 0 0 1 2-2h12a2 2 0 0 1 2 2v2"/><path d="M2 7h20v6H2z"/><path d="M4 13v4a2 2 0 0 0 2 2h12a2 2 0 0 0 2-2v-4"/>', 'green')}<span class="stat-label">Successful Payments</span></div>
                <div class="stat-value green">${metrics.successfulPayments} / ${metrics.totalPayments}</div>
                <div class="stat-sub">Payment success rate</div>
            </div>
            ${metrics.averageSettlementVelocityHours !== undefined && metrics.averageSettlementVelocityHours !== null ? `
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<circle cx="12" cy="12" r="10"/><polyline points="12 6 12 12 16 14"/>', metrics.averageSettlementVelocityHours < 24 ? 'green' : metrics.averageSettlementVelocityHours < 72 ? 'yellow' : 'red')}<span class="stat-label">Avg Lifecycle</span></div>
                <div class="stat-value ${metrics.averageSettlementVelocityHours < 24 ? 'green' : metrics.averageSettlementVelocityHours < 72 ? 'yellow' : 'red'}">${Number(metrics.averageSettlementVelocityHours).toFixed(1)}h</div>
                <div class="stat-sub">Creation to settlement</div>
            </div>` : ''}
            ${metrics.totalTelephonyCalls !== undefined && metrics.totalTelephonyCalls > 0 ? `
            <div class="stat-card dash-redesigned-card">
                <div class="dash-card-header">${statIcon('<path d="M22 16.92v3a2 2 0 0 1-2.18 2 19.79 19.79 0 0 1-8.63-3.07 19.5 19.5 0 0 1-6-6 19.79 19.79 0 0 1-3.07-8.67A2 2 0 0 1 4.11 2h3a2 2 0 0 1 2 1.72 12.84 12.84 0 0 0 .7 2.81 2 2 0 0 1-.45 2.11L8.09 9.91a16 16 0 0 0 6 6l1.27-1.27a2 2 0 0 1 2.11-.45 12.84 12.84 0 0 0 2.81.7A2 2 0 0 1 22 16.92z"/>', 'purple')}<span class="stat-label">IVR Call Costs</span></div>
                <div class="stat-value">₦${Number(metrics.totalTelephonyCost).toLocaleString(undefined, {minimumFractionDigits:2, maximumFractionDigits:2})}</div>
                <div class="stat-sub">${metrics.totalTelephonyCalls} calls · ₦${Number(metrics.averageCostPerCall).toFixed(2)} avg</div>
            </div>` : ''}
        </div>
        ${sla ? `
        ${typeof Chart !== 'undefined' ? `
        <div class="chart-container" style="margin-top:16px">
            <div class="chart-header">
                <h3>Transaction Trends</h3>
                <div class="chart-tabs">
                    <button class="chart-tab active" data-days="7" onclick="loadTrendChart(7, this)">7d</button>
                    <button class="chart-tab" data-days="30" onclick="loadTrendChart(30, this)">30d</button>
                    <button class="chart-tab" data-days="90" onclick="loadTrendChart(90, this)">90d</button>
                </div>
            </div>
            <div class="chart-canvas-wrapper">
                <canvas id="trendChart"></canvas>
            </div>
            <div class="stat-sub" style="margin-top:8px;text-align:center">Transaction volume over time</div>
        </div>` : ''}
        <div class="section-header" style="margin-top:8px"><h2>SLA Status</h2></div>
        <div class="stats-grid">
            <div class="stat-card">
                <div class="stat-label">KYC Compliance</div>                            <div class="stat-value ${(sla.kyConfig?.complianceRate ?? 0) >= 90 ? 'green' : 'yellow'}">${sla.kyConfig?.complianceRate ?? 0}%</div>
                                <div class="stat-sub">Pending: ${sla.kycPendingCount ?? 0} | Breached: ${sla.kycBreachedCount ?? 0}</div>
                            </div>
                            <div class="stat-card">
                                <div class="stat-label">Dispute Compliance</div>
                                <div class="stat-value ${(sla.disputeConfig?.complianceRate ?? 0) >= 90 ? 'green' : 'yellow'}">${sla.disputeConfig?.complianceRate ?? 0}%</div>
                                <div class="stat-sub">Open: ${sla.disputeOpenCount ?? 0} | Breached: ${sla.disputeBreachedCount ?? 0}</div>
            </div>
        </div>` : ''}
        <div id="degradedDepsSection" style="display:none"></div>
        <div class="section-header" style="margin-top:16px"><h2>Quick Actions</h2></div>
        <div class="stats-grid">
            ${state.user?.roles?.includes('SuperAdmin') || state.user?.roles?.includes('Viewer') ? `
            <div class="stat-card" style="cursor:pointer" onclick="switchView('config')">
                <div class="stat-icon" style="font-size:20px">⚙️</div>
                <div class="stat-label">System Configuration</div>
                <div class="stat-sub">View and manage all system configuration values</div>
            </div>` : ''}
            ${state.user?.roles?.includes('SuperAdmin') ? `
            <div class="stat-card" style="cursor:pointer" onclick="switchView('approvals')">
                <div class="stat-icon" style="font-size:20px">✅</div>
                <div class="stat-label">Pending Approvals</div>
                <div class="stat-sub">Review and approve Maker-Checker requests</div>
            </div>` : ''}
            <div class="stat-card" style="cursor:pointer" onclick="switchView('kyb')">
                <div class="stat-icon" style="font-size:20px">📈</div>
                <div class="stat-label">KYB Threshold Sellers</div>
                <div class="stat-sub">Sellers exceeding ₦20M monthly volume without KYB</div>
            </div>
        </div>`;

        // Load degraded dependencies
        loadDegradedDependencies();

        // Auto-load trend chart on first dashboard load
        if (typeof Chart !== 'undefined' && !trendChartInitialized) {
            trendChartInitialized = true;
            setTimeout(() => {
                const firstTab = document.querySelector('.chart-tab[data-days="7"]');
                if (firstTab) loadTrendChart(7, firstTab);
            }, 200);
        }
}

// ── Degraded Dependencies ────────────────────────────
async function loadDegradedDependencies() {
    const section = document.getElementById('degradedDepsSection');
    if (!section) return;
    const deps = await apiGet('/dashboard/degraded-dependencies');
    if (!deps || !deps.hasDegradedDependencies) {
        section.style.display = 'none';
        section.innerHTML = '';
        return;
    }
    var cards = deps.dependencies.filter(function(d) { return !d.isHealthy; }).map(function(d) {
        var lastGood = d.lastKnownGoodAt ? new Date(d.lastKnownGoodAt).toLocaleString() : 'Unknown';
        return '<div class="stat-card" style="border-color:var(--danger);border-width:2px">' +
            '<div class="stat-label" style="color:var(--danger-text)">\u26A0\uFE0F ' + escapeHtml(d.name) + '</div>' +
            '<div class="stat-value red" style="font-size:16px">' + escapeHtml(d.category) + '</div>' +
            '<div class="stat-sub" style="margin-top:4px">' +
            (d.isFallbackActive ? '<span style="color:var(--warning)">Fallback active</span> &middot; ' : '') +
            'Last known good: ' + lastGood +
            (d.errorMessage ? '<br><span style="color:var(--danger-text);font-size:11px">' + escapeHtml(d.errorMessage) + '</span>' : '') +
            '</div>' +
            '</div>';
    }).join('');
    if (cards) {
        section.innerHTML = '<div class="section-header" style="margin-top:8px"><h2 style="color:var(--danger-text)">\u26A0\uFE0F Degraded Dependencies</h2></div>' +
            '<div class="stats-grid">' + cards + '</div>';
        section.style.display = 'block';
    } else {
        section.style.display = 'none';
    }
}

// ── Users ─────────────────────────────────────────────
async function loadAppUsers() {
    const main = document.getElementById('mainContent');
    const searchParam = state.search ? `&search=${encodeURIComponent(state.search)}` : '';
    main.innerHTML = `
        <div class="section-header"><h2>App Users</h2></div>
        <div class="search-bar">
            <input type="text" id="searchInput" placeholder="Search by email, name, phone..." value="${escapeHtml(state.search)}" onkeydown="if(event.key==='Enter')doSearch()">
            <button class="btn btn-primary btn-sm" onclick="doSearch()">Search</button>
        </div>
        <div class="loading"><div class="spinner"></div></div>`;

    const res = await apiGet(`/users?role=app&page=${state.page}&pageSize=${state.pageSize}${searchParam}`);
    const table = document.getElementById('userTable') || main.querySelector('.loading');
    if (!res) { main.innerHTML = '<p>Failed to load users</p>'; return; }

    state.totalCount = res.totalCount || 0;
    const items = res.items || [];
    const rows = items.map(u => `
        <tr>
            <td>${escapeHtml(u.firstName)} ${escapeHtml(u.lastName)}</td>
            <td>${escapeHtml(u.email)}</td>
            <td>${escapeHtml(u.phoneNumber || '-')}</td>
            <td><span class="badge badge-${u.kycStatus === 'Verified' ? 'green' : u.kycStatus === 'Pending' ? 'yellow' : 'gray'}">${u.kycStatus}</span></td>
            <td>${u.trustScore}</td>
            <td>${u.roles.map(r => `<span class="badge badge-blue">${r}</span>`).join(' ')}</td>
            <td>${u.isDisabled ? '<span class="badge badge-red">Disabled</span>' : '<span class="badge badge-green">Active</span>'}</td>
            <td>
                <button class="btn btn-sm btn-outline" onclick="showUserDetail('${u.id}')">View</button>
                ${u.isDisabled
                    ? `<button class="btn btn-sm btn-primary" onclick="enableUser('${u.id}')">Enable</button>`
                    : `<button class="btn btn-sm btn-danger" onclick="disableUser('${u.id}')">Disable</button>`}
            </td>
        </tr>`).join('');

    const tableHtml = `
        <div class="table-container">
            <table>
                <thead><tr><th>Name</th><th>Email</th><th>Phone</th><th>KYC</th><th>Trust</th><th>Roles</th><th>Status</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`;

    table.outerHTML = tableHtml;
}

async function showUserDetail(id) {
    const user = await apiGet('/users/' + id);
    if (!user) return;
    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    var currentRoles = (user.roles || []).join(', ');
    modal.innerHTML =
        '<div class="modal" style="max-width:700px">' +
        '<div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:16px">' +
        '<div>' +
        '<h3 style="margin-bottom:4px">' + escapeHtml(user.firstName) + ' ' + escapeHtml(user.lastName) + '</h3>' +
        '<span class="badge badge-' + (user.isDisabled ? 'red' : 'green') + '">' + (user.isDisabled ? 'Disabled' : 'Active') + '</span>' +
        '<span class="badge badge-blue" style="margin-left:4px">' + currentRoles + '</span>' +
        '</div>' +
        '</div>' +
        '<div class="stats-grid" style="margin-bottom:16px;grid-template-columns:repeat(auto-fill,minmax(150px,1fr))">' +
        '<div class="stat-card"><div class="stat-label">Email</div>' + escapeHtml(user.email) + '</div>' +
        '<div class="stat-card"><div class="stat-label">Phone</div>' + escapeHtml(user.phoneNumber || '-') + '</div>' +
        '<div class="stat-card"><div class="stat-label">Trust Score</div>' + (user.trustScore ?? 'N/A') + '</div>' +
        '<div class="stat-card"><div class="stat-label">Joined</div>' + (user.createdAt ? new Date(user.createdAt).toLocaleDateString() : '-') + '</div>' +
        '<div class="stat-card"><div class="stat-label">Last Login</div>' + (user.lastLoginAt ? new Date(user.lastLoginAt).toLocaleString() : 'Never') + '</div>' +
        '<div class="stat-card"><div class="stat-label">User ID</div><code style="font-size:11px">' + user.id + '</code></div>' +
        '</div>' +
        '<div style="border-top:1px solid var(--border);padding-top:16px;margin-bottom:16px">' +
        '<h4 style="margin-bottom:8px">Account Actions</h4>' +
        '<div style="display:flex;gap:6px;flex-wrap:wrap">' +
        (user.isDisabled
            ? '<button class="btn btn-sm btn-primary" onclick="enableUser(\'' + user.id + '\');this.closest(\'.modal-overlay\').remove()">Enable User</button>'
            : '<button class="btn btn-sm btn-danger" onclick="disableUser(\'' + user.id + '\');this.closest(\'.modal-overlay\').remove()">Disable User</button>') +
        '<button class="btn btn-sm btn-warning" onclick="updateUserTrustScore(\'' + user.id + '\')">Update Trust Score</button>' +
        '<button class="btn btn-sm btn-outline" onclick="manageUserRoles(\'' + user.id + '\', \'' + escapeHtml(currentRoles) + '\')">Manage Roles</button>' +
        '<button class="btn btn-sm btn-danger" onclick="revokeUserTokens(\'' + user.id + '\')">Revoke Tokens</button>' +
        '<button class="btn btn-sm btn-danger" onclick="clearUserDevice(\'' + user.id + '\')">Clear Device</button>' +
        '<button class="btn btn-sm btn-danger" onclick="deleteUser(\'' + user.id + '\')">Delete User</button>' +
        '</div>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline" onclick="this.closest(\'.modal-overlay\').remove()">Close</button>' +
        '</div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}
async function disableUser(id) {
    if (!confirm('Disable this user?')) return;
    await apiPost(`/users/${id}/disable`, { reason: 'Disabled by admin' });
    toast('User disabled', 'success');
    if (state.view === 'teams') { loadTeams(); } else { loadAppUsers(); }
}

async function enableUser(id) {
    await apiPost(`/users/${id}/enable`);
    toast('User enabled', 'success');
    if (state.view === 'teams') { loadTeams(); } else { loadAppUsers(); }
}

// ── Transactions ──────────────────────────────────────
async function loadTransactions() {
    const main = document.getElementById('mainContent');
    const searchParam = state.search ? `&search=${encodeURIComponent(state.search)}` : '';
    main.innerHTML = `
        <div class="section-header"><h2>Transactions</h2></div>
        <div class="search-bar">
            <input type="text" id="searchInput" placeholder="Search by reference..." value="${escapeHtml(state.search)}" onkeydown="if(event.key==='Enter')doSearch()">
            <button class="btn btn-primary btn-sm" onclick="doSearch()">Search</button>
        </div>
        <div class="loading"><div class="spinner"></div></div>`;

    const res = await apiGet(`/transactions?page=${state.page}&pageSize=${state.pageSize}${searchParam}`);
    if (!res) { main.innerHTML = '<p>Failed to load transactions</p>'; return; }

    state.totalCount = res.totalCount || 0;
    var items = res.items || [];
    const rows = items.map(t => `
        <tr>
            <td>${escapeHtml(t.reference)}</td>
            <td>${escapeHtml(t.buyerEmail || '')}</td>
            <td>${escapeHtml(t.sellerEmail || '')}</td>
            <td>₦${Number(t.amount).toLocaleString()}</td>
            <td><span class="badge badge-${t.status === 'Released' ? 'green' : t.status === 'Pending' ? 'yellow' : t.status === 'Cancelled' ? 'red' : 'blue'}">${t.status}</span></td>
            <td>${t.createdAt ? new Date(t.createdAt).toLocaleDateString() : '-'}</td>
            <td>
                <button class="btn btn-sm btn-outline" onclick="showTransaction('${t.id}')">View</button>
                <button class="btn btn-xs btn-outline" onclick="manageSplits('${t.id}')" title="Manage royalty splits">💲</button>
            </td>
        </tr>`).join('');

    main.innerHTML = main.innerHTML.replace('<div class="loading"><div class="spinner"></div></div>', `
        <div class="table-container">
            <table>
                <thead><tr><th>Reference</th><th>Buyer</th><th>Seller</th><th>Amount</th><th>Status</th><th>Date</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`);
}

async function showTransaction(id) {
    const tx = await apiGet(`/transactions/${id}`);
    if (!tx) return;
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal">
            <h3>Transaction ${escapeHtml(tx.reference)}</h3>
            <div class="stats-grid" style="margin-bottom:16px">
                <div class="stat-card"><div class="stat-label">Amount</div>₦${Number(tx.amount).toLocaleString()}</div>
                <div class="stat-card"><div class="stat-label">Status</div>${tx.status}</div>
                <div class="stat-card"><div class="stat-label">Buyer</div>${escapeHtml(tx.buyerEmail || '')}</div>
                <div class="stat-card"><div class="stat-label">Seller</div>${escapeHtml(tx.sellerEmail || '')}</div>
            </div>
            <div class="modal-actions">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Close</button>
                <button class="btn btn-sm btn-primary" onclick="this.closest('.modal-overlay').remove();manageSplits('${id}')">Manage Splits</button>
                ${tx.status === 'Pending' ? `<button class="btn btn-danger" onclick="cancelTransaction('${id}')">Cancel</button>` : ''}
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

// ── Split Management (Multi-Party Release / Royalty Splits) ──────
async function manageSplits(transactionId) {
    const data = await apiRequest('GET', `/api/v1/split-admin/${transactionId}`);
    if (!data) return;

    const modal = document.createElement('div');
    modal.className = 'modal-overlay';

    const rows = data.items.map(s => `
        <tr>
            <td>${s.beneficiaryId.substring(0, 8)}...</td>
            <td>${s.percentage}%</td>
            <td>₦${Number(s.amount).toLocaleString(undefined, {minimumFractionDigits: 2, maximumFractionDigits: 2})}</td>
            <td>${escapeHtml(s.label || '-')}</td>
            <td><span class="badge badge-${s.status === 'Processed' ? 'green' : s.status === 'Failed' ? 'red' : 'blue'}">${s.status}</span></td>
            <td>
                ${s.status === 'Pending'
                    ? `<button class="btn btn-sm btn-danger" onclick="removeSplit('${s.id}', '${transactionId}')">Remove</button>`
                    : '<span class="badge badge-gray">Locked</span>'}
            </td>
        </tr>`).join('');

    const isReleased = ['Released', 'PayoutInitiated', 'PayoutSettled', 'Refunded', 'Cancelled'].includes(data.transactionStatus);

    modal.innerHTML = `
        <div class="modal" style="max-width:700px">
            <h3>Split Instructions — ${escapeHtml(data.reference)}</h3>
            <p class="section-subtitle">
                Total allocated: <strong>${data.totalPercentage}%</strong> |
                Remaining for primary seller: <strong>${data.remainingPercentage}%</strong>
                ${data.totalPercentage === 100 ? ' | <span style="color:var(--success)">✅ Fully allocated</span>' : ''}
            </p>
            <div class="table-container" style="margin-bottom:16px">
                <table>
                    <thead><tr><th>Beneficiary ID</th><th>Percentage</th><th>Amount</th><th>Label</th><th>Status</th><th>Actions</th></tr></thead>
                    <tbody>${rows.length > 0 ? rows : '<tr><td colspan="6" class="text-center text-muted">No split instructions — all funds go to primary seller</td></tr>'}</tbody>
                </table>
            </div>
            ${!isReleased ? `
                <div style="border-top:1px solid var(--border);padding-top:16px">
                    <h4 style="margin-bottom:8px">Add Split</h4>
                    <div style="display:flex;gap:8px;flex-wrap:wrap">
                        <input type="text" id="splitBeneficiaryId" placeholder="Beneficiary User ID" style="flex:2;min-width:180px">
                        <input type="number" id="splitPercentage" placeholder="Percentage (1-${100 - data.totalPercentage})" min="1" max="${100 - data.totalPercentage}" step="0.1" style="flex:1;min-width:100px">
                        <input type="text" id="splitLabel" placeholder="Label (optional)" style="flex:1;min-width:120px">
                        <button class="btn btn-primary" onclick="addSplit('${transactionId}')">Add</button>
                    </div>
                    <p id="splitError" style="color:var(--danger);font-size:12px;margin-top:4px;display:none"></p>
                </div>
            ` : '<p class="text-muted" style="font-size:13px">Transaction is closed — splits cannot be modified.</p>'}
            <div class="modal-actions" style="margin-top:16px">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Close</button>
            </div>
        </div>`;

    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

async function addSplit(transactionId) {
    const beneficiaryId = document.getElementById('splitBeneficiaryId').value.trim();
    const percentage = parseFloat(document.getElementById('splitPercentage').value);
    const label = document.getElementById('splitLabel').value.trim() || null;
    const errorEl = document.getElementById('splitError');

    if (!beneficiaryId) { errorEl.textContent = 'Beneficiary ID is required'; errorEl.style.display = 'block'; return; }
    if (!percentage || isNaN(percentage) || percentage <= 0 || percentage > 100) { errorEl.textContent = 'Percentage must be between 1 and 100'; errorEl.style.display = 'block'; return; }

    errorEl.style.display = 'none';
    const res = await apiRequest('POST', `/api/v1/split-admin/${transactionId}`, { beneficiaryId, percentage, label });
    if (res) {
        toast(`Split ${percentage}% added for beneficiary`, 'success');
        // Close and reopen the modal to refresh
        document.querySelector('.modal-overlay').remove();
        manageSplits(transactionId);
    }
}

async function removeSplit(splitId, transactionId) {
    if (!confirm('Remove this split instruction?')) return;
    const res = await apiRequest('DELETE', `/api/v1/split-admin/${splitId}`);
    if (res) {
        toast('Split instruction removed', 'success');
        document.querySelector('.modal-overlay').remove();
        manageSplits(transactionId);
    }
}

async function cancelTransaction(id) {
    const reason = prompt('Reason for cancellation:');
    if (!reason) return;
    await apiPost(`/transactions/${id}/cancel`, { reason });
    toast('Transaction cancelled', 'success');
    loadTransactions();
}

// ── KYC ─────────────────────────────────────────────
async function loadKyc() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const docs = await apiGet('/kyc/pending');
    if (!docs) { main.innerHTML = '<p>Failed to load KYC reviews</p>'; return; }

    if (docs.length === 0) {
        main.innerHTML = '<div class="section-header"><h2>KYC Reviews</h2></div><p class="text-muted">No pending KYC reviews</p>';
        return;
    }

    const rows = docs.map(d => `
        <tr>
            <td>${d.userId}</td>
            <td>${escapeHtml(d.documentType)}</td>
            <td><span class="badge badge-yellow">${d.status}</span></td>
            <td>${d.createdAt ? new Date(d.createdAt).toLocaleDateString() : '-'}</td>
            <td>
                <button class="btn btn-sm btn-primary" onclick="approveKyc('${d.id}')">Approve</button>
                <button class="btn btn-sm btn-danger" onclick="rejectKyc('${d.id}')">Reject</button>
            </td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>KYC Reviews</h2></div>
        <div class="table-container">
            <table>
                <thead><tr><th>User ID</th><th>Document Type</th><th>Status</th><th>Submitted</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

async function approveKyc(id) {
    if (!confirm('Approve this KYC document?')) return;
    await apiPost(`/kyc/${id}/approve`);
    toast('KYC approved', 'success');
    loadKyc();
}

async function rejectKyc(id) {
    const reason = prompt('Rejection reason:');
    if (!reason) return;
    await apiPost(`/kyc/${id}/reject`, { approved: false, rejectionReason: reason, notes: reason });
    toast('KYC rejected', 'success');
    loadKyc();
}

// ── Disputes ──────────────────────────────────────────
async function loadDisputes() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const disputes = await apiGet('/disputes/pending');
    if (!disputes) { main.innerHTML = '<p>Failed to load disputes</p>'; return; }

    if (disputes.length === 0) {
        main.innerHTML = '<div class="section-header"><h2>Disputes</h2></div><p class="text-muted">No pending disputes</p>';
        return;
    }

    const rows = disputes.map(d => `
        <tr>
            <td>${d.id}</td>
            <td><span class="badge badge-${d.status === 'Open' ? 'red' : 'yellow'}">${d.status}</span></td>
            <td>${escapeHtml(d.reason || '')}</td>
            <td>${d.createdAt ? new Date(d.createdAt).toLocaleDateString() : '-'}</td>
            <td>
                <button class="btn btn-sm btn-outline" onclick="showDispute('${d.id}')">View</button>
                <button class="btn btn-sm btn-primary" onclick="resolveDispute('${d.id}')">Resolve</button>
                <button class="btn btn-sm btn-danger" onclick="dismissDispute('${d.id}')">Dismiss</button>
            </td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Disputes</h2></div>
        <div class="table-container">
            <table>
                <thead><tr><th>ID</th><th>Status</th><th>Reason</th><th>Date</th><th>Actions</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

async function resolveDispute(id) {
    const resolution = prompt('Resolution notes:');
    if (!resolution) return;
    await apiPost(`/disputes/${id}/resolve`, { resolution, adminNotes: resolution });
    toast('Dispute resolved', 'success');
    loadDisputes();
}

async function dismissDispute(id) {
    const reason = prompt('Dismissal reason:');
    if (!reason) return;
    await apiPost(`/disputes/${id}/dismiss`, { reason, adminNotes: reason });
    toast('Dispute dismissed', 'success');
    loadDisputes();
}

async function showDispute(id) {
    const d = await apiGet(`/disputes/${id}`);
    if (!d) return;
    const modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML = `
        <div class="modal">
            <h3>Dispute Details</h3>
            <p><strong>Status:</strong> ${d.status}</p>
            <p><strong>Reason:</strong> ${escapeHtml(d.reason || 'N/A')}</p>
            <p><strong>Created:</strong> ${d.createdAt ? new Date(d.createdAt).toLocaleString() : '-'}</p>
            <div class="modal-actions">
                <button class="btn btn-outline" onclick="this.closest('.modal-overlay').remove()">Close</button>
            </div>
        </div>`;
    document.body.appendChild(modal);
    modal.addEventListener('click', e => { if (e.target === modal) modal.remove(); });
}

// ── Payments ──────────────────────────────────────────
async function loadPayments() {
    const main = document.getElementById('mainContent');
    main.innerHTML = `
        <div class="section-header"><h2>Payments</h2></div>
        <div class="loading"><div class="spinner"></div></div>`;

    const res = await apiGet(`/payments?page=${state.page}&pageSize=${state.pageSize}`);
    if (!res) { main.innerHTML = '<p>Failed to load payments</p>'; return; }

    state.totalCount = res.totalCount || 0;
    const items = res.items || [];
    const rows = items.map(p => `
        <tr>
            <td>${escapeHtml(p.reference || p.id)}</td>
            <td>₦${Number(p.amount).toLocaleString()}</td>
            <td>${escapeHtml(p.currency || 'NGN')}</td>
            <td><span class="badge badge-${p.status === 'Success' ? 'green' : p.status === 'Pending' ? 'yellow' : 'red'}">${p.status}</span></td>
            <td>${p.createdAt ? new Date(p.createdAt).toLocaleDateString() : '-'}</td>
        </tr>`).join('');

    main.innerHTML = main.innerHTML.replace('<div class="loading"><div class="spinner"></div></div>', `
        <div class="table-container">
            <table>
                <thead><tr><th>Reference</th><th>Amount</th><th>Currency</th><th>Status</th><th>Date</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`);
}

// ── Audit Logs ────────────────────────────────────────
async function loadAuditLogs() {
    const main = document.getElementById('mainContent');
    main.innerHTML = `
        <div class="section-header"><h2>Audit Logs</h2></div>
        <div class="loading"><div class="spinner"></div></div>`;

    const res = await apiGet(`/audit-logs?page=${state.page}&pageSize=${state.pageSize}`);
    if (!res) { main.innerHTML = '<p>Failed to load audit logs</p>'; return; }

    state.totalCount = res.totalCount || 0;
    const items = res.items || [];
    const rows = items.map(l => `
        <tr>
            <td>${escapeHtml(l.adminName || l.userName || l.adminId || l.userId || '-')}</td>
            <td>${escapeHtml(l.action)}</td>
            <td>${escapeHtml(l.entityType)}</td>
            <td>${escapeHtml(l.entityId || '-')}</td>
                        <td>${escapeHtml(l.actorType || l.source || (l.adminId ? 'Admin' : l.userId ? 'User' : '-'))}</td>
            <td>${l.createdAt ? new Date(l.createdAt).toLocaleString() : '-'}</td>
        </tr>`).join('');

    main.innerHTML = main.innerHTML.replace('<div class="loading"><div class="spinner"></div></div>', `
        <div class="table-container">
            <table>
                <thead><tr><th>Actioned by</th><th>Action</th><th>Entity</th><th>Entity ID</th><th>Source</th><th>Timestamp</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>
        ${renderPagination()}`);
}

// ── Configuration Governance (§13) ─────────────────────────────
let configData = [];
let configFilter = { category: '', search: '' };
const CONFIG_CATEGORIES = ['All', 'Money', 'Timing', 'BaaS', 'Identity', 'Fraud', 'Security', 'Notifications', 'FeatureFlags'];
const TIER_LABELS = { 1: 'Standard', 2: 'Sensitive', 3: 'Critical' };
const TIER_COLORS = { 1: 'var(--success)', 2: '#eab308', 3: 'var(--danger)' };

// Human-friendly display names — maps raw config keys to readable labels.
// Raw keys stay in the database; only the UI uses this mapping.
const CONFIG_DISPLAY_NAMES = {
    'BUYER_FEE_BPS': 'Buyer Fee',
    'SELLER_FEE_BPS': 'Seller Fee',
    'MIN_TRANSACTION_AMOUNT_KOBO': 'Minimum Transaction',
    'MAX_TRANSACTION_AMOUNT_KOBO': 'Maximum Transaction',
    'REFUND_POLICY_MATRIX': 'Refund Policy Rules',
    'PAYMENT_WINDOW_MINUTES': 'Payment Window',
    'INSPECTION_WINDOW_MIN_HOURS': 'Inspection Window (Min)',
    'INSPECTION_WINDOW_MAX_HOURS': 'Inspection Window (Max)',
    'INSPECTION_WINDOW_BY_CATEGORY': 'Inspection by Category',
    'AUTO_RELEASE_DAYS': 'Auto-Release Period',
    'DISPUTE_EVIDENCE_WINDOW_HOURS': 'Dispute Evidence Window',
    'DISPUTE_AUTO_ESCALATION_DAYS': 'Dispute Auto-Escalation',
    'APPEAL_WINDOW_HOURS': 'Appeal Window',
    'APPEAL_ELIGIBLE_MIN_KOBO': 'Appeal Minimum Amount',
    'PAYMENT_LINK_DEFAULT_EXPIRY_DAYS': 'Payment Link Expiry',
    'PENDING_PAYMENT_REMINDER_INTERVAL_HOURS': 'Payment Reminder Interval',
    'PROVIDER_PAYSTACK_ENABLED': 'Paystack Enabled',
    'PROVIDER_PAYSTACK_PRIORITY': 'Paystack Priority',
    'PROVIDER_ROUTING_MODE': 'Provider Routing Mode',
    'AUTO_FAILOVER_ERROR_RATE_THRESHOLD': 'Auto-Failover Error Threshold',
    'AUTO_FAILOVER_TIMEOUT_MS': 'Auto-Failover Timeout',
    'WEBHOOK_IDEMPOTENCY_TTL_HOURS': 'Webhook Idempotency Window',
    'OUTBOUND_RETRY_MAX_ATTEMPTS': 'Retry Max Attempts',
    'OUTBOUND_RETRY_BACKOFF_MS': 'Retry Backoff Delay',
    'IDENTITY_ACTIVE_VENDOR': 'Identity Vendor',
    'FACE_MATCH_CONFIDENCE_THRESHOLD': 'Face Match Threshold',
    'NAME_CROSS_MATCH_SIMILARITY_THRESHOLD': 'Name Match Threshold',
    'DOB_MISMATCH_HANDLING': 'DOB Mismatch Policy',
    'REGISTRATION_EXPIRY_DAYS': 'Registration Expiry',
    'FRAUD_AMOUNT_THRESHOLD_KOBO': 'Fraud Amount Threshold',
    'FRAUD_NEW_USER_POINTS': 'New User Risk Points',
    'FRAUD_VELOCITY_MAX_TXNS_PER_24H': 'Velocity Limit (24h)',
    'FRAUD_DEVIATION_MULTIPLIER': 'Deviation Multiplier',
    'FRAUD_LOW_RISK_MAX_SCORE': 'Low Risk Max Score',
    'FRAUD_MEDIUM_RISK_MAX_SCORE': 'Medium Risk Max Score',
    'FRAUD_HIGH_RISK_MAX_SCORE': 'High Risk Max Score',
    'FRAUD_TRUST_SCORE_WEIGHT': 'Trust Score Weight',
    'VPN_DETECTION_ENABLED': 'VPN Detection',
    'VPN_BLOCKING_MODE': 'VPN Blocking Mode',
    'JWT_EXPIRY_MINUTES': 'JWT Expiry',
    'REFRESH_TOKEN_LIFETIME_DAYS': 'Refresh Token Lifetime',
    'DEVICE_BINDING_REQUIRED': 'Device Binding',
    'MAKER_CHECKER_THRESHOLD_KOBO': 'Maker-Checker Threshold',
    'PASSWORD_MIN_LENGTH': 'Minimum Password Length',
    'PASSWORD_REQUIRE_SPECIAL_CHARS': 'Require Special Characters',
    'NOTIFICATION_SMS_ENABLED': 'SMS Notifications',
    'NOTIFICATION_EMAIL_ENABLED': 'Email Notifications',
    'NOTIFICATION_PUSH_ENABLED': 'Push Notifications',
    'DIGEST_FREQUENCY_HOURS': 'Digest Frequency',
    'mock.enabled': 'Mock Mode',
    'mock.default_buyer_email': 'Default Buyer Email',
    'mock.default_seller_email': 'Default Seller Email',
    'mock.default_amount': 'Default Amount',
    'mock.default_description': 'Default Description',
    'mock.default_rider_name': 'Default Rider Name',
    'mock.default_rider_phone': 'Default Rider Phone',
    'mock.step_delay_ms': 'Step Delay',
    'mock.auto_refresh': 'Auto Refresh',
};

// Friendly descriptions shown as subtitles under display names
const CONFIG_DESCRIPTIONS = {
    'BUYER_FEE_BPS': 'Percentage charged to buyers (basis points)',
    'SELLER_FEE_BPS': 'Percentage charged to sellers (basis points)',
    'MIN_TRANSACTION_AMOUNT_KOBO': 'Lowest allowed transaction in kobo',
    'MAX_TRANSACTION_AMOUNT_KOBO': 'Highest allowed transaction in kobo',
    'REFUND_POLICY_MATRIX': 'JSON rules for refund eligibility',
    'PAYMENT_WINDOW_MINUTES': 'Time limit for buyer to complete payment',
    'INSPECTION_WINDOW_MIN_HOURS': 'Minimum hours buyer has to inspect goods',
    'INSPECTION_WINDOW_MAX_HOURS': 'Maximum hours buyer has to inspect goods',
    'INSPECTION_WINDOW_BY_CATEGORY': 'Custom inspection windows per item category',
    'AUTO_RELEASE_DAYS': 'Days after which escrow auto-releases funds',
    'DISPUTE_EVIDENCE_WINDOW_HOURS': 'Time window to submit dispute evidence',
    'DISPUTE_AUTO_ESCALATION_DAYS': 'Days before unresolved disputes escalate',
    'APPEAL_WINDOW_HOURS': 'Time window to file an appeal after resolution',
    'APPEAL_ELIGIBLE_MIN_KOBO': 'Minimum transaction amount eligible for appeal',
    'PAYMENT_LINK_DEFAULT_EXPIRY_DAYS': 'Default expiry for payment links',
    'PENDING_PAYMENT_REMINDER_INTERVAL_HOURS': 'How often to remind about pending payments',
    'PROVIDER_PAYSTACK_ENABLED': 'Whether Paystack payment provider is active',
    'PROVIDER_PAYSTACK_PRIORITY': 'Priority ranking for Paystack routing',
    'PROVIDER_ROUTING_MODE': 'How payments are routed to providers',
    'AUTO_FAILOVER_ERROR_RATE_THRESHOLD': 'Error rate that triggers automatic failover',
    'AUTO_FAILOVER_TIMEOUT_MS': 'Provider timeout before failover kicks in',
    'WEBHOOK_IDEMPOTENCY_TTL_HOURS': 'How long webhook IDs are remembered',
    'OUTBOUND_RETRY_MAX_ATTEMPTS': 'Maximum retry attempts for failed outbound calls',
    'OUTBOUND_RETRY_BACKOFF_MS': 'Delay between retry attempts',
    'IDENTITY_ACTIVE_VENDOR': 'Active KYC/identity verification provider',
    'FACE_MATCH_CONFIDENCE_THRESHOLD': 'Minimum face match score to pass',
    'NAME_CROSS_MATCH_SIMILARITY_THRESHOLD': 'Minimum name similarity for cross-match',
    'DOB_MISMATCH_HANDLING': 'How to handle date of birth mismatches',
    'REGISTRATION_EXPIRY_DAYS': 'Days before unverified registrations expire',
    'FRAUD_AMOUNT_THRESHOLD_KOBO': 'Transaction amount triggering fraud review',
    'FRAUD_NEW_USER_POINTS': 'Risk points assigned to new users',
    'FRAUD_VELOCITY_MAX_TXNS_PER_24H': 'Max transactions per 24 hours before flagging',
    'FRAUD_DEVIATION_MULTIPLIER': 'Multiplier for detecting spending deviations',
    'FRAUD_LOW_RISK_MAX_SCORE': 'Score below which risk is considered low',
    'FRAUD_MEDIUM_RISK_MAX_SCORE': 'Score below which risk is considered medium',
    'FRAUD_HIGH_RISK_MAX_SCORE': 'Score below which risk is considered high',
    'FRAUD_TRUST_SCORE_WEIGHT': 'Weight of trust score in fraud calculation',
    'VPN_DETECTION_ENABLED': 'Detect VPN/proxy usage on transactions',
    'VPN_BLOCKING_MODE': 'How to handle detected VPN connections',
    'JWT_EXPIRY_MINUTES': 'Access token lifetime in minutes',
    'REFRESH_TOKEN_LIFETIME_DAYS': 'Refresh token lifetime in days',
    'DEVICE_BINDING_REQUIRED': 'Require device binding for user accounts',
    'MAKER_CHECKER_THRESHOLD_KOBO': 'Amount above which maker-checker approval is needed',
    'PASSWORD_MIN_LENGTH': 'Minimum required password length',
    'PASSWORD_REQUIRE_SPECIAL_CHARS': 'Require special characters in passwords',
    'NOTIFICATION_SMS_ENABLED': 'Enable SMS notifications',
    'NOTIFICATION_EMAIL_ENABLED': 'Enable email notifications',
    'NOTIFICATION_PUSH_ENABLED': 'Enable push notifications',
    'DIGEST_FREQUENCY_HOURS': 'How often to send notification digests',
};

function getConfigDisplayName(key) {
    return CONFIG_DISPLAY_NAMES[key] || key.replace(/[-_.]/g, ' ').replace(/\b\w/g, c => c.toUpperCase());
}

function getConfigDescription(key, fallback) {
    return CONFIG_DESCRIPTIONS[key] || fallback || '';
}

async function loadConfig() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const configs = await apiGet('/config/governance');
    if (configs === null) {
        main.innerHTML = `
            <div class="section-header"><h2>System Configuration</h2></div>
            <div class="card restricted-state">
                <div style="font-size:40px;margin-bottom:12px">&#x1f512;</div>
                <h3 style="margin-bottom:8px">Access Restricted</h3>
                <p class="text-muted" style="margin-bottom:16px;max-width:400px;margin-left:auto;margin-right:auto">
                    Your current role does not have the <strong>SystemConfig.View</strong> permission.
                    This section requires <strong>SuperAdmin</strong> role.
                </p>
                <div class="flex-row" style="justify-content:center">
                    <button class="btn btn-outline" onclick="handleLogout()">Sign in as different user</button>
                    <button class="btn btn-primary" onclick="switchView('dashboard')">Return to Dashboard</button>
                </div>
            </div>`;
        return;
    }

    configData = configs || [];
    renderConfigPage();
}

function renderConfigPage() {
    const main = document.getElementById('mainContent');
    const filtered = configData.filter(c => {
        if (configFilter.category && configFilter.category !== 'All' && c.category !== configFilter.category) return false;
        if (configFilter.search) {
            const q = configFilter.search.toLowerCase();
            const friendlyName = getConfigDisplayName(c.key).toLowerCase();
            if (!c.key.toLowerCase().includes(q) && !friendlyName.includes(q) && !(c.description || '').toLowerCase().includes(q)) return false;
        }
        return true;
    });

    const grouped = {};
    CONFIG_CATEGORIES.forEach(cat => { if (cat !== 'All') grouped[cat] = []; });
    filtered.forEach(c => {
        const cat = c.category || 'Money';
        if (!grouped[cat]) grouped[cat] = [];
        grouped[cat].push(c);
    });

    let html = `<div class="section-header"><h2>System Configuration</h2>
        <div style="display:flex;gap:8px;align-items:center;flex-wrap:wrap">
            <select id="configCatFilter" class="form-select" style="padding:6px 10px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px" onchange="filterConfigCategory(this.value)">
                ${CONFIG_CATEGORIES.map(c => `<option value="${c}" ${configFilter.category === c ? 'selected' : ''}>${c}</option>`).join('')}
            </select>
            <input id="configSearchInput" type="text" placeholder="Search keys..." value="${escapeHtml(configFilter.search)}" style="padding:6px 10px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px;width:180px" oninput="filterConfigSearch(this.value)">
        </div></div>`;

    const tierCounts = { 1: 0, 2: 0, 3: 0 };
    filtered.forEach(c => { tierCounts[c.tier] = (tierCounts[c.tier] || 0) + 1; });
    html += `<div style="display:flex;gap:12px;margin-bottom:16px;flex-wrap:wrap">
        <span style="font-size:12px;color:var(--text-muted)">${filtered.length} configs</span>
        <span style="font-size:12px;color:${TIER_COLORS[1]}">&#x25cf; ${tierCounts[1]} Standard</span>
        <span style="font-size:12px;color:${TIER_COLORS[2]}">&#x25cf; ${tierCounts[2]} Sensitive</span>
        <span style="font-size:12px;color:${TIER_COLORS[3]}">&#x25cf; ${tierCounts[3]} Critical</span>
    </div>`;

    Object.entries(grouped).forEach(([cat, items]) => {
        if (items.length === 0) return;
        html += `<div class="card" style="margin-bottom:16px">
            <div class="card-title" style="cursor:pointer;display:flex;align-items:center;justify-content:space-between" onclick="toggleConfigSection(this)">
                <span>${escapeHtml(cat)}</span>
                <span style="font-size:12px;color:var(--text-muted)">${items.length} items</span>
            </div>
            <div class="config-section-body">`;
        items.forEach(c => { html += renderConfigRow(c); });
        html += `</div></div>`;
    });

    if (filtered.length === 0) {
        html += `<div class="restricted-state text-muted">No configurations found</div>`;
    }

    main.innerHTML = html;
}

function renderConfigRow(c) {
    const tierColor = TIER_COLORS[c.tier] || TIER_COLORS[1];
    const tierLabel = TIER_LABELS[c.tier] || 'Standard';
    const isSecret = c.isSecret;
    const displayValue = isSecret && !c._revealed ? maskValue(c.value) : escapeHtml(c.value);
    const canEdit = state.user?.roles?.includes('SuperAdmin');
    const friendlyName = getConfigDisplayName(c.key);
    const friendlyDesc = getConfigDescription(c.key, c.description);

    return `<div class="config-row" id="config-row-${c.id}" style="display:flex;align-items:center;gap:12px;padding:10px 16px;border-bottom:1px solid var(--border);flex-wrap:wrap;min-height:44px">
        <div style="flex:1;min-width:200px;max-width:320px">
            <div style="font-size:13px;font-weight:500;color:var(--text)" title="${escapeHtml(c.key)}">${escapeHtml(friendlyName)}</div>
            ${friendlyDesc ? `<div style="font-size:11px;color:var(--text-muted);margin-top:2px">${escapeHtml(friendlyDesc)}</div>` : ''}
        </div>
        <div style="flex:1;min-width:120px;max-width:260px" id="config-val-${c.id}">
            <span style="font-size:13px">${displayValue}</span>
            ${isSecret ? `<button onclick="toggleSecretValue('${c.id}')" class="btn-icon-muted" title="Toggle visibility">&#x1f441;</button>` : ''}
        </div>
        <div style="display:flex;gap:6px;align-items:center;flex-wrap:wrap">
            <span style="font-size:10px;padding:2px 8px;border-radius:10px;background:${tierColor}22;color:${tierColor};border:1px solid ${tierColor}44;font-weight:500">${tierLabel}</span>
            <span style="font-size:10px;color:var(--text-muted)">v${c.version}</span>
            <span style="font-size:10px;padding:2px 6px;border-radius:4px;background:var(--bg);color:var(--text-muted);border:1px solid var(--border)">${c.valueType}</span>
        </div>
        <div style="display:flex;gap:6px;align-items:center">
            <button onclick="showConfigHistory('${escapeHtml(c.key)}')" class="btn btn-outline" style="font-size:11px;padding:3px 8px" title="Version History">&#x1f4dc;</button>
            ${canEdit ? `<button onclick="editConfig('${c.id}')" class="btn btn-outline" style="font-size:11px;padding:3px 8px">Edit</button>` : ''}
        </div>
    </div>`;
}

function maskValue(val) {
    if (!val) return '****';
    if (val.length <= 4) return '****';
    return '****' + val.slice(-4);
}

function toggleSecretValue(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;
    c._revealed = !c._revealed;
    const valEl = document.getElementById('config-val-' + id);
    if (valEl) {
        const display = c._revealed ? escapeHtml(c.value) : maskValue(c.value);
        valEl.innerHTML = `<span style="font-size:13px">${display}</span>
            <button onclick="toggleSecretValue('${id}')" class="btn-icon-muted" title="Toggle visibility">&#x1f441;</button>`;
    }
}

function toggleConfigSection(el) {
    const body = el.nextElementSibling;
    if (body) body.style.display = body.style.display === 'none' ? '' : 'none';
}

function filterConfigCategory(val) {
    configFilter.category = val;
    renderConfigPage();
}

function filterConfigSearch(val) {
    configFilter.search = val;
    renderConfigPage();
}

// ── Edit Config (inline for T1, modal for T2/3) ──────────────

function editConfig(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;

    if (c.tier === 1) {
        startInlineEdit(c);
    } else {
        openConfigEditModal(c);
    }
}

function startInlineEdit(c) {
    const valEl = document.getElementById('config-val-' + c.id);
    if (!valEl) return;
    valEl.innerHTML = `<input id="config-edit-input-${c.id}" type="text" value="${escapeHtml(c.value)}" style="width:100%;padding:4px 8px;border-radius:4px;border:1px solid var(--primary);background:var(--bg);color:var(--text);font-size:13px">
        <div style="display:flex;gap:4px;margin-top:4px">
            <button onclick="saveInlineConfig('${c.id}')" class="btn btn-primary" style="font-size:11px;padding:2px 8px">Save</button>
            <button onclick="renderConfigPage()" class="btn btn-outline" style="font-size:11px;padding:2px 8px">Cancel</button>
        </div>`;
    document.getElementById('config-edit-input-' + c.id)?.focus();
}

async function saveInlineConfig(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;
    const input = document.getElementById('config-edit-input-' + id);
    if (!input) return;
    const newValue = input.value.trim();
    if (newValue === c.value) { renderConfigPage(); return; }

    const res = await apiPut('/config/governance/' + encodeURIComponent(c.key), {
        value: newValue,
        reason: 'Updated via admin config UI',
        expectedVersion: c.version,
        tier: c.tier,
        isSecret: c.isSecret
    });

    if (res) {
        toast(c.key + ' updated successfully', 'success');
        await loadConfig();
    }
}

// ── Config Edit Modal (for Tier 2/3) ──────────────────────────

function openConfigEditModal(c) {
    const tierColor = TIER_COLORS[c.tier] || TIER_COLORS[1];
    const tierLabel = TIER_LABELS[c.tier] || 'Standard';
    const overlay = document.createElement('div');
    overlay.id = 'configModalOverlay';
    overlay.className = 'modal-overlay';

    overlay.innerHTML = `<div class="modal" style="width:90%;max-width:520px;max-height:80vh;overflow-y:auto">
        <div class="modal-header">
            <h3 style="margin:0">Edit Configuration</h3>
            <button onclick="closeConfigModal()" class="btn-icon-muted" style="font-size:20px">&times;</button>
        </div>
        <div style="margin-bottom:12px">
            <div class="form-label">Setting</div>
            <div style="font-size:14px;font-weight:500">${escapeHtml(getConfigDisplayName(c.key))}</div>
            <div class="text-dim" style="font-size:11px;margin-top:2px" title="${escapeHtml(c.key)}">${escapeHtml(getConfigDescription(c.key, c.description))}</div>
        </div>
        <div class="flex-row" style="gap:12px;margin-bottom:12px">
            <div style="flex:1">
                <div class="form-label">Tier</div>
                <span class="tier-badge" style="background:${tierColor}22;color:${tierColor};border:1px solid ${tierColor}44">${tierLabel}</span>
            </div>
            <div style="flex:1">
                <div class="form-label">Current Version</div>
                <span style="font-size:12px">v${c.version}</span>
            </div>
        </div>
        <div style="margin-bottom:12px">
            <div class="form-label">Current Value</div>
            <div style="font-size:13px;padding:8px;background:var(--bg);border-radius:6px;border:1px solid var(--border)">${c.isSecret ? maskValue(c.value) : escapeHtml(c.value)}</div>
        </div>
        <div style="margin-bottom:12px">
            <label class="form-label">New Value *</label>
            <input id="configModalValue" type="text" value="${escapeHtml(c.value)}" style="width:100%;padding:8px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px;box-sizing:border-box">
        </div>
        <div style="margin-bottom:16px">
            <label class="form-label">Reason for Change *</label>
            <textarea id="configModalReason" rows="2" placeholder="Explain why this change is needed..." style="width:100%;padding:8px;border-radius:6px;border:1px solid var(--border);background:var(--bg);color:var(--text);font-size:13px;box-sizing:border-box;resize:vertical"></textarea>
        </div>
        <div class="alert alert-warning">
            This is a <strong>${tierLabel}</strong> tier configuration. Changes require approval from a second SuperAdmin before taking effect.
        </div>
        <div class="modal-actions">
            <button onclick="closeConfigModal()" class="btn btn-outline">Cancel</button>
            <button onclick="submitConfigEdit('${c.id}')" class="btn btn-primary">Submit for Approval</button>
        </div>
    </div>`;

    document.body.appendChild(overlay);
    document.getElementById('configModalValue')?.focus();
}

function closeConfigModal() {
    document.getElementById('configModalOverlay')?.remove();
}

async function submitConfigEdit(id) {
    const c = configData.find(x => x.id === id);
    if (!c) return;
    const value = document.getElementById('configModalValue')?.value?.trim();
    const reason = document.getElementById('configModalReason')?.value?.trim();
    if (!value) { toast('Value is required', 'error'); return; }
    if (!reason) { toast('Reason is required for Tier 2/3 changes', 'error'); return; }

    const res = await apiPut('/config/governance/' + encodeURIComponent(c.key), {
        value: value,
        reason: reason,
        expectedVersion: c.version,
        tier: c.tier,
        isSecret: c.isSecret
    });

    if (res) {
        closeConfigModal();
        if (res.status === 'pending_approval') {
            toast('Change submitted for approval. Awaiting second SuperAdmin review.', 'info');
        } else {
            toast(c.key + ' updated successfully', 'success');
        }
        await loadConfig();
    }
}

// ── Config History Modal ──────────────────────────────────────

async function showConfigHistory(key) {
    const overlay = document.createElement('div');
    overlay.id = 'configModalOverlay';
    overlay.className = 'modal-overlay';
    overlay.innerHTML = `<div class="modal" style="width:90%;max-width:640px;max-height:80vh;overflow-y:auto">
        <div class="modal-header">
            <h3 style="margin:0">${escapeHtml(getConfigDisplayName(key))} <span class="text-muted" style="font-size:12px;font-weight:normal">History</span></h3>
            <button onclick="closeConfigModal()" class="btn-icon-muted" style="font-size:20px">&times;</button>
        </div>
        <div id="configHistoryBody"><div class="loading"><div class="spinner"></div></div></div>
    </div>`;
    document.body.appendChild(overlay);

    const history = await apiGet('/config/governance/' + encodeURIComponent(key) + '/history');
    const body = document.getElementById('configHistoryBody');
    if (!body) return;

    if (!history || history.length === 0) {
        body.innerHTML = '<div class="text-center text-muted" style="padding:16px">No history found</div>';
        return;
    }

    const rows = history.map(h => `<tr>
        <td style="font-size:12px">v${h.newVersion}</td>
        <td style="font-size:12px">${escapeHtml(h.oldValueMasked || '-')}</td>
        <td style="font-size:12px">${escapeHtml(h.newValueMasked || '-')}</td>
        <td style="font-size:12px">${escapeHtml(h.action)}</td>
        <td style="font-size:12px">${escapeHtml(h.approvalStatus)}</td>
        <td style="font-size:12px">${h.changedAt ? new Date(h.changedAt).toLocaleString() : '-'}</td>
        <td style="font-size:12px">${escapeHtml(h.reason || '-')}</td>
    </tr>`).join('');

    body.innerHTML = `<table style="width:100%;border-collapse:collapse">
        <thead><tr style="border-bottom:1px solid var(--border)">
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Ver</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Old</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">New</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Action</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Status</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Date</th>
            <th class="text-muted" style="text-align:left;padding:6px 8px;font-size:11px">Reason</th>
        </tr></thead>
        <tbody>${rows}</tbody>
    </table>`;
}

// ── KYB Threshold Sellers ───────────────────────────────
async function loadKybThreshold() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const sellers = await apiGet('/kyb/threshold-sellers');
    if (sellers === null) {
        main.innerHTML = '<div class="section-header"><h2>KYB Threshold Sellers</h2></div><p class="text-muted">Failed to load KYB threshold sellers</p>';
        return;
    }

    if (!sellers || sellers.length === 0) {
        main.innerHTML = `
            <div class="section-header"><h2>KYB Threshold Sellers</h2></div>
            <p class="text-muted">No sellers have hit the ₦20M monthly threshold without completing KYB.</p>`;
        return;
    }

    const rows = sellers.map(s => `
        <tr>
            <td>${s.id.substring(0, 8)}...</td>
            <td>${escapeHtml(s.firstName)} ${escapeHtml(s.lastName)}</td>
            <td>${escapeHtml(s.email)}</td>
            <td>₦${Number(s.monthlyVolume).toLocaleString()}</td>
            <td>${s.transactionCount}</td>
            <td>${s.lastTransactionDate ? new Date(s.lastTransactionDate).toLocaleDateString() : '-'}</td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>KYB Threshold Sellers</h2>
            <p class="text-muted">Sellers exceeding ₦20M monthly volume without KYB verification — ${sellers.length} found</p>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>ID</th><th>Name</th><th>Email</th><th>Monthly Volume</th><th>Txns</th><th>Last Txn</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}

// ── Pending Approvals ───────────────────────────────────
async function loadApprovals() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const res = await apiGet('/approvals');
    if (res === null) {
        main.innerHTML = `
            <div class="section-header"><h2>Pending Approvals</h2></div>
            <div class="card restricted-state">
                <div style="font-size:40px;margin-bottom:12px">🔒</div>
                <h3 style="margin-bottom:8px">Access Restricted</h3>
                <p class="text-muted" style="margin-bottom:16px;max-width:400px;margin-left:auto;margin-right:auto">
                    Your current role does not have the <strong>MakerChecker.Approve</strong> permission.
                    This section requires <strong>SuperAdmin</strong> role.
                </p>
                <div class="flex-row" style="justify-content:center">
                    <button class="btn btn-outline" onclick="handleLogout()">Sign in as different user</button>
                    <button class="btn btn-primary" onclick="switchView('dashboard')">Return to Dashboard</button>
                </div>
            </div>`;
        return;
    }

    const items = res.items || [];
    if (items.length === 0) {
        main.innerHTML = `
            <div class="section-header"><h2>Pending Approvals</h2></div>
            <p class="text-muted">No pending approval requests. Maker-Checker approvals are created when high-value transactions or config changes require a second admin to authorize.</p>`;
        return;
    }

    const rows = items.map(a => `
        <tr>
            <td>${a.id.substring(0, 8)}...</td>
            <td>${escapeHtml(a.requestType)}</td>
            <td>${a.transactionId ? a.transactionId.substring(0, 8) + '...' : '-'}</td>
            <td>₦${Number(a.amount).toLocaleString()}</td>
            <td>${a.requestedBy ? a.requestedBy.substring(0, 8) + '...' : '-'}</td>
            <td>${escapeHtml(a.reason || '-')}</td>
            <td>${a.createdAt ? new Date(a.createdAt).toLocaleDateString() : '-'}</td>
        </tr>`).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Pending Approvals</h2></div>
        <div class="table-container">
            <table>
                <thead><tr><th>ID</th><th>Type</th><th>Transaction</th><th>Amount</th><th>Requested By</th><th>Reason</th><th>Date</th></tr></thead>
                <tbody>${rows}</tbody>
            </table>
        </div>`;
}


// ── User Management Helpers ─────────────────────────────────
async function updateUserKycStatus(id) {
    const statuses = ['Unverified', 'Pending', 'Verified', 'Rejected'];
    var current = prompt('Enter new KYC status (' + statuses.join(', ') + '):', 'Verified');
    if (!current || statuses.indexOf(current) === -1) { toast('Invalid KYC status', 'error'); return; }
    var res = await apiPut('/users/' + id + '/kyc-status', { kycStatus: current });
    if (res) { toast('KYC status updated', 'success'); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); showUserDetail(id); }
}

async function updateUserTrustScore(id) {
    var score = prompt('Enter new trust score (0-100):', '50');
    if (!score) return;
    var num = parseInt(score, 10);
    if (isNaN(num) || num < 0 || num > 100) { toast('Trust score must be 0-100', 'error'); return; }
    var res = await apiPut('/users/' + id + '/trust-score', { trustScore: num });
    if (res) { toast('Trust score updated', 'success'); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); showUserDetail(id); }
}

async function manageUserRoles(id, currentRoles) {
    var newRole = prompt('Enter role to add (SuperAdmin, Admin, SupportAgent, FraudAnalyst, Viewer, Auditor, User):', '');
    if (!newRole) return;
    var res = await apiPost('/users/' + id + '/roles', { role: newRole });
    if (res) { toast('Role added', 'success'); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); showUserDetail(id); }
}

async function revokeUserTokens(id) {
    if (!confirm('Revoke ALL tokens for this user? They will be logged out everywhere.')) return;
    var res = await apiPost('/users/' + id + '/revoke-tokens');
    if (res) { toast('All tokens revoked', 'success'); }
}

async function clearUserDevice(id) {
    if (!confirm('Clear all registered devices for this user?')) return;
    var res = await apiPost('/users/' + id + '/clear-device');
    if (res) { toast('Device(s) cleared', 'success'); }
}

async function deleteUser(id) {
    var reason = prompt('Reason for deleting this user? This is a soft-delete that disables the account.');
    if (!reason) return;
    if (!confirm('Are you SURE you want to delete this user? This action can be reversed by re-enabling the account.')) return;
    var res = await apiDel('/users/' + id);
    if (res) { toast('User deleted (soft)', 'success'); var m = document.querySelector('.modal-overlay'); if (m) m.remove(); if (state.view === 'teams') { loadTeams(); } else { loadAppUsers(); } }
}

// ── Lockdown Mode ─────────────────────────────────────────

// ── Teams (Admin Team Management) ──────────────────────────
async function loadTeams() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const res = await apiGet('/users?role=team');
    if (!res) { main.innerHTML = '<p>Failed to load team members</p>'; return; }

    const adminMembers = res.items || [];

    if (adminMembers.length === 0) {
        // Still render the table header for empty state
    }
    const rows = adminMembers.map(m => {
        const adminRoleList = ['SuperAdmin','Admin','SupportAgent','Viewer','Auditor','ComplianceOfficer'];
        const adminRole = (m.roles || []).find(r => adminRoleList.includes(r)) || (m.roles || [])[0] || 'User';
        const roleBadgeClass = adminRole === 'SuperAdmin' ? 'purple' : adminRole === 'Admin' ? 'blue' : adminRole === 'SupportAgent' ? 'yellow' : 'gray';
        const lastLogin = m.lastLoginAt || m.lastLogin || m.updatedAt || null;
        return '<tr>' +
            '<td>' + escapeHtml(m.firstName) + ' ' + escapeHtml(m.lastName) + '</td>' +
            '<td>' + escapeHtml(m.email) + '</td>' +
            '<td><span class="badge badge-' + roleBadgeClass + '">' + adminRole + '</span></td>' +
            '<td><span class="badge badge-' + (m.isDisabled ? 'red' : 'green') + '">' + (m.isDisabled ? 'Disabled' : 'Active') + '</span></td>' +
            '<td>' + (lastLogin ? new Date(lastLogin).toLocaleString() : 'Never') + '</td>' +
            '<td><button class="btn btn-sm btn-outline" onclick="showTeamMemberDetail(\'' + m.id + '\')">Manage</button></td>' +
            '</tr>';
    }).join('');

    main.innerHTML = `
        <div class="section-header"><h2>Team Members</h2>
            <div>
                <p class="section-subtitle" style="margin-bottom:0">Manage admin team members and their roles. Admins have access to the PayGuard Admin Portal.</p>
            </div>
            <div>
                <button class="btn btn-primary btn-sm" onclick="showInviteTeamMember()">+ Invite Admin</button>
            </div>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>Name</th><th>Email</th><th>Role</th><th>Status</th><th>Last Login</th><th>Actions</th></tr></thead>
                <tbody>${rows.length > 0 ? rows : '<tr><td colspan="5" class="text-center text-muted">No admin team members found</td></tr>'}</tbody>
            </table>
        </div>
        `;
}

async function showTeamMemberDetail(id) {
    const user = await apiGet('/users/' + id);
    if (!user) return;
    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    var currentRoles = (user.roles || []).join(', ');
    modal.innerHTML =
        '<div class="modal" style="max-width:700px">' +
        '<div style="display:flex;justify-content:space-between;align-items:center;margin-bottom:16px">' +
        '<div>' +
        '<h3 style="margin-bottom:4px">' + escapeHtml(user.firstName) + ' ' + escapeHtml(user.lastName) + '</h3>' +
        '<span class="badge badge-' + (user.isDisabled ? 'red' : 'green') + '">' + (user.isDisabled ? 'Disabled' : 'Active') + '</span>' +
        '<span class="badge badge-blue" style="margin-left:4px">' + currentRoles + '</span>' +
        '</div>' +
        '</div>' +
        '<div class="stats-grid" style="margin-bottom:16px;grid-template-columns:repeat(auto-fill,minmax(150px,1fr))">' +
        '<div class="stat-card"><div class="stat-label">Email</div>' + escapeHtml(user.email) + '</div>' +
        '<div class="stat-card"><div class="stat-label">Phone</div>' + escapeHtml(user.phoneNumber || '-') + '</div>' +
        '<div class="stat-card"><div class="stat-label">KYC Status</div>' + (user.kycStatus || 'Unverified') + '</div>' +
        '<div class="stat-card"><div class="stat-label">Joined</div>' + (user.createdAt ? new Date(user.createdAt).toLocaleDateString() : '-') + '</div>' +
        '<div class="stat-card"><div class="stat-label">User ID</div><code style="font-size:11px">' + user.id + '</code></div>' +
        '</div>' +
        '<div style="border-top:1px solid var(--border);padding-top:16px;margin-bottom:16px">' +
        '<h4 style="margin-bottom:8px">Team Member Actions</h4>' +
        '<div style="display:flex;gap:6px;flex-wrap:wrap">' +
        (user.isDisabled
            ? '<button class="btn btn-sm btn-primary" onclick="enableUser(\'' + user.id + '\');this.closest(\'.modal-overlay\').remove()">Enable User</button>'
            : '<button class="btn btn-sm btn-danger" onclick="disableUser(\'' + user.id + '\');this.closest(\'.modal-overlay\').remove()">Disable User</button>') +
        '<button class="btn btn-sm btn-outline" onclick="manageUserRoles(\'' + user.id + '\', \'' + escapeHtml(currentRoles) + '\')">Manage Roles</button>' +
        '<button class="btn btn-sm btn-danger" onclick="revokeUserTokens(\'' + user.id + '\')">Revoke Tokens</button>' +
        '<button class="btn btn-sm btn-danger" onclick="clearUserDevice(\'' + user.id + '\')">Clear Device</button>' +
        '</div>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline" onclick="this.closest(\'.modal-overlay\').remove()">Close</button>' +
        '</div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}

async function inviteTeamMember() {
    var email = document.getElementById('inviteEmail').value.trim();
    var role = document.getElementById('inviteRole').value;
    var statusEl = document.getElementById('inviteStatus');
    if (!email) { toast('Email is required', 'error'); return; }
    statusEl.style.display = 'block';
    statusEl.innerHTML = '<div class="loading" style="padding:12px"><div class="spinner"></div></div>';
    var res = await apiPost('/users/invite', { email: email, role: role });
    if (res) {
        toast('Invitation sent to ' + email, 'success');
        document.querySelector('.modal-overlay').remove();
        loadTeams();
    } else {
        statusEl.innerHTML = '<div class="alert alert-danger">Failed to send invitation. Please try again.</div>';
    }
}

async function showInviteTeamMember() {
    var modal = document.createElement('div');
    modal.className = 'modal-overlay';
    modal.innerHTML =
        '<div class="modal" style="max-width:520px">' +
        '<h3>Invite Team Member</h3>' +
        '<p class="section-subtitle" style="margin-bottom:16px">Grant admin access to an existing user or send an invitation. If the user already exists, they will receive the selected role immediately.</p>' +
        '<div class="form-group">' +
        '<label>Email Address</label>' +
        '<input type="email" id="inviteEmail" placeholder="admin@example.com" style="width:100%;padding:9px 12px;background:var(--bg-input);border:1px solid var(--border);border-radius:var(--radius);color:var(--text);font-size:13px;font-family:inherit">' +
        '</div>' +
        '<div class="form-group">' +
        '<label>Admin Role</label>' +
        '<select id="inviteRole" style="width:100%;padding:9px 12px;background:var(--bg-input);border:1px solid var(--border);border-radius:var(--radius);color:var(--text);font-size:13px;font-family:inherit">' +
        '<option value="Admin">Admin</option>' +
        '<option value="SupportAgent">Support Agent</option>' +
        '<option value="Viewer">Viewer</option>' +
        '<option value="Auditor">Auditor</option>' +
        '<option value="ComplianceOfficer">Compliance Officer</option>' +
        '</select>' +
        '</div>' +
        '<div class="modal-actions">' +
        '<button class="btn btn-outline" onclick="this.closest(\'.modal-overlay\').remove()">Cancel</button>' +
        '<button class="btn btn-primary" onclick="inviteTeamMember()">Send Invitation</button>' +
        '</div>' +
        '<div id="inviteStatus" style="margin-top:12px;display:none"></div>' +
        '</div>';
    document.body.appendChild(modal);
    modal.addEventListener('click', function(e) { if (e.target === modal) modal.remove(); });
}



async function loadLockdown() {
    var main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';
    var status = await apiGet('/lockdown/status');
    if (!status) { main.innerHTML = '<p>Failed to load lockdown status</p>'; return; }
    var aspects = ['global', 'registration', 'transactions', 'withdrawals', 'releases', 'disputes'];
    var labels = {
        global: 'Global Lockdown',
        registration: 'User Registration',
        transactions: 'New Transactions',
        withdrawals: 'Withdrawals',
        releases: 'Fund Releases',
        disputes: 'New Disputes'
    };
    var icons = {
        global: '<path d="M12 22s8-4 8-10V5l-8-3-8 3v7c0 6 8 10 8 10z"/>',
        registration: '<path d="M16 21v-2a4 4 0 0 0-4-4H5a4 4 0 0 0-4 4v2"/><circle cx="8.5" cy="7" r="4"/><line x1="20" y1="8" x2="20" y2="14"/><line x1="23" y1="11" x2="17" y2="11"/>',
        transactions: '<path d="M12 2l3.09 6.26L22 9.27l-5 4.87 1.18 6.88L12 17.77l-6.18 3.25L7 14.14 2 9.27l6.91-1.01L12 2z"/>',
        withdrawals: '<path d="M21 12a9 9 0 1 1-9-9"/><polyline points="21 3 12 12 15 12 21 3"/>',
        releases: '<polyline points="23 18 13 18 16 13"/><polyline points="1 6 11 6 8 11"/>',
        disputes: '<circle cx="12" cy="12" r="10"/><line x1="12" y1="8" x2="12" y2="12"/><line x1="12" y1="16" x2="12.01" y2="16"/>'
    };
    var cards = aspects.map(function(a) {
        var aspect = status.aspects ? status.aspects[a] : null;
        var isActive = aspect ? aspect.enabled : false;
        var isGlobal = a === 'global';
        var disabled = isGlobal ? false : status.globalActive;
        var bgCls = isActive ? 'red' : 'green';
        var bgColor = isActive ? 'var(--danger)' : 'var(--success)';
        var statusText = isActive ? 'ACTIVE' : 'Inactive';
        var checkedAttr = isActive ? 'checked' : '';
        var disabledAttr = disabled ? 'disabled' : '';
        var note = '';
        if (isGlobal && status.globalActive) {
            note = '<p style="font-size:12px;color:var(--danger);margin-top:4px">Global lockdown active - all aspects frozen</p>';
        } else if (!isGlobal && disabled) {
            note = '<p style="font-size:12px;color:var(--text-muted);margin-top:4px">Global lockdown overrides individual toggles</p>';
        } else if (aspect && aspect.updatedAt) {
            note = '<p style="font-size:11px;color:var(--text-muted);margin-top:4px">Updated: ' + new Date(aspect.updatedAt).toLocaleString() + '</p>';
        }
        return '<div class="stat-card" style="border-left:4px solid ' + bgColor + '">' +
            '<div class="dash-card-header">' +
            '<div class="stat-icon ' + bgCls + '" style="width:32px;height:32px"><svg viewBox="0 0 24 24" style="width:16px;height:16px">' + icons[a] + '</svg></div>' +
            '<span class="stat-label">' + labels[a] + '</span></div>' +
            '<div style="margin:12px 0;display:flex;align-items:center;justify-content:space-between">' +
            '<span class="badge badge-' + bgCls + '" style="font-size:14px">' + (isActive ? 'ACTIVE' : 'Inactive') + '</span>' +
            '<label class="switch switch-lg"><input type="checkbox" ' + checkedAttr + ' ' + disabledAttr + ' onchange="toggleLockdown(\'' + a + '\', this.checked)"><span class="slider switch-lg"></span></label>' +
            '</div>' + note + '</div>';
    }).join('');
    main.innerHTML = '<div class="section-header">' +
        '<h2>System Lockdown</h2>' +
        '<p class="section-subtitle">Freeze specific platform capabilities during fraud/security incidents. ' +
        (status.globalActive ? '<span style="color:var(--danger)">GLOBAL LOCKDOWN ACTIVE</span>' :
         status.activeAspects > 0 ? '<span style="color:var(--warning)">' + status.activeAspects + ' aspect(s) locked</span>' :
         '<span style="color:var(--success)">All systems normal</span>') +
        '</p></div>' +
        '<p style="margin-bottom:16px;font-size:13px">' + (status.message || '') + '</p>' +
        '<div class="stats-grid">' + cards + '</div>' +
        '<div style="margin-top:16px;padding:16px;background:var(--bg-card);border-radius:12px">' +
        '<h4>Emergency Override</h4>' +
        '<p style="font-size:13px;color:var(--text-muted);margin-bottom:8px">SuperAdmins can bypass lockdown by sending requests with X-Lockdown-Override header.</p>' +
        '<div style="display:flex;gap:8px;align-items:center">' +
        '<input type="text" id="lockdownBypassToken" placeholder="Enter bypass token..." style="flex:1">' +
        '<button class="btn btn-sm btn-outline" onclick="setLockdownBypassToken()">Save Token</button>' +
        '<button class="btn btn-sm btn-danger" onclick="clearLockdownBypassToken()">Clear</button>' +
        '</div></div>';
}

async function toggleLockdown(aspect, enable) {
    var reason = prompt('Reason for ' + (enable ? 'enabling' : 'disabling') + ' lockdown on \'' + aspect + '\':');
    if (reason === null) { loadLockdown(); return; }
    var res = await apiPost('/lockdown/toggle', { aspect: aspect, enable: enable, reason: reason || 'Toggle via admin panel' });
    if (res) { toast(res.message || 'Lockdown ' + (enable ? 'activated' : 'deactivated'), enable ? 'error' : 'success'); loadLockdown(); }
}

// NOTE: the endpoint is /config/governance/{key} — a bare '/config' does not exist. The key is
// seeded (empty, Tier 3 secret) at startup, so these writes go through maker-checker: a save is
// QUEUED, not live, until a second SuperAdmin approves it. Never report 'saved' unconditionally.
async function setLockdownBypassToken() {
    var el = document.getElementById('lockdownBypassToken');
    var token = el ? el.value : null;
    if (!token || !token.trim()) { toast('Enter a bypass token', 'error'); return; }
    var res = await apiPut('/config/governance/lockdown.bypass_token', { value: token.trim(), reason: 'Emergency lockdown bypass token' });
    if (res) { toast(res.status === 'pending_approval' ? (res.message || 'Queued for a second SuperAdmin') : 'Bypass token saved', res.status === 'pending_approval' ? 'warning' : 'success'); }
}

async function clearLockdownBypassToken() {
    if (!confirm('Clear the lockdown bypass token?')) return;
    var res = await apiPut('/config/governance/lockdown.bypass_token', { value: '', reason: 'Emergency lockdown bypass token (cleared)' });
    if (res) { toast(res.status === 'pending_approval' ? (res.message || 'Queued for a second SuperAdmin') : 'Bypass token cleared', res.status === 'pending_approval' ? 'warning' : 'success'); }
}

// ── Mock Mode ────────────────────────────────────────────
async function loadMockMode() {
    var main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';
    var status = await apiGet('/mock/status');
    if (!status) { main.innerHTML = '<p>Failed to load mock mode status</p>'; return; }
    var isEnabled = status.mockEnabled;
    var configEntries = [
        { key: 'mock.enabled', label: 'Mock Mode Enabled', type: 'toggle' },
        { key: 'mock.default_buyer_email', label: 'Default Buyer Email', type: 'text' },
        { key: 'mock.default_seller_email', label: 'Default Seller Email', type: 'text' },
        { key: 'mock.default_amount', label: 'Default Amount (NGN)', type: 'number' },
        { key: 'mock.default_description', label: 'Default Description', type: 'text' },
        { key: 'mock.default_rider_name', label: 'Default Rider Name', type: 'text' },
        { key: 'mock.default_rider_phone', label: 'Default Rider Phone', type: 'text' },
        { key: 'mock.step_delay_ms', label: 'Step Delay (ms)', type: 'number' },
        { key: 'mock.auto_refresh', label: 'Auto Refresh Dashboard', type: 'toggle' },
    ];
    var isMockEnabled = status.config && (status.config['mock.enabled'] === 'true' || status.config['mock.enabled'] === true);
    var configCards = configEntries.map(function(c) {
        var val = status.config ? status.config[c.key] : undefined;
        var displayVal = val !== undefined && val !== null ? String(val) : '';
        var cfgId = 'cfg-' + c.key.replace(/[.]/g, '-');
        var toggleChecked = displayVal === 'true' ? 'checked' : '';

        if (c.key === 'mock.enabled') {
            // Master switch — always visible
            return '<div class="stat-card" style="padding:16px;grid-column:1/-1;background:var(--bg-card);border:2px solid ' + (isMockEnabled ? 'var(--accent)' : 'var(--border)') + '">' +
                '<div style="display:flex;justify-content:space-between;align-items:center">' +
                '<div>' +
                '<div class="stat-label" style="font-size:15px;font-weight:600">Mock Mode</div>' +
                '<div class="stat-sub">When enabled, the system uses mock providers for testing</div>' +
                '</div>' +
                '<label class="switch switch-lg" style="transform:scale(1.3);margin:0 8px"><input type="checkbox" class="mock-master-switch" ' + (isMockEnabled ? 'checked' : '') + ' onchange="updateMockConfig(\'mock.enabled\', this.checked ? \'true\' : \'false\');document.querySelectorAll(\'.mock-config-body\').forEach(function(e){e.style.display=this.checked?\'block\':\'none\'}.bind(this))"><span class="slider"></span></label>' +
                '</div></div>';
        }

        var bodyStyle = isMockEnabled ? '' : ' style="display:none"';
        return '<div class="mock-config-body"' + bodyStyle + '>' +
            '<div class="stat-card" style="padding:12px">' +
            '<div class="stat-label" style="margin-bottom:4px">' + c.label + '</div>' +
            (c.type === 'toggle'
                ? '<label class="switch" style="margin-top:4px"><input type="checkbox" ' + toggleChecked + ' onchange="updateMockConfig(\'' + c.key + '\', this.checked ? \'true\' : \'false\')"><span class="slider"></span></label>'
                : '<div style="display:flex;gap:6px;margin-top:4px"><input type="' + c.type + '" id="' + cfgId + '" value="' + escapeHtml(displayVal) + '" style="flex:1;font-size:13px">' +
                  '<button class="btn btn-xs btn-primary" onclick="updateMockConfig(\'' + c.key + '\', document.getElementById(\'' + cfgId + '\').value)">Save</button></div>') +
            '</div></div>';
    }).join('');
    var mockTxnCount = status.mockTransactionCount || 0;
    var mockRiders = status.riders || [];
    var testData = status.testData || {};
    main.innerHTML = '<div class="section-header"><h2>Mock Mode</h2>' +
        '<p class="section-subtitle">Simulate complete escrow flows without real payment, IVR, or identity checks. ' +
        '<span class="badge badge-' + (isEnabled ? 'green' : 'gray') + '" style="margin-left:8px">' + (isEnabled ? 'Enabled' : 'Disabled') + '</span></p></div>' +
        '<div class="section-header" style="margin-top:16px"><h3>Configuration</h3></div>' +
        '<div class="stats-grid" style="grid-template-columns:repeat(auto-fill,minmax(220px,1fr))">' + configCards + '</div>' +
        '<div class="section-header" style="margin-top:20px"><h3>Run E2E Mock Escrow</h3></div>' +
        '<div class="card" style="padding:20px;margin-bottom:20px;text-align:left">' +
        '<div style="display:flex;gap:16px;flex-wrap:wrap;margin-bottom:8px">' +
        '<div style="flex:1;min-width:150px"><label class="form-label-compact">Buyer Email</label><input type="email" id="mockBuyerEmail" placeholder="' + (status.config ? status.config['mock.default_buyer_email'] || 'alice@test.com' : 'alice@test.com') + '" style="width:100%;font-size:13px;padding:8px"></div>' +
        '<div style="flex:1;min-width:150px"><label class="form-label-compact">Seller Email</label><input type="email" id="mockSellerEmail" placeholder="' + (status.config ? status.config['mock.default_seller_email'] || 'bob@test.com' : 'bob@test.com') + '" style="width:100%;font-size:13px;padding:8px"></div>' +
        '<div style="flex:1;min-width:120px"><label class="form-label-compact">Amount (NGN)</label><input type="number" id="mockAmount" placeholder="' + (status.config ? status.config['mock.default_amount'] || '50000' : '50000') + '" style="width:100%;font-size:13px;padding:8px"><div style="flex:2;min-width:200px"><label class="form-label-compact">Description</label><input type="text" id="mockDescription" placeholder="Mock Item" style="width:100%;font-size:13px;padding:8px"></div><div style="display:flex;gap:16px;flex-wrap:wrap;margin-bottom:12px"><div style="flex:1;min-width:200px"><label class="form-label-compact">Rider</label><select id="mockRider" style="width:100%;font-size:13px;padding:8px"><option value="">-- Select a mock rider --</option>' + (mockRiders.length > 0 ? mockRiders.map(function(r) { return '<option value=\\"'+escapeHtml(r.name)+'|'+escapeHtml(r.phone)+'\\">'+escapeHtml(r.name)+' ('+escapeHtml(r.phone)+')</option>'; }).join('') : '<option value=\\"Emeka Nwosu|08051234569\\">Emeka Nwosu (08051234569)</option>') + '</select></div></div></div>' +
        '</div>' +
        '<div style="display:flex;gap:8px;flex-wrap:wrap">' +
        '<button class="btn btn-primary" onclick="runMockEscrow()">Run Full Escrow Flow</button>' +
        '<button class="btn btn-outline" onclick="runMockStep(\'fund\')">Fund Only</button>' +
        '<button class="btn btn-outline" onclick="runMockStep(\'dispatch\')">Dispatch Only</button>' +
        '<button class="btn btn-outline" onclick="runMockStep(\'deliver\')">Confirm Delivery</button>' +
        '<button class="btn btn-danger" onclick="resetMockData()">Reset All Mock Data</button>' +
        '</div>' +
        '<div id="mockProgress" style="margin-top:12px"></div>' +
        '</div>' +
        (mockTxnCount > 0
            ? '<div class="section-header" style="margin-top:8px"><h3>Statistics</h3></div><div class="stats-grid"><div class="stat-card"><div class="stat-label">Mock Transactions</div><div class="stat-value">' + mockTxnCount + '</div></div><div class="stat-card"><div class="stat-label">Mock Riders</div><div class="stat-value">' + mockRiders.length + '</div></div></div>'
            : '') +
        (Object.keys(testData).length > 0
            ? '<div class="section-header" style="margin-top:16px"><h3>Test Credentials</h3></div><div class="card" style="padding:16px"><pre style="font-size:12px;background:var(--bg);padding:12px;border-radius:8px;overflow-x:auto">' + escapeHtml(JSON.stringify(testData, null, 2)) + '</pre></div>'
            : '');
}

async function updateMockConfig(key, value) {
    var res = await apiPost('/mock/config', { key: key, value: value });
    if (res) { toast('Config updated', 'success'); }
}

async function runMockEscrow() {
    var buyerEl = document.getElementById('mockBuyerEmail');
    var sellerEl = document.getElementById('mockSellerEmail');
    var amtEl = document.getElementById('mockAmount');
    var buyer = buyerEl ? buyerEl.value || undefined : undefined;
    var seller = sellerEl ? sellerEl.value || undefined : undefined;
    var amount = amtEl ? amtEl.value || undefined : undefined;
    var progressEl = document.getElementById('mockProgress');
    if (progressEl) progressEl.innerHTML = '<div class="spinner" style="width:20px;height:20px;margin:8px auto"></div><p style="font-size:13px;text-align:center">Running full e2e mock escrow flow...</p>';
    var res = await apiPost('/mock/run-escrow', {
        buyerEmail: buyer || undefined,
        sellerEmail: seller || undefined,
        amount: amount ? parseFloat(amount) : undefined
    });
    if (progressEl) {
        if (res) {
            progressEl.innerHTML = '<p style="font-size:13px;color:var(--success);text-align:center">Mock escrow completed successfully!</p>' +
                (res.reference ? '<p style="font-size:12px;text-align:center;margin-top:4px">Reference: ' + res.reference + '</p>' : '');
            toast('Mock escrow completed', 'success');
        } else {
            progressEl.innerHTML = '<p style="font-size:13px;color:var(--danger);text-align:center">Mock escrow failed. Check server logs.</p>';
        }
    }
}

async function runMockStep(step) {
    var labels = { fund: 'Funding', dispatch: 'Dispatching', deliver: 'Confirming Delivery' };
    var endpoints = { fund: 'fund-escrow', dispatch: 'dispatch-rider', deliver: 'confirm-delivery' };
    var progressEl = document.getElementById('mockProgress');
    if (progressEl) progressEl.innerHTML = '<p style="font-size:13px;text-align:center">' + (labels[step] || step) + '...</p>';
    var res = await apiPost('/mock/' + (endpoints[step] || step));
    if (progressEl) {
        progressEl.innerHTML = '<p style="font-size:13px;color:var(--' + (res ? 'success' : 'danger') + ');text-align:center">' +
            (res ? 'Completed ' : 'Failed ') + (labels[step] || step) + '</p>';
    }
}

async function loadErrorTrendChart(days, btn) {
    if (btn) {
        document.querySelectorAll('.chart-tab[data-edays]').forEach(t => t.classList.remove('active'));
        btn.classList.add('active');
    }

    const trends = await apiGet('/error-events/trends?days=' + days);
    if (!trends || !trends.dailyTrends || trends.dailyTrends.length === 0) return;

    const labels = trends.dailyTrends.map(d => new Date(d.date).toLocaleDateString('en-GB', {day:'numeric', month:'short'}));
    const critical = trends.dailyTrends.map(d => d.criticalCount);
    const errors = trends.dailyTrends.map(d => d.errorCount);
    const warnings = trends.dailyTrends.map(d => d.warningCount);

    const canvas = document.getElementById('errorTrendChart');
    if (!canvas) return;

    if (errorTrendChartInstance) errorTrendChartInstance.destroy();

    const ctx = canvas.getContext('2d');
    errorTrendChartInstance = new Chart(ctx, {
        type: 'line',
        data: {
            labels,
            datasets: [
                {
                    label: 'Critical',
                    data: critical,
                    borderColor: '#FF3B30',
                    backgroundColor: 'rgba(255, 59, 48, 0.08)',
                    fill: true,
                    tension: 0.3,
                    pointRadius: 3,
                    pointHoverRadius: 5,
                    borderWidth: 2,
                },
                {
                    label: 'Error',
                    data: errors,
                    borderColor: '#F5A623',
                    backgroundColor: 'rgba(245, 166, 35, 0.08)',
                    fill: true,
                    tension: 0.3,
                    pointRadius: 3,
                    pointHoverRadius: 5,
                    borderWidth: 2,
                },
                {
                    label: 'Warning',
                    data: warnings,
                    borderColor: '#8899b4',
                    backgroundColor: 'rgba(136, 153, 180, 0.08)',
                    fill: true,
                    tension: 0.3,
                    pointRadius: 3,
                    pointHoverRadius: 5,
                    borderWidth: 2,
                }
            ]
        },
        options: {
            responsive: true,
            maintainAspectRatio: false,
            plugins: {
                legend: {
                    display: true,
                    position: 'top',
                    labels: { color: '#8899b4', font: { size: 10 }, boxWidth: 12, padding: 8 }
                }
            },
            scales: {
                x: {
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                },
                y: {
                    beginAtZero: true,
                    grid: { color: 'rgba(255,255,255,0.04)' },
                    ticks: { color: '#8899b4', font: { size: 10 } }
                }
            }
        }
    });
}

async function resetMockData() {
    if (!confirm('Delete ALL mock transactions and reset mock mode to defaults? This cannot be undone.')) return;
    var res = await apiPost('/mock/reset');
    if (res) { toast('All mock data reset', 'success'); loadMockMode(); }
}

// ── Break-Glass Access ────────────────────────────────
async function loadBreakGlass() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const [activeRes, historyRes] = await Promise.all([
        apiGet('/break-glass/active'),
        apiGet('/break-glass/history?page=' + state.page + '&pageSize=' + state.pageSize),
    ]);

    const activeItems = (activeRes && activeRes.items) || [];
    const historyItems = (historyRes && historyRes.items) || [];

    function renderSessionCard(s) {
        const expiresIn = new Date(s.expiresAt).getTime() - Date.now();
        const expiresStr = expiresIn > 0 ? Math.ceil(expiresIn / 60000) + ' min remaining' : 'Expired';
        const drillBadge = s.isDrill ? '<span class="badge badge-yellow" style="margin-left:4px">DRILL</span>' : '';
        const statusBadge = s.status === 'Active'
            ? '<span class="badge badge-green">Active</span>'
            : s.status === 'Expired'
            ? '<span class="badge badge-gray">Expired</span>'
            : '<span class="badge badge-red">Revoked</span>';
        return '<div class="stat-card" style="border-color:' + (s.isActive ? 'var(--danger)' : 'var(--border)') + ';border-width:' + (s.isActive ? '2px' : '1px') + '">' +
            '<div class="card-header" style="display:flex;justify-content:space-between;align-items:center">' +
            '<span class="badge badge-red" style="font-size:13px;padding:4px 12px">\u26A0\uFE0F ' + escapeHtml(s.aspect) + '</span>' +
            statusBadge + drillBadge +
            '</div>' +
            '<p style="margin:8px 0;font-size:13px">' + escapeHtml(s.reason) + '</p>' +
            '<div class="stat-sub" style="font-size:11px">' +
            'Started: ' + new Date(s.createdAt).toLocaleString() + '<br>' +
            'Expires: ' + new Date(s.expiresAt).toLocaleString() + ' (' + expiresStr + ')' +
            (s.status === 'Revoked' ? '<br>Revoked: ' + escapeHtml(s.revocationReason || '') : '') +
            '</div>' +
            (s.isActive
                ? '<button class="btn btn-sm btn-danger" style="margin-top:8px" onclick="revokeBreakGlass(\'' + s.id + '\')">Revoke Access</button>'
                : '') +
            '</div>';
    }

    const activeCards = activeItems.length > 0
        ? activeItems.map(renderSessionCard).join('')
        : '<p class="text-muted">No active break-glass sessions</p>';

    const historyRows = historyItems.length > 0
        ? historyItems.map(s =>
            '<tr>' +
            '<td><span class="badge badge-red" style="font-size:11px">' + escapeHtml(s.aspect) + '</span></td>' +
            '<td>' + escapeHtml(s.status) + '</td>' +
            '<td style="max-width:200px;overflow:hidden;text-overflow:ellipsis">' + escapeHtml(s.reason) + '</td>' +
            '<td>' + new Date(s.createdAt).toLocaleString() + '</td>' +
            '<td>' + (s.expiresAt ? new Date(s.expiresAt).toLocaleString() : '-') + '</td>' +
            (s.status === 'Revoked' ? '<td>' + escapeHtml(s.revocationReason || 'Manual revocation') + '</td>' : '<td>-</td>') +
            '</tr>'
        ).join('')
        : '<tr><td colspan="6" class="text-muted text-center">No break-glass history</td></tr>';

    const aspects = ['All', 'Registration', 'Transactions', 'Withdrawals', 'KycVendor', 'PaymentVendor', 'IvrVendor', 'LockdownOverride'];
    const aspectOptions = aspects.map(function(a) {
        return '<option value="' + a + '">' + a + '</option>';
    }).join('');

    main.innerHTML = `
        <div class="section-header">
            <h2>\u26A0\uFE0F Break-Glass Access</h2>
            <p class="section-subtitle">Emergency override mechanism. When activated, normal system controls (lockdown, adapter checks, maker-checker) are bypassed for the selected aspect. All activations are time-limited and audited.</p>
        </div>
        <div class="card" style="padding:20px;margin-bottom:20px;border-color:var(--danger);border-width:2px">
            <h3 style="margin-bottom:12px">Activate Break-Glass</h3>
            <div style="display:flex;gap:12px;flex-wrap:wrap;align-items:end">
                <div style="flex:1;min-width:150px">
                    <label class="form-label-compact">Aspect</label>
                    <select id="bg-aspect" class="form-select" style="width:100%">${aspectOptions}</select>
                </div>
                <div style="flex:1;min-width:120px">
                    <label class="form-label-compact">Duration (min)</label>
                    <input type="number" id="bg-duration" class="form-input" value="60" min="15" max="480" style="width:100%">
                </div>
                <div style="flex:2;min-width:250px">
                    <label class="form-label-compact">Reason</label>
                    <input type="text" id="bg-reason" class="form-input" placeholder="Detailed justification required" style="width:100%">
                </div>
                <div style="display:flex;gap:4px;align-items:center;padding-bottom:4px">
                    <input type="checkbox" id="bg-drill" style="margin:0">
                    <label for="bg-drill" style="font-size:12px;margin:0">Drill</label>
                </div>
                <button class="btn btn-danger" onclick="activateBreakGlass()">Activate</button>
            </div>
            <p id="bg-error" style="color:var(--danger);font-size:12px;margin-top:8px;display:none"></p>
        </div>
        <div class="section-header" style="margin-top:20px"><h3>Active Sessions</h3></div>
        <div class="stats-grid" id="bg-active-sessions">${activeCards}</div>
        <div class="section-header" style="margin-top:20px"><h3>History</h3></div>
        <div class="table-container">
            <table>
                <thead><tr><th>Aspect</th><th>Status</th><th>Reason</th><th>Activated</th><th>Expires</th><th>Revocation</th></tr></thead>
                <tbody>${historyRows}</tbody>
            </table>
        </div>`;
}

async function activateBreakGlass() {
    const aspect = document.getElementById('bg-aspect').value;
    const duration = parseInt(document.getElementById('bg-duration').value, 10);
    const reason = document.getElementById('bg-reason').value.trim();
    const isDrill = document.getElementById('bg-drill').checked;
    const errorEl = document.getElementById('bg-error');

    if (!reason || reason.length < 10) {
        errorEl.textContent = 'Please provide a detailed reason (at least 10 characters)';
        errorEl.style.display = 'block';
        return;
    }
    if (isNaN(duration) || duration < 15 || duration > 480) {
        errorEl.textContent = 'Duration must be between 15 and 480 minutes';
        errorEl.style.display = 'block';
        return;
    }
    errorEl.style.display = 'none';

    if (!isDrill && !confirm('Are you sure you want to activate break-glass for ' + aspect + '? This bypasses normal system controls. All SuperAdmins will be notified.')) return;

    var res = await apiPost('/break-glass/activate', {
        aspect: aspect,
        reason: reason,
        durationMinutes: duration,
        isDrill: isDrill
    });
    if (res) {
        toast('Break-glass activated for ' + aspect, 'warning');
        loadBreakGlass();
    }
}

async function revokeBreakGlass(id) {
    var reason = prompt('Reason for revoking break-glass access:');
    if (!reason) return;
    var res = await apiPost('/break-glass/' + id + '/revoke', { reason: reason });
    if (res) {
        toast('Break-glass session revoked', 'info');
        loadBreakGlass();
    }
}

// ── Error Events ────────────────────────────────────────
async function loadErrorEvents() {
    const main = document.getElementById('mainContent');
    main.innerHTML = '<div class="loading"><div class="spinner"></div></div>';

    const filterParam = '?page=' + state.page + '&pageSize=' + state.pageSize;
    const searchParam = state.search ? '&severity=' + encodeURIComponent(state.search) : '';

    const [eventsRes, trendsRes] = await Promise.all([
        apiGet('/error-events' + filterParam + searchParam),
        apiGet('/error-events/trends?days=30'),
    ]);

    const items = (eventsRes && eventsRes.items) || [];
    state.totalCount = (eventsRes && eventsRes.totalCount) || 0;
    const trends = trendsRes;

    function sevBadge(s) {
        if (s === 'Critical') return '<span class="badge badge-red">Critical</span>';
        if (s === 'Error') return '<span class="badge badge-red" style="opacity:0.7">Error</span>';
        if (s === 'Warning') return '<span class="badge badge-yellow">Warning</span>';
        return '<span class="badge badge-gray">' + escapeHtml(s) + '</span>';
    }

    var unresolvedCount = 0;
    const rows = items.map(function(e) {
        if (!e.isResolved) unresolvedCount++;
        return '<tr>' +
            '<td>' + sevBadge(e.severity) + '</td>' +
            '<td>' + escapeHtml(e.source) + '</td>' +
            '<td>' + escapeHtml(e.category) + '</td>' +
            '<td style="max-width:300px;overflow:hidden;text-overflow:ellipsis">' + escapeHtml(e.message) + '</td>' +
            '<td>' + (e.correlationId ? '<code style="font-size:10px">' + escapeHtml(e.correlationId.substring(0, 12)) + '...</code>' : '-') + '</td>' +
            '<td>' + new Date(e.createdAt).toLocaleString() + '</td>' +
            '<td>' +
            (e.isResolved
                ? '<span class="badge badge-green">Resolved</span>'
                : '<button class="btn btn-sm btn-outline" onclick="resolveErrorEvent(\'' + e.id + '\')">Acknowledge</button>') +
            '</td>' +
            '</tr>';
    }).join('');

    const trendCards = trends && trends.categoryBreakdown
        ? trends.categoryBreakdown.slice(0, 8).map(function(c) {
            return '<div class="stat-card" style="text-align:center;padding:12px">' +
                '<div class="stat-label">' + escapeHtml(c.category) + '</div>' +
                '<div class="stat-value ' + (c.criticalCount > 0 ? 'red' : '') + '" style="font-size:18px">' + c.count + '</div>' +
                (c.criticalCount > 0 ? '<div class="stat-sub" style="color:var(--danger-text)">' + c.criticalCount + ' critical</div>' : '') +
                '</div>';
        }).join('')
        : '';

    main.innerHTML = `
        <div class="section-header">
            <h2>Error Events</h2>
            <p class="section-subtitle">System-wide error monitoring and trend analysis for all sources (Admin API, User API, Mobile, Background Services).</p>
        </div>
        ${trends ? `
        <div class="stats-grid" style="margin-bottom:20px">
            <div class="stat-card">
                <div class="stat-label">Total (30d)</div>
                <div class="stat-value">${trends.totalErrors || 0}</div>
            </div>
            <div class="stat-card">
                <div class="stat-label">Unresolved</div>
                <div class="stat-value red">${trends.unresolvedCount || 0}</div>
            </div>
            <div class="stat-card">
                <div class="stat-label">Unacknowledged</div>
                <div class="stat-value yellow">${unresolvedCount}</div>
            </div>
        </div>
        ${trendCards ? '<div class="section-header"><h3>Category Breakdown</h3></div><div class="stats-grid" style="margin-bottom:20px">' + trendCards + '</div>' : ''}
        ${trends && trends.dailyTrends && trends.dailyTrends.length > 1 ? `
        <div class="chart-container" style="margin-top:16px">
            <div class="chart-header">
                <h3>Error Trends</h3>
                <div class="chart-tabs">
                    <button class="chart-tab active" data-edays="7" onclick="loadErrorTrendChart(7, this)">7d</button>
                    <button class="chart-tab" data-edays="30" onclick="loadErrorTrendChart(30, this)">30d</button>
                    <button class="chart-tab" data-edays="90" onclick="loadErrorTrendChart(90, this)">90d</button>
                </div>
            </div>
            <div class="chart-canvas-wrapper">
                <canvas id="errorTrendChart"></canvas>
            </div>
        </div>` : ''}
        ` : ''}
        <div class="search-bar" style="margin-bottom:16px">
            <select id="severityFilter" class="form-select" style="width:auto;margin-right:8px">
                <option value="">All Severities</option>
                <option value="Critical">Critical</option>
                <option value="Error">Error</option>
                <option value="Warning">Warning</option>
                <option value="Info">Info</option>
            </select>
            <button class="btn btn-sm btn-primary" onclick="applyErrorFilter()">Filter</button>
            <button class="btn btn-sm btn-outline" onclick="clearErrorFilter()">Clear</button>
        </div>
        <div class="table-container">
            <table>
                <thead><tr><th>Severity</th><th>Source</th><th>Category</th><th>Message</th><th>Correlation ID</th><th>Time</th><th>Status</th></tr></thead>
                <tbody>${rows.length > 0 ? rows : '<tr><td colspan="7" class="text-center text-muted">No error events found</td></tr>'}</tbody>
            </table>
        </div>
        ${renderPagination()}`;

    // Auto-load error trend chart on initial view
    if (typeof Chart !== 'undefined' && trends && trends.dailyTrends && trends.dailyTrends.length > 1) {
        setTimeout(() => {
            const firstTab = document.querySelector('.chart-tab[data-edays="7"]');
            if (firstTab) loadErrorTrendChart(7, firstTab);
        }, 200);
    }
}

function applyErrorFilter() {
    state.search = document.getElementById('severityFilter').value;
    state.page = 1;
    loadErrorEvents();
}

function clearErrorFilter() {
    state.search = '';
    state.page = 1;
    document.getElementById('severityFilter').value = '';
    loadErrorEvents();
}

async function resolveErrorEvent(id) {
    var res = await apiPost('/error-events/' + id + '/resolve');
    if (res) {
        toast('Error event acknowledged', 'success');
        loadErrorEvents();
    }
}```

# File: admin-adapters.js
```javascript
// ── Adapter Provider Management UI ──────────────────────────────
// Runtime-switchable external service providers dashboard.
// Loaded as a separate script after admin.js.
//
// NOTE: admin.js already has a built-in adapters view (loadAdapters())
// with sidebar nav item and full CRUD. This file provides a standalone
// alternative that can be used independently. The built-in admin.js
// version is the primary one; this file is kept for reference/modular use.
//
// API base: adapter routes are at /api/v1/adapter (no /admin/ prefix).
// We use apiRequest() directly (not apiGet/apiPut) to avoid the admin prefix.

(function() {
    'use strict';

    var ADAPTER_API = '/api/v1/adapter';

    // ── View Functions ───────────────────────────────────────────

    window.loadAdaptersView = function() {
        window.state.view = 'adapters';
        window.state.page = 1;
        window.renderSidebar();
        loadAdaptersContent();
    };

    // ── Load Adapters Content ────────────────────────────────────

    async function loadAdaptersContent() {
        var main = document.getElementById('mainContent');
        if (!main) return;

        main.innerHTML = '<div class="loading"><div class="spinner"></div><p>Loading adapter status...</p></div>';

        var status = await window.apiRequest('GET', ADAPTER_API + '/status');
        if (!status) {
            main.innerHTML = '<div class="empty-state"><h3>Failed to load adapter status</h3>' +
                '<p>Check that the backend is running.</p></div>';
            return;
        }

        var html = '<div class="section-header"><h2>Adapter Providers</h2>' +
            '<p class="section-subtitle">Runtime-switchable external service providers — changes take effect within 30 seconds.</p></div>';

        // Payment, Identity, IVR sections
        html += renderAdapterGroup('Payment Providers', status.payment, 'payment');
        html += renderAdapterGroup('Identity / KYC Vendors', status.identity, 'identity');
        html += renderAdapterGroup('IVR / Telephony', status.ivr, 'ivr');

        // Info card
        html += '<div class="card" style="margin-top:20px;padding:16px;background:var(--bg-card);border:1px solid var(--border);border-radius:12px">' +
            '<h4 style="margin-bottom:8px">About Runtime Provider Switching</h4>' +
            '<ul style="margin:0 0 0 16px;font-size:13px;color:var(--text-muted);line-height:1.8">' +
            '<li><strong>SingleActive</strong> — One provider handles all new operations. <em>(default)</em></li>' +
            '<li><strong>ManualFailover</strong> — Admin manually flips the active provider.</li>' +
            '<li><strong>AutomaticFailover</strong> — Health checks trigger automatic route-around on failure.</li>' +
            '<li><strong>UserChoice</strong> — User selects a provider at checkout (payment only).</li>' +
            '<li>A transaction\'s provider is <strong>immutable</strong> once set — failover affects only new transactions.</li>' +
            '<li>For SMS, Email, and Voice OTP providers, configure via the <strong>Configuration</strong> page.</li>' +
            '<li>Provider config is cached with a <strong>30-second TTL</strong>. Changes propagate automatically.</li>' +
            '</ul></div>' +
            '<button class="btn btn-primary btn-sm" style="margin-top:12px" onclick="refreshAdapters()">Refresh Adapter Status</button>';

        main.innerHTML = html;
    }

    function renderAdapterGroup(groupName, groupData, prefix) {
        if (!groupData) {
            return '<div class="card" style="margin-bottom:16px;padding:16px">' +
                '<h4>' + escapeHtml(groupName) + '</h4>' +
                '<p class="text-muted">No providers configured for this type.</p></div>';
        }

        var routingModes = ['SingleActive', 'ManualFailover', 'AutomaticFailover', 'UserChoice'];
        var currentMode = groupData.routingMode || 'SingleActive';
        var activeProvider = groupData.activeProvider || '';

        // Provider rows
        var providerCards = (groupData.providers || []).map(function(p) {
            var enabled = p.enabled !== false;
            var healthy = p.healthy !== false;
            var isActive = p.name === activeProvider;
            var borderColor = isActive ? 'var(--success)' : 'var(--border)';
            var boxShadow = isActive ? '0 0 0 1px var(--success)' : 'none';
            var opacity = enabled ? '1' : '0.5';
            var pName = escapeHtml(p.name);
            var pNameEnc = encodeURIComponent(p.name);

            return '<div class="adapter-card" style="display:flex;align-items:center;justify-content:space-between;padding:12px 16px;margin-bottom:8px;' +
                'border:1px solid ' + borderColor + ';border-radius:8px;background:var(--bg-card);' +
                'box-shadow:' + boxShadow + ';opacity:' + opacity + '">' +
                '<div style="display:flex;align-items:center;gap:8px;flex:1">' +
                '<span style="display:inline-block;width:8px;height:8px;border-radius:50%;background:' + (healthy ? 'var(--success)' : 'var(--danger)') + '"></span>' +
                '<div><strong>' + pName + '</strong>' +
                (isActive ? ' <span class="badge badge-green">Active</span>' : '') +
                (enabled ? '' : ' <span class="badge badge-gray">Disabled</span>') +
                '<div style="font-size:11px;color:var(--text-muted);margin-top:2px">' +
                'Priority: <span id="prio-' + prefix + '-' + pNameEnc + '">' + (p.priority || 99) + '</span> | ' +
                'Health: ' + (healthy ? 'Healthy' : 'Unhealthy') +
                ' | <a href="#" onclick="editPriority(\'' + prefix + '\', \'' + pNameEnc + '\');return false" style="font-size:11px;color:var(--primary)">Edit Priority</a>' +
                '</div></div></div>' +
                '<label style="position:relative;display:inline-block;width:44px;height:24px;cursor:pointer;flex-shrink:0">' +
                '<input type="checkbox" ' + (enabled ? 'checked' : '') +
                ' onchange="toggleAdapterProvider(\'' + prefix + '\', \'' + pNameEnc + '\', this.checked)"' +
                ' style="opacity:0;width:0;height:0">' +
                '<span style="position:absolute;cursor:pointer;top:0;left:0;right:0;bottom:0;background:' + (enabled ? 'var(--success)' : 'var(--border)') + ';border-radius:12px;transition:0.3s"></span>' +
                '<span style="position:absolute;height:18px;width:18px;left:3px;bottom:3px;background:white;border-radius:50%;transition:0.3s;' + (enabled ? 'transform:translateX(20px)' : '') + '"></span>' +
                '</label></div>';
        }).join('') || '<div style="padding:16px;text-align:center;color:var(--text-muted)">No providers registered</div>';

        // Routing mode options
        var routingOptions = routingModes.map(function(m) {
            var sel = (m === currentMode) ? 'selected' : '';
            return '<option value="' + m + '" ' + sel + '>' + m + '</option>';
        }).join('');

        // Active provider options
        var providerOptions = (groupData.providers || []).map(function(p) {
            var sel = (p.name === activeProvider) ? 'selected' : '';
            return '<option value="' + escapeHtml(p.name) + '" ' + sel + '>' + escapeHtml(p.name) + '</option>';
        }).join('');

        return '<div class="card" style="margin-bottom:16px;padding:20px">' +
            '<h4 style="margin-bottom:12px">' + escapeHtml(groupName) + '</h4>' +
            '<div style="display:flex;gap:12px;margin-bottom:12px;flex-wrap:wrap">' +
            '<div style="flex:1;min-width:140px">' +
            '<label class="form-label-compact">Routing Mode</label>' +
            '<div style="display:flex;gap:6px">' +
            '<select id="routing-mode-' + prefix + '" class="form-select" style="flex:1;font-size:12px">' + routingOptions + '</select>' +
            '<button class="btn btn-xs btn-primary" onclick="applyRoutingMode(\'' + prefix + '\')">Apply</button>' +
            '</div></div>' +
            '<div style="flex:1;min-width:140px">' +
            '<label class="form-label-compact">Active Provider</label>' +
            '<div style="display:flex;gap:6px">' +
            '<select id="active-provider-' + prefix + '" class="form-select" style="flex:1;font-size:12px">' + providerOptions + '</select>' +
            '<button class="btn btn-xs btn-primary" onclick="applyActiveProvider(\'' + prefix + '\')">Apply</button>' +
            '</div></div>' +
            '</div>' + providerCards + '</div>';
    }

    // ── Provider Actions ─────────────────────────────────────────

    window.toggleAdapterProvider = async function(prefix, name, enabled) {
        var endpoint = ADAPTER_API + '/' + prefix + '/' + name + '/toggle';
        var res = await window.apiRequest('PUT', endpoint, { enabled: enabled });
        if (res) {
            window.toast((enabled ? 'Enabled' : 'Disabled') + ' provider', 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to toggle provider', 'error');
        }
    };

    window.applyRoutingMode = async function(prefix) {
        var select = document.getElementById('routing-mode-' + prefix);
        if (!select) return;
        var mode = select.value;
        if (!mode) return;
        var endpoint = ADAPTER_API + '/' + prefix + '/routing-mode';
        var res = await window.apiRequest('PUT', endpoint, { mode: mode });
        if (res) {
            window.toast('Routing mode set to ' + mode, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set routing mode', 'error');
        }
    };

    window.applyActiveProvider = async function(prefix) {
        var select = document.getElementById('active-provider-' + prefix);
        if (!select) return;
        var name = select.value;
        if (!name) return;
        var endpoint = ADAPTER_API + '/' + prefix + '/active-provider';
        var res = await window.apiRequest('PUT', endpoint, { providerName: name });
        if (res) {
            window.toast('Active provider set to ' + name, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set active provider', 'error');
        }
    };

    window.editPriority = async function(prefix, name) {
        var currentEl = document.getElementById('prio-' + prefix + '-' + name);
        var current = currentEl ? currentEl.textContent : '99';
        var newPriority = prompt('Enter new priority for this provider (current: ' + current + ', lower = higher priority):', current);
        if (!newPriority || newPriority === current) return;
        var priority = parseInt(newPriority, 10);
        if (isNaN(priority) || priority < 0 || priority > 999) {
            window.toast('Priority must be a number between 0 and 999', 'error');
            return;
        }
        var endpoint = ADAPTER_API + '/' + prefix + '/' + name + '/priority';
        var res = await window.apiRequest('PUT', endpoint, { priority: priority });
        if (res) {
            window.toast('Priority set to ' + priority, 'success');
            loadAdaptersContent();
        } else {
            window.toast('Failed to set priority', 'error');
        }
    };

    window.refreshAdapters = function() {
        loadAdaptersContent();
    };

})();
```

---

## Where the live React admin app has moved on from this appendix

The code above is the original vanilla SPA, kept as the record of the original design. The
**Teams / App Users** surfaces in the live React app (`src/PayGuard.AdminWeb`) differ in two ways
that matter:

1. **The role list is no longer hardcoded.** The portal reads `GET /api/v1/admin/meta/roles`, which
   returns `RolePermissions.AssignableRoles` straight from the permission model, and falls back to
   a local copy only if that request fails. The old hardcoded list offered `ComplianceOfficer` — a
   role nothing seeds and nothing grants — and omitted `FraudAnalyst`.
2. **The Approvals view is tier-aware.** Tier 2/3 config rows show their tier and Tier 3 requires an
   explicit confirmation before it is applied, and the toast reports the `appliedMessage` from the
   response (what was actually written) rather than an unconditional "approved".

The `ConfigApprover` role is grantable from Teams: it can open the approvals queue and action
Sensitive (Tier 2) config changes, and nothing else.

---

**End of PayGuard Admin SPA — Full UI Implementation**
