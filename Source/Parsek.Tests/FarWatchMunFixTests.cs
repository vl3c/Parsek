using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The three far-watch defects of the Mun watch of 2026-11-30 (todo
    /// FAR-WATCH-PAST-END-DRONE-FALLS, FAR-WATCH-CONTINUATION-GAP-NO-MAP-LINE,
    /// FAR-WATCH-CAMERA-VIEW-LOST): the drone past an orbiting end, the map vessel through a
    /// continuation gap, and the camera view during a far watch.
    /// </summary>
    [Collection("Sequential")]
    public class FarWatchMunFixTests : IDisposable
    {
        public FarWatchMunFixTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        // ---------------------------------------------------------------- drone past the end

        // catches: the follow reading the trajectory between the last sample and a later end,
        // where the positioner clamps to a still point (the Mun watch's #45: last point
        // 60968.70, end 60969.18), or a follow end past the recording's own end.
        [Theory]
        [InlineData(60949.4, 60969.18, 60968.70, 60950.2, 60968.70)]
        [InlineData(100.0, 200.0, 150.0, 200.0, 200.0)]
        [InlineData(100.0, 200.0, 250.0, double.NaN, 200.0)]
        [InlineData(100.0, 200.0, double.NaN, double.NaN, 200.0)]
        [InlineData(100.0, 200.0, 90.0, double.NaN, 200.0)]
        [InlineData(100.0, 200.0, double.NaN, 180.0, 180.0)]
        public void FollowEndUT_IsTheLastSampleWhenItIsBeforeTheEnd(double startUT, double endUT,
            double lastPointUT, double lastSegmentEndUT, double want)
        {
            Assert.Equal(want, FarWatchGapDecisions.ResolveFollowEndUT(startUT, endUT, lastPointUT, lastSegmentEndUT), 6);
        }

        // catches: the Mun watch's last two ticks of #45 (60968.8 and 60969.0) read as inside
        // the recording, so the drone was written a still target's velocity and fell.
        [Fact]
        public void PastEnd_TheMunWatchClampTicksArePastTheFollowEnd()
        {
            double followEnd = FarWatchGapDecisions.ResolveFollowEndUT(60949.4, 60969.18, 60968.70, 60950.2);
            Assert.True(FarWatchGapDecisions.IsPastRecordingEnd(60968.8, 60949.4, followEnd));
            Assert.True(FarWatchGapDecisions.IsPastRecordingEnd(60969.0, 60949.4, followEnd));
            Assert.False(FarWatchGapDecisions.IsPastRecordingEnd(60968.6, 60949.4, followEnd));
            Assert.False(FarWatchGapDecisions.IsPastRecordingEnd(60968.8, 60949.4, 60969.18));
        }

        [Fact]
        public void FollowEndUT_ReadsTheRecordingsLastPointAndSegment()
        {
            var rec = new Recording { RecordingId = "r", ExplicitStartUT = 60949.4, ExplicitEndUT = 60969.18 };
            rec.Points.Add(new TrajectoryPoint { ut = 60950.7 });
            rec.Points.Add(new TrajectoryPoint { ut = 60968.70 });
            rec.OrbitSegments.Add(new OrbitSegment { startUT = 60949.4, endUT = 60950.2, bodyName = "Mun" });
            Assert.Equal(60968.70, FarWatchController.FollowEndUT(rec), 6);
            Assert.True(double.IsNaN(FarWatchController.FollowEndUT(null)));
        }

        // catches: an orbiting hold that keeps the fitted (fallen) orbit when an end orbit
        // resolves, or a body-fixed hold that takes an orbit.
        [Theory]
        [InlineData((int)FarWatchEndSpawnHold.Inertial, true, true, true, (int)FarWatchEndOrbitPlacement.Place)]
        [InlineData((int)FarWatchEndSpawnHold.Inertial, false, true, true, (int)FarWatchEndOrbitPlacement.KeepNoOrbit)]
        [InlineData((int)FarWatchEndSpawnHold.Inertial, true, false, true, (int)FarWatchEndOrbitPlacement.KeepNoBody)]
        [InlineData((int)FarWatchEndSpawnHold.Inertial, true, true, false, (int)FarWatchEndOrbitPlacement.KeepInvalidState)]
        [InlineData((int)FarWatchEndSpawnHold.BodyFixed, true, true, true, (int)FarWatchEndOrbitPlacement.NotOrbital)]
        public void EndOrbitPlacement_OrbitingHoldTakesTheEndOrbit(int hold, bool chosen, bool body, bool valid, int want)
        {
            Assert.Equal((FarWatchEndOrbitPlacement)want, FarWatchGapDecisions.DecideEndOrbitPlacement(
                (FarWatchEndSpawnHold)hold, chosen, body, valid));
        }

        // catches: the drone put on an end orbit that reaches the ground (a ground-scan end)
        // or the air, where a packed drone leaves the ghost's spot.
        [Theory]
        [InlineData(false, false, (int)FarWatchEndOrbitPlacement.Place)]
        [InlineData(true, false, (int)FarWatchEndOrbitPlacement.KeepUnsafeOrbit)]
        [InlineData(false, true, (int)FarWatchEndOrbitPlacement.KeepUnsafeOrbit)]
        [InlineData(true, true, (int)FarWatchEndOrbitPlacement.KeepUnsafeOrbit)]
        public void EndOrbitPlacement_RefusesAnOrbitThroughGroundOrAir(bool groundScan, bool peInAir, int want)
        {
            Assert.Equal((FarWatchEndOrbitPlacement)want, FarWatchGapDecisions.DecideEndOrbitPlacement(
                FarWatchEndSpawnHold.Inertial, true, true, true, groundScan, peInAir));
            Assert.Equal(FarWatchEndOrbitPlacement.NotOrbital, FarWatchGapDecisions.DecideEndOrbitPlacement(
                FarWatchEndSpawnHold.BodyFixed, true, true, true, groundScan, peInAir));
        }

        // catches: the coast, the held ghost, the drone or the map park following the last
        // orbit segment when the end spawn's seed exists (a last segment before a burn flown
        // in points would put them on the pre-burn orbit).
        [Theory]
        [InlineData(true, true, (int)ContinuationEndOrbitSource.SpawnSeed)]
        [InlineData(true, false, (int)ContinuationEndOrbitSource.SpawnSeed)]
        [InlineData(false, true, (int)ContinuationEndOrbitSource.CoastChoice)]
        [InlineData(false, false, (int)ContinuationEndOrbitSource.None)]
        public void EndOrbitSource_TheSpawnSeedWins(bool seed, bool coast, int want)
        {
            Assert.Equal((ContinuationEndOrbitSource)want,
                ParsekPlaybackPolicy.ChooseContinuationEndOrbitSource(seed, coast));
        }

        [Fact]
        public void SourceGate_EveryEndOrbitReaderUsesTheSpawnSeed()
        {
            string coast = Read("Controllers/ParsekPlaybackPolicy.ContinuationCoast.cs");
            Assert.Contains("TryResolveContinuationEndOrbit(rec, ChooseCoastSeedUT(", Body(coast, "internal bool TryStartContinuationCoast("));
            Assert.Contains("VesselSpawner.TryBuildRecordedTerminalOrbitForSpawn(", Body(coast, "private static bool TryBuildSpawnSeedSegmentCore("));
            Assert.Contains("state: coast.State,", Body(coast, "private void PositionContinuationCoast("));
            string host = Read("Controllers/ParsekFlightPlaybackHost.cs");
            Assert.Contains("ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(", Body(host, "private void UpdateHeldOrbitGhosts("));
            string map = Read("Ghost/GhostMapPresence.FlightMapLifecycle.cs");
            Assert.Contains("ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(", Body(map, "internal static void ResolveFlightMapNoSegmentArm("));
            string pos = Read("Controllers/ParsekFlightGhostPositioner.Orbit.cs");
            Assert.Contains("SetOrbitTailInterpolated(state, segment, ut, cacheKey);", Body(pos, "internal bool TryPositionContinuationCoast("));
        }

        [Fact]
        public void EndOrbitAndSummaryLines_AreInvariant()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string placed = FarWatchGapDecisions.FormatEndOrbitPlacementLine(FarWatchEndOrbitPlacement.Place,
                    "past-end", 45, "id45", "terminal-orbit", "Mun", 102697.4, 14958.0, 202296.0, 53.9);
                Assert.Equal("drone placed on the end orbit context=past-end rec=#45 id=id45 source=terminal-orbit body=Mun altM=102697 peAltM=14958 apAltM=202296 jumpM=53.9", placed);
                string kept = FarWatchGapDecisions.FormatEndOrbitPlacementLine(FarWatchEndOrbitPlacement.KeepNoOrbit,
                    "end-spawn", 3, "id3", "no-terminal-orbit", null, double.NaN, double.NaN, double.NaN, double.NaN);
                Assert.Equal("drone keeps its last follow orbit context=end-spawn rec=#3 id=id3 placement=KeepNoOrbit source=no-terminal-orbit body=(none)", kept);
                string summary = FarWatchGapDecisions.FormatPastEndHoldSummaryLine("released", 43, "id43",
                    FarWatchEndSpawnHold.Inertial, 880, 14990.4, 102000.6, "Mun");
                Assert.Equal("drone holds body-fixed, the end orbit is unsafe context=past-end rec=#5 id=id5 source=spawn-seed:stored-segment body=Kerbin peAltM=40000 apAltM=90000",
                    FarWatchGapDecisions.FormatEndOrbitPlacementLine(FarWatchEndOrbitPlacement.KeepUnsafeOrbit, "past-end", 5,
                        "id5", "spawn-seed:stored-segment", "Kerbin", double.NaN, 40000.0, 90000.0, double.NaN));
                Assert.Equal("past-end hold ended reason=released rec=#43 id=id43 hold=Inertial ticks=880 droneMinAltM=14990 droneAltM=102001 body=Mun", summary);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        // catches: the held ghost riding its end pose for a non-orbiting end (wrong) or a chain
        // tip being placed twice (the blocked-tip hold places it), or a held ghost with an
        // orbiting end left on its pose (the Mun watch's ghost and marker fell with the drone).
        [Theory]
        [InlineData((int)TerminalState.Orbiting, false, true, null)]
        [InlineData((int)TerminalState.Orbiting, true, true, "chain-tip-hold")]
        [InlineData((int)TerminalState.Orbiting, false, false, "no-loaded-visuals")]
        [InlineData((int)TerminalState.Landed, false, true, "terminal-not-orbiting")]
        [InlineData((int)TerminalState.SubOrbital, false, true, "terminal-not-orbiting")]
        [InlineData(-1, false, true, "terminal-not-orbiting")]
        public void HeldGhostEndOrbit_OnlyAnOrbitingEnd(int terminal, bool chainTip, bool visuals, string want)
        {
            TerminalState? t = terminal < 0 ? (TerminalState?)null : (TerminalState)terminal;
            Assert.Equal(want, ParsekPlaybackPolicy.DecideHeldGhostEndOrbit(t, chainTip, visuals));
        }

        // catches: the drone's past-end hold not putting the drone on the end orbit, the
        // end-spawn hold not doing so, or the summary line missing on the hold's ends.
        [Fact]
        public void SourceGate_OrbitingHoldsPlaceTheDroneOnTheEndOrbit()
        {
            string src = Read("Controllers/FarWatchController.Gaps.cs");
            string hold = Body(src, "private void HoldPastRecordingEnd(");
            Assert.Contains("PlaceDroneOnEndOrbit(\"past-end\", index, rec, hold, playbackUT);", hold);
            Assert.Contains("NotePastEndHoldTick();", hold);
            string endSpawn = Body(src, "internal bool TryHoldForEndSpawn(");
            Assert.Contains("PlaceDroneOnEndOrbit(\"end-spawn\"", endSpawn);
            Assert.Contains("LogPastEndHoldSummary(\"end-spawn\");", endSpawn);
            string place = Body(src, "private void PlaceDroneOnEndOrbit(");
            Assert.Contains("ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(", place);
            Assert.Contains("rec.GroundScanEndOrbit, peInAtmosphere)", place);
            Assert.Contains("FarWatchGapDecisions.DecideEndOrbitPlacement(", place);
            Assert.Contains("CameraDrone.WriteState(drone, body, pos, vel)", place);
            string release = Body(src, "private void ReleasePastEndHold(");
            Assert.Contains("LogPastEndHoldSummary(\"released\");", release);
            string main = Read("Controllers/FarWatchController.cs");
            Assert.Contains("LogPastEndHoldSummary(\"watch-end\");", Body(main, "private void BeginHandoverBack()"));
            Assert.Contains("endOrbitPlacedRecordingId = null;", Body(main, "private void ResetPerWatchState()"));
            string host = Read("Controllers/ParsekFlightPlaybackHost.cs");
            Assert.Contains("UpdateHeldOrbitGhosts(PlaybackRows.All, currentUT);", host);
            string update = Body(host, "private void UpdateHeldOrbitGhosts(");
            Assert.Contains("ParsekPlaybackPolicy.DecideHeldGhostEndOrbit(", update);
            Assert.Contains("host.Positioner.TryPositionContinuationCoast(", update);
        }

        // catches: a looped ship's past-end hold sending the drone to the recording's own end orbit, which is
        // another one when the launch was aimed anew: the camera jumped 82.6 Gm and the watch never went on.
        [Fact]
        public void SourceGate_ALoopedShipsHoldKeepsTheDroneOnTheDrawnOrbit()
        {
            string src = Read("Controllers/FarWatchController.Gaps.cs");
            string hold = Body(src, "private void HoldPastRecordingEnd(");
            int loop = hold.IndexOf("else if (hold == FarWatchEndSpawnHold.Inertial && (loopWentOn || host.IsLoopUnitMemberForFarWatch(index)))", StringComparison.Ordinal);
            int keep = hold.IndexOf("KeepDroneOnDrawnOrbit(index, rec, playbackUT);", StringComparison.Ordinal);
            int place = hold.IndexOf("PlaceDroneOnEndOrbit(\"past-end\"", StringComparison.Ordinal);
            Assert.True(loop >= 0 && keep > loop && place > keep);
            string kept = Body(src, "private void KeepDroneOnDrawnOrbit(");
            Assert.DoesNotContain("WriteState(", kept);
            Assert.Contains("SetHoldPoint(", kept);
            // The body the drone flies round is read off the path that is drawn, not off the recording.
            Assert.Contains("ResolveRecordingBodyName(host.PlaybackTrajectoryForFarWatch(index, rec), endUT)", src);
            string follow = Read("Controllers/FarWatchController.cs");
            int drawn = follow.IndexOf("IPlaybackTrajectory trajectory = host.PlaybackTrajectoryForFarWatch(index, rec);", StringComparison.Ordinal);
            int body = follow.IndexOf("string recordingBody = ResolveRecordingBodyName(trajectory, playbackUT);", StringComparison.Ordinal);
            Assert.True(drawn >= 0 && body > drawn);
        }

        [Fact]
        public void KeptOnDrawnOrbitLine_NamesTheHold()
        {
            Assert.Equal("drone kept on the drawn orbit past the end of a looped piece: rec=#3 id=abc playbackUT=12.50 body=Sun hold=coast followed=True",
                FarWatchGapDecisions.FormatKeptOnDrawnOrbitLine(3, "abc", 12.5, "Sun", true, true));
            Assert.Contains("body=(none) hold=body-fixed followed=False",
                FarWatchGapDecisions.FormatKeptOnDrawnOrbitLine(3, null, 12.5, null, false, false));
        }

        // catches: a watch that waits for ever for a ghost the distance to the camera keeps unloaded.
        [Theory]
        [InlineData(true, true, false, true, true)]
        [InlineData(false, true, false, true, false)]
        [InlineData(true, false, false, true, false)]
        [InlineData(true, true, true, true, false)]
        [InlineData(true, true, false, false, false)]
        public void LoadsHandOverTarget_OnlyAnUnloadedFarGhostOfARunningFarWatch(
            bool running, bool hasState, bool visuals, bool beyond, bool expected)
        {
            Assert.Equal(expected, FarWatchGapDecisions.LoadsHandOverTarget(running, hasState, visuals, beyond));
        }

        [Fact]
        public void SourceGate_TheHandOverLoadsItsTargetBeforeItLooksForIt()
        {
            string transfer = Body(Read("Controllers/WatchModeController.cs"), "internal bool TransferWatchToNextSegment(");
            int load = transfer.IndexOf("LoadFarHandOverTarget(nextIndex, committed[nextIndex]);", StringComparison.Ordinal);
            int look = transfer.IndexOf("ghostStates.TryGetValue(nextIndex, out gs)", StringComparison.Ordinal);
            Assert.True(load >= 0 && look > load);
        }

        // ---------------------------------------------------------------- review follow-ups (1f456d430)

        // catches: a second past-end hold of the same recording in one watch skipping the
        // end-orbit placement (the once-per-ending latch never released).
        [Fact]
        public void SourceGate_ReleaseClearsTheEndOrbitLatch()
        {
            string src = Read("Controllers/FarWatchController.Gaps.cs");
            Assert.Contains("endOrbitPlacedRecordingId = null;", Body(src, "private void ReleasePastEndHold("));
        }

        // catches: the coast's seed built at the end while the completion fired later (a
        // trajectory-tail seed is converted with the body's rotation now, so its LAN would be
        // off by the rotation over the gap).
        [Theory]
        [InlineData(1500.0, 1000.0, 1500.0)]
        [InlineData(1000.0, 1000.0, 1000.0)]
        [InlineData(900.0, 1000.0, 1000.0)]
        [InlineData(double.NaN, 1000.0, 1000.0)]
        [InlineData(double.PositiveInfinity, 1000.0, 1000.0)]
        public void CoastSeedUT_IsTheCompletionsOwnUT(double completionUT, double endUT, double want)
        {
            Assert.Equal(want, ParsekPlaybackPolicy.ChooseCoastSeedUT(completionUT, endUT));
            string coast = Read("Controllers/ParsekPlaybackPolicy.ContinuationCoast.cs");
            Assert.Contains("ChooseCoastSeedUT(evt.CurrentUT, rec.EndUT)",
                Body(coast, "internal bool TryStartContinuationCoast("));
        }

        // catches: a later watch applying an earlier watch's flight-view camera state in map
        // view, or a segment transfer losing it.
        [Fact]
        public void LastFlightViewState_KeptOnlyAcrossASegmentTransfer()
        {
            Assert.True(WatchModeController.ShouldKeepLastFlightViewStateOnReset(true));
            Assert.False(WatchModeController.ShouldKeepLastFlightViewStateOnReset(false));
            string src = Read("Controllers/WatchModeController.cs");
            string reset = Body(src, "private void ResetWatchState(");
            Assert.Contains("ShouldKeepLastFlightViewStateOnReset(exitingForWatchSwitch)", reset);
            Assert.Contains("hasLastFlightViewCameraState = false;", reset);
        }

        // ---------------------------------------------------------------- predicted tail (FW-23)

        // catches: the follow reading a recorded segment as the predicted tail, or missing a
        // predicted segment (the far watch's positive line for lane FW-23 would never fire).
        [Fact]
        public void PredictedSegment_OnlyAnIsPredictedSegmentHoldingTheUT()
        {
            var segs = new List<OrbitSegment>
            {
                new OrbitSegment { startUT = 216.7, endUT = 1041.8, isPredicted = false },
                new OrbitSegment { startUT = 1078.05, endUT = 2186.58, isPredicted = true },
                new OrbitSegment { startUT = 2186.58, endUT = 2348.55, isPredicted = true },
            };
            Assert.Equal(-1, FarWatchGapDecisions.FindPredictedSegmentIndex(segs, 700.0));
            Assert.Equal(-1, FarWatchGapDecisions.FindPredictedSegmentIndex(segs, 1060.0));
            Assert.Equal(1, FarWatchGapDecisions.FindPredictedSegmentIndex(segs, 1078.05));
            Assert.Equal(1, FarWatchGapDecisions.FindPredictedSegmentIndex(segs, 1500.0));
            Assert.Equal(2, FarWatchGapDecisions.FindPredictedSegmentIndex(segs, 2300.0));
            Assert.Equal(-1, FarWatchGapDecisions.FindPredictedSegmentIndex(segs, 2348.6));
            Assert.Equal(-1, FarWatchGapDecisions.FindPredictedSegmentIndex(null, 1500.0));
            Assert.Equal(-1, FarWatchGapDecisions.FindPredictedSegmentIndex(segs, double.NaN));
        }

        [Fact]
        public void PredictedTailLines_AreInvariant()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("follow on the predicted tail rec=#8 id=pod segment=1 segUT=1078.1-2186.6 playbackUT=1078.20 body=Kerbin",
                    FarWatchGapDecisions.FormatPredictedTailEnterLine(8, "pod", 1, 1078.05, 2186.58, 1078.2, "Kerbin"));
                Assert.Equal("predicted tail follow summary reason=segment-change rec=#8 id=pod samples=900 notRendered=0 maxGhostDevM=12.5 spanUT=1078.2-2186.5",
                    FarWatchGapDecisions.FormatPredictedTailSummaryLine("segment-change", 8, "pod", 900, 0, 12.5, 1078.2, 2186.5));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        // catches: the predicted-tail tracker not wired into the follow resolve, or a frame
        // with the ghost not drawn skipped instead of counted on the predicted tail.
        [Fact]
        public void SourceGate_PredictedTailTrackerIsWired()
        {
            string gaps = Read("Controllers/FarWatchController.Gaps.cs");
            string resolve = Body(gaps, "private bool TryResolveFollowTarget(");
            int note = resolve.IndexOf("NotePredictedTailFollow(index, rec, playbackUT);", StringComparison.Ordinal);
            int past = resolve.IndexOf("FarWatchGapDecisions.IsPastRecordingEnd(", StringComparison.Ordinal);
            Assert.True(note >= 0 && note < past, "the predicted-tail tracker must see the end before the past-end hold");
            string main = Read("Controllers/FarWatchController.cs");
            string sample = Body(main, "internal void SampleGhostDeviation()");
            Assert.Contains("NotePredictedTailSample(false, 0.0);", sample);
            Assert.Contains("NotePredictedTailSample(true, dev);", sample);
            Assert.Contains("LogPredictedTailSummary(\"watch-end\");", Body(main, "private void BeginHandoverBack()"));
        }

        // ---------------------------------------------------------------- map through the gap

        // catches: the map vessel destroyed at the start of a continuation gap (the Mun watch:
        // left-orbit-segments at 59986.8 while the takeover was at 60949.4), held on after the
        // takeover (two map vessels), or held for a loop, debris, branch or non-orbiting end.
        [Theory]
        [InlineData(false, false, false, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, true)]
        [InlineData(false, false, false, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 59986.8, true)]
        [InlineData(false, false, false, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60949.4, false)]
        [InlineData(false, false, false, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.CarriedAtEnd, 60067.5, 60500.0, false)]
        [InlineData(false, false, false, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.None, double.NaN, 60500.0, false)]
        [InlineData(true, false, false, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, false)]
        [InlineData(false, true, false, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, false)]
        [InlineData(false, false, true, 0, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, false)]
        [InlineData(false, false, false, 1, (int)TerminalState.Orbiting, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, false)]
        [InlineData(false, false, false, 0, (int)TerminalState.Landed, true, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, false)]
        [InlineData(false, false, false, 0, (int)TerminalState.Orbiting, false, true, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, false)]
        [InlineData(false, false, false, 0, (int)TerminalState.Orbiting, true, false, (int)ContinuationTakeoverKind.HoldUntil, 60949.4, 60500.0, false)]
        public void ContinuationHoldMapRetention_HoldsUntilTheTakeover(bool future, bool loop, bool debris, int branch,
            int terminal, bool superseded, bool orbitData, int kind, double takeoverUT, double effUT, bool want)
        {
            Assert.Equal(want, ParsekPlaybackPolicy.DecideContinuationHoldMapRetention(future, loop, debris, branch,
                (TerminalState)terminal, superseded, orbitData, (ContinuationTakeoverKind)kind, takeoverUT, effUT));
        }

        // catches: the live form not reaching the shared continuation core (the Mun watch's
        // shape: #43 superseded by #45 of the same launch, #45 starting 880 s after #43's end).
        [Fact]
        public void ContinuationHoldMapRetention_TheMunWatchShape()
        {
            const string guid = "6f1b0c2e-0000-4000-8000-0000000000c3";
            var p43 = Orbiting("rec-m43", 59000, 60067.55);
            p43.VesselPersistentId = 977u;
            p43.RecordedVesselGuid = guid;
            p43.TerminalSpawnSupersededByRecordingId = "rec-m45";
            var p45 = Orbiting("rec-m45", 60949.4, 60969.18);
            p45.VesselPersistentId = 977u;
            p45.RecordedVesselGuid = guid;
            RecordingStore.AddCommittedInternal(p43);
            RecordingStore.AddCommittedInternal(p45);

            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(p43, false, false, 59986.8,
                RecordingStore.CommittedRecordings, out double takeoverUT, out string carrier));
            Assert.Equal(60949.4, takeoverUT, 6);
            Assert.Equal("rec-m45", carrier);
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(p43, false, false, 60500,
                RecordingStore.CommittedRecordings, out _, out _));
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(p43, false, false, 60949.4,
                RecordingStore.CommittedRecordings, out _, out _));
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(p43, true, false, 60500,
                RecordingStore.CommittedRecordings, out _, out _));
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(p45, false, false, 61000,
                RecordingStore.CommittedRecordings, out _, out _));
        }

        // catches: the no-segment arm removing the map vessel before checking the continuation
        // hold, the parked vessel keeping its segment bounds, or the removal at the takeover
        // not naming it.
        [Fact]
        public void SourceGate_NoSegmentArmHoldsAndParksThroughTheGap()
        {
            string src = Read("Ghost/GhostMapPresence.FlightMapLifecycle.cs");
            string arm = Body(src, "internal static void ResolveFlightMapNoSegmentArm(");
            int decide = arm.IndexOf("ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(", StringComparison.Ordinal);
            int park = arm.IndexOf("GhostMapPresence.ParkRetainedGhostOnTerminalOrbit(", StringComparison.Ordinal);
            int retain = arm.IndexOf("LogFlightContinuationMapRetention(", StringComparison.Ordinal);
            int remove = arm.IndexOf("GhostMapPresence.RemoveGhostVesselForRecording(", StringComparison.Ordinal);
            Assert.True(decide >= 0 && decide < park && park < retain && retain < remove,
                "the continuation hold must be decided before the fallback and retain before the removal");
            Assert.Contains("\"continuation-taken-over\"", arm);
            string lifecycle = Read("Ghost/GhostMapPresence.ProtoVesselLifecycle.cs");
            string parkBody = Body(lifecycle, "internal static void ParkRetainedGhostOnTerminalOrbit(");
            Assert.Contains("DropStoredOrbitWindow(pid);", parkBody);
            string drop = Body(Read("Ghost/GhostMapPresence.WatchedEndOrbit.cs"), "private static void DropStoredOrbitWindow(");
            Assert.Contains("ghostOrbitBounds.Remove(pid);", drop);
            Assert.Contains("ghostBodyFrameOrbitBounds.Remove(pid);", drop);
            // catches: the seed of the frame before kept, which hides line and icon for two frames (line-blink, CI-16).
            Assert.Contains("ShadowRenderDriver.DropStockConicSeedOfEarlierFrame(pid, MapRenderTrace.CurrentFrameCount());", drop);
        }

        // ---------------------------------------------------------------- camera

        // catches: a capture in map view reading the parked flight camera (stock's 150 km
        // maximum distance applied to the next ghost at the coast hand-over).
        [Theory]
        [InlineData(false, false, (int)WatchCameraCaptureSource.Live)]
        [InlineData(false, true, (int)WatchCameraCaptureSource.Live)]
        [InlineData(true, true, (int)WatchCameraCaptureSource.LastFlightView)]
        [InlineData(true, false, (int)WatchCameraCaptureSource.None)]
        public void CaptureSource_NeverTheLiveCameraInMapView(bool mapOn, bool hasLast, int want)
        {
            Assert.Equal((WatchCameraCaptureSource)want,
                WatchModeController.ChooseWatchCameraCaptureSource(mapOn, hasLast));
        }

        [Fact]
        public void MapViewToggleLine_IsInvariant()
        {
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("Watch camera map entry: rec=#43 farWatch=True mode=Free liveDistance=150000.0 lastFlightViewDistance=82.5",
                    WatchModeController.FormatWatchMapViewToggleLine(true, 43, true, 150000.0, true, 82.5,
                        WatchCameraMode.Free));
                Assert.Equal("Watch camera map exit: rec=#7 farWatch=False mode=HorizonLocked liveDistance=50.0 lastFlightViewDistance=none",
                    WatchModeController.FormatWatchMapViewToggleLine(false, 7, false, 50.0, false, 0.0,
                        WatchCameraMode.HorizonLocked));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        // catches: the capture reading the live flight camera in map view again, the map
        // tracker not running each watch frame, or the automatic switch running every frame
        // instead of at an orbit class change (owner rulings 2026-12-14: the camera changes only
        // at a set point; near and far watch alike), or the switch not easing.
        [Fact]
        public void SourceGate_CameraCaptureAndAutoModeRules()
        {
            string src = Read("Controllers/WatchModeController.cs");
            string capture = Body(src, "private bool TryCaptureActiveWatchCameraState(");
            Assert.Contains("ChooseWatchCameraCaptureSource(", capture);
            Assert.Contains("ReadMapViewEnabledCore()", capture);
            string update = Body(src, "internal void UpdateWatchCamera()");
            Assert.Contains("TrackWatchMapViewCamera();", update);
            string horizon = Body(src, "private void UpdateHorizonProxy(");
            Assert.Contains("StepWatchOrbitClass(state, body);", horizon);
            Assert.DoesNotContain("ChangeWatchCameraMode(", horizon);
            string step = Body(src, "private void StepWatchOrbitClass(");
            int unchanged = step.IndexOf("if (to == from)", System.StringComparison.Ordinal);
            int change = step.IndexOf("ChangeWatchCameraMode(state, next, byPlayer: false, carryView: !steppedGhost,", System.StringComparison.Ordinal);
            Assert.True(unchanged >= 0 && change > unchanged, "the mode changes only after a class change");
            Assert.Contains("ResetWatchOrbitClass();", step);
            // A chain transfer exits and re-enters the watch; the class must survive it, or a
            // change that happens at a seam never switches.
            string transfer = Body(src, "internal bool TransferWatchToNextSegment(");
            int exit = transfer.IndexOf("ExitWatchMode(skipCameraRestore: true);", System.StringComparison.Ordinal);
            int keep = transfer.IndexOf("WatchOrbitClass preservedOrbitClass = watchOrbitClass;", System.StringComparison.Ordinal);
            int put = transfer.IndexOf("watchOrbitClass = preservedOrbitClass;", System.StringComparison.Ordinal);
            Assert.True(keep >= 0 && exit > keep && put > exit, "the transfer carries the orbit class");
            // A first reading during the far watch's SOI turn waits for the turn to end.
            Assert.Contains("if (from == WatchOrbitClass.Unknown && (soiTurn || bodyChanged))", step);
            Assert.Contains("watchOrbitModeCheckPending = true;", step);
            Assert.Contains("host.IsFarWatchSoiTurnActive", step);
            // The far watch hand-back keeps the same ghost: its first reading keeps the carried mode.
            int handback = step.IndexOf("if (from == WatchOrbitClass.Unknown && watchOrbitFirstReadingKeepsMode)", StringComparison.Ordinal);
            int defer = step.IndexOf("if (from == WatchOrbitClass.Unknown && (soiTurn || bodyChanged))", StringComparison.Ordinal);
            Assert.True(handback >= 0 && defer > handback, "the hand-back keep comes before any first-reading switch");
            // A watch entered before the class could be read places the entry framing on the first
            // reading, never an ease; a V press in between is the player's set point.
            string fresh = Body(src, "private WatchOrbitClass ReadFreshWatchOrbitClass(");
            Assert.Contains("WatchCameraOrbitSwitch.ClassifyByHeight(reading.Altitude,", fresh);
            string enter = Body(src, "internal void EnterWatchMode(int index)");
            Assert.Contains("watchEntryClassUnread = !switching && ReadFreshWatchOrbitClass(gs) == WatchOrbitClass.Unknown;", enter);
            Assert.True(step.IndexOf("PlaceEntryFramingInMode(state, to);", StringComparison.Ordinal) > handback);
            string place0 = Body(src, "private void PlaceEntryFramingInMode(");
            Assert.Contains("host.PlaceFarWatchEntryView();", place0);
            Assert.DoesNotContain("ModeEase", place0);
            string change0 = Body(src, "private void ChangeWatchCameraMode(");
            Assert.Contains("watchEntryClassUnread = false;", change0);
            string entryView = Body(Read("Controllers/FarWatchController.CameraCarry.cs"), "internal void PlaceEntryView()");
            Assert.Contains("if (rewatchPadFramed && !curtainLifted)", entryView);
            Assert.Contains("ApplyRewatchPadFraming();", entryView);
            // The near watch's mode ease runs every watch frame, and a mode change remembers the
            // view the ease is going to.
            Assert.Contains("TickNearModeEase();", update);
            string remember = Body(src, "private void RememberCurrentWatchCameraState()");
            Assert.Contains("TryGetModeEaseTarget(cameraState.Mode, out easePitch, out easeHdg)", remember);
            string frame = Read("Controllers/WatchModeController.CameraFrame.cs");
            string place = Body(frame, "private void PlaceNearWatchViewAfterModeChange(");
            Assert.Contains("eased = TryStartNearModeEase(cam, viewOffset, fromMode, context);", place);
        }

        // ---------------------------------------------------------------- helpers

        private static Recording Orbiting(string id, double startUT, double endUT)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "P1",
                TerminalStateValue = TerminalState.Orbiting,
                TerminalOrbitBody = "Mun",
                TerminalOrbitSemiMajorAxis = 308627,
                TerminalOrbitEccentricity = 0.3035,
                TerminalOrbitInclination = 175.88,
                TerminalOrbitEpoch = 60091.47,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
        }

        internal static string Read(string rel)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar))));
        }

        private static string Body(string src, string signature)
        {
            int start = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "missing " + signature);
            int brace = src.IndexOf('{', start);
            int depth = 0;
            for (int i = brace; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return src.Substring(start, i - start + 1);
                }
            }
            return src.Substring(start);
        }
    }
}
