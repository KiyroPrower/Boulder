<#
.SYNOPSIS
    Packages a clean Boulder Terraria 1.4.6.1 (.NET 10) server release archive.

.DESCRIPTION
    Publishes Boulder.Server (Terraria 1.4.6.1 / OTAPI 3.3.15) into a temporary staging folder,
    builds Boulder.WelcomePlugin, copies ONLY Boulder.WelcomePlugin.dll, plugin.json, and CREDITS.md
    into plugins/Boulder.WelcomePlugin/, enforces hard guardrails excluding HappinessRemoval and any
    unapproved plugins, and outputs Boulder-v<Version>-Terraria-1.4.6.1-net10.zip + .sha256.
#>
param(
    [string]$Version = '',
    [string]$OutputDir = 'dist/release'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = Split-Path -Parent $PSScriptRoot

function Resolve-RepoRelativePath {
    param([string]$BaseDir, [string]$InputPath)
    if ([System.IO.Path]::IsPathRooted($InputPath)) {
        return [System.IO.Path]::GetFullPath($InputPath)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $BaseDir $InputPath))
}

function Resolve-DotnetExe {
    if (-not [string]::IsNullOrWhiteSpace($env:LOCALAPPDATA)) {
        $userDotnet = Join-Path (Join-Path (Join-Path $env:LOCALAPPDATA 'Microsoft') 'dotnet') 'dotnet.exe'
        if (Test-Path $userDotnet) {
            $dotnetDir = Split-Path -Parent $userDotnet
            $env:DOTNET_ROOT = $dotnetDir
            $env:PATH = "$dotnetDir;$env:PATH"
            return $userDotnet
        }
    }
    return 'dotnet'
}

function Get-RepoVersion {
    param([string]$PropsPath)
    if (-not (Test-Path $PropsPath)) {
        throw "Directory.Build.props not found at '$PropsPath'."
    }
    [xml]$propsXml = Get-Content -Path $PropsPath -Raw -Encoding UTF8
    $verNode = $propsXml.SelectSingleNode('/Project/PropertyGroup/Version')
    if (-not $verNode -or [string]::IsNullOrWhiteSpace($verNode.InnerText)) {
        throw "Failed to parse <Version> from '$PropsPath'."
    }
    return $verNode.InnerText.Trim()
}

