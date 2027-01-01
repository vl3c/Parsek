using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using Half = Parsek.UndockStationHalf.Half;

namespace Parsek.Tests
{
    /// <summary>
    /// The station half of an undock joins the tree first, so the ship that leaves is recorded
    /// against its station whichever half the player keeps (owner, 2026-12-24: near a station the
    /// ghost is shown relative to the real one when it comes and when it goes).
    /// </summary>
    [Collection("Sequential")]
    public class UndockStationHalfTests : IDisposable
    {
        private const uint FlightIdOffset = 50000u;

        public UndockStationHalfTests()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode Snapshot(string type, params uint[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("type", type);
            foreach (uint pid in parts)
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
                part.AddValue("uid", (pid + FlightIdOffset).ToString(CultureInfo.InvariantCulture));
            }
            return vessel;
        }

        private static Recording Add(RecordingTree tree, string id, string bpId, ConfigNode snapshot)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = tree.Id, ParentBranchPointId = bpId, GhostVisualSnapshot = snapshot
            };
            tree.AddOrReplaceRecording(rec);
            return rec;
        }

        private static void AddDock(RecordingTree tree, string id, double ut, params string[] parents)
        {
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = id, UT = ut, Type = BranchPointType.Dock,
                ParentRecordingIds = parents.ToList(), ChildRecordingIds = new List<string>()
            });
        }

        private static Half H(ConfigNode snapshot, double mass = 0.0)
            => new Half { Snapshot = snapshot, MassTonnes = mass };

        // Ship parts 1, 2; station parts 11, 12, no vessel of the tree.
        private static RecordingTree DockedWithOutsideStation(out Recording docked)
        {
            var tree = new RecordingTree { Id = "t" };
            Add(tree, "ship", null, Snapshot("Ship", 1, 2, 3));
            AddDock(tree, "dock", 100, "ship");
            docked = Add(tree, "docked", "dock", Snapshot("Ship", 1, 2, 11, 12));
            return tree;
        }

        [Fact]
        public void PartnerOutsideTheFlight_IsTheStation_WhicheverHalfIsFlown()
        {
            RecordingTree tree = DockedWithOutsideStation(out Recording docked);
            ConfigNode ship = Snapshot("Ship", 1, 2), station = Snapshot("Ship", 11, 12);

            UndockStationHalf.Decision keptShip = UndockStationHalf.Decide(tree, docked, H(ship, 90), H(station, 5));
            UndockStationHalf.Decision keptStation = UndockStationHalf.Decide(tree, docked, H(station, 5), H(ship, 90));

            Assert.True(keptShip.SecondIsStation);
            Assert.False(keptStation.SecondIsStation);
            Assert.Equal(UndockStationHalf.RuleOutsidePartner, keptShip.Rule);
            Assert.Equal("dock", keptShip.DockBranchPointId);
            Assert.Equal("stationPid=8 shipPid=7 rule=dock-partner-outside-the-flight dockBp=dock",
                UndockStationHalf.FormatDecision(keptShip, 7u, 8u));
        }

        [Fact]
        public void ALaterPieceOfTheDockedStay_StillFindsTheDock()
        {
            RecordingTree tree = DockedWithOutsideStation(out Recording docked);
            docked.ChainId = "c";
            docked.ChainIndex = 0;
            Recording later = Add(tree, "later", null, Snapshot("Ship", 1, 2, 11, 12));
            later.ChainId = "c";
            later.ChainIndex = 1;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "eva", UT = 150, Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { "later" }, ChildRecordingIds = new List<string>()
            });
            Recording afterEva = Add(tree, "afterEva", "eva", Snapshot("Ship", 1, 2, 11, 12));

            Assert.True(UndockStationHalf.Decide(
                tree, afterEva, H(Snapshot("Ship", 1, 2)), H(Snapshot("Ship", 11, 12))).SecondIsStation);
        }

        [Fact]
        public void AVisitorLeavesTheStack_TheStackIsTheStation_NotTheVisitor()
        {
            // The visitor (part 20) was at the station before the ship came, so the ship's own dock
            // is not the one that parts here.
            var tree = new RecordingTree { Id = "t" };
            Add(tree, "ship", null, Snapshot("Ship", 1, 2));
            AddDock(tree, "dock", 100, "ship");
            Recording docked = Add(tree, "docked", "dock", Snapshot("Station", 1, 2, 11, 12, 20));
            ConfigNode visitor = Snapshot("Ship", 20);

            UndockStationHalf.Decision byType = UndockStationHalf.Decide(
                tree, docked, H(visitor), H(Snapshot("Station", 1, 2, 11, 12)));
            UndockStationHalf.Decision byMass = UndockStationHalf.Decide(
                tree, docked, H(visitor, 3), H(Snapshot("Ship", 1, 2, 11, 12), 40));

            Assert.True(byType.SecondIsStation);
            Assert.Equal(UndockStationHalf.RuleVesselType, byType.Rule);
            Assert.True(byMass.SecondIsStation);
            Assert.Equal(UndockStationHalf.RuleMass, byMass.Rule);
        }

        [Theory]
        [InlineData("Ship", "Ship", false, UndockStationHalf.RuleDockOrder)]
        [InlineData("Station", "Ship", false, UndockStationHalf.RuleVesselType)]
        [InlineData("Ship", "Base", true, UndockStationHalf.RuleVesselType)]
        [InlineData("Station", "Station", false, UndockStationHalf.RuleDockOrder)]
        public void BothSidesRecorded_TypeThenTheDocksOwnOrder(
            string olderType, string youngerType, bool youngerIsStation, string rule)
        {
            var tree = new RecordingTree { Id = "t" };
            Add(tree, "older", null, Snapshot(olderType, 11));
            Add(tree, "younger", null, Snapshot(youngerType, 1));
            AddDock(tree, "dock", 100, "younger", "older");
            Recording docked = Add(tree, "docked", "dock", Snapshot("Ship", 1, 11));

            UndockStationHalf.Decision decision = UndockStationHalf.Decide(
                tree, docked, H(Snapshot(olderType, 11)), H(Snapshot(youngerType, 1)));
            UndockStationHalf.Decision mirrored = UndockStationHalf.Decide(
                tree, docked, H(Snapshot(youngerType, 1)), H(Snapshot(olderType, 11)));

            Assert.Equal(youngerIsStation, decision.SecondIsStation);
            Assert.Equal(!youngerIsStation, mirrored.SecondIsStation);
            Assert.Equal(rule, decision.Rule);
        }

        [Fact]
        public void BeganDocked_RouteOriginThenMassThenTheFocusedHalf()
        {
            var tree = new RecordingTree { Id = "t" };
            Recording docked = Add(tree, "docked", null, Snapshot("Ship", 1, 11));
            ConfigNode ship = Snapshot("Ship", 1), depot = Snapshot("Ship", 11);

            UndockStationHalf.Decision origin = UndockStationHalf.Decide(
                tree, docked, H(ship, 90), H(depot, 5), 11u + FlightIdOffset);
            UndockStationHalf.Decision mass = UndockStationHalf.Decide(tree, docked, H(ship, 5), H(depot, 90));
            UndockStationHalf.Decision none = UndockStationHalf.Decide(tree, docked, H(ship), H(depot));

            Assert.True(origin.SecondIsStation);
            Assert.Equal(UndockStationHalf.RuleRouteOrigin, origin.Rule);
            Assert.True(mass.SecondIsStation);
            Assert.Equal(UndockStationHalf.RuleMass, mass.Rule);
            Assert.False(none.SecondIsStation);
            Assert.Equal(UndockStationHalf.RuleNone, none.Rule);
            Assert.False(UndockStationHalf.Decide(null, null, default(Half), default(Half)).SecondIsStation);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FocusedSplit_OnlyTheShipMayBeRecordedAgainstTheOther(bool stationIsBackground)
        {
            var tree = new RecordingTree { Id = "t" };
            Add(tree, "parent", null, null);
            var active = new Recording { RecordingId = "active", TreeId = "t" };
            var background = new Recording { RecordingId = "background", TreeId = "t" };

            ParsekFlightSplitBrancher.AddSplitChildren(tree, active, background, stationIsBackground);

            Assert.Equal(stationIsBackground, AnchorDetector.IsRecordingAnchorDAGOrderEligible(active, background));
            Assert.Equal(!stationIsBackground, AnchorDetector.IsRecordingAnchorDAGOrderEligible(background, active));
        }

        [Fact]
        public void BackgroundUndock_NewVesselIsTheStation_TheContinuationIsRecordedAgainstIt()
        {
            var tree = new RecordingTree { Id = "t" };
            Recording parent = Add(tree, "parent", null, null);
            var split = BackgroundRecorder.BuildBackgroundSplitBranchData(
                "parent", "t", 10.0, BranchPointType.JointBreak, 5u,
                new List<(uint pid, string name, bool hasController)> { (6u, "Station", true) }, 0, "UNDOCK");
            Recording station = split.childRecordings[0];

            string id = BackgroundRecorder.AddStationChildFirst(tree, station);
            Recording ship = BackgroundRecorder.TryBuildAndAttachParentContinuation(
                tree, split.bp, parent, 5u, 10.0, true, "ship", null, null);

            Assert.Equal(station.RecordingId, id);
            Assert.Null(station.ParentAnchorRecordingId);
            Assert.True(AnchorDetector.IsRecordingAnchorDAGOrderEligible(ship, station));
            Assert.False(AnchorDetector.IsRecordingAnchorDAGOrderEligible(station, ship));
        }

        /// <summary>
        /// Every undock in the recorded flights: the focused half is the station everywhere but at
        /// the ones listed, where the player kept the ship. The listed station is the vessel that
        /// stood there before the flight, told by the dock, but for the flight cut in two.
        /// </summary>
        [Fact]
        public void RecordedFlights_TheStationIsFoundAtEveryUndock()
        {
            var shipFlown = new SortedSet<string>(StringComparer.Ordinal);
            int decided = 0;
            foreach (string fixture in FixtureCorpus.FixturesWithTrees())
            {
                OptimizerRepeatPassSweepTests.Reset();
                string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture);
                OptimizerRepeatPassSweepTests.LoadFixture(dir);
                foreach (RecordingTree tree in RecordingStore.CommittedTrees)
                {
                    List<BranchPoint> undocks = tree.BranchPoints.FindAll(b => b.Type == BranchPointType.Undock);
                    if (undocks.Count == 0)
                        continue;
                    LoadSnapshots(dir, tree);
                    foreach (BranchPoint bp in undocks)
                    {
                        if (!tree.Recordings.TryGetValue(bp.ParentRecordingIds[0], out Recording parent)
                            || !tree.Recordings.TryGetValue(bp.ChildRecordingIds[0], out Recording focused)
                            || !tree.Recordings.TryGetValue(bp.ChildRecordingIds[1], out Recording other)
                            || focused.GhostVisualSnapshot == null || other.GhostVisualSnapshot == null)
                            continue;
                        UndockStationHalf.Decision d = UndockStationHalf.Decide(
                            tree, parent, H(focused.GhostVisualSnapshot), H(other.GhostVisualSnapshot),
                            parent.RouteOriginProof?.StartDockedOriginRootPartUId ?? 0u);
                        Assert.NotEqual(UndockStationHalf.RuleNone, d.Rule);
                        decided++;
                        if (d.SecondIsStation)
                            shipFlown.Add($"{Path.GetFileName(dir)}: {other.VesselName} <- {focused.VesselName} ({d.Rule})");
                    }
                }
            }

            Assert.True(decided >= 30, "decided=" + decided);
            string dock = " (" + UndockStationHalf.RuleOutsidePartner + ")";
            Assert.Equal(new[]
            {
                "bdock-relative-recorded: Kerbal X <- Kerbal X" + dock,
                // depot-route-recorded cut in two missions: there the ship is the root of its
                // mission, so it is the half that joined the tree first. Uncut, the depot is.
                "depot-route-two-missions: Transporter <- Depot (" + UndockStationHalf.RuleDockOrder + ")",
                "duna-two-stations-recorded: Duna Station II <- Duna Supply 1" + dock,
                "ike-station-recorded: Ike Station <- Duna Supply 1" + dock,
                "miner-launch-lost-record: Ore Depot <- Mining Rover RC" + dock,
                "miner-launch-recorded: Ore Depot <- Mining Rover RC" + dock,
                "minmus-station-recorded: Minmus Station <- Kerbal X" + dock,
                "rover-relay-c-parts-only: A <- C" + dock,
                "rover-relay-c-recorded-career: A <- C" + dock,
                "rover-relay-c-recorded: A <- C" + dock,
                "rover-relay-c-trimmed-only: A <- C" + dock,
                "rover-relay-recorded: rover A <- rover C" + dock,
                "rover-relay-recorded: rover B <- rover C" + dock,
                "rover-route-recorded-career: A <- B" + dock,
                "rover-route-recorded: A <- B" + dock
            }, shipFlown);
        }

        /// <summary>The craft files the fixture loader leaves out, on every recording of a loaded tree.</summary>
        internal static void LoadSnapshots(string saveDir, RecordingTree tree)
        {
            foreach (Recording rec in tree.Recordings.Values)
            {
                rec.GhostVisualSnapshot = LoadSnapshot(saveDir, rec, "_ghost.craft");
                rec.VesselSnapshot = LoadSnapshot(saveDir, rec, "_vessel.craft");
            }
        }

        private static ConfigNode LoadSnapshot(string saveDir, Recording rec, string suffix)
            => FixtureCorpus.LoadSnapshotNode(Path.Combine(saveDir, "Parsek", "Recordings", rec.RecordingId + suffix));
    }
}
