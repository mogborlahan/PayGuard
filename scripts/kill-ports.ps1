param(
    [int[]]$Ports = @(5001, 5002),
    [switch]$AllDotnet
)

$ErrorActionPreference = "Stop"

Write-Host "[KILL] Scanning for processes holding ports: $($Ports -join ', ')" -ForegroundColor Cyan

$killedPids = @{}

foreach ($port in $Ports) {
    try {
        $connections = netstat -ano | Select-String ":$port\s"
        foreach ($conn in $connections) {
            $parts = $conn -split '\s+'
            $pid = $parts[-1]  # Last column is always PID
            if ($pid -and $pid -match '^\d+$' -and -not $killedPids.ContainsKey($pid)) {
                $processName = (Get-Process -Id $pid -ErrorAction SilentlyContinue).ProcessName
                Write-Host "  Killing PID $pid ($processName) on port $port" -ForegroundColor Yellow
                taskkill /F /PID $pid /T 2>&1 | Out-Null
                $killedPids[$pid] = $true
            }
        }
    } catch {
        Write-Host "  Error scanning port $port : $_" -ForegroundColor Red
    }
}

if ($AllDotnet) {
    $dotnetProcs = Get-Process -Name "dotnet" -ErrorAction SilentlyContinue
    foreach ($proc in $dotnetProcs) {
        if (-not $killedPids.ContainsKey($proc.Id)) {
            Write-Host "  Killing dotnet PID $($proc.Id)" -ForegroundColor Yellow
            taskkill /F /PID $proc.Id /T 2>&1 | Out-Null
            $killedPids[$proc.Id] = $true
        }
    }
}

if ($killedPids.Count -eq 0) {
    Write-Host "[KILL] No stale processes found — all clear" -ForegroundColor Green
} else {
    Write-Host "[KILL] Killed $($killedPids.Count) process(es)" -ForegroundColor Green
}
