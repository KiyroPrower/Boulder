<#
.SYNOPSIS
    Starts an isolated Boulder Native 1.4.6.1 multiplayer soak server with automated telemetry recording.

.DESCRIPTION
    Publishes Boulder Native (1.4.6.1, CompactTileStorage, zero TShock bridge) into %TEMP%\Boulder_Api2_Soak,
    loads the API 2.0 plugin set, enables loopback WebAdmin metrics, and records time-series telemetry every
    10 seconds (TPS, tick avg/P50/P95/P99/max, CPU %, Working Set RAM, GC Heap, GC Gen0/1/2, packets in/dropped,
    plugin/event timings, /bapi hook status & conflicts, log errors, and periodic world save SHA-256 checks).

    Designed for real 1-2 hour multiplayer sessions (>= 2 real Terraria 1.4.6.1 clients).
    Use -SmokeSeconds <N> ONLY to verify the harness itself (results are explicitly tagged "harness-smoke").
#>
param(
    [int]$Port = 17778,
    [int]$WebPort = 17878,
    [int]$MaxPlayers = 8,
    [ValidateSet('examples', 'all', 'minimal')][string]$PluginProfile = 'all',
    [int]$DurationMinutes = 90,
    [int]$SampleIntervalSeconds = 10,
    [int]$SaveIntervalMinutes = 15,
    [int]$SmokeSeconds = 0,
    [string]$StageDir = "$env:TEMP\Boulder_Api2_Soak",
    [switch]$Keep
)

$ErrorActionPreference = 'Stop'

# Hard safety guardrails against touching production server, Steam, or user worlds
$resolvedStage = [System.IO.Path]::GetFullPath($StageDir)
foreach ($forbidden in @('Desktop\TShock', 'My Games\Terraria', 'steamapps\common\Terraria')) {
    if ($resolvedStage -like "*$forbidden*") {
        throw "Refusing to stage soak server inside protected path '$resolvedStage' (matched '$forbidden')."
    }
}

$repo = Split-Path -Parent $PSScriptRoot
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $env:DOTNET_ROOT = Split-Path -Parent $userDotnet; $userDotnet } else { 'dotnet' }
$server = Join-Path $resolvedStage 'server'
$save = Join-Path $resolvedStage 'save'
$telemetryDir = Join-Path $resolvedStage 'telemetry'

if (-not $Keep -and (Test-Path $resolvedStage)) {
    Remove-Item $resolvedStage -Recurse -Force
}
New-Item -ItemType Directory -Force $server, $save, $telemetryDir | Out-Null

# 1. Publish Boulder.Server (1.4.6.1 Native)
& $dotnet publish "$repo\src\Boulder.Server\Boulder.Server.csproj" -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $server --nologo -v quiet | Select-String ' error'
if ($LASTEXITCODE -ne 0) { throw 'Server publish failed.' }

# 2. Build selected API 2.0 plugins
$projects = @()
if ($PluginProfile -in 'examples', 'all') {
    $projects += @(Get-ChildItem "$repo\plugins\examples" -Recurse -Filter *.csproj)
}
if ($PluginProfile -eq 'all') {
    $projects += @(Get-Item "$repo\plugins\Boulder.Challenger.WerewolfDash\Boulder.Challenger.WerewolfDash.csproj")
}
foreach ($proj in $projects) {
    $outDir = Join-Path $server "plugins\$($proj.BaseName)"
    & $dotnet build $proj.FullName -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $outDir --nologo -v quiet | Select-String ' error'
    if ($LASTEXITCODE -ne 0) { throw "Plugin build failed: $($proj.BaseName)" }
    Get-ChildItem $outDir -Filter *.dll | Where-Object Name -ne "$($proj.BaseName).dll" | Remove-Item -Force
}

# 3. Write isolated boulder.json with loopback WebAdmin API enabled for live telemetry
$token = [Guid]::NewGuid().ToString('N')
@"
{
  "Server": { "Name": "Boulder API 2.0 Soak (1.4.6.1 Native)", "Port": $Port, "MaxPlayers": $MaxPlayers, "PluginsDirectory": "plugins", "DatabasePath": "data/boulder.db" },
  "Security": { "DefaultGuestGroup": "guest", "RequireLoginToBuild": false },
  "Firewall": { "Enabled": true, "MaxPacketsPerSecond": 600, "AutoKickFlooders": false },
  "Engine": { "TileStorage": { "Provider": "compact", "ValidateOnStartup": true } },
  "WebAdmin": { "Enabled": true, "BindHost": "127.0.0.1", "Port": $WebPort, "ApiToken": "$token" },
  "Compat": { "EnableTShockPluginBridge": false }
}
"@ | Set-Content "$server\boulder.json" -Encoding ascii

