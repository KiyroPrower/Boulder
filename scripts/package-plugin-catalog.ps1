<#
.SYNOPSIS
    Packages all 34 Boulder API 2.0 plugins and generates catalog.json, CATALOG.md, and SHA256SUMS.txt.

.DESCRIPTION
    Discovers all 31 plugins under plugins/catalog/Boulder.Plugin.* plus the 3 first-party plugins
    (plugins/official/Boulder.WelcomePlugin, plugins/Boulder.HappinessRemoval,
    plugins/Boulder.Challenger.WerewolfDash), extracts verified metadata from plugin.json, CREDITS.md,
    .csproj, and .cs [Command(...)] attributes, builds if requested, packages clean 3-file archives
    (<ProjectName>/<ProjectName>.dll, plugin.json, CREDITS.md) into plugins/downloads/, and writes
    plugins/downloads/SHA256SUMS.txt, plugins/catalog.json, and plugins/CATALOG.md.
#>
param(
    [switch]$SkipBuild,
    [string]$DownloadsDir = 'plugins/downloads',
    [string]$CatalogJsonPath = 'plugins/catalog.json',
    [string]$CatalogMdPath = 'plugins/CATALOG.md'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$repoRoot = Split-Path -Parent $PSScriptRoot
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

function Resolve-RepoRelativePath {
    param([string]$BaseDir, [string]$InputPath)
    if ([System.IO.Path]::IsPathRooted($InputPath)) {
        return [System.IO.Path]::GetFullPath($InputPath)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $BaseDir $InputPath))
}

