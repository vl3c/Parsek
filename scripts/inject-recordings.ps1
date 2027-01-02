param(
    [switch]$CleanStart,
    # Empty by default so the per-preset default save (below) applies when the caller
    # does not name a save. run.py always passes -SaveName explicitly, so its behavior
    # is unchanged; only a manual `-Preset rewind-b9` picks up the fixture default.
    [string]$SaveName = "",
    [string]$TargetSave = "1.sfs",
    [switch]$Build,
    [switch]$RunDiagnosticsTests,
    # Injection preset -> xUnit filter. "all-synthetic" (default) injects the full
    # corpus via InjectAllRecordings; "rewind-b9" injects the B9 rewindable-tree
    # fixture (crashed sibling + RewindPoint) via InjectRewindB9.
    [string]$Preset = "all-synthetic"
)

$injectFilterByPreset = @{
    "all-synthetic"         = "InjectAllRecordings"
    "rewind-b9"             = "InjectRewindB9"
    "rewind-crew-loss"      = "InjectRewindCrewLoss"
    "refly-world-preservation" = "InjectReFlyWorldPreservation"
    "looped-interplanetary" = "InjectLoopedInterplanetary"
    "part-showcase"         = "InjectPartShowcase"
    "pending-limbo-tree"    = "InjectPendingLimboTree"
    "relative-loop"         = "InjectRelativeLoopAnchor"
    "single-point-hold"     = "InjectSinglePointHold"
    "single-point-hold-columns" = "InjectSinglePointHoldColumns"
    "spawn-safety"          = "InjectSpawnSafety"
    "spawn-control-target"  = "InjectSpawnControlTarget"
    "spawn-control-loop"    = "InjectSpawnControlLoop"
    "drill-harvest-route"   = "InjectDrillHarvestRoute"
    "background-claim"      = "InjectBackgroundClaim"
    "ghost-commnet-relay"   = "InjectGhostCommNetRelays"
    "ghost-commnet-live"    = "InjectGhostCommNetLive"
    "ghost-commnet-timeline" = "InjectGhostCommNetTimeline"
    "ghost-commnet-lab"     = "InjectGhostCommNetLab"
    "overlap-cap"           = "InjectOverlapCap"
    "standalone-loop-map"   = "InjectStandaloneLoopMap"
    "standalone-loop-ends"  = "InjectStandaloneLoopEnds"
    "low-capture-orbit"     = "InjectLowCaptureOrbit"
    "low-capture-landing"   = "InjectLowCaptureLanding"
    "moho-direct-landing"   = "InjectMohoDirectLanding"
    "rewind-readback"       = "InjectRewindReadback"
    "vessel-budget"         = "InjectVesselBudget"
    "chain-tip-recovery"    = "InjectChainTipRecovery"
    "chain-tip-dock"        = "InjectChainTipDock"
    "depot-docked-elsewhere" = "InjectDepotDockedElsewhere"
    "chain-station"         = "InjectChainStation"
    "station-raised"        = "InjectStationRaised"
    "parked-hopper"         = "InjectParkedHopper"
    "station-long-life"     = "InjectStationLongLife"
    "stations-in-a-row"     = "InjectStationsInARow"
    "stations-at-the-limits" = "InjectStationsAtTheLimits"
    "group-around-the-player" = "InjectGroupAroundThePlayer"
    "parked-for-years"      = "InjectParkedForYears"
    "stations-other-orbits" = "InjectStationsOtherOrbits"
    "stations-other-bodies" = "InjectStationsOtherBodies"
    "chain-born-later"      = "InjectChainBornLater"
    "launch-site-claim"     = "InjectLaunchSiteClaim"
    "runway-old-flight"     = "InjectRunwayOldFlight"
    "rescan-substitute"     = "InjectRescanSubstitute"
    "docked-pair-visited"   = "InjectDockedPairVisited"
    "drift-station-visited" = "InjectDriftStationVisited"
    "depot-visited"         = "InjectDepotVisited"
    "old-ground-route"      = "InjectOldGroundRoute"
    "long-last-stay"        = "InjectLongLastStay"
    "leaves-departure"      = "InjectLeavesDeparture"
    "spawn-room"            = "InjectSpawnRoom"
    "spawn-room-taken"      = "InjectTakenSpawnRoom"
    "station-panels-folded" = "InjectStationPanelsFolded"
    "station-panels-open"   = "InjectStationPanelsOpen"
    "spawn-late-tail"       = "InjectSpawnLateTail"
    "open-tail"             = "InjectOpenTail"
    "spawn-stack"           = "InjectSpawnStack"
    "base-modules"          = "InjectBaseModules"
    "spawn-missing-part"    = "InjectSpawnMissingPart"
    "return-to-taken-place" = "InjectReturnToTakenPlace"
    "spawn-below-zero"      = "InjectSpawnBelowZero"
    "landed-piece-no-sample" = "InjectLandedPieceNoSample"
    "resumed-spawn-dock"    = "InjectResumedSpawnDock"
    "hold-copy-refly"       = "InjectHoldCopyReFly"
    "ksc-missing-part-loop" = "InjectKscMissingPartLoop"
    "future-recording-map"  = "InjectFutureRecordingMap"
    "passed-segments-map"   = "InjectPassedSegmentsMap"
    "profile-sections-map"  = "InjectProfileSectionsMap"
    "measured-stay-map"     = "InjectMeasuredStayMap"
    "eva-coast-map"         = "InjectEvaCoastMap"
    "docked-pair-map"       = "InjectDockedPairMap"
    "placed-part-hold"      = "InjectPlacedPartHold"
    "placed-part-spawn"     = "InjectPlacedPartSpawn"
    "outer-planets"         = "InjectOuterPlanets"
}

