<#
.SYNOPSIS
    Builds, deploys, launches Stardew Valley 1.6.15 via SMAPI, auto-loads a test save,
    triggers BilingualItems.DebugHarness visual + telemetry tests, and prints the summary.
#>
[CmdletBinding()]
param(
    [string]$GamePath = "E:\SteamLibrary\steamapps\common\Stardew Valley phiên bản - 1.6.15",
    [string]$SaveFolder = "latest",
    [string]$RunId = "",
    [string]$OutputDirectory = "",
    [string]$Suite = "all",
    [string[]]$Scenarios = @(),
    [ValidateSet("current", "false", "true", "both")][string]$SecondaryFirstMode = "current",
    [string[]]$SecondaryFontSizes = @(),
    [string[]]$SecondaryLanguages = @(),
    [string[]]$PrimaryLocales = @(),
    [int]$BenchmarkWarmupFrames = 0,
    [int]$BenchmarkMeasureFrames = 0,
    [bool]$CaptureUiLayer = $true,
    [bool]$CaptureCompositedLayer = $true,
    [int]$SettleFrames = 4,
    [switch]$ExitAfterRun,
    [switch]$SkipBuild,
    [int]$TimeoutSeconds = 360
)

$ErrorActionPreference = "Stop"
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$Utf8NoBom = [System.Text.UTF8Encoding]::new($false)

$repoRoot = Split-Path -Parent $PSScriptRoot
$smapiExe = Join-Path $GamePath "StardewModdingAPI.exe"
if (-not (Test-Path $smapiExe)) {
    throw "StardewModdingAPI.exe not found at: $smapiExe"
}

if (-not $SkipBuild) {
    Write-Host "[1/4] Building & deploying Bilingual_items..." -ForegroundColor Cyan
    & dotnet build (Join-Path $repoRoot "Bilingual_items.csproj") -p:GamePath="$GamePath" -p:EnableModDeploy=true
    if ($LASTEXITCODE -ne 0) { throw "Failed building Bilingual_items.csproj" }

    Write-Host "[2/4] Building & deploying BilingualItems.DebugHarness..." -ForegroundColor Cyan
    & dotnet build (Join-Path $repoRoot "tools\BilingualItems.DebugHarness\BilingualItems.DebugHarness.csproj") -p:GamePath="$GamePath" -p:EnableModDeploy=true
    if ($LASTEXITCODE -ne 0) { throw "Failed building BilingualItems.DebugHarness.csproj" }
}
else {
    Write-Host "[1-2/4] Skipping build (-SkipBuild)." -ForegroundColor Yellow
}

$harnessModDir = Join-Path $GamePath "Mods\BilingualItems.DebugHarness"
$ipcDir = Join-Path $harnessModDir "ipc"
New-Item -ItemType Directory -Force -Path $ipcDir | Out-Null

$runId = if (-not [string]::IsNullOrWhiteSpace($RunId)) { $RunId.Trim() } else { Get-Date -Format "yyyyMMdd_HHmmss" }
$requestPath = Join-Path $ipcDir "request.json"
$latestResultPath = Join-Path $ipcDir "latest_result.json"

[bool[]]$sfModes = if ($SecondaryFirstMode -eq "false") { @($false) }
elseif ($SecondaryFirstMode -eq "true") { @($true) }
elseif ($SecondaryFirstMode -eq "both") { @($false, $true) }
else { @() }

