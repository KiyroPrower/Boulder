<#
.SYNOPSIS
    Validates Boulder API 2.0 on a real, isolated Terraria dedicated server.

.DESCRIPTION
    Publishes the server for Terraria 1.4.6.1 into %TEMP%, installs the six example plugins and the
    API 2.0 probe, creates a disposable small world, runs the engine checks, connects the minimal
    protocol client, and fails unless the probe reports zero failures.
    Touches nothing outside the stage directory.
#>
param(
    [ValidateSet('1.4.6.1')][string]$Target = '1.4.6.1',
    [int]$Port = 17791,
    [string]$StageDir = "$env:TEMP\Boulder_Api2_Validation",
    [int]$TimeoutSeconds = 420
)

$ErrorActionPreference = 'Stop'
$repo = Split-Path -Parent $PSScriptRoot
$userDotnet = Join-Path $env:LOCALAPPDATA 'Microsoft\dotnet\dotnet.exe'
$dotnet = if (Test-Path $userDotnet) { $env:DOTNET_ROOT = Split-Path -Parent $userDotnet; $userDotnet } else { 'dotnet' }
$release = 329

$stage = Join-Path $StageDir $Target
$server = Join-Path $stage 'server'
$save = Join-Path $stage 'save'
if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }
New-Item -ItemType Directory -Force $server, $save | Out-Null

& $dotnet publish "$repo\src\Boulder.Server\Boulder.Server.csproj" -c Release -o $server --nologo -v quiet
if ($LASTEXITCODE -ne 0) { throw 'Server publish failed.' }

$projects = @(Get-ChildItem "$repo\plugins\examples" -Recurse -Filter *.csproj) +
    @(Get-Item "$repo\tests\Boulder.Api2Probe\Boulder.Api2Probe.csproj")
foreach ($project in $projects) {
    $out = Join-Path $server "plugins\$($project.BaseName)"
    & $dotnet build $project.FullName -c Release -o $out --nologo -v quiet
    if ($LASTEXITCODE -ne 0) { throw "Build failed: $($project.BaseName)" }
    # Host assemblies must come from the server, never from a plugin folder.
    Get-ChildItem $out -Filter *.dll | Where-Object Name -ne "$($project.BaseName).dll" | Remove-Item -Force
}

$hookData = Join-Path $server 'plugins\data\boulder.example.hook'
New-Item -ItemType Directory -Force $hookData | Out-Null
'{ "PeacefulMode": false, "NpcNameSuffix": "[hooked]" }' | Set-Content "$hookData\config.json" -Encoding ascii

@"
{
  "Server": { "Name": "Boulder API2 Validation", "Port": $Port, "MaxPlayers": 8, "PluginsDirectory": "plugins", "DatabasePath": "data/boulder.db" },
  "Security": { "RequireLoginToBuild": false },
  "Engine": { "TileStorage": { "Provider": "compact", "ValidateOnStartup": true } },
  "WebAdmin": { "Enabled": false }
}
"@ | Set-Content "$server\boulder.json" -Encoding ascii

$log = Join-Path $stage 'server.log'
$errorLog = Join-Path $stage 'server.err.log'
$arguments = @("`"$server\Boulder.Server.dll`"", '--config', "`"$server\boulder.json`"", '-savedirectory', "`"$save`"",
    '-world', "`"$save\Api2.wld`"", '-autocreate', '1', '-worldname', 'Api2Validation', '-port', "$Port", '-noupnp')
$env:DOTNET_DefaultStackSize = '1000000'
$process = Start-Process $dotnet -ArgumentList $arguments -WorkingDirectory $server -PassThru -NoNewWindow `
    -RedirectStandardOutput $log -RedirectStandardError $errorLog

$emptyIn = Join-Path $stage 'empty.in'
[System.IO.File]::WriteAllBytes($emptyIn, @())
$pythonCmd = Get-Command python -ErrorAction SilentlyContinue
$pythonExe = if ($pythonCmd) { $pythonCmd.Source } else { 'python' }

try {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    $clientRan = $false
    while (-not $process.HasExited -and (Get-Date) -lt $deadline) {
        Start-Sleep -Milliseconds 1000
        if ($clientRan) { continue }
        $ready = Select-String -Path $log -Pattern 'ENGINE_PHASE_DONE .*spawn=(\d+),(\d+)' | Select-Object -First 1
        if ($ready) {
            $clientRan = $true
            $spawn = $ready.Matches[0].Groups
            $clientArgs = @('-I', "`"$PSScriptRoot\api2_protocol_client.py`"", "$Port", "$release", $spawn[1].Value, $spawn[2].Value)
            $clientProc = Start-Process $pythonExe -ArgumentList $clientArgs -PassThru -NoNewWindow -RedirectStandardInput $emptyIn
            $null = $clientProc.WaitForExit(30000)
        }
    }
    $timedOut = -not $process.HasExited
}
finally {
    if (-not $process.HasExited) { Stop-Process -Id $process.Id -Force -Confirm:$false }
}

Select-String -Path $log -Pattern '\[PROBE\] (FAIL|SUMMARY|BENCH|EVENTS|ENGINE_PHASE_DONE|strike)' | ForEach-Object { $_.Line }
Write-Host "Full log: $log"

$summary = Select-String -Path $log -Pattern '\[PROBE\] SUMMARY passed=(\d+) failed=(\d+)' | Select-Object -First 1
if (-not $summary) { throw "Validation did not finish (timedOut=$timedOut). See $log" }
if ([int]$summary.Matches[0].Groups[2].Value -ne 0) { throw 'API 2.0 validation reported failures.' }
Write-Host "API 2.0 validation PASSED on Terraria $Target ($($summary.Matches[0].Groups[1].Value) checks)."
