using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A station docked to and left again, used once more later, and a rewind to between the two (todo
    /// REWIND-BETWEEN-TWO-DOCKINGS-SHOWS-NO-STATION): it stands in the landed world until the second use, so the
    /// hold is dated by that one, not by the docking that is over.
    /// </summary>
    [Collection("Sequential")]
    public class RewindBetweenTwoUsesTests : IDisposable
    {
        private const uint Station = 42, Tug = 50, Freighter = 60;
        private const string StationLaunch = "11111111111111111111111111111111", TugLaunch = "22222222222222222222222222222222",
            FreighterLaunch = "33333333333333333333333333333333", OtherLaunch = "44444444444444444444444444444444";
        private const double FirstDock = 1500, FirstUndock = 1600, SecondDock = 3000;
        private readonly List<string> logLines = new List<string>();

        public RewindBetweenTwoUsesTests()
        {
            Reset();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RewindVesselHold.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            VesselGhoster.ResolveClaimedVesselForTesting = null;
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting = null;
            GhostPlaybackLogic.SetIsGhostedOverride(null);
        }

        private static Recording Rec(string id, string tree, uint pid, string launch, double start, double end,
            string parent = null, string child = null)
            => new Recording
            {
                RecordingId = id, TreeId = tree, VesselPersistentId = pid, RecordedVesselGuid = launch,
                ExplicitStartUT = start, ExplicitEndUT = end, TerminalStateValue = TerminalState.Orbiting,
                ParentBranchPointId = parent, ChildBranchPointId = child, Points = new List<TrajectoryPoint>(),
            };

        private static RecordingTree Visit(string id, uint pid, string launch, double dock, double undock)
        {
            var tree = new RecordingTree { Id = id, TreeName = id, RootRecordingId = id + "-up" };
            foreach (Recording r in new[]
            {
                Rec(id + "-up", id, pid, launch, dock - 100, dock, child: id + "-dock"),
                Rec(id + "-pair", id, pid, launch, dock, undock, id + "-dock", id + "-undock"),
                Rec(id + "-home", id, pid, launch, undock, undock + 50, id + "-undock"),
            })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = id + "-dock", Type = BranchPointType.Dock, UT = dock, TargetVesselPersistentId = Station, TargetVesselGuid = StationLaunch,
                ParentRecordingIds = new List<string> { id + "-up" }, ChildRecordingIds = new List<string> { id + "-pair" },
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = id + "-undock", Type = BranchPointType.Undock, UT = undock,
                ParentRecordingIds = new List<string> { id + "-pair" }, ChildRecordingIds = new List<string> { id + "-home" },
            });
            return tree;
        }

        private static ReFlyHoldEntry HoldAt(double landed, bool secondUse = true)
        {
            var trees = new List<RecordingTree> { Visit("first", Tug, TugLaunch, FirstDock, FirstUndock) };
            if (secondUse)
                trees.Add(Visit("second", Freighter, FreighterLaunch, SecondDock, SecondDock + 100));
            return HoldAt(landed, trees, Station, StationLaunch);
        }

        private static ReFlyHoldEntry HoldAt(double landed, List<RecordingTree> trees, uint pid, string launch, uint rootPart = 0)
        {
            List<Recording> ers = trees.SelectMany(t => t.Recordings.Values).ToList();
            var world = new List<(uint pid, string guid, IList<string> crew)> { (pid, launch, new List<string>()) };
            ParsekScenario.CommittedFutureUseScan scan = ParsekScenario.ScanCommittedFutureUses(
                world, null, new Dictionary<uint, ReFlyInvokeHold.RootPartWitness>
                    { [pid] = new ReFlyInvokeHold.RootPartWitness(launch, rootPart) }, trees, GhostChainWalker.ComputeAllGhostChains(trees, landed, supersedes: null),
                ers, new List<GameAction>(), null, landed, null, null, out _);
            return RewindVesselHold.Merge(scan.ChainEntries, scan.FutureEntries).SingleOrDefault(e => e.Pid == pid);
        }

        // catches: 1500 for 2000, a hold that reads as over, so nothing draws the station until 3000.
        [Theory]
        [InlineData(1000.0, FirstDock)]
        [InlineData(2000.0, SecondDock)]
        [InlineData(2999.0, SecondDock)]
        public void Hold_IsDatedByTheNextUseAfterTheLanding(double landed, double expected)
        {
            ReFlyHoldEntry hold = HoldAt(landed);
            Assert.NotNull(hold);
            Assert.Equal(expected, hold.FirstClaimUT);
            Assert.Equal(landed > FirstDock, logLines.Any(l => l.Contains("[RewindHold]")
                && l.Contains("the chain's first is over: pid=42")));
        }

        private static ConfigNode Ship(params uint[] partUids)
        {
            var ship = new ConfigNode("VESSEL");
            foreach (uint uid in partUids)
                ship.AddNode("PART").AddValue("uid", uid.ToString(System.Globalization.CultureInfo.InvariantCulture));
            return ship;
        }

        // catches: the joined flight goes by the tug's number, so the station, aboard it, was drawn a second time.
        [Theory]
        [InlineData(1550.0, true, FirstDock)]  // docked at the landing
        [InlineData(1550.0, false, FirstDock)] // the same, nothing tells what is aboard
        [InlineData(1620.0, true, SecondDock)] // the tug flies home alone
        public void Hold_NotMovedWhileTheShipIsAboardAnotherOne(double landed, bool partsKnown, double expected)
        {
            RecordingTree first = Visit("first", Tug, TugLaunch, FirstDock, FirstUndock);
            if (partsKnown)
            {
                first.Recordings["first-pair"].GhostVisualSnapshot = Ship(7, 9);
                first.Recordings["first-home"].GhostVisualSnapshot = Ship(9);
            }
            var trees = new List<RecordingTree> { first, Visit("second", Freighter, FreighterLaunch, SecondDock, SecondDock + 100) };
            Assert.Equal(expected, HoldAt(landed, trees, Station, StationLaunch, rootPart: 7).FirstClaimUT);
        }

        // catches: a third ship docked with the tug, whose docking names the tug, not the station aboard it.
        [Fact]
        public void Hold_NotMovedWhileAThirdShipCarriesIt()
        {
            RecordingTree first = Visit("first", Tug, TugLaunch, FirstDock, FirstUndock);
            RecordingTree third = Visit("third", 70, OtherLaunch, 1540, 1900);
            third.BranchPoints[0].TargetVesselPersistentId = Tug;
            third.BranchPoints[0].TargetVesselGuid = TugLaunch;
            third.Recordings["third-pair"].GhostVisualSnapshot = Ship(7, 9, 11);
            var trees = new List<RecordingTree>
                { first, third, Visit("second", Freighter, FreighterLaunch, SecondDock, SecondDock + 100) };
            Assert.Equal(FirstDock, HoldAt(1800, trees, Station, StationLaunch, rootPart: 7).FirstClaimUT);
        }

        // Lane WSH-15 before its flight: the injected visit, then the tug's docking at 401.4, and the rewind to 359.
        [Fact]
        public void Lane_TheInjectedVisitIsTheUseThatIsOver()
        {
            const uint pid = DriftStationVisitedFixture.StationPid;
            const string launch = DriftStationVisitedFixture.StationGuid;
            RecordingTree visit = ScenarioWriter.MaterializeTree(
                DriftStationVisitedFixture.Mission(), null, DriftStationVisitedFixture.Branches());
            RecordingTree tug = Visit("tug", 2710524000, TugLaunch, 401.4, 418);
            foreach (BranchPoint dock in tug.BranchPoints.Where(b => b.Type == BranchPointType.Dock))
            {
                dock.TargetVesselPersistentId = pid;
                dock.TargetVesselGuid = launch;
            }
            ReFlyHoldEntry hold = HoldAt(359, new List<RecordingTree> { visit, tug }, pid, launch);
            Assert.Equal(401.4, hold.FirstClaimUT);
            hold.LaunchGuid = launch;
            string log = "MISSIONMARK label=wsh15-docked \n" + string.Join("\n", logLines) + "\n"
                + RewindVesselHold.FormatHeldLine(new RewindVesselHold.Hold { Entry = hold, VesselName = "DKN Station" })
                + "\nMISSIONMARK label=wsh15-rewound \n"
                + ClaimedVesselHoldGhost.BuildShownMessage(pid, "DKN Station", pid, false, "Kerbin", 3, hold.FirstClaimUT, 359.2, true)
                + "\nMISSIONMARK label=wsh15-waits \nMISSIONMARK label=wsh15-still-waits \n"
                + ClaimedVesselHoldGhost.BuildReleasedMessage(pid, "DKN Station", "claimed", 359.2, 401.42)
                + "\nMISSIONMARK label=wsh15-after \n";
            string[] gates = DepartureTurnLaneSyncTests.Patterns(
                    DepartureTurnLaneSyncTests.ReadSpec("WSH-15-station-waits-between-two-dockings.toml"), "required")
                .Where(p => p.Contains("waits for its next use") || p.Contains("Rewind held vessel") || p.Contains("hold ghost")).ToArray();
            Assert.Equal(4, gates.Length);
            Assert.All(gates, p => Assert.Matches(new Regex(p), log));
        }

        [Fact]
        public void Hold_WithNoLaterUse_IsNotGivenOne()
        {
            ReFlyHoldEntry hold = HoldAt(2000, secondUse: false);
            Assert.True(hold == null || hold.FirstClaimUT <= FirstDock);
        }

        private static ReFlyHoldEntry Entry(double ut, string launch = StationLaunch, bool damage = false)
            => new ReFlyHoldEntry { Pid = Station, LaunchGuid = launch, FirstClaimUT = ut, LaterDamage = damage };

        [Theory]
        [InlineData(StationLaunch, false, 0.0, 1)]
        [InlineData(OtherLaunch, false, 0.0, 0)]
        [InlineData(StationLaunch, true, 0.0, 0)]
        [InlineData(StationLaunch, false, 2500.0, 0)] // the station itself flies at the landing: the copy goes out of date
        public void MovePassedChainClaims_OnlyForAShipThatWaits(string nextLaunch, bool damage, double ownFlightEnd, int moved)
        {
            var chain = new List<ReFlyHoldEntry> { Entry(FirstDock) };
            var flights = new List<Recording>();
            if (ownFlightEnd > 0)
                flights.Add(Rec("own", "own", Station, StationLaunch, 1900, ownFlightEnd));
            Assert.Equal(moved, RewindVesselHold.MovePassedChainClaims(
                chain, new List<ReFlyHoldEntry> { Entry(SecondDock, nextLaunch, damage) }, flights, 2000));
            Assert.Equal(moved == 1 ? SecondDock : FirstDock, chain[0].FirstClaimUT);
        }

        private static ParsekFlight Flight()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            typeof(ParsekFlight).GetField("reFlyInvokeHolds",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .SetValue(host, new Dictionary<uint, ChainClaimedVessel>());
            return host;
        }

        private sealed class ShipInScene : IClaimedVesselRemovalTarget
        {
            internal bool Gone;
            public uint PersistentId => Station;
            public string VesselName => "Station";
            public List<string> DetachCrew() => new List<string>();
            public void Destroy() => Gone = true;
            public bool ReleaseCrew(string name) => false;
            public int ReattachCrew() => 0;
        }

        // catches: a stock revert to between the two dockings. No rewind made a hold, so the flight's chain feed
        // takes the real station away, and dated by the docking that is over it kept no hold: nothing was drawn
        // there, in this flight and in every scene after it, until 3000.
        [Theory]
        [InlineData(1000.0, FirstDock)]
        [InlineData(2000.0, SecondDock)]
        public void AStationTheChainFeedTakes_IsHeldForTheUseStillAhead(double now, double expected)
        {
            ParsekFlight flight = ChainFeedTakesTheShip(now, "Station", Station, StationLaunch, Ship(7),
                Visit("first", Tug, TugLaunch, FirstDock, FirstUndock),
                Visit("second", Freighter, FreighterLaunch, SecondDock, SecondDock + 100));

            RewindVesselHold.Hold held = Assert.Single(RewindVesselHold.Holds);
            Assert.Equal(expected, held.Entry.FirstClaimUT);
            var claim = new ChainClaimedVessel { Pid = Station, LaunchGuid = StationLaunch, FirstClaimUT = FirstDock };
            Assert.Equal(expected, flight.PlaybackHost.WithFirstUseOfTheHold(claim).FirstClaimUT);
        }

        private static ParsekFlight ChainFeedTakesTheShip(
            double now, string name, uint pid, string launch, ConfigNode snapshot, params RecordingTree[] trees)
        {
            foreach (RecordingTree tree in trees)
            {
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddCommittedInternal(rec);
                RecordingStore.AddCommittedTreeForTesting(tree);
            }
            var ship = new ShipInScene();
            ParsekFlightSpawnHost.CreateChainMapStandInForTesting = (chain, tip) => { };
            VesselGhoster.ResolveClaimedVesselForTesting = p => p == pid && !ship.Gone
                ? new VesselGhoster.ClaimedVesselForGhosting
                    { Name = name, Snapshot = snapshot, Target = ship, LaunchGuid = launch }
                : null;
            ParsekFlight flight = Flight();
            flight.vesselGhoster = new VesselGhoster();

            flight.SpawnHost.FilterAndGhostChains(
                GhostChainWalker.ComputeAllGhostChains(RecordingStore.CommittedTrees, now), now, out _, out _);

            Assert.True(ship.Gone);
            return flight;
        }

        // Lane SR-3 before its flight: the injected visit, then the rover's docking at 64, and the revert to 30.
        [Fact]
        public void Lane_TheRevertLandsBetweenTheInjectedVisitAndTheDocking()
        {
            const uint pid = DepotVisitedFixture.DepotPid;
            const string launch = DepotVisitedFixture.DepotGuid;
            RecordingTree visit = ScenarioWriter.MaterializeTree(
                DepotVisitedFixture.Mission(), null, DepotVisitedFixture.Branches());
            RecordingTree rover = Visit("rover", 110406740, TugLaunch, 64, 82);
            foreach (BranchPoint dock in rover.BranchPoints.Where(b => b.Type == BranchPointType.Dock))
            {
                dock.TargetVesselPersistentId = pid;
                dock.TargetVesselGuid = launch;
            }
            ChainFeedTakesTheShip(30.1, "Ore Depot", pid, launch,
                DriftStationVisitedFixture.HostVessel(pid, DepotVisitedFixture.Host), visit, rover);

            string log = "MISSIONMARK label=sr3-docked \n" + string.Join("\n", logLines) + "\n"
                + ClaimedVesselHoldGhost.BuildShownMessage(pid, "Ore Depot", pid, true, "Kerbin", 24, 64, 30.2)
                + "\nMISSIONMARK label=sr3-waits \n";
            string[] gates = DepartureTurnLaneSyncTests.Patterns(
                    DepartureTurnLaneSyncTests.ReadSpec("SR-3-revert-between-two-dockings.toml"), "required")
                .Where(p => p.Contains("Hold kept") || p.Contains("hold ghost shown")).ToArray();
            Assert.Equal(2, gates.Length);
            Assert.All(gates, p => Assert.Matches(new Regex(p), log));
        }

        // catches: the flight scene reads the chain's own date again, so the held station is taken as released.
        [Theory]
        [InlineData(2000.0, SecondDock, StationLaunch, SecondDock)]
        [InlineData(1000.0, SecondDock, StationLaunch, FirstDock)]
        [InlineData(2000.0, SecondDock, OtherLaunch, FirstDock)]
        [InlineData(2000.0, FirstDock, StationLaunch, FirstDock)]
        [InlineData(5000.0, SecondDock, StationLaunch, SecondDock)] // carried over from a later landing
        public void FlightStandIn_WaitsForTheUseTheHoldNames(double heldAt, double holdUse, string holdLaunch, double expected)
        {
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold
                {
                    Entry = Entry(holdUse, holdLaunch), HeldAtUT = heldAt, VesselName = "Station", Snapshot = new ConfigNode("VESSEL"),
                },
            }, "test");
            ParsekFlight host = Flight();
            var claim = new ChainClaimedVessel { Pid = Station, LaunchGuid = StationLaunch, FirstClaimUT = FirstDock };
            Assert.Equal(expected, host.PlaybackHost.WithFirstUseOfTheHold(claim).FirstClaimUT);
        }
    }
}