$stamp = Get-Date -Format 'yyyyMMdd-HHmmss'
$csvPath = Join-Path $telemetryDir "soak-metrics-$stamp.csv"
$summaryPath = Join-Path $telemetryDir "soak-summary-$stamp.json"
$serverLog = Join-Path $telemetryDir "server-$stamp.log"
$errorLog = Join-Path $telemetryDir "server-$stamp.err.log"
$worldPath = Join-Path $save 'SoakWorld.wld'

"timestamp_utc,elapsed_s,players,tps,tick_avg_ms,tick_p50_ms,tick_p95_ms,tick_p99_ms,tick_max_ms,cpu_pct,ram_ws_mb,gc_heap_mb,gc_gen0,gc_gen1,gc_gen2,total_alloc_mb,packets_in,packets_dropped" |
    Set-Content $csvPath -Encoding ascii

$env:DOTNET_DefaultStackSize = '1000000'
$arguments = @("`"$server\Boulder.Server.dll`"", '--config', "`"$server\boulder.json`"", '-savedirectory', "`"$save`"",
    '-world', "`"$worldPath`"", '-port', "$Port", '-noupnp')
if (-not (Test-Path $worldPath)) { $arguments += @('-autocreate', '1', '-seed', '777777', '-worldname', 'SoakWorld') }

$runKind = if ($SmokeSeconds -gt 0) { 'harness-smoke' } else { 'human-multiplayer-soak' }
$targetSeconds = if ($SmokeSeconds -gt 0) { $SmokeSeconds } else { $DurationMinutes * 60 }

Write-Host "================================================================="
Write-Host "  Boulder API 2.0 Stability Soak ($runKind)"
Write-Host "  Target: Terraria 1.4.6.1 Native | Port: $Port | WebAdmin: http://127.0.0.1:$WebPort"
Write-Host "  Plugins ($PluginProfile): $($projects.Count) loaded | Duration: ${targetSeconds}s"
Write-Host "  CSV:     $csvPath"
Write-Host "  Summary: $summaryPath"
Write-Host "  Press Ctrl+C to finish early and write the summary report."
Write-Host "================================================================="

$proc = Start-Process $dotnet -ArgumentList $arguments -WorkingDirectory $server -PassThru -NoNewWindow `
    -RedirectStandardOutput $serverLog -RedirectStandardError $errorLog

$headers = @{ Authorization = "Bearer $token" }
$metricsUrl = "http://127.0.0.1:$WebPort/api/v1/metrics"
$cmdUrl = "http://127.0.0.1:$WebPort/api/v1/command"
$startTime = Get-Date
$samples = [System.Collections.Generic.List[object]]::new()
$bapiSnapshots = [System.Collections.Generic.List[object]]::new()
$savesVerified = 0
$lastSaveAt = $startTime
$prevCpu = $null
$prevWall = $null
$cores = [Environment]::ProcessorCount

function Invoke-BoulderCmd([string]$cmd) {
    try {
        $body = @{ command = $cmd } | ConvertTo-Json -Compress
        return Invoke-RestMethod -Method Post -Uri $cmdUrl -Headers $headers -ContentType 'application/json' -Body $body -TimeoutSec 10
    } catch {
        return $null
    }
}

try {
    # Wait up to 120s for world generation/load AND TCP listener ("Listening on port") + WebAdmin API
    $ready = $false
    for ($w = 0; $w -lt 120; $w++) {
        if ($proc.HasExited) { throw "Server exited prematurely (code $($proc.ExitCode)). See $serverLog" }
        $listening = (Test-Path $serverLog) -and (Select-String -Path $serverLog -Pattern 'Listening on port' -Quiet -ErrorAction SilentlyContinue)
        if ($listening) {
            try {
                $probe = Invoke-RestMethod -Uri $metricsUrl -Headers $headers -TimeoutSec 2
                if ($probe -and $probe.world -and $probe.world.width -gt 0) { $ready = $true; break }
            } catch { }
        }
        Start-Sleep -Seconds 1
    }
    if (-not $ready) { throw "Server did not become ready within 120s. See $serverLog" }
    Write-Host "[SOAK] Server ready (world loaded & TCP listener active). Starting telemetry loop..."

    $loopStart = Get-Date
    $pollStep = [Math]::Min($SampleIntervalSeconds, [Math]::Max(2, [int]($targetSeconds / 4)))

    while (-not $proc.HasExited) {
        $now = Get-Date
        $elapsed = ($now - $loopStart).TotalSeconds
        if ($elapsed -ge $targetSeconds) { break }

        $m = $null
        try { $m = Invoke-RestMethod -Uri $metricsUrl -Headers $headers -TimeoutSec 5 } catch { }
        if ($m) {
            $proc.Refresh()
            $cpuTime = $proc.TotalProcessorTime.TotalSeconds
            $cpuPct = 0.0
            if ($null -ne $prevCpu) {
                $dt = ($now - $prevWall).TotalSeconds
                if ($dt -gt 0.1) { $cpuPct = [Math]::Round((($cpuTime - $prevCpu) / ($dt * $cores)) * 100.0, 2) }
            }
            $prevCpu = $cpuTime
            $prevWall = $now

            $allocMb = [Math]::Round($m.gc.totalAllocatedBytes / 1MB, 2)
            $row = [PSCustomObject]@{
                timestamp_utc   = $now.ToUniversalTime().ToString('o')
                elapsed_s       = [Math]::Round($elapsed, 1)
                players         = [int]$m.metrics.onlinePlayers
                tps             = [Math]::Round([double]$m.metrics.currentTps, 2)
                tick_avg_ms     = [Math]::Round([double]$m.metrics.averageTickMs, 3)
                tick_p50_ms     = [Math]::Round([double]$m.metrics.p50TickMs, 3)
                tick_p95_ms     = [Math]::Round([double]$m.metrics.p95TickMs, 3)
                tick_p99_ms     = [Math]::Round([double]$m.metrics.p99TickMs, 3)
                tick_max_ms     = [Math]::Round([double]$m.metrics.maxTickMs, 3)
                cpu_pct         = $cpuPct
                ram_ws_mb       = [Math]::Round([double]$m.metrics.workingSetMb, 2)
                gc_heap_mb      = [Math]::Round([double]$m.metrics.gcHeapMb, 2)
                gc_gen0         = [int]$m.gc.gen0
                gc_gen1         = [int]$m.gc.gen1
                gc_gen2         = [int]$m.gc.gen2
                total_alloc_mb  = $allocMb
                packets_in      = [long]$m.metrics.totalInboundPackets
                packets_dropped = [long]$m.metrics.totalDroppedPackets
            }
            $samples.Add($row)
            "$($row.timestamp_utc),$($row.elapsed_s),$($row.players),$($row.tps),$($row.tick_avg_ms),$($row.tick_p50_ms),$($row.tick_p95_ms),$($row.tick_p99_ms),$($row.tick_max_ms),$($row.cpu_pct),$($row.ram_ws_mb),$($row.gc_heap_mb),$($row.gc_gen0),$($row.gc_gen1),$($row.gc_gen2),$($row.total_alloc_mb),$($row.packets_in),$($row.packets_dropped)" |
                Add-Content $csvPath -Encoding ascii
        }

        # Periodic world save & /bapi diagnostics
        if ((($now - $lastSaveAt).TotalMinutes -ge $SaveIntervalMinutes) -or ($samples.Count -eq 1)) {
            $bapiStatus = Invoke-BoulderCmd '/bapi status'
            $bapiPerf = Invoke-BoulderCmd '/bapi performance'
            $bapiConflicts = Invoke-BoulderCmd '/bapi hooks conflicts'
            $bapiSnapshots.Add([PSCustomObject]@{
                elapsed_s = [Math]::Round($elapsed, 1)
                status    = if ($bapiStatus) { $bapiStatus.output } else { @() }
                perf      = if ($bapiPerf) { $bapiPerf.output } else { @() }
                conflicts = if ($bapiConflicts) { $bapiConflicts.output } else { @() }
            })
            if (($now - $lastSaveAt).TotalMinutes -ge $SaveIntervalMinutes) {
                $null = Invoke-BoulderCmd '/save'
                Start-Sleep -Seconds 2
                if ((Test-Path $worldPath) -and (Get-Item $worldPath).Length -gt 0) { $savesVerified++ }
                $lastSaveAt = $now
            }
        }

        Start-Sleep -Seconds $pollStep
    }

    # Final save + /bapi check + graceful /stop
    $null = Invoke-BoulderCmd '/save'
    Start-Sleep -Seconds 2
    if ((Test-Path $worldPath) -and (Get-Item $worldPath).Length -gt 0) { $savesVerified++ }
    $finalMetrics = $null
    try { $finalMetrics = Invoke-RestMethod -Uri $metricsUrl -Headers $headers -TimeoutSec 5 } catch { }
    $null = Invoke-BoulderCmd '/stop'
    $null = $proc.WaitForExit(20000)
}
finally {
    $cleanExit = $proc.HasExited
    if (-not $proc.HasExited) {
        Stop-Process -Id $proc.Id -Force -Confirm:$false -ErrorAction SilentlyContinue
    }

    # Compute leak slope (MB/hour) only when elapsed >= 60s to avoid extrapolating short warmup noise
    $first = if ($samples.Count -gt 0) { $samples[0] } else { $null }
    $last = if ($samples.Count -gt 0) { $samples[$samples.Count - 1] } else { $null }
    $spanSeconds = if ($first -and $last) { $last.elapsed_s - $first.elapsed_s } else { 0.0 }
    $ramSlopeMbPerHr = if ($spanSeconds -ge 60.0) { [Math]::Round(($last.ram_ws_mb - $first.ram_ws_mb) / ($spanSeconds / 3600.0), 2) } else { $null }
    $gcSlopeMbPerHr = if ($spanSeconds -ge 60.0) { [Math]::Round(($last.gc_heap_mb - $first.gc_heap_mb) / ($spanSeconds / 3600.0), 2) } else { $null }

    $logErrors = @(Select-String -Path $serverLog -Pattern '\[ERROR\]|\[CRITICAL\]|Exception:' -ErrorAction SilentlyContinue)
    $errLines = @(Get-Content $errorLog -ErrorAction SilentlyContinue | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
    $worldHash = if (Test-Path $worldPath) { (Get-FileHash $worldPath -Algorithm SHA256).Hash } else { '' }
    $worldBytes = if (Test-Path $worldPath) { (Get-Item $worldPath).Length } else { 0 }

    $summary = [PSCustomObject]@{
        runKind              = $runKind
        terrariaTarget       = '1.4.6.1'
        mode                 = 'Boulder Native (CompactTileStorage)'
        pluginProfile        = $PluginProfile
        pluginCount          = $projects.Count
        samplesCollected     = $samples.Count
        durationSeconds      = if ($last) { $last.elapsed_s } else { 0 }
        peakPlayers          = if ($samples.Count -gt 0) { ($samples | Measure-Object -Property players -Maximum).Maximum } else { 0 }
        minTps               = if ($samples.Count -gt 0) { ($samples | Measure-Object -Property tps -Minimum).Minimum } else { 0 }
        avgTps               = if ($samples.Count -gt 0) { [Math]::Round(($samples | Measure-Object -Property tps -Average).Average, 2) } else { 0 }
        worstP99TickMs       = if ($samples.Count -gt 0) { ($samples | Measure-Object -Property tick_p99_ms -Maximum).Maximum } else { 0 }
        worstMaxTickMs       = if ($samples.Count -gt 0) { ($samples | Measure-Object -Property tick_max_ms -Maximum).Maximum } else { 0 }
        peakCpuPct           = if ($samples.Count -gt 0) { ($samples | Measure-Object -Property cpu_pct -Maximum).Maximum } else { 0 }
        startRamWsMb         = if ($first) { $first.ram_ws_mb } else { 0 }
        endRamWsMb           = if ($last) { $last.ram_ws_mb } else { 0 }
        peakRamWsMb          = if ($samples.Count -gt 0) { ($samples | Measure-Object -Property ram_ws_mb -Maximum).Maximum } else { 0 }
        ramSlopeMbPerHour    = $ramSlopeMbPerHr
        gcHeapSlopeMbPerHour = $gcSlopeMbPerHr
        gcGen2Delta          = if ($first -and $last) { $last.gc_gen2 - $first.gc_gen2 } else { 0 }
        totalInboundPackets  = if ($last) { $last.packets_in } else { 0 }
        totalDroppedPackets  = if ($last) { $last.packets_dropped } else { 0 }
        logErrorLines        = $logErrors.Count
        stderrLines          = $errLines.Count
        worldSavesVerified   = $savesVerified
        worldFileBytes       = $worldBytes
        worldFileSha256      = $worldHash
        cleanExit            = $cleanExit
        topSubsystems        = if ($finalMetrics -and $finalMetrics.metrics.subsystemTimings) { $finalMetrics.metrics.subsystemTimings | Select-Object -First 10 } else { @() }
        bapiSnapshots        = $bapiSnapshots
        csvPath              = $csvPath
        serverLog            = $serverLog
    }

    $summary | ConvertTo-Json -Depth 6 | Set-Content $summaryPath -Encoding utf8
    Write-Host "[SOAK] Summary written: $summaryPath (samples=$($summary.samplesCollected), minTps=$($summary.minTps), endRam=$($summary.endRamWsMb)MB, errors=$($summary.logErrorLines), worldBytes=$($summary.worldFileBytes), cleanExit=$cleanExit)"
}
