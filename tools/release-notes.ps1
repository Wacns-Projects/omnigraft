#Requires -Version 7
# Writes the opening of a release's notes: its part of CHANGELOG.md, then how to install and update.
# GitHub adds the list of pull requests, new contributors and the link to all changes below it.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version,
    # The version before it, for those who read these notes. What came between them is told too.
    [ValidatePattern('^(\d+\.\d+\.\d+)?$')][string]$Since,
    # The test versions that came out, with spaces between them.
    [string]$Tests,
    [switch]$Test,
    # GitHub had no PCs with an ARM processor, so there are no files for those.
    [switch]$WithoutArm,
    [Parameter(Mandatory)][string]$Out
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$changelog = (Get-Content (Join-Path $root 'CHANGELOG.md') -Raw) -replace "`r`n", "`n"
function Get-Part([string]$Of) { [regex]::Match($changelog, "(?ms)^## $([regex]::Escape($Of))[ \t]*\n(.*?)(?=^## |\z)").Groups[1].Value.Trim() }
$part = Get-Part $Version
if (-not $part) { throw "CHANGELOG.md says nothing about $Version." }
if ($Since) {
    foreach ($between in [regex]::Matches($changelog, '(?m)^## (\d+\.\d+\.\d+)[ \t]*$').ForEach({ $_.Groups[1].Value })) {
        if ([version]$between -gt [version]$Since -and [version]$between -lt [version]$Version) {
            # Any other number never came out by itself.
            $heading = $between -in $Tests.Split(' ') ? "Before that, in the test version $between" : "Also new, from $between"
            $part += "`n`n### $heading`n`n$(Get-Part $between)"
        }
    }
}

$opening = $Test ? "This is a test version: it isn't out for everybody yet and can have faults that nobody has found. If you turn test versions off again, OmniGraft keeps this one until a newer version is out for everybody.`n`n" : ''
$update = $Test ? 'turn on **Settings > Windows and updates > Get test versions**. OmniGraft then finds this version by itself.' :
    'OmniGraft downloads this version by itself and asks for a restart. To get it now, choose **Check now**.'

$arm = $WithoutArm ? "- **PC with an ARM processor**: this version has no files of its own for it. If you have the one for ARM, OmniGraft stays as it is until the next version that has them." :
    "- **PC with an ARM processor**, such as a Snapdragon: take the file with ``win-arm64`` in its name instead. If you have the other one there, install this over it. Your accounts and settings stay."

$blob = "https://github.com/Wacns-Projects/omnigraft/blob/v$Version"
$notes = @"
$opening## Highlights

$part

## Install or update

- **Update:** $update
- **Install:** download ``OmniGraft-$Version-win-x64-Setup.exe`` below and run it. It isn't code-signed, so Windows
  SmartScreen warns about it. ``SHA256SUMS.txt`` lets you check the download first.
  ``OmniGraft-Setup.exe`` is the same file under a name that never changes, for links.
$arm
- **Portable:** unpack the whole ``portable`` zip for your processor and run ``OmniGraft.exe``. This copy doesn't update itself.

Read [Limits]($blob/README.md#limits) before you add an account. The [roadmap]($blob/ROADMAP.md) shows what comes next.
"@
# A release page shows every line break, unlike a file, so wrapped lines are joined again.
$notes = $notes -replace "`r`n", "`n" -replace "(?<=\S)\n +(?![-*] |\d+\. )(?=\S)", ' '
Set-Content $Out $notes -Encoding utf8NoBOM
