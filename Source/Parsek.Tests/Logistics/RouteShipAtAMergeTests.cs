using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;
using static Parsek.Tests.Logistics.RouteTrimTests;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Which of the two vessels of a dock or a boarding inside one flight is the ship that flew
    /// the run (<see cref="RouteHarvestAnalysis.ResolveTransportParent"/>), on trees as the recorder
    /// and the optimizer leave them: branches from <see cref="ParsekFlight.BuildSplitBranchData"/>
    /// and <see cref="ParsekFlight.BuildMergeBranchData"/> with the split-moment snapshots, then the
    /// committed-list pass, which cuts a landing leg and voids its run manifest.
    /// </summary>
    [Collection("Sequential")]
    public class RouteShipAtAMergeTests : IDisposable
    {
        private const uint MinerPid = 4242, StationPid = 777, KerbalPid = 31;
        private const uint StationRoot = 7000, MinerRoot = 4000;
        private static readonly uint[] Miner = { 11, 12 };
        private static readonly uint[] Station = { 21, 22, 23 };

        private readonly List<string> logLines = new List<string>();

        public RouteShipAtAMergeTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            MissionStore.ResetForTesting();
        }

        // ----------------------------------------------------------------- a flight

        /// <summary>One flight, recorded leg by leg.</summary>
        private sealed class Flight
        {
            internal readonly RecordingTree Tree = new RecordingTree { Id = "tree-merge" };

            internal Recording Start(double ut, uint pid, string name, uint[] parts)
            {
                var root = new Recording
                {
                    RecordingId = "root", TreeId = Tree.Id, VesselPersistentId = pid, VesselName = name,
                    ExplicitStartUT = ut, StartBodyName = "Mun",
                };
                Add(root, parts);
                Tree.RootRecordingId = root.RecordingId;
                return root;
            }

            private void Add(Recording rec, uint[] parts)
            {
                rec.GhostVisualSnapshot = Snapshot(parts);
                rec.VesselSnapshot = Snapshot(parts);
                rec.TreeOrder = Tree.Recordings.Count;
                Tree.AddOrReplaceRecording(rec);
                Tree.ActiveRecordingId = rec.RecordingId;
            }

            internal (Recording flown, Recording other) Split(BranchPointType type, Recording parent, double ut,
                (uint pid, string name, uint[] parts) flown, (uint pid, string name, uint[] parts) other, string kerbal = null)
            {
                Fly(parent, ut);
                var (bp, active, background) = ParsekFlight.BuildSplitBranchData(parent.RecordingId, Tree.Id, ut, type,
                    flown.pid, flown.name, other.pid, other.name, kerbal, kerbal != null ? flown.pid : 0u);
                parent.ChildBranchPointId = bp.Id;
                Add(background, other.parts);
                Add(active, flown.parts);
                Tree.BranchPoints.Add(bp);
                return (active, background);
            }

            /// <summary>A null <paramref name="other"/> is a vessel of no recording in this tree.</summary>
            internal Recording Merge(BranchPointType type, Recording flown, Recording other, double ut,
                uint mergedPid, uint[] parts, uint targetPid = 0u, RouteConnectionWindow window = null)
            {
                Fly(flown, ut);
                var ids = new List<string> { flown.RecordingId };
                if (other != null)
                {
                    Fly(other, ut);
                    ids.Add(other.RecordingId);
                }
                var (bp, child) = ParsekFlight.BuildMergeBranchData(ids, Tree.Id, ut, type, mergedPid, "Merged", targetPid);
                flown.ChildBranchPointId = bp.Id;
                if (other != null)
                    other.ChildBranchPointId = bp.Id;
                Add(child, parts);
                if (window != null)
                    child.RouteConnectionWindows = new List<RouteConnectionWindow> { window };
                Tree.BranchPoints.Add(bp);
                return child;
            }

            /// <summary>Ends a leg: coast, or coast, ground and coast again between the two times.</summary>
            internal static void Fly(Recording rec, double endUT, double landUT = double.NaN, double liftUT = double.NaN)
            {
                if (rec.Points.Count > 0)
                    return;
                double start = rec.ExplicitStartUT;
                rec.ExplicitEndUT = endUT;
                rec.MergeState = MergeState.Immutable;
                var edges = new List<double> { start };
                if (!double.IsNaN(landUT))
                    edges.AddRange(new[] { landUT, liftUT });
                edges.Add(endUT);
                for (int i = 0; i + 1 < edges.Count; i++)
                {
                    bool ground = i == 1;
                    for (int k = 0; k < 4; k++)
                        rec.Points.Add(new TrajectoryPoint
                        {
                            ut = edges[i] + (edges[i + 1] - edges[i]) * k / 4.0,
                            altitude = ground ? 600 : 50000 - 1000 * k, latitude = k * 0.01, bodyName = "Mun",
                        });
                    rec.TrackSections.Add(new TrackSection
                    {
                        environment = ground ? SegmentEnvironment.SurfaceStationary : SegmentEnvironment.ExoBallistic,
                        startUT = edges[i], endUT = edges[i + 1], frames = new List<TrajectoryPoint>(),
                    });
                }
                rec.Points.Add(new TrajectoryPoint { ut = endUT, altitude = 50000, bodyName = "Mun" });
            }

            /// <summary>The commit: the flight goes to the store and the optimizer runs over it.</summary>
            internal RecordingTree Commit()
            {
                RecordingStore.AddCommittedTreeForTesting(Tree);
                foreach (Recording rec in Tree.Recordings.Values.OrderBy(r => r.TreeOrder).ToList())
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
                CommittedListOptimizer.RunOptimizationPass();
                return Tree;
            }
        }

        private static ConfigNode Snapshot(params uint[] parts)
        {
            var node = new ConfigNode("VESSEL");
            foreach (uint pid in parts)
                node.AddNode("PART").AddValue("persistentId", pid);
            return node;
        }

        private static uint[] Both => Miner.Concat(Station).ToArray();

        private static (uint, string, uint[]) MinerShip => (MinerPid, "Miner", Miner);
        private static (uint, string, uint[]) StationShip => (StationPid, "Station", Station);

        private static RouteRunCargoManifest Manifest(uint[] parts, double oreStart, double oreEnd)
            => new RouteRunCargoManifest
            {
                TransportPartPersistentIds = parts.ToList(), EndCaptured = true,
                StartTransportResources = R(("Ore", oreStart)), EndTransportResources = R(("Ore", oreEnd)),
            };

        private static RouteHarvestWindow Drill(string id, double start, double end, double from, double to)
            => new RouteHarvestWindow
            {
                WindowId = id, StartUT = start, EndUT = end, BodyName = "Mun",
                Latitude = 4.0, Longitude = 5.0, Altitude = 6.0, SituationAtOpen = 1,
                StartTransportResources = R(("Ore", from), ("ElectricCharge", 50.0)),
                EndTransportResources = R(("Ore", to), ("ElectricCharge", 20.0)),
            };

        // A dock at the station that moves `ore` of what the miner has aboard.
        private static RouteConnectionWindow AtStation(string id, double dock, double undock, double aboard, double ore,
            uint pid = StationPid)
            => new RouteConnectionWindow
            {
                WindowId = id, DockUT = dock, UndockUT = undock,
                TransferTargetVesselPid = pid, TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = Miner.ToList(), EndpointPartPersistentIds = Station.ToList(),
                EndpointRootPartUId = StationRoot,
                DockTransportResources = R(("Ore", aboard)), UndockTransportResources = R(("Ore", aboard - ore)),
                DockEndpointResources = R(("Ore", 0.0)), UndockEndpointResources = R(("Ore", ore)),
                EndpointAtDock = Depot(pid), TransferEndpointSituation = 4,
            };

        // The miner's trip from the station at 1000 to the mining site and back at 3000.
        private static Recording MineAndReturn(Flight f, Recording docked, bool flownFromTheStation = false)
        {
            var (miner, station) = f.Split(BranchPointType.Undock, docked, 1000.0, MinerShip, StationShip);
            miner.RouteRunManifest = Manifest(Miner, 0.0, 60.0);
            miner.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-drill", 1500.0, 2200.0, 0.0, 60.0) };
            Flight.Fly(miner, 3000.0, landUT: 1400.0, liftUT: 2400.0);
            RouteConnectionWindow window = AtStation("w-back", 3000.0, 3500.0, 60.0, 60.0);
            return flownFromTheStation
                ? f.Merge(BranchPointType.Dock, station, miner, 3000.0, StationPid, Both, MinerPid,
                    FlownFromTheStation(window, MinerPid, MinerRoot))
                : f.Merge(BranchPointType.Dock, miner, station, 3000.0, MinerPid, Both, StationPid, window);
        }

        private static void LeaveAgain(Flight f, Recording docked)
        {
            var (miner, station) = f.Split(BranchPointType.Undock, docked, 3500.0, MinerShip, StationShip);
            Flight.Fly(miner, 3800.0);
            Flight.Fly(station, 3800.0);
        }

        // D1: flown from the station the miner is docked to, back to the same one.
        private static RecordingTree FlyFromItsOwnStation(bool loadedAtTheStation = false,
            RouteHarvestWindow whileDocked = null)
        {
            var f = new Flight();
            Recording root = f.Start(0.0, StationPid, "Station", Both);
            if (whileDocked != null)
                root.RouteHarvestWindows = new List<RouteHarvestWindow> { whileDocked };
            root.RouteOriginProof = new RouteOriginProof
            {
                StartDockedOriginBindState = StartDockedOriginBindState.BoundAtUndock,
                StartDockedOriginPickupValidated = loadedAtTheStation,
                StartDockedOriginRootPartUId = StationRoot, StartDockedTransportRootPartUId = MinerRoot,
                StartDockedOriginVesselPid = StationPid, StartDockedOriginBodyName = "Mun",
            };
            Recording docked = MineAndReturn(f, root);
            LeaveAgain(f, docked);
            return f.Commit();
        }

        // D2: launched, docked at another mission's station, then as D1.
        private static RecordingTree FlyFromTheLaunchPad(double firstOre = 0.0, bool flownFromTheStation = false)
        {
            var f = new Flight();
            Recording root = f.Start(0.0, MinerPid, "Miner", Miner);
            root.StartBodyName = "Kerbin";
            root.LaunchSiteName = "LaunchPad";
            root.RouteRunManifest = Manifest(Miner, firstOre, firstOre);
            Recording docked = f.Merge(BranchPointType.Dock, root, null, 600.0, MinerPid, Both, StationPid,
                AtStation("w-first", 600.0, 1000.0, firstOre, firstOre));
            LeaveAgain(f, MineAndReturn(f, docked, flownFromTheStation));
            return f.Commit();
        }

        private static RouteAnalysisResult Whole(RecordingTree tree)
            => RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic);

        private static RouteCandidate OfferOf(RecordingTree tree)
        {
            var search = RouteTrimService.SearchOffer(tree, Whole(tree));
            int choices = 1000, builds = 1000;
            search.Step(ref choices, ref builds);
            Assert.True(search.Done);
            return search.Offer;
        }

        // ----------------------------------------------------------------- the player stories

        // catches: a miner that comes back to the station of its own flight getting no route.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MinerBackAtItsOwnStation_IsOfferedFromTheMiningSite(bool loadedAtTheStation)
        {
            RecordingTree tree = FlyFromItsOwnStation(loadedAtTheStation);
            BranchPoint redock = tree.BranchPoints.Single(b => b.Type == BranchPointType.Dock);
            Assert.All(redock.ParentRecordingIds, id => Assert.Null(tree.Recordings[id].RouteRunManifest));
            Assert.Equal(3, tree.Recordings.Values.Count(r => r.VesselName == "Miner" && r.StartUT < 3000.0));
            Assert.False(Whole(tree).IsEligible);

            RouteCandidate offer = OfferOf(tree);

            Assert.True(offer != null, string.Join("\n", logLines.Where(l => l.Contains("[Route]"))));
            Assert.Equal("start=Harvest", RouteTrimChoice.Describe(offer.OfferedTrim));
            RouteAnalysisStop stop = Assert.Single(offer.Analysis.Stops);
            Assert.Equal(60.0, stop.ResourceDeliveryManifest["Ore"], 6);
            Assert.Equal(1500.0, offer.Analysis.HarvestStartUT, 6);
        }

        // catches: the ore handed over at the first dock, before it was mined.
        [Fact]
        public void MiningBetweenTwoDocksAtOneStation_TheRouteDeliversAfterTheMining()
        {
            RouteAnalysisResult run = Whole(FlyFromTheLaunchPad());

            Assert.True(run.IsEligible, run.Status.ToString());
            RouteAnalysisStop stop = Assert.Single(run.Stops);
            Assert.Equal(3000.0, stop.DockUT, 6);
            Assert.Equal(60.0, stop.ResourceDeliveryManifest["Ore"], 6);
            Assert.Contains(logLines, l => l.Contains("Route visits: not folded window=w-back after=w-first reason=mining"));
        }

        // catches: the two docks folded into one stop when the first one delivered too.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MiningBetweenTwoDeliveriesAtOneStation_MakesTwoStops(bool flownFromTheStation)
        {
            RouteAnalysisResult run = Whole(FlyFromTheLaunchPad(25.0, flownFromTheStation));

            Assert.True(run.IsEligible, run.Status.ToString());
            Assert.Equal(new[] { 600.0, 3000.0 }, run.Stops.Select(s => s.DockUT));
            Assert.Equal(new[] { 25.0, 60.0 }, run.Stops.Select(s => s.ResourceDeliveryManifest["Ore"]));
        }

        // D3: lands, mines, sends a kerbal out who plants a flag and boards, mines on, delivers.
        private static RecordingTree FlyWithAKerbalOutAtTheMine(bool drillsAgain)
        {
            var f = new Flight();
            Recording root = f.Start(0.0, MinerPid, "Miner", Miner);
            root.RouteRunManifest = Manifest(Miner, 0.0, 30.0);
            root.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-before", 500.0, 900.0, 0.0, 30.0) };
            var (kerbal, ship) = f.Split(BranchPointType.EVA, root, 1000.0,
                (KerbalPid, "Jebediah Kerman", new[] { 99u }), MinerShip, "Jebediah Kerman");
            kerbal.RouteRunManifest = Manifest(new[] { 99u }, 0.0, 0.0);
            Recording aboard = f.Merge(BranchPointType.Board, kerbal, ship, 1200.0, MinerPid, Miner);
            aboard.RouteRunManifest = Manifest(Miner, 30.0, drillsAgain ? 60.0 : 30.0);
            if (drillsAgain)
                aboard.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-after", 1300.0, 1700.0, 30.0, 60.0) };
            double ore = drillsAgain ? 60.0 : 30.0;
            LeaveAgain(f, f.Merge(BranchPointType.Dock, aboard, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, ore, ore)));
            return f.Commit();
        }

        // catches: the ore mined before the kerbal went out not counted, or the flight refused for it.
        [Theory]
        [InlineData(false, 30.0)]
        [InlineData(true, 60.0)]
        public void KerbalOutAtTheMiningSite_KeepsTheMiningBeforeIt(bool drillsAgain, double delivered)
        {
            RouteCandidate offer = OfferOf(FlyWithAKerbalOutAtTheMine(drillsAgain));

            Assert.True(offer != null, string.Join("\n", logLines.Where(l => l.Contains("[Route]"))));
            Assert.Equal(500.0, offer.Analysis.HarvestStartUT, 6);
            Assert.Equal(delivered, Assert.Single(offer.Analysis.Stops).ResourceDeliveryManifest["Ore"], 6);
        }

        // catches: ore the station's own drills made while the ship was docked there at the start
        // counted as the ship's, so the run started docked with cargo it never mined.
        [Fact]
        public void StationMinedWhileTheShipWasDockedAtTheStart_IsNotTheShipsMining()
        {
            RecordingTree tree = FlyFromItsOwnStation(false,
                Drill("h-station", 200.0, 800.0, 0.0, 500.0));

            RouteCandidate offer = OfferOf(tree);

            Assert.Equal(1500.0, offer.Analysis.HarvestStartUT, 6);
            Assert.Equal(60.0, offer.Analysis.HarvestedManifest["Ore"], 6);
        }

        // ----------------------------------------------------------------- docked at the start

        private static RouteOriginProof StartDocked(StartDockedOriginBindState state, uint[] half = null, uint[] otherHalf = null)
        {
            bool bound = state == StartDockedOriginBindState.BoundAtUndock;
            return new RouteOriginProof
            {
                StartDockedOriginBindState = state, StartDockedOriginBodyName = "Mun",
                StartDockedOriginRootPartUId = bound ? StationRoot : 0u,
                StartDockedTransportRootPartUId = bound ? MinerRoot : 0u,
                StartDockedOriginVesselPid = bound ? StationPid : 0u,
                StartDockedPair = half == null ? null : new StartDockedSeamPair
                {
                    HalfA = new StartDockedSeamHalf { PartPersistentIds = half.ToList() },
                    HalfB = new StartDockedSeamHalf { PartPersistentIds = otherHalf.ToList() },
                },
            };
        }

        // The stack a flight starts as, with ore made in it from 200 to 800.
        private static (Flight f, Recording root) StartAtAStationThatMakesOre(uint[] parts, RouteOriginProof proof)
        {
            var f = new Flight();
            Recording root = f.Start(0.0, StationPid, "Station", parts);
            root.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-station", 200.0, 800.0, 0.0, 500.0) };
            root.RouteOriginProof = proof;
            return (f, root);
        }

        // A kerbal out at 850, back aboard at 870 or left outside.
        private static Recording KerbalOut(Flight f, Recording docked, bool boards)
        {
            var (kerbal, ship) = f.Split(BranchPointType.EVA, docked, 850.0,
                (KerbalPid, "Jebediah Kerman", new[] { 99u }), (StationPid, "Station", Both), "Jebediah Kerman");
            if (boards)
                return f.Merge(BranchPointType.Board, kerbal, ship, 870.0, StationPid, Both);
            Flight.Fly(kerbal, 880.0);
            return ship;
        }

        // The player leaves the ship and flies it again later.
        private static Recording AwayAndBack(Flight f, Recording left, double leftUT, double backUT, uint pid, uint[] parts)
        {
            Flight.Fly(left, leftUT);
            var made = SwitchSegmentBuilder.CreateSwitchContinuationSegment(
                f.Tree, left.RecordingId, pid, left.VesselName, backUT,
                SwitchSegmentEntryReason.TrackingStationFly, Guid.NewGuid(), Guid.NewGuid(),
                "back-" + backUT, "bp-back-" + backUT, ut => new TrajectoryPoint { ut = ut, bodyName = "Mun" });
            Assert.True(made.Created, made.FailureReason);
            Recording leg = f.Tree.Recordings["back-" + backUT];
            leg.Points.Clear();
            leg.ExplicitStartUT = backUT;
            leg.VesselSnapshot = Snapshot(parts);
            leg.GhostVisualSnapshot = Snapshot(parts);
            return leg;
        }

        // The trip, with or without the mining, and what is offered: none, or the start and what it mined.
        private static string OfferAfterTheTrip(Flight f, Recording docked, bool mines)
        {
            Recording back = MineAndReturn(f, docked);
            if (!mines)
                foreach (Recording rec in f.Tree.Recordings.Values)
                    rec.RouteHarvestWindows = rec.RouteHarvestWindows?.Where(w => w.WindowId != "h-drill").ToList();
            LeaveAgain(f, back);
            return Say(OfferOf(f.Commit()));
        }

        private static string Say(RouteCandidate offer) => offer == null
            ? "none"
            : FormattableString.Invariant(
                $"start {offer.Analysis.HarvestStartUT} mined {offer.Analysis.HarvestedManifest["Ore"]}");

        // A start at the mining site asked for by name, whether or not it is the one offered.
        private static RouteAnalysisResult FromTheMiningSite(RecordingTree tree)
            => RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });

        private static string Mined(bool mines) => mines ? "start 1500 mined 60" : "none";

        // catches: a station's production before the stay was split counted as the ship's, so a
        // flight that mined nothing is offered and nobody pays, or the loop starts at the station.
        [Theory]
        [InlineData("", false)]
        [InlineData("", true)]
        [InlineData("eva", false)]
        [InlineData("eva", true)]
        [InlineData("board", false)]
        [InlineData("board", true)]
        [InlineData("away", false)]
        [InlineData("away", true)]
        [InlineData("board away", false)]
        [InlineData("board away", true)]
        [InlineData("away board", true)]
        public void StationMadeOreWhileDockedAtTheStart_StaySplit_IsNotTheShips(string splits, bool mines)
        {
            var (f, leg) = StartAtAStationThatMakesOre(Both, StartDocked(StartDockedOriginBindState.UnboundAtStop));
            foreach (string split in splits.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                leg = split != "away"
                    ? KerbalOut(f, leg, split == "board")
                    : leg.ExplicitStartUT > 0.0
                        ? AwayAndBack(f, leg, 900.0, 950.0, StationPid, Both)
                        : AwayAndBack(f, leg, 830.0, 840.0, StationPid, Both);
            leg.RouteOriginProof = StartDocked(StartDockedOriginBindState.BoundAtUndock);

            Assert.Equal(Mined(mines), OfferAfterTheTrip(f, leg, mines));
        }

        // A station with more than one ship docked to it gives no start-docked proof at all: the
        // undock and the parts tell. catches: the stay read from the proof only.
        [Theory]
        [InlineData("", false)]
        [InlineData("", true)]
        [InlineData("board", false)]
        [InlineData("away", false)]
        [InlineData("away", true)]
        [InlineData("away no parts", false)]
        [InlineData("visitor", false)]
        [InlineData("visitor", true)]
        public void StationMadeOreWhileDockedAtTheStart_NoProof_IsNotTheShips(string split, bool mines)
        {
            var (f, leg) = StartAtAStationThatMakesOre(Both, null);
            if (split == "board")
                leg = KerbalOut(f, leg, true);
            else if (split.StartsWith("away"))
            {
                // A leg whose parts were not recorded cannot be ruled out.
                if (split != "away")
                    leg.VesselSnapshot = leg.GhostVisualSnapshot = null;
                leg = AwayAndBack(f, leg, 850.0, 900.0, StationPid, Both);
            }
            else if (split == "visitor")
            {
                uint[] three = Both.Concat(new uint[] { 71, 72 }).ToArray();
                leg = f.Merge(BranchPointType.Dock, leg, null, 850.0, StationPid, three, 888);
                Recording visitor;
                (leg, visitor) = f.Split(BranchPointType.Undock, leg, 900.0,
                    (StationPid, "Station", Both), (888u, "Visitor", new uint[] { 71, 72 }));
                Flight.Fly(visitor, 950.0);
            }

            Assert.Equal(Mined(mines), OfferAfterTheTrip(f, leg, mines));
        }

        // No undock ends the stay on record (the ship let go through a decoupler): the two halves
        // tell. A payload docked to the ship and brought along is the ship's own.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StartDockedStayNeverBound(bool payloadComesAlong)
        {
            uint[] stack = payloadComesAlong ? Miner : Both;
            var (f, root) = StartAtAStationThatMakesOre(stack, StartDocked(StartDockedOriginBindState.UnboundAtStop,
                payloadComesAlong ? new[] { Miner[0] } : Miner, payloadComesAlong ? new[] { Miner[1] } : Station));
            Recording ship = root;
            if (!payloadComesAlong)
            {
                Recording left;
                (ship, left) = f.Split(BranchPointType.JointBreak, root, 1000.0, MinerShip, StationShip);
                Flight.Fly(left, 1100.0);
            }
            LeaveAgain(f, f.Merge(BranchPointType.Dock, ship, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 500.0, 500.0)));

            Assert.Equal(payloadComesAlong, FromTheMiningSite(f.Commit()).IsEligible);
        }

        // The kerbal went out, so the docked pair was left to itself and its leg has no proof.
        [Fact]
        public void StartDockedStayNeverBound_GoesOnInTheLegAfterAKerbalWentOut()
        {
            var (f, root) = StartAtAStationThatMakesOre(Both,
                StartDocked(StartDockedOriginBindState.UnboundAtStop, Miner, Station));
            Recording alone = KerbalOut(f, root, false);
            alone.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-later", 900.0, 950.0, 500.0, 600.0) };
            var (ship, left) = f.Split(BranchPointType.JointBreak, alone, 1000.0, MinerShip, StationShip);
            Flight.Fly(left, 1100.0);
            LeaveAgain(f, f.Merge(BranchPointType.Dock, ship, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 500.0, 500.0)));

            Assert.False(FromTheMiningSite(f.Commit()).IsEligible);
        }

        // A depot with no command part: its undock starts no new recording, so the leg runs on over
        // the mining. catches: that mining dropped with the stay, or the depot's own ore counted.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StartDockedToADepotWithNoCommandPart_TheStayEndsAtItsUndock(bool mines)
        {
            var (f, root) = StartAtAStationThatMakesOre(Both,
                StartDocked(StartDockedOriginBindState.UnboundAtStop, Miner, Station));
            if (mines)
                root.RouteHarvestWindows.Add(Drill("h-drill", 1500.0, 2200.0, 0.0, 60.0));
            // A module of the depot goes first, before the station's ore is made.
            foreach (var (ut, parts) in new[] { (100.0, new uint[] { 23 }), (1000.0, new uint[] { 21, 22 }) })
            {
                var (bp, _, half) = ParsekFlight.BuildSplitBranchData(root.RecordingId, f.Tree.Id, ut,
                    BranchPointType.JointBreak, MinerPid, "Miner", StationPid, "Station", null, 0u);
                bp.ChildRecordingIds = new List<string> { half.RecordingId };
                bp.SplitCause = "UNDOCK";
                half.UndockedHalf = true;
                half.IsDebris = true;
                half.GhostVisualSnapshot = Snapshot(parts);
                f.Tree.BranchPoints.Add(bp);
                f.Tree.AddOrReplaceRecording(half);
                Flight.Fly(half, ut + 60.0);
            }
            LeaveAgain(f, f.Merge(BranchPointType.Dock, root, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 60.0, 60.0)));

            RouteAnalysisResult mining = FromTheMiningSite(f.Commit());

            Assert.Equal(mines, mining.IsEligible);
            if (mines)
                Assert.Equal(1500.0, mining.HarvestStartUT, 6);
        }

        // The station stands on the ground and the save cut its leg: the proof stays on the first
        // piece and the ore was made in a later one.
        // catches: the stay ended with the first piece, or stretched by a piece of another branch.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StationMadeOreWhileDockedAtTheStart_LegCutAtTheCommit(bool mines)
        {
            var (f, root) = StartAtAStationThatMakesOre(Both, StartDocked(StartDockedOriginBindState.BoundAtUndock));
            Flight.Fly(root, 1000.0, landUT: 150.0, liftUT: 850.0);
            Recording back = MineAndReturn(f, root);
            if (!mines)
                foreach (Recording rec in f.Tree.Recordings.Values)
                    rec.RouteHarvestWindows = rec.RouteHarvestWindows?.Where(w => w.WindowId != "h-drill").ToList();
            LeaveAgain(f, back);
            RecordingTree tree = f.Commit();
            Recording first = tree.Recordings["root"];
            Assert.NotNull(first.RouteOriginProof);
            Assert.Null(first.RouteHarvestWindows);
            Assert.False(string.IsNullOrEmpty(first.ChainId));
            var branch = new Recording
            {
                RecordingId = "branch", TreeId = tree.Id, ChainId = first.ChainId, ChainBranch = first.ChainBranch + 1,
                ChainIndex = 1, ExplicitStartUT = 10.0, ExplicitEndUT = 2900.0,
            };
            tree.AddOrReplaceRecording(branch);

            Assert.Equal(Mined(mines), Say(OfferOf(tree)));
        }

        // Docked at the start to one depot, back at another station.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DockedAtTheStartToAnotherVessel_ItsOreIsNotTheShips(bool mines)
        {
            uint[] depot = { 61, 62 };
            var (f, root) = StartAtAStationThatMakesOre(Miner.Concat(depot).ToArray(), null);
            var (miner, left) = f.Split(BranchPointType.Undock, root, 1000.0, MinerShip, (888u, "Depot", depot));
            Flight.Fly(left, 1100.0);
            if (mines)
                miner.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-drill", 1500.0, 2200.0, 0.0, 60.0) };
            Flight.Fly(miner, 3000.0, landUT: 1400.0, liftUT: 2400.0);
            LeaveAgain(f, f.Merge(BranchPointType.Dock, miner, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 60.0, 60.0)));

            Assert.Equal(Mined(mines), Say(OfferOf(f.Commit())));
        }

        // catches: the rock the ship held at the start taken for a vessel it was docked to, which
        // would drop the mining of that very rock.
        [Fact]
        public void HoldingARockAtTheStart_ItsOreIsTheShips()
        {
            uint[] rock = { 81 };
            var (f, root) = StartAtAStationThatMakesOre(Miner.Concat(rock).ToArray(), null);
            var (miner, left) = f.Split(BranchPointType.Undock, root, 1000.0, MinerShip, (888u, "Ast. ABC-123", rock));
            left.GhostVisualSnapshot.AddValue("type", "SpaceObject");
            Flight.Fly(left, 1100.0);
            LeaveAgain(f, f.Merge(BranchPointType.Dock, miner, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 500.0, 500.0)));

            Assert.Equal("start 200 mined 500", Say(OfferOf(f.Commit())));
        }

        // catches: the rover a launched ship let go after the mining taken for a vessel it was docked
        // to from the start.
        [Theory]
        [InlineData("LaunchPad", null)]
        [InlineData(null, "Prelaunch")]
        public void LaunchedWithARover_TheMiningBeforeItLeavesIsTheShips(string launchSite, string situation)
        {
            uint[] rover = { 61, 62 };
            var (f, root) = StartAtAStationThatMakesOre(Miner.Concat(rover).ToArray(), null);
            root.LaunchSiteName = launchSite;
            root.StartSituation = situation;
            root.StartBodyName = "Kerbin";
            var (miner, left) = f.Split(BranchPointType.Undock, root, 1000.0, MinerShip, (888u, "Rover", rover));
            Flight.Fly(left, 1100.0);
            LeaveAgain(f, f.Merge(BranchPointType.Dock, miner, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 500.0, 500.0)));

            Assert.Equal(200.0, FromTheMiningSite(f.Commit()).HarvestStartUT, 6);
        }

        // A tanker of another mission docked to the ship while the player was away, and left again.
        // catches: the mining before he went away taken for the tanker's.
        [Fact]
        public void DockedWhileThePlayerWasAway_TheMiningBeforeItIsTheShips()
        {
            uint[] tanker = { 61, 62 };
            var f = new Flight();
            Recording root = f.Start(0.0, MinerPid, "Miner", Miner);
            root.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-drill", 200.0, 800.0, 0.0, 60.0) };
            Recording docked = AwayAndBack(f, root, 900.0, 1200.0, MinerPid, Miner.Concat(tanker).ToArray());
            docked.RouteOriginProof = StartDocked(StartDockedOriginBindState.BoundAtUndock, Miner, tanker);
            docked.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-tanker", 1250.0, 1300.0, 60.0, 90.0) };
            var (miner, left) = f.Split(BranchPointType.Undock, docked, 1400.0, MinerShip, (888u, "Tanker", tanker));
            Flight.Fly(left, 1500.0);
            LeaveAgain(f, f.Merge(BranchPointType.Dock, miner, null, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 60.0, 60.0)));

            Assert.Equal("start 200 mined 60", Say(OfferOf(f.Commit())));
        }

        // The ship leaves a tank at the station it docks to: the leg before the dock has a part of
        // what it undocks from. catches: its mining before that dock dropped for it.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ATankLeftAtTheStation_TheMiningBeforeTheDockIsTheShips(bool stationPartsRecorded)
        {
            uint[] stationAndTank = Station.Concat(new uint[] { 13 }).ToArray();
            var f = new Flight();
            Recording root = f.Start(0.0, MinerPid, "Miner", Miner.Concat(new uint[] { 13 }).ToArray());
            root.RouteHarvestWindows = new List<RouteHarvestWindow> { Drill("h-drill", 200.0, 500.0, 0.0, 90.0) };
            RouteConnectionWindow first = AtStation("w-first", 600.0, 1000.0, 90.0, 30.0);
            Recording docked = f.Merge(BranchPointType.Dock, root, null, 600.0, MinerPid,
                Miner.Concat(stationAndTank).ToArray(), StationPid, first);
            var (miner, left) = f.Split(BranchPointType.Undock, docked, 1000.0, MinerShip, (StationPid, "Station", stationAndTank));
            if (!stationPartsRecorded)
                left.VesselSnapshot = left.GhostVisualSnapshot = null;
            Flight.Fly(left, 1100.0);
            RouteConnectionWindow second = AtStation("w-back", 3000.0, 3500.0, 60.0, 60.0, 888);
            second.EndpointPartPersistentIds = new List<uint> { 61, 62 };
            second.EndpointRootPartUId = 8880;
            f.Merge(BranchPointType.Dock, miner, null, 3000.0, MinerPid, Miner.Concat(new uint[] { 61, 62 }).ToArray(), 888, second);
            Flight.Fly(f.Tree.Recordings[f.Tree.ActiveRecordingId], 3500.0);

            RouteAnalysisResult mining = FromTheMiningSite(f.Commit());
            Assert.Equal(200.0, mining.HarvestStartUT, 6);
            Assert.Equal(90.0, mining.HarvestedManifest["Ore"], 6);
        }

        // The player looks at another ship in the middle of the mining, and the ship docks back at
        // its own station. catches: the ore of the two halves, or what was made while he was away,
        // counted twice. A start at the mining site leaves out what was made while he was away
        // (todo MINING-START-SKIPS-ORE-MADE-WHILE-AWAY).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void MiningWithALookAtAnotherShip_BackAtItsOwnStation_CountsOnce(bool startsDocked)
        {
            var f = new Flight();
            Recording docked;
            if (startsDocked)
                docked = f.Start(0.0, StationPid, "Station", Both);
            else
            {
                Recording root = f.Start(0.0, MinerPid, "Miner", Miner);
                root.StartBodyName = "Kerbin";
                root.LaunchSiteName = "LaunchPad";
                root.RouteRunManifest = Manifest(Miner, 0.0, 0.0);
                docked = f.Merge(BranchPointType.Dock, root, null, 600.0, MinerPid, Both, StationPid,
                    AtStation("w-first", 600.0, 1000.0, 0.0, 0.0));
            }
            docked.RouteRunManifest = Manifest(Both, 0.0, 0.0);
            var (miner, station) = f.Split(BranchPointType.Undock, docked, 1000.0, MinerShip, StationShip);
            miner.RouteRunManifest = Manifest(Miner, 0.0, 30.0);
            RouteHarvestWindow before = Drill("h-before", 1500.0, 1800.0, 0.0, 30.0);
            before.ClosedAtRecordingStop = true;
            miner.RouteHarvestWindows = new List<RouteHarvestWindow> { before };
            Recording back = AwayAndBack(f, miner, 1800.0, 2000.0, MinerPid, Miner);
            back.RouteRunManifest = Manifest(Miner, 40.0, 60.0);
            RouteHarvestWindow after = Drill("h-after", 2000.0, 2200.0, 40.0, 60.0);
            after.OpenedAtRecordingStart = true;
            back.RouteHarvestWindows = new List<RouteHarvestWindow> { after };
            Recording redocked = f.Merge(BranchPointType.Dock, back, station, 3000.0, MinerPid, Both, StationPid,
                AtStation("w-back", 3000.0, 3500.0, 60.0, 60.0));
            redocked.RouteRunManifest = Manifest(Both, 60.0, 60.0);
            LeaveAgain(f, redocked);
            RecordingTree tree = f.Commit();

            HarvestGainCheckResult gain = RouteHarvestAnalysis.CheckTransportGains(
                tree, redocked, redocked.RouteConnectionWindows[0], RouteAnalysisLogMode.Diagnostic);
            Assert.Equal(HarvestGainOutcome.Covered, gain.Outcome);
            Assert.Equal(60.0, gain.HarvestedManifest["Ore"], 6);
            RouteAnalysisResult mining = FromTheMiningSite(tree);
            Assert.True(mining.IsEligible, mining.Status.ToString());
            Assert.Equal(1500.0, mining.HarvestStartUT, 6);
            Assert.Equal(50.0, mining.HarvestedManifest["Ore"], 6);
            Assert.Equal(50.0, Assert.Single(mining.Stops).ResourceDeliveryManifest["Ore"], 6);
        }

        // The route the offer builds flies from the mining site to the station and draws none of
        // the station's own legs.
        [Fact]
        public void MinerBackAtItsOwnStation_BuildsAndDrawsTheShipOnly()
        {
            RecordingTree tree = FlyFromItsOwnStation();
            RouteCandidate offer = OfferOf(tree);

            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                offer.Analysis, tree, Inputs(100000.0), Game.Modes.SANDBOX, trim: offer.OfferedTrim);

            Assert.True(built.Route != null, built.RejectReason);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, built.Route.ExcludedIntervalKeys, out double start, out double end));
            Assert.InRange(start, 1000.0, 1500.0);
            Assert.Equal(3000.0, end, 6);
            foreach (Recording rec in tree.Recordings.Values.Where(r => r.VesselName == "Station" && r.StartUT > 0.0))
                Assert.Contains(rec.RecordingId, built.Route.ExcludedIntervalKeys);
        }

        [Fact]
        public void MiningBetweenTwoDocksAtOneStation_BuildsOneStopAfterTheMining()
        {
            RecordingTree tree = FlyFromTheLaunchPad();

            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                Whole(tree), tree, Inputs(100000.0), Game.Modes.SANDBOX);

            Assert.True(built.Route != null, built.RejectReason);
            Assert.Equal(60.0, Assert.Single(built.Route.Stops).DeliveryManifest["Ore"], 6);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, built.Route.ExcludedIntervalKeys, out _, out double end));
            Assert.Equal(3000.0, end, 6);
        }

        // The drawn line of a mining start reads the same walk.
        // catches: the station's leg on it, or the ship's legs before the dock missing from it.
        [Fact]
        public void HarvestCarrierLine_OfAnOptimizerCutFlight_IsTheShips()
        {
            RecordingTree tree = FlyFromItsOwnStation();
            Recording docked = tree.Recordings.Values.Single(r => r.RouteConnectionWindows != null);

            HashSet<string> line = RouteBackingMission.CollectHarvestCarrierLine(
                tree, new List<string> { docked.RecordingId }, 3000.0);

            Assert.Superset(new HashSet<string>(tree.Recordings.Values
                .Where(r => r.VesselName == "Miner" && r.StartUT < 3000.0).Select(r => r.RecordingId)), line);
            Assert.DoesNotContain(line, id => tree.Recordings[id].VesselName == "Station" && id != "root");
        }

        // ----------------------------------------------------------------- the choice at one merge

        private static Recording Parent(string id, uint[] parts, uint[] manifest = null, uint[] ghost = null)
            => new Recording
            {
                RecordingId = id,
                VesselSnapshot = parts != null ? Snapshot(parts) : null,
                GhostVisualSnapshot = ghost != null ? Snapshot(ghost) : null,
                RouteRunManifest = manifest != null ? Manifest(manifest, 0.0, 0.0) : null,
            };

        // The parent taken for the ship of parts 11 and 12, whichever way round the two are listed.
        private static string ShipOf(out string reason, params Recording[] parents)
        {
            var picks = new HashSet<string>();
            reason = null;
            foreach (IEnumerable<Recording> order in new[] { parents, parents.Reverse() })
            {
                var tree = new RecordingTree { Id = "tree-one" };
                foreach (Recording rec in parents)
                    tree.AddOrReplaceRecording(rec);
                var bp = new BranchPoint
                {
                    Id = "bp-one", Type = BranchPointType.Dock,
                    ParentRecordingIds = order.Select(r => r.RecordingId).ToList(),
                };
                picks.Add(RouteHarvestAnalysis.ResolveTransportParent(
                    tree, bp, new HashSet<uint>(Miner), out reason)?.RecordingId ?? "none");
            }
            return Assert.Single(picks);
        }

        // catches: no parent of a cut leg found, or the log silent about how it was told.
        [Fact]
        public void OneParentHoldsTheShipsParts_ItIsTheShip()
        {
            Assert.Equal("ship", ShipOf(out string reason, Parent("ship", Miner), Parent("station", Station)));
            Assert.Null(reason);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("merge parent told by its recorded parts bp=bp-one") && l.Contains("ship=ship"));
        }

        // The station was flown last (it holds the manifest) and has its own drills.
        [Fact]
        public void StationHoldsTheOnlyManifest_TheBareShipIsTaken()
            => Assert.Equal("ship", ShipOf(out _, Parent("ship", Miner), Parent("station", Station, manifest: Station)));

        // catches: a guess between two ships of one craft file, whose part ids are the same.
        [Fact]
        public void TwoShipsOfOneCraftFile_StayUnresolved()
        {
            Assert.Equal("none", ShipOf(out string reason, Parent("ship", Miner), Parent("twin", Miner)));
            Assert.Equal("ambiguous-merge-parents bp=bp-one overlapping=0 byParts=2 unknownParts=0", reason);
        }

        // catches: the recorded parts asked where two manifests already say it is not clear.
        [Fact]
        public void TwoManifestsWithAPartOfTheShip_StayUnresolvedWhateverThePartsSay()
        {
            Assert.Equal("none", ShipOf(out string reason, Parent("ship", Miner, manifest: Miner),
                Parent("station", Station, manifest: new[] { 11u, 21u })));
            Assert.Equal("ambiguous-merge-parents bp=bp-one overlapping=2 byParts=0 unknownParts=0", reason);
        }

        // A tank the ship left at the station earlier, or a tug that carries on with another payload.
        [Fact]
        public void PartOfTheShipOnTheOtherVessel_StaysUnresolved()
            => Assert.Equal("none", ShipOf(out _, Parent("ship", new[] { 11u }), Parent("station", new[] { 12u, 21u, 22u })));

        // catches: a vessel nobody holds a part list of read as one that has no part of the ship.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AParentWithoutRecordedParts_StaysUnresolved(bool shipIsUnknown)
        {
            Assert.Equal("none", ShipOf(out string reason,
                Parent("ship", shipIsUnknown ? null : Miner),
                Parent("station", shipIsUnknown ? Miner : null)));
            Assert.EndsWith("byParts=1 unknownParts=1", reason);
        }

        // A station whose spawn snapshot was dropped at a commit still has its ghost snapshot; the
        // spawn snapshot wins where both are there (the ghost one still holds what came off since).
        [Fact]
        public void PartsAreReadFromTheSpawnSnapshotElseTheGhost()
        {
            Assert.Equal("ship", ShipOf(out _, Parent("ship", Miner), Parent("station", null, ghost: Station)));
            Assert.Equal("ship", ShipOf(out _, Parent("ship", Miner), Parent("station", Station, ghost: Both)));
            Assert.Equal("none", ShipOf(out _, Parent("ship", Miner), Parent("station", null, ghost: Both)));
        }

        // catches: the kerbal taken for the ship because his is the only manifest with a part of it.
        [Fact]
        public void AKerbalIsNeverTheShip()
        {
            Recording kerbal = Parent("kerbal", Miner, manifest: Miner);
            kerbal.EvaCrewName = "Jebediah Kerman";
            Assert.Equal("ship", ShipOf(out _, kerbal, Parent("ship", null)));
        }

        // The untrimmed gain check reads the same walk: it still needs a whole manifest on every
        // leg, so a cut flight keeps the plain analysis and the depot charge it had.
        [Fact]
        public void GainCheckOfACutFlight_StaysOnThePlainAnalysis()
        {
            RecordingTree tree = FlyFromItsOwnStation();
            Recording docked = tree.Recordings.Values.Single(r => r.RouteConnectionWindows != null);

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, docked, docked.RouteConnectionWindows[0], RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.LegacyFallback, result.Outcome);
            Assert.StartsWith("manifest-missing leg=", result.LegacyReason);
        }
    }
}
