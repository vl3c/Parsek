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
