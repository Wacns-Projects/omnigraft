#Requires -Version 7
# Builds the installer, the portable zip and their checksums into artifacts/release.
param(
    # Defaults to the version in Directory.Build.props.
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$')]
    [string]$Version,
    [ValidateSet('x64', 'arm64')][string]$Processor = 'x64',
    # Packs the same files once more as this version, into artifacts/before, to have something that can be updated.
    [ValidatePattern('^(\d+\.\d+\.\d+)?$')][string]$Before,
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$system = "win-$Processor"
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
        '-c', 'Release', '-r', $system, '--self-contained', 'true', '-v', 'q', '-o', $Output,
        '--artifacts-path', (Join-Path $artifacts 'build'), "-p:Version=$Version", '-p:DebugType=none') + $Extra)
}

foreach ($folder in $publish, $release) {
    if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
}

Publish-Project 'OmniGraft.App' $publish @()
# A folder of its own: OmniGraft.exe and omnigraft.exe are the same name to Windows.
Publish-Project 'OmniGraft.Cli' (Join-Path $publish 'cli') @(
    '-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true')

$speech = Join-Path $publish 'runtimes'
$whisper = 'whisper.dll', 'ggml-whisper.dll', 'ggml-base-whisper.dll', 'ggml-cpu-whisper.dll'
foreach ($file in $whisper) {
    if (-not (Test-Path (Join-Path $speech "$system/$file"))) { throw "$file was not published." }
}
foreach ($other in 'win-x86', 'win-x64', 'win-arm64' -ne $system) { if (Test-Path (Join-Path $speech $other)) { throw "The files for $other should not be published." } }

# The part that recognises speech needs these, and a new Windows doesn't have them. They have to be in its own folder:
# .NET loads it by its full path, and Windows then looks there and in System32, but not beside the program.
$needed = 'msvcp140.dll', 'vcruntime140.dll', 'vcruntime140_1.dll', 'vcomp140.dll'
$finder = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio/Installer/vswhere.exe'
$studios = @(& $finder -products * -latest -property installationPath)
if ($LASTEXITCODE -ne 0 -or -not $studios) { throw 'Visual Studio or its build tools are needed for the C++ files.' }
$redist = Get-ChildItem (Join-Path $studios[0] 'VC/Redist/MSVC') -Directory | Where-Object Name -Match '^\d+\.\d+\.\d+$' | Sort-Object { [version]$_.Name } -Descending
foreach ($file in $needed) {
    $found = $redist | ForEach-Object { Get-ChildItem (Join-Path $_.FullName "$Processor/Microsoft.VC*.*") -Directory } | Where-Object Name -Match '\.(CRT|OpenMP)$' |
        ForEach-Object { Get-ChildItem $_.FullName -File -Filter $file } | Select-Object -First 1
    if (-not $found) { throw "$file was not found in Visual Studio." }
    Copy-Item $found.FullName (Join-Path $speech $system)
}

foreach ($exe in 'OmniGraft.exe', 'cli/omnigraft.exe') {
    if (-not (Test-Path (Join-Path $publish $exe))) { throw "$exe was not published." }
}
# Without one of these every terminal in OmniGraft would stay empty.
foreach ($file in 'index.html', 'terminal.js', 'lib/xterm.js', 'lib/xterm.css', 'lib/addon-fit.js', 'lib/addon-web-links.js') {
    if (-not (Test-Path (Join-Path $publish "TerminalPage/$file"))) { throw "TerminalPage/$file was not published." }
}

Copy-Item (Join-Path $root 'LICENSE'), (Join-Path $root 'THIRD-PARTY-NOTICES.md') $publish

