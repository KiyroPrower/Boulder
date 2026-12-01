<#
.SYNOPSIS
    Launches an isolated Boulder v0.5.0-rc3 (Terraria 1.4.6.1 / Protocol 329 / OTAPI 3.3.15 /
    CompactTileStorage) server on port 17777 using a disposable world in %TEMP% with
    Boulder.IntegrationProbe enabled and full session log capture for manual vanilla Terraria
    1.4.6.1 client acceptance testing.

.DESCRIPTION
    Safety guarantees:
    - Uses ONLY a disposable world under %TEMP%\Boulder_1461_Acceptance\save
    - Uses isolated port 17777 (never conflicts with default 7777 servers)
    - NEVER modifies the Steam Terraria installation
    - NEVER reads or modifies user worlds in Documents\My Games\Terraria\Worlds
    - NEVER modifies C:\Users\Casa\Desktop\TShock
    - Preserves complete timestamped console & IntegrationProbe logs
    - Supports clean graceful shutdown via in-game/console /stop or REST API fallback on exit
#>
param(
    [int]$Port = 17777,
    [int]$WebAdminPort = 17878,
    [ValidateSet('compact', 'default')]
    [string]$TileProvider = 'compact',
    [ValidateSet(1, 2, 3)]
    [int]$WorldSize = 1,
    [string]$StageDir = "$env:TEMP\Boulder_1461_Acceptance",
    [switch]$FreshWorld
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot

# Guardrail: refuse to point StageDir at Steam, user Terraria Worlds, or Desktop\TShock
$resolvedStage = [System.IO.Path]::GetFullPath($StageDir)
$forbiddenRoots = @(
    (Join-Path ([Environment]::GetFolderPath('MyDocuments')) 'My Games\Terraria'),
    'C:\Program Files (x86)\Steam\steamapps\common\Terraria',
    'C:\Users\Casa\Desktop\TShock'
)
foreach ($fRoot in $forbiddenRoots) {
    $normForbidden = [System.IO.Path]::GetFullPath($fRoot).TrimEnd('\')
    if ($resolvedStage.StartsWith($normForbidden, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Refusing unsafe StageDir '$resolvedStage' (overlaps protected path '$normForbidden')."
    }
}

# Prefer user-local .NET 10.0.15 if installed, otherwise PATH dotnet
$userLocalDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnetExe = if (Test-Path $userLocalDotnet) { $userLocalDotnet } else { 'dotnet' }
if (Test-Path $userLocalDotnet) { $env:DOTNET_ROOT = Split-Path -Parent $userLocalDotnet }

$serverDir = Join-Path $resolvedStage 'server'
$saveDir = Join-Path $resolvedStage 'save'
$logsDir = Join-Path $resolvedStage 'logs'
New-Item -ItemType Directory -Path $serverDir, $saveDir, $logsDir -Force | Out-Null

$worldPath = Join-Path $saveDir 'AcceptanceWorld_1461.wld'
if ($FreshWorld -and (Test-Path $worldPath)) {
    Remove-Item "$saveDir\AcceptanceWorld_1461*" -Force
}

Write-Host "=== Publishing Boulder v0.5.0-rc3 (Terraria 1.4.6.1 / Protocol 329 / OTAPI 3.3.15) ===" -ForegroundColor Cyan
& $dotnetExe publish "$repoRoot\src\Boulder.Server\Boulder.Server.csproj" -c Release -p:BoulderTerrariaTarget=1.4.6.1 -o $serverDir --nologo
if ($LASTEXITCODE -ne 0) { throw "Failed to publish Boulder.Server (1.4.6.1)." }

& $dotnetExe build "$repoRoot\plugins\Boulder.IntegrationProbe\Boulder.IntegrationProbe.csproj" -c Release --nologo | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Failed to build Boulder.IntegrationProbe." }
$probeDir = Join-Path $serverDir 'plugins\Boulder.IntegrationProbe'
New-Item -ItemType Directory -Path $probeDir -Force | Out-Null
Copy-Item "$repoRoot\plugins\Boulder.IntegrationProbe\bin\Release\net10.0\Boulder.IntegrationProbe.dll" $probeDir -Force
Copy-Item "$repoRoot\plugins\Boulder.IntegrationProbe\bin\Release\net10.0\plugin.json" $probeDir -Force

$cfgPath = Join-Path $serverDir 'boulder.json'
$token = 'boulder-1461-acceptance'
@"
{
  "Server": {
    "Name": "Boulder v0.5.0-rc3 Acceptance (Terraria 1.4.6.1 / Proto 329)",
    "Port": $Port,
    "MaxPlayers": 16,
    "Password": "",
    "WorldPath": "",
    "PluginsDirectory": "plugins",
    "DatabasePath": "data/boulder.db",
    "CommandPrefix": "/",
    "Motd": "Boulder v0.5.0-rc3 | Terraria 1.4.6.1 (Protocol 329) | TileStorage: $TileProvider | Run /probe status",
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

$stamp = Get-Date -Format 'yyyyMMdd_HHmmss'
$logPath = Join-Path $logsDir "acceptance_${stamp}.log"
$worldAction = if (Test-Path $worldPath) { 'RELOAD EXISTING DISPOSABLE WORLD' } else { "GENERATE NEW DISPOSABLE WORLD (size=$WorldSize)" }

Write-Host ""
Write-Host "========================================================================" -ForegroundColor Green
Write-Host "  BOULDER v0.5.0-rc3 — VANILLA TERRARIA 1.4.6.1 ACCEPTANCE KIT" -ForegroundColor Green
Write-Host "========================================================================" -ForegroundColor Green
Write-Host "  Terraria Target:  v1.4.6.1 (Protocol 329 / OTAPI.Upcoming 3.3.15)"
Write-Host "  Runtime:          $dotnetExe"
Write-Host "  Connect IP:       127.0.0.1:$Port"
Write-Host "  Web Admin UI:     http://127.0.0.1:$WebAdminPort  (Token: $token)"
Write-Host "  Tile Storage:     $TileProvider (ValidateOnStartup=true)"
Write-Host "  World Mode:       $worldAction"
Write-Host "  Disposable World: $worldPath"
Write-Host "  Preserved Log:    $logPath"
Write-Host "  Checklist Doc:    $repoRoot\VANILLA_CLIENT_ACCEPTANCE.md"
Write-Host "========================================================================" -ForegroundColor Green
Write-Host "  Safe Shutdown:    Type /save then /stop in this console (or POST /api/v1/command)." -ForegroundColor Yellow
Write-Host "  In-game Probes:   /probe status | /probe tiletest | /probe mutate heal | /tps" -ForegroundColor Cyan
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

# Write session header directly into the preserved log file before server output
@"
=== Boulder v0.5.0-rc3 Vanilla Acceptance Session ===
Timestamp:  $(Get-Date -Format 'O')
Protocol:   Terraria v1.4.6.1 (Protocol 329 / OTAPI 3.3.15)
Endpoint:   127.0.0.1:$Port (WebAdmin 127.0.0.1:$WebAdminPort)
TileStore:  $TileProvider
WorldPath:  $worldPath ($worldAction)
=====================================================
"@ | Set-Content -Path $logPath -Encoding utf8

$env:DOTNET_DefaultStackSize = '400000'
Push-Location $serverDir
try {
    & $dotnetExe @launchArgs 2>&1 | Tee-Object -FilePath $logPath -Append
    $exitCode = $LASTEXITCODE
    Add-Content -Path $logPath -Value "`n=== Session exited cleanly with ExitCode=$exitCode at $(Get-Date -Format 'O') ==="
    Write-Host "`nSession ended (ExitCode=$exitCode). Full log preserved at: $logPath" -ForegroundColor Green
}
finally {
    # Safety fallback: if interrupted via Ctrl+C while server is still alive, request graceful /stop via WebAdmin
    try {
        Invoke-RestMethod -Method POST -Uri "http://127.0.0.1:$WebAdminPort/api/v1/command" `
            -Headers @{ Authorization = "Bearer $token" } `
            -Body '{"command":"/stop AcceptanceScriptExit"}' `
            -ContentType 'application/json' -TimeoutSec 3 | Out-Null
    } catch { }
    Pop-Location
}
