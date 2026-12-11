#Requires -Version 5.1
<#
.SYNOPSIS
    Fails when NuGet reports a known-vulnerable direct or transitive package.

.DESCRIPTION
    Runs `dotnet list <target> package --vulnerable --include-transitive --format json`, prints every
    finding and exits non-zero when any finding is at or above -MinimumSeverity, or when the command
    reports an error (for example a missing assets file). Used by CI and the release workflow.

.PARAMETER Target
    Solution or project to scan. Default: Beam.slnx in the repository root.

.PARAMETER MinimumSeverity
    Lowest advisory severity that fails the check. Default: low (any vulnerability fails).

.PARAMETER NoRestore
    Pass --no-restore (requires a prior restore).

.EXAMPLE
    ./tools/Test-VulnerablePackages.ps1 -NoRestore
#>
[CmdletBinding()]
param(
    [string] $Target,

    [ValidateSet('Low', 'Moderate', 'High', 'Critical')]
    [string] $MinimumSeverity = 'Low',

    [switch] $NoRestore
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$repoRoot = Split-Path -Parent $PSScriptRoot
if (-not $Target) {
    $Target = Join-Path $repoRoot 'Beam.slnx'
}

$severityRank = @{ 'low' = 0; 'moderate' = 1; 'high' = 2; 'critical' = 3 }
$threshold = $severityRank[$MinimumSeverity.ToLowerInvariant()]

function Get-OptionalProperty($Object, [string] $Name) {
    if ($null -ne $Object -and $Object.PSObject.Properties.Name -contains $Name) {
        return $Object.$Name
    }
    return $null
}

$listArgs = @('list', $Target, 'package', '--vulnerable', '--include-transitive', '--format', 'json')
if ($NoRestore) {
    $listArgs += '--no-restore'
}

$output = & dotnet @listArgs 2>&1 | ForEach-Object { "$_" }
$exitCode = $LASTEXITCODE
$text = $output -join "`n"
$jsonStart = $text.IndexOf('{')
if ($jsonStart -lt 0) {
    Write-Host $text
    throw "dotnet list package --vulnerable produced no JSON report (exit code $exitCode)."
}

# dotnet exits non-zero when a project cannot be scanned; the JSON report lists why.
$report = $text.Substring($jsonStart) | ConvertFrom-Json
$problems = @()
$findings = @()

foreach ($problem in @(Get-OptionalProperty $report 'problems')) {
    if ($null -ne $problem) {
        $problems += "$((Get-OptionalProperty $problem 'project')): $((Get-OptionalProperty $problem 'text'))"
    }
}

foreach ($project in @(Get-OptionalProperty $report 'projects')) {
    if ($null -eq $project) { continue }
    $projectName = Split-Path -Leaf $project.path
    foreach ($framework in @(Get-OptionalProperty $project 'frameworks')) {
        if ($null -eq $framework) { continue }
        $packages = @(Get-OptionalProperty $framework 'topLevelPackages') + @(Get-OptionalProperty $framework 'transitivePackages')
        foreach ($package in $packages) {
            if ($null -eq $package) { continue }
            $version = Get-OptionalProperty $package 'resolvedVersion'
            foreach ($vulnerability in @(Get-OptionalProperty $package 'vulnerabilities')) {
                if ($null -eq $vulnerability) { continue }
                $severity = "$($vulnerability.severity)"
                $rank = $severityRank[$severity.ToLowerInvariant()]
                $findings += [pscustomobject]@{
                    Project   = $projectName
                    Framework = $framework.framework
                    Package   = $package.id
                    Version   = $version
                    Severity  = $severity
                    Advisory  = $vulnerability.advisoryurl
                    # Unknown severities fail closed.
                    Fails     = ($null -eq $rank -or $rank -ge $threshold)
                }
            }
        }
    }
}

if ($problems.Count -gt 0) {
    $problems | ForEach-Object { Write-Host "::error::$_" }
    throw 'dotnet list package reported problems; the vulnerability scan is incomplete.'
}

if ($findings.Count -eq 0) {
    if ($exitCode -ne 0) {
        Write-Host $text
        throw "dotnet list package --vulnerable failed (exit code $exitCode)."
    }
    Write-Host "No vulnerable packages reported for $Target."
    return
}

$findings | Sort-Object Package, Version -Unique | Format-Table Project, Framework, Package, Version, Severity, Advisory -AutoSize | Out-String -Width 4096 | Write-Host
$failing = @($findings | Where-Object { $_.Fails })
if ($failing.Count -gt 0) {
    throw "$($failing.Count) vulnerable package finding(s) at or above severity '$MinimumSeverity'."
}
Write-Warning "Vulnerable packages below severity '$MinimumSeverity' were reported."
