<#
.SYNOPSIS
    Starts the PayGuard Web API after killing any stale processes on port 5001.
    Designed to be used directly or referenced from start-all.bat.
#>

$ErrorActionPreference = "Continue"
$ProjectRoot = Split-Path -Parent $PSScriptRoot

# ── Kill stale processes ─────────────────────────────────────
& "$PSScriptRoot\kill-ports.ps1" -Ports @(5001) -AllDotnet

# ── Start the Web API ────────────────────────────────────────
Write-Host ""
Write-Host "[INFO]  Starting PayGuard.Web on http://localhost:5001 ..."
Write-Host "[INFO]  Project root: $ProjectRoot"
Write-Host ""

# Start dotnet in a new window so the script returns
Start-Process -FilePath "dotnet" -ArgumentList @(
    "run", "--project", "$ProjectRoot\src\PayGuard.Web"
) -NoNewWindow -WorkingDirectory $ProjectRoot
