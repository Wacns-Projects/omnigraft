#Requires -Version 7
# Tries short commands with the published omnigraft.exe, as they only work with one file that needs nothing beside it.
# Everything is in one made-up folder, also the accounts and the command they start. Nothing is written into the PATH of the person.
param(
    [Parameter(Mandatory)][string]$Program, # the published omnigraft.exe
    [Parameter(Mandatory)][string]$Folder, # is made, and has to be on the same drive as the program
    [scriptblock]$Uninstall # removes the program while a short command runs. Without it, the commands are tried on a copy.
)

$ErrorActionPreference = 'Stop'
if (Test-Path $Folder) { throw "$Folder is there already." }
$Folder = (New-Item $Folder -ItemType Directory).FullName
$data = Join-Path $Folder 'data'
$words = Join-Path $data 'short-commands'
$aside = Join-Path $data 'short-commands-old'
$set = @{ OMNIGRAFT_HOME = $data; LOCALAPPDATA = "$Folder\local"; APPDATA = "$Folder\roaming"; USERPROFILE = "$Folder\user"; CODEX_HOME = $null
    PATH = "$words;$env:SystemRoot\System32;$env:SystemRoot\System32\WindowsPowerShell\v1.0;$PSHOME" }
$before = @{}
$running = $null

function Use-Environment([hashtable]$Values) { foreach ($name in $Values.Keys) { if ($null -eq $Values[$name]) { Remove-Item "env:$name" -ErrorAction Ignore } else { Set-Item "env:$name" $Values[$name] } } }
function Assert-That([bool]$Holds, [string]$What) { if (-not $Holds) { throw "Short commands: $What" } }
function Get-Names([string]$In) { @(Get-ChildItem $In -File -ErrorAction Ignore | ForEach-Object BaseName) }
function Invoke-Graft { $said = & $Program @args 2>&1 | Out-String; Assert-That ($LASTEXITCODE -eq 0) "'omnigraft $args' ended with $LASTEXITCODE and said: $said"; $said }
function Assert-Words([string[]]$Expected) {
    $listed = @(Invoke-Graft alias --json | ConvertFrom-Json | ForEach-Object command)
    Assert-That (-not (Compare-Object @($Expected) @(Get-Names $words))) "there should be [$Expected], but the files are [$(Get-Names $words)]."
    Assert-That (-not (Compare-Object @($Expected) $listed)) "there should be [$Expected], but the list has [$listed]."
}
function Start-Word([string]$Word) {
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $words "$Word.exe"), 'wait')
    $start.RedirectStandardInput = $start.RedirectStandardOutput = $start.CreateNoWindow = $true
    $process = [Diagnostics.Process]::Start($start)
    # The command behind it has started then.
    Assert-That ($process.StandardOutput.ReadLine() -like '*wait') "$Word didn't start its command."
    $process
}
function Stop-Word($Process) { $Process.StandardInput.WriteLine(); Assert-That ($Process.WaitForExit(20000) -and $Process.ExitCode -eq 37) 'the exit code of a command that ran on got lost.' }

