[CmdletBinding()]
param(
    [string]$BaseUrl = "http://localhost:5001",
    [ValidateSet("all", "breakglass", "escrow-outbox-missing", "escrow-outbox-loop", "escrow-wrapper", "sep29-outage", "mobile-secure-store", "other")]
    [string]$Group = "all",
    [switch]$Apply,
    [switch]$DryRun,
    [datetimeoffset]$BreakGlassFixedAt,
    [datetimeoffset]$OtherFixedAt,
    [string]$Note,
    [int]$PageSize = 200,
    [int]$MaxRetries = 3,
    [int]$ThrottleMilliseconds = 100,
    [int]$MaxPages = 1000
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

$groupNames = @(
    "breakglass",
    "escrow-outbox-missing",
    "escrow-outbox-loop",
    "escrow-wrapper",
    "sep29-outage",
    "mobile-secure-store",
    "other"
)

if ($Apply -and $DryRun) {
    throw "Choose -Apply or -DryRun, not both."
}

$isDryRun = -not $Apply
$token = $env:PAYGUARD_ADMIN_TOKEN
if ([string]::IsNullOrWhiteSpace($token)) {
    throw "PAYGUARD_ADMIN_TOKEN is required for both -DryRun and -Apply."
}

if ($Apply -and ($Group -eq "all" -or $Group -eq "breakglass") -and $null -eq $BreakGlassFixedAt) {
    throw "-BreakGlassFixedAt is required when applying breakglass events."
}

if ($Apply -and $Group -eq "other" -and [string]::IsNullOrWhiteSpace($Note)) {
    throw "-Note is required when applying the other group."
}

if ($Apply -and $Group -eq "other" -and $null -eq $OtherFixedAt) {
    throw "-OtherFixedAt is required when applying the other group."
}

$base = $BaseUrl.TrimEnd("/")
$headers = @{
    Authorization = "Bearer $token"
    Accept = "application/json"
}

function Get-ApiErrorBody {
    param($ErrorRecord)

    if ($ErrorRecord.ErrorDetails -and $ErrorRecord.ErrorDetails.Message) {
        return $ErrorRecord.ErrorDetails.Message
    }

    try {
        $response = $ErrorRecord.Exception.Response
        if ($null -eq $response) {
            return $ErrorRecord.Exception.Message
        }
        $stream = $response.GetResponseStream()
        if ($null -eq $stream) {
            return $ErrorRecord.Exception.Message
        }
        $reader = New-Object System.IO.StreamReader($stream)
        try {
            return $reader.ReadToEnd()
        }
        finally {
            $reader.Dispose()
        }
    }
    catch {
        return $ErrorRecord.Exception.Message
    }
}

function Invoke-ApiRequest {
    param(
        [string]$Method,
        [string]$Uri,
        $Body
    )

    for ($attempt = 1; $attempt -le $MaxRetries; $attempt++) {
        try {
            $params = @{
                Method = $Method
                Uri = $Uri
                Headers = $headers
                TimeoutSec = 30
                UseBasicParsing = $true
            }
            if ($null -ne $Body) {
                $params.ContentType = "application/json"
                $params.Body = $Body | ConvertTo-Json -Compress -Depth 5
            }
            return Invoke-RestMethod @params
        }
        catch {
            $statusCode = $null
            if ($_.Exception.Response -and $_.Exception.Response.StatusCode) {
                $statusCode = [int]$_.Exception.Response.StatusCode
            }

            $transient = ($null -eq $statusCode) -or ($statusCode -eq 429) -or ($statusCode -ge 500)
            if (-not $transient -or $attempt -eq $MaxRetries) {
                $body = Get-ApiErrorBody $_
                $codeText = if ($null -eq $statusCode) { "no HTTP status" } else { "HTTP $statusCode" }
                throw "$Method $Uri failed ($codeText) after $attempt attempt(s): $body"
            }

            Start-Sleep -Seconds ([Math]::Min(10, [Math]::Pow(2, $attempt)))
        }
    }
}

function Get-ErrorGroup {
    param($Event)

    $message = [string]$Event.Message
    $createdAt = [datetimeoffset]::Parse([string]$Event.CreatedAt, [Globalization.CultureInfo]::InvariantCulture)

    if ($message.IndexOf("UPDATE BreakGlassAccess", [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $message.IndexOf('relation "breakglassaccess" does not exist', [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        return "breakglass"
    }
    if ($message.IndexOf("queued_domain_events", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        return "escrow-outbox-missing"
    }
    if ($message.IndexOf("domain event outbox worker loop", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        return "escrow-outbox-loop"
    }
    if ($message.IndexOf("iterating over the results", [StringComparison]::OrdinalIgnoreCase) -ge 0 -and
        $message.IndexOf("EscrowDbContext", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        return "escrow-wrapper"
    }
    if ($createdAt.UtcDateTime.Date -eq [datetime]::new(2026, 9, 29)) {
        return "sep29-outage"
    }
    if ($message.IndexOf("SecureStore", [StringComparison]::OrdinalIgnoreCase) -ge 0 -or
        $message.IndexOf("secure store", [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        return "mobile-secure-store"
    }
    return "other"
}

function Get-MaxCreatedAt {
    param($Events)

    $max = $null
    foreach ($event in $Events) {
        $createdAt = [datetimeoffset]::Parse([string]$event.CreatedAt, [Globalization.CultureInfo]::InvariantCulture)
        if ($null -eq $max -or $createdAt -gt $max) {
            $max = $createdAt
        }
    }
    return $max
}

function Get-DefaultNote {
    param([string]$GroupName)

    switch ($GroupName) {
        "breakglass" { return "Resolved after EF break-glass expiry fix; no new UPDATE BreakGlassAccess events for 30 minutes." }
        "escrow-outbox-missing" { return "Historical 2026-11-07 deploy-ordering outage; escrow.queued_domain_events exists now and the outbox query succeeds." }
        "escrow-outbox-loop" { return "Historical 2026-11-07 outbox worker loop fallout; no recurrence after the deploy." }
        "escrow-wrapper" { return "Historical EscrowDbContext wrapper fallout; underlying faults fixed and no recurrence." }
        "sep29-outage" { return "2026-09-29 database timeout outage; environmental, no recurrence." }
        "mobile-secure-store" { return "Expo SecureStore TypeError fixed in the mobile build." }
        default { return "" }
    }
}

function Get-GroupFixedAt {
    param(
        [string]$GroupName,
        $Events
    )

    switch ($GroupName) {
        "breakglass" { return $BreakGlassFixedAt }
        "escrow-outbox-missing" { return $outboxFixedAt }
        "escrow-outbox-loop" { return $outboxFixedAt }
        "escrow-wrapper" {
            $max = Get-MaxCreatedAt $Events
            if ($null -eq $max) { throw "No events found for $GroupName." }
            return $max.AddMinutes(1)
        }
        "sep29-outage" {
            $max = Get-MaxCreatedAt $Events
            if ($null -eq $max) { throw "No events found for $GroupName." }
            return $max.AddMinutes(1)
        }
        "mobile-secure-store" {
            $max = Get-MaxCreatedAt $Events
            if ($null -eq $max) { throw "No events found for $GroupName." }
            return $max.AddMinutes(1)
        }
        "other" { return $OtherFixedAt }
        default { throw "Unknown group '$GroupName'." }
    }
}

$events = New-Object System.Collections.Generic.List[object]
$seen = @{}
$page = 1
$totalCount = $null

do {
    $uri = "$base/api/v1/admin/error-events?status=Open&page=$page&pageSize=$PageSize"
    $response = Invoke-ApiRequest -Method "GET" -Uri $uri -Body $null
    $items = @($response.items | Where-Object { $null -ne $_ })
    if ($null -eq $totalCount -and $null -ne $response.totalCount) {
        $totalCount = [int]$response.totalCount
    }

    foreach ($item in $items) {
        $id = [string]$item.Id
        if (-not $seen.ContainsKey($id)) {
            $seen[$id] = $true
            $events.Add($item)
        }
    }

    if ($items.Count -eq 0 -or $page -ge $MaxPages) {
        break
    }
    $page++
    Start-Sleep -Milliseconds $ThrottleMilliseconds
} while ($null -eq $totalCount -or $events.Count -lt $totalCount)

$groups = [ordered]@{}
foreach ($name in $groupNames) {
    $groups[$name] = New-Object System.Collections.Generic.List[object]
}

foreach ($event in $events) {
    $groupName = Get-ErrorGroup $event
    $groups[$groupName].Add($event)
}

$outboxFixedAt = $null
$outboxEvents = New-Object System.Collections.Generic.List[object]
foreach ($name in @("escrow-outbox-missing", "escrow-outbox-loop")) {
    foreach ($event in $groups[$name]) {
        $outboxEvents.Add($event)
    }
}
$outboxMax = Get-MaxCreatedAt $outboxEvents
if ($null -ne $outboxMax) {
    $outboxFixedAt = $outboxMax.AddMinutes(1)
}

$selectedGroups = if ($Group -eq "all") { $groupNames } else { @($Group) }
$mode = if ($isDryRun) { "DRY RUN - no writes" } else { "APPLY" }

Write-Host ""
Write-Host "PayGuard error backlog resolver"
Write-Host "Base URL: $base"
Write-Host "Mode: $mode"
Write-Host "Open events read: $($events.Count) (API total: $totalCount)"
Write-Host ""

foreach ($name in $selectedGroups) {
    $groupEvents = $groups[$name]
    $count = $groupEvents.Count
    $first = $null
    $last = $null
    foreach ($event in $groupEvents) {
        $createdAt = [datetimeoffset]::Parse([string]$event.CreatedAt, [Globalization.CultureInfo]::InvariantCulture)
        if ($null -eq $first -or $createdAt -lt $first) { $first = $createdAt }
        if ($null -eq $last -or $createdAt -gt $last) { $last = $createdAt }
    }

    $firstText = if ($null -eq $first) { "-" } else { $first.UtcDateTime.ToString("o") }
    $lastText = if ($null -eq $last) { "-" } else { $last.UtcDateTime.ToString("o") }
    Write-Host ("[{0}] count={1} first={2} last={3}" -f $name, $count, $firstText, $lastText)

    $samples = $groupEvents | Select-Object -First 3
    foreach ($sample in $samples) {
        $text = ([string]$sample.Message) -replace "\s+", " "
        if ($text.Length -gt 180) {
            $text = $text.Substring(0, 177) + "..."
        }
        Write-Host "  sample: $text"
    }
    Write-Host ""
}

if ($isDryRun) {
    Write-Host "Dry run complete. No writes were made."
    exit 0
}

$appliedTotal = 0
foreach ($name in $selectedGroups) {
    $groupEvents = $groups[$name]
    if ($groupEvents.Count -eq 0) {
        Write-Host "[$name] nothing to apply."
        continue
    }

    if ($name -eq "other" -and $Group -ne "other") {
        Write-Host "[other] skipped: apply the other group explicitly after individual review."
        continue
    }

    $fixedAt = Get-GroupFixedAt -GroupName $name -Events $groupEvents
    if ($null -eq $fixedAt) {
        throw "No FixedAt could be determined for $name."
    }

    $noteText = if ([string]::IsNullOrWhiteSpace($Note)) { Get-DefaultNote $name } else { $Note }
    if ([string]::IsNullOrWhiteSpace($noteText)) {
        throw "A note is required for $name."
    }

    Write-Host ("[{0}] applying {1} event(s) with fixedAt={2}" -f $name, $groupEvents.Count, $fixedAt.UtcDateTime.ToString("o"))

    $applied = 0
    foreach ($event in $groupEvents) {
        $uri = "$base/api/v1/admin/error-events/$($event.Id)/status"
        $body = @{
            status = "Fixed"
            note = $noteText
            fixedAt = $fixedAt.UtcDateTime.ToString("o")
        }
        Invoke-ApiRequest -Method "POST" -Uri $uri -Body $body | Out-Null
        $applied++
        $appliedTotal++
        Start-Sleep -Milliseconds $ThrottleMilliseconds
    }

    Write-Host ("[{0}] applied {1} event(s)." -f $name, $applied)
}

Write-Host ""
Write-Host "Apply complete. Events written: $appliedTotal"
