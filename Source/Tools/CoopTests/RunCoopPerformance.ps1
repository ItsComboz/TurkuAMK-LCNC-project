param(
    [string] $UnityPath = 'C:/Program Files/Unity/Hub/Editor/6000.6.4f1/Editor/Unity.exe',
    [string] $WorkRoot = (Join-Path $env:TEMP 'LCNC-MergeVerification-CoopPerformance'),
    [string] $BenchmarkPlayer,
    [switch] $Uncapped,
    [switch] $BossStress,
    [switch] $AsyncGpu,
    [ValidateRange(640, 3840)][int] $Width = 1280,
    [ValidateRange(360, 2160)][int] $Height = 720,
    [string] $IceServersPath,
    [switch] $ForceRelay,
    [switch] $RequireStun,
    [ValidateSet('Default', 'Direct3D11')][string] $GraphicsApi = 'Default'
)

# Two native peers, live AI, fixed world seed, then host returns to the lobby.
# Includes a forced camera/UI render (1280x720 by default) and GPU readback,
# so hidden/batch windows cannot produce fake GPU results. -AsyncGpu keeps the
# readback asynchronous; the default deliberately waits for a one-pixel readback.
# This is a conservative stress workload, not a claim about every low-end device.
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$WorkRoot = [IO.Path]::GetFullPath($WorkRoot)
$tempRoot = [IO.Path]::GetFullPath($env:TEMP).TrimEnd('\') + '\'
if (!$WorkRoot.StartsWith($tempRoot, [StringComparison]::OrdinalIgnoreCase) -or
    $WorkRoot.StartsWith($projectRoot, [StringComparison]::OrdinalIgnoreCase)) { throw 'Use an isolated temporary workspace' }
New-Item -ItemType Directory -Path $WorkRoot -Force | Out-Null
$logs = Join-Path $WorkRoot 'Logs'
New-Item -ItemType Directory -Path $logs -Force | Out-Null
function Wait-Checked($Process, [string] $Log, [string] $Marker) {
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    while (!$Process.HasExited -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if (!$Process.HasExited) { $Process.Kill(); throw "Timed out: $Log" }
    if ($Process.ExitCode -ne 0 -or !(Select-String -LiteralPath $Log -SimpleMatch $Marker -Quiet)) { throw "Failed: $Log" }
}
if (!$BenchmarkPlayer) {
    $clone = Join-Path $WorkRoot 'Project'
    $marker = Join-Path $clone '.horsing-around-build-workspace'
    if ((Test-Path -LiteralPath $clone) -and !(Test-Path -LiteralPath $marker)) { throw 'Refusing to overwrite an unowned project' }
    New-Item -ItemType Directory -Path $clone -Force | Out-Null
    New-Item -ItemType File -Path $marker -Force | Out-Null
    foreach ($folder in @('Assets','Packages','ProjectSettings')) {
        & robocopy (Join-Path $projectRoot $folder) (Join-Path $clone $folder) /E /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP /XX | Out-Null
        if ($LASTEXITCODE -gt 7) { throw "Could not copy $folder" }
    }
    $editor = Join-Path $clone 'Assets/Editor'
    $runtime = Join-Path $clone 'Assets/CoopBenchmark'
    New-Item -ItemType Directory -Path $editor,$runtime -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Unity/CoopPerformanceBuild.cs') -Destination $editor -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Runtime/CoopPerformancePlayer.cs') -Destination $runtime -Force
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Runtime/CoopIceTestConfiguration.cs') -Destination $runtime -Force
    $output = Join-Path $WorkRoot 'Player'
    New-Item -ItemType Directory -Path $output -Force | Out-Null
    New-Item -ItemType File -Path (Join-Path $output '.coop-benchmark') -Force | Out-Null
    $log = Join-Path $logs 'build.log'
    $process = Start-Process $UnityPath -ArgumentList @('-batchmode','-quit','-projectPath',('"'+$clone+'"'),
        '-executeMethod','CoopPerformanceBuild.Build','-coopTestDirectory',('"'+$output+'"'),'-logFile',('"'+$log+'"')) -WindowStyle Hidden -PassThru
    Wait-Checked $process $log 'COOP_PERF_BUILD_PASS'
    $BenchmarkPlayer = Join-Path $output 'HorsingAround.exe'
}
if (!(Test-Path -LiteralPath $BenchmarkPlayer)) { throw 'Benchmark executable not found' }
$pair = Join-Path $WorkRoot ('Pair-'+[guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $pair | Out-Null
$processes = @()
try {
    foreach ($role in @('Host','Guest')) {
        $log = Join-Path $logs ($role+'.log')
        $arguments = @('-batchmode','-screen-width',"$Width",'-screen-height',"$Height",'-screen-fullscreen','0',
            ('-coopBenchmark'+$role),'-coopTestDirectory',('"'+$pair+'"'),'-logFile',('"'+$log+'"'))
        if (!$Uncapped) { $arguments += '-coopBenchmark60' }
        if ($BossStress) { $arguments += '-coopBenchmarkBoss' }
        if ($AsyncGpu) { $arguments += '-coopBenchmarkAsyncGpu' }
        if ($IceServersPath) { $arguments += @('-coopIceServersJson', ('"'+[IO.Path]::GetFullPath($IceServersPath)+'"')) }
        if ($ForceRelay) { $arguments += '-coopForceRelay' }
        if ($RequireStun) { $arguments += '-coopRequireStun' }
        if ($GraphicsApi -eq 'Direct3D11') { $arguments += '-force-d3d11' }
        $process = Start-Process $BenchmarkPlayer -ArgumentList $arguments -WindowStyle Hidden -PassThru
        $processes += [pscustomobject]@{ Process=$process; Log=$log }
    }
    foreach ($entry in $processes) { Wait-Checked $entry.Process $entry.Log 'COOP_PERF_PASS' }
    Get-ChildItem -LiteralPath $pair -Filter '*.json' | ForEach-Object {
        $r = Get-Content -LiteralPath $_.FullName -Raw | ConvertFrom-Json
        if ($r.replicaBrainViolations -gt 0 -or $r.hitTimeouts -gt 0 -or $r.gpuBacklogFrames -gt 0 -or $r.frames -lt 1) {
            throw "Benchmark correctness/backpressure check failed: $($_.Name)"
        }
        [pscustomobject]@{ Peer=$r.peer; Scenario=$r.scenario; Frames=$r.frames; P90ms=$r.frameMs.p90; P99ms=$r.frameMs.p99;
            HitP99ms=$r.hitRoundTripMs.p99; HitTimeouts=$r.hitTimeouts; GCbytesPerFrame=$r.gcBytes.mean }
    } | Format-Table -AutoSize
    Write-Output "Reports: $pair"
} finally {
    foreach ($entry in $processes) { if (!$entry.Process.HasExited) { $entry.Process.Kill() } }
    foreach ($name in @('offer.txt','answer.txt')) { $path=Join-Path $pair $name; if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Force } }
}
