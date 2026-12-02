<#
.SYNOPSIS
    Starts an isolated Boulder Native 1.4.6.1 server for manual acceptance with the real Terraria client.

.DESCRIPTION
    Publishes into %TEMP%, installs the acceptance recorder (and optionally the 6 API 2.0 examples), and uses
    a disposable world and port 17777. Hard path guardrails prevent touching Desktop\TShock, Steam Terraria,
    or Documents\My Games\Terraria. Type "/stop" or "/exit" to stop. See docs/api2/API2_CLIENT_ACCEPTANCE.md.
#>
param(
    [int]$Port = 17777,
    [string]$StageDir = "$env:TEMP\Boulder_Api2_Acceptance",
    # Keeps the stage (world and recorded logs) from a previous session.
    [switch]$Keep,
    # Optionally install the six API 2.0 example plugins alongside the AcceptanceRecorder.
    [switch]$IncludeExamples,
    [switch]$PrepareOnly
)

$ErrorActionPreference = 'Stop'

# Hard safety guardrails against touching production server, Steam, or user worlds
$resolvedStage = [System.IO.Path]::GetFullPath($StageDir)
foreach ($forbidden in @('Desktop\TShock', 'My Games\Terraria', 'steamapps\common\Terraria')) {
    if ($resolvedStage -like "*$forbidden*") {
        throw "Refusing to stage acceptance server inside protected path '$resolvedStage' (matched '$forbidden')."
    }
}

$repo = Split-Path -Parent $PSScriptRoot
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $env:DOTNET_ROOT = Split-Path -Parent $userDotnet; $userDotnet } else { 'dotnet' }
$server = Join-Path $resolvedStage 'server'
$save = Join-Path $resolvedStage 'save'

if (-not $Keep -and (Test-Path $resolvedStage)) {
    $logs = Join-Path $server 'plugins\data\boulder.acceptance'
    if (Test-Path $logs) { throw "A previous session has recorded logs in $logs. Use -Keep, or move them away first." }
    Remove-Item $resolvedStage -Recurse -Force
}
New-Item -ItemType Directory -Force $server, $save | Out-Null

& $dotnet publish "$repo\src\Boulder.Server\Boulder.Server.csproj" -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $server --nologo -v quiet | Select-String ' error'
if ($LASTEXITCODE -ne 0) { throw 'Server publish failed.' }

$projects = @(Get-Item "$repo\tests\Boulder.AcceptanceRecorder\Boulder.AcceptanceRecorder.csproj")
if ($IncludeExamples) {
    $projects += @(Get-ChildItem "$repo\plugins\examples" -Recurse -Filter *.csproj)
}

foreach ($proj in $projects) {
    $pluginDir = Join-Path $server "plugins\$($proj.BaseName)"
    & $dotnet build $proj.FullName -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $pluginDir --nologo -v quiet | Select-String ' error'
    if ($LASTEXITCODE -ne 0) { throw "Plugin build failed: $($proj.BaseName)" }
    Get-ChildItem $pluginDir -Filter *.dll | Where-Object Name -ne "$($proj.BaseName).dll" | Remove-Item -Force
}

if (-not (Test-Path "$server\boulder.json")) {
    @"
{
  "Server": { "Name": "Boulder API 2.0 Acceptance (1.4.6.1 Native)", "Port": $Port, "MaxPlayers": 8, "PluginsDirectory": "plugins", "DatabasePath": "data/boulder.db" },
  "Security": { "DefaultGuestGroup": "guest", "RequireLoginToBuild": false },
  "Engine": { "TileStorage": { "Provider": "compact", "ValidateOnStartup": true } },
  "WebAdmin": { "Enabled": false },
  "Compat": { "EnableTShockPluginBridge": false }
}
"@ | Set-Content "$server\boulder.json" -Encoding ascii
}

Write-Host "================================================================="
Write-Host "  Boulder API 2.0 Graphical Client Acceptance (1.4.6.1 Native)"
Write-Host "  Connect Terraria 1.4.6.1 (Protocol 329) to 127.0.0.1:$Port"
Write-Host "  Logs & /accept report: $server\plugins\data\boulder.acceptance"
Write-Host "  Checklist: docs\api2\API2_CLIENT_ACCEPTANCE.md"
Write-Host "================================================================="
if ($PrepareOnly) { return }

$env:DOTNET_DefaultStackSize = '1000000'
$arguments = @("$server\Boulder.Server.dll", '--config', "$server\boulder.json", '-savedirectory', $save,
    '-world', "$save\Acceptance.wld", '-port', "$Port", '-noupnp')
if (-not (Test-Path "$save\Acceptance.wld")) { $arguments += @('-autocreate', '1', '-seed', '424242', '-worldname', 'Acceptance') }
Push-Location $server
try { & $dotnet @arguments } finally { Pop-Location }
