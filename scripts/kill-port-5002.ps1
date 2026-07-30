$connections = Get-NetTCPConnection -LocalPort 5002 -ErrorAction SilentlyContinue
if (-not $connections) {
    Write-Host "Port 5002 is already free"
    exit 0
}

$connections | ForEach-Object {
    $procId = $_.OwningProcess
    try {
        Stop-Process -Id $procId -Force -ErrorAction Stop
        Write-Host "Killed process PID $procId"
    } catch {
        Write-Host "Could not kill PID $procId (may already be dead)"
    }
}

Start-Sleep -Seconds 1

$remaining = Get-NetTCPConnection -LocalPort 5002 -ErrorAction SilentlyContinue
if (-not $remaining) {
    Write-Host "Port 5002 is now free"
} else {
    Write-Host "WARNING: Port 5002 still in use"
}