function Get-RelativeUnixPath {
    param([string]$FromDir, [string]$ToPath)
    $fromUri = New-Object System.Uri(([System.IO.Path]::GetFullPath($FromDir).TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar))
    $toUri = New-Object System.Uri([System.IO.Path]::GetFullPath($ToPath))
    return [System.Uri]::UnescapeDataString($fromUri.MakeRelativeUri($toUri).ToString()).Replace('\', '/')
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

function Get-CategoryOrder {
    return @(
        'First-Party Official & Optional',
        'Bosses & Difficulty',
        'Gameplay & Combat',
        'Quality of Life',
        'World & Building',
        'Teleportation & Homes',
        'Admin, Social & Utilities'
    )
}

function Get-PluginCategory {
    param([string]$ProjectName)
    $map = @{
        'Boulder.WelcomePlugin'              = 'First-Party Official & Optional'
        'Boulder.HappinessRemoval'           = 'First-Party Official & Optional'
        'Boulder.Challenger.WerewolfDash'    = 'First-Party Official & Optional'

        'Boulder.Plugin.Challenger'          = 'Bosses & Difficulty'
        'Boulder.Plugin.EnemyPrefixes'       = 'Bosses & Difficulty'
        'Boulder.Plugin.InterlopersMadness'  = 'Bosses & Difficulty'

        'Boulder.Plugin.BottleRefund'        = 'Gameplay & Combat'
        'Boulder.Plugin.CriticalHit'         = 'Gameplay & Combat'
        'Boulder.Plugin.FullHealthRespawn'   = 'Gameplay & Combat'
        'Boulder.Plugin.PermaBuff'           = 'Gameplay & Combat'
        'Boulder.Plugin.PlayerSpeed'         = 'Gameplay & Combat'
        'Boulder.Plugin.RandomFishingLoot'   = 'Gameplay & Combat'
        'Boulder.Plugin.ReFishTask'          = 'Gameplay & Combat'

        'Boulder.Plugin.AutoTeam'            = 'Quality of Life'
        'Boulder.Plugin.GhostView'           = 'Quality of Life'
        'Boulder.Plugin.HerbBloom'           = 'Quality of Life'
        'Boulder.Plugin.RecipesBrowser'      = 'Quality of Life'
        'Boulder.Plugin.SmartQoL'            = 'Quality of Life'
        'Boulder.Plugin.VeinMiner'           = 'Quality of Life'

        'Boulder.Plugin.AdditionalPylons'    = 'World & Building'
        'Boulder.Plugin.BanNpc'              = 'World & Building'
        'Boulder.Plugin.BridgeBuilder'       = 'World & Building'
        'Boulder.Plugin.DailyMerchant'       = 'World & Building'
        'Boulder.Plugin.Sandstorm'           = 'World & Building'
        'Boulder.Plugin.TownNPCHomes'        = 'World & Building'

        'Boulder.Plugin.Back'                = 'Teleportation & Homes'
        'Boulder.Plugin.BedSet'              = 'Teleportation & Homes'
        'Boulder.Plugin.DwTP'                = 'Teleportation & Homes'
        'Boulder.Plugin.MapTp'               = 'Teleportation & Homes'

        'Boulder.Plugin.EssentialsPlus'      = 'Admin, Social & Utilities'
        'Boulder.Plugin.HelpPlus'            = 'Admin, Social & Utilities'
        'Boulder.Plugin.ItemDecoration'      = 'Admin, Social & Utilities'
        'Boulder.Plugin.ListPlugins'         = 'Admin, Social & Utilities'
        'Boulder.Plugin.ShowArmors'          = 'Admin, Social & Utilities'
    }
    if (-not $map.ContainsKey($ProjectName)) {
        return 'Community & Custom'
    }
    return $map[$ProjectName]
}

function Split-AuthorsOutsideParens {
    param([string]$Text)
    $list = New-Object System.Collections.Generic.List[string]
    $sb = New-Object System.Text.StringBuilder
    $depth = 0
    foreach ($ch in $Text.ToCharArray()) {
        if ($ch -eq '(') { $depth++ }
        elseif ($ch -eq ')' -and $depth -gt 0) { $depth-- }

        if ($ch -eq ',' -and $depth -eq 0) {
            $item = $sb.ToString().Trim()
            if ($item) { $list.Add($item) }
            $sb.Clear() | Out-Null
        }
        else {
            $sb.Append($ch) | Out-Null
        }
    }
    $tail = $sb.ToString().Trim()
    if ($tail) { $list.Add($tail) }
    return ,$list.ToArray()
}

function Format-MarkdownLinksToPlain {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return '' }
    $clean = [regex]::Replace($Text, '\[([^\]]+)\]\(([^)]+)\)', '$2')
    $clean = $clean.Replace('`', '').Trim()
    return $clean
}

function Parse-CreditsFile {
    param([string]$CreditsPath)
    if (-not (Test-Path $CreditsPath)) {
        throw "CREDITS.md missing at '$CreditsPath'."
    }
    $lines = [System.IO.File]::ReadAllLines($CreditsPath, [System.Text.Encoding]::UTF8)

    $section = ''
    $authorsRaw = ''
    $repos = New-Object System.Collections.Generic.List[string]
    $licenseRaw = ''
    $modifications = New-Object System.Collections.Generic.List[string]
    $inRepoSubList = $false

    foreach ($line in $lines) {
        if ($line -match '^##\s+(.+)$') {
            $section = $Matches[1].Trim()
            $inRepoSubList = $false
            continue
        }

        if ($section -eq 'Original Work') {
            if ($inRepoSubList -and $line -match '^\s{2,}-\s+(.+)$') {
                $repos.Add((Format-MarkdownLinksToPlain $Matches[1]))
                continue
            }
            if ($line -match '^-\s+\*\*') {
                $inRepoSubList = $false
            }

            if ($line -match '^-\s+\*\*Original\s+(?:Author|Authors|Creator|Creator\(s\)):?\*\*:?\s*(.+)$') {
                $authorsRaw = $Matches[1].Trim()
            }
            elseif ($line -match '^-\s+\*\*(?:Original\s+(?:Repository|Repositories|Upstream(?:\s+Repository)?|Source)|Upstream\s+(?:Repository|Repositories|Collection)|Maintained\s+Upstream\s+Mirror|Community\s+Fork\s+Repository):?\*\*:?\s*(.*)$') {
                $val = $Matches[1].Trim()
                if ([string]::IsNullOrWhiteSpace($val)) {
                    $inRepoSubList = $true
                }
                else {
                    $repos.Add((Format-MarkdownLinksToPlain $val))
                }
            }
            elseif ($line -match '^-\s+\*\*(?:Upstream\s+)?License:?\*\*:?\s*(.+)$') {
                $licenseRaw = $Matches[1].Trim()
            }
        }
        elseif ($section -match '^Boulder API 2\.0') {
            if ($line -match '^-\s+(.+)$') {
                $modifications.Add($Matches[1].Trim())
            }
            elseif ($line -match '^\s{2,}-\s+(.+)$' -and $modifications.Count -gt 0) {
                $idx = $modifications.Count - 1
                $modifications[$idx] = "$($modifications[$idx]) $($Matches[1].Trim())"
            }
        }
    }

    if ([string]::IsNullOrWhiteSpace($authorsRaw)) {
        throw "Could not parse Original Authors from '$CreditsPath'."
    }
    $authorsClean = $authorsRaw.Replace('`', '').Trim()
    $authorsList = Split-AuthorsOutsideParens -Text $authorsClean

    $repoString = if ($repos.Count -gt 0) {
        ($repos | Select-Object -Unique) -join '; '
    }
    elseif ($authorsClean -match 'local custom plugin') {
        $authorsClean
    }
    else {
        throw "Could not parse Original Repository from '$CreditsPath'."
    }

    $licenseString = if ($licenseRaw -match '^First-party Boulder') {
        'First-Party Boulder (see CREDITS.md and docs/architecture/LICENSES.md)'
    }
    elseif ($licenseRaw -match 'GPL-3\.0') {
        'GPL-3.0'
    }
    elseif (-not [string]::IsNullOrWhiteSpace($licenseRaw)) {
        $licenseRaw.Replace('`', '').Trim()
    }
    elseif ($authorsClean -match 'local custom plugin') {
        'Local Custom (Casa; see CREDITS.md and docs/architecture/LICENSES.md)'
    }
    else {
        throw "Could not parse License from '$CreditsPath'."
    }

    if ($modifications.Count -eq 0) {
        throw "Could not parse Boulder API 2.0 modifications from '$CreditsPath'."
    }

    return [ordered]@{
        originalAuthors    = @($authorsList)
        originalRepository = $repoString
        originalLicense    = $licenseString
        forkModifications  = @($modifications.ToArray())
        rawRepoLines       = @($repos.ToArray())
    }
}

function Parse-PluginCodeMetadata {
    param([string]$PluginDir)

    $csFiles = @(Get-ChildItem -Path $PluginDir -Recurse -Filter '*.cs' | Where-Object {
        $_.FullName -notmatch '([\\/])(bin|obj)\1'
    } | Sort-Object FullName)

    $constMap = @{}
    $hasPermSet = New-Object System.Collections.Generic.HashSet[string]([System.StringComparer]::Ordinal)
    $allSource = New-Object System.Text.StringBuilder

    foreach ($csf in $csFiles) {
        $txt = [System.IO.File]::ReadAllText($csf.FullName, [System.Text.Encoding]::UTF8)
        $allSource.AppendLine($txt) | Out-Null

        # Capture class-scoped and local string constants
        $currentType = ''
        foreach ($line in ($txt -split "`r?`n")) {
            if ($line -match '\b(?:class|struct)\s+([A-Za-z0-9_]+)') {
                $currentType = $Matches[1]
            }
            if ($line -match '\bconst\s+string\s+([A-Za-z0-9_]+)\s*=\s*"([^"]+)"') {
                $cName = $Matches[1]
                $cVal = $Matches[2]
                $constMap[$cName] = $cVal
                if ($currentType) {
                    $constMap["$currentType.$cName"] = $cVal
                }
            }
        }

        foreach ($m in [regex]::Matches($txt, 'HasPermission\s*\(\s*"([^"]+)"')) {
            $hasPermSet.Add($m.Groups[1].Value) | Out-Null
        }
    }

    $commands = New-Object System.Collections.Generic.List[object]
    foreach ($csf in $csFiles) {
        $txt = [System.IO.File]::ReadAllText($csf.FullName, [System.Text.Encoding]::UTF8)
        $searchIdx = 0
        while ($true) {
            $pos = $txt.IndexOf('[Command(', $searchIdx, [System.StringComparison]::Ordinal)
            if ($pos -lt 0) { break }

            $i = $pos + 9
            $depth = 1
            $inStr = $false
            $escape = $false
            while ($i -lt $txt.Length -and $depth -gt 0) {
                $ch = $txt[$i]
                if ($inStr) {
                    if ($escape) { $escape = $false }
                    elseif ($ch -eq '\') { $escape = $true }
                    elseif ($ch -eq '"') { $inStr = $false }
                }
                else {
                    if ($ch -eq '"') { $inStr = $true }
                    elseif ($ch -eq '(') { $depth++ }
                    elseif ($ch -eq ')') { $depth-- }
                }
                $i++
            }

            $body = $txt.Substring($pos + 9, ($i - 1) - ($pos + 9)).Trim()
            $norm = [regex]::Replace($body, '\s+', ' ')

            $cmdName = ''
            if ($norm -match '^"([^"]+)"') {
                $cmdName = $Matches[1]
            }

            $aliases = New-Object System.Collections.Generic.List[string]
            if ($norm -match 'Aliases\s*=\s*(?:new(?:\s+string)?\s*\[\]\s*\{([^}]+)\}|\[([^\]]+)\])') {
                $rawAliases = if ($Matches[1]) { $Matches[1] } else { $Matches[2] }
                foreach ($am in [regex]::Matches($rawAliases, '"([^"]+)"')) {
                    $aliases.Add($am.Groups[1].Value)
                }
            }

            $perm = $null
            if ($norm -match 'Permission\s*=\s*"([^"]+)"') {
                $perm = $Matches[1]
            }
            elseif ($norm -match 'Permission\s*=\s*([A-Za-z0-9_.]+)') {
                $sym = $Matches[1]
                $perm = if ($constMap.ContainsKey($sym)) { $constMap[$sym] } else { $sym }
            }

            $desc = $null
            if ($norm -match 'Description\s*=\s*"((?:[^"\\]|\\.)*)"') {
                $desc = $Matches[1].Replace('\"', '"')
            }

            $usage = $null
            if ($norm -match 'Usage\s*=\s*"((?:[^"\\]|\\.)*)"') {
                $usage = $Matches[1].Replace('\"', '"')
            }

            $cmdObj = [ordered]@{
                name        = $cmdName
                aliases     = @($aliases.ToArray())
                permission  = $perm
                description = $desc
                usage       = $usage
            }
            $commands.Add($cmdObj)
            $searchIdx = $i
        }
    }

    return [ordered]@{
        commands        = @($commands.ToArray())
        codePermissions = @($hasPermSet | Sort-Object)
        combinedSource  = $allSource.ToString()
    }
}

function Get-PluginCapabilities {
    param(
        [string]$CsprojText,
        [string[]]$RequiredCapabilities,
        [string]$CombinedSource
    )
    $caps = New-Object System.Collections.Generic.List[string]

    $usesHooking = ($CsprojText -match '<BoulderUseHooking>true</BoulderUseHooking>') -or
                   ($CsprojText -match 'MonoMod\.RuntimeDetour') -or
                   ($RequiredCapabilities -contains 'hooking.monomod-detour')
    $usesEngine = ($CsprojText -match '<BoulderUseEngineApi>true</BoulderUseEngineApi>') -or
                  ($CsprojText -match 'Boulder\.Engine\.Api\.csproj')
    $usesProtocol = ($CsprojText -match 'Boulder\.Protocol\.csproj')

    if ($usesHooking) {
        $caps.Add('Layer 3: Boulder.Sdk + IBoulderEngineAccess + IHookManager (MonoMod detours)')
    }
    elseif ($usesEngine) {
        $caps.Add('Layer 2: Boulder.Sdk + IBoulderEngineAccess')
    }
    elseif ($usesProtocol) {
        $caps.Add('Layer 1 + Protocol: Boulder.Sdk + Boulder.Protocol')
    }
    else {
        $caps.Add('Layer 1: Pure Boulder.Sdk')
    }

    foreach ($rc in $RequiredCapabilities) {
        if (-not [string]::IsNullOrWhiteSpace($rc)) {
            $caps.Add($rc)
        }
    }

    if ($CombinedSource -match '\bPacketService\b|\bUsePacketMiddleware\b|\bRegisterFilter\b') {
        $caps.Add('packets.filter')
    }
    if ($CombinedSource -match '\.Storage\.|\bIPluginStorage\b') {
        $caps.Add('storage.sqlite-kv')
    }
    if ($CombinedSource -match '\.Regions\.|\bIRegionService\b') {
        $caps.Add('regions')
    }
    if ($CombinedSource -match '\bExposeService\s*<') {
        $caps.Add('services.shared')
    }
    if ($CombinedSource -match '\bGameplayRules\b') {
        $caps.Add('gameplay.rules')
    }

    return ,@($caps | Select-Object -Unique)
}

function New-PluginArchive {
    param(
        [string]$ProjectName,
        [string]$DllPath,
        [string]$ManifestPath,
        [string]$CreditsPath,
        [string]$ZipPath
    )
    if (Test-Path $ZipPath) {
        Remove-Item -Path $ZipPath -Force
    }

    $archive = [System.IO.Compression.ZipFile]::Open($ZipPath, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $DllPath, "$ProjectName/$ProjectName.dll", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $ManifestPath, "$ProjectName/plugin.json", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $CreditsPath, "$ProjectName/CREDITS.md", [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
    finally {
        $archive.Dispose()
    }

    # Strict 3-entry verification
    $verify = [System.IO.Compression.ZipFile]::OpenRead($ZipPath)
    try {
        $actual = @($verify.Entries | ForEach-Object { $_.FullName } | Sort-Object)
        $expected = @("$ProjectName/$ProjectName.dll", "$ProjectName/CREDITS.md", "$ProjectName/plugin.json") | Sort-Object
        if ($actual.Count -ne 3 -or (($actual -join '|') -ne ($expected -join '|'))) {
            throw "ARCHIVE VERIFICATION FAILED for '$ZipPath': expected [$($expected -join ', ')], found [$($actual -join ', ')]"
        }
    }
    finally {
        $verify.Dispose()
    }
}

function Escape-MdCell {
    param([string]$Text)
    if ([string]::IsNullOrWhiteSpace($Text)) { return [string][char]0x2014 }
    return $Text.Replace('|', '\|').Replace("`r", '').Replace("`n", ' ')
}

function Unescape-NonAsciiJson {
    param([string]$Json)
    return [regex]::Replace($Json, '\\u([0-9a-fA-F]{4})', {
        param($m)
        $code = [Convert]::ToInt32($m.Groups[1].Value, 16)
        if ($code -ge 128 -or $code -in 0x26, 0x27, 0x3C, 0x3E) { return [char]$code }
        return $m.Value
    })
}

# ---- Discover all 34 plugins ----
$pluginDirs = New-Object System.Collections.Generic.List[object]

$firstPartySpecs = @(
    @{ Path = (Join-Path (Join-Path (Join-Path $repoRoot 'plugins') 'official') 'Boulder.WelcomePlugin'); Kind = 'first-party-default'; Bundled = $true },
    @{ Path = (Join-Path (Join-Path $repoRoot 'plugins') 'Boulder.HappinessRemoval'); Kind = 'first-party-optional'; Bundled = $false },
    @{ Path = (Join-Path (Join-Path $repoRoot 'plugins') 'Boulder.Challenger.WerewolfDash'); Kind = 'first-party-optional-extension'; Bundled = $false }
)
foreach ($spec in $firstPartySpecs) {
    if (-not (Test-Path $spec.Path)) { throw "Missing expected first-party plugin directory: '$($spec.Path)'" }
    $pluginDirs.Add($spec)
}

$catalogRoot = Join-Path (Join-Path $repoRoot 'plugins') 'catalog'
$catalogSubDirs = @(Get-ChildItem -Path $catalogRoot -Directory | Where-Object { @(Get-ChildItem -Path $_.FullName -Filter '*.csproj' -File).Count -gt 0 } | Sort-Object Name)
foreach ($d in $catalogSubDirs) {
    $pluginDirs.Add(@{ Path = $d.FullName; Kind = 'catalog-port'; Bundled = $false })
}

if ($pluginDirs.Count -lt 34) {
    throw "Expected at least 34 total plugins (3 first-party + 31 catalog), discovered $($pluginDirs.Count)."
}

$resolvedDownloadsDir = Resolve-RepoRelativePath -BaseDir $repoRoot -InputPath $DownloadsDir
$resolvedCatalogJsonPath = Resolve-RepoRelativePath -BaseDir $repoRoot -InputPath $CatalogJsonPath
$resolvedCatalogMdPath = Resolve-RepoRelativePath -BaseDir $repoRoot -InputPath $CatalogMdPath

New-Item -ItemType Directory -Path $resolvedDownloadsDir -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $resolvedCatalogJsonPath) -Force | Out-Null
New-Item -ItemType Directory -Path (Split-Path -Parent $resolvedCatalogMdPath) -Force | Out-Null

# Clean stale zip files & checksums in DownloadsDir
Get-ChildItem -Path $resolvedDownloadsDir -Filter '*.zip' -File -ErrorAction SilentlyContinue | Remove-Item -Force
$sumsPath = Join-Path $resolvedDownloadsDir 'SHA256SUMS.txt'
if (Test-Path $sumsPath) { Remove-Item -Path $sumsPath -Force }

$dotnet = if (-not $SkipBuild) { Resolve-DotnetExe } else { 'dotnet' }

$entries = New-Object System.Collections.Generic.List[object]
$checksumRows = New-Object System.Collections.Generic.List[object]

foreach ($item in $pluginDirs) {
    $pDir = $item.Path
    $csprojItem = Get-ChildItem -Path $pDir -Filter '*.csproj' -File | Select-Object -First 1
    if (-not $csprojItem) { throw "Missing .csproj in '$pDir'." }
    $projectName = $csprojItem.BaseName

    if (-not $SkipBuild) {
        Write-Host "Building $projectName (Release)..." -ForegroundColor Cyan
        & $dotnet build $csprojItem.FullName -c Release --nologo -v quiet
        if ($LASTEXITCODE -ne 0) { throw "dotnet build failed for '$($csprojItem.FullName)'." }
    }

    $manifestPath = Join-Path $pDir 'plugin.json'
    if (-not (Test-Path $manifestPath)) { throw "Missing plugin.json in '$pDir'." }
    $manifest = [System.IO.File]::ReadAllText($manifestPath, [System.Text.Encoding]::UTF8) | ConvertFrom-Json

    $creditsPath = Join-Path $pDir 'CREDITS.md'
    $credits = Parse-CreditsFile -CreditsPath $creditsPath

    $releaseOut = Join-Path (Join-Path (Join-Path $pDir 'bin') 'Release') 'net10.0'
    $dllPath = Join-Path $releaseOut "$projectName.dll"
    if (-not (Test-Path $dllPath)) {
        throw "Missing compiled Release DLL '$dllPath'. Re-run without -SkipBuild or build Release first."
    }

    $codeMeta = Parse-PluginCodeMetadata -PluginDir $pDir
    $csprojText = [System.IO.File]::ReadAllText($csprojItem.FullName, [System.Text.Encoding]::UTF8)

    $manifestPerms = @()
    if ($manifest.PSObject.Properties['permissions'] -and $null -ne $manifest.permissions) {
        $manifestPerms = @($manifest.permissions | ForEach-Object { [string]$_ })
    }
    $mergedPerms = @(@($manifestPerms + $codeMeta.codePermissions) | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -Unique)

    $reqCaps = @()
    if ($manifest.PSObject.Properties['requiredCapabilities'] -and $null -ne $manifest.requiredCapabilities) {
        $reqCaps = @($manifest.requiredCapabilities | ForEach-Object { [string]$_ })
    }

    $terrariaVers = @('1.4.6.1')
    if ($manifest.PSObject.Properties['supportedTerrariaVersions'] -and $null -ne $manifest.supportedTerrariaVersions -and @($manifest.supportedTerrariaVersions).Count -gt 0) {
        $terrariaVers = @($manifest.supportedTerrariaVersions | ForEach-Object { [string]$_ })
    }

    $deps = @()
    if ($manifest.PSObject.Properties['dependencies'] -and $null -ne $manifest.dependencies) {
        $deps = @($manifest.dependencies | ForEach-Object { [string]$_ })
    }
    $optDeps = @()
    if ($manifest.PSObject.Properties['optionalDependencies'] -and $null -ne $manifest.optionalDependencies) {
        $optDeps = @($manifest.optionalDependencies | ForEach-Object { [string]$_ })
    }
    $conflicts = @()
    if ($manifest.PSObject.Properties['conflicts'] -and $null -ne $manifest.conflicts) {
        $conflicts = @($manifest.conflicts | ForEach-Object { [string]$_ })
    }

    $entryType = if ($manifest.PSObject.Properties['entryType'] -and -not [string]::IsNullOrWhiteSpace([string]$manifest.entryType)) {
        [string]$manifest.entryType
    } else {
        $null
    }
    $loadOrder = if ($manifest.PSObject.Properties['loadOrder'] -and $null -ne $manifest.loadOrder) {
        [int]$manifest.loadOrder
    } else {
        100
    }

    $capabilities = Get-PluginCapabilities -CsprojText $csprojText -RequiredCapabilities $reqCaps -CombinedSource $codeMeta.combinedSource
    $category = Get-PluginCategory -ProjectName $projectName

    $versionStr = [string]$manifest.version
    $zipName = "$projectName-v$versionStr.zip"
    $zipPath = Join-Path $resolvedDownloadsDir $zipName
    New-PluginArchive -ProjectName $projectName -DllPath $dllPath -ManifestPath $manifestPath -CreditsPath $creditsPath -ZipPath $zipPath

    $sha256 = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
    $sizeBytes = (Get-Item $zipPath).Length

    $sourcePathRel = Get-RelativeUnixPath -FromDir $repoRoot -ToPath $pDir
    $downloadPathRel = Get-RelativeUnixPath -FromDir $repoRoot -ToPath $zipPath

    $entry = [ordered]@{
        id                        = [string]$manifest.id
        name                      = [string]$manifest.name
        projectName               = $projectName
        version                   = $versionStr
        apiVersion                = [string]$manifest.apiVersion
        category                  = $category
        kind                      = $item.Kind
        bundledInDefaultRelease   = [bool]$item.Bundled
        description               = [string]$manifest.description
        author                    = [string]$manifest.author
        originalAuthors           = @($credits.originalAuthors)
        originalRepository        = $credits.originalRepository
        originalLicense           = $credits.originalLicense
        forkModifications         = @($credits.forkModifications)
        commands                  = @($codeMeta.commands)
        permissions               = @($mergedPerms)
        capabilities              = @($capabilities)
        requiredCapabilities      = @($reqCaps)
        supportedTerrariaVersions = @($terrariaVers)
        dependencies              = @($deps)
        optionalDependencies      = @($optDeps)
        conflicts                 = @($conflicts)
        loadOrder                 = $loadOrder
        entryAssembly             = [string]$manifest.entryAssembly
        entryType                 = $entryType
        sourcePath                = $sourcePathRel
        downloadPath              = $downloadPathRel
        zipName                   = $zipName
        sha256                    = $sha256
        sizeBytes                 = $sizeBytes
    }
    $entries.Add($entry)
    $checksumRows.Add([pscustomobject]@{ ZipName = $zipName; Sha256 = $sha256; Entry = $entry; PluginDir = $pDir; RawRepos = $credits.rawRepoLines })
}

# Write SHA256SUMS.txt sorted by filename
$sortedChecksums = @($checksumRows | Sort-Object ZipName)
$sumLines = ($sortedChecksums | ForEach-Object { "$($_.Sha256)  $($_.ZipName)" }) -join "`n"
[System.IO.File]::WriteAllText($sumsPath, "$sumLines`n", $utf8NoBom)

# Write plugins/catalog.json
$catalogDoc = [ordered]@{
    schemaVersion              = 1
    boulderApiVersion          = '2.0'
    terrariaVersion            = '1.4.6.1'
    defaultReleasePlugins      = @('boulder.official.welcome')
    excludedFromDefaultRelease = @('boulder.happiness-removal')
    pluginCount                = $entries.Count
    plugins                    = @($entries.ToArray())
}
$rawJson = $catalogDoc | ConvertTo-Json -Depth 10
$cleanJson = Unescape-NonAsciiJson -Json $rawJson
[System.IO.File]::WriteAllText($resolvedCatalogJsonPath, "$cleanJson`n", $utf8NoBom)

# Build plugins/CATALOG.md
$catalogMdDir = Split-Path -Parent $resolvedCatalogMdPath
$downloadsRelFromMd = Get-RelativeUnixPath -FromDir $catalogMdDir -ToPath $resolvedDownloadsDir
$catalogJsonRelFromMd = Get-RelativeUnixPath -FromDir $catalogMdDir -ToPath $resolvedCatalogJsonPath
$licensesRelFromMd = Get-RelativeUnixPath -FromDir $catalogMdDir -ToPath (Join-Path (Join-Path (Join-Path $repoRoot 'docs') 'architecture') 'LICENSES.md')

$emDash = [string][char]0x2014
$middot = [string][char]0x00B7

$md = New-Object System.Text.StringBuilder
$md.AppendLine('# Boulder API 2.0 Plugin Catalog') | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine(('Complete downloadable catalog of **{0} native Boulder API 2.0 plugins** built for **Terraria 1.4.6.1** (`OTAPI 3.3.15`, `.NET 10.0`). Every catalog plugin is compiled natively against `Boulder.Sdk` (`BoulderPluginBase`) with zero `TShockAPI`, `TerrariaApi.Server`, `LazyAPI`, or `Newtonsoft.Json` runtime dependencies, and ships with `CREDITS.md` attribution alongside `plugin.json`.' -f $entries.Count)) | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine('> **Default Release Policy:**') | Out-Null
$md.AppendLine('> - Default Boulder server releases (`Boulder-v<Version>-Terraria-1.4.6.1-net10.zip`) bundle **ONLY** `Boulder.WelcomePlugin` (`boulder.official.welcome`).') | Out-Null
$md.AppendLine('> - **`Boulder.HappinessRemoval` (`boulder.happiness-removal`) is explicitly excluded and removed from default server releases** and is offered below as an optional download.') | Out-Null
$md.AppendLine('> - **`Boulder.Challenger.WerewolfDash`** and all **31** community/custom ports under `plugins/catalog/` are optional downloads installed on demand.') | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine('## Quick Install (3 Steps)') | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine(('1. **Download `.zip`** {0} Click any **[Download (.zip)]** link in the tables below (or verify hashes against [`SHA256SUMS.txt`]({1}/SHA256SUMS.txt) and machine-readable [`catalog.json`]({2})).' -f $emDash, $downloadsRelFromMd, $catalogJsonRelFromMd)) | Out-Null
$md.AppendLine(('2. **Extract into `plugins/`** {0} Extract the archive directly into your server''s `Boulder/plugins/` directory so the plugin folder lands at `Boulder/plugins/<ProjectName>/` (containing `<ProjectName>.dll`, `plugin.json`, and `CREDITS.md`).' -f $emDash)) | Out-Null
$md.AppendLine(('3. **Load or restart** {0} Run `/plugins reload` in the server console or WebAdmin UI, or restart `Boulder.Server`.' -f $emDash)) | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine('## Categories') | Out-Null
$md.AppendLine('') | Out-Null

$categoryOrder = Get-CategoryOrder
foreach ($cat in $categoryOrder) {
    $catCount = @($entries | Where-Object { $_.category -eq $cat }).Count
    $anchor = $cat.ToLowerInvariant() -replace '[^a-z0-9 -]', '' -replace ' ', '-'
    $md.AppendLine("- [$cat](#$anchor) ($catCount)") | Out-Null
}
$md.AppendLine('- [Credits, Fork Disclosures & Licensing](#credits-fork-disclosures--licensing)') | Out-Null
$md.AppendLine('') | Out-Null

foreach ($cat in $categoryOrder) {
    $catEntries = @($entries | Where-Object { $_.category -eq $cat })
    $md.AppendLine("## $cat") | Out-Null
    $md.AppendLine('') | Out-Null
    $md.AppendLine('| Plugin | Version | Download | Source | Commands & Permissions | Original Creator(s) & License | Fork Modifications |') | Out-Null
    $md.AppendLine('| :--- | :--- | :--- | :--- | :--- | :--- | :--- |') | Out-Null

    foreach ($e in $catEntries) {
        $badge = switch ($e.kind) {
            'first-party-default'            { ' *(Bundled Default)*' }
            'first-party-optional'           { " *(Optional $emDash Excluded from Default)*" }
            'first-party-optional-extension' { ' *(Optional Extension)*' }
            default                          { '' }
        }
        $pluginCol = "**$($e.name)**$badge<br/>``$($e.id)``"
        $verCol = "``$($e.version)``"
        $sizeKb = [Math]::Round($e.sizeBytes / 1024.0, 1)
        $dlCol = "[Download (.zip)]($downloadsRelFromMd/$($e.zipName))<br/>($sizeKb KB)"

        $srcDirAbs = Resolve-RepoRelativePath -BaseDir $repoRoot -InputPath $e.sourcePath
        $srcRelFromMd = Get-RelativeUnixPath -FromDir $catalogMdDir -ToPath $srcDirAbs
        $srcCol = "[Source]($srcRelFromMd) $middot [CREDITS]($srcRelFromMd/CREDITS.md)"

        $cmdParts = @()
        foreach ($c in $e.commands) {
            $al = if ($c.aliases.Count -gt 0) { ' (' + (($c.aliases | ForEach-Object { "/$_" }) -join ', ') + ')' } else { '' }
            $cmdParts += "``/$($c.name)``$al"
        }
        $cmdText = if ($cmdParts.Count -gt 0) { $cmdParts -join ', ' } else { '*(passive / packet-driven)*' }
        $permText = if ($e.permissions.Count -gt 0) {
            ($e.permissions | ForEach-Object { "``$_``" }) -join ', '
        } else { '*(none)*' }
        $cmdPermCol = Escape-MdCell "$cmdText<br/>Perms: $permText"

        $origAuthorsText = ($e.originalAuthors -join ', ')
        $origCol = Escape-MdCell "$origAuthorsText<br/>License: ``$($e.originalLicense)``"

        $summaryMods = @($e.forkModifications | Select-Object -First 2) -join ' '
        if ($summaryMods.Length -gt 240) {
            $summaryMods = $summaryMods.Substring(0, 237) + '...'
        }
        $modCol = Escape-MdCell $summaryMods

        $md.AppendLine("| $pluginCol | $verCol | $dlCol | $srcCol | $cmdPermCol | $origCol | $modCol |") | Out-Null
    }
    $md.AppendLine('') | Out-Null
}

$md.AppendLine('## Credits, Fork Disclosures & Licensing') | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine('Boulder gratefully acknowledges every upstream author, maintainer, and contributor whose plugins were ported cleanly to **Boulder API 2.0**:') | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine('- **First-Party Plugins (`Boulder.WelcomePlugin`, `Boulder.HappinessRemoval`, `Boulder.Challenger.WerewolfDash`):** Authored by **Boulder Team** (`Casa` & Boulder Contributors) specifically for Boulder API 2.0.') | Out-Null
$md.AppendLine('- **Local Custom Ports (`EnemyPrefixes`, `InterlopersMadness`, `SmartQoL`):** Originally authored by **Casa** for TShock 6.2.1 and ported to native Boulder API 2.0 by **Boulder Contributors**.') | Out-Null
$md.AppendLine('- **Community TShockPlugin Ports (28 plugins):** Ported from [**UnrealMultiple/TShockPlugin**](https://github.com/UnrealMultiple/TShockPlugin) and original upstream repositories (`skywhale-zhi/Challenger`, `QuiCM/EssentialsPlus`, `Soof4/BridgeBuilder`, `Adventure-Terraria-Server-Project/AdditionalPylons-Plugin`, `itsFrankV22/ItemsDeco-Plugin`, `UnrealMultiple/TShockPlayerSpeed`, `1242509682/RecipesBrowser`, `onusai/tshock-quest-fish-unlimited`, `onusai/tshock-onus-utility`, `yf836760/ShowArmors`, `Maxthegreat99/TSHockVeinMiner`) under **GPL-3.0**.') | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine('### Full Upstream Attribution Index') | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine('| Plugin | Original Creator(s) | Upstream Source / Collection | License |') | Out-Null
$md.AppendLine('| :--- | :--- | :--- | :--- |') | Out-Null
foreach ($e in $entries) {
    $srcDirAbs = Resolve-RepoRelativePath -BaseDir $repoRoot -InputPath $e.sourcePath
    $srcRelFromMd = Get-RelativeUnixPath -FromDir $catalogMdDir -ToPath $srcDirAbs
    $md.AppendLine("| [$($e.projectName)]($srcRelFromMd/CREDITS.md) | $(Escape-MdCell ($e.originalAuthors -join ', ')) | $(Escape-MdCell $e.originalRepository) | ``$($e.originalLicense)`` |") | Out-Null
}
$md.AppendLine('') | Out-Null
$md.AppendLine("### Licensing Notice") | Out-Null
$md.AppendLine('') | Out-Null
$md.AppendLine(('All 28 plugins ported from `UnrealMultiple/TShockPlugin` and upstream GPL-3.0 repositories remain licensed under **GPL-3.0**, with complete source code, `CREDITS.md`, and fork modification disclosures preserved in this repository. See [docs/architecture/LICENSES.md]({0}) for Boulder''s full dependency and GPL-3.0 distribution review.' -f $licensesRelFromMd)) | Out-Null

[System.IO.File]::WriteAllText($resolvedCatalogMdPath, $md.ToString(), $utf8NoBom)

$totalSizeBytes = ($entries | ForEach-Object { $_['sizeBytes'] } | Measure-Object -Sum).Sum
$totalSizeKb = [Math]::Round($totalSizeBytes / 1024.0, 1)
Write-Host "Catalog packaging complete:" -ForegroundColor Green
Write-Host "  Plugins packaged : $($entries.Count)"
Write-Host "  Downloads dir    : $resolvedDownloadsDir ($totalSizeKb KB total)"
Write-Host "  Checksums        : $sumsPath"
Write-Host "  Catalog JSON     : $resolvedCatalogJsonPath"
Write-Host "  Catalog Markdown : $resolvedCatalogMdPath"