foreach ($name in $set.Keys) { $before[$name] = [Environment]::GetEnvironmentVariable($name) }
try {
    # Stands in for the codex command, says what it was given and waits when it is told to.
    $source = Join-Path $Folder 'codex.cs'
    'static class Tell { static int Main(string[] all) { System.Console.WriteLine(string.Join("|", all)); if (all[all.Length - 1] == "wait") System.Console.ReadLine(); return 37; } }' | Set-Content $source
    $bin = New-Item "$Folder\local\Programs\OpenAI\Codex\bin" -ItemType Directory
    $null = New-Item $set.USERPROFILE, $set.APPDATA -ItemType Directory
    & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo "/out:$bin\codex.exe" $source
    if ($LASTEXITCODE -ne 0) { throw 'The stand-in for codex could not be made.' }

    if (-not $Uninstall) {
        $null = New-Item "$Folder\app" -ItemType Directory
        Copy-Item $Program "$Folder\app\omnigraft.exe"
        $Program = "$Folder\app\omnigraft.exe"
    }
    Use-Environment $set
    foreach ($name in 'work', 'home') { $null = Invoke-Graft add codex $name; $null = Invoke-Graft alias codex $name "codex-$name" }
    Assert-Words 'codex-work', 'codex-home'

    if ($Uninstall) {
        $running = Start-Word 'codex-home'
        # Only the folder of the accounts stays made up, or this would leave the real one alone.
        Use-Environment $before
        $env:OMNIGRAFT_HOME = $data
        & $Uninstall
        Assert-That (-not $running.HasExited) 'uninstalling ended a command that ran.'
        Assert-That ((Get-Names $words).Count -eq 0 -and (Get-Names $aside).Count -eq 1) "uninstalling left [$(Get-Names $words)] and [$(Get-Names $aside)]."
        Stop-Word $running
        Write-Host 'OmniGraft can be uninstalled while a short command runs.'
        return
    }

    $shells = @{ cmd = '/d', '/c'; powershell = '-NoProfile', '-Command'; pwsh = '-NoProfile', '-Command' }
    foreach ($shell in $shells.Keys) {
        foreach ($typed in 'codex-work', 'codex-work.exe', 'CODEX-Work') {
            $said = & $shell @($shells[$shell]) "$typed --version; exit `$LASTEXITCODE".Replace('; exit $LASTEXITCODE', $(if ($shell -eq 'cmd') { '' } else { '; exit $LASTEXITCODE' })) | Out-String
            Assert-That ($LASTEXITCODE -eq 37 -and $said.Trim().EndsWith('--version')) "$typed in $shell ended with $LASTEXITCODE and said: $said"
        }
    }

    # omnigraft.exe runs each of these itself, and another command runs beside it.
    $running = Start-Word 'codex-home'
    $null = Invoke-Graft alias codex work codex-job
    Assert-Words 'codex-job', 'codex-home'
    $null = Invoke-Graft alias codex work --remove
    Assert-Words 'codex-home'
    # The one that runs, too, also when an update took the program it was made from.
    $null = Invoke-Graft alias codex home codex-house
    Assert-Words 'codex-house'
    Copy-Item $Program "$Folder\app\new.exe"
    # Windows or a virus scanner can still look at a file that ended just now. One that stays held is a fault.
    foreach ($attempt in 1..20) { try { Remove-Item $Program; break } catch [IO.IOException] { if ($attempt -eq 20) { throw }; Start-Sleep -Milliseconds 250 } }
    Rename-Item "$Folder\app\new.exe" 'omnigraft.exe'
    $null = Invoke-Graft alias codex work codex-work
    $null = Invoke-Graft alias codex home --remove
    Assert-Words 'codex-work'
    Assert-That (-not $running.HasExited -and (Get-Names $aside).Count -eq 1) "what runs should be the only one kept, but there is [$(Get-Names $aside)]."
    Stop-Word $running

    # While the list of accounts is away for repair, a word starts nothing, and works again afterwards.
    Rename-Item "$data\accounts.json" 'accounts.away'
    $said = cmd /d /c 'codex-work --version 2>&1' | Out-String
    Assert-That ($LASTEXITCODE -ne 0 -and $said.Contains('omnigraft alias codex-work --remove')) "without its account codex-work ended with $LASTEXITCODE and said: $said"
    Rename-Item "$data\accounts.away" 'accounts.json'
    $said = cmd /d /c 'codex-work --version' | Out-String
    Assert-That ($LASTEXITCODE -eq 37) "with its account again codex-work ended with $LASTEXITCODE and said: $said"

    # Then the word omnigraft itself.
    $null = Invoke-Graft alias omnigraft
    # Its sessions run from a folder of their own, so the program can be replaced meanwhile, as an update does.
    $start = [Diagnostics.ProcessStartInfo]::new((Join-Path $words 'omnigraft.exe'), 'run codex work wait')
    $start.RedirectStandardInput = $start.RedirectStandardOutput = $start.CreateNoWindow = $true
    $running = [Diagnostics.Process]::Start($start)
    Assert-That ($running.StandardOutput.ReadLine() -like '*wait') "omnigraft run didn't start its command."
    $session = @(Get-ChildItem "$data\session-programs" -Recurse -File)
    Assert-That ($session.Count -eq 1 -and $session[0].Name -eq 'omnigraft.exe') "a session should have its own program, but there is [$($session.FullName)]."
    Copy-Item $Program "$Folder\app\new.exe"
    foreach ($attempt in 1..20) { try { Remove-Item $Program; break } catch [IO.IOException] { if ($attempt -eq 20) { throw }; Start-Sleep -Milliseconds 250 } }
    Rename-Item "$Folder\app\new.exe" 'omnigraft.exe'
    # What the window does after an update: the file of the word that still waits is taken away.
    $null = Invoke-Graft alias omnigraft --remove
    $null = Invoke-Graft alias omnigraft
    Stop-Word $running
    $said = cmd /d /c 'omnigraft mcp --setup' | Out-String
    Assert-That ($LASTEXITCODE -eq 0 -and $said.Contains('omnigraft.exe') -and -not $said.Contains('short-commands')) "omnigraft by its word ended with $LASTEXITCODE and said: $said"
    $said = cmd /d /c 'omnigraft alias omnigraft --remove' | Out-String
    Assert-That ($LASTEXITCODE -eq 0) "omnigraft can't remove its own word: $said"
    $null = Invoke-Graft alias codex-work --remove
    Assert-That (-not (Test-Path $aside) -and (Get-Names $words).Count -eq 0) "[$(Get-Names $words)] and [$(Get-Names $aside)] stayed."
    Write-Host 'Short commands work with the published program.'
}
finally {
    Use-Environment $before
    if ($running -and -not $running.HasExited) { $running.Kill($true); $running.WaitForExit() }
    Remove-Item $Folder -Recurse -Force -ErrorAction Ignore
}
