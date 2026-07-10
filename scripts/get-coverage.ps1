$paths = Get-ChildItem -Path 'tests' -Recurse -Filter 'coverage.cobertura.xml' | Sort-Object LastWriteTime -Descending | Select-Object -First 8
$allClasses = @()

foreach ($path in $paths) {
    [xml]$xml = Get-Content $path.FullName
    foreach ($pkg in $xml.coverage.packages.package) {
        foreach ($cls in $pkg.classes.class) {
            $lineRate = [double]$cls.'line-rate'
            if ($lineRate -ge 0 -and $lineRate -lt 1) {
                $allClasses += [PSCustomObject]@{
                    Name = $cls.name
                    LineRate = $lineRate
                    Package = $pkg.name
                }
            }
        }
    }
}

$sorted = $allClasses | Sort-Object LineRate
Write-Host "=== TOP 10 LOWEST COVERAGE CLASSES ==="
$sorted | Select-Object -First 10 | Format-Table Name, @{N='Line%';E={('{0:P1}' -f $_.LineRate)}}, Package -AutoSize -Wrap
