@echo off
REM ============================================================
REM  PayGuard — Start All APIs Locally
REM  Launches Web + Admin APIs using PowerShell launcher scripts
REM  that auto-kill stale processes before starting.
REM ============================================================
setlocal enabledelayedexpansion

set "SCRIPT_DIR=%~dp0"
set "PROJECT_ROOT=%SCRIPT_DIR%.."
cd /d "%PROJECT_ROOT%"

echo.
echo ============================================================
echo  PayGuard — Starting All APIs
echo  Project root: %PROJECT_ROOT%
echo ============================================================
echo.

REM ── Step 1: Kill stale processes on all ports ─────────────
echo [INFO] Killing stale processes on ports 5001 and 5002...
powershell -ExecutionPolicy Bypass -File "%SCRIPT_DIR%kill-ports.ps1" -Ports @(5001, 5002) -AllDotnet
echo.

REM ── Step 2: Start User API ──────────────────────────────────
echo [INFO] Starting User API on port 5105 / 5001...
start "PayGuard.Web" powershell -ExecutionPolicy Bypass -NoExit -Command "& '%SCRIPT_DIR%start-web.ps1'"
timeout /t 3 /nobreak > nul

REM ── Step 3: Start Admin API ─────────────────────────────────
echo [INFO] Starting Admin API on port 5002...
start "PayGuard.AdminApi" powershell -ExecutionPolicy Bypass -NoExit -Command "& '%SCRIPT_DIR%start-admin.ps1'"
timeout /t 3 /nobreak > nul

REM ── Step 4: Summary ─────────────────────────────────────────
echo.
echo ============================================================
echo  APIs starting in separate windows...
echo ============================================================
echo.
echo   User API :  http://localhost:5105  (Swagger: /swagger)
echo   Admin API:  http://localhost:5002  (Admin Portal: /admin)
echo.
echo   Wait ~30 seconds for full startup.
echo   To stop: close the terminal windows or press Ctrl+C.
echo.
echo ============================================================
pause
