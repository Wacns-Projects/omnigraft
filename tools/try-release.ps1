#Requires -Version 7
# Tries a finished release as people will use it: starts the portable copy, updates the version before to it, and
# installs it from nothing. Installs and removes OmniGraft for real, so it only runs on GitHub's machines.
param(
    [Parameter(Mandatory)][string]$Version,
    [Parameter(Mandatory)][string]$Release, # the folder that tools/package.ps1 filled
    [Parameter(Mandatory)][string]$Before, # the installer of the version before
    [Parameter(Mandatory)][string]$Pictures,
    [ValidateSet('x64', 'arm64')][string]$Processor = 'x64',
    [string]$Other # the installer for x64, which PCs with an ARM processor run too
)

$ErrorActionPreference = 'Stop'
$system = "win-$Processor"
$channel = $Processor -eq 'x64' ? 'win' : $system
$installed = Join-Path $env:LOCALAPPDATA 'OmniGraft'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'This installs and removes OmniGraft, so it only runs on GitHub. To try a build here, start artifacts/publish/OmniGraft.exe --demo.'
}
if (Test-Path $installed) { throw 'OmniGraft is already installed here.' }
$Release = (Resolve-Path $Release).Path
$Pictures = (New-Item $Pictures -ItemType Directory -Force).FullName

# Waits for the program itself only: an installer may leave another one running.
function Invoke-Program([string]$Program, [string[]]$Arguments, [int]$Seconds = 120) {
    $process = Start-Process $Program $Arguments -PassThru
    $null = $process.Handle # or the exit code is lost
    if (-not $process.WaitForExit($Seconds * 1000)) { $process.Kill($true); throw "$Program $Arguments took more than $Seconds seconds." }
    if ($process.ExitCode -ne 0) { throw "$Program $Arguments ended with code $($process.ExitCode)." }
}

