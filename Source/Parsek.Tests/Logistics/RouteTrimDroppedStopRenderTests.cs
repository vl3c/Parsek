using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The docked stretch at a stop a route trim dropped (todo ROUTE-LOOP-TRIM): the
    /// provenance clamp leaves nothing to load or deliver there, so the stop is not one of
    /// the route's stops, but the transport still docks there in the recording. Its docked
    /// stretch draws the transport alone, through the same part mask as a kept middle stop
    /// (PR #3177, <see cref="RouteBackingMission.ComputeIntermediateStopRender"/>). Default
    /// routes and kept stops render exactly as before.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTrimDroppedStopRenderTests : IDisposable
    {
        private const double AutoInterval = 30.0;
        private readonly List<string> logLines = new List<string>();

        public RouteTrimDroppedStopRenderTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        // Every window of the fixture names its parts: transport {1, 2}; depot B {40, 41},
        // depot A {50, 51} (its endpoint set also lists the transport part 2), depot C {60, 61}.
        private static void NameParts(RecordingTree tree)
        {
            SetParts(tree, "dockedB", new List<uint> { 40, 41 });
            SetParts(tree, "dockedA", new List<uint> { 50, 51, 2 });
            if (tree.Recordings.ContainsKey("dockedC"))
                SetParts(tree, "dockedC", new List<uint> { 60, 61 });
        }

        private static void SetParts(RecordingTree tree, string recordingId, List<uint> endpoint)
        {
            RouteConnectionWindow w = tree.Recordings[recordingId].RouteConnectionWindows[0];
            w.TransportPartPersistentIds = new List<uint> { 1, 2 };
            w.EndpointPartPersistentIds = endpoint;
        }

        private static RecordingTree DroppedMiddleStopTree()
        {
            RecordingTree tree = RouteTrimTests.BuildDroppedMiddleStopTree();
            NameParts(tree);
            return tree;
        }

        private static Mission BuildBackingMission(RecordingTree tree, Route route)
        {
            RecordingStore.CommittedTrees.Add(tree);
            return RouteBackingMission.BuildMission(route, currentUT: 100000.0);
        }

        // catches: a stop the clamp dropped keeping the depot's parts on the transport's
        // ghost during its docked stretch (the #3177 mask read only the kept stops).
        [Fact]
        public void StopStart_ClampDroppedMiddleStop_DockedStretchHidesItsDepotParts()
        {
            RecordingTree tree = DroppedMiddleStopTree();
            Route route = RouteTrimTests.BuildStop(tree, interval: 3000.0).Route;
            Assert.NotNull(route);
            Assert.Single(route.Stops);

            Mission mission = BuildBackingMission(tree, route);

            Assert.NotNull(mission.RouteHiddenPartPidsByRecordingId);
            Assert.Equal(new HashSet<uint> { 50, 51 }, mission.RouteHiddenPartPidsByRecordingId["dockedA"]);
            Assert.False(mission.RouteHiddenPartPidsByRecordingId.ContainsKey("dockedB"),
                "the start stop's docked stretch is before the loop");
            Assert.False(mission.RouteHiddenPartPidsByRecordingId.ContainsKey("dockedC"),
                "the last stop is never masked");
            Assert.Single(mission.RouteHiddenPartPidsByRecordingId);
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender:")
                && l.Contains("droppedStop=0 dockUT=2500 ") && l.Contains("hiddenStationParts=2"));
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender:")
                && l.Contains("middleStops=0 droppedStops=1 resolved=1 unresolved=0"));
            Assert.Contains(logLines, l => l.Contains("BuildMission: id=") && l.Contains("hiddenPartRecordings=1 "));
        }

        // catches: the mask lost between BuildMission and the loop unit (the dropped stop's
        // docked member drawing the depot).
        [Fact]
        public void StopStart_ClampDroppedMiddleStop_LoopUnitMasksTheDockedMember()
        {
            RecordingTree tree = DroppedMiddleStopTree();
            Route route = RouteTrimTests.BuildStop(tree, interval: 3000.0).Route;
            Assert.NotNull(route);
            Mission mission = BuildBackingMission(tree, route);
            var committed = new List<Recording>(tree.Recordings.Values);
            int idxDockedA = committed.FindIndex(r => r.RecordingId == "dockedA");
            int idxTransit = committed.FindIndex(r => r.RecordingId == "transit");

            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { tree }, committed, AutoInterval);

            Assert.True(set.IsMember(idxDockedA), "the dropped stop's docked stretch still draws (transport only)");
            Assert.True(set.TryGetUnitForMember(idxDockedA, out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(unit.TryGetMemberHiddenPartPids(idxDockedA, out HashSet<uint> pids));
            Assert.Equal(new HashSet<uint> { 50, 51 }, pids);
            Assert.False(unit.TryGetMemberHiddenPartPids(idxTransit, out _));
        }

        // catches: a mining start's dropped stop (nothing mined is delivered there) keeping
        // the depot's parts on the docked transport.
        [Fact]
        public void HarvestStart_DroppedMiddleStop_DockedStretchHidesItsDepotParts()
        {
            RecordingTree tree = DroppedMiddleStopTree();
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "h-drill", StartUT = 1600.0, EndUT = 2000.0,
                    StartTransportResources = Amounts(("Ore", 40.0), ("ElectricCharge", 50.0)),
                    EndTransportResources = Amounts(("Ore", 70.0), ("ElectricCharge", 20.0)),
                    BodyName = "Mun", Latitude = 4.0, Longitude = 5.0, Altitude = 6.0, SituationAtOpen = 1
                }
            };
            var mining = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic, mining);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} {analysis.TrimRefusalReason}");
            Assert.Equal("w-c", Assert.Single(analysis.Stops).ConnectionWindow.WindowId);
            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(100000.0), Game.Modes.SANDBOX, trim: mining);
            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            Route route = outcome.Route;
            Assert.Equal(RouteStartKind.Harvest, route.StartKind);
            Assert.Equal(1600.0, route.SpanStartFloorUT);

            Mission mission = BuildBackingMission(tree, route);

            Assert.NotNull(mission.RouteHiddenPartPidsByRecordingId);
            Assert.Equal(new HashSet<uint> { 50, 51 }, mission.RouteHiddenPartPidsByRecordingId["dockedA"]);
            Assert.Single(mission.RouteHiddenPartPidsByRecordingId);
        }

        private static Dictionary<string, ResourceAmount> Amounts(params (string name, double amount)[] entries)
        {
            var d = new Dictionary<string, ResourceAmount>();
            foreach (var e in entries)
                d[e.name] = new ResourceAmount { amount = e.amount, maxAmount = 1000.0 };
            return d;
        }

        // catches: a kept middle stop rendered differently (masked twice, logged as dropped)
        // once dropped stops are read on a trimmed start.
        [Fact]
        public void StopStart_KeptMiddleStop_RendersAsBefore()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(thirdStop: true);
            NameParts(tree);
            Route route = RouteTrimTests.BuildStop(tree, interval: 3000.0).Route;
            Assert.NotNull(route);
            Assert.Equal(2, route.Stops.Count);

            Assert.Empty(RouteBackingMission.CollectDroppedStopDockUTs(
                tree, route.Stops, RouteBackingMission.TrimmedLoopStartUT(route)));
            RouteIntermediateStopRender plain =
                RouteBackingMission.ComputeIntermediateStopRender(tree, route.Stops, route.Id);
            logLines.Clear();
            Mission mission = BuildBackingMission(tree, route);

            Assert.Equal(new HashSet<uint> { 50, 51 }, mission.RouteHiddenPartPidsByRecordingId["dockedA"]);
            Assert.Equal(plain.HiddenPartPidsByRecordingId.Keys, mission.RouteHiddenPartPidsByRecordingId.Keys);
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender:") && l.Contains(" stop=0 dockUT=2500 "));
            Assert.DoesNotContain(logLines, l => l.Contains("IntermediateStopRender:") && l.Contains("droppedStop"));
        }

        // catches: an end trim's windows after the end (outside the loop) read as dropped
        // stops, masking a dock the loop never reaches.
        [Fact]
        public void StopStartWithEnd_WindowsAfterTheEnd_AreNotDroppedStops()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(thirdStop: true);
            NameParts(tree);
            var choice = new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = "w-b" },
                EndWindowId = "w-a"
            };
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Diagnostic, choice);
            Assert.True(analysis.IsEligible, $"got {analysis.Status} {analysis.TrimRefusalReason}");
            Route route = RouteBuilder.BuildRoute(analysis, tree, RouteTrimTests.Inputs(3000.0),
                Game.Modes.SANDBOX, trim: choice).Route;
            Assert.NotNull(route);
            Assert.Single(route.Stops);
            Assert.Equal("w-a", route.EndWindowId);
            Assert.Equal(RouteTrimTests.DeliveryDockUT, route.RecordedDockUT);

            var lastAtA = new List<RouteStop> { new RouteStop { RecordedDockUT = route.RecordedDockUT } };
            Assert.Empty(RouteBackingMission.CollectDroppedStopDockUTs(
                tree, lastAtA, RouteBackingMission.TrimmedLoopStartUT(route)));
            Mission mission = BuildBackingMission(tree, route);

            Assert.Null(mission.RouteHiddenPartPidsByRecordingId);
            Assert.DoesNotContain(logLines, l => l.Contains("IntermediateStopRender:") && l.Contains("droppedStop"));
        }

        // catches: the dropped-stop read reaching a Default route (its single-stop render,
        // the mask and the log lines must stay what #3177 shipped).
        [Fact]
        public void DefaultRoute_SameTree_NoDroppedStopsRead()
        {
            RecordingTree tree = DroppedMiddleStopTree();
            Route route = RouteTrimTests.BuildStop(tree, interval: 3000.0).Route;
            Assert.NotNull(route);
            route.StartKind = RouteStartKind.Default;
            route.StartWindowId = null;

            Assert.True(double.IsNaN(RouteBackingMission.TrimmedLoopStartUT(route)));
            Mission mission = BuildBackingMission(tree, route);

            Assert.Null(mission.RouteHiddenPartPidsByRecordingId);
            Assert.DoesNotContain(logLines, l => l.Contains("IntermediateStopRender:"));
            Assert.Contains(logLines, l => l.Contains("BuildMission: id=")
                && l.Contains(" stationLegKeys=0 hiddenPartRecordings=0 originStation="));
        }

        // catches: an empty dropped list changing a Default multi-stop render or its lines
        // (the RVR-22 pins read them).
        [Fact]
        public void DefaultMultiStop_EmptyDroppedList_ByteIdenticalRenderAndLog()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(thirdStop: true);
            NameParts(tree);
            var stops = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = 1000.0 },
                new RouteStop { RecordedDockUT = RouteTrimTests.DeliveryDockUT },
                new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT }
            };

            RouteIntermediateStopRender a = RouteBackingMission.ComputeIntermediateStopRender(tree, stops, "r-d");
            var linesA = new List<string>(logLines);
            logLines.Clear();
            RouteIntermediateStopRender b = RouteBackingMission.ComputeIntermediateStopRender(
                tree, stops, "r-d", new List<double>());
            var linesB = new List<string>(logLines);

            Assert.Equal(linesA, linesB);
            Assert.Equal(a.ExcludedIntervalKeys, b.ExcludedIntervalKeys);
            Assert.Equal(a.StationLegRecordingIds, b.StationLegRecordingIds);
            Assert.Equal(a.HiddenPartPidsByRecordingId.Keys, b.HiddenPartPidsByRecordingId.Keys);
            Assert.Equal(new HashSet<uint> { 40, 41 }, a.HiddenPartPidsByRecordingId["dockedB"]);
            Assert.Equal(new HashSet<uint> { 50, 51 }, a.HiddenPartPidsByRecordingId["dockedA"]);
            Assert.Contains(linesA, l => l.Contains("middleStops=2 resolved=2 unresolved=0 stationLegRecordings="));
            Assert.DoesNotContain(linesA, l => l.Contains("droppedStop"));
        }

        // catches: the start window (docked before the loop starts), a kept stop or the
        // last stop collected as a dropped stop, or one dock collected twice.
        [Fact]
        public void CollectDroppedStopDockUTs_OnlyDocksBetweenTheStartAndTheLastStop()
        {
            RecordingTree tree = DroppedMiddleStopTree();
            var lastOnly = new List<RouteStop> { new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT } };

            Assert.Equal(new List<double> { RouteTrimTests.DeliveryDockUT },
                RouteBackingMission.CollectDroppedStopDockUTs(tree, lastOnly, RouteTrimTests.StartUndockUT));
            Assert.Equal(new List<double> { 1000.0, RouteTrimTests.DeliveryDockUT },
                RouteBackingMission.CollectDroppedStopDockUTs(tree, lastOnly, 500.0));
            var keptA = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = RouteTrimTests.DeliveryDockUT },
                new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT }
            };
            Assert.Empty(RouteBackingMission.CollectDroppedStopDockUTs(tree, keptA, RouteTrimTests.StartUndockUT));
            Assert.Empty(RouteBackingMission.CollectDroppedStopDockUTs(tree, lastOnly, double.NaN));
        }

        // catches: a claw grab between the start and the last stop read as a dropped stop,
        // hiding the grabbed object (an asteroid being drilled) on a trimmed route's ghost
        // while the Default route on the same tree still draws it.
        [Fact]
        public void CollectDroppedStopDockUTs_SkipsAClawGrab()
        {
            RecordingTree tree = DroppedMiddleStopTree();
            tree.Recordings["dockedA"].RouteConnectionWindows[0].TransferKind = RouteConnectionKind.Grapple;
            var lastOnly = new List<RouteStop> { new RouteStop { RecordedDockUT = RouteTrimTests.ThirdDockUT } };

            Assert.Empty(RouteBackingMission.CollectDroppedStopDockUTs(tree, lastOnly, RouteTrimTests.StartUndockUT));
        }
    }
}
