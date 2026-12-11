#Requires -Version 5.1
<#
.SYNOPSIS
    Generates winget manifests for a Beam release from the templates in packaging/winget.

.DESCRIPTION
    Fills the version, release date, installer URLs and SHA-256 hashes into the
    packaging/winget/WouterPlanet.Beam/__VERSION__ templates and writes them to
    <OutputRoot>/manifests/w/WouterPlanet/Beam/<Version>/, the layout used by
    microsoft/winget-pkgs. Hashes are computed from Beam-<Version>-<x64|arm64>-setup.exe in
    -InstallerDir unless -X64Sha256/-Arm64Sha256 are supplied.

    The installer URLs point at https://github.com/wouterplanet/Beam/releases/download/v<Version>/,
    so the hashes must come from the exact files attached to that release.

    This script never submits anything. Submission to winget-pkgs is a manual maintainer step
    (see docs/distribution.md). Works in Windows PowerShell 5.1 and PowerShell 7 on any OS.

.EXAMPLE
    ./tools/New-WingetManifest.ps1 -Version 1.2.3

.EXAMPLE
    ./tools/New-WingetManifest.ps1 -Version 1.2.3 -InstallerDir dist -OutputRoot artifacts/winget
#>
[CmdletBinding()]
param(
    [string] $Version,

    [string] $InstallerDir = 'artifacts/installer',

    [string] $OutputRoot = 'artifacts/winget',

    [string] $X64Sha256,

    [string] $Arm64Sha256,

    [string] $ReleaseDate = ([DateTime]::UtcNow.ToString('yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture)),

    [string] $TemplateDir = 'packaging/winget/WouterPlanet.Beam/__VERSION__'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot

function Resolve-RepoPath([string] $Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    return [System.IO.Path]::GetFullPath([System.IO.Path]::Combine($repoRoot, $Path))
}

function Get-InstallerHash([string] $Override, [string] $Directory, [string] $FileName) {
    if ($Override) {
        $hash = $Override
    }
    else {
        $file = [System.IO.Path]::Combine($Directory, $FileName)
        if (-not (Test-Path -LiteralPath $file -PathType Leaf)) {
            throw "Installer not found: $file. Build it with tools/Build-Installer.ps1 or pass the SHA-256 explicitly."
        }
        $hash = (Get-FileHash -LiteralPath $file -Algorithm SHA256).Hash
    }
    if ($hash -notmatch '^[0-9A-Fa-f]{64}$') {
        throw "Invalid SHA-256 for ${FileName}: '$hash'."
    }
    return $hash.ToUpperInvariant()
}

if (-not $Version) {
    [xml] $props = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props') -Raw
    $node = $props.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $node) { throw 'No <Version> in Directory.Build.props; pass -Version.' }
    $Version = $node.InnerText.Trim()
}
$Version = $Version.TrimStart('v')
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$') {
    throw "Version '$Version' is not a supported SemVer version (x.y.z or x.y.z-prerelease)."
}
$parsedDate = [DateTime]::MinValue
if (-not [DateTime]::TryParseExact($ReleaseDate, 'yyyy-MM-dd', [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::None, [ref] $parsedDate)) {
    throw "ReleaseDate '$ReleaseDate' must use the yyyy-MM-dd format."
}

$templatePath = Resolve-RepoPath $TemplateDir
$installerPath = Resolve-RepoPath $InstallerDir
$outputPath = [System.IO.Path]::Combine((Resolve-RepoPath $OutputRoot), 'manifests', 'w', 'WouterPlanet', 'Beam', $Version)

$tokens = [ordered]@{
    '__X64_SHA256__'   = Get-InstallerHash $X64Sha256 $installerPath "Beam-$Version-x64-setup.exe"
    '__ARM64_SHA256__' = Get-InstallerHash $Arm64Sha256 $installerPath "Beam-$Version-arm64-setup.exe"
    '__RELEASE_DATE__' = $ReleaseDate
    '__VERSION__'      = $Version
}

$templates = @(Get-ChildItem -LiteralPath $templatePath -Filter '*.yaml' -File)
if ($templates.Count -ne 3) {
    throw "Expected 3 winget manifest templates in $templatePath, found $($templates.Count)."
}

if (Test-Path -LiteralPath $outputPath) {
    Remove-Item -LiteralPath $outputPath -Recurse -Force
}
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
foreach ($template in $templates) {
    $lines = [System.IO.File]::ReadAllLines($template.FullName, $utf8NoBom) | Where-Object { $_ -notmatch '^# Template:' }
    $content = ($lines -join "`n").TrimEnd() + "`n"
    foreach ($token in $tokens.Keys) {
        $content = $content.Replace($token, $tokens[$token])
    }
    $leftover = [regex]::Matches($content, '__[A-Z0-9_]+__') | ForEach-Object { $_.Value } | Select-Object -Unique
    if ($leftover) {
        throw "Unreplaced token(s) in $($template.Name): $($leftover -join ', ')"
    }
    $target = [System.IO.Path]::Combine($outputPath, $template.Name)
    [System.IO.File]::WriteAllText($target, $content, $utf8NoBom)
    Write-Host "Wrote $target"
}

Write-Host "winget manifests for WouterPlanet.Beam $Version are in $outputPath"
Write-Host "Validate with: winget validate --manifest `"$outputPath`""
[pscustomobject]@{
    Version     = $Version
    ManifestDir = $outputPath
    X64Sha256   = $tokens['__X64_SHA256__']
    Arm64Sha256 = $tokens['__ARM64_SHA256__']
}
