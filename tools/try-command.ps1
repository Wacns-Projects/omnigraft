#Requires -Version 7
# Tries what the installer does about the omnigraft command: a new terminal finds it, somebody who took it away isn't given it again,
# and uninstalling leaves the PATH as it was. Without OMNIGRAFT_HOME, because a copy with a folder of its own never touches the PATH.
param([Parameter(Mandatory)][string]$Setup, [Parameter(Mandatory)][string]$Version)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') { throw 'This installs OmniGraft and changes the PATH, so it only runs on GitHub.' }
$installed = Join-Path $env:LOCALAPPDATA 'OmniGraft'
$own = Join-Path $env:USERPROFILE '.omnigraft'
$words = Join-Path $own 'short-commands'
if ((Test-Path $installed) -or (Test-Path $own)) { throw 'OmniGraft is or was installed here.' }

function Read-UserPath { (Get-Item 'HKCU:\Environment').GetValue('Path', $null, 'DoNotExpandEnvironmentNames') }
function Install {
    $process = Start-Process $Setup '--silent' -PassThru
    if (-not $process.WaitForExit(120000)) { throw 'The installer took too long.' }
    foreach ($i in 1..60) { if (Test-Path (Join-Path $installed 'current/cli/omnigraft.exe')) { break }; Start-Sleep 1 }
    Start-Sleep 3
    Get-Process OmniGraft -ErrorAction Ignore | Stop-Process -Force
    Start-Sleep 2
}
function Uninstall {
    $process = Start-Process (Join-Path $installed 'Update.exe') '--silent', 'uninstall' -PassThru
    if (-not $process.WaitForExit(120000)) { throw 'Uninstalling took too long.' }
    foreach ($i in 1..60) { if (-not (Test-Path $installed)) { return }; Start-Sleep 1 }
    throw 'OmniGraft was not removed.'
}
# As a terminal that is opened now: with the PATH that Windows has saved, and not the one of this process.
function Find-Command {
    $start = [Diagnostics.ProcessStartInfo]::new("$env:SystemRoot\System32\cmd.exe", '/d /c omnigraft --version')
    $start.Environment['PATH'] = [Environment]::GetEnvironmentVariable('Path', 'Machine') + ';' + [Environment]::GetEnvironmentVariable('Path', 'User')
    $start.RedirectStandardOutput = $start.RedirectStandardError = $true
    $its = [Diagnostics.Process]::Start($start)
    $said = $its.StandardOutput.ReadToEnd().Trim()
    $its.WaitForExit()
    $its.ExitCode -eq 0 ? $said : $null
}
function Assert([bool]$Is, [string]$What) { if (-not $Is) { throw "$What The PATH is '$(Read-UserPath)'." }; Write-Host "Yes: $What" }

$home_ = $env:OMNIGRAFT_HOME
$env:OMNIGRAFT_HOME = $null
try {
    $before = Read-UserPath
    Assert ($null -eq (Find-Command)) 'No terminal finds omnigraft before.'
    Install
    Assert ((Find-Command) -match "$([regex]::Escape($Version))$") 'A new terminal finds omnigraft after installing.'
    Assert ((Read-UserPath) -eq ("$before".TrimEnd(';') + ";$words").TrimStart(';')) 'Only one folder was added, at the end.'
    Uninstall
    Assert ((Read-UserPath) -eq $before) 'Uninstalling leaves the PATH as it was.'
    Install
    & (Join-Path $installed 'current/cli/omnigraft.exe') alias omnigraft --remove
    Assert ((Read-UserPath) -eq $before -and $null -eq (Find-Command)) 'It can be taken away.'
    Install
    Assert ((Read-UserPath) -eq $before -and $null -eq (Find-Command)) 'Installing over it does not bring it back.'
    Uninstall
    Install
    Assert ((Read-UserPath) -eq $before -and $null -eq (Find-Command)) 'Installing again later does not bring it back.'
    Uninstall
}
finally {
    $env:OMNIGRAFT_HOME = $home_
    if (Test-Path $own) { Remove-Item $own -Recurse -Force }
}
