<#
.SYNOPSIS
    Runs one Boulder API 2.0 validation suite on a real, isolated dedicated server and saves JSON results.

.DESCRIPTION
    Native mode publishes Boulder into %TEMP% and generates a disposable small world with a fixed seed.
    Bridge mode first copies the binaries of an existing TShock-bridge installation (-BridgeSource, only ever
    read) into the stage and overlays the freshly published binaries on the copy. It requires 1.4.5.8.
    Nothing outside the stage directory and -ResultsDir is written.
#>
param(
    [ValidateSet('events', 'examples', 'hooks', 'bench', 'trace', 'werewolf')][string]$Suite = 'events',
    [ValidateSet('1.4.5.8', '1.4.6.1')][string]$Target = '1.4.6.1',
    [ValidateSet('native', 'bridge')][string]$Mode = 'native',
    [string]$BridgeSource,
    # Which legacy plugins the copied bridge runs: none (TSAPI alone), only TShockAPI, or everything installed.
    [ValidateSet('none', 'tshock', 'all')][string]$BridgePlugins = 'tshock',
    [int]$Port = 17791,
    [string]$StageRoot = "$env:TEMP\Boulder_Api2_Lab",
    [string]$ResultsDir,
    [int]$TimeoutSeconds = 540
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
if (-not $ResultsDir) { $ResultsDir = Join-Path $repo 'docs\api2\results' }
New-Item -ItemType Directory -Force $ResultsDir | Out-Null
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $env:DOTNET_ROOT = Split-Path -Parent $userDotnet; $userDotnet } else { 'dotnet' }

if ($Mode -eq 'bridge') {
    if (-not $BridgeSource -or -not (Test-Path (Join-Path $BridgeSource 'bin\TerrariaServer.dll'))) {
        throw 'Bridge mode needs -BridgeSource pointing at an installation with bin\TerrariaServer.dll.'
    }
    if ($Target -ne '1.4.5.8') { throw 'The TShock bridge runs on 1.4.5.8 only.' }
}

$label = if ($Mode -eq 'bridge') { "bridge-$BridgePlugins" } else { 'native' }
$stage = Join-Path $StageRoot "$label-$Target-$Suite"
$server = Join-Path $stage 'server'
$save = Join-Path $stage 'save'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $server, $save | Out-Null

