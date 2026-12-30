<#
.SYNOPSIS
    Deterministic pure-PowerShell packager for ERA Nebulae destined for Cosmos Central.

.DESCRIPTION
    Validates every nebulae/*/nebula.json manifest, packs each Nebula folder into a
    reproducible ZIP archive under <OutDir>/releases/<id>-v<version>/<id>-<version>.zip
    (excluding native/ unless -IncludeNative is specified), computes exact SHA-256
    digests (archive digest + directory tree digest matching CosmosManager.ComputeDirectorySha256)
    and byte sizes, writes <OutDir>/SHA256SUMS.txt, and emits <OutDir>/catalog.v2.json
    (schemaVersion: 2, backward-compatible with v1 fields plus real artifacts[]).

    Does NOT publish, push, or create any external GitHub repository or release.

.PARAMETER NebulaeDir
    Path containing Nebula subdirectories (defaults to <repo>/nebulae).

.PARAMETER OutDir
    Destination directory for packed releases, SHA256SUMS.txt, and catalog.v2.json
    (defaults to <repo>/dist/cosmos-central).

.PARAMETER BaseUrl
    Public release download base URL prefix for artifact entries.
    Defaults to ERA_COSMOS_REGISTRY_URL, as used by the CLI. Local previews omit URLs
    when no registry is configured. A published catalog requires an explicit base.

.PARAMETER CatalogBase
    Optional path to an existing catalog.json (v1) to preserve curated fields such as
    category and builtin. Aliases and Stars always come from the packaged manifest.

.PARAMETER IncludeNative
    Include native/ subdirectories inside packed ZIP archives. By default native/ is excluded.

.PARAMETER Only
    Optional list of Nebula IDs to pack. If omitted, every Nebula under -NebulaeDir is packed.

.PARAMETER PublishedAt
    Optional ISO-8601 UTC timestamp recorded in catalog.v2.json (defaults to null for
    unreleased staged builds so repeated runs stay byte-deterministic).
#>
[CmdletBinding()]
param(
    [string]$NebulaeDir = "",
    [string]$OutDir = "",
    [string]$BaseUrl = $env:ERA_COSMOS_REGISTRY_URL,
    [string]$CatalogBase = "",
    [switch]$IncludeNative,
    [string[]]$Only = @(),
    [string]$PublishedAt = ""
)

Set-StrictMode -Version Latest
$ErrorActionPreference = "Stop"

Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem

$ScriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
$RepoRoot = Split-Path -Parent $ScriptDir

if ([string]::IsNullOrWhiteSpace($NebulaeDir)) {
    $NebulaeDir = Join-Path $RepoRoot "nebulae"
}
if ([string]::IsNullOrWhiteSpace($OutDir)) {
    $OutDir = Join-Path $RepoRoot "dist\cosmos-central"
}
if ([string]::IsNullOrWhiteSpace($CatalogBase)) {
    $defaultCatalog = Join-Path $RepoRoot "website\nebulae\catalog.json"
    if (Test-Path -LiteralPath $defaultCatalog) {
        $CatalogBase = $defaultCatalog
    }
}

$BaseUrl = ([string]$BaseUrl).Trim().TrimEnd('/')
if ($PublishedAt -and !$BaseUrl) {
    throw 'Set ERA_COSMOS_REGISTRY_URL or pass -BaseUrl before generating a published catalog.'
}
$Utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$FixedZipTimestamp = [DateTimeOffset]::new(2026, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
$IdPattern = '^[a-z0-9][a-z0-9_-]*(\.[a-z0-9][a-z0-9_-]*)*$'
$SemverPattern = '^\d+\.\d+\.\d+([+-][0-9A-Za-z.-]+)?$'

function Test-ObjectProperty {
    param(
        [Parameter(Mandatory = $true)]$Obj,
        [Parameter(Mandatory = $true)][string]$Name
    )
    if ($null -eq $Obj) { return $false }
    return ($null -ne $Obj.PSObject.Properties[$Name])
}

function Get-ObjectPropertyValue {
    param(
        $Obj,
        [string]$Name,
        $Default = $null
    )
    if ($null -eq $Obj) { return $Default }
    $prop = $Obj.PSObject.Properties[$Name]
    if ($null -eq $prop) { return $Default }
    return $prop.Value
}

function Get-Sha256HexOfFile {
    param([Parameter(Mandatory = $true)][string]$FilePath)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $stream = [System.IO.File]::OpenRead($FilePath)
        try {
            $hash = $sha.ComputeHash($stream)
        }
        finally {
            $stream.Dispose()
        }
    }
    finally {
        $sha.Dispose()
    }
    return ([System.BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
}

function Get-Sha256HexOfString {
    param([Parameter(Mandatory = $true)][string]$Text)
    $bytes = $Utf8NoBom.GetBytes($Text)
    $sha = [System.Security.Cryptography.SHA256]::Create()
    try {
        $hash = $sha.ComputeHash($bytes)
    }
    finally {
        $sha.Dispose()
    }
    return ([System.BitConverter]::ToString($hash)).Replace('-', '').ToLowerInvariant()
}

function Get-NormalizedRelativePath {
    param(
        [Parameter(Mandatory = $true)][string]$RootFull,
        [Parameter(Mandatory = $true)][string]$FileFull
    )
    $rootPrefix = $RootFull.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    if (-not $FileFull.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw "Path escapes Nebula root directory: $FileFull"
    }
    $rel = $FileFull.Substring($rootPrefix.Length)
    return $rel.Replace('\', '/')
}

function Test-ExcludedRelativePath {
    param(
        [Parameter(Mandatory = $true)][string]$RelPath,
        [Parameter(Mandatory = $true)][bool]$KeepNative
    )
    $parts = $RelPath.Split('/')
    foreach ($part in $parts) {
        $lower = $part.ToLowerInvariant()
        if (-not $KeepNative -and $lower -eq 'native') {
            return $true
        }
        if ($lower -eq '.git' -or $lower -eq 'node_modules' -or $lower -eq '__pycache__') {
            return $true
        }
    }
    $leaf = $parts[$parts.Length - 1].ToLowerInvariant()
    if ($leaf -eq '.ds_store' -or $leaf -eq 'thumbs.db' -or $leaf.EndsWith('.tmp') -or $leaf.EndsWith('.bak') -or $leaf.EndsWith('.zip')) {
        return $true
    }
    return $false
}

function Collect-NebulaFiles {
    param(
        [Parameter(Mandatory = $true)][string]$NebulaRoot,
        [Parameter(Mandatory = $true)][bool]$KeepNative
    )
    $rootFull = [System.IO.Path]::GetFullPath($NebulaRoot)
    $rootPrefix = $rootFull.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
    $results = New-Object System.Collections.Generic.List[string]

    $pending = New-Object System.Collections.Generic.Stack[string]
    $pending.Push($rootFull)

    while ($pending.Count -gt 0) {
        $dir = $pending.Pop()
        $dirItem = Get-Item -LiteralPath $dir -Force
        if (($dirItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
            throw "Refusing to pack symlink/reparse directory inside Nebula: $dir"
        }

        foreach ($sub in [System.IO.Directory]::GetDirectories($dir)) {
            $subFull = [System.IO.Path]::GetFullPath($sub)
            $subRel = Get-NormalizedRelativePath -RootFull $rootFull -FileFull $subFull
            if (-not (Test-ExcludedRelativePath -RelPath ($subRel + '/__dir__') -KeepNative $KeepNative)) {
                $pending.Push($subFull)
            }
        }

        foreach ($file in [System.IO.Directory]::GetFiles($dir)) {
            $fileFull = [System.IO.Path]::GetFullPath($file)
            $fileItem = Get-Item -LiteralPath $fileFull -Force
            if (($fileItem.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing to pack symlink/reparse file inside Nebula: $fileFull"
            }
            if (-not $fileFull.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                throw "Path escapes Nebula root directory: $fileFull"
            }
            $rel = Get-NormalizedRelativePath -RootFull $rootFull -FileFull $fileFull
            if (-not (Test-ExcludedRelativePath -RelPath $rel -KeepNative $KeepNative)) {
                $results.Add($rel)
            }
        }
    }

    $results.Sort([System.StringComparer]::Ordinal)
    return $results
}

function Write-Utf8NoBomLF {
    param(
        [Parameter(Mandatory = $true)][string]$Path,
        [Parameter(Mandatory = $true)][string]$Content
    )
    $parent = Split-Path -Parent $Path
    if (-not [string]::IsNullOrWhiteSpace($parent) -and -not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    $normalized = $Content.Replace("`r`n", "`n").Replace("`r", "`n")
    if (-not $normalized.EndsWith("`n")) {
        $normalized += "`n"
    }
    [System.IO.File]::WriteAllText($Path, $normalized, $Utf8NoBom)
}

function ConvertTo-CleanJson {
    param([Parameter(Mandatory = $true)]$Value)
    $json = ConvertTo-Json -InputObject $Value -Depth 16
    # PowerShell 5.1 escapes <, >, &, and ' as \uXXXX; unescape for clean diffs.
    $json = $json -replace '\\u003c', '<' -replace '\\u003e', '>' -replace '\\u0026', '&' -replace '\\u0027', "'"
    return $json.Replace("`r`n", "`n")
}

function Get-CategoryFromId {
    param([Parameter(Mandatory = $true)][string]$Id)
    $prefix = $Id.Split('.')[0].ToLowerInvariant()
    switch ($prefix) {
        'space'  { return 'reference' }
        'num'    { return 'numeric' }
        'data'   { return 'data' }
        'viz'    { return 'visualization' }
        'graph'  { return 'graph' }
        'test'   { return 'testing' }
        'web'    { return 'web' }
        'ml'     { return 'ml' }
        'dl'     { return 'deep-learning' }
        'genai'  { return 'genai' }
        'cv'     { return 'vision' }
        'bundle' { return 'bundle' }
        default  { return $prefix }
    }
}

function Validate-NebulaManifest {
    param(
        [Parameter(Mandatory = $true)][string]$FolderFull,
        [Parameter(Mandatory = $true)][string]$ManifestPath
    )
    $errors = New-Object System.Collections.Generic.List[string]
    $folderName = Split-Path -Leaf $FolderFull

    try {
        $raw = [System.IO.File]::ReadAllText($ManifestPath, $Utf8NoBom)
        $m = $raw | ConvertFrom-Json
    }
    catch {
        throw "Invalid JSON in '$ManifestPath': $($_.Exception.Message)"
    }

    $schemaVersion = Get-ObjectPropertyValue -Obj $m -Name 'schemaVersion'
    if ($schemaVersion -ne 1) {
        $errors.Add("Unsupported schemaVersion '$schemaVersion' (expected 1).")
    }

    $id = [string](Get-ObjectPropertyValue -Obj $m -Name 'id' -Default '')
    if ([string]::IsNullOrWhiteSpace($id) -or $id.Length -gt 128 -or ($id -cnotmatch $IdPattern)) {
        $errors.Add("Invalid Nebula id '$id' (expected lowercase dot-separated segments matching $IdPattern).")
    }
    elseif ($id -cne $folderName) {
        $errors.Add("Manifest id '$id' does not match folder name '$folderName'.")
    }

    $version = [string](Get-ObjectPropertyValue -Obj $m -Name 'version' -Default '')
    if ([string]::IsNullOrWhiteSpace($version) -or ($version -notmatch $SemverPattern)) {
        $errors.Add("Invalid version '$version' (expected semver like 1.0.0).")
    }

    foreach ($req in @('abiVersion', 'name', 'description', 'license')) {
        $val = [string](Get-ObjectPropertyValue -Obj $m -Name $req -Default '')
        if ([string]::IsNullOrWhiteSpace($val)) {
            $errors.Add("Missing required non-empty field '$req'.")
        }
    }

    $caps = Get-ObjectPropertyValue -Obj $m -Name 'capabilities'
    if ($null -eq $caps) {
        $errors.Add("Missing required array 'capabilities'.")
    }

    $adapter = Get-ObjectPropertyValue -Obj $m -Name 'adapter'
    if ($null -eq $adapter) {
        $errors.Add("Missing required object 'adapter'.")
    }
    else {
        $kind = [string](Get-ObjectPropertyValue -Obj $adapter -Name 'kind' -Default '')
        $protocol = [string](Get-ObjectPropertyValue -Obj $adapter -Name 'protocol' -Default '')
        if ([string]::IsNullOrWhiteSpace($kind)) {
            $errors.Add("Missing required field 'adapter.kind'.")
        }
        if ([string]::IsNullOrWhiteSpace($protocol)) {
            $errors.Add("Missing required field 'adapter.protocol'.")
        }
    }

    $stars = Get-ObjectPropertyValue -Obj $m -Name 'stars'
    if ($null -eq $stars -or @($stars.PSObject.Properties).Count -eq 0) {
        $errors.Add("Missing or empty required object 'stars'.")
    }
    else {
        $rootPrefix = $FolderFull.TrimEnd('\', '/') + [System.IO.Path]::DirectorySeparatorChar
        foreach ($prop in $stars.PSObject.Properties) {
            $starName = $prop.Name
            $starRel = [string]$prop.Value
            if ([string]::IsNullOrWhiteSpace($starRel) -or $starRel.Contains('..') -or [System.IO.Path]::IsPathRooted($starRel)) {
                $errors.Add("Star '$starName' has unsafe or empty facade path '$starRel'.")
                continue
            }
            $starFull = [System.IO.Path]::GetFullPath((Join-Path $FolderFull ($starRel.Replace('/', [System.IO.Path]::DirectorySeparatorChar))))
            if (-not $starFull.StartsWith($rootPrefix, [System.StringComparison]::OrdinalIgnoreCase)) {
                $errors.Add("Star '$starName' escapes Nebula directory: '$starRel'.")
                continue
            }
            if (-not (Test-Path -LiteralPath $starFull -PathType Leaf)) {
                $errors.Add("Star '$starName' references missing file '$starRel'.")
            }
        }
    }

    if ($errors.Count -gt 0) {
        $msg = "Manifest validation failed for '$ManifestPath':`n  - " + ($errors -join "`n  - ")
        throw $msg
    }

    return $m
}

function Write-DeterministicZip {
    param(
        [Parameter(Mandatory = $true)][string]$NebulaRoot,
        [Parameter(Mandatory = $true)][System.Collections.Generic.List[string]]$RelativeFiles,
        [Parameter(Mandatory = $true)][string]$ZipPath
    )
    $parent = Split-Path -Parent $ZipPath
    if (-not (Test-Path -LiteralPath $parent)) {
        New-Item -ItemType Directory -Path $parent -Force | Out-Null
    }
    if (Test-Path -LiteralPath $ZipPath) {
        Remove-Item -LiteralPath $ZipPath -Force
    }

    $rootFull = [System.IO.Path]::GetFullPath($NebulaRoot)
    $fs = [System.IO.File]::Create($ZipPath)
    try {
        $zip = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create, $false)
        try {
            foreach ($rel in $RelativeFiles) {
                $srcPath = Join-Path $rootFull ($rel.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
                $entry = $zip.CreateEntry($rel, [System.IO.Compression.CompressionLevel]::Optimal)
                $entry.LastWriteTime = $FixedZipTimestamp

                $entryStream = $entry.Open()
                try {
                    $inStream = [System.IO.File]::OpenRead($srcPath)
                    try {
                        $inStream.CopyTo($entryStream)
                    }
                    finally {
                        $inStream.Dispose()
                    }
                }
                finally {
                    $entryStream.Dispose()
                }
            }
        }
        finally {
            $zip.Dispose()
        }
    }
    finally {
        $fs.Dispose()
    }
}

# ---- Main ----
if (-not (Test-Path -LiteralPath $NebulaeDir -PathType Container)) {
    throw "Nebulae directory not found: $NebulaeDir"
}

$OutDirFull = [System.IO.Path]::GetFullPath($OutDir)
$ReleasesDir = Join-Path $OutDirFull "releases"
New-Item -ItemType Directory -Path $ReleasesDir -Force | Out-Null

# Load optional v1 catalog metadata for backward-compatible enrichment
$BaseById = @{}
$BaseBundles = @()
if (-not [string]::IsNullOrWhiteSpace($CatalogBase) -and (Test-Path -LiteralPath $CatalogBase -PathType Leaf)) {
    $baseRaw = [System.IO.File]::ReadAllText($CatalogBase, $Utf8NoBom)
    $baseObj = $baseRaw | ConvertFrom-Json
    $baseNebulae = Get-ObjectPropertyValue -Obj $baseObj -Name 'nebulae' -Default @()
    foreach ($entry in @($baseNebulae)) {
        $eid = [string](Get-ObjectPropertyValue -Obj $entry -Name 'id' -Default '')
        if (-not [string]::IsNullOrWhiteSpace($eid)) {
            $BaseById[$eid] = $entry
        }
    }
    $maybeBundles = Get-ObjectPropertyValue -Obj $baseObj -Name 'bundles' -Default @()
    if ($null -ne $maybeBundles) {
        $BaseBundles = @($maybeBundles)
    }
}

$OnlySet = New-Object 'System.Collections.Generic.HashSet[string]' ([System.StringComparer]::OrdinalIgnoreCase)
foreach ($item in $Only) {
    if (-not [string]::IsNullOrWhiteSpace($item)) {
        foreach ($part in $item.Split(',')) {
            $trimmed = $part.Trim()
            if (-not [string]::IsNullOrWhiteSpace($trimmed)) {
                [void]$OnlySet.Add($trimmed)
            }
        }
    }
}

$folders = [System.IO.Directory]::GetDirectories([System.IO.Path]::GetFullPath($NebulaeDir))
[System.Array]::Sort($folders, [System.StringComparer]::Ordinal)

$catalogEntries = New-Object System.Collections.Generic.List[object]
$checksumLines = New-Object System.Collections.Generic.List[string]
$packedCount = 0

foreach ($folder in $folders) {
    $folderName = Split-Path -Leaf $folder
    if ($OnlySet.Count -gt 0 -and -not $OnlySet.Contains($folderName)) {
        continue
    }

    $manifestPath = Join-Path $folder "nebula.json"
    if (-not (Test-Path -LiteralPath $manifestPath -PathType Leaf)) {
        throw "Missing nebula.json in folder '$folder'."
    }

    $manifest = Validate-NebulaManifest -FolderFull $folder -ManifestPath $manifestPath
    $id = [string]$manifest.id
    $version = [string]$manifest.version
    $abiVersion = [string]$manifest.abiVersion
    $adapterKind = [string]$manifest.adapter.kind

    $relFiles = Collect-NebulaFiles -NebulaRoot $folder -KeepNative ([bool]$IncludeNative)
    if ($relFiles.Count -eq 0) {
        throw "No packable files found for Nebula '$id'."
    }

    $hasNativeFiles = $false
    $treeBuilder = New-Object System.Text.StringBuilder
    foreach ($rel in $relFiles) {
        if ($rel.StartsWith('native/', [System.StringComparison]::OrdinalIgnoreCase)) {
            $hasNativeFiles = $true
        }
        $srcPath = Join-Path $folder ($rel.Replace('/', [System.IO.Path]::DirectorySeparatorChar))
        $fileHash = Get-Sha256HexOfFile -FilePath $srcPath
        [void]$treeBuilder.Append($rel).Append("`n").Append($fileHash).Append("`n")
    }
    $treeSha256 = Get-Sha256HexOfString -Text $treeBuilder.ToString()

    $releaseTag = "$id-v$version"
    $zipFileName = "$id-$version.zip"
    $zipRelFromOut = "releases/$releaseTag/$zipFileName"
    $zipPath = Join-Path $OutDirFull ($zipRelFromOut.Replace('/', [System.IO.Path]::DirectorySeparatorChar))

    Write-DeterministicZip -NebulaRoot $folder -RelativeFiles $relFiles -ZipPath $zipPath

    $zipInfo = Get-Item -LiteralPath $zipPath
    $zipSizeBytes = [int64]$zipInfo.Length
    $zipSha256 = Get-Sha256HexOfFile -FilePath $zipPath
    $artifactUrl = if ($BaseUrl) { "$BaseUrl/$releaseTag/$zipFileName" } else { $null }

    $checksumLines.Add("$zipSha256  $zipRelFromOut")

    # Merge backward-compatible v1 catalog metadata
    $baseEntry = $null
    if ($BaseById.ContainsKey($id)) {
        $baseEntry = $BaseById[$id]
    }

    $aliases = @()
    $mAliases = Get-ObjectPropertyValue -Obj $manifest -Name 'aliases'
    if ($null -ne $mAliases) {
        $aliases = @($mAliases | ForEach-Object { [string]$_ })
    }
    $primaryAlias = if ($aliases.Count -gt 0) { $aliases[0] } else { $id }
    $starNames = @($manifest.stars.PSObject.Properties.Name)

    $category = Get-CategoryFromId -Id $id
    $builtin = $false
    if ($null -ne $baseEntry) {
        $bc = [string](Get-ObjectPropertyValue -Obj $baseEntry -Name 'category' -Default '')
        if (-not [string]::IsNullOrWhiteSpace($bc)) { $category = $bc }
        $bb = Get-ObjectPropertyValue -Obj $baseEntry -Name 'builtin'
        if ($null -ne $bb) { $builtin = [bool]$bb }
    }

    $tags = @()
    $mTags = Get-ObjectPropertyValue -Obj $manifest -Name 'tags'
    if ($null -ne $mTags) {
        $tags = @($mTags | ForEach-Object { [string]$_ })
    }

    $depsOrdered = [ordered]@{}
    $mDeps = Get-ObjectPropertyValue -Obj $manifest -Name 'dependencies'
    if ($null -ne $mDeps) {
        $depNames = @($mDeps.PSObject.Properties | ForEach-Object { $_.Name })
        [System.Array]::Sort($depNames, [System.StringComparer]::Ordinal)
        foreach ($dn in $depNames) {
            $depsOrdered[$dn] = [string]$mDeps.PSObject.Properties[$dn].Value
        }
    }

    $caps = @((Get-ObjectPropertyValue -Obj $manifest -Name 'capabilities' -Default @()) | ForEach-Object { [string]$_ })
    $experimental = [bool](Get-ObjectPropertyValue -Obj $manifest -Name 'experimental' -Default $false) -or
        [bool](Get-ObjectPropertyValue -Obj $manifest.adapter -Name 'experimental' -Default $false)
    $publishedValue = if ([string]::IsNullOrWhiteSpace($PublishedAt)) { $null } else { $PublishedAt }

    $artifact = [ordered]@{
        platform       = 'any'
        adapter        = $adapterKind
        format         = 'zip'
        filename       = $zipFileName
        url            = $artifactUrl
        sizeBytes      = $zipSizeBytes
        sha256         = $zipSha256
        treeSha256     = $treeSha256
        includesNative = $hasNativeFiles
    }

    $entryObj = [ordered]@{
        id             = $id
        version        = $version
        abiVersion     = $abiVersion
        name           = [string]$manifest.name
        alias          = $primaryAlias
        aliases        = @($aliases)
        stars          = $starNames
        category       = $category
        tags           = @($tags)
        description    = [string]$manifest.description
        license        = [string]$manifest.license
        experimental   = $experimental
        builtin        = $builtin
        defaultAdapter = $adapterKind
        capabilities   = @($caps)
        dependencies   = $depsOrdered
        publishedAt    = $publishedValue
        releaseTag     = $releaseTag
        artifacts      = @($artifact)
    }

    $catalogEntries.Add($entryObj)
    $packedCount++

    Write-Host ("PACKED {0}@{1} -> {2} ({3} bytes, sha256={4}, files={5})" -f $id, $version, $zipRelFromOut, $zipSizeBytes, $zipSha256.Substring(0, 12), $relFiles.Count)
}

if ($packedCount -eq 0) {
    throw "No Nebulae matched selection in '$NebulaeDir'."
}

$checksumLines.Sort([System.StringComparer]::Ordinal)
$sumsPath = Join-Path $OutDirFull "SHA256SUMS.txt"
Write-Utf8NoBomLF -Path $sumsPath -Content ($checksumLines -join "`n")

$catalogV2 = [ordered]@{
    schemaVersion   = 2
    registry        = 'cosmos-central'
    artifactBaseUrl = $BaseUrl
    query           = ''
    generatedAt     = if ([string]::IsNullOrWhiteSpace($PublishedAt)) { $null } else { $PublishedAt }
    nebulae         = @($catalogEntries.ToArray())
    bundles         = @($BaseBundles)
}

$catalogPath = Join-Path $OutDirFull "catalog.v2.json"
Write-Utf8NoBomLF -Path $catalogPath -Content (ConvertTo-CleanJson -Value $catalogV2)

Write-Host ""
Write-Host ("Done. Packed {0} Nebula(e) into {1}" -f $packedCount, $OutDirFull)
Write-Host ("  Checksums: {0}" -f $sumsPath)
Write-Host ("  Catalog:   {0}" -f $catalogPath)
exit 0
