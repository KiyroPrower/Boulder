<#
.SYNOPSIS
    Launches an isolated Boulder v0.5.0-rc2 (Terraria 1.4.6.1 / OTAPI 3.3.15 / CompactTileStorage)
    server on a disposable world in %TEMP% with Boulder.IntegrationProbe enabled and full session
    log capture for manual vanilla Terraria 1.4.6.1 client acceptance testing.

.DESCRIPTION
    - Does NOT modify C:\Users\Casa\Desktop\TShock
    - Does NOT modify user worlds in Documents\My Games\Terraria\Worlds
    - Stages a clean disposable world in %TEMP%\Boulder_1461_Acceptance
    - Captures console + IntegrationProbe event logs into a timestamped log file
#>
param(
    [int]$Port = 7777,
    [int]$WebAdminPort = 7878,
    [ValidateSet('compact', 'default')]
    [string]$TileProvider = 'compact',
    [ValidateSet(1, 2, 3)]
    [int]$WorldSize = 1,
    [string]$StageDir = "$env:TEMP\Boulder_1461_Acceptance"
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

# Prefer user-local .NET 10.0.15 if installed, otherwise PATH dotnet
$userLocalDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnetExe = if (Test-Path $userLocalDotnet) { $userLocalDotnet } else { 'dotnet' }
if (Test-Path $userLocalDotnet) { $env:DOTNET_ROOT = Split-Path -Parent $userLocalDotnet }

$serverDir = Join-Path $StageDir 'server'
$saveDir = Join-Path $StageDir 'save'
$logsDir = Join-Path $StageDir 'logs'
New-Item -ItemType Directory -Path $serverDir, $saveDir, $logsDir -Force | Out-Null

Write-Host "=== Publishing Boulder v0.5.0-rc2 (Terraria 1.4.6.1 / OTAPI 3.3.15) ===" -ForegroundColor Cyan
& $dotnetExe publish "$repoRoot\src\Boulder.Server\Boulder.Server.csproj" -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $serverDir --nologo
if ($LASTEXITCODE -ne 0) { throw "Failed to publish Boulder.Server (1.4.6.1)." }

& $dotnetExe build "$repoRoot\plugins\Boulder.IntegrationProbe\Boulder.IntegrationProbe.csproj" -c Release --nologo | Out-Null
$probeDir = Join-Path $serverDir 'plugins\Boulder.IntegrationProbe'
New-Item -ItemType Directory -Path $probeDir -Force | Out-Null
Copy-Item "$repoRoot\plugins\Boulder.IntegrationProbe\bin\Release\net10.0\Boulder.IntegrationProbe.dll" $probeDir -Force
Copy-Item "$repoRoot\plugins\Boulder.IntegrationProbe\bin\Release\net10.0\plugin.json" $probeDir -Force

$cfgPath = Join-Path $serverDir 'boulder.json'
$token = 'boulder-1461-acceptance'
@"
{
  "Server": {
    "Name": "Boulder v0.5.0-rc2 Acceptance (1.4.6.1)",
    "Port": $Port,
    "MaxPlayers": 16,
    "Password": "",
    "WorldPath": "",
    "PluginsDirectory": "plugins",
    "DatabasePath": "data/boulder.db",
    "CommandPrefix": "/",
    "Motd": "Boulder v0.5.0-rc2 (Terraria 1.4.6.1 | TileStorage: $TileProvider) — Run /probe status",
    "SlowHandlerWarningMs": 10.0
  },
  "Security": {
    "DefaultGuestGroup": "guest",
    "DefaultRegisteredGroup": "member",
    "RequireLoginToBuild": false,
    "MinPasswordLength": 6
  },
  "Firewall": { "Enabled": true },
  "Engine": {
    "TileStorage": {
      "Provider": "$TileProvider",
      "ValidateOnStartup": true
    }
  },
  "WebAdmin": {
    "Enabled": true,
    "BindHost": "127.0.0.1",
    "Port": $WebAdminPort,
    "ApiToken": "$token"
  },
  "Compat": {
    "EnableTShockPluginBridge": false
  }
}
"@ | Set-Content -Path $cfgPath -Encoding utf8

$worldPath = Join-Path $saveDir 'AcceptanceWorld_1461.wld'
$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$logPath = Join-Path $logsDir "acceptance_${stamp}.log"

Write-Host ""
Write-Host "=================================================================" -ForegroundColor Green
Write-Host "  BOULDER v0.5.0-rc2 — VANILLA TERRARIA 1.4.6.1 ACCEPTANCE KIT" -ForegroundColor Green
Write-Host "=================================================================" -ForegroundColor Green
Write-Host "  Runtime:       $dotnetExe"
Write-Host "  Connect IP:    127.0.0.1:$Port  (Terraria 1.4.6.1 / Protocol 329)"
Write-Host "  Web Admin UI:  http://127.0.0.1:$WebAdminPort  (Token: $token)"
Write-Host "  Tile Storage:  $TileProvider"
Write-Host "  Disposable:    $worldPath"
Write-Host "  Session Log:   $logPath"
Write-Host "  Checklist:     $repoRoot\VANILLA_CLIENT_ACCEPTANCE.md"
Write-Host "=================================================================" -ForegroundColor Green
Write-Host "  In-game commands: /probe status | /probe tiletest | /probe mutate heal | /tps | /save | /stop"
Write-Host ""

$launchArgs = @(
    "$serverDir\Boulder.Server.dll",
    "--config", $cfgPath,
    "-savedirectory", $saveDir,
    "-world", $worldPath,
    "-port", "$Port",
    "-maxplayers", "16",
    "-noupnp"
)

if (-not (Test-Path $worldPath)) {
    $launchArgs += @("-autocreate", "$WorldSize", "-worldname", "BoulderAcceptance1461")
}

$env:DOTNET_DefaultStackSize = '400000'
Push-Location $serverDir
try {
    & $dotnetExe @launchArgs 2>&1 | Tee-Object -FilePath $logPath
}
finally {
    Pop-Location
}
