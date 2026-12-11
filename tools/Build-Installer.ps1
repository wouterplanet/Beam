#Requires -Version 5.1
<#
.SYNOPSIS
    Compiles the Beam per-user installer (installer\Beam.iss) with Inno Setup 6.3+ or 7.

.DESCRIPTION
    Expects a staging folder produced by tools\Publish-Beam.ps1 (default artifacts\publish\<Runtime>)
    and writes <OutputDir>\Beam-<Version>-<x64|arm64>-setup.exe.

    ISCC.exe is located in this order: -IsccPath, $env:ISCC_PATH, Inno Setup 6 then 7 under
    Program Files (x86), Program Files and %LOCALAPPDATA%\Programs, then PATH. The script fails
    with installation guidance when it is missing. GitHub-hosted Windows runners include
    Inno Setup 6; the release workflow installs it with Chocolatey when absent.

    Relative paths are resolved against the repository root.

.PARAMETER Runtime
    win-x64 or win-arm64. Selects the installer architecture (x64 or arm64).

.PARAMETER Version
    SemVer version (x.y.z or x.y.z-prerelease). Defaults to <Version> in Directory.Build.props.

.PARAMETER SourceDir
    Folder with Beam.exe and the documents to install. Default: artifacts\publish\<Runtime>.

.PARAMETER Sign
    Sign the setup and uninstaller through tools\Sign-BeamFiles.ps1 (requires signing environment).

.EXAMPLE
    ./tools/Build-Installer.ps1 -Runtime win-x64 -Version 1.2.3
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('win-x64', 'win-arm64')]
    [string] $Runtime,

    [string] $Version,

    [string] $SourceDir,

    [string] $OutputDir = 'artifacts\installer',

    [string] $IsccPath,

    [switch] $Sign
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot

function Resolve-RepoPath([string] $Path) {
    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }
    return [System.IO.Path]::GetFullPath((Join-Path $repoRoot $Path))
}

function Find-Iscc {
    $candidates = @()
    if ($IsccPath) { $candidates += $IsccPath }
    if ($env:ISCC_PATH) { $candidates += $env:ISCC_PATH }
    foreach ($major in '6', '7') {
        if (${env:ProgramFiles(x86)}) { $candidates += Join-Path ${env:ProgramFiles(x86)} "Inno Setup $major\ISCC.exe" }
        if ($env:ProgramFiles) { $candidates += Join-Path $env:ProgramFiles "Inno Setup $major\ISCC.exe" }
        if ($env:LOCALAPPDATA) { $candidates += Join-Path $env:LOCALAPPDATA "Programs\Inno Setup $major\ISCC.exe" }
    }

    foreach ($candidate in $candidates) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return (Resolve-Path -LiteralPath $candidate).ProviderPath
        }
    }

    $command = Get-Command 'ISCC.exe' -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }

    throw @"
Inno Setup compiler (ISCC.exe) was not found.
Install Inno Setup 6.3 or later (verified with 6.7.1 and 7.1.1), for example:
  winget install --id JRSoftware.InnoSetup -e
  choco install innosetup -y
or download it from https://jrsoftware.org/isdl.php, then rerun this script or pass -IsccPath / set ISCC_PATH.
"@
}

if (-not $Version) {
    [xml] $props = Get-Content -LiteralPath (Join-Path $repoRoot 'Directory.Build.props') -Raw
    $node = $props.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $node) { throw 'No <Version> in Directory.Build.props; pass -Version.' }
    $Version = $node.InnerText.Trim()
}
if ($Version -notmatch '^(\d+\.\d+\.\d+)(-[0-9A-Za-z][0-9A-Za-z.-]*)?$') {
    throw "Version '$Version' is not a supported SemVer version (x.y.z or x.y.z-prerelease)."
}
$numericVersion = $Matches[1]

$arch = @{ 'win-x64' = 'x64'; 'win-arm64' = 'arm64' }[$Runtime]
$sourcePath = if ($SourceDir) { Resolve-RepoPath $SourceDir } else { Resolve-RepoPath "artifacts\publish\$Runtime" }
$outputPath = Resolve-RepoPath $OutputDir
$scriptPath = Join-Path $repoRoot 'installer\Beam.iss'

if (-not (Test-Path -LiteralPath (Join-Path $sourcePath 'Beam.exe') -PathType Leaf)) {
    throw "Beam.exe not found in $sourcePath. Run tools\Publish-Beam.ps1 -Runtime $Runtime first."
}
if (Test-Path -LiteralPath (Join-Path $sourcePath 'installed.marker')) {
    throw "$sourcePath must not contain installed.marker; the installer adds it."
}

$iscc = Find-Iscc
New-Item -ItemType Directory -Path $outputPath -Force | Out-Null
$setupPath = Join-Path $outputPath "Beam-$Version-$arch-setup.exe"
if (Test-Path -LiteralPath $setupPath) {
    Remove-Item -LiteralPath $setupPath -Force
}

$isccArgs = @(
    '/Qp',
    "/DAppVersion=$Version",
    "/DAppNumericVersion=$numericVersion",
    "/DArch=$arch",
    "/DSourceDir=$sourcePath",
    "/DOutputDir=$outputPath"
)
if ($Sign) {
    $isccArgs += @('/Sbeamsign=$p', "/DSignScript=$(Join-Path $PSScriptRoot 'Sign-BeamFiles.ps1')")
}
$isccArgs += $scriptPath

Write-Host "Compiling installer with $iscc"
& $iscc @isccArgs
if ($LASTEXITCODE -ne 0) {
    throw "ISCC failed with exit code $LASTEXITCODE."
}
if (-not (Test-Path -LiteralPath $setupPath -PathType Leaf)) {
    throw "Expected installer not found: $setupPath"
}

$hash = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash
Write-Host "Installer: $setupPath"
Write-Host "SHA256 ($(Split-Path -Leaf $setupPath)) = $hash"

[pscustomobject]@{
    Runtime      = $Runtime
    Architecture = $arch
    Version      = $Version
    Installer    = $setupPath
    Sha256       = $hash
}
