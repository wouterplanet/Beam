#Requires -Version 5.1
<#
.SYNOPSIS
    Authenticode-signs Beam binaries with signtool.exe (optional release step).

.DESCRIPTION
    Signing is optional and owner-controlled (DST-04: signing undecided). Release automation only
    calls this script when signing secrets are configured; unsigned builds are the default.

    Configuration comes from environment variables so that secrets never appear on command lines
    that are echoed into logs:
      BEAM_SIGNING_CERT_PATH      Path to a PFX code-signing certificate (required).
      BEAM_SIGNING_CERT_PASSWORD  PFX password (optional, if the PFX is protected).
      BEAM_SIGNING_TIMESTAMP_URL  RFC 3161 timestamp server (default: http://timestamp.digicert.com).
      BEAM_SIGNTOOL_PATH          Explicit signtool.exe path (default: newest Windows SDK signtool).

    Also used by the Inno Setup SignTool hook (installer\Beam.iss) to sign the setup and uninstaller.

.PARAMETER Path
    One or more files to sign.

.EXAMPLE
    $env:BEAM_SIGNING_CERT_PATH = 'C:\secure\beam.pfx'; ./tools/Sign-BeamFiles.ps1 artifacts\publish\win-x64\Beam.exe
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true, Position = 0, ValueFromRemainingArguments = $true)]
    [string[]] $Path
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Find-SignTool {
    if ($env:BEAM_SIGNTOOL_PATH) {
        if (-not (Test-Path -LiteralPath $env:BEAM_SIGNTOOL_PATH -PathType Leaf)) {
            throw "BEAM_SIGNTOOL_PATH does not exist: $env:BEAM_SIGNTOOL_PATH"
        }
        return $env:BEAM_SIGNTOOL_PATH
    }

    $kitsRoot = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $archDirs = if ($env:PROCESSOR_ARCHITECTURE -eq 'ARM64') { @('arm64', 'x64', 'x86') } else { @('x64', 'x86') }
    if (Test-Path -LiteralPath $kitsRoot) {
        $versions = Get-ChildItem -LiteralPath $kitsRoot -Directory |
            Where-Object { $_.Name -match '^\d+(\.\d+){3}$' } |
            Sort-Object { [version] $_.Name } -Descending
        foreach ($arch in $archDirs) {
            foreach ($versionDir in $versions) {
                $candidate = Join-Path $versionDir.FullName "$arch\signtool.exe"
                if (Test-Path -LiteralPath $candidate -PathType Leaf) {
                    return $candidate
                }
            }
        }
    }

    $command = Get-Command 'signtool.exe' -ErrorAction SilentlyContinue
    if ($command) {
        return $command.Source
    }
    throw 'signtool.exe was not found. Install the Windows SDK signing tools or set BEAM_SIGNTOOL_PATH.'
}

$certificate = $env:BEAM_SIGNING_CERT_PATH
if ([string]::IsNullOrWhiteSpace($certificate)) {
    throw 'BEAM_SIGNING_CERT_PATH is not set; signing is not configured.'
}
if (-not (Test-Path -LiteralPath $certificate -PathType Leaf)) {
    throw "Signing certificate not found: $certificate"
}

$files = @($Path | ForEach-Object {
        if (-not (Test-Path -LiteralPath $_ -PathType Leaf)) {
            throw "File to sign not found: $_"
        }
        (Resolve-Path -LiteralPath $_).ProviderPath
    })

$timestampUrl = if ($env:BEAM_SIGNING_TIMESTAMP_URL) { $env:BEAM_SIGNING_TIMESTAMP_URL } else { 'http://timestamp.digicert.com' }
$signTool = Find-SignTool

$signArgs = @('sign', '/fd', 'SHA256', '/td', 'SHA256', '/tr', $timestampUrl, '/d', 'Beam', '/du', 'https://github.com/wouterplanet/Beam', '/f', $certificate)
if ($env:BEAM_SIGNING_CERT_PASSWORD) {
    $signArgs += @('/p', $env:BEAM_SIGNING_CERT_PASSWORD)
}

Write-Host "Signing $($files.Count) file(s) with $signTool"
& $signTool @signArgs @files
if ($LASTEXITCODE -ne 0) {
    throw "signtool sign failed with exit code $LASTEXITCODE."
}

& $signTool verify /pa /q @files
if ($LASTEXITCODE -ne 0) {
    throw "signtool verify failed with exit code $LASTEXITCODE."
}
Write-Host 'Signature verified.'
