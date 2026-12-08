param(
    [string] $UnityPath,
    [string] $WorkRoot = (Join-Path $env:TEMP 'HorsingAround-CoopValidation'),
    [string] $HostProjectPath,
    [string] $GuestProjectPath
)

# Runs outside the working Unity project. No player build or UI changes.
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
if (!$UnityPath) {
    $version = (Get-Content -LiteralPath (Join-Path $projectRoot 'ProjectSettings/ProjectVersion.txt') |
        Select-String '^m_EditorVersion: (.+)$').Matches.Groups[1].Value
    $UnityPath = "C:/Program Files/Unity/Hub/Editor/$version/Editor/Unity.exe"
}
if (!(Test-Path -LiteralPath $UnityPath)) { throw "Unity not found: $UnityPath" }
$WorkRoot = [IO.Path]::GetFullPath($WorkRoot)
New-Item -ItemType Directory -Path $WorkRoot -Force | Out-Null
$logs = Join-Path $WorkRoot 'Logs'
New-Item -ItemType Directory -Path $logs -Force | Out-Null

function Copy-Tree([string] $From, [string] $To) {
    $resolvedSource = [IO.Path]::GetFullPath($From)
    $resolvedTarget = [IO.Path]::GetFullPath($To)
    $allowedRoots = @($WorkRoot, $HostProjectPath, $GuestProjectPath) | Where-Object { $_ } | ForEach-Object { [IO.Path]::GetFullPath($_).TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar }
    if (!@($allowedRoots | Where-Object { $resolvedTarget.StartsWith($_, [StringComparison]::OrdinalIgnoreCase) }).Count -or
        $resolvedTarget.Equals($resolvedSource, [StringComparison]::OrdinalIgnoreCase)) {
        throw "Copy target is outside the isolated validation workspace: $resolvedTarget"
    }
    # Mirror only the checked clone subtree; deleted scripts must not survive
    # from an earlier run and make a stale clone appear to pass.
    & robocopy $resolvedSource $resolvedTarget /MIR /XJ /R:1 /W:1 /NFL /NDL /NJH /NJS /NP | Out-Null
    if ($LASTEXITCODE -gt 7) { throw "Copy failed: $From" }
}
function Prepare-Clone([string] $Name, [string] $ExistingPath) {
    $path = if ($ExistingPath) { [IO.Path]::GetFullPath($ExistingPath) } else { Join-Path $WorkRoot $Name }
    if ($path.StartsWith($projectRoot + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or $path -eq $projectRoot) { throw 'Validation project must be outside Source' }
    $marker = Join-Path $path '.horsing-around-build-workspace'
    if ((Test-Path -LiteralPath $path) -and !(Test-Path -LiteralPath $marker)) { throw "Not an owned test clone: $path" }
    New-Item -ItemType Directory -Path $path -Force | Out-Null
    Set-Content -LiteralPath $marker -Value 'Horsing Around isolated co-op validation'
    foreach ($folder in @('Assets', 'Packages', 'ProjectSettings')) {
        Copy-Tree (Join-Path $projectRoot $folder) (Join-Path $path $folder)
    }
    $editor = Join-Path $path 'Assets/Editor'
    New-Item -ItemType Directory -Path $editor -Force | Out-Null
    Copy-Item -Path (Join-Path $PSScriptRoot 'Unity/*.cs') -Destination $editor
    $runtime = Join-Path $path 'Assets/CoopValidation'
    New-Item -ItemType Directory -Path $runtime -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Runtime/CoopCombatPlayer.cs') -Destination $runtime
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Runtime/ProjectileCollisionPlayer.cs') -Destination $runtime
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Runtime/CoopIceTestConfiguration.cs') -Destination $runtime
    return $path
}
function Start-Unity([string] $Project, [string] $Method, [string] $Log, [switch] $Quit, [string] $Pair, [switch] $HostLeaves) {
    $arguments = @('-batchmode', '-refreshImportMode', 'InProcess', '-standbyWorkerCount', '0', '-desiredWorkerCount', '1',
        '-projectPath', ('"' + $Project + '"'), '-executeMethod', $Method, '-logFile', ('"' + $Log + '"'))
    if ($Quit) { $arguments += '-quit' }
    if ($Pair) { $arguments += @('-coopTestDirectory', ('"' + $Pair + '"')) }
    if ($HostLeaves) { $arguments += '-hostLeaves' }
    return Start-Process -FilePath $UnityPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
}
function Wait-Unity($Process, [string] $Log, [string] $Marker) {
    $deadline = [DateTime]::UtcNow.AddMinutes(10)
    while (!$Process.HasExited -and [DateTime]::UtcNow -lt $deadline) { Start-Sleep -Milliseconds 250 }
    if (!$Process.HasExited) { $Process.Kill(); throw "Unity validation timed out: $Log" }
    if ($Process.ExitCode -ne 0 -or !(Select-String -LiteralPath $Log -SimpleMatch $Marker -Quiet)) {
        throw "Unity validation failed; inspect $Log"
    }
    Write-Host $Marker
}

& dotnet run --project (Join-Path $PSScriptRoot 'CoopTests.proj') "--property:BaseIntermediateOutputPath=$WorkRoot/obj/" "--property:OutputPath=$WorkRoot/bin/"
if ($LASTEXITCODE -ne 0) { throw 'Protocol convergence tests failed' }
$hostClone = Prepare-Clone 'LCNC-MergeVerification-CoopHost' $HostProjectPath
$guestClone = Prepare-Clone 'LCNC-MergeVerification-CoopGuest' $GuestProjectPath
$artLog = Join-Path $logs 'art-import.log'
Wait-Unity (Start-Unity $hostClone 'CoopArtImportValidation.Run' $artLog -Quit) $artLog 'COOP_ART_IMPORT_PASS'
$catalogLog = Join-Path $logs 'catalog.log'
Wait-Unity (Start-Unity $hostClone 'HorsingAround.Networking.Editor.NetworkCatalogBuilder.Rebuild' $catalogLog -Quit) $catalogLog 'COOP_CATALOG_READY'
Copy-Tree (Join-Path $hostClone 'Assets/Networking/Resources') (Join-Path $guestClone 'Assets/Networking/Resources')
$presentationLog = Join-Path $logs 'presentation.log'
Wait-Unity (Start-Unity $hostClone 'CoopPresentationValidation.Run' $presentationLog) $presentationLog 'COOP_PRESENTATION_PASS'
$collisionLog = Join-Path $logs 'projectile-collision.log'
Wait-Unity (Start-Unity $hostClone 'ProjectileCollisionValidation.Run' $collisionLog) $collisionLog 'PROJECTILE_COLLISION_PASS'
$fairnessLog = Join-Path $logs 'combat-fairness.log'
Wait-Unity (Start-Unity $hostClone 'CombatFairnessValidation.Run' $fairnessLog) $fairnessLog 'COMBAT_FAIRNESS_PASS'
$expansionLog = Join-Path $logs 'expansion.log'
Wait-Unity (Start-Unity $hostClone 'CoopExpansionValidation.FinalChecks' $expansionLog -Quit) $expansionLog 'COOP_EXPANSION_STATIC_PASS'
Copy-Tree (Join-Path $hostClone 'Assets/Networking/Resources') (Join-Path $guestClone 'Assets/Networking/Resources')
$helpCaptures = Join-Path $logs 'Help'
New-Item -ItemType Directory -Path $helpCaptures -Force | Out-Null
$helpLog = Join-Path $logs 'help.log'
Wait-Unity (Start-Unity $hostClone 'PaperHelpValidation.Run' $helpLog -Pair $helpCaptures) $helpLog 'PAPER_HELP_PASS'
$nativeLog = Join-Path $logs 'transport.log'
Wait-Unity (Start-Unity $hostClone 'CoopTransportValidation.Run' $nativeLog) $nativeLog 'COOP_TRANSPORT_PASS'
$audioLog = Join-Path $logs 'audio-mix.log'
Wait-Unity (Start-Unity $hostClone 'AudioMixValidation.Run' $audioLog -Pair (Join-Path $logs 'AudioReview')) $audioLog 'AUDIO_MIX_PASS'
foreach ($scenario in @(@{ Name = 'game'; Method = 'CoopGameValidation'; Marker = 'COOP_GAME_PASS' },
    @{ Name = 'combat'; Method = 'CoopCombatValidation'; Marker = 'COOP_COMBAT_PASS' },
    @{ Name = 'audio'; Method = 'CoopAudioValidation'; Marker = 'COOP_AUDIO_PASS' },
    @{ Name = 'lobby'; Method = 'CoopLobbyValidation'; Marker = 'COOP_LOBBY_PASS' },
    @{ Name = 'session-exit'; Method = 'CoopSessionExitValidation'; Marker = 'COOP_EXIT_PASS' },
    @{ Name = 'local-hud'; Method = 'CoopHudLocalityValidation'; Marker = 'COOP_HUD_PASS' },
    @{ Name = 'solo-host-leaves'; Method = 'CoopSoloValidation'; Marker = 'COOP_SOLO_PASS'; HostLeaves = $true },
    @{ Name = 'solo-guest-leaves'; Method = 'CoopSoloValidation'; Marker = 'COOP_SOLO_PASS' },
    @{ Name = 'revive'; Method = 'CoopReviveValidation'; Marker = 'COOP_REVIVE_PASS' })) {
$pair = Join-Path $WorkRoot ('Pair-' + $scenario.Name + '-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $pair | Out-Null
$hostLog = Join-Path $logs ($scenario.Name + '-host.log')
$guestLog = Join-Path $logs ($scenario.Name + '-guest.log')
$hostTest = Start-Unity $hostClone ($scenario.Method + '.Host') $hostLog -Pair $pair -HostLeaves:([bool] $scenario.HostLeaves)
$guestTest = Start-Unity $guestClone ($scenario.Method + '.Guest') $guestLog -Pair $pair -HostLeaves:([bool] $scenario.HostLeaves)
try {
    Wait-Unity $hostTest $hostLog $scenario.Marker
    Wait-Unity $guestTest $guestLog $scenario.Marker
} finally {
    foreach ($process in @($hostTest, $guestTest)) { if (!$process.HasExited) { $process.Kill() } }
    foreach ($signature in Get-ChildItem -LiteralPath $pair -File | Where-Object { $_.Name -match '(offer|answer)\.txt$' }) {
        Set-Content -LiteralPath $signature.FullName -Value '' -NoNewline
    }
}
}
$singleLog = Join-Path $logs 'single-player.log'
Wait-Unity (Start-Unity $hostClone 'CoopLobbyValidation.SinglePlayer' $singleLog) $singleLog 'COOP_SINGLE_PLAYER_PASS'
$hudLog = Join-Path $logs 'single-player-hud.log'
Wait-Unity (Start-Unity $hostClone 'CoopHudLocalityValidation.SinglePlayer' $hudLog -Pair $logs) $hudLog 'SINGLE_HUD_PASS'
Write-Host "Co-op validation passed. Logs: $logs"
