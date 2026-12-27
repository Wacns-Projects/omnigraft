<#
Runs one part of the tests of a project, so that several PCs can share them: test-part.ps1 tests/OmniGraft.AppTests 2 5
The parts come from the list of all tests in the build, so a new test is always in one of them. It fails when a test of
its part did not run.
#>
param([Parameter(Mandatory)][string]$Project, [Parameter(Mandatory)][int]$Part, [Parameter(Mandatory)][int]$Of)
$ErrorActionPreference = 'Stop'
if ($Part -lt 1 -or $Part -gt $Of) { throw "There is no part $Part of $Of." }

$listed = dotnet test $Project -c Release --no-build --list-tests
if ($LASTEXITCODE) { $listed; throw 'The tests could not be listed.' }
# A test with several cases stands there once for each, with the values in brackets.
$names = [string[]]@($listed | Where-Object { $_ -match '^\s{4}\S' } | ForEach-Object { ($_.Trim() -split '\(', 2)[0] } | Select-Object -Unique)
if (-not $names -or ($names -notmatch '^[\w.+]+$')) { throw "The list of tests could not be read: $(@($names -notmatch '^[\w.+]+$')[0])" }
[Array]::Sort($names, [StringComparer]::Ordinal)
$mine = @(for ($i = $Part - 1; $i -lt $names.Count; $i += $Of) { $names[$i] })
"Part $Part of ${Of}: $($mine.Count) of $($names.Count) tests"

$results = New-Item -ItemType Directory -Force (Join-Path ([IO.Path]::GetTempPath()) "omnigraft-part-$PID")
$settings = Join-Path $results 'part.runsettings'
# In a file, as the line of a command can't be this long.
"<RunSettings><RunConfiguration><TestCaseFilter>$(($mine | ForEach-Object { "FullyQualifiedName=$_" }) -join '|')</TestCaseFilter></RunConfiguration></RunSettings>" | Set-Content $settings
dotnet test $Project -c Release --no-build --settings $settings --logger 'trx;LogFileName=part.trx' --results-directory $results
if ($LASTEXITCODE) { exit $LASTEXITCODE }

$ran = [xml](Get-Content (Join-Path $results 'part.trx') -Raw)
$ran = $ran.TestRun.TestDefinitions.UnitTest.TestMethod | ForEach-Object { "$($_.className).$($_.name)" -replace '\(.*', '' } | Select-Object -Unique
$left = @($mine | Where-Object { $_ -notin $ran })
if ($left) { throw "$($left.Count) tests of this part did not run, such as $($left[0])." }
"All $($mine.Count) tests of this part ran."
