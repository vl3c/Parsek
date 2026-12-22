using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Map icons step 9 (todo MAP-ICON-GROUND-ENDINGS): the pure decisions behind a crash,
    /// landing or splashdown ghost keeping its map vessel, the chain re-point, the final-pose
    /// hold for a pending real spawn and the end-spawn target hand-off.
    /// </summary>
    [Collection("Sequential")]
    public class MapIconGroundEndingsTests : IDisposable
    {
        public MapIconGroundEndingsTests()
        {
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
        }

        // ---------- ResolveGhostProtoPresenceTerminal ------------------------------

        [Fact]
        public void PresenceTerminal_OwnEnding_NoBorrow()
        {
            Assert.Null(GhostMapPresence.ResolveGhostProtoPresenceTerminal(null));
            var rec = new Recording { RecordingId = "own", TerminalStateValue = TerminalState.Splashed };
            Assert.Equal(TerminalState.Splashed, GhostMapPresence.ResolveGhostProtoPresenceTerminal(rec));
            rec.TerminalStateValue = null;
            Assert.Null(GhostMapPresence.ResolveGhostProtoPresenceTerminal(rec));
        }

        // ---------- IsInsideSurfaceHold -------------------------------------------

        [Theory]
        [InlineData(TerminalState.Landed, 150.0, true)]     // inside the hold
        [InlineData(TerminalState.Splashed, 200.0, true)]   // at the end
        [InlineData(TerminalState.Landed, 100.0, false)]    // at the last sample: the samples cover it
        [InlineData(TerminalState.Landed, 200.5, false)]    // past the end
        [InlineData(TerminalState.Destroyed, 150.0, false)] // a crash has no surface hold
        [InlineData(TerminalState.Orbiting, 150.0, false)]
        public void IsInsideSurfaceHold_LandedOrSplashedBetweenLastSampleAndEnd(
            TerminalState terminal, double ut, bool expected)
        {
            Assert.Equal(expected, GhostMapPresence.IsInsideSurfaceHold(terminal, 100.0, 200.0, ut));
        }

        [Fact]
        public void IsInsideSurfaceHold_NoEndingOrNoSamples_IsFalse()
        {
            Assert.False(GhostMapPresence.IsInsideSurfaceHold(null, 100.0, 200.0, 150.0));
            Assert.False(GhostMapPresence.IsInsideSurfaceHold(TerminalState.Landed, double.NaN, 200.0, 150.0));
            Assert.False(GhostMapPresence.IsInsideSurfaceHold(TerminalState.Landed, 100.0, 200.0, double.NaN));
        }

        [Fact]
        public void IsInsideGhostLife_CountsTheSurfaceHold()
        {
            // A landing whose recording ends 60 s after touchdown: its map vessel lives to the end.
            var rec = new Recording { RecordingId = "hold", TerminalStateValue = TerminalState.Landed };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 50.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 140.0, bodyName = "Kerbin", altitude = 0.0 });
            rec.ExplicitEndUT = 200.0;

            Assert.True(GhostMapPresence.IsInsideGhostLife(rec, 180.0));

            // Mirror: the same samples with a crash ending have no hold past the last sample.
            rec.TerminalStateValue = TerminalState.Destroyed;
            Assert.False(GhostMapPresence.IsInsideGhostLife(rec, 180.0));
        }

        // ---------- terminal real-spawn retention ---------------------------------

        private static Recording Spawnable(TerminalState terminal)
        {
            var rec = new Recording
            {
                RecordingId = "spawn-" + terminal,
                VesselName = "Lander",
                VesselSnapshot = new ConfigNode("VESSEL"),
                TerminalStateValue = terminal,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Mun", altitude = 10.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 140.0, bodyName = "Mun", altitude = 0.0 });
            rec.ExplicitEndUT = 200.0;
            return rec;
        }

        [Fact]
        public void RetainForTerminalRealSpawn_LandedAndSplashed_RetainedWithSamples()
        {
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(
                Spawnable(TerminalState.Landed), hasFutureSegment: false));
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(
                Spawnable(TerminalState.Splashed), hasFutureSegment: false));

            // No samples: nowhere to hold the icon.
            var empty = Spawnable(TerminalState.Landed);
            empty.Points.Clear();
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(empty, false));

            // A crash never spawns a real vessel.
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(
                Spawnable(TerminalState.Destroyed), false));

            // Already spawned: the real vessel shows itself.
            var spawned = Spawnable(TerminalState.Landed);
            spawned.VesselSpawned = true;
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapPresenceForTerminalRealSpawn(spawned, false));
        }

        [Fact]
        public void RetainMapConic_OrbitingOnly()
        {
            // A landing's vessel must not be parked on its parking orbit while it descends.
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapConicForTerminalRealSpawn(
                Spawnable(TerminalState.Landed), false));
            Assert.False(ParsekPlaybackPolicy.ShouldRetainMapConicForTerminalRealSpawn(null, false));

            var orbiting = Spawnable(TerminalState.Orbiting);
            orbiting.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 100.0, endUT = 200.0, bodyName = "Mun", semiMajorAxis = 250000.0
            });
            Assert.True(ParsekPlaybackPolicy.ShouldRetainMapConicForTerminalRealSpawn(orbiting, false));
        }

        [Fact]
        public void HoldPlacedForTerminalRealSpawn_PastTheEndOfARetainedSurfaceEnding()
        {
            var landed = Spawnable(TerminalState.Landed);
            Assert.True(ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(landed, false, 200.0));
            Assert.True(ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(landed, false, 260.0));
            // Inside the life the ordinary Placed source carries it.
            Assert.False(ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(landed, false, 150.0));
            // A loop replay rebuilds at every window and never holds.
            Assert.False(ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(landed, true, 260.0));
            Assert.False(ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(landed, false, double.NaN));
            // An orbiting ending waits on its conic instead.
            Assert.False(ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(
                Spawnable(TerminalState.Orbiting), false, 260.0));
            Assert.False(ParsekPlaybackPolicy.ShouldHoldPlacedForTerminalRealSpawn(
                Spawnable(TerminalState.Destroyed), false, 260.0));
        }

        // ---------- final pose ----------------------------------------------------

        [Theory]
        // The enum is internal, so the rows carry its names. A terminal-branch ghost whose line
        // is held underground past its end is NOT placed at its final pose (S1.7 `2026-12-08_1051`
        // PARSEK-FAIL: that froze the stock icon at a stale point; it falls back instead).
        [InlineData("PastEnd", true, true)]
        [InlineData("PastEnd", false, false)]
        [InlineData("Recorded", true, false)]
        [InlineData("Tail", true, false)]
        [InlineData("BeforeStart", true, false)]
        public void ShouldPlaceAtFinalPose_OnlyAHeldGhostPastItsEnd(
            string pose, bool hold, bool expected)
        {
            Assert.Equal(expected, GhostIconPlacement.ShouldPlaceAtFinalPose(
                (GhostIconPoseKind)Enum.Parse(typeof(GhostIconPoseKind), pose), hold));
        }

        [Fact]
        public void ResolveFinalPoseUTs_EndThenLastSample()
        {
            Assert.Equal(new[] { 200.0, 140.0 }, GhostIconPlacement.ResolveFinalPoseUTs(200.0, 140.0));
            Assert.Equal(new[] { 140.0 }, GhostIconPlacement.ResolveFinalPoseUTs(140.0, 140.0));
            Assert.Equal(new[] { 140.0 }, GhostIconPlacement.ResolveFinalPoseUTs(double.NaN, 140.0));
            Assert.Equal(new[] { 140.0 }, GhostIconPlacement.ResolveFinalPoseUTs(double.PositiveInfinity, 140.0));
        }

        // ---------- chain re-point ------------------------------------------------

        [Theory]
        // hasPrev, prevIsNew, prevHasVessel, newHasVessel, accepted, loop, ownerInWindow, newLater, expected
        [InlineData(true, false, true, false, true, false, false, true, "Repoint")]
        [InlineData(true, false, true, false, false, false, false, true, "RemoveAndCreate")]
        [InlineData(false, false, false, false, true, false, false, true, "Create")]
        [InlineData(true, true, true, false, true, false, false, true, "Create")]
        [InlineData(true, false, false, false, true, false, false, true, "Create")]
        [InlineData(true, false, true, true, true, false, false, true, "None")]
        // Map icons step 10: a loop replay re-points too (it used to remove and re-create).
        [InlineData(true, false, true, false, true, true, false, true, "Repoint")]   // owner kept out of window
        [InlineData(true, false, true, false, true, true, false, false, "Repoint")]  // next cycle's first piece
        [InlineData(true, false, true, false, true, true, true, true, "Repoint")]    // a later piece while the owner flies
        [InlineData(true, false, true, false, true, true, true, false, "Wait")]      // an earlier piece while the owner flies
        [InlineData(true, false, true, false, false, true, false, true, "RemoveAndCreate")]
        [InlineData(true, false, true, true, true, true, true, false, "None")]
        // The owner-in-window input means nothing off the loop path.
        [InlineData(true, false, true, false, true, false, true, false, "Repoint")]
        public void DecideChainRepoint_TruthTable(
            bool hasPrev, bool prevIsNew, bool prevHasVessel, bool newHasVessel, bool accepted,
            bool loop, bool ownerInWindow, bool newLater, string expected)
        {
            Assert.Equal(expected, GhostMapPresence.DecideChainRepoint(
                hasPrev, prevIsNew, prevHasVessel, newHasVessel, accepted, loop, ownerInWindow, newLater).ToString());
        }

        // ---------- end-spawn hand-off --------------------------------------------

        [Fact]
        public void ShouldRestoreFlightSpawnHandoff_FreshSpawnOfATargetedOrFocusedGhost()
        {
            var targeted = new GhostMapPresence.TrackingStationSpawnHandoffState(77u, true, false);
            var focused = new GhostMapPresence.TrackingStationSpawnHandoffState(77u, false, true);
            var neither = new GhostMapPresence.TrackingStationSpawnHandoffState(77u, false, false);

            Assert.True(GhostMapPresence.ShouldRestoreFlightSpawnHandoff(0u, 900u, targeted));
            Assert.True(GhostMapPresence.ShouldRestoreFlightSpawnHandoff(0u, 900u, focused));
            Assert.False(GhostMapPresence.ShouldRestoreFlightSpawnHandoff(0u, 900u, neither));
            // No spawn happened, or the pid did not change (an earlier spawn): nothing moves.
            Assert.False(GhostMapPresence.ShouldRestoreFlightSpawnHandoff(0u, 0u, targeted));
            Assert.False(GhostMapPresence.ShouldRestoreFlightSpawnHandoff(900u, 900u, targeted));
            Assert.False(GhostMapPresence.ShouldRestoreFlightSpawnHandoff(0u, 900u, default(GhostMapPresence.TrackingStationSpawnHandoffState)));
        }
    }
}
