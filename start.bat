@echo off
REM ============================================================
REM  PayGuard — Quick Start
REM  Kills stale dotnet processes by port, then starts both APIs.
REM  Run this from the project root to avoid port conflicts.
REM
REM  Usage:
REM    start            (starts both APIs in their own windows)
REM    start web        (starts only the User API)
REM    start admin      (starts only the Admin API)
REM ============================================================
setlocal enabledelayedexpansion

cd /d "%~dp0"

set "MODE=%1"
if "%MODE%"=="" set "MODE=both"

echo.
echo ============================================================
echo  PayGuard — Starting %MODE%
echo ============================================================
echo.

REM ── Step 1: Kill stale dotnet processes by port ──────────────
echo [1/3] Killing stale processes on ports 5001, 5002...
powershell -ExecutionPolicy Bypass -File "%~dp0scripts\kill-ports.ps1" -Ports @(5001, 5002) -AllDotnet
echo.

REM ── Step 2: Brief pause to let ports clear ───────────────────
timeout /t 3 /nobreak > nul

REM ── Step 3: Start API(s) ─────────────────────────────────────
if /i "%MODE%"=="both" (
    echo [2/3] Starting PayGuard.Web on http://localhost:5001 ...
    start "PayGuard.Web" cmd /k dotnet run --project src\PayGuard.Web

    echo [3/3] Starting PayGuard.AdminApi on http://localhost:5002 ...
    start "PayGuard.AdminApi" cmd /k dotnet run --project src\PayGuard.AdminApi

    echo.
    echo ============================================================
    echo  Both APIs starting in separate windows...
    echo    User API :  http://localhost:5001
    echo    Admin API:  http://localhost:5002  (/admin)
    echo ============================================================
    echo.
    echo  Wait ~30 seconds for full startup.

) else if /i "%MODE%"=="web" (
    echo [2/2] Starting PayGuard.Web on http://localhost:5001 ...
    start "PayGuard.Web" cmd /k dotnet run --project src\PayGuard.Web
    echo.
    echo  User API starting on http://localhost:5001

) else if /i "%MODE%"=="admin" (
    echo [2/2] Starting PayGuard.AdminApi on http://localhost:5002 ...
    start "PayGuard.AdminApi" cmd /k dotnet run --project src\PayGuard.AdminApi
    echo.
    echo  Admin API starting on http://localhost:5002  (/admin)

) else (
    echo [ERROR] Unknown mode: %MODE%
    echo  Usage: start [web^|admin^|both]
    exit /b 1
)

echo.
pause