function New-ZipFromDirectoryNormalized {
    param([string]$SourceDir, [string]$ZipPath)
    $normalizedRoot = [System.IO.Path]::GetFullPath($SourceDir).TrimEnd([System.IO.Path]::DirectorySeparatorChar, [System.IO.Path]::AltDirectorySeparatorChar)
    if (Test-Path $ZipPath) {
        Remove-Item -Path $ZipPath -Force
    }
    $archive = [System.IO.Compression.ZipFile]::Open($ZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        $files = Get-ChildItem -Path $normalizedRoot -Recurse -File | Sort-Object FullName
        foreach ($file in $files) {
            $rel = $file.FullName.Substring($normalizedRoot.Length + 1).Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive,
                $file.FullName,
                $rel,
                [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally {
        $archive.Dispose()
    }
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $Version = Get-RepoVersion -PropsPath (Join-Path $repoRoot 'Directory.Build.props')
}
$Version = $Version.Trim().TrimStart('v', 'V')

$dotnet = Resolve-DotnetExe
$resolvedOutputDir = Resolve-RepoRelativePath -BaseDir $repoRoot -InputPath $OutputDir
New-Item -ItemType Directory -Path $resolvedOutputDir -Force | Out-Null

$stageRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("boulder-release-stage-" + [Guid]::NewGuid().ToString('N'))
$serverStage = Join-Path $stageRoot 'server'
$welcomeTmp = Join-Path $stageRoot 'welcome-tmp'

try {
    New-Item -ItemType Directory -Path $serverStage, $welcomeTmp -Force | Out-Null

    Write-Host "Publishing Boulder.Server v$Version (Terraria 1.4.6.1 / OTAPI 3.3.15 / net10.0)..." -ForegroundColor Cyan
    $serverProj = Join-Path (Join-Path (Join-Path $repoRoot 'src') 'Boulder.Server') 'Boulder.Server.csproj'
    & $dotnet publish $serverProj -c Release -o $serverStage --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet publish failed for '$serverProj'."
    }

    $libStage = Join-Path $serverStage 'lib'
    New-Item -ItemType Directory -Path $libStage -Force | Out-Null
    foreach ($file in Get-ChildItem -Path $serverStage -File) {
        if ($file.Name -eq 'Boulder.Server.dll') {
            continue
        }
        if ($file.Extension -in @('.dll', '.pdb')) {
            Move-Item -Path $file.FullName -Destination (Join-Path $libStage $file.Name) -Force
        }
        elseif ($file.Extension -eq '.xml') {
            Remove-Item -Path $file.FullName -Force
        }
    }

    Write-Host "Building default bundled plugin Boulder.WelcomePlugin..." -ForegroundColor Cyan
    $welcomeProj = Join-Path (Join-Path (Join-Path (Join-Path $repoRoot 'plugins') 'official') 'Boulder.WelcomePlugin') 'Boulder.WelcomePlugin.csproj'
    & $dotnet build $welcomeProj -c Release -o $welcomeTmp --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "dotnet build failed for '$welcomeProj'."
    }

    $pluginsStage = Join-Path $serverStage 'plugins'
    $welcomeDest = Join-Path $pluginsStage 'Boulder.WelcomePlugin'
    New-Item -ItemType Directory -Path $welcomeDest -Force | Out-Null

    $allowedWelcomeFiles = @('Boulder.WelcomePlugin.dll', 'plugin.json', 'CREDITS.md')
    foreach ($fileName in $allowedWelcomeFiles) {
        $srcFile = Join-Path $welcomeTmp $fileName
        if (-not (Test-Path $srcFile)) {
            throw "Expected WelcomePlugin build artifact missing: '$srcFile'."
        }
        Copy-Item -Path $srcFile -Destination (Join-Path $welcomeDest $fileName) -Force
    }

    # Hard guardrail assertions before zipping
    $forbiddenMatches = @(Get-ChildItem -Path $serverStage -Recurse -Force -Filter '*HappinessRemoval*')
    if ($forbiddenMatches.Count -gt 0) {
        $paths = ($forbiddenMatches | ForEach-Object { $_.FullName }) -join ', '
        throw "GUARDRAIL VIOLATION: Forbidden HappinessRemoval file(s) found in server stage: $paths"
    }

    $pluginEntries = @(Get-ChildItem -Path $pluginsStage -Force)
    if ($pluginEntries.Count -ne 1 -or -not $pluginEntries[0].PSIsContainer -or $pluginEntries[0].Name -ne 'Boulder.WelcomePlugin') {
        $foundNames = ($pluginEntries | ForEach-Object { $_.Name }) -join ', '
        throw "GUARDRAIL VIOLATION: '$pluginsStage' must contain ONLY 'Boulder.WelcomePlugin', found: [$foundNames]"
    }

    $welcomeFiles = @(Get-ChildItem -Path $welcomeDest -Force | Sort-Object Name)
    $expectedSorted = @('Boulder.WelcomePlugin.dll', 'CREDITS.md', 'plugin.json')
    $actualNames = @($welcomeFiles | ForEach-Object { $_.Name })
    if (($actualNames -join '|') -ne ($expectedSorted -join '|')) {
        throw "GUARDRAIL VIOLATION: '$welcomeDest' must contain strictly [$($expectedSorted -join ', ')], found: [$($actualNames -join ', ')]"
    }

    $zipName = "Boulder-v$Version-Terraria-1.4.6.1-net10.zip"
    $zipPath = Join-Path $resolvedOutputDir $zipName
    $shaPath = "$zipPath.sha256"

    Write-Host "Creating release archive '$zipPath'..." -ForegroundColor Cyan
    New-ZipFromDirectoryNormalized -SourceDir $serverStage -ZipPath $zipPath

    # Post-zip archive integrity verification
    $verifyArchive = [System.IO.Compression.ZipFile]::OpenRead($zipPath)
    try {
        $entryNames = @($verifyArchive.Entries | ForEach-Object { $_.FullName })
        $badEntries = @($entryNames | Where-Object { $_ -like '*HappinessRemoval*' })
        if ($badEntries.Count -gt 0) {
            throw "ZIP GUARDRAIL VIOLATION: Found HappinessRemoval inside '$zipPath': $($badEntries -join ', ')"
        }
        $pluginZipEntries = @($entryNames | Where-Object { $_ -like 'plugins/*' } | Sort-Object)
        $expectedZipPlugins = @(
            'plugins/Boulder.WelcomePlugin/Boulder.WelcomePlugin.dll',
            'plugins/Boulder.WelcomePlugin/CREDITS.md',
            'plugins/Boulder.WelcomePlugin/plugin.json'
        )
        if (($pluginZipEntries -join '|') -ne ($expectedZipPlugins -join '|')) {
            throw "ZIP GUARDRAIL VIOLATION: Unexpected plugin entries in '$zipPath': [$($pluginZipEntries -join ', ')]"
        }
        $totalEntries = $entryNames.Count
    }
    finally {
        $verifyArchive.Dispose()
    }

    $hash = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    [System.IO.File]::WriteAllText($shaPath, "$hash  $zipName`n", $utf8NoBom)

    $zipBytes = (Get-Item $zipPath).Length
    $zipMb = [Math]::Round($zipBytes / 1MB, 2)
    Write-Host "Release packaged successfully:" -ForegroundColor Green
    Write-Host "  Archive : $zipPath ($zipMb MB, $totalEntries entries)"
    Write-Host "  SHA-256 : $hash ($shaPath)"
    Write-Host "  Plugins : Boulder.WelcomePlugin ONLY (HappinessRemoval excluded)"
}
finally {
    if (Test-Path $stageRoot) {
        Remove-Item -Path $stageRoot -Recurse -Force -ErrorAction SilentlyContinue
    }
}