# Per-preset default save name, applied only when -SaveName is not given. Keeps a
# bare `-Preset rewind-b9` off the shared "test career" corpus save so a manual run
# cannot CleanSaveStart-purge it; it targets its own rewind-b9-fixture save instead.
$defaultSaveByPreset = @{
    "all-synthetic"         = "test career"
    "rewind-b9"             = "rewind-b9-fixture"
    "rewind-crew-loss"      = "rewind-crew-loss-fixture"
    "refly-world-preservation" = "refly-world-preservation-fixture"
    "looped-interplanetary" = "looped-interplanetary-fixture"
    "part-showcase"         = "part-showcase-fixture"
    "pending-limbo-tree"    = "pending-limbo-tree-fixture"
    "relative-loop"         = "relative-loop-fixture"
    "single-point-hold"     = "single-point-hold-fixture"
    "single-point-hold-columns" = "single-point-hold-columns-fixture"
    "spawn-safety"          = "spawn-safety-fixture"
    "spawn-control-target"  = "spawn-control-target-fixture"
    "spawn-control-loop"    = "spawn-control-loop-fixture"
    "drill-harvest-route"   = "drill-harvest-route-fixture"
    "background-claim"      = "background-claim-fixture"
    "ghost-commnet-relay"   = "ghost-commnet-relay-fixture"
    "ghost-commnet-live"    = "ghost-commnet-live-fixture"
    "ghost-commnet-timeline" = "ghost-commnet-timeline-fixture"
    "ghost-commnet-lab"     = "ghost-commnet-lab-fixture"
    "overlap-cap"           = "overlap-cap-fixture"
    "standalone-loop-map"   = "standalone-loop-map-fixture"
    "standalone-loop-ends"  = "standalone-loop-ends-fixture"
    "low-capture-orbit"     = "low-capture-orbit-fixture"
    "low-capture-landing"   = "low-capture-landing-fixture"
    "moho-direct-landing"   = "moho-direct-landing-fixture"
    "rewind-readback"       = "rewind-readback-fixture"
    "vessel-budget"         = "vessel-budget-fixture"
    "chain-tip-recovery"    = "chain-tip-recovery-fixture"
    "chain-tip-dock"        = "chain-tip-dock-fixture"
    "depot-docked-elsewhere" = "depot-docked-elsewhere-fixture"
    "chain-station"         = "chain-station-fixture"
    "station-raised"        = "station-raised-fixture"
    "parked-hopper"         = "parked-hopper-fixture"
    "station-long-life"     = "station-long-life-fixture"
    "stations-in-a-row"     = "stations-in-a-row-fixture"
    "stations-at-the-limits" = "stations-at-the-limits-fixture"
    "group-around-the-player" = "group-around-the-player-fixture"
    "parked-for-years"      = "parked-for-years-fixture"
    "stations-other-orbits" = "stations-other-orbits-fixture"
    "stations-other-bodies" = "stations-other-bodies-fixture"
    "chain-born-later"      = "chain-born-later-fixture"
    "launch-site-claim"     = "launch-site-claim-fixture"
    "runway-old-flight"     = "runway-old-flight-fixture"
    "rescan-substitute"     = "rescan-substitute-fixture"
    "docked-pair-visited"   = "docked-pair-visited-fixture"
    "drift-station-visited" = "drift-station-visited-fixture"
    "depot-visited"         = "depot-visited-fixture"
    "old-ground-route"      = "old-ground-route-fixture"
    "long-last-stay"        = "long-last-stay-fixture"
    "leaves-departure"      = "leaves-departure-fixture"
    "spawn-room"            = "spawn-room-fixture"
    "spawn-room-taken"      = "spawn-room-taken-fixture"
    "station-panels-folded" = "station-panels-folded-fixture"
    "station-panels-open"   = "station-panels-open-fixture"
    "spawn-late-tail"       = "spawn-late-tail-fixture"
    "open-tail"             = "open-tail-fixture"
    "spawn-stack"           = "spawn-stack-fixture"
    "base-modules"          = "base-modules-fixture"
    "spawn-missing-part"    = "spawn-missing-part-fixture"
    "return-to-taken-place" = "return-to-taken-place-fixture"
    "spawn-below-zero"      = "spawn-below-zero-fixture"
    "landed-piece-no-sample" = "landed-piece-no-sample-fixture"
    "resumed-spawn-dock"    = "resumed-spawn-dock-fixture"
    "hold-copy-refly"       = "hold-copy-refly-fixture"
    "ksc-missing-part-loop" = "ksc-missing-part-loop-fixture"
    "future-recording-map"  = "future-recording-map-fixture"
    "passed-segments-map"   = "passed-segments-map-fixture"
    "profile-sections-map"  = "profile-sections-map-fixture"
    "measured-stay-map"     = "measured-stay-map-fixture"
    "eva-coast-map"         = "eva-coast-map-fixture"
    "docked-pair-map"       = "docked-pair-map-fixture"
    "placed-part-hold"      = "placed-part-hold-fixture"
    "placed-part-spawn"     = "placed-part-spawn-fixture"
    "outer-planets"         = "outer-planets-fixture"
}