[string[]]$scenarioList = @($Scenarios | ForEach-Object { $_ -split ',' } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
[string[]]$fontSizeList = @($SecondaryFontSizes | ForEach-Object { $_ -split ',' } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
[string[]]$secLangList = @($SecondaryLanguages | ForEach-Object { $_ -split ',' } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
[string[]]$primaryList = @($PrimaryLocales | ForEach-Object { $_ -split ',' } | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })

$requestObj = [ordered]@{
    runId                  = $runId
    outputDirectory        = if ([string]::IsNullOrWhiteSpace($OutputDirectory)) { $null } else { $OutputDirectory.Trim() }
    suite                  = $Suite
    scenarios              = $scenarioList
    secondaryFirstModes    = $sfModes
    secondaryFontSizes     = $fontSizeList
    secondaryLanguages     = $secLangList
    primaryLocales         = $primaryList
    autoLoadSave           = $SaveFolder
    captureUiLayer         = $CaptureUiLayer
    captureCompositedLayer = $CaptureCompositedLayer
    settleFrames           = $SettleFrames
    benchmarkWarmupFrames  = $BenchmarkWarmupFrames
    benchmarkMeasureFrames = $BenchmarkMeasureFrames
    exitAfterRun           = [bool]$ExitAfterRun
}

$requestJson = $requestObj | ConvertTo-Json -Depth 4
[System.IO.File]::WriteAllText($requestPath, $requestJson, $Utf8NoBom)
Write-Host "[3/4] Queued IPC request '$runId' (save='$SaveFolder', suite='$Suite', sfMode='$SecondaryFirstMode', exit=$ExitAfterRun)" -ForegroundColor Cyan

$running = Get-Process -Name "StardewModdingAPI" -ErrorAction SilentlyContinue
if (-not $running) {
    Write-Host "Launching Stardew Valley 1.6.15 SMAPI: $smapiExe" -ForegroundColor Green
    Start-Process -FilePath $smapiExe -WorkingDirectory $GamePath | Out-Null
}
else {
    Write-Host "StardewModdingAPI is already running (PID $($running[0].Id)); waiting for IPC pickup..." -ForegroundColor Yellow
}

Write-Host "[4/4] Waiting up to ${TimeoutSeconds}s for run '$runId' completion..." -ForegroundColor Cyan
$deadline = (Get-Date).AddSeconds($TimeoutSeconds)
$resultPtr = $null

while ((Get-Date) -lt $deadline) {
    if (Test-Path $latestResultPath) {
        try {
            $raw = [System.IO.File]::ReadAllText($latestResultPath, $Utf8NoBom)
            $parsed = $raw | ConvertFrom-Json
            if ($parsed.runId -eq $runId) {
                $resultPtr = $parsed
                break
            }
        }
        catch {
            # File may be mid-write on rare race; retry.
        }
    }
    Start-Sleep -Seconds 2
}

if (-not $resultPtr) {
    throw "Timed out waiting for visual test run '$runId'. Check %APPDATA%\StardewValley\ErrorLogs\SMAPI-latest.txt."
}

$smapiLog = Join-Path $env:APPDATA "StardewValley\ErrorLogs\SMAPI-latest.txt"
if (Test-Path $smapiLog) {
    $head = Get-Content $smapiLog -TotalCount 25 -Encoding UTF8
    $gamePathLine = $head | Where-Object { $_ -match "Game path|Running Stardew Valley" }
    Write-Host "`n--- SMAPI Session Header ---" -ForegroundColor DarkCyan
    $gamePathLine | ForEach-Object { Write-Host "  $_" }
}

Write-Host "`n--- Visual Test Run Result ($($resultPtr.runId)) ---" -ForegroundColor Green
Write-Host "  Status     : $($resultPtr.status)"
Write-Host "  OK / Skip / Fail : $($resultPtr.okCount) / $($resultPtr.skippedCount) / $($resultPtr.failedCount)"
Write-Host "  New Errors : $($resultPtr.newErrorCount)"
Write-Host "  Summary    : $($resultPtr.summaryPath)"

if ($resultPtr.summaryPath -and (Test-Path $resultPtr.summaryPath)) {
    $summary = ([System.IO.File]::ReadAllText($resultPtr.summaryPath, $Utf8NoBom)) | ConvertFrom-Json
    Write-Host "  LoadedSave : $($summary.environment.saveFolder) (locale=$($summary.environment.liveLocale))" -ForegroundColor Green
    Write-Host "`n--- Scenarios ---" -ForegroundColor Cyan
    $summary.scenarios | ForEach-Object {
        $draws = $_.telemetry.drawCount
        $ovf = $_.telemetry.viewportOverflowCount
        $sfLabel = if ($null -eq $_.secondaryFirst) { "cfg" } elseif ($_.secondaryFirst) { "T" } else { "F" }
        $imgPath = if ($_.uiImage) { $_.uiImage } else { $_.compositedImage }
        $perfStr = if ($_.performance -and $_.performance.sampleFrames -gt 0) {
            " cold=$($_.performance.coldFirstDrawMs)ms drawMean=$($_.performance.drawMs.mean)ms p95=$($_.performance.drawMs.p95)ms"
        } else { "" }
        Write-Host ("  [{0,-7}] {1,-30} sf={2,-3} draws={3,-4} ovf={4,-2}{5} img={6}" -f $_.status, $_.id, $sfLabel, $draws, $ovf, $perfStr, $imgPath)
        if ($_.error) {
            Write-Host "           ERROR: $($_.error)" -ForegroundColor Red
        }
    }
}

if ($ExitAfterRun) {
    $exitDeadline = (Get-Date).AddSeconds(30)
    while ((Get-Date) -lt $exitDeadline) {
        $proc = Get-Process -Name "StardewModdingAPI" -ErrorAction SilentlyContinue
        if (-not $proc) {
            Write-Host "Confirmed StardewModdingAPI process exited cleanly." -ForegroundColor DarkGreen
            break
        }
        Start-Sleep -Milliseconds 500
    }
}

if ($resultPtr.failedCount -gt 0 -or $resultPtr.status -eq "failed") {
    exit 1
}
exit 0
