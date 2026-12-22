#Requires -Version 7
# Builds the installer, the portable zip and their checksums into artifacts/release.
param(
    # Defaults to the version in Directory.Build.props.
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string]$Version,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot
$artifacts = Join-Path $root 'artifacts'
$publish = Join-Path $artifacts 'publish'
$release = Join-Path $artifacts 'release'
if (-not $Version) {
    $Version = ([xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)).SelectSingleNode('//Version').InnerText
}

function Invoke-Checked([string]$Program, [string[]]$Arguments) {
    & $Program @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Program $($Arguments[0]) failed with exit code $LASTEXITCODE." }
}

function Publish-Project([string]$Project, [string]$Output, [string[]]$Extra) {
    Invoke-Checked dotnet (@('publish', (Join-Path $root "src/$Project/$Project.csproj"),
        '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true', '-v', 'q', '-o', $Output,
        '--artifacts-path', (Join-Path $artifacts 'build'), "-p:Version=$Version", '-p:DebugType=none') + $Extra)
}

foreach ($folder in $publish, $release) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
}

Publish-Project 'OmniGraft.App' $publish @()
# A folder of its own: OmniGraft.exe and omnigraft.exe are the same name to Windows.
Publish-Project 'OmniGraft.Cli' (Join-Path $publish 'cli') @(
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')

foreach ($exe in 'OmniGraft.exe', 'cli/omnigraft.exe') {
    if (-not (Test-Path (Join-Path $publish $exe))) { throw "$exe was not published." }
}

Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'THIRD-PARTY-NOTICES.md') $publish

# The .NET runtime is shipped inside the package, so its own notices go with it.
$licences = New-Item (Join-Path $publish 'licenses') -ItemType Directory
$packages = (& dotnet nuget locals global-packages --list) -replace '^[^:]+:\s*', ''
$runtime = Get-Content (Join-Path $publish 'OmniGraft.runtimeconfig.json') -Raw | ConvertFrom-Json
foreach ($framework in $runtime.runtimeOptions.includedFrameworks) {
    $pack = Join-Path $packages "$($framework.name).Runtime.win-x64".ToLowerInvariant() $framework.version
    $texts = Get-ChildItem $pack -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)'
    if (-not $texts) { throw "No licence found in $pack." }
    foreach ($text in $texts) { Copy-Item $text.FullName (Join-Path $licences "$($framework.name).$($text.Name)") }
}

New-Item $release -ItemType Directory | Out-Null
Compress-Archive (Join-Path $publish '*') (Join-Path $release "OmniGraft-$Version-win-x64-portable.zip")

if (-not $SkipInstaller) {
    $packed = Join-Path $artifacts 'velopack'
    if (Test-Path $packed) { Remove-Item $packed -Recurse -Force }
    # The tool manifest is found from the current folder.
    Push-Location $root
    try {
        Invoke-Checked dotnet @('tool', 'restore')
        Invoke-Checked dotnet @('vpk', 'pack', '--packId', 'OmniGraft', '--packTitle', 'OmniGraft', '--packAuthors', 'wacns',
            '--packVersion', $Version, '--packDir', $publish, '--mainExe', 'OmniGraft.exe', '--runtime', 'win-x64',
            '--icon', (Join-Path $root 'src/OmniGraft.App/Assets/OmniGraft.ico'),
            '--shortcuts', 'StartMenuRoot', '--noPortable', '--outputDir', $packed)
    }
    finally { Pop-Location }
    Copy-Item (Join-Path $packed 'OmniGraft-win-Setup.exe') (Join-Path $release "OmniGraft-$Version-win-x64-Setup.exe")
    # What installed copies look for when they check for updates. The names have to stay as they are.
    Copy-Item (Join-Path $packed "OmniGraft-$Version-full.nupkg"), (Join-Path $packed 'releases.win.json') $release
}

$sums = Get-ChildItem $release -File | Sort-Object Name |
    ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" }
# Plain line feeds, so sha256sum -c accepts it too.
[IO.File]::WriteAllText((Join-Path $release 'SHA256SUMS.txt'), ($sums -join "`n") + "`n")
Get-ChildItem $release | Select-Object Name, Length