$ErrorActionPreference = "Stop"

function Resolve-KspDir {
    param([string]$RepoRoot)

    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($env:KSPDIR)) { $candidates += $env:KSPDIR }
    if (-not [string]::IsNullOrWhiteSpace($env:KSPDir)) { $candidates += $env:KSPDir }
    $candidates += (Join-Path $RepoRoot "Kerbal Space Program")
    $candidates += (Join-Path $RepoRoot "..\Kerbal Space Program")

    foreach ($candidate in $candidates) {
        if ([string]::IsNullOrWhiteSpace($candidate)) { continue }
        try {
            $resolved = (Resolve-Path $candidate -ErrorAction Stop).Path
        } catch {
            continue
        }

        if (Test-Path (Join-Path $resolved "KSP_x64_Data\Managed\Assembly-CSharp.dll")) {
            return $resolved
        }
    }

    # Preserve previous default behavior when no candidate resolves.
    return (Join-Path $RepoRoot "Kerbal Space Program")
}

# GNU-style compatibility:
#   --clean-start, --save-name "test career", --target-save 1.sfs, --build, --run-diagnostics-tests
for ($i = 0; $i -lt $args.Count; $i++) {
    switch ($args[$i]) {
        "--clean-start" { $CleanStart = $true; continue }
        "--build" { $Build = $true; continue }
        "--run-diagnostics-tests" { $RunDiagnosticsTests = $true; continue }
        "--save-name" {
            if ($i + 1 -lt $args.Count) { $SaveName = $args[$i + 1]; $i++ }
            continue
        }
        "--target-save" {
            if ($i + 1 -lt $args.Count) { $TargetSave = $args[$i + 1]; $i++ }
            continue
        }
        "--preset" {
            if ($i + 1 -lt $args.Count) { $Preset = $args[$i + 1]; $i++ }
            continue
        }
    }
}

# The one preset family: forged-<flight>, forged-opm-<flight>, forged-mpe-<flight>, forged-x25-<flight> and forged-jnsq-<flight> name a made-up
# flight of the test project (LoopRules/ForgedFlights.cs, LoopRules/OuterPlanetsFlights.cs, LoopRules/MinorPlanetsFlights.cs,
# LoopRules/RescaledFlights.cs).
$isForged = $Preset -cmatch '^forged-[a-z0-9-]+$'
if ($isForged) {
    $injectFilter = "InjectForgedFlight"
} elseif ($injectFilterByPreset.ContainsKey($Preset)) {
    $injectFilter = $injectFilterByPreset[$Preset]
} else {
    throw "Unknown injection preset '$Preset'. Known: $($injectFilterByPreset.Keys -join ', '), forged-<flight>"
}

