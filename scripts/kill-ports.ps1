<#
.SYNOPSIS
    Kills any processes listening on the specified TCP ports.
    Designed to be called from launchSettings.json "nativeDebugging" or 
    as a pre-start step in any development workflow.

.DESCRIPTION
    Uses Get-NetTCPConnection to find processes holding given ports,
    then force-kills them (process + children). Safe to call even if
    a port is already free — silently continues.

.PARAMETER Ports
    One or more port numbers to free up.

.PARAMETER AllDotnet
    If set, also kills all stale dotnet.exe and VBCSCompiler.exe processes.

.EXAMPLE
    .\scripts\kill-ports.ps1 -Ports 5001,5002 -AllDotnet
    Kills processes on 5001 + 5002 and all dotnet/VBCSCompiler processes.

.EXAMPLE
    .\scripts\kill-ports.ps1 -Ports 5002
    Kills whatever is holding port 5002 only.
#>

param(
    [int[]]$Ports = @(5001, 5002),
    [switch]$AllDotnet
)

$ErrorActionPreference = "SilentlyContinue"
$killedAny = $false

# ── Kill stale dotnet processes ──────────────────────────────
if ($AllDotnet) {
    $dotnetProcs = Get-Process dotnet -ErrorAction SilentlyContinue
    if ($dotnetProcs) {
        $dotnetProcs | ForEach-Object {
            Write-Host "[KILL]  Stale dotnet process (PID: $($_.Id))"
            $killedAny = $true
        }
        $dotnetProcs | Stop-Process -Force

        # Kill the compiler as well (often holds file locks)
        Get-Process VBCSCompiler -ErrorAction SilentlyContinue | Stop-Process -Force
    }
}

# ── Kill processes on specific ports ─────────────────────────
foreach ($port in $Ports) {
    $connections = Get-NetTCPConnection -LocalPort $port -ErrorAction SilentlyContinue
    if (-not $connections) {
        Write-Host "[OK]    Port $port is free"
        continue
    }

    $seenPids = @{}
    foreach ($conn in $connections) {
        $pid = $conn.OwningProcess
        if ($seenPids.ContainsKey($pid)) { continue }
        $seenPids[$pid] = $true

        try {
            $proc = Get-Process -Id $pid -ErrorAction Stop
            Write-Host "[KILL]  Port $port — killing $($proc.ProcessName) (PID: $pid)"
            taskkill /F /PID $pid /T 2>$null | Out-Null
            $killedAny = $true
        } catch {
            Write-Host "[WARN]  Port $port — PID $pid no longer exists"
        }
    }

    # Brief pause to let TCP TIME_WAIT clear
    Start-Sleep -Milliseconds 500

    # Verify
    $remaining = Get-NetTCPConnection -LocalPort $port -ErrorAction SilentlyContinue
    if (-not $remaining) {
        Write-Host "[OK]    Port $port is free now"
    } else {
        Write-Host "[WARN]  Port $port may still be in TIME_WAIT (will clear in ~2min)"
    }
}

if (-not $killedAny) {
    Write-Host "[INFO]  No stale processes found — all clear"
}

exit 0
