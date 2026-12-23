#Requires -Version 7
# Writes the opening of a release's notes: its part of CHANGELOG.md, then how to install and update.
# GitHub adds the list of pull requests, new contributors and the link to all changes below it.
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')][string]$Version,
    [Parameter(Mandatory)][string]$Out
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$changelog = (Get-Content (Join-Path $root 'CHANGELOG.md') -Raw) -replace "`r`n", "`n"
$part = [regex]::Match($changelog, "(?ms)^## $([regex]::Escape($Version))[ \t]*\n(.*?)(?=^## |\z)")
if (-not $part.Success -or -not $part.Groups[1].Value.Trim()) { throw "CHANGELOG.md says nothing about $Version." }

$blob = "https://github.com/Wacns-Projects/omnigraft/blob/v$Version"
$notes = @"
## Highlights

$($part.Groups[1].Value.Trim())

## Install or update

- **Update:** OmniGraft downloads this version by itself and asks for a restart. To get it now, choose **Check now**.
- **Install:** download ``OmniGraft-$Version-win-x64-Setup.exe`` below and run it. It isn't code-signed, so Windows
  SmartScreen warns about it. ``SHA256SUMS.txt`` lets you check the download first.
- **Portable:** unpack the whole ``win-x64`` zip and run ``OmniGraft.exe``. This copy doesn't update itself.

Read [Limits]($blob/README.md#limits) before you add an account. The [roadmap]($blob/ROADMAP.md) shows what comes next.
"@
# A release page shows every line break, unlike a file, so wrapped lines are joined again.
$notes = $notes -replace "`r`n", "`n" -replace "(?<=\S)\n +(?![-*] |\d+\. )(?=\S)", ' '
Set-Content $Out $notes -Encoding utf8NoBOM
