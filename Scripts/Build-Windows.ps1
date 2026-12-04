[CmdletBinding()]
param(
    [string]$UnityPath,
    [string]$BuildProjectPath = (Join-Path $env:LOCALAPPDATA 'HorsingAround/BuildProject')
)

$ErrorActionPreference = 'Stop'
$repository = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$project = Join-Path $repository 'TurkuAMK LCNC project'
$cache = [IO.Path]::GetFullPath($BuildProjectPath).TrimEnd('\', '/')
$utf8 = New-Object Text.UTF8Encoding($false)
$published = Join-Path $project 'Builds/Windows'
$publishedExe = Join-Path $published 'HorsingAround.exe'
foreach ($process in Get-CimInstance Win32_Process -Filter "Name = 'HorsingAround.exe'") {
    if ($process.ExecutablePath -eq $publishedExe) {
        throw "Close the running Windows build before rebuilding (PID $($process.ProcessId))."
    }
}

function Assert-ChildPath([string]$Path, [string]$Parent) {
    $resolved = [IO.Path]::GetFullPath($Path)
    $prefix = [IO.Path]::GetFullPath($Parent).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if (!$resolved.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Unsafe output path: $resolved is not inside $Parent"
    }
}

function Sync-Directory([string]$Source, [string]$Destination, [string]$AllowedParent) {
    Assert-ChildPath $Destination $AllowedParent
    $copyOutput = & robocopy $Source $Destination /MIR /XJ /R:2 /W:1 /NFL /NDL /NJH /NJS /NP
    if ($LASTEXITCODE -ge 8) {
        $copyOutput | Out-Host
        throw "Copy failed ($LASTEXITCODE): $Source"
    }
}

# Only mirror into a dedicated cache, never into the working repository or an ancestor.
if ($cache.StartsWith($repository + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $repository.StartsWith($cache + '\', [StringComparison]::OrdinalIgnoreCase) -or
    $cache -eq $repository -or $cache -eq [IO.Path]::GetPathRoot($cache).TrimEnd('\')) {
    throw 'BuildProjectPath must be a dedicated directory outside the repository.'
}
$marker = Join-Path $cache '.horsing-around-build-workspace'
if ((Test-Path -LiteralPath $cache) -and !(Test-Path -LiteralPath $marker) -and
    @(Get-ChildItem -LiteralPath $cache -Force).Count -gt 0) {
    throw "Nonempty build cache has no ownership marker: $cache"
}
foreach ($process in Get-CimInstance Win32_Process -Filter "Name = 'Unity.exe'") {
    if ($process.CommandLine -and $process.CommandLine.IndexOf($cache, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
        throw "The build cache is open in Unity (PID $($process.ProcessId))."
    }
}

$versionText = [IO.File]::ReadAllText((Join-Path $project 'ProjectSettings/ProjectVersion.txt'))
$version = [regex]::Match($versionText, '(?m)^m_EditorVersion: (.+)\r?$').Groups[1].Value.Trim()
if (!$UnityPath) {
    $UnityPath = Join-Path ${env:ProgramFiles} "Unity/Hub/Editor/$version/Editor/Unity.exe"
}
if (!(Test-Path -LiteralPath $UnityPath)) { throw "Unity $version not found. Pass -UnityPath to its Unity.exe." }

New-Item -ItemType Directory -Force -Path $cache | Out-Null
[IO.File]::WriteAllText($marker, $repository, $utf8)
Write-Host 'Synchronizing current project into the isolated build cache...'
foreach ($directory in @('Assets', 'Packages', 'ProjectSettings')) {
    Sync-Directory (Join-Path $project $directory) (Join-Path $cache $directory) $cache
}

$output = Join-Path $cache 'Builds/Windows'
Assert-ChildPath $output $cache
if (Test-Path -LiteralPath $output) { Remove-Item -LiteralPath $output -Recurse -Force }
New-Item -ItemType Directory -Force -Path $output | Out-Null
$logs = Join-Path $project 'Logs'
New-Item -ItemType Directory -Force -Path $logs | Out-Null
$log = Join-Path $logs 'windows-build.log'
$report = Join-Path $logs 'windows-build-report.json'
if (Test-Path -LiteralPath $report) { Remove-Item -LiteralPath $report }
$executable = Join-Path $output 'HorsingAround.exe'
$arguments = @(
    '-batchmode', '-quit', '-buildTarget', 'Win64',
    '-projectPath', ('"' + $cache + '"'),
    '-executeMethod', 'HorsingAround.Editor.WindowsBuild.Build',
    '-horsingAroundBuildPath', ('"' + $executable + '"'),
    '-horsingAroundRepository', ('"' + $repository + '"'),
    '-horsingAroundReportPath', ('"' + $report + '"'),
    '-logFile', ('"' + $log + '"')
)
Write-Host "Building HorsingAround.exe with Unity $version. Log: $log"
$unity = Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru -Wait
if ($unity.ExitCode -ne 0 -or !(Test-Path -LiteralPath $report)) {
    if (Test-Path -LiteralPath $log) { Get-Content -LiteralPath $log -Tail 65 | Out-Host }
    throw "Unity build failed (exit $($unity.ExitCode)). See $log"
}
$result = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json
if ($result.result -ne 'Succeeded' -or $result.errors -ne 0) { throw "Build failed: $report" }

# Publish the playable folder only after Unity and the ZIP step both succeeded.
Sync-Directory $output $published (Join-Path $project 'Builds')

# The build preprocessor refreshes this catalog in the isolated project. Keep
# editor peers on the same content handshake as the newly published player.
$catalogRelativePath = 'Assets/Networking/Resources/CoopNetworkCatalog.asset'
$builtCatalogPath = Join-Path $cache $catalogRelativePath
if (Test-Path -LiteralPath $builtCatalogPath) {
    Copy-Item -LiteralPath $builtCatalogPath -Destination (Join-Path $project $catalogRelativePath)
}

# Keep the project's branding in sync, without overwriting unrelated editor changes.
$settingsPath = Join-Path $project 'ProjectSettings/ProjectSettings.asset'
$settings = [IO.File]::ReadAllText($settingsPath)
$builtSettings = [IO.File]::ReadAllText((Join-Path $cache 'ProjectSettings/ProjectSettings.asset'))
foreach ($key in @('productName', 'm_BuildTargetIcons', 'm_BuildTargetPlatformIcons')) {
    $pattern = '(?ms)^  ' + [regex]::Escape($key) + ':.*?(?=^  [A-Za-z_][A-Za-z0-9_]*:|\z)'
    $replacement = [regex]::Match($builtSettings, $pattern).Value
    if (!$replacement) { throw "Missing PlayerSettings field: $key" }
    $settings = [regex]::Replace($settings, $pattern, [Text.RegularExpressions.MatchEvaluator]{ param($match) $replacement })
}
$settings = [regex]::Replace($settings, '(?m)[ \t]+(?=\r?$)', '')
[IO.File]::WriteAllText($settingsPath, $settings, $utf8)
Write-Host "Ready: $(Join-Path $published 'HorsingAround.exe')"
Write-Host "ZIP: $($result.archive)"
Write-Host "Build: $($result.seconds.ToString('0.0')) s; warnings: $($result.warnings); errors: $($result.errors)"
