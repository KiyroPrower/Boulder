<#
.SYNOPSIS
    Starts an isolated Boulder Native 1.4.6.1 server for manual acceptance with the real Terraria client.

.DESCRIPTION
    Publishes into %TEMP%, installs only the acceptance recorder, and uses a disposable world and port 17777.
    It never touches an existing server installation or your Terraria worlds. Type "/exit" or close the window
    to stop it. See docs/api2/API2_CLIENT_ACCEPTANCE.md for the checklist.
#>
param(
    [int]$Port = 17777,
    [string]$StageDir = "$env:TEMP\Boulder_Api2_Acceptance",
    # Keeps the stage (world and recorded logs) from a previous session.
    [switch]$Keep,
    [switch]$PrepareOnly
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $env:DOTNET_ROOT = Split-Path -Parent $userDotnet; $userDotnet } else { 'dotnet' }
$server = Join-Path $StageDir 'server'
$save = Join-Path $StageDir 'save'

if (-not $Keep -and (Test-Path $StageDir)) {
    $logs = Join-Path $server 'plugins\data\boulder.acceptance'
    if (Test-Path $logs) { throw "A previous session has recorded logs in $logs. Use -Keep, or move them away first." }
    Remove-Item $StageDir -Recurse -Force
}
New-Item -ItemType Directory -Force $server, $save | Out-Null

& $dotnet publish "$repo\src\Boulder.Server\Boulder.Server.csproj" -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $server --nologo -v quiet | Select-String ' error'
if ($LASTEXITCODE -ne 0) { throw 'Server publish failed.' }
$plugin = Join-Path $server 'plugins\Boulder.AcceptanceRecorder'
& $dotnet build "$repo\tests\Boulder.AcceptanceRecorder\Boulder.AcceptanceRecorder.csproj" -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $plugin --nologo -v quiet | Select-String ' error'
if ($LASTEXITCODE -ne 0) { throw 'Recorder build failed.' }
Get-ChildItem $plugin -Filter *.dll | Where-Object Name -ne 'Boulder.AcceptanceRecorder.dll' | Remove-Item -Force

if (-not (Test-Path "$server\boulder.json")) {
    @"
{
  "Server": { "Name": "Boulder API 2.0 Acceptance", "Port": $Port, "MaxPlayers": 8, "PluginsDirectory": "plugins", "DatabasePath": "data/boulder.db" },
  "Security": { "DefaultGuestGroup": "guest", "RequireLoginToBuild": false },
  "Engine": { "TileStorage": { "Provider": "compact", "ValidateOnStartup": true } },
  "WebAdmin": { "Enabled": false },
  "Compat": { "EnableTShockPluginBridge": false }
}
"@ | Set-Content "$server\boulder.json" -Encoding ascii
}

Write-Host "Connect the Terraria client to 127.0.0.1 port $Port."
Write-Host "Event log folder: $server\plugins\data\boulder.acceptance"
if ($PrepareOnly) { return }

$env:DOTNET_DefaultStackSize = '1000000'
$arguments = @("$server\Boulder.Server.dll", '--config', "$server\boulder.json", '-savedirectory', $save,
    '-world', "$save\Acceptance.wld", '-port', "$Port", '-noupnp')
if (-not (Test-Path "$save\Acceptance.wld")) { $arguments += @('-autocreate', '1', '-seed', '424242', '-worldname', 'Acceptance') }
Push-Location $server
try { & $dotnet @arguments } finally { Pop-Location }
