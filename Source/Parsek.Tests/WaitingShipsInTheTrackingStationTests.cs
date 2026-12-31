using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Item 38 of the design review (todo STANDING-SHIP-NOT-IN-THE-TRACKING-STATION): the Tracking Station lists a ship
    /// that waits between two saved flights. One that landed keeps its map vessel at its final pose until a later flight
    /// takes it over or the day it is removed; one a rewind holds back is listed from the rewind save's copy.
    /// </summary>
    [Collection("Sequential")]
    public class WaitingShipsInTheTrackingStationTests : IDisposable
    {
        public WaitingShipsInTheTrackingStationTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            ParsekScenario.SetInstanceForTesting(null);
            Ledger.ResetForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            GhostMapPresence.ResetForTesting();
        }

        // The Tracking Station's own question for a map vessel on the ground, asked on every refresh and create.
        private static GhostMapPresence.TrackingStationGhostSource Ask(
            Recording rec, double ut, out TrajectoryPoint at, out string why)
        {
            int idx = RecordingStore.CommittedRecordings.ToList().IndexOf(rec);
            return GhostMapPresence.ResolveTrackingStationPlacedSource(idx, rec, new HashSet<string>(), ut, ut,
                GhostPlaybackLogic.LoopUnitSet.Empty, "test", out _, out at, out why);
        }

        [Theory]
        [InlineData(TerminalState.Landed, GameActionType.VesselRecovered)]
        [InlineData(TerminalState.Splashed, GameActionType.VesselTerminated)]
        public void LandedShipRemovedLater_IsListedUntilThatDay(TerminalState ending, GameActionType row)
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(ending, row);
            foreach (double ut in new[] { 150.0, 200.0, 250.0, 4999.0 })
            {
                Assert.Equal(GhostMapPresence.TrackingStationGhostSource.Placed, Ask(rec, ut, out TrajectoryPoint at, out _));
                if (ut >= 200) Assert.Equal(200, at.ut);
            }
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, Ask(rec, 5000, out _, out string why));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipVesselRemoved, why);
        }

        // catches: the log naming what the resolver tried last ("no-state-vector-point", or "terminal-Landed" with an orbit
        // on the way) when the ship leaves the list, not the removal that ended its wait.
        [Fact]
        public void TheReasonItLeaves_IsTheRemoval_WithAnOrbitOnTheWayToo()
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.Landed);
            rec.OrbitSegments.Add(new OrbitSegment
                { bodyName = "Kerbin", startUT = 120, endUT = 160, semiMajorAxis = 700000, eccentricity = 0.01 });
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.Placed, Ask(rec, 4999, out _, out string waiting));
            Assert.NotEqual(GhostMapPresence.TrackingStationGhostSkipVesselRemoved, waiting);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, Ask(rec, 5000, out _, out string why));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipVesselRemoved, why);
        }

        // catches: the removal named for a ship the list leaves out for a reason of its own.
        [Fact]
        public void AReasonOfItsOwn_IsKept_PastTheRemovalToo()
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.Landed);
            rec.PlaybackEnabled = false;
            Ask(rec, 5000, out _, out string why);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSkipPlaybackDisabled, why);
        }

        // catches: the wait given to every landed ship, whose real ship stands there from its end on.
        [Fact]
        public void LandedShipNothingWaitsFor_LeavesTheListAtItsEnd()
        {
            Recording rec = LandedShipBetweenFlightsTests.Flight("first", 100, 200, TerminalState.Landed);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.Placed, Ask(rec, 150, out _, out _));
            Assert.Equal(GhostMapPresence.TrackingStationGhostSource.None, Ask(rec, 250, out _, out string why));
            Assert.Equal("no-state-vector-point", why);
        }

        [Theory]
        [InlineData(false, false, true)]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        public void OnlyAShip_InItsRealRun_Waits(bool debris, bool looped, bool waits)
        {
            Recording rec = ShipRemovedLaterWaitsTests.RemovedLater(TerminalState.Landed);
            rec.IsDebris = debris;
            rec.LoopPlayback = looped;
            Assert.Equal(waits, GhostMapPresence.WaitsWhereItLanded(rec, 300, out _));
        }

        // ---- the ships a rewind holds back ----

        private static RewindVesselHold.Hold Hold(uint pid = 77, string guid = "a", ConfigNode copy = null)
            => new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry { Pid = pid, LaunchGuid = guid, FirstClaimUT = 900 },
                VesselName = "Relay", Snapshot = copy ?? new ConfigNode("VESSEL"),
            };

        [Theory]
        [InlineData(100, false, false, null)]
        [InlineData(900, false, false, "claimed")]
        [InlineData(100, true, false, "real-ship-there")]
        [InlineData(100, false, true, "covered-by-recording")]
        public void HeldShip_IsListedUntilItsFlight_NeverBesideAnother(double ut, bool real, bool drawn, string expected)
            => Assert.Equal(expected, GhostMapPresence.DecideHeldShipHideReason(
                Hold(), ut, (pid, guid) => real && pid == 77 && guid == "a", (pid, guid) => drawn && pid == 77 && guid == "a"));

        [Fact]
        public void HeldShip_WithNoCopyToDraw_IsNotListed()
        {
            RewindVesselHold.Hold hold = Hold();
            hold.Snapshot = null;
            Assert.Equal("no-snapshot", GhostMapPresence.DecideHeldShipHideReason(hold, 100, null, null));
            Assert.Equal("no-hold", GhostMapPresence.DecideHeldShipHideReason(null, 100, null, null));
        }

        // catches: two ghosts of one ship, the waiting recording's and the held copy's; and a relaunch of the same craft hiding it.
        [Fact]
        public void HeldShip_YieldsToTheRecordingGhostOfItsOwnLaunch()
        {
            const string a = "11111111111111111111111111111111", b = "22222222222222222222222222222222";
            var rows = new List<Recording>
            {
                new Recording { RecordingId = "r0", VesselPersistentId = 77, RecordedVesselGuid = b },
                new Recording { RecordingId = "r1", VesselPersistentId = 77, RecordedVesselGuid = a },
            };
            Assert.False(GhostMapPresence.IsShipDrawnByARecordingGhost(77, a, new[] { 0 }, rows, row => false));
            Assert.True(GhostMapPresence.IsShipDrawnByARecordingGhost(77, a, new[] { 0, 1 }, rows, row => false));
            Assert.False(GhostMapPresence.IsShipDrawnByARecordingGhost(78, a, new[] { 0, 1, 9 }, rows, row => false));
            // catches: a member of a looped mission, hidden between two runs, taken for the ship.
            Assert.False(GhostMapPresence.IsShipDrawnByARecordingGhost(77, a, new[] { 0, 1 }, rows, row => row == 1));
            rows[1].LoopPlayback = true;
            Assert.False(GhostMapPresence.IsShipDrawnByARecordingGhost(77, a, new[] { 1 }, rows, row => false));
        }

        [Fact]
        public void HeldShip_IsBuiltFromTheCopy_WithNoRecordingOfItsOwn()
        {
            var copy = new ConfigNode("VESSEL");
            copy.AddValue("name", "Named in the copy");
            copy.AddValue("type", "Relay");
            RewindVesselHold.Hold hold = Hold(copy: copy);
            Recording standIn = GhostMapPresence.BuildHeldShipStandIn(hold);
            Assert.Equal("Relay", standIn.VesselName);
            Assert.Same(copy, standIn.VesselSnapshot);
            Assert.True(string.IsNullOrEmpty(standIn.RecordingId));
            hold.VesselName = null;
            Assert.Equal("Named in the copy", GhostMapPresence.BuildHeldShipStandIn(hold).VesselName);
        }

        // catches: a held ship listed under its old name after a rename, or a rename that reaches a relaunch of the craft.
        [Fact]
        public void HeldShip_IsNamedByARecordingOfItsOwnLaunch()
        {
            const string a = "11111111111111111111111111111111", b = "22222222222222222222222222222222";
            var rows = new List<Recording>
            {
                null,
                new Recording { RecordingId = "other", VesselPersistentId = 77, RecordedVesselGuid = b, VesselName = "Other launch" },
                new Recording { RecordingId = "unknown", VesselPersistentId = 77, VesselName = "No guid" },
                new Recording { RecordingId = "piece", VesselPersistentId = 77, RecordedVesselGuid = a, IsDebris = true, VesselName = "Relay Debris" },
            };
            Assert.Null(GhostMapPresence.FindRecordingOfHeldShip(77, a, rows));
            rows.Add(new Recording { RecordingId = "own", VesselPersistentId = 77, RecordedVesselGuid = a, VesselName = "Renamed" });
            Recording found = GhostMapPresence.FindRecordingOfHeldShip(77, a, rows);
            Assert.Equal("own", found?.RecordingId);
            Assert.Null(GhostMapPresence.FindRecordingOfHeldShip(77, null, rows));
            Assert.Equal("Renamed", GhostMapPresence.BuildHeldShipStandIn(Hold(), found.VesselName).VesselName);
        }

        // catches: a click on a held ship's icon opening a box that says "Recording: unavailable".
        [Fact]
        public void HeldShip_HasNoPopup()
        {
            TrackingStationGhostSelectionInfo Clicked(bool hasRecording) => new TrackingStationGhostSelectionInfo(
                42u, "Ghost: Relay", -1, null, double.NaN, double.NaN, null, false, 0u, hasRecording, showPopup: true);
            Assert.False(ParsekTrackingStation.ShouldOpenSelectedGhostPopup(Clicked(false)));
            Assert.True(ParsekTrackingStation.ShouldOpenSelectedGhostPopup(Clicked(true)));
        }
    }
}
