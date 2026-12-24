using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A looped run that docks at station B, undocks and docks at B again on its way to C (todos
    /// ROUTE-REDOCK-STATION-LEG-DRAWN and ROUTE-TRIM-REDOCK-STATION-LINE-CUT). Where the docked
    /// stack kept the station's identity, one vessel line holds the docked stretches and the
    /// station's own legs between them: the loop draws the ship in every docked stretch and the
    /// station in none of its own legs, on an untrimmed and on a trimmed route alike.
    /// </summary>
    [Collection("Sequential")]
    public class RouteRedockStationLegTests : IDisposable
    {
        private const double AutoInterval = 30.0;
        private const double LaunchUT = 100.0;
        private const double FirstDockUT = 200.0;
        private const uint StationPid = 2;
        private const uint TugPid = 1;
        private const uint DepotAPid = 4;

        private readonly List<string> logLines = new List<string>();

        public RouteRedockStationLegTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Dock k (0-based) at B is at 200 + 300k, its undock 100 s later; the dock at C is where
        // dock <docks> would be.
        private static double DockUT(int k) => FirstDockUT + 300.0 * k;
        private static double UndockUT(int k) => DockUT(k) + 100.0;

        // launch [100..200] -> stack0 [200..300] -> stationB0 + tug0 [300..500] -> stack1 [500..600]
        // -> ... -> the last undock's stationB (300 s) and tug -> stackC. stationLed[k] is the undock
        // after dock k listing the station first (the stack kept the station's identity), so the line
        // the ship flew in on goes on as the station; false lists the tug first.
        // start: the run launches, leaves depot A in orbit (its own docked stretch before), or
        // starts docked at B, so dock 0 is not in the recording.
        internal enum StartShape { Launch, LeavesDepotA, DockedAtB }

        internal static RecordingTree BuildTree(string treeId, params bool[] stationLed)
            => BuildTree(treeId, StartShape.Launch, stationLed);

        internal static RecordingTree BuildTree(string treeId, StartShape start, params bool[] stationLed)
        {
            int docks = stationLed.Length;
            var tree = new RecordingTree { Id = treeId, RootRecordingId = "launch" };
            Recording Add(string id, uint pid, double start, double end, string parentBp, string childBp)
            {
                var r = new Recording
                {
                    RecordingId = id, TreeId = treeId, VesselName = pid == StationPid ? "B" : pid == TugPid ? "Tug" : "C",
                    VesselPersistentId = pid, ExplicitStartUT = start, ExplicitEndUT = end,
                    ParentBranchPointId = parentBp, ChildBranchPointId = childBp,
                    // What the analysis walks the ship's line back by at a merge with two parents.
                    RouteRunManifest = pid != TugPid ? null : new RouteRunCargoManifest
                    {
                        TransportPartPersistentIds = new List<uint> { 1, 2 }
                    }
                };
                tree.Recordings[id] = r;
                return r;
            }
            void Branch(string id, BranchPointType type, double ut, uint target, string[] parents, string[] children)
            {
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = id, Type = type, UT = ut, TargetVesselPersistentId = target,
                    ParentRecordingIds = new List<string>(parents),
                    ChildRecordingIds = new List<string>(children)
                });
            }

            if (start == StartShape.LeavesDepotA)
            {
                tree.RootRecordingId = "flown";
                Add("flown", TugPid, 20.0, 60.0, null, "dockA");
                Add("stackA", DepotAPid, 60.0, LaunchUT, "dockA", "undockA").RouteConnectionWindows =
                    new List<RouteConnectionWindow> { Window("wA", 60.0, LaunchUT, 20, 21) };
                Add("stationA", DepotAPid, LaunchUT, LaunchUT + 60.0, "undockA", null);
                Branch("dockA", BranchPointType.Dock, 60.0, DepotAPid, new[] { "flown" }, new[] { "stackA" });
                Branch("undockA", BranchPointType.Undock, LaunchUT, 0, new[] { "stackA" }, new[] { "stationA", "launch" });
            }
            if (start == StartShape.DockedAtB)
                tree.RootRecordingId = "stack0";
            else
                Add("launch", TugPid, LaunchUT, FirstDockUT, tree.RootRecordingId == "launch" ? null : "undockA", "dock0");
            for (int k = 0; k < docks; k++)
            {
                string n = k.ToString();
                bool last = k == docks - 1;
                Recording stack = Add("stack" + n, stationLed[k] ? StationPid : TugPid, DockUT(k), UndockUT(k),
                    "dock" + n, "undock" + n);
                if (k == 0 && start == StartShape.DockedAtB)
                    stack.ParentBranchPointId = null;
                else
                {
                    stack.RouteConnectionWindows = new List<RouteConnectionWindow>
                        { Window("w" + n, DockUT(k), UndockUT(k), 10, 11, 12) };
                    Branch("dock" + n, BranchPointType.Dock, DockUT(k), StationPid,
                        k == 0 ? new[] { "launch" } : new[] { "tug" + (k - 1), "stationB" + (k - 1) },
                        new[] { "stack" + n });
                }
                string next = last ? "dockC" : "dock" + (k + 1);
                Add("stationB" + n, StationPid, UndockUT(k), DockUT(k + 1), "undock" + n, last ? null : next);
                Add("tug" + n, TugPid, UndockUT(k), DockUT(k + 1), "undock" + n, next);
                Branch("undock" + n, BranchPointType.Undock, UndockUT(k), 0, new[] { "stack" + n },
                    stationLed[k] ? new[] { "stationB" + n, "tug" + n } : new[] { "tug" + n, "stationB" + n });
            }
            double dockC = DockUT(docks);
            Add("stackC", TugPid, dockC, dockC + 100, "dockC", "undockC").RouteConnectionWindows =
                new List<RouteConnectionWindow> { Window("wC", dockC, dockC + 100, 30) };
            Add("tugC", TugPid, dockC + 100, dockC + 150, "undockC", null);
            Add("stationC", 3, dockC + 100, dockC + 150, "undockC", null);
            Branch("dockC", BranchPointType.Dock, dockC, 3, new[] { "tug" + (docks - 1) }, new[] { "stackC" });
            Branch("undockC", BranchPointType.Undock, dockC + 100, 0, new[] { "stackC" }, new[] { "tugC", "stationC" });
            return tree;
        }

        private static RouteConnectionWindow Window(string id, double dockUT, double undockUT, params uint[] stationParts)
        {
            return new RouteConnectionWindow
            {
                WindowId = id, DockUT = dockUT, UndockUT = undockUT,
                TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = new List<uint> { 1, 2 },
                EndpointPartPersistentIds = new List<uint>(stationParts)
            };
        }

        private static Route NewRoute(RecordingTree tree, double dockCUT, params double[] middleDockUTs)
        {
            RouteFixtureBuilder builder = new RouteFixtureBuilder()
                .WithId("route-" + tree.Id)
                .WithBackingMissionTreeId(tree.Id)
                .WithSchedule(3000.0, 3000.0)
                .WithLoopAnchorUT(LaunchUT);
            foreach (double ut in middleDockUTs)
                builder.WithStop(new RouteStop { RecordedDockUT = ut });
            builder.WithStop(new RouteStop { RecordedDockUT = dockCUT });
            Route route = builder.Build();
            route.RecordedDockUT = dockCUT;
            route.ExcludedIntervalKeys.UnionWith(RouteBackingMission.ComputeExcludedIntervalKeys(
                tree, dockCUT, tree.Recordings[tree.RootRecordingId].StartUT));
            return route;
        }

        // Every member of the route's loop with its window, and the unit and mission it is read from.
        private Dictionary<string, (double Start, double End)> LoopOf(
            Route route, RecordingTree tree, out GhostPlaybackLogic.LoopUnit unit, out Mission mission)
        {
            if (!RecordingStore.CommittedTrees.Contains(tree))
                RecordingStore.CommittedTrees.Add(tree);
            var committed = new List<Recording>(tree.Recordings.Values);
            mission = RouteBackingMission.BuildMission(route, currentUT: 100000.0);
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, new List<RecordingTree> { tree }, committed, AutoInterval, null,
                ParsekSettings.LandingBodyAlignmentMode, false, out unit),
                string.Join("\n", logLines.Skip(Math.Max(0, logLines.Count - 8))));
            var members = new Dictionary<string, (double, double)>();
            foreach (int i in unit.MemberIndices)
                members[committed[i].RecordingId] = (
                    unit.MemberStartUT(i, committed[i].StartUT), unit.MemberEndUT(i, committed[i].EndUT));
            return members;
        }

        // The ship is drawn once over the whole loop from firstTransport on, each piece whole.
        private static void AssertDraws(
            Dictionary<string, (double Start, double End)> members, Mission mission, IEnumerable<string> expected)
        {
            Assert.Equal(expected.OrderBy(s => s, StringComparer.Ordinal),
                members.Keys.OrderBy(s => s, StringComparer.Ordinal));
            foreach (string id in members.Keys.Where(k => k.StartsWith("stack", StringComparison.Ordinal)))
                Assert.Equal(new HashSet<uint> { 10, 11, 12 }, mission.RouteHiddenPartPidsByRecordingId[id]);
        }

        private static List<string> ShipPieces(int docks, bool fromLaunch, int fromTug = 0)
        {
            var ids = new List<string>();
            if (fromLaunch)
                ids.AddRange(new[] { "launch", "stack0" });
            for (int k = fromTug; k < docks; k++)
            {
                ids.Add("tug" + k);
                if (k + 1 < docks)
                    ids.Add("stack" + (k + 1));
            }
            return ids;
        }

        public static IEnumerable<object[]> Shapes()
        {
            foreach (bool a in new[] { true, false })
                foreach (bool b in new[] { true, false })
                {
                    yield return new object[] { new[] { a, b } };
                    foreach (bool c in new[] { true, false })
                        yield return new object[] { new[] { a, b, c } };
                }
        }

        // catches ROUTE-REDOCK-STATION-LEG-DRAWN: the station's leg between two docks is a member
        // of the loop, so it is drawn as a ghost over the real station. For two and three docks,
        // the stack keeping either vessel's identity at each, one stop or a kept middle stop.
        [Theory]
        [MemberData(nameof(Shapes))]
        public void Untrimmed_StationLegsBetweenItsDocksAreNotDrawn(bool[] stationLed)
        {
            int docks = stationLed.Length;
            foreach (bool keptMiddleStop in new[] { false, true })
            {
                RecordingTree tree = BuildTree("t-leg-" + keptMiddleStop, stationLed);
                Route route = keptMiddleStop
                    ? NewRoute(tree, DockUT(docks), FirstDockUT)
                    : NewRoute(tree, DockUT(docks));

                var members = LoopOf(route, tree, out GhostPlaybackLogic.LoopUnit unit, out Mission mission);

                AssertDraws(members, mission, ShipPieces(docks, fromLaunch: true));
                foreach (var kv in members)
                {
                    Assert.Equal(tree.Recordings[kv.Key].StartUT, kv.Value.Start, 6);
                    Assert.Equal(tree.Recordings[kv.Key].EndUT, kv.Value.End, 6);
                }
                Assert.Equal(LaunchUT, unit.SpanStartUT, 6);
                Assert.Equal(DockUT(docks), unit.SpanEndUT, 6);
            }
        }

        // The builder's own key set of a trimmed route: the end trim, and the start trim by kind.
        private static Route TrimmedRoute(RecordingTree tree, int docks, RouteStartKind kind, double startUT)
        {
            double dockC = DockUT(docks);
            Route route = NewRoute(tree, dockC);
            route.StartKind = kind;
            string unresolved;
            if (kind == RouteStartKind.Harvest)
            {
                route.SpanStartFloorUT = startUT;
                route.DockMemberRecordingId = "stackC";
                route.ExcludedIntervalKeys.UnionWith(RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                    tree, startUT, new List<string> { "stackC" }, dockC, out unresolved));
            }
            else
            {
                route.RecordedOriginUndockUT = startUT;
                route.ExcludedIntervalKeys.UnionWith(RouteBackingMission.ComputeOriginStartExcludedIntervalKeys(
                    tree, startUT, dockC, kind == RouteStartKind.Stop, out unresolved, out _));
            }
            Assert.Null(unresolved);
            HashSet<string> sources = RouteBackingMission.ComputeMemberRecordingIds(
                tree, dockC, tree.Recordings[tree.RootRecordingId].StartUT);
            sources.Add("stackC");
            foreach (string id in sources)
                route.SourceRefs.Add(new RouteSourceRef { RecordingId = id });
            return route;
        }

        // catches ROUTE-TRIM-REDOCK-STATION-LINE-CUT: a mining start before the first dock at B
        // cut the station's line from the first undock on, so nothing drew the ship in the later
        // docked stretches (nor, with the tug leading at a later undock, on to C).
        [Theory]
        [MemberData(nameof(Shapes))]
        public void MiningStart_ShipDrawnInEveryDockedStretch_StationInNone(bool[] stationLed)
        {
            int docks = stationLed.Length;
            RecordingTree tree = BuildTree("t-mine", stationLed);
            Route route = TrimmedRoute(tree, docks, RouteStartKind.Harvest, 150.0);

            var members = LoopOf(route, tree, out GhostPlaybackLogic.LoopUnit unit, out Mission mission);

            AssertDraws(members, mission, ShipPieces(docks, fromLaunch: true));
            Assert.Equal(150.0, unit.SpanStartUT, 6);
            Assert.Equal(DockUT(docks), unit.SpanEndUT, 6);
        }

        // The start undock is one of B's own, so B is the start depot and the ship docks back into
        // it (B, C and B again on the way): the same line, cut from the start undock on.
        [Theory]
        [MemberData(nameof(Shapes))]
        public void StopStart_AtTheStation_ShipDrawnInTheLaterStretches(bool[] stationLed)
        {
            int docks = stationLed.Length;
            RecordingTree tree = BuildTree("t-stop", stationLed);
            Route route = TrimmedRoute(tree, docks, RouteStartKind.Stop, UndockUT(0));

            var members = LoopOf(route, tree, out GhostPlaybackLogic.LoopUnit unit, out Mission mission);

            AssertDraws(members, mission, ShipPieces(docks, fromLaunch: false));
            Assert.Equal(UndockUT(0), unit.SpanStartUT, 6);
            Assert.Equal(DockUT(docks), unit.SpanEndUT, 6);
        }

        // A run that left depot A in orbit before it reached B (the transport is the peeled child of
        // that undock): the trimmed rule, on a route the player did not trim.
        [Theory]
        [MemberData(nameof(Shapes))]
        public void DepotStart_PeeledTransport_ShipDrawnInEveryDockedStretch(bool[] stationLed)
        {
            int docks = stationLed.Length;
            RecordingTree tree = BuildTree("t-depot", StartShape.LeavesDepotA, stationLed);
            Route route = TrimmedRoute(tree, docks, RouteStartKind.Default, LaunchUT);

            var members = LoopOf(route, tree, out GhostPlaybackLogic.LoopUnit unit, out Mission mission);

            AssertDraws(members, mission, ShipPieces(docks, fromLaunch: true));
            Assert.Equal(LaunchUT, unit.SpanStartUT, 6);
            Assert.Equal(DockUT(docks), unit.SpanEndUT, 6);
        }

        // The same run through the analysis and the builder: Ore loaded at A, two docks at B that
        // move nothing, delivered at C. Without the kept stretches the loop ended at the re-dock and
        // the route was refused origin-span-mismatch.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DepotStart_TwoEmptyDocksOnTheWay_RouteBuilds(bool secondStationLed)
        {
            RecordingTree tree = BuildTree("t-build", StartShape.LeavesDepotA, true, secondStationLed);
            void Cargo(string rec, uint pid, double aboardBefore, double aboardAfter)
            {
                RouteConnectionWindow w = tree.Recordings[rec].RouteConnectionWindows.Single();
                w.TransferTargetVesselPid = pid;
                w.EndpointAtDock = RouteTrimTests.Depot(pid);
                w.TransferEndpointSituation = 4;
                w.DockTransportResources = RouteTrimTests.R(("Ore", aboardBefore));
                w.UndockTransportResources = RouteTrimTests.R(("Ore", aboardAfter));
                w.DockEndpointResources = RouteTrimTests.R(("Ore", 40.0));
                w.UndockEndpointResources = RouteTrimTests.R(("Ore", 40.0 + aboardBefore - aboardAfter));
            }
            Cargo("stackA", DepotAPid, 0.0, 40.0);
            Cargo("stack0", StationPid, 40.0, 40.0);
            Cargo("stack1", StationPid, 40.0, 40.0);
            Cargo("stackC", 3, 40.0, 0.0);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, analysis.Status + " " + analysis.TrimRefusalReason);

            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(3000.0), Game.Modes.SANDBOX);

            Assert.True(built.Route != null, "reject " + built.RejectReason);
            Assert.Single(built.Route.Stops);
            Assert.Equal(LaunchUT, built.Route.RecordedOriginUndockUT, 6);
            RecordingStore.CommittedTrees.Add(tree);
            Assert.Empty(RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, built.Route));
            var members = LoopOf(built.Route, tree, out GhostPlaybackLogic.LoopUnit unit, out Mission mission);
            AssertDraws(members, mission, ShipPieces(2, fromLaunch: true));
            Assert.True(RouteLoopClock.IsDockUTInSpan(unit, DockUT(2)));
        }

        // catches: after a merged Re-Fly from the undock at B, the new attempt is in no child list of
        // the tree, so no child of that undock was the ship's and the station's leg was drawn again.
        [Theory]
        [InlineData((int)StartShape.Launch, true, true)]
        [InlineData((int)StartShape.Launch, false, true)]
        [InlineData((int)StartShape.Launch, true, false)]
        [InlineData((int)StartShape.Launch, false, false)]
        [InlineData((int)StartShape.LeavesDepotA, true, true)]
        [InlineData((int)StartShape.DockedAtB, true, true)]
        public void ReflownFromTheUndock_StationLegStaysHidden(int start, bool first, bool second)
        {
            RecordingTree tree = BuildTree("t-refly", (StartShape)start, first, second);
            BranchPoint undock = tree.BranchPoints.Find(bp => bp.Id == "undock0");
            undock.ChildRecordingIds[undock.ChildRecordingIds.IndexOf("tug0")] = "old-tug0";
            tree.Recordings["old-tug0"] = new Recording
            {
                RecordingId = "old-tug0", TreeId = tree.Id, VesselName = "Tug", VesselPersistentId = TugPid,
                ExplicitStartUT = UndockUT(0), ExplicitEndUT = UndockUT(0) + 40.0,
                ParentBranchPointId = "undock0", TerminalStateValue = TerminalState.Destroyed
            };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>
                {
                    new RecordingSupersedeRelation
                        { RelationId = "r", OldRecordingId = "old-tug0", NewRecordingId = "tug0", UT = UndockUT(0) }
                }
            });

            RouteIntermediateStopRender render = RouteBackingMission.ComputeIntermediateStopRender(
                tree, new List<RouteStop> { new RouteStop { RecordedDockUT = DockUT(2) } }, "r",
                (StartShape)start == StartShape.DockedAtB ? new[] { DockUT(1) } : new[] { DockUT(0), DockUT(1) },
                null, (StartShape)start == StartShape.DockedAtB ? RouteTrimTests.Depot(StationPid) : (RouteEndpoint?)null);

            Assert.Equal(new[] { "stationB0" }, render.HiddenLegRecordingIds.OrderBy(s => s, StringComparer.Ordinal));
            Assert.DoesNotContain("old-tug0", render.StationLegRecordingIds);
        }

        // catches: a route saved by a build from before the docked stretches were kept read as one
        // built under the plain start rule (both cut the later stretches at B, the peeled rule now
        // keeps them), which would cut the ship's own leg out of its loop on load. Its stored keys
        // stay, nothing is added to them and it draws what it drew.
        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public void DepotStart_RouteSavedBeforeTheStretchesWereKept_KeepsItsLoop(bool first, bool second)
        {
            RecordingTree tree = BuildTree("t-saved", StartShape.LeavesDepotA, first, second);
            Route route = TrimmedRoute(tree, 2, RouteStartKind.Default, LaunchUT);
            var stretches = new[] { "launch/seg1@dock1", "launch/seg2" };
            Assert.DoesNotContain("launch/seg1@dock1", route.ExcludedIntervalKeys);
            route.ExcludedIntervalKeys.UnionWith(stretches);
            RecordingStore.CommittedTrees.Add(tree);

            Assert.Empty(RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route));
            var members = LoopOf(route, tree, out _, out _);

            Assert.Contains("launch", members.Keys);
            Assert.Contains("tug0", members.Keys);
            Assert.DoesNotContain("stationB0", members.Keys);
            Assert.DoesNotContain("stationA", members.Keys);
        }

        // The flight starts docked at B, comes back to it and flies to C: B is the origin and no
        // stop, so its leg from the first undock to the re-dock is read from the origin.
        [Theory]
        [InlineData(true, true)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void StartsDockedAtTheStation_ItsLegUpToTheRedockIsNotDrawn(bool first, bool second)
        {
            RecordingTree tree = BuildTree("t-docked", StartShape.DockedAtB, first, second);
            Route route = NewRoute(tree, DockUT(2), DockUT(1));
            route.Origin = new RouteEndpoint { VesselPersistentId = StationPid, BodyName = "Kerbin" };
            route.ExcludedIntervalKeys.UnionWith(RouteBackingMission.ComputeDepotLegExcludedIntervalKeys(
                tree, DockUT(2), route.ExcludedIntervalKeys));

            var members = LoopOf(route, tree, out GhostPlaybackLogic.LoopUnit unit, out _);

            Assert.Equal(new[] { "stack0", "stack1", "tug0", "tug1" },
                members.Keys.OrderBy(s => s, StringComparer.Ordinal));
            Assert.Equal(DockUT(2), unit.SpanEndUT, 6);
        }

        // The mirror: the ship leaves its own lander (no stop and not the origin) and docks with it
        // again. The lander is not anywhere in the world while the loop runs, so it stays drawn.
        [Fact]
        public void OwnLanderUndockedAndPickedUpAgain_StaysDrawn()
        {
            RecordingTree tree = BuildTree("t-lander", StartShape.DockedAtB, false, true);
            Route route = NewRoute(tree, DockUT(2));
            route.IsKscOrigin = true;
            tree.Recordings["stack1"].RouteConnectionWindows = null;

            var members = LoopOf(route, tree, out _, out Mission mission);

            Assert.Contains("stationB0", members.Keys);
            Assert.Null(mission.RouteHiddenRecordingIds);
        }

        // catches: the Watch button offering the hidden leg, and a changed set keeping the cached
        // unit; a mission that hides nothing keeps its signature.
        [Fact]
        public void HiddenLeg_IsNoWatchTarget_AndIsInTheUnitSignature()
        {
            RecordingTree tree = BuildTree("t-watch", true, true);
            LoopOf(NewRoute(tree, DockUT(2)), tree, out _, out Mission mission);
            Assert.Equal(new[] { "stationB0" }, mission.RouteHiddenRecordingIds);
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender:")
                && l.Contains("hiddenStationLegs=1 [stationB0]"));
            var committed = new List<Recording>(tree.Recordings.Values);

            MissionStructure structure = MissionStructureBuilder.Build(tree);
            var windows = MissionsWindowUI.ComputeRouteWatchMemberWindows(mission,
                MissionThroughLineBuilder.Build(structure), MissionCompositionBuilder.Build(structure), committed, null);
            Assert.DoesNotContain(committed.FindIndex(r => r.RecordingId == "stationB0"), windows.Keys);
            Assert.Contains(committed.FindIndex(r => r.RecordingId == "stack1"), windows.Keys);

            string Sign() => MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { mission }, new[] { tree }, committed, AutoInterval);
            string hidden = Sign();
            Assert.Contains("HR:stationB0|", hidden);
            mission.RouteHiddenRecordingIds = new HashSet<string>();
            Assert.Equal(hidden.Replace("HR:stationB0|", string.Empty), Sign());
            mission.RouteHiddenRecordingIds = null;
            Assert.Equal(hidden.Replace("HR:stationB0|", string.Empty), Sign());
        }

        // The recorded flight: the tug docks at Station A, undocks, docks at A again and flies on to
        // Station B (Station A leads every stack). The loop holds one ghost of the ship at each
        // instant and never Station A alone.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RecordedRedock_ShipDrawnThroughout_StationNever(bool miningStart)
        {
            RecordingTree tree = Assert.Single(
                StructureListBdockFixtureTests.LoadFixtureTrees("bdock-origin-redock-recorded", -1));
            string Id(string prefix) => tree.Recordings.Keys.Single(k => k.StartsWith(prefix, StringComparison.Ordinal));
            double dockB = tree.Recordings[Id("d1a9fec7")].StartUT;
            Route route = NewRoute(tree, dockB);
            if (miningStart)
            {
                // What the analysis reads the tug's leg by past the two-parent re-dock; the
                // fixture's legs do not carry it.
                List<uint> tug = tree.Recordings[Id("d1a9fec7")].RouteConnectionWindows.Single().TransportPartPersistentIds;
                foreach (string leg in new[] { "018b5577", "3bec2569" })
                    tree.Recordings[Id(leg)].RouteRunManifest = new RouteRunCargoManifest
                    {
                        TransportPartPersistentIds = new List<uint>(tug)
                    };
                route.StartKind = RouteStartKind.Harvest;
                route.SpanStartFloorUT = 400.0;
                route.ExcludedIntervalKeys.UnionWith(RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                    tree, 400.0, new List<string> { Id("d1a9fec7") }, dockB, out string unresolved));
                Assert.Null(unresolved);
            }

            var members = LoopOf(route, tree, out GhostPlaybackLogic.LoopUnit unit, out Mission mission);

            Assert.Equal(
                new[] { "19d313a6", "2461311d", "018b5577", "64fbc7b2", "3bec2569" }.Select(Id).OrderBy(s => s, StringComparer.Ordinal),
                members.Keys.OrderBy(s => s, StringComparer.Ordinal));
            Assert.True(RouteLoopClock.IsDockUTInSpan(unit, dockB), "span end " + unit.SpanEndUT);
            Assert.True(mission.RouteHiddenPartPidsByRecordingId.ContainsKey(Id("2461311d")));
            Assert.True(mission.RouteHiddenPartPidsByRecordingId.ContainsKey(Id("64fbc7b2")));
        }
    }
}