# Resolve the per-preset default save only when the caller named none.
if ([string]::IsNullOrWhiteSpace($SaveName)) {
    $SaveName = if ($isForged) { "forged-fixture" } else { $defaultSaveByPreset[$Preset] }
}

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
Set-Location $repoRoot

$kspDir = Resolve-KspDir -RepoRoot $repoRoot
$saveDir = Join-Path $kspDir "saves\$SaveName"
$targetPath = Join-Path $saveDir $TargetSave
$persistentPath = Join-Path $saveDir "persistent.sfs"

if (!(Test-Path $saveDir)) {
    throw "Save folder not found: $saveDir (KSPDIR resolved to '$kspDir')"
}

if (!(Test-Path $persistentPath)) {
    throw "persistent.sfs not found in: $saveDir"
}

if (!(Test-Path $targetPath)) {
    Copy-Item $persistentPath $targetPath -Force
    Write-Host "Created missing $TargetSave from persistent.sfs"
}

$env:PARSEK_INJECT_SAVE_NAME = $SaveName
$env:PARSEK_INJECT_TARGET_SAVE = $TargetSave
$env:PARSEK_INJECT_CLEAN_START = if ($CleanStart) { "1" } else { "0" }
$env:PARSEK_INJECT_PRESET = $Preset
$env:KSPDIR = $kspDir

Write-Host "Injecting recordings (preset='$Preset' filter='$injectFilter') into save '$SaveName' target '$TargetSave' (clean-start=$($CleanStart.IsPresent))"
Write-Host "Resolved KSP dir: $kspDir"

if ($RunDiagnosticsTests) {
    Write-Host "Running diagnostics/observability unit tests before save injection..."
    $diagnosticsArgs = @(
        "test",
        "Source/Parsek.Tests/Parsek.Tests.csproj",
        "--filter",
        "FullyQualifiedName~DiagnosticsStateTests|FullyQualifiedName~DiagnosticsComputationTests|FullyQualifiedName~DiagnosticsIntegrationTests|FullyQualifiedName~GhostPlaybackEngineTests|FullyQualifiedName~ObservabilityLoggingTests|FullyQualifiedName~InGameTestRunnerTests",
        "-v", "minimal"
    )
    if (-not $Build) {
        $diagnosticsArgs += "--no-build"
    }

    dotnet @diagnosticsArgs

    if ($LASTEXITCODE -ne 0) {
        if (-not $Build) {
            throw "Diagnostics/observability unit tests failed with exit code $LASTEXITCODE. If assemblies are stale, rerun with --build after closing KSP."
        }
        throw "Diagnostics/observability unit tests failed with exit code $LASTEXITCODE"
    }
}

$testArgs = @(
    "test",
    "Source/Parsek.Tests/Parsek.Tests.csproj",
    "--filter", $injectFilter,
    "-v", "minimal"
)
if (-not $Build) {
    # Default: avoid rebuilding/copying plugin dll while KSP is running.
    $testArgs += "--no-build"
}
# A filter that matches nothing exits 0 having injected nothing.
$testArgs += @("--", "RunConfiguration.TreatNoTestsAsError=true")

# Every preset's injector lives in this class: discover it instead of the whole suite
# (TestShardFramework.cs). Set after the diagnostics tests, which span other classes.
$env:PARSEK_TEST_ONLY_CLASS = "Parsek.Tests.SyntheticRecordingTests"
try {
    dotnet @testArgs
}
finally {
    Remove-Item Env:\PARSEK_TEST_ONLY_CLASS -ErrorAction SilentlyContinue
}

if ($LASTEXITCODE -ne 0) {
    if (-not $Build) {
        throw "Injector test failed with exit code $LASTEXITCODE. If assemblies are stale, rerun with --build after closing KSP."
    }
    throw "Injector test failed with exit code $LASTEXITCODE"
}

# Keep persistent in lockstep with the target save so KSP's initial load state
# cannot diverge from the manually selected save slot.
if ($TargetSave -ne "persistent.sfs") {
    Copy-Item $targetPath $persistentPath -Force
    Write-Host "Synchronized persistent.sfs from $TargetSave"
}

Write-Host "Injection complete."
Write-Host "In KSP, run Test Runner categories 'Diagnostics' and 'PartEventFX' for FX-heavy validation on the injected showcase save."
