# Kill all PayGuard processes
Get-Process "PayGuard.AdminApi" -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Killing $($_.ProcessName) PID $($_.Id)"
    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
}

Get-Process "PayGuard.Web" -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Killing $($_.ProcessName) PID $($_.Id)"
    Stop-Process -Id $_.Id -Force -ErrorAction SilentlyContinue
}

# Also kill any dotnet processes that might hold the port
Get-Process "dotnet" -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowTitle -eq "" } | ForEach-Object {
    $procId = $_.Id
    $conn = Get-NetTCPConnection -LocalPort 5002 -ErrorAction SilentlyContinue | Where-Object { $_.OwningProcess -eq $procId }
    if ($conn) {
        Write-Host "Killing dotnet PID $procId (holding port 5002)"
        Stop-Process -Id $procId -Force -ErrorAction SilentlyContinue
    }
}

Start-Sleep -Seconds 2

# Verify port is free
$remaining = Get-NetTCPConnection -LocalPort 5002 -ErrorAction SilentlyContinue
if ($remaining) {
    Write-Host "WARNING: Port 5002 still in use. Forcing kill..."
    $remaining | ForEach-Object {
        Write-Host "Force killing PID $($_.OwningProcess)"
        Stop-Process -Id $_.OwningProcess -Force -ErrorAction SilentlyContinue
    }
    Start-Sleep -Seconds 3
} else {
    Write-Host "Port 5002 is free"
}

# Rebuild
Write-Host "Rebuilding..."
dotnet build "C:\source\repos\PayGuard\src\PayGuard.AdminApi\PayGuard.AdminApi.csproj" --no-restore 2>&1 | Out-Null

# Start admin API in background
Write-Host "Starting Admin API on port 5002..."
$startInfo = New-Object System.Diagnostics.ProcessStartInfo
$startInfo.FileName = "dotnet"
$startInfo.Arguments = "run --project `"C:\source\repos\PayGuard\src\PayGuard.AdminApi`" --no-build"
$startInfo.WorkingDirectory = "C:\source\repos\PayGuard"
$startInfo.UseShellExecute = $false
$startInfo.RedirectStandardOutput = $true
$startInfo.RedirectStandardError = $true
$startInfo.CreateNoWindow = $true

$process = [System.Diagnostics.Process]::Start($startInfo)
Write-Host "Admin API started with PID $($process.Id)"

# Wait for it to start
Start-Sleep -Seconds 15

# Check if it's running
$checkConn = Get-NetTCPConnection -LocalPort 5002 -ErrorAction SilentlyContinue -State Listen
if ($checkConn) {
    Write-Host "SUCCESS: Admin API is running on port 5002 (PID $($checkConn.OwningProcess))"
} else {
    Write-Host "FAILED: Admin API did not start on port 5002"
}
