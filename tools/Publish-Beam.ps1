#Requires -Version 5.1
<#
.SYNOPSIS
    Publishes Beam as a self-contained single-file EXE and packages the portable ZIP.

.DESCRIPTION
    Runs `dotnet publish` for one Windows runtime identifier with:
      --self-contained true, PublishSingleFile, IncludeNativeLibrariesForSelfExtract,
      PublishReadyToRun, DebugType=none and the requested SemVer version.

    Native libraries (SkiaSharp, HarfBuzzSharp, ANGLE) are embedded in the single EXE and
    self-extracted by the .NET host on first start to %TEMP%\.net\<app>\<bundle-hash>; later
    starts reuse the extracted files. Bundle compression is deliberately NOT enabled because it
    would decompress managed code on every start (cold-start target <= 1 s).
    See docs/distribution.md for the full rationale.

    Output layout (relative paths are resolved against the repository root, not the current directory):
      <OutputRoot>\<Runtime>\                          staging folder (EXE + README/notices/licence)
      <OutputRoot>\Beam-<Version>-<Runtime>-portable.zip

    The portable ZIP never contains installed.marker, so the extracted EXE runs in portable mode
    (settings beside the EXE). The installer adds the marker.

    The script is idempotent: the staging folder and ZIP for the selected runtime/version are
    deleted and recreated on every run. It fails on any error.

.PARAMETER Runtime
    Runtime identifier: win-x64 or win-arm64.

.PARAMETER Version
    SemVer version (x.y.z or x.y.z-prerelease). Defaults to <Version> in Directory.Build.props.

.PARAMETER VersionSuffix
    Optional prerelease suffix appended to the version, e.g. ci.42 -> 0.1.0-ci.42.

.PARAMETER Project
    Project to publish. Defaults to the Beam app. Other values are only intended for validating
    this script (for example tools\Beam.CaptureSpike\Beam.CaptureSpike.csproj).

.PARAMETER ExeName
    File name of the produced executable, used for post-publish verification.

.PARAMETER ArtifactsPath
    Optional `dotnet --artifacts-path` for intermediate build output (keeps obj/bin isolated).

.PARAMETER Sign
    Authenticode-sign the EXE (tools\Sign-BeamFiles.ps1) before it is zipped. Requires the signing
    environment variables documented in that script.

.PARAMETER AllowMissingNotices
    Do not fail when THIRD-PARTY-NOTICES.md is missing (local script validation only).

.EXAMPLE
    ./tools/Publish-Beam.ps1 -Runtime win-x64 -Version 1.2.3

.EXAMPLE
    ./tools/Publish-Beam.ps1 -Runtime win-arm64 -VersionSuffix ci.17
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)]
    [ValidateSet('win-x64', 'win-arm64')]
    [string] $Runtime,

    [string] $Version,

    [ValidatePattern('^[0-9A-Za-z][0-9A-Za-z.-]*$')]
    [string] $VersionSuffix,

    [ValidateSet('Release', 'Debug')]
    [string] $Configuration = 'Release',

    [string] $OutputRoot = 'artifacts\publish',

    [string] $Project = 'src\Beam.UI\Beam.UI.csproj',

    [ValidatePattern('^[^\\/:*?"<>|]+\.exe$')]
    [string] $ExeName = 'Beam.exe',

    [string] $ArtifactsPath,

    [switch] $Sign,

    [switch] $AllowMissingNotices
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

function Get-DefaultVersion {
    $propsPath = Join-Path $repoRoot 'Directory.Build.props'
    [xml] $props = Get-Content -LiteralPath $propsPath -Raw
    $node = $props.SelectSingleNode('/Project/PropertyGroup/Version')
    if ($null -eq $node -or [string]::IsNullOrWhiteSpace($node.InnerText)) {
        throw "No <Version> found in $propsPath; pass -Version."
    }
    return $node.InnerText.Trim()
}

function Get-PeMachine([string] $Path) {
    $stream = [System.IO.File]::OpenRead($Path)
    try {
        $reader = New-Object System.IO.BinaryReader($stream)
        $stream.Position = 0x3C
        $peOffset = $reader.ReadInt32()
        $stream.Position = $peOffset
        if ($reader.ReadUInt32() -ne 0x00004550) {
            throw "$Path is not a PE image."
        }
        return $reader.ReadUInt16()
    }
    finally {
        $stream.Dispose()
    }
}

if (-not $Version) {
    $Version = Get-DefaultVersion
}
if ($VersionSuffix) {
    if ($Version.Contains('-')) {
        throw "Version '$Version' already has a prerelease part; do not combine it with -VersionSuffix."
    }
    $Version = "$Version-$VersionSuffix"
}
if ($Version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z][0-9A-Za-z.-]*)?$') {
    throw "Version '$Version' is not a supported SemVer version (x.y.z or x.y.z-prerelease)."
}

