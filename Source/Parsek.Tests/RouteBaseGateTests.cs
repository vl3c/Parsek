using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    // A supply route holds while a base on the ground stands more than 100 m from where the recordings
    // leave it (route-and-loop-rules.md, "When a station counts as moved"; RouteBasePlace, RouteBaseGate).
    [Collection("Sequential")]
    public class RouteBaseGateTests : IDisposable
    {
        private const uint Base = 7u, Rover = 8u, BaseRoot = 70u, Depot = 9u, DepotRoot = 90u;
        private const double Dock = 1000.0, Undock = 1500.0, End = 3000.0, Radius = 200000.0;
        private readonly List<string> log = new List<string>();
        private double clock = 1000.0;
        private readonly List<string> messages = new List<string>();
        private readonly Dictionary<uint, RouteBaseGate.LiveBase> world = new Dictionary<uint, RouteBaseGate.LiveBase>();

        public RouteBaseGateTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => log.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            ParsekLog.ClockOverrideForTesting = () => clock;
            RouteBaseGate.LiveBaseForTesting = end =>
                world.TryGetValue(end.VesselPersistentId, out RouteBaseGate.LiveBase live) ? live : (RouteBaseGate.LiveBase?)null;
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            RouteBaseGate.LiveBaseForTesting = null;
            StationLoopCancel.ResetForTesting();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static double Deg(double metres) => metres / Radius * 180.0 / Math.PI;

        private static TrajectoryPoint At(double ut, double metres) => new TrajectoryPoint
        {
            ut = ut, bodyName = "Mun", latitude = 0.0, longitude = Deg(metres), altitude = 600.0,
        };

        // A recording of a ship that stands so many metres east of the dock at each time.
        private static Recording Flown(string id, uint pid, params (double ut, double metres)[] places) => new Recording
        {
            RecordingId = id, TreeId = "t", VesselPersistentId = pid, ExplicitStartUT = places[0].ut,
            ExplicitEndUT = places[places.Length - 1].ut, Points = places.Select(p => At(p.ut, p.metres)).ToList(),
        };

        private static RouteEndpoint End7(uint pid = Base, uint root = BaseRoot) => new RouteEndpoint
        {
            VesselPersistentId = pid, RootPartUId = root, BodyName = "Mun", Latitude = 0.0, Longitude = 0.0, IsSurface = true,
        };

        private static RouteConnectionWindow Window(double dock = Dock, double undock = Undock) => new RouteConnectionWindow
        {
            WindowId = "w", DockUT = dock, UndockUT = undock, TransferTargetVesselPid = Base, EndpointRootPartUId = BaseRoot,
            EndpointAtDock = End7(),
        };

        // The rover docks at the base, the pair drives so many metres, they part, and the base's own
        // recording goes on for a while.
        private static RecordingTree Tree(double pairDrives, params Recording[] more)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = "rover" };
            Recording pair = Flown("pair", Rover, (Dock, 0.0), (1200.0, pairDrives), (Undock, pairDrives), (End, 5000.0));
            pair.RouteConnectionWindows = new List<RouteConnectionWindow> { Window() };
            foreach (Recording rec in new[] { Flown("rover", Rover, (0.0, -9000.0), (Dock, 0.0)), pair }.Concat(more))
                tree.Recordings[rec.RecordingId] = rec;
            return tree;
        }

        private static Route RouteTo(RecordingTree tree, RouteEndpoint? origin = null)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            return new Route
            {
                Id = "r", Name = "Mun Run", Status = RouteStatus.Active, BackingMissionTreeId = tree.Id,
                IsKscOrigin = !origin.HasValue, Origin = origin ?? default(RouteEndpoint),
                RecordedDockUT = Dock, LastUsedUndockUT = Undock,
                Stops = new List<RouteStop> { new RouteStop { Endpoint = End7(), RecordedDockUT = Dock } },
            };
        }

        private void Stands(uint pid, double metres, string name = "Mun Base", string body = "Mun", bool space = false)
            => world[pid] = new RouteBaseGate.LiveBase
            {
                Name = name, BodyName = body, BodyRadius = Radius, Latitude = 0.0, Longitude = Deg(metres), InSpace = space,
            };

        private static bool Held(Route route, out string detail) => RouteStationOrbitGate.TryGetHold(route, out detail, out _, out _);

        private static double PlaceOf(RecordingTree tree, double until = Undock)
        {
            RouteBasePlace.Place place = RouteBasePlace.Read(tree.Recordings.Values, tree.BranchPoints, End7(), false, Dock, until);
            Assert.Equal("Mun", place.BodyName);
            return place.Longitude * Math.PI / 180.0 * Radius;
        }

        // ------------------------------------------------------------------ where the recordings leave it

        [Fact]
        public void NoRecordingOfTheBase_ItsPlaceIsTheDock()
        {
            RouteBasePlace.Place place = RouteBasePlace.Read(null, null, End7(), false, Dock, Undock);
            Assert.Equal(0.0, place.Longitude);
            Assert.Equal(0.0, PlaceOf(Tree(0.0)), 3);
        }

        [Fact]
        public void APairThatDroveWhileDocked_LeavesTheBaseWhereItParted()
            => Assert.Equal(400.0, PlaceOf(Tree(400.0)), 3);

        [Fact]
        public void TheShipsOwnPlaceBesideTheBase_IsNotTheBases()
        {
            RecordingTree tree = Tree(0.0);
            Recording pair = tree.Recordings["pair"];
            pair.Points = new List<TrajectoryPoint> { At(Dock, 130.0), At(1200.0, 160.0), At(Undock, 160.0), At(End, 5000.0) };
            Assert.Equal(30.0, PlaceOf(tree), 3);
        }

        [Fact]
        public void TheBasesOwnDriveInTheRepeatedPart_IsPartOfTheFlight()
        {
            RecordingTree tree = Tree(0.0, Flown("base", Base, (Undock, 0.0), (2000.0, 300.0), (End, 900.0)));
            Assert.Equal(900.0, PlaceOf(tree, End), 3);
            Assert.Equal(300.0, PlaceOf(tree, 2500.0), 3);
        }

        [Fact]
        public void WhatFollowsTheRepeatedPart_IsThePlayersOwnDrive()
        {
            RecordingTree tree = Tree(0.0, Flown("base", Base, (Undock, 0.0), (1540.0, 20.0), (End, 900.0)),
                Flown("later", Base, (5000.0, 900.0), (6000.0, 7000.0)));
            Assert.Equal(20.0, PlaceOf(tree), 3);

            // The recording's own surface position is where the base stood last, after that drive.
            SurfacePosition last = new SurfacePosition { body = "Mun", longitude = Deg(900.0) };
            tree.Recordings["base"].SurfacePos = last;
            Assert.Equal(20.0, PlaceOf(tree), 3);
            tree.Recordings["base"].Points.Clear();
            Assert.Equal(0.0, PlaceOf(tree), 3);
            Assert.Equal(900.0, PlaceOf(tree, End), 3);
        }

        [Fact]
        public void ARelativeSampleWithNoGroundPlace_IsPassedOver()
        {
            Recording own = Flown("base", Base, (Undock, 0.0), (1510.0, 30.0), (1520.0, 1.0));
            own.TrackSections = new List<TrackSection>
            {
                new TrackSection
                {
                    startUT = 1515.0, endUT = 1520.0, referenceFrame = ReferenceFrame.Relative,
                    frames = new List<TrajectoryPoint> { own.Points[2] },
                },
            };
            Assert.Equal(30.0, PlaceOf(Tree(0.0, own)), 3);
        }

        [Fact]
        public void DebrisAndAnotherLaunchOfTheSameCraft_AreNotTheBase()
        {
            Recording debris = Flown("debris", Base, (Undock, 0.0), (1550.0, 800.0));
            debris.IsDebris = true;
            Recording other = Flown("other", Base, (Undock, 0.0), (1550.0, 800.0));
            other.RecordedVesselGuid = "aaaa1111bbbb2222cccc3333dddd4444";
            RecordingTree tree = Tree(0.0, debris, other);
            RouteEndpoint end = End7();
            end.LaunchGuid = "eeee5555ffff6666aaaa7777bbbb8888";
            Assert.Equal(0.0, RouteBasePlace.Read(
                tree.Recordings.Values, tree.BranchPoints, end, false, Dock, Undock).Longitude, 9);
        }

        [Fact]
        public void TheStartBase_IsLeftWhereThePairPartedFromIt()
        {
            RouteEndpoint depot = End7(Depot, DepotRoot);
            Recording start = Flown("start", Rover, (100.0, 0.0), (200.0, 250.0), (300.0, 250.0), (900.0, 9000.0));
            start.RouteOriginProof = new RouteOriginProof { StartDockedOriginRootPartUId = DepotRoot };
            var undock = new BranchPoint { Id = "u", Type = BranchPointType.Undock, UT = 300.0 };
            Assert.Equal(Deg(250.0), RouteBasePlace.Read(
                new[] { start }, new[] { undock }, depot, true, double.NaN, Undock).Longitude, 9);
        }

        [Fact]
        public void GroundDistance_IsMeasuredOverTheGround()
        {
            Assert.Equal(1000.0, RouteBasePlace.GroundDistance(0, 0, Deg(1000.0), 0, Radius), 6);
            Assert.Equal(500.0, RouteBasePlace.GroundDistance(60, 179.999, 60, 179.999 + 2 * Deg(500.0), Radius), 3);
        }

        // ------------------------------------------------------------------ the hold

        [Theory]
        [InlineData(0.0, false)]
        [InlineData(99.0, false)]
        [InlineData(101.0, true)]
        public void ABaseMoreThan100MetresAway_HoldsTheRoute(double metres, bool held)
        {
            Route route = RouteTo(Tree(0.0));
            Stands(Base, metres);
            Assert.Equal(held, Held(route, out string detail));
            Assert.Equal(held ? "stop-0-endpoint-station-off-orbit:LeftItsPlace" : null, detail);
            Assert.False(held && RouteLostEnd.IsLoss(RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost, detail));
            Assert.False(RouteStationOrbitGate.TryGetStationHold(route, "m", out _)); // the clock is not timed to it
        }

        [Fact]
        public void TheRecordedDriveOfTheBase_NeverHoldsTheRoute()
        {
            Route route = RouteTo(Tree(400.0));
            Stands(Base, 400.0);
            Assert.False(Held(route, out _));
            Stands(Base, 0.0);
            Assert.True(Held(route, out _));
        }

        [Fact]
        public void ABaseInSpaceOrOnAnotherBody_HoldsTheRoute()
        {
            Route route = RouteTo(Tree(0.0));
            Stands(Base, 0.0, space: true);
            Assert.True(Held(route, out _));
            Stands(Base, 0.0, body: "Minmus");
            Assert.True(Held(route, out _));
        }

        [Fact]
        public void ABaseThatIsGone_IsLeftToTheResolver()
        {
            Assert.False(Held(RouteTo(Tree(0.0)), out _));
        }

        [Fact]
        public void ABaseKnownByItsCraftNumberAlone_IsNeverHeld()
        {
            // An old recording: the live vessel may be a later launch of the same craft.
            Route route = RouteTo(Tree(0.0));
            RouteEndpoint bare = End7(root: 0u);
            route.Stops[0].Endpoint = bare;
            Stands(Base, 700.0);
            Assert.False(Held(route, out _));
            bare.LaunchGuid = "eeee5555ffff6666aaaa7777bbbb8888";
            route.Stops[0].Endpoint = bare;
            Assert.True(Held(route, out _));
        }

        [Fact]
        public void TheStartBase_HoldsTheRouteFirst()
        {
            Route route = RouteTo(Tree(0.0), End7(Depot, DepotRoot));
            Stands(Base, 500.0);
            Stands(Depot, 500.0, "Mun Depot");
            Assert.True(Held(route, out string detail));
            Assert.Equal("origin-endpoint-station-off-orbit:LeftItsPlace", detail);
            Stands(Depot, 0.0, "Mun Depot");
            Assert.True(Held(route, out detail));
            Assert.Equal("stop-0-endpoint-station-off-orbit:LeftItsPlace", detail);
        }

        [Fact]
        public void ARouteFromTheSpaceCenterOrAHarvest_HasNoStartBase()
        {
            Route route = RouteTo(Tree(0.0), End7(Depot, DepotRoot));
            Stands(Base, 0.0);
            Stands(Depot, 500.0);
            route.IsHarvestOrigin = true;
            Assert.False(Held(route, out _));
            route.IsHarvestOrigin = false;
            route.IsKscOrigin = true;
            Assert.False(Held(route, out _));
        }

        [Fact]
        public void ANewBaseTheRouteTookOver_IsHeldFromItsOwnPlace()
        {
            Route route = RouteTo(Tree(0.0));
            Stands(Base, 0.0);
            Assert.False(Held(route, out _));
            RouteEndpoint rebuilt = End7(Depot, DepotRoot);
            rebuilt.Longitude = Deg(80.0);
            route.Stops[0].Endpoint = rebuilt;
            Stands(Depot, 150.0);
            Assert.False(Held(route, out _));
            Stands(Depot, 190.0);
            Assert.True(Held(route, out _));
        }

        [Fact]
        public void PausedAndResumed_AreSaidOnceEach()
        {
            Route route = RouteTo(Tree(0.0));
            Stands(Base, 0.0);
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            Assert.Empty(messages);
            Stands(Base, 700.0);
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            Assert.Equal(new[] { "Supply route Mun Run paused: Mun Base was moved away from its place on this route"
                + " (700 m away). Put it back within 100 m of it to resume deliveries." }, messages);
            messages.Clear();
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            Stands(Base, 40.0);
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            Assert.Equal(new[] { "Supply route Mun Run resumed: Mun Base is back in its place." }, messages);
            Assert.Contains(log, l => l.Contains("Route base left its place") && l.Contains("metres=700"));
            Assert.Contains(log, l => l.Contains("Route base is back in its place"));
        }

        [Fact]
        public void AHeldBaseThatIsGone_IsNotSaidToBeBack()
        {
            Route route = RouteTo(Tree(0.0));
            route.Stops.Add(new RouteStop { Endpoint = End7(Depot, DepotRoot), RecordedDockUT = 2000.0 });
            Stands(Base, 0.0);
            Stands(Depot, 0.0, "Mun Depot");
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            Stands(Base, 700.0);
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            Assert.Single(messages);
            clock += StationLoopCancel.MinMessageSpacingSeconds;
            world.Remove(Base);
            RouteStationOrbitGate.ObserveHold(route, "r-backing");
            Assert.Single(messages);
            Assert.False(StationLoopCancel.TryGetRouteHoldKind(route.Id, out _, out _, out _));
        }

        [Theory]
        [InlineData("stop-0-endpoint-station-off-orbit:LeftItsPlace", "destination base was moved", "base moved from its place")]
        [InlineData("origin-endpoint-station-off-orbit:LeftItsPlace", "origin base was moved", "origin moved from its place")]
        public void TheRoutesWindowNamesTheBase(string detail, string text, string cell)
        {
            const RouteDispatchEvaluator.EligibilityFailureKind lost = RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost;
            Assert.StartsWith(text, LogisticsHoldPresentation.DescribeHold(lost, detail, 0.0, null, ut => ""));
            Assert.Contains(cell, LogisticsHoldPresentation.StatusCellText(lost, detail, 0.0, null, ut => ""));
        }

        // ------------------------------------------------------------------ the recorded flights

        // In every committed save with a dock on the ground, the save's own base, which nobody touched after
        // the recording, stands where the recordings leave it.
        [Fact]
        public void EveryRecordedBaseNobodyTouched_StandsInItsPlace()
        {
            var rows = new List<string>();
            var bad = new List<string>();
            foreach (string saveDir in Directory.GetDirectories(FixtureCorpus.HarnessSavesRoot()).OrderBy(d => d, StringComparer.Ordinal))
                foreach (ConfigNode node in FixtureCorpus.ScenarioNode(saveDir)?.GetNodes("RECORDING_TREE") ?? new ConfigNode[0])
                    if (node.GetValue("isActive") != "True" && node.ToString().Contains("ROUTE_CONNECTION_WINDOW"))
                        ReadDocks(saveDir, node.GetValue("id"), rows, bad);
            Assert.True(rows.Count >= 2, "docks read: " + rows.Count);
            Assert.True(bad.Count == 0, string.Join("\n", bad) + "\nof\n" + string.Join("\n", rows));
        }

        private static string RootPartUId(ConfigNode vessel)
        {
            ConfigNode[] parts = vessel.GetNodes("PART");
            int root = int.Parse(vessel.GetValue("root") ?? "0", CultureInfo.InvariantCulture);
            return root < parts.Length ? parts[root].GetValue("uid") : null;
        }

        private static void ReadDocks(string saveDir, string treeId, List<string> rows, List<string> bad)
        {
            RecordingTree tree = RouteDestinationLockTests.Load(Path.GetFileName(saveDir), treeId).Tree;
            ConfigNode[] vessels = null;
            foreach (Recording rec in tree.Recordings.Values)
                foreach (RouteConnectionWindow w in rec.RouteConnectionWindows ?? new List<RouteConnectionWindow>())
                {
                    if (!w.IsComplete || !w.EndpointAtDock.HasValue || !w.EndpointAtDock.Value.IsSurface)
                        continue;
                    RouteEndpoint end = w.EndpointAtDock.Value;
                    if (string.IsNullOrEmpty(end.LaunchGuid) && end.RootPartUId == 0u && w.EndpointRootPartUId == 0u)
                        continue; // known by its craft's number alone, RouteBaseGate
                    vessels = vessels ?? FixtureCorpus.LoadTextNode(Path.Combine(saveDir, "persistent.sfs"))
                        .GetNode("GAME").GetNode("FLIGHTSTATE").GetNodes("VESSEL");
                    string root = (end.RootPartUId != 0u ? end.RootPartUId : w.EndpointRootPartUId).ToString(CultureInfo.InvariantCulture);
                    ConfigNode live = vessels.FirstOrDefault(v => RootPartUId(v) == root)
                        ?? vessels.FirstOrDefault(v => v.GetValue("persistentId") == end.VesselPersistentId.ToString(CultureInfo.InvariantCulture));
                    if (live == null)
                        continue;
                    RouteBasePlace.Place place = RouteBasePlace.Read(
                        tree.Recordings.Values, tree.BranchPoints, end, false, w.DockUT, w.UndockUT);
                    double metres = RouteBasePlace.GroundDistance(place.Latitude, place.Longitude,
                        double.Parse(live.GetValue("lat"), CultureInfo.InvariantCulture),
                        double.Parse(live.GetValue("lon"), CultureInfo.InvariantCulture), 600000.0);
                    rows.Add(string.Format(CultureInfo.InvariantCulture, "{0} dock {1:F0}: {2:F1} m, place from {3:F0}",
                        Path.GetFileName(saveDir), w.DockUT, metres, place.UT));
                    if (!(metres < RouteOrchestrator.SurfaceProximityRadiusMeters))
                        bad.Add(rows[rows.Count - 1]);
                }
        }
    }
}
