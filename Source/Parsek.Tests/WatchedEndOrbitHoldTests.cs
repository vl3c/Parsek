using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Holds of a watched ghost that stays in orbit (todo WATCH-HOLD-FAMILY-LEFTOVERS): the drone's
    /// hold while a loop copy is over, the rewatch drone that lost its target, and the map vessel of
    /// a ghost coasting past an unfinished, Docked or Boarded end.
    /// </summary>
    [Collection("Sequential")]
    public class WatchedEndOrbitHoldTests : IDisposable
    {
        private const uint Pid = 4242u;
        private readonly List<string> logLines = new List<string>();
        private readonly CelestialBody kerbin;

        public WatchedEndOrbitHoldTests()
        {
            GhostMapPresence.ResetForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            kerbin = StateVectorOrbitUpdateCharacterizationTests.Alive(
                TestBodyRegistry.CreateBody("Kerbin", 600000.0, 3.5316e12));
            GhostMapPresence.FindBodyByNameForTesting = name =>
                string.Equals(name, "Kerbin", StringComparison.Ordinal) ? kerbin : null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            GhostMapPresence.ResetForTesting();
            GhostMapPresence.ClearFlightMapPresenceState();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ the drone's holds

        // catches: an orbiting copy's drone pinned over the ground until the next copy; a landed,
        // suborbital or destroyed copy's drone left to fall; an ending that coasts trusted over a
        // drone orbit that does not clear the body; the drone leaving a ghost the engine keeps at
        // its end spot.
        [Theory]
        [InlineData(true, (int)TerminalState.Orbiting, false, false, true, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData(true, (int)TerminalState.Docked, true, false, true, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData(true, null, true, false, true, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData(true, null, false, false, true, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData(true, (int)TerminalState.Landed, false, false, true, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData(true, (int)TerminalState.SubOrbital, false, false, true, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData(true, (int)TerminalState.Destroyed, false, false, true, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData(true, (int)TerminalState.Orbiting, false, false, false, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData(true, (int)TerminalState.Orbiting, false, true, true, (int)FarWatchEndSpawnHold.BodyFixed)]
        [InlineData(false, (int)TerminalState.Landed, false, false, true, (int)FarWatchEndSpawnHold.Inertial)]
        [InlineData(false, (int)TerminalState.Orbiting, false, false, false, (int)FarWatchEndSpawnHold.BodyFixed)]
        public void LoopCopyHold_CoastsOnlyOnAClearOrbit(bool betweenCopies, int? terminal, bool unfinishedClear,
            bool ghostAtEndSpot, bool droneClear, int want)
        {
            TerminalState? t = terminal.HasValue ? (TerminalState?)terminal.Value : null;
            Assert.Equal((FarWatchEndSpawnHold)want, FarWatchGapDecisions.ChooseLoopCopyHold(
                betweenCopies, t, unfinishedClear, ghostAtEndSpot, droneClear));
        }

        [Fact]
        public void LoopCopyHoldLine_NamesWhatItWasChosenFrom()
        {
            string line = FarWatchGapDecisions.FormatLoopCopyHoldLine(FarWatchEndSpawnHold.Inertial, true,
                null, false, true, 3, "abc", "Mun", 12345.6);
            Assert.Equal("loop copy hold: drone hold=Inertial betweenCopies=True terminal=(none) ghostAtEndSpot=False "
                + "droneOnClearOrbit=True rec=#3 id=abc body=Mun altM=12346", line);
        }

        // catches: the rewatch drone in a clear orbit pinned over the ground for the countdown, or
        // a body-fixed hold already set dropped for it.
        [Theory]
        [InlineData(true, false, true, (int)FarWatchLostTargetHold.None)]
        [InlineData(true, false, false, (int)FarWatchLostTargetHold.SetAndWriteHold)]
        [InlineData(true, true, true, (int)FarWatchLostTargetHold.WriteHold)]
        [InlineData(false, false, false, (int)FarWatchLostTargetHold.None)]
        public void LostTargetHold_CoastsOnAClearOrbit(bool rewatch, bool held, bool droneClear, int want)
        {
            Assert.Equal((FarWatchLostTargetHold)want,
                FarWatchGapDecisions.DecideRewatchLostTargetHold(rewatch, true, held, false, droneClear));
        }

        // catches: the decisions built and not asked, or the body-fixed write reached by a coast.
        [Fact]
        public void Wiring_TheHoldsAskTheDronesOwnOrbit()
        {
            string gaps = Read("Controllers/FarWatchController.Gaps.cs");
            int holdLast = gaps.IndexOf("case FarWatchFollowSource.HoldLast:", StringComparison.Ordinal);
            int call = gaps.IndexOf("HoldForLoopCopy(index, rec, watchedCycle == FarWatchGapDecisions.HoldCycle);", StringComparison.Ordinal);
            Assert.True(holdLast > 0 && call > holdLast);
            string hold = Body(gaps, "private void HoldForLoopCopy(");
            Assert.Contains("FarWatchGapDecisions.ChooseLoopCopyHold(", hold);
            Assert.Contains("IsDroneOnClearOrbit()", hold);
            Assert.Contains("host.IsWatchedLineEndHeldForFarWatch(index)", hold);
            int gate = hold.IndexOf("if (surfaceHeld)", StringComparison.Ordinal);
            Assert.True(gate > 0 && gate < hold.IndexOf("WriteHoldPoint();", StringComparison.Ordinal));
            Assert.DoesNotContain("WriteState(", hold);
            string lost = Body(Read("Controllers/FarWatchController.Rewatch.cs"), "private void HoldRewatchDroneWithoutTarget(");
            Assert.Contains("IsDroneOnClearOrbit()", lost);
        }

        // ------------------------------------------------------------------ the map vessel

        // catches: a loop replay, a landed end or a ghost no hold keeps getting its map vessel parked.
        [Theory]
        [InlineData(true, true, true, false, true)]
        [InlineData(false, true, true, false, false)]
        [InlineData(true, false, true, false, false)]
        [InlineData(true, true, false, false, false)]
        [InlineData(true, true, true, true, false)]
        public void MapHold_WantedOnlyForAHeldGhostPastAClearOrbitEnd(bool held, bool pastEnd, bool clear, bool loop, bool want)
        {
            Assert.Equal(want, WatchedEndOrbitMapHold.IsWanted(held, pastEnd, clear, loop));
        }

        // catches: a hold of another recording kept for the new one, or one forgotten with its map
        // vessel still parked (it would stay on that orbit for good, in no pass's store).
        [Fact]
        public void MapHold_ReleasesBeforeItIsForgotten()
        {
            Assert.Equal(WatchedEndOrbitMapHold.Step.None, WatchedEndOrbitMapHold.DecideStep(null, false, "a"));
            Assert.Equal(WatchedEndOrbitMapHold.Step.Start, WatchedEndOrbitMapHold.DecideStep(null, true, "a"));
            var hold = new WatchedEndOrbitMapHold { RecordingId = "a", ParkedPid = Pid };
            Assert.Equal(WatchedEndOrbitMapHold.Step.Keep, WatchedEndOrbitMapHold.DecideStep(hold, true, "a"));
            Assert.Equal(WatchedEndOrbitMapHold.Step.Release, WatchedEndOrbitMapHold.DecideStep(hold, true, "b"));
            Assert.Equal(WatchedEndOrbitMapHold.Step.Release, WatchedEndOrbitMapHold.DecideStep(hold, false, "a"));
            hold.Released = true;
            Assert.Equal(WatchedEndOrbitMapHold.Step.Release, WatchedEndOrbitMapHold.DecideStep(hold, true, "a"));
            hold.ParkedPid = 0u;
            Assert.Equal(WatchedEndOrbitMapHold.Step.Forget, WatchedEndOrbitMapHold.DecideStep(hold, true, "a"));
        }

        [Theory]
        [InlineData(0u, false, false, true)]
        [InlineData(7u, false, false, true)]
        [InlineData(Pid, false, false, false)]
        [InlineData(Pid, true, false, true)]
        [InlineData(Pid, false, true, true)]
        public void MapPark_OnceUnlessWrittenOver(uint parked, bool bounds, bool placed, bool want)
        {
            Assert.Equal(want, GhostMapPresence.NeedsWatchedEndOrbitPark(parked, Pid, bounds, placed));
        }

        // catches: the parked vessel left in a store whose pass removes it (conic, placed) or pins
        // it on the last recorded point (state vector), or not handed back when the hold is over.
        [Fact]
        public void MapPark_StaysOutOfEveryPass_AndComesBackAsPlaced()
        {
            var rec = new Recording { RecordingId = "dock-piece", VesselName = "Piece", TerminalStateValue = TerminalState.Docked };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 100000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 160.0, bodyName = "Kerbin", altitude = 100000.0 });
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, Pid);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);
            GhostMapPresence.flightStateVectorOrbitTrajectories[0] = rec;
            GhostMapPresence.flightLastMapOrbitByIndex[0] = ("Kerbin", 700000.0, 0.01);
            GhostMapPresence.flightPlacedMapVessels[0] = new GhostMapPresence.PendingMapVessel(rec, false, null);
            // Parked on an earlier frame: applying the orbit needs a live Planetarium, so its order is
            // pinned by Wiring_TheParkAppliesTheOrbit_ThenDropsItsWindow.
            var hold = new WatchedEndOrbitMapHold { RecordingId = rec.RecordingId, Index = 0, EndUT = 160.0, ParkedPid = Pid,
                Segment = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 705000.0 } };

            GhostMapPresence.ServeWatchedEndOrbitHold(hold, 170.0);

            Assert.Equal(Pid, hold.ParkedPid);
            Assert.Empty(GhostMapPresence.flightStateVectorOrbitTrajectories);
            Assert.Empty(GhostMapPresence.flightLastMapOrbitByIndex);
            Assert.Empty(GhostMapPresence.flightPlacedMapVessels);

            hold.Released = true;
            GhostMapPresence.ServeWatchedEndOrbitHold(hold, 180.0);

            Assert.Equal(0u, hold.ParkedPid);
            Assert.True(GhostMapPresence.flightPlacedMapVessels.ContainsKey(0));
            Assert.True(GhostMapPresence.IsPlacedCarrierGhostPid(Pid));
            Assert.Contains(logLines, l => l.Contains("Map vessel released from the watched ghost's end orbit")
                && l.Contains("handed back"));
        }

        // catches: the orbit's own window left on the parked vessel (past the end it hides the line),
        // the carrier mode left on (no line, the placed writer moves it), or a park counted before
        // its orbit is on the vessel.
        [Fact]
        public void Wiring_TheParkAppliesTheOrbit_ThenDropsItsWindow()
        {
            string serve = Body(Read("Ghost/GhostMapPresence.WatchedEndOrbit.cs"), "internal static void ServeWatchedEndOrbitHold(");
            int refuse = serve.IndexOf("vessel.orbitDriver == null", StringComparison.Ordinal);
            int stores = serve.IndexOf("flightPlacedMapVessels.Remove(idx);", StringComparison.Ordinal);
            int placed = serve.IndexOf("ClearGhostVesselPlaced(idx,", StringComparison.Ordinal);
            int apply = serve.IndexOf("ApplyOrbitToVessel(vessel, hold.Segment,", StringComparison.Ordinal);
            int drop = serve.IndexOf("DropStoredOrbitWindow(pid);", StringComparison.Ordinal);
            int parked = serve.IndexOf("hold.ParkedPid = pid;", StringComparison.Ordinal);
            Assert.True(refuse > 0 && refuse < stores && stores < placed && placed < apply && apply < drop && drop < parked);
        }

        // catches: a vessel whose end orbit cannot be applied taken out of the passes all the same,
        // which leaves its icon frozen on the old orbit.
        [Fact]
        public void MapPark_WithNoOrbitDriver_LeavesTheVesselToThePasses()
        {
            Vessel ghost = StateVectorOrbitUpdateCharacterizationTests.SvGhost(0, Pid, withDriver: false);
            GhostMapPresence.TrackRecordingGhostVesselForTesting(0, ghost);
            GhostMapPresence.flightLastMapOrbitByIndex[0] = ("Kerbin", 700000.0, 0.01);
            var hold = new WatchedEndOrbitMapHold { RecordingId = "x", Segment = new OrbitSegment { bodyName = "Kerbin" } };
            GhostMapPresence.ServeWatchedEndOrbitHold(hold, 170.0);
            Assert.Equal(0u, hold.ParkedPid);
            Assert.True(GhostMapPresence.flightLastMapOrbitByIndex.ContainsKey(0));
            Assert.Contains(logLines, l => l.Contains("end orbit cannot be applied"));
        }

        // catches: a hand-back of a vessel the end of the hold already removed.
        [Fact]
        public void MapRelease_WithTheVesselGone_HandsNothingBack()
        {
            var hold = new WatchedEndOrbitMapHold { RecordingId = "gone", Released = true, ParkedPid = Pid };
            GhostMapPresence.ServeWatchedEndOrbitHold(hold, 180.0);
            Assert.Equal(0u, hold.ParkedPid);
            Assert.Empty(GhostMapPresence.flightPlacedMapVessels);
            Assert.Contains(logLines, l => l.Contains("nothing to hand back"));
        }

        // catches: the park running after a pass that can remove the vessel, the host reading the
        // stored terminal orbit on its own, or the hold never reaching the lifecycle.
        [Fact]
        public void Wiring_TheHoldIsServedBeforeThePasses_OnTheSharedEndOrbit()
        {
            string life = Body(Read("Ghost/GhostMapPresence.FlightMapLifecycle.cs"), "internal static void UpdateFlightMapGhostLifecycle(");
            int serve = life.IndexOf("ServeWatchedEndOrbitHold(watchedEndOrbitHold, currentUT);", StringComparison.Ordinal);
            Assert.True(serve > 0 && serve < life.IndexOf("RunFlightMapDeferredCreatePass", StringComparison.Ordinal));
            Assert.Contains("policy.WatchedEndOrbitMapHold)", Read("MapRender/MapViewScene.cs"));
            string host = Read("Controllers/ParsekFlightPlaybackHost.cs");
            string update = Body(host, "private void UpdateWatchedEndOrbitMapHold(");
            Assert.Contains("ParsekPlaybackPolicy.TryResolveContinuationEndOrbit(", update);
            Assert.DoesNotContain(".TerminalOrbit", update);
            Assert.Contains("UpdateWatchedEndOrbitMapHold(index, rec, slotHeld, currentUT);",
                Body(host, "private void UpdateWatchedHoldGhost("));
        }

        private static string Read(string relative)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", relative.Replace('/', Path.DirectorySeparatorChar))))
                .Replace("\r\n", "\n");
        }

        private static string Body(string src, string signature)
        {
            int at = src.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "missing: " + signature);
            int end = src.IndexOf("\n        }\n", at, StringComparison.Ordinal);
            Assert.True(end > at, "no end: " + signature);
            return src.Substring(at, end - at);
        }
    }
}