# The .NET runtime is shipped inside the package, so its own notices go with it.
$licences = New-Item (Join-Path $publish 'licenses') -ItemType Directory
$packages = (& dotnet nuget locals global-packages --list) -replace '^[^:]+:\s*', ''
$runtime = Get-Content (Join-Path $publish 'OmniGraft.runtimeconfig.json') -Raw | ConvertFrom-Json
foreach ($framework in $runtime.runtimeOptions.includedFrameworks) {
    $pack = Join-Path $packages "$($framework.name).Runtime.$system".ToLowerInvariant() $framework.version
    $texts = Get-ChildItem $pack -File | Where-Object Name -Match '^(LICENSE|THIRD-PARTY-NOTICES)'
    if (-not $texts) { throw "No licence found in $pack." }
    foreach ($text in $texts) { Copy-Item $text.FullName (Join-Path $licences "$($framework.name).$($text.Name)") }
}

# Looks into the finished package, whatever went wrong before. Without one of these files dictation can't work.
function Assert-Speech([string]$Package) {
    $zip = [IO.Compression.ZipFile]::OpenRead($Package)
    try { $there = @($zip.Entries | Where-Object Length -GT 0 | ForEach-Object { $_.FullName.Replace('\', '/') }) }
    finally { $zip.Dispose() }
    $missing = @($whisper + $needed | Where-Object { $file = $_; -not ($there | Where-Object { "/$_".EndsWith("/runtimes/$system/$file", 'OrdinalIgnoreCase') }) })
    if ($missing) { throw "$(Split-Path $Package -Leaf) can't be published. These files for dictation are missing: $($missing -join ', ')." }
}

New-Item $release -ItemType Directory | Out-Null
Compress-Archive (Join-Path $publish '*') (Join-Path $release "OmniGraft-$Version-$system-portable.zip")
Assert-Speech (Join-Path $release "OmniGraft-$Version-$system-portable.zip")

# Each kind of processor has a channel of its own, which an installed copy never leaves. The one for x64 has always been "win".
$channel = $Processor -eq 'x64' ? 'win' : $system
function New-Installer([string]$As) {
    $packed = Join-Path $artifacts 'velopack'
    if (Test-Path $packed) { Remove-Item $packed -Recurse -Force }
    # The tool manifest is found from the current folder.
    Push-Location $root
    try {
        Invoke-Checked dotnet @('tool', 'restore')
        Invoke-Checked dotnet @('vpk', 'pack', '--packId', 'OmniGraft', '--packTitle', 'OmniGraft', '--packAuthors', 'wacns',
            '--packVersion', $As, '--packDir', $publish, '--mainExe', 'OmniGraft.exe', '--runtime', $system, '--channel', $channel,
            '--icon', (Join-Path $root 'src/OmniGraft.App/Assets/OmniGraft.ico'),
            '--shortcuts', 'StartMenuRoot', '--noPortable', '--outputDir', $packed)
    }
    finally { Pop-Location }
    $packed
}

if (-not $SkipInstaller) {
    if ($Before) {
        $packed = (New-Installer $Before)[-1]
        $old = New-Item (Join-Path $artifacts 'before') -ItemType Directory -Force
        Copy-Item (Join-Path $packed "OmniGraft-$channel-Setup.exe") (Join-Path $old "OmniGraft-$Before-$system-Setup.exe")
    }
    $packed = (New-Installer $Version)[-1]
    Copy-Item (Join-Path $packed "OmniGraft-$channel-Setup.exe") (Join-Path $release "OmniGraft-$Version-$system-Setup.exe")
    # What installed copies look for when they check for updates. The names have to stay as they are.
    $package = $Processor -eq 'x64' ? "OmniGraft-$Version-full.nupkg" : "OmniGraft-$Version-$channel-full.nupkg"
    Copy-Item (Join-Path $packed $package), (Join-Path $packed "releases.$channel.json") $release
    # The installer holds the same package.
    Assert-Speech (Join-Path $release $package)
}

$sums = Get-ChildItem $release -File | Sort-Object Name |
    ForEach-Object { "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)" }
# Plain line feeds, so sha256sum -c accepts it too.
[IO.File]::WriteAllText((Join-Path $release 'SHA256SUMS.txt'), ($sums -join "`n") + "`n")
Get-ChildItem $release | Select-Object Name, Length