if ($Mode -eq 'bridge') {
    # Binaries and legacy plugins only: no databases, logs, backups, or account data leave the source folder.
    robocopy $BridgeSource $server /E /XD "$BridgeSource\tshock" "$BridgeSource\data" "$BridgeSource\plugins" /XF ServerLog.txt boulder.json /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -ge 8) { throw "robocopy failed ($LASTEXITCODE)." }
    $legacy = Join-Path $server 'ServerPlugins'
    if ($BridgePlugins -ne 'all') {
        Get-ChildItem $legacy -Filter *.dll | Where-Object { $BridgePlugins -eq 'none' -or $_.Name -ne 'TShockAPI.dll' } | Remove-Item -Force
    }
    # A fresh TShock data folder, pinned to the lab port so it can never bind the real server's port.
    New-Item -ItemType Directory -Force (Join-Path $server 'tshock') | Out-Null
    "{ `"Settings`": { `"ServerPort`": $Port, `"RestApiEnabled`": false, `"UseSqlLogs`": false } }" | Set-Content (Join-Path $server 'tshock\config.json') -Encoding ascii
}

& $dotnet publish "$repo\src\Boulder.Server\Boulder.Server.csproj" -c Release "-p:BoulderTerrariaTarget=$Target" -o $server --nologo -v quiet | Select-String ' error'
if ($LASTEXITCODE -ne 0) { throw 'Server publish failed.' }

$projects = @(Get-Item "$repo\tests\Boulder.EventLab\Boulder.EventLab.csproj")
if ($Suite -eq 'examples') { $projects += @(Get-ChildItem "$repo\plugins\examples" -Recurse -Filter *.csproj) }
if ($Suite -eq 'werewolf') { $projects += @(Get-Item "$repo\plugins\Boulder.Challenger.WerewolfDash\Boulder.Challenger.WerewolfDash.csproj") }
if ($Suite -eq 'hooks') {
    $projects += @(Get-Item "$repo\plugins\examples\Boulder.Example.AdvancedHook\Boulder.Example.AdvancedHook.csproj")
    $projects += @(Get-ChildItem "$repo\tests\Boulder.HookLab" -Recurse -Filter *.csproj -ErrorAction SilentlyContinue)
}
foreach ($project in $projects) {
    $out = Join-Path $server "plugins\$($project.BaseName)"
    & $dotnet build $project.FullName -c Release "-p:BoulderTerrariaTarget=$Target" -o $out --nologo -v quiet | Select-String ' error'
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $($project.BaseName)" }
    # Host assemblies must come from the server, never from a plugin folder.
    Get-ChildItem $out -Filter *.dll | Where-Object Name -ne "$($project.BaseName).dll" | Remove-Item -Force
}

if ($Suite -eq 'bench') {
    # Built outside plugins\ so the benchmark can load them after taking its baseline.
    foreach ($project in Get-ChildItem "$repo\plugins\examples" -Recurse -Filter *.csproj) {
        $out = Join-Path $server "examples-off\$($project.BaseName)"
        & $dotnet build $project.FullName -c Release "-p:BoulderTerrariaTarget=$Target" -o $out --nologo -v quiet | Select-String ' error'
        if ($LASTEXITCODE -ne 0) { throw "Build failed: $($project.BaseName)" }
        Get-ChildItem $out -Filter *.dll | Where-Object Name -ne "$($project.BaseName).dll" | Remove-Item -Force
    }
}

if ($Suite -in 'examples', 'hooks') {
    $hookData = Join-Path $server 'plugins\data\boulder.example.hook'
    New-Item -ItemType Directory -Force $hookData | Out-Null
    '{ "PeacefulMode": false, "NpcNameSuffix": "[hooked]" }' | Set-Content "$hookData\config.json" -Encoding ascii
}

$bridge = if ($Mode -eq 'bridge') { 'true' } else { 'false' }
@"
{
  "Server": { "Name": "Boulder Lab", "Port": $Port, "MaxPlayers": 8, "PluginsDirectory": "plugins", "DatabasePath": "data/boulder.db" },
  "Security": { "DefaultGuestGroup": "guest", "RequireLoginToBuild": false },
  "Firewall": { "Enabled": true, "MaxPacketsPerSecond": 600, "AutoKickFlooders": false },
  "Engine": { "TileStorage": { "Provider": "compact", "ValidateOnStartup": true } },
  "WebAdmin": { "Enabled": false },
  "Compat": { "EnableTShockPluginBridge": $bridge, "LegacyPluginsDirectory": "ServerPlugins", "TsapiAssemblyPath": "bin/TerrariaServer.dll" }
}
"@ | Set-Content "$server\boulder.json" -Encoding ascii

$resultFile = Join-Path $ResultsDir "$Suite-$label-$Target.json"
if (Test-Path $resultFile) { Remove-Item $resultFile -Force }
$env:BOULDER_LAB_SUITE = $Suite
$env:BOULDER_LAB_OUT = $resultFile
$env:BOULDER_LAB_PORT = "$Port"
$env:DOTNET_DefaultStackSize = '1000000'

$log = Join-Path $stage 'server.log'
$errorLog = Join-Path $stage 'server.err.log'
$arguments = @("`"$server\Boulder.Server.dll`"", '--config', "`"$server\boulder.json`"", '-savedirectory', "`"$save`"",
    '-world', "`"$save\Lab.wld`"", '-autocreate', '1', '-seed', '424242', '-worldname', 'ApiLab', '-port', "$Port", '-noupnp')
$process = Start-Process $dotnet -ArgumentList $arguments -WorkingDirectory $server -PassThru -NoNewWindow `
    -RedirectStandardOutput $log -RedirectStandardError $errorLog
try {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $finishedAt = $null
    while (-not $process.HasExited -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 1000
        # The bridge may not exit by itself after the suite: give it a grace period once results are written.
        if (-not $finishedAt -and (Select-String -Path $log -Pattern '\[LAB\] SUITE_DONE' -Quiet)) { $finishedAt = Get-Date }
        if ($finishedAt -and ((Get-Date) - $finishedAt).TotalSeconds -gt 45) { break }
    }
}
finally {
    $exitedByItself = $process.HasExited
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -Confirm:$false }
}

if (-not (Test-Path $resultFile)) { throw "No results were written. See $log" }
$rows = Get-Content $resultFile -Raw | ConvertFrom-Json
$failed = @($rows | Where-Object { -not $_.ok })
"[$Suite/$label/$Target] checks=$(@($rows).Count) passed=$(@($rows).Count - $failed.Count) failed=$($failed.Count) cleanExit=$exitedByItself"
$failed | ForEach-Object { "  FAIL $($_.subject) :: $($_.check) :: $(($_.note -split "`n")[0])" }
"log: $log"
