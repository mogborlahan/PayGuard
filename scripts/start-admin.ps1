<#
.SYNOPSIS
    Starts the PayGuard Admin API after killing any stale processes on port 5002.
    Designed to be used directly or referenced from start-all.bat.
#>

$ErrorActionPreference = "Continue"
$ProjectRoot = Split-Path -Parent $PSScriptRoot

# ── Kill stale processes ─────────────────────────────────────
& "$PSScriptRoot\kill-ports.ps1" -Ports @(5002) -AllDotnet

# ── Start the Admin API ──────────────────────────────────────
Write-Host ""
Write-Host "[INFO]  Starting PayGuard.AdminApi on http://localhost:5002 ..."
Write-Host "[INFO]  Project root: $ProjectRoot"
Write-Host ""

# Start dotnet in a new window so the script returns
Start-Process -FilePath "dotnet" -ArgumentList @(
    "run", "--project", "$ProjectRoot\src\PayGuard.AdminApi"
) -NoNewWindow -WorkingDirectory $ProjectRoot