function Test-Copy([string]$Folder, [string]$Expected, [string]$Name) {
    $found = (& (Join-Path $Folder 'cli/omnigraft.exe') --version | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $found -notmatch "(^|\s)$([regex]::Escape($Expected))$") { throw "$Name should be $Expected, but the command says '$found'." }
    $about = (Get-Item (Join-Path $Folder 'OmniGraft.exe')).VersionInfo.ProductVersion -replace '\+.*'
    if ($about -ne $Expected) { throw "$Name should be $Expected, but the app is $about." }
    $picture = Join-Path $Pictures "$Name.png"
    Invoke-Program (Join-Path $Folder 'OmniGraft.exe') @('--demo', '--screenshot', "`"$picture`"", '--theme', 'light')
    # A window that shows nothing makes a far smaller picture.
    if (-not (Test-Path $picture) -or (Get-Item $picture).Length -lt 50KB) { throw "$Name doesn't draw its window." }
    Write-Host "$Name works and is $Expected."
}

function Wait-Installed([string]$Expected) {
    $list = Join-Path $installed 'current/sq.version'
    foreach ($attempt in 1..60) {
        if ((Test-Path $list) -and ([xml](Get-Content $list -Raw)).package.metadata.version -eq $Expected) { return }
        Start-Sleep 1
    }
    throw "$Expected was not installed."
}

# What the installed copy looks for from now on, and the processor that its program is for.
function Assert-Kind([string]$Kind) {
    $its = ([xml](Get-Content (Join-Path $installed 'current/sq.version') -Raw)).package.metadata.channel
    if ($its -ne ($Kind -eq 'x64' ? 'win' : "win-$Kind")) { throw "The installed copy would look for updates in '$its'." }
    $file = [IO.File]::OpenRead((Join-Path $installed 'current/OmniGraft.exe'))
    try { $machine = [Reflection.PortableExecutable.PEReader]::new($file).PEHeaders.CoffHeader.Machine } finally { $file.Dispose() }
    if ($machine -ne ($Kind -eq 'x64' ? 'Amd64' : 'Arm64')) { throw "The installed program is for $machine." }
}

function Stop-App { Get-Process OmniGraft -ErrorAction Ignore | Stop-Process -Force; Start-Sleep 2 }

# The files are whole, and installed copies are told of the right one.
# Copies that are installed already look for exactly these names.
$packageName = $Processor -eq 'x64' ? "OmniGraft-$Version-full.nupkg" : "OmniGraft-$Version-$channel-full.nupkg"
$names = 'SHA256SUMS.txt', "releases.$channel.json", $packageName, "OmniGraft-$Version-$system-Setup.exe", "OmniGraft-$Version-$system-portable.zip"
$there = (Get-ChildItem $Release -File).Name
if (Compare-Object $names $there) { throw "The release should hold $($names -join ', '), but holds $($there -join ', ')." }
$sums = Get-Content (Join-Path $Release 'SHA256SUMS.txt')
if ($sums.Count -ne $names.Count - 1) { throw 'SHA256SUMS.txt does not list every file.' }
foreach ($line in $sums) {
    $sum, $name = $line -split '  ', 2
    if ((Get-FileHash (Join-Path $Release $name) -Algorithm SHA256).Hash -ne $sum) { throw "$name does not match SHA256SUMS.txt." }
}
$package = Join-Path $Release $packageName
$offered = @((Get-Content (Join-Path $Release "releases.$channel.json") -Raw | ConvertFrom-Json).Assets)
if ($offered.Count -ne 1 -or $offered[0].Version -ne $Version -or $offered[0].FileName -ne (Split-Path $package -Leaf) -or
    $offered[0].SHA256 -ne (Get-FileHash $package -Algorithm SHA256).Hash) { throw "releases.$channel.json does not describe this package." }
Write-Host 'The files are whole.'

$portable = Join-Path $env:RUNNER_TEMP 'portable'
Expand-Archive (Join-Path $Release "OmniGraft-$Version-$system-portable.zip") $portable
Test-Copy $portable $Version 'portable'
& (Join-Path $PSScriptRoot 'try-short-commands.ps1') (Join-Path $portable 'cli/omnigraft.exe') (Join-Path $env:RUNNER_TEMP 'short')

if ((Split-Path $Before -Leaf) -notmatch "^OmniGraft-(\d+\.\d+\.\d+)-$system-Setup\.exe$") { throw "$Before isn't an installer of OmniGraft." }
$old = $Matches[1]
if ([version]$old -ge [version]$Version) { throw "$Version isn't newer than $old, so nobody would get it." }
$update = Join-Path $installed 'Update.exe'

Invoke-Program $Before @('--silent')
Wait-Installed $old
Stop-App
# As a short command that runs meanwhile: a second name of the program, in another folder. The update has to get past it.
$linked = (New-Item (Join-Path $env:LOCALAPPDATA 'og-trial-link') -ItemType Directory).FullName
$null = New-Item (Join-Path $linked 'claude-trial.exe') -ItemType HardLink -Target (Join-Path $installed 'current/cli/omnigraft.exe')
$start = [Diagnostics.ProcessStartInfo]::new((Join-Path $linked 'claude-trial.exe'), 'mcp')
$start.RedirectStandardInput = $start.RedirectStandardOutput = $start.CreateNoWindow = $true
$start.Environment['OMNIGRAFT_HOME'] = $linked
$running = [Diagnostics.Process]::Start($start)
Start-Sleep 3
if ($running.HasExited) { throw 'The second name of omnigraft.exe did not run.' }
# As those of accounts, which the updater must leave alone, or the windows of open accounts come under one button in the taskbar. It changes any other one.
$links = @{}
$shell = New-Object -ComObject WScript.Shell
foreach ($place in [Environment]::GetFolderPath('Desktop'), "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\OmniGraft trial", "$env:APPDATA\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar") {
    $null = New-Item $place -ItemType Directory -Force
    foreach ($arguments in '--open claude trial', '--minimized') {
        $link = $shell.CreateShortcut((Join-Path $place ($arguments -like '--open*' ? 'Claude (trial).lnk' : 'Trial of another.lnk')))
        $link.TargetPath = Join-Path $installed 'current\OmniGraft.exe'
        $link.Arguments = $arguments
        $link.IconLocation = "$env:WINDIR\System32\notepad.exe,0"
        $link.Save()
        $links[$link.FullName] = (Get-FileHash $link.FullName).Hash
    }
}
Invoke-Program $update @('--silent', 'apply', '--norestart', '--package', "`"$package`"")
Wait-Installed $Version
foreach ($link in $links.Keys) {
    $stayed = (Get-FileHash $link).Hash -eq $links[$link]
    if ($stayed -ne ($link -like '*Claude (trial).lnk')) { throw "The update $($stayed ? 'left alone' : 'changed') $link." }
}
$app = Start-Process (Join-Path $installed 'current/OmniGraft.exe') '--background' -PassThru
foreach ($attempt in 1..60) { if (-not (Get-Item @($links.Keys) | Where-Object IsReadOnly)) { break }; Start-Sleep 1 }
if (Get-Item @($links.Keys) | Where-Object IsReadOnly) { throw 'After its start, the shortcuts of accounts still are only for reading.' }
$app | Stop-Process -Force
Remove-Item @($links.Keys)
Write-Host 'The update left the shortcuts of accounts alone.'
Assert-Kind $Processor
Test-Copy (Join-Path $installed 'current') $Version "updated-from-$old"
if ($running.HasExited) { throw 'The update ended a short command that ran.' }
$running.StandardInput.Close()
if (-not $running.WaitForExit(20000)) { $running.Kill() }
Remove-Item $linked -Recurse -Force
Stop-App

& (Join-Path $PSScriptRoot 'try-short-commands.ps1') (Join-Path $installed 'current/cli/omnigraft.exe') (Join-Path $env:LOCALAPPDATA 'og-trial') {
    Invoke-Program $update @('--silent', 'uninstall')
    # The folder itself goes a few seconds after the program has ended, and would take a new installation with it.
    foreach ($attempt in 1..60) { if (-not (Test-Path $installed)) { break }; Start-Sleep 1 }
    if (Test-Path $installed) { throw "OmniGraft was removed, but left $((Get-ChildItem $installed -Recurse -Name) -join ', ')." }
    Write-Host "Removed after $attempt seconds."
}

# As for a person: with OMNIGRAFT_HOME it would leave their profile alone.
$env:OMNIGRAFT_HOME = $null
if ($Other) {
    # Somebody who has the copy for x64 there gets the one that fits by installing it over that.
    Invoke-Program $Other @('--silent')
    Wait-Installed $Version
    Assert-Kind 'x64'
    Test-Copy (Join-Path $installed 'current') $Version 'installed-x64'
    Stop-App
}
Invoke-Program (Join-Path $Release "OmniGraft-$Version-$system-Setup.exe") @('--silent')
Wait-Installed $Version
Assert-Kind $Processor
Test-Copy (Join-Path $installed 'current') $Version 'installed'

# Only installing sets up Tab, and only where PowerShell reads a profile. It is tried in new windows, with the PATH that Windows has now.
# A new PowerShell says where its profile is: Windows still gives this one the made-up folders of the trial before.
$profiles = foreach ($shell in 'pwsh', 'powershell') { (& $shell -NoProfile -NoLogo -Command '$PROFILE.CurrentUserCurrentHost' | Out-String).Trim() }
if (@($profiles | Where-Object { $_ -and [IO.Path]::IsPathRooted($_) }).Count -ne 2) { throw "PowerShell says that its profiles are [$($profiles -join '] and [')]." }
function Get-Lines([string]$File) { @(Get-Content $File -ErrorAction Ignore | Where-Object { $_ -like 'Register-ArgumentCompleter*omnigraft*# OmniGraft' }).Count }
if ((Get-Lines $profiles[0]) -ne 1) {
    $its = Join-Path $env:USERPROFILE '.omnigraft'
    throw "The installer did not set up Tab for PowerShell 7 in $($profiles[0]). For this script, Documents is '$([Environment]::GetFolderPath('MyDocuments'))'. Its list: $(Get-Content (Join-Path $its 'short-commands.json') -Raw -ErrorAction Ignore). PATH: $([Environment]::GetEnvironmentVariable('PATH', 'User')). Policies: $(pwsh -NoProfile -Command 'Get-ExecutionPolicy -List | Out-String')"
}
$env:PATH = [Environment]::GetEnvironmentVariable('PATH', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('PATH', 'User')
$ask = "[Management.Automation.CommandCompletion]::CompleteInput('omnigraft comp', 14, `$null).CompletionMatches.CompletionText"
foreach ($shell in @(@('pwsh', $profiles[0]), @('powershell', $profiles[1]))) {
    if ((Get-Lines $shell[1]) -eq 0) { Write-Host "Nothing was added for $($shell[0])."; continue }
    $said = (& $shell[0] -NoLogo -Command $ask 2>&1 | Out-String).Trim()
    if ($said -ne 'completion') { throw "Tab in $($shell[0]) offers '$said'." }
    Write-Host "Tab works in $($shell[0])."
}
Stop-App
Invoke-Program $update @('--silent', 'uninstall')
foreach ($file in $profiles) { if (Get-Lines $file) { throw "Uninstalling left the line for Tab in $file." } }
Write-Host 'Uninstalling took the line for Tab out.'
