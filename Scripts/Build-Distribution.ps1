[CmdletBinding()]
param(
    [string]$UnityPath,
    [string]$BuildProjectPath = (Join-Path $env:LOCALAPPDATA 'HorsingAround/BuildProject'),
    [ValidatePattern('^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?$')]
    [string]$Version = '1.0.0-beta.2',
    [ValidateSet('All', 'windows-x64', 'linux-x64', 'macos-universal', 'macos-x64', 'macos-arm64')]
    [string[]]$Targets = @('All')
)

# Build versioned desktop release ZIPs in an isolated Unity project.
$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repository 'Source'
$buildEntryPoint = Join-Path $PSScriptRoot 'Unity/DesktopBuild.cs'
if (!(Test-Path -LiteralPath $buildEntryPoint -PathType Leaf)) { throw "Unity build entry point not found: $buildEntryPoint" }
$cache = [IO.Path]::GetFullPath($BuildProjectPath).TrimEnd('\', '/')
$utf8 = New-Object Text.UTF8Encoding($false)
$selected = if ($Targets -contains 'All') { @('windows-x64', 'linux-x64', 'macos-universal') } else { @($Targets | Select-Object -Unique) }
$definitions = @{
    'windows-x64' = @{ Unity = 'Win64'; Module = 'windowsstandalonesupport'; Folder = 'Windows'; Player = 'HorsingAround.exe' }
    'linux-x64' = @{ Unity = 'Linux64'; Module = 'LinuxStandaloneSupport'; Folder = 'Linux'; Player = 'HorsingAround.x86_64' }
    'macos-universal' = @{ Unity = 'OSXUniversal'; Module = 'MacStandaloneSupport'; Folder = 'macos-universal'; Player = 'HorsingAround.app' }
    'macos-x64' = @{ Unity = 'OSXUniversal'; Module = 'MacStandaloneSupport'; Folder = 'macos-x64'; Player = 'HorsingAround.app' }
    'macos-arm64' = @{ Unity = 'OSXUniversal'; Module = 'MacStandaloneSupport'; Folder = 'macos-arm64'; Player = 'HorsingAround.app' }
}
function Assert-ChildPath([string]$Path, [string]$Parent) {
    $resolved = [IO.Path]::GetFullPath($Path)
    $prefix = [IO.Path]::GetFullPath($Parent).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (!$resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { throw "Unsafe output path: $resolved is not inside $Parent" }
}
function Sync-Directory([string]$Source, [string]$Destination, [string]$AllowedParent) {
    Assert-ChildPath $Destination $AllowedParent
    $copyOutput = & robocopy $Source $Destination /MIR /XJ /R:2 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) { $copyOutput | Out-Host; throw "Copy failed ($LASTEXITCODE): $Source" }
}
function Publish-File([string]$Source, [string]$Destination) {
    $temporary = $Destination + '.publishing'
    try {
        [IO.File]::Copy($Source, $temporary, $true)
        if ([IO.File]::Exists($Destination)) { [IO.File]::Replace($temporary, $Destination, [System.Management.Automation.Language.NullString]::Value) }
        else { [IO.File]::Move($temporary, $Destination) }
    } finally { if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) } }
}
function Assert-NativePackage([string]$Path, [string]$Target, [string]$ReleaseVersion) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $prefix = "HorsingAround-v$ReleaseVersion-$Target/"
        $player = switch ($Target) {
            'windows-x64' { 'HorsingAround.exe' }
            'linux-x64' { 'HorsingAround.x86_64' }
            default { 'HorsingAround.app/Contents/MacOS/HorsingAround' }
        }
        if ($Target.StartsWith('macos-', [StringComparison]::Ordinal)) {
            $plistEntry = $archive.GetEntry($prefix + 'HorsingAround.app/Contents/Info.plist')
            if (!$plistEntry) { throw 'Missing macOS Info.plist' }
            $reader = New-Object IO.StreamReader($plistEntry.Open())
            try { [xml]$plist = $reader.ReadToEnd() } finally { $reader.Dispose() }
            $name = $plist.SelectSingleNode("/plist/dict/key[.='CFBundleExecutable']/following-sibling::string[1]").InnerText
            if (!$name -or [IO.Path]::GetFileName($name) -ne $name) { throw 'Invalid macOS executable name' }
            $player = 'HorsingAround.app/Contents/MacOS/' + $name
        }
        $plugin = switch ($Target) { 'windows-x64' { '/webrtc.dll' }; 'linux-x64' { '/libwebrtc.so' }; default { '/libwebrtc.dylib' } }
        $binaries = @($archive.GetEntry($prefix + $player), @($archive.Entries | Where-Object { $_.FullName.EndsWith($plugin, [StringComparison]::OrdinalIgnoreCase) }))
        if (!$binaries[0] -or @($binaries[1]).Count -ne 1) { throw "Missing player or unique WebRTC library: $Path" }
        if (@($archive.Entries | Where-Object { !$_.FullName.StartsWith($prefix, [StringComparison]::Ordinal) -or $_.FullName -match 'DoNotShip|ButDontShipItWithYourGame' }).Count) {
            throw "Unexpected files in release archive: $Path"
        }
        foreach ($entry in @($binaries[0]) + @($binaries[1])) {
            $stream = $entry.Open()
            try {
                $header = New-Object byte[] 4096
                $read = 0
                while ($read -lt $header.Length) { $next = $stream.Read($header, $read, $header.Length - $read); if (!$next) { break }; $read += $next }
            } finally { $stream.Dispose() }
            if ($read -lt 64) { throw "Truncated executable: $($entry.FullName)" }
            $magic = [BitConverter]::ToString($header, 0, 4)
            if ($Target -eq 'windows-x64') {
                $offset = [BitConverter]::ToInt32($header, 60)
                if ($header[0] -ne 0x4d -or $header[1] -ne 0x5a -or $offset -lt 0 -or $offset + 6 -gt $read -or
                    [BitConverter]::ToUInt32($header, $offset) -ne 0x4550 -or [BitConverter]::ToUInt16($header, $offset + 4) -ne 0x8664) {
                    throw "Expected an x64 Windows PE: $($entry.FullName)"
                }
            } elseif ($Target -eq 'linux-x64') {
                if ($magic -ne '7F-45-4C-46' -or $header[4] -ne 2 -or $header[5] -ne 1 -or [BitConverter]::ToUInt16($header, 18) -ne 62) {
                    throw "Expected an x64 Linux ELF: $($entry.FullName)"
                }
            } else {
                $cpus = @()
                if ($magic -eq 'CA-FE-BA-BE' -and $header[4] -eq 0 -and $header[5] -eq 0 -and $header[6] -eq 0) {
                    for ($i = 0; $i -lt $header[7]; $i++) {
                        $at = 8 + $i * 20
                        if ($at + 4 -gt $read) { throw 'Truncated Mach-O architecture list' }
                        $cpus += ([uint32]$header[$at] -shl 24) -bor ([uint32]$header[$at + 1] -shl 16) -bor ([uint32]$header[$at + 2] -shl 8) -bor [uint32]$header[$at + 3]
                    }
                } elseif ($magic -eq 'CF-FA-ED-FE') { $cpus = @([BitConverter]::ToUInt32($header, 4)) }
                $expected = switch ($Target) { 'macos-x64' { @(0x1000007) }; 'macos-arm64' { @(0x100000c) }; default { @(0x1000007, 0x100000c) } }
                $missing = @($expected | Where-Object { $cpus -notcontains $_ })
                if ($missing.Count -or ($entry.FullName -eq $prefix + $player -and @(Compare-Object @($expected) @($cpus)).Count)) {
                    throw "Incorrect macOS architectures: $($entry.FullName)"
                }
            }
            if ($Target -ne 'windows-x64' -and ($entry.ExternalAttributes -band 0x00490000) -ne 0x00490000) {
                throw "Missing Unix executable permissions: $($entry.FullName)"
            }
        }
    } finally { $archive.Dispose() }
}
# Mirror only into a marked, dedicated cache outside the working repository.
if ($cache.StartsWith($repository + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $repository.StartsWith($cache + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $cache -eq $repository -or $cache -eq [IO.Path]::GetPathRoot($cache).TrimEnd('\')) {
    throw 'BuildProjectPath must be a dedicated directory outside the repository.'
}
$marker = Join-Path $cache '.horsing-around-build-workspace'
if ((Test-Path -LiteralPath $cache) -and !(Test-Path -LiteralPath $marker) -and @(Get-ChildItem -LiteralPath $cache -Force).Count -gt 0) {
    throw "Nonempty build cache has no ownership marker: $cache"
}
foreach ($process in Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'") {
    if ($process.CommandLine -and $process.CommandLine.IndexOf($cache, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "The build cache is open in Unity (PID $($process.ProcessId))."
    }
}
foreach ($id in $selected) {
    $player = Join-Path $project ('Builds/' + $definitions[$id].Folder + '/' + $definitions[$id].Player)
    foreach ($process in Get-CimInstance Win32_Process -Filter "Name = 'HorsingAround.exe'") {
        if ($process.ExecutablePath -eq $player) { throw "Close the running Windows build before rebuilding (PID $($process.ProcessId))." }
    }
}
$versionText = [IO.File]::ReadAllText((Join-Path $project 'ProjectSettings/ProjectVersion.txt'))
$editorVersion = [regex]::Match($versionText, '(?m)^m_EditorVersion: (.+)\r?$').Groups[1].Value.Trim()
if (!$UnityPath) { $UnityPath = Join-Path ${env:ProgramFiles} "Unity/Hub/Editor/$editorVersion/Editor/Unity.exe" }
if (!(Test-Path -LiteralPath $UnityPath)) { throw "Unity $editorVersion not found. Pass -UnityPath to its Unity.exe." }
foreach ($id in $selected) {
    $module = Join-Path (Split-Path -Parent $UnityPath) ('Data/PlaybackEngines/' + $definitions[$id].Module)
    if (!(Test-Path -LiteralPath $module)) { throw "Install Unity $editorVersion Build Support for $id in Unity Hub first." }
}
New-Item -ItemType Directory -Force -Path $cache | Out-Null
[IO.File]::WriteAllText($marker, $repository, $utf8)
Write-Host 'Synchronizing the current project into the isolated build cache...'
foreach ($directory in @('Assets', 'Packages', 'ProjectSettings')) {
    Sync-Directory (Join-Path $project $directory) (Join-Path $cache $directory) $cache
}
# Unity compiles the build entry point only in the isolated build project.
$buildEditor = Join-Path $cache 'Assets/Editor/BuildTools'
Assert-ChildPath $buildEditor $cache
New-Item -ItemType Directory -Force -Path $buildEditor | Out-Null
Copy-Item -LiteralPath $buildEntryPoint -Destination (Join-Path $buildEditor 'DesktopBuild.cs') -Force
# Fresh output directories prevent stale files from leaking between architectures.
$run = Join-Path $cache ('ReleaseWork/' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss') + '-' + [guid]::NewGuid().ToString('N').Substring(0, 8))
Assert-ChildPath $run $cache
$archives = Join-Path $run 'Archives'
$logs = Join-Path $project 'Logs'
New-Item -ItemType Directory -Force -Path $archives, $logs | Out-Null
$results = New-Object 'System.Collections.Generic.List[object]'
foreach ($id in $selected) {
    $definition = $definitions[$id]
    $output = Join-Path $run $id
    New-Item -ItemType Directory -Force -Path $output | Out-Null
    $executable = Join-Path $output $definition.Player
    $log = Join-Path $logs ("desktop-$id-build.log")
    $report = Join-Path $logs ("desktop-$id-build-report.json")
    if (Test-Path -LiteralPath $report) { [IO.File]::Delete($report) }
    $arguments = @(
        '-batchmode', '-quit', '-buildTarget', $definition.Unity,
        '-projectPath', ('"' + $cache + '"'),
        '-executeMethod', 'HorsingAround.Editor.DesktopBuild.Build',
        '-horsingAroundTarget', $id, '-horsingAroundVersion', $Version,
        '-horsingAroundBuildPath', ('"' + $executable + '"'),
        '-horsingAroundRepository', ('"' + $repository + '"'),
        '-horsingAroundArchiveDirectory', ('"' + $archives + '"'),
        '-horsingAroundReportPath', ('"' + $report + '"'),
        '-logFile', ('"' + $log + '"')
    )
    Write-Host "Building HorsingAround v$Version for $id. Log: $log"
    $unity = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
    if ($unity.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
        if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 65 | Out-Host }
        throw "Unity $id build failed (exit $($unity.ExitCode)). See $log"
    }
    $result = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
    if ($result.result -ne 'Succeeded' -or $result.errors -ne 0 -or $result.target -ne $id -or $result.version -ne $Version) { throw "Invalid build report: $report" }
    if (!(Test-Path -LiteralPath $result.archive)) { throw "Build archive missing: $report" }
    Assert-NativePackage $result.archive $id $Version
    $results.Add([pscustomobject]@{ Id = $id; Output = $output; Result = $result })
    Write-Host ("Built {0}: {1:N1} s; warnings: {2}; errors: {3}" -f $id, $result.seconds, $result.warnings, $result.errors)
}
# Publish only after every requested target built and packaged successfully.
$contentHashes = @($results | ForEach-Object { $_.Result.gameplayContentHash } | Select-Object -Unique)
if ($contentHashes.Count -ne 1 -or !$contentHashes[0]) { throw 'Platform builds have different co-op catalogs; refusing to publish incompatible peers.' }
$install = Join-Path $repository 'Install'
New-Item -ItemType Directory -Force -Path $install | Out-Null
foreach ($build in $results) {
    $published = Join-Path $project ('Builds/' + $definitions[$build.Id].Folder)
    Sync-Directory $build.Output $published (Join-Path $project 'Builds')
    $destination = Join-Path $install ([IO.Path]::GetFileName($build.Result.archive))
    Publish-File $build.Result.archive $destination
    Write-Host "ZIP: $destination"
}
# Keep editor peers on the same rebuilt content catalog as the players.
$catalog = 'Assets/Networking/Resources/CoopNetworkCatalog.asset'
Copy-Item -LiteralPath (Join-Path $cache $catalog) -Destination (Join-Path $project $catalog) -Force
# Copy only branding/version fields, preserving unrelated editor settings.
$settingsPath = Join-Path $project 'ProjectSettings/ProjectSettings.asset'
$settings = [IO.File]::ReadAllText($settingsPath)
$builtSettings = [IO.File]::ReadAllText((Join-Path $cache 'ProjectSettings/ProjectSettings.asset'))
foreach ($key in @('productName', 'bundleVersion', 'm_BuildTargetIcons', 'm_BuildTargetPlatformIcons')) {
    $pattern = '(?ms)^  ' + [regex]::Escape($key) + ':.*?(?=^  [A-Za-z_][A-Za-z0-9_]*:|\z)'
    $replacement = [regex]::Match($builtSettings, $pattern).Value
    if (!$replacement) { throw "Missing PlayerSettings field: $key" }
    $settings = [regex]::Replace($settings, $pattern, [Text.RegularExpressions.MatchEvaluator]{ param($match) $replacement })
}
[IO.File]::WriteAllText($settingsPath, [regex]::Replace($settings, '(?m)[ \t]+(?=\r?$)', ''), $utf8)
$checksums = foreach ($archive in Get-ChildItem -LiteralPath $install -Filter "HorsingAround-v$Version-*.zip" | Sort-Object Name) {
    (Get-FileHash -LiteralPath $archive.FullName -Algorithm SHA256).Hash.ToLowerInvariant() + '  ' + $archive.Name
}
[IO.File]::WriteAllLines((Join-Path $install "SHA256SUMS-v$Version.txt"), [string[]]$checksums, $utf8)
Write-Host "Ready: $($results.Count) desktop release package(s), version $Version."