$projectPath = Resolve-RepoPath $Project
if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw "Project not found: $projectPath"
}

$outputRootPath = Resolve-RepoPath $OutputRoot
$stagingDir = Join-Path $outputRootPath $Runtime
$zipPath = Join-Path $outputRootPath "Beam-$Version-$Runtime-portable.zip"

Write-Host "Publishing $projectPath"
Write-Host "  Runtime:       $Runtime"
Write-Host "  Version:       $Version"
Write-Host "  Configuration: $Configuration"
Write-Host "  Staging:       $stagingDir"

if (Test-Path -LiteralPath $stagingDir) {
    Remove-Item -LiteralPath $stagingDir -Recurse -Force
}
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}
New-Item -ItemType Directory -Path $stagingDir -Force | Out-Null

$publishArgs = @(
    'publish', $projectPath,
    '--configuration', $Configuration,
    '--runtime', $Runtime,
    '--self-contained', 'true',
    '--output', $stagingDir,
    '--nologo',
    '-p:PublishSingleFile=true',
    '-p:IncludeNativeLibrariesForSelfExtract=true',
    '-p:EnableCompressionInSingleFile=false',
    '-p:PublishReadyToRun=true',
    '-p:DebugType=none',
    '-p:DebugSymbols=false',
    "-p:Version=$Version"
)
if ($ArtifactsPath) {
    $publishArgs += @('--artifacts-path', (Resolve-RepoPath $ArtifactsPath))
}

& dotnet @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

$exePath = Join-Path $stagingDir $ExeName
if (-not (Test-Path -LiteralPath $exePath -PathType Leaf)) {
    throw "Expected executable not found after publish: $exePath"
}

$expectedMachine = @{ 'win-x64' = 0x8664; 'win-arm64' = 0xAA64 }[$Runtime]
$machine = Get-PeMachine $exePath
if ($machine -ne $expectedMachine) {
    throw ('{0} has PE machine 0x{1:X4}; expected 0x{2:X4} for {3}.' -f $ExeName, $machine, $expectedMachine, $Runtime)
}
Write-Host ('Verified PE machine 0x{0:X4} for {1}.' -f $machine, $Runtime)

$sideBySideBinaries = @(Get-ChildItem -LiteralPath $stagingDir -File -Recurse |
    Where-Object { $_.Extension -in '.dll', '.so', '.pdb' })
if ($sideBySideBinaries.Count -gt 0) {
    $names = ($sideBySideBinaries | ForEach-Object { $_.Name }) -join ', '
    throw "Single-file publish left binaries beside the EXE: $names"
}

if (Test-Path -LiteralPath (Join-Path $stagingDir 'installed.marker')) {
    throw 'installed.marker must not be part of the portable package.'
}

$readme = Join-Path $repoRoot 'README.md'
if (-not (Test-Path -LiteralPath $readme -PathType Leaf)) {
    throw "README.md not found at $readme"
}
Copy-Item -LiteralPath $readme -Destination $stagingDir -Force

$notices = Join-Path $repoRoot 'THIRD-PARTY-NOTICES.md'
if (Test-Path -LiteralPath $notices -PathType Leaf) {
    Copy-Item -LiteralPath $notices -Destination $stagingDir -Force
}
elseif ($AllowMissingNotices) {
    Write-Warning 'THIRD-PARTY-NOTICES.md is missing; continuing because -AllowMissingNotices was specified.'
}
else {
    throw "THIRD-PARTY-NOTICES.md not found at $notices; it must ship with every package."
}

foreach ($licenseName in 'LICENSE', 'LICENSE.md', 'LICENSE.txt') {
    $license = Join-Path $repoRoot $licenseName
    if (Test-Path -LiteralPath $license -PathType Leaf) {
        Copy-Item -LiteralPath $license -Destination $stagingDir -Force
    }
}

if ($Sign) {
    & (Join-Path $PSScriptRoot 'Sign-BeamFiles.ps1') -Path $exePath
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $stagingDir,
    $zipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false)

$hash = (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash
$exeSizeMb = [math]::Round((Get-Item -LiteralPath $exePath).Length / 1MB, 1)
$zipSizeMb = [math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1)

Write-Host ''
Write-Host "Staged files:"
Get-ChildItem -LiteralPath $stagingDir -File -Recurse | ForEach-Object {
    Write-Host ('  {0,-36} {1,12:N0} bytes' -f $_.FullName.Substring($stagingDir.Length + 1), $_.Length)
}
Write-Host "EXE: $exePath ($exeSizeMb MB)"
Write-Host "ZIP: $zipPath ($zipSizeMb MB)"
Write-Host "SHA256 ($(Split-Path -Leaf $zipPath)) = $hash"

[pscustomobject]@{
    Runtime    = $Runtime
    Version    = $Version
    StagingDir = $stagingDir
    Executable = $exePath
    Zip        = $zipPath
    Sha256     = $hash
}
