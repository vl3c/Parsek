using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The middle-stop render of a multi-stop supply route (owner request 2026-12-12,
    /// todo ROUTE-MIDDLE-STOP-STATION-GHOST): the docked stretch at a middle stop draws only
    /// the transporter (the station's parts are masked on its loop ghost), and the station's
    /// own leg after the transporter undocks is not a loop member (it would leave a ghost of
    /// the station parked on the real one).
    /// </summary>
    [Collection("Sequential")]
    public class RouteIntermediateStopRenderTests : IDisposable
    {
        private const double AutoInterval = 30.0;
        private readonly List<string> logLines = new List<string>();

        public RouteIntermediateStopRenderTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        private static Recording Leg(string id, string chainId, int chainIndex,
            double start, double end, string vessel)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = vessel,
                ChainId = chainId,
                ChainIndex = chainIndex,
                ChainBranch = 0,
                IsDebris = false,
                ExplicitStartUT = start,
                ExplicitEndUT = end
            };
        }

        private static BranchPoint BP(string id, BranchPointType type,
            string[] parents, string[] children, double ut)
        {
            return new BranchPoint
            {
                Id = id,
                Type = type,
                UT = ut,
                SplitCause = type == BranchPointType.Undock ? "UNDOCK" : null,
                ParentRecordingIds = new List<string>(parents),
                ChildRecordingIds = new List<string>(children)
            };
        }

        // The shape of the play-test route (Fuel Transporter 2): the transporter launches,
        // docks at a station that is not part of this tree (Fuel Rover 1), picks up fuel,
        // undocks (the station's own short leg is the undock's second child), flies on and
        // docks at the destination (the LAST stop).
        //   launch   C0/0 [1000..1500]  transporter solo
        //   dockedA  C0/1 [1500..1600]  docked to the station; window transport {1,2},
        //                                endpoint {10,11,12}
        //   midA2B   C0/2 [1600..2500]  transporter after undock, flies to the destination
        //   stationA C1/0 [1600..1611]  the station's own leg after the undock
        //   dockedB  C0/3 [2500..3000]  docked at the destination (route span ends at 2500)
        private static RecordingTree BuildTwoStopTree(string treeId, bool withWindow = true)
        {
            var launch = Leg("launch", "C0", 0, 1000, 1500, "Transporter");
            var dockedA = Leg("dockedA", "C0", 1, 1500, 1600, "Transporter");
            var midA2B = Leg("midA2B", "C0", 2, 1600, 2500, "Transporter");
            var stationA = Leg("stationA", "C1", 0, 1600, 1611, "Station");
            var dockedB = Leg("dockedB", "C0", 3, 2500, 3000, "Transporter");
            if (withWindow)
            {
                dockedA.RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "w-a",
                        DockUT = 1500,
                        UndockUT = 1600,
                        TransportPartPersistentIds = new List<uint> { 1, 2 },
                        EndpointPartPersistentIds = new List<uint> { 10, 11, 12 }
                    }
                };
            }
            var tree = new RecordingTree { Id = treeId, RootRecordingId = "launch" };
            foreach (var r in new[] { launch, dockedA, midA2B, stationA, dockedB })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(BP("dockA-bp", BranchPointType.Dock,
                new[] { "launch" }, new[] { "dockedA" }, 1500));
            tree.BranchPoints.Add(BP("undockA-bp", BranchPointType.Undock,
                new[] { "dockedA" }, new[] { "midA2B", "stationA" }, 1600));
            tree.BranchPoints.Add(BP("dockB-bp", BranchPointType.Dock,
                new[] { "midA2B" }, new[] { "dockedB" }, 2500));
            return tree;
        }

        private static List<RouteStop> TwoStops()
        {
            return new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = 1500 },
                new RouteStop { RecordedDockUT = 2500 }
            };
        }

        // catches: the station's own leg after the middle-stop undock staying a route loop
        // member (the leftover station ghost of the play test).
        [Fact]
        public void Compute_TwoStopTree_StationLegExcludedAndDockedStretchMasksStationParts()
        {
            RecordingTree tree = BuildTwoStopTree("t-two");

            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, TwoStops(), "r-two");

            Assert.Contains("stationA", render.StationLegRecordingIds);
            Assert.DoesNotContain("midA2B", render.StationLegRecordingIds);
            Assert.DoesNotContain("launch", render.StationLegRecordingIds);
            Assert.NotEmpty(render.ExcludedIntervalKeys);

            Assert.True(render.HiddenPartPidsByRecordingId.TryGetValue("dockedA", out HashSet<uint> pids));
            Assert.Equal(new HashSet<uint> { 10, 11, 12 }, pids);
            Assert.False(render.HiddenPartPidsByRecordingId.ContainsKey("launch"));
            Assert.False(render.HiddenPartPidsByRecordingId.ContainsKey("midA2B"));
            Assert.False(render.HiddenPartPidsByRecordingId.ContainsKey("dockedB"));
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender:") && l.Contains("stationLegs=1"));
        }

        [Fact]
        public void Compute_EndpointSetIncludesTransportParts_TransportPartsNeverHidden()
        {
            RecordingTree tree = BuildTwoStopTree("t-overlap");
            tree.Recordings["dockedA"].RouteConnectionWindows[0].EndpointPartPersistentIds =
                new List<uint> { 2, 10, 11 };

            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, TwoStops(), "r-overlap");

            Assert.Equal(new HashSet<uint> { 10, 11 }, render.HiddenPartPidsByRecordingId["dockedA"]);
        }

        [Fact]
        public void Compute_NoConnectionWindow_StationLegStillExcludedNothingMasked()
        {
            RecordingTree tree = BuildTwoStopTree("t-nowin", withWindow: false);

            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, TwoStops(), "r-nowin");

            Assert.Contains("stationA", render.StationLegRecordingIds);
            Assert.Empty(render.HiddenPartPidsByRecordingId);
        }

        [Fact]
        public void Compute_SingleStopRoute_TrimsNothing()
        {
            RecordingTree tree = BuildTwoStopTree("t-single");
            var stops = new List<RouteStop> { new RouteStop { RecordedDockUT = 2500 } };

            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, stops, "r-single");

            Assert.Empty(render.StationLegRecordingIds);
            Assert.Empty(render.ExcludedIntervalKeys);
            Assert.Empty(render.HiddenPartPidsByRecordingId);
        }

        [Fact]
        public void Compute_MiddleStopDockUTNotInTree_StopDrawnAsRecorded()
        {
            RecordingTree tree = BuildTwoStopTree("t-miss");
            var stops = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = 1400 },
                new RouteStop { RecordedDockUT = 2500 }
            };

            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, stops, "r-miss");

            Assert.Empty(render.StationLegRecordingIds);
            Assert.Empty(render.HiddenPartPidsByRecordingId);
            Assert.Contains(logLines, l => l.Contains("IntermediateStopRender:") && l.Contains("unresolved=1"));
        }

        // catches: the docked stretch split into two chain segments (a mid-dock chain cut)
        // masking only its first segment.
        [Fact]
        public void Compute_DockedStretchSplitByChain_MasksEverySegment()
        {
            RecordingTree tree = BuildTwoStopTree("t-chain");
            // Insert a second docked segment C0/2 between dockedA and the undock; shift the rest.
            tree.Recordings["midA2B"].ChainIndex = 3;
            tree.Recordings["dockedB"].ChainIndex = 4;
            tree.Recordings["dockedA"].ExplicitEndUT = 1550;
            tree.Recordings["dockedA2"] = Leg("dockedA2", "C0", 2, 1550, 1600, "Transporter");
            BranchPoint undock = tree.BranchPoints.Find(b => b.Id == "undockA-bp");
            undock.ParentRecordingIds = new List<string> { "dockedA2" };

            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, TwoStops(), "r-chain");

            Assert.True(render.HiddenPartPidsByRecordingId.ContainsKey("dockedA"));
            Assert.True(render.HiddenPartPidsByRecordingId.ContainsKey("dockedA2"));
            Assert.Contains("stationA", render.StationLegRecordingIds);
        }

        // catches: the station leg or the mask lost between BuildMission and the locked loop
        // unit builder (the leg still a member, or no mask on the docked member's unit).
        [Fact]
        public void BuildMission_ThroughLoopUnitBuild_StationLegNotMemberAndDockedMemberMasked()
        {
            const string treeId = "t-unit";
            RecordingTree tree = BuildTwoStopTree(treeId);
            RecordingStore.CommittedTrees.Add(tree);
            var committed = new List<Recording>(tree.Recordings.Values);
            int idxLaunch = committed.FindIndex(r => r.RecordingId == "launch");
            int idxDockedA = committed.FindIndex(r => r.RecordingId == "dockedA");
            int idxMid = committed.FindIndex(r => r.RecordingId == "midA2B");
            int idxStation = committed.FindIndex(r => r.RecordingId == "stationA");

            var builder = new RouteFixtureBuilder()
                .WithId("route-two-stop")
                .WithName("Two Stop Route")
                .WithBackingMissionTreeId(treeId)
                .WithSchedule(1500.0, 1500.0)
                .WithLoopAnchorUT(1000.0);
            foreach (RouteStop stop in TwoStops())
                builder.WithStop(stop);
            Route route = builder.Build();
            foreach (string key in RouteBackingMission.ComputeExcludedIntervalKeys(
                         tree, segmentEndUT: 2500.0, launchUT: 1000.0))
                route.ExcludedIntervalKeys.Add(key);

            Mission mission = RouteBackingMission.BuildMission(route, currentUT: 100000.0);
            Assert.NotNull(mission.RouteHiddenPartPidsByRecordingId);

            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { tree }, committed, AutoInterval);

            Assert.Equal(1, set.Count);
            Assert.True(set.IsMember(idxLaunch), "launch must be a member");
            Assert.True(set.IsMember(idxDockedA), "the docked stretch still draws (transporter only)");
            Assert.True(set.IsMember(idxMid), "the transporter after the undock must be a member");
            Assert.False(set.IsMember(idxStation), "the station's own leg after the undock must not draw");

            Assert.True(set.TryGetUnitForMember(idxDockedA, out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(unit.TryGetMemberHiddenPartPids(idxDockedA, out HashSet<uint> pids));
            Assert.Equal(new HashSet<uint> { 10, 11, 12 }, pids);
            Assert.False(unit.TryGetMemberHiddenPartPids(idxLaunch, out _));
            Assert.False(unit.TryGetMemberHiddenPartPids(idxMid, out _));
        }

        // The play-test / rover-relay-c shape: the docked recording carries the STATION's
        // identity (KSP keeps the dominant vessel), so the station's leg after the undock
        // continues the docked recording's through-line instead of heading its own, and the
        // transporter's continuation is the new line. No chain ids, branch points by id.
        //   launchC  C [111..155]   -> dock (stop 0)
        //   dockedB  B [155..212]   window transport {1,2}, endpoint {10,11,12}
        //   stationB B [212.5..227] (undock child, the station's own leg)
        //   transC   C [212..274]   (undock child, flies on) -> dock (last stop)
        //   dockedA  C [274..335]   -> terminal undock: tailC (C) and stationA (A)
        private static RecordingTree BuildDominantStationTree(string treeId)
        {
            Recording R(string id, string vessel, uint pid, double start, double end, string parentBp, string childBp)
            {
                return new Recording
                {
                    RecordingId = id, VesselName = vessel, VesselPersistentId = pid,
                    ExplicitStartUT = start, ExplicitEndUT = end,
                    ParentBranchPointId = parentBp, ChildBranchPointId = childBp
                };
            }
            var launchC = R("launchC", "C", 1, 111, 155, null, "bp-dock0");
            var dockedB = R("dockedB", "B", 2, 155, 212, "bp-dock0", "bp-undock0");
            var stationB = R("stationB", "B", 2, 212.5, 227, "bp-undock0", null);
            var transC = R("transC", "C", 1, 212, 274, "bp-undock0", "bp-dock1");
            var dockedA = R("dockedA", "C", 1, 274, 335, "bp-dock1", "bp-undock1");
            var tailC = R("tailC", "C", 1, 335, 350, "bp-undock1", null);
            var stationA = R("stationA", "A", 3, 335.5, 340, "bp-undock1", null);
            dockedB.RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                new RouteConnectionWindow
                {
                    WindowId = "w0", DockUT = 155, UndockUT = 212,
                    TransportPartPersistentIds = new List<uint> { 1, 2 },
                    EndpointPartPersistentIds = new List<uint> { 10, 11, 12 }
                }
            };
            var tree = new RecordingTree { Id = treeId, RootRecordingId = "launchC" };
            foreach (var r in new[] { launchC, dockedB, stationB, transC, dockedA, tailC, stationA })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(BP("bp-dock0", BranchPointType.Dock, new[] { "launchC" }, new[] { "dockedB" }, 155));
            tree.BranchPoints.Add(BP("bp-undock0", BranchPointType.Undock, new[] { "dockedB" }, new[] { "stationB", "transC" }, 212));
            tree.BranchPoints.Add(BP("bp-dock1", BranchPointType.Dock, new[] { "transC" }, new[] { "dockedA" }, 274));
            tree.BranchPoints.Add(BP("bp-undock1", BranchPointType.Undock, new[] { "dockedA" }, new[] { "tailC", "stationA" }, 335));
            return tree;
        }

        // catches: the station-leg exclusion keyed on interval key names, which misses the leg
        // when it continues the docked recording's line as a "/segN" interval (RVR-22 flight
        // 2026-12-12_1611 logged stationLegs=1 but stationLegKeys=0 on rover-relay-c).
        [Fact]
        public void BuildMission_StationIdentityDockedRecording_StationLegStillNotMember()
        {
            const string treeId = "t-dominant";
            RecordingTree tree = BuildDominantStationTree(treeId);
            RecordingStore.CommittedTrees.Add(tree);
            var committed = new List<Recording>(tree.Recordings.Values);
            int idxDockedB = committed.FindIndex(r => r.RecordingId == "dockedB");
            int idxStation = committed.FindIndex(r => r.RecordingId == "stationB");
            int idxTrans = committed.FindIndex(r => r.RecordingId == "transC");
            var stops = new List<RouteStop>
            {
                new RouteStop { RecordedDockUT = 155 },
                new RouteStop { RecordedDockUT = 274 }
            };

            RouteIntermediateStopRender render =
                RouteBackingMission.ComputeIntermediateStopRender(tree, stops, "r-dominant");
            Assert.Contains("stationB", render.StationLegRecordingIds);
            Assert.NotEmpty(render.ExcludedIntervalKeys);

            var builder = new RouteFixtureBuilder()
                .WithId("route-dominant")
                .WithBackingMissionTreeId(treeId)
                .WithSchedule(163.0, 163.0)
                .WithLoopAnchorUT(111.0);
            foreach (RouteStop stop in stops)
                builder.WithStop(stop);
            Route route = builder.Build();
            foreach (string key in RouteBackingMission.ComputeExcludedIntervalKeys(
                         tree, segmentEndUT: 274.0, launchUT: 111.0))
                route.ExcludedIntervalKeys.Add(key);
            Mission mission = RouteBackingMission.BuildMission(route, currentUT: 100000.0);
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { tree }, committed, AutoInterval);

            Assert.True(set.IsMember(idxDockedB), "the docked stretch still draws (transporter only)");
            Assert.True(set.IsMember(idxTrans), "the transporter after the undock must draw");
            Assert.False(set.IsMember(idxStation), "the station's own leg after the undock must not draw");
            Assert.True(set.TryGetUnitForMember(idxDockedB, out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(unit.TryGetMemberHiddenPartPids(idxDockedB, out HashSet<uint> pids));
            Assert.Equal(new HashSet<uint> { 10, 11, 12 }, pids);
        }

        // Two docks at station B before the only stop at C, the station being the dominant vessel
        // (the merged stack keeps its identity and the undock lists it first), as recorded in
        // bdock-redock-transfer-recorded. The station's line is then launch, stack1, stationB,
        // stack2, ...: it carries the transport's second docked stretch too.
        //   launch   [100..200] -> dock B -> stack1 [200..300] -> undock
        //   stationB [300..500], tug [300..tugEndUT] -> re-dock (both parents) -> stack2 [500..600]
        //   -> undock -> stationB2 [600..700], tug2 [600..800] -> dock C -> stackC [800..900] -> undock
        // transportDominantAtRedock: stack2 keeps the TRANSPORT's identity and the second undock
        // lists the transport first, so tug2 and stackC are on that one line as well.
        internal static RecordingTree BuildTwoDocksAtBThenCTree(
            string treeId, bool transportDominantAtRedock = false, double tugEndUT = 500)
        {
            Recording R(string id, uint pid, double start, double end, string parentBp, string childBp)
            {
                return new Recording
                {
                    RecordingId = id, VesselName = pid == 2 ? "B" : "Tug", VesselPersistentId = pid,
                    ExplicitStartUT = start, ExplicitEndUT = end,
                    ParentBranchPointId = parentBp, ChildBranchPointId = childBp
                };
            }
            List<RouteConnectionWindow> Window(string id, double dockUT, double undockUT)
            {
                return new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = id, DockUT = dockUT, UndockUT = undockUT,
                        TransferKind = RouteConnectionKind.DockingPort,
                        TransportPartPersistentIds = new List<uint> { 1, 2 },
                        EndpointPartPersistentIds = new List<uint> { 10, 11, 12 }
                    }
                };
            }
            var stack1 = R("stack1", 2, 200, 300, "bp-dock1", "bp-undock1");
            stack1.RouteConnectionWindows = Window("w1", 200, 300);
            var stack2 = R("stack2", transportDominantAtRedock ? 1u : 2u, 500, 600, "bp-dock2", "bp-undock2");
            stack2.RouteConnectionWindows = Window("w2", 500, 600);
            var tree = new RecordingTree { Id = treeId, RootRecordingId = "launch" };
            foreach (var r in new[]
            {
                R("launch", 1, 100, 200, null, "bp-dock1"), stack1,
                R("stationB", 2, 300, 500, "bp-undock1", "bp-dock2"),
                R("tug", 1, 300, tugEndUT, "bp-undock1", "bp-dock2"), stack2,
                R("stationB2", 2, 600, 700, "bp-undock2", null),
                R("tug2", 1, 600, 800, "bp-undock2", "bp-dockC"),
                R("stackC", 1, 800, 900, "bp-dockC", "bp-undockC"),
                R("tugC", 1, 900, 950, "bp-undockC", null),
                R("stationC", 3, 900, 950, "bp-undockC", null)
            })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(BP("bp-dock1", BranchPointType.Dock, new[] { "launch" }, new[] { "stack1" }, 200));
            tree.BranchPoints.Add(BP("bp-undock1", BranchPointType.Undock, new[] { "stack1" }, new[] { "stationB", "tug" }, 300));
            BranchPoint redock = BP("bp-dock2", BranchPointType.Dock, new[] { "tug", "stationB" }, new[] { "stack2" }, 500);
            redock.TargetVesselPersistentId = 2;
            tree.BranchPoints.Add(redock);
            tree.BranchPoints.Add(BP("bp-undock2", BranchPointType.Undock, new[] { "stack2" },
                transportDominantAtRedock ? new[] { "tug2", "stationB2" } : new[] { "stationB2", "tug2" }, 600));
            tree.BranchPoints.Add(BP("bp-dockC", BranchPointType.Dock, new[] { "tug2" }, new[] { "stackC" }, 800));
            tree.BranchPoints.Add(BP("bp-undockC", BranchPointType.Undock, new[] { "stackC" }, new[] { "tugC", "stationC" }, 900));
            return tree;
        }

        // The loop of an untrimmed route from the pad that ends at lastDockUT, with one stop
        // there or (keptMiddleDockUT) a middle stop as well.
        private static GhostPlaybackLogic.LoopUnit BuildPadRouteUnit(
            RecordingTree tree, double lastDockUT, double? keptMiddleDockUT,
            out Mission mission, out HashSet<string> members)
        {
            RecordingStore.CommittedTrees.Add(tree);
            var committed = new List<Recording>(tree.Recordings.Values);
            var builder = new RouteFixtureBuilder()
                .WithId("route-" + tree.Id)
                .WithBackingMissionTreeId(tree.Id)
                .WithSchedule(1000.0, 1000.0)
                .WithLoopAnchorUT(100.0);
            if (keptMiddleDockUT.HasValue)
                builder.WithStop(new RouteStop { RecordedDockUT = keptMiddleDockUT.Value });
            builder.WithStop(new RouteStop { RecordedDockUT = lastDockUT });
            Route route = builder.Build();
            route.RecordedDockUT = lastDockUT;
            foreach (string key in RouteBackingMission.ComputeExcludedIntervalKeys(
                         tree, segmentEndUT: lastDockUT, launchUT: 100.0))
                route.ExcludedIntervalKeys.Add(key);
            mission = RouteBackingMission.BuildMission(route, currentUT: 100000.0);
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                mission, new List<RecordingTree> { tree }, committed, AutoInterval, null,
                ParsekSettings.LandingBodyAlignmentMode, false, out GhostPlaybackLogic.LoopUnit unit));
            members = new HashSet<string>();
            foreach (int i in unit.MemberIndices)
                members.Add(committed[i].RecordingId);
            return unit;
        }

        private static void AssertTransportDrawnToC(
            GhostPlaybackLogic.LoopUnit unit, Mission mission, HashSet<string> members)
        {
            foreach (string id in new[] { "launch", "stack1", "tug", "stack2", "tug2" })
                Assert.True(members.Contains(id), id + " must draw");
            Assert.True(RouteLoopClock.IsDockUTInSpan(unit, 800.0),
                "the dock at C must stay in the loop, got span end " + unit.SpanEndUT);
            foreach (string id in new[] { "stack1", "stack2" })
                Assert.Equal(new HashSet<uint> { 10, 11, 12 }, mission.RouteHiddenPartPidsByRecordingId[id]);
            Assert.False(members.Contains("stationB"), "the station's leg between its two docks must not draw");
            Assert.False(members.Contains("stationB2"), "the station's leg after the last undock at B must not draw");
        }

        // catches: the station's line cut from the FIRST undock on, which also cuts the second
        // docked stretch the same line carries, so the ship is not drawn from dock 2 to undock 2
        // (and, with the transport dominant at the re-dock, everything up to the last dock, so
        // the route never delivers). For an empty two-dock visit before the only stop and for a
        // re-dock at a kept middle stop (todo ROUTES-FINISH-1-0-6 A7) alike.
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void BuildMission_RedockOnTheStationsLine_SecondDockedStretchStaysDrawn(
            bool transportDominantAtRedock, bool keptMiddleStop)
        {
            RecordingTree tree = BuildTwoDocksAtBThenCTree("t-redock", transportDominantAtRedock);

            GhostPlaybackLogic.LoopUnit unit = BuildPadRouteUnit(
                tree, 800.0, keptMiddleStop ? 200.0 : (double?)null, out Mission mission, out HashSet<string> members);

            AssertTransportDrawnToC(unit, mission, members);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("IntermediateStopRender:")
                && l.Contains("carries the transport again after the undock at 300"));
        }

        // The mirror: the route ends at the second dock at B, so nothing of the transport is on
        // the station's line after the first undock and that leg is still cut.
        [Fact]
        public void BuildMission_RouteEndsAtTheRedock_StationLegStillNotMember()
        {
            RecordingTree tree = BuildTwoDocksAtBThenCTree("t-redock-end");

            GhostPlaybackLogic.LoopUnit unit = BuildPadRouteUnit(
                tree, 500.0, null, out Mission mission, out HashSet<string> members);

            Assert.Equal(new HashSet<string> { "launch", "stack1", "tug" }, members);
            Assert.True(RouteLoopClock.IsDockUTInSpan(unit, 500.0));
            Assert.Equal(new HashSet<uint> { 10, 11, 12 }, mission.RouteHiddenPartPidsByRecordingId["stack1"]);
        }

        // catches: the station's leg cut although it alone reaches the last dock (the
        // transport's own leg ends a moment before it), which takes the dock out of the loop
        // and stops the route delivering.
        [Fact]
        public void BuildMission_OnlyTheStationLegReachesTheLastDock_DockStaysInSpan()
        {
            RecordingTree tree = BuildTwoDocksAtBThenCTree("t-redock-short", tugEndUT: 499.5);

            GhostPlaybackLogic.LoopUnit unit = BuildPadRouteUnit(
                tree, 500.0, null, out Mission mission, out HashSet<string> members);

            Assert.True(RouteLoopClock.IsDockUTInSpan(unit, 500.0),
                "the last dock must stay in the loop, got span end " + unit.SpanEndUT);
            Assert.Contains("stationB", members);
            Assert.Equal(new HashSet<uint> { 10, 11, 12 }, mission.RouteHiddenPartPidsByRecordingId["stack1"]);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("IntermediateStopRender:")
                && l.Contains("would take the last dock out of the loop"));
        }

        // One stop, and no other dock before it: nothing is hidden or cut.
        [Fact]
        public void BuildMission_SingleStopRoute_NoMaskAndNoExtraKeys()
        {
            const string treeId = "t-unit-single";
            RecordingTree tree = BuildTwoStopTree(treeId);
            RecordingStore.CommittedTrees.Add(tree);
            Route route = new RouteFixtureBuilder()
                .WithId("route-one-stop")
                .WithBackingMissionTreeId(treeId)
                .WithSchedule(1500.0, 1500.0)
                .WithLoopAnchorUT(1000.0)
                .WithStop(new RouteStop { RecordedDockUT = 1500 })
                .Build();

            Mission mission = RouteBackingMission.BuildMission(route, currentUT: 100000.0);

            Assert.Null(mission.RouteHiddenPartPidsByRecordingId);
            Assert.DoesNotContain(mission.ExcludedIntervalKeys, k => k.StartsWith("stationA", StringComparison.Ordinal));
        }

        [Fact]
        public void ResolveMemberHiddenPartPids_KeepsOnlyUnitMembers()
        {
            var mission = new Mission("m", "t", "M")
            {
                RouteHiddenPartPidsByRecordingId = new Dictionary<string, HashSet<uint>>
                {
                    { "a", new HashSet<uint> { 10 } },
                    { "b", new HashSet<uint> { 11 } },
                    { "c", new HashSet<uint>() }
                }
            };
            var indexById = new Dictionary<string, int> { { "a", 0 }, { "b", 1 }, { "c", 2 } };

            Dictionary<int, HashSet<uint>> result =
                MissionLoopUnitBuilder.ResolveMemberHiddenPartPids(mission, indexById, new[] { 0, 2 });

            Assert.NotNull(result);
            Assert.Single(result);
            Assert.Equal(new HashSet<uint> { 10 }, result[0]);
        }

        [Fact]
        public void ResolveMemberHiddenPartPids_NoMap_ReturnsNull()
        {
            var mission = new Mission("m", "t", "M");
            Assert.Null(MissionLoopUnitBuilder.ResolveMemberHiddenPartPids(
                mission, new Dictionary<string, int> { { "a", 0 } }, new[] { 0 }));
        }

        private static GhostPlaybackState MaskedGhost(params uint[] hidden)
        {
            return new GhostPlaybackState
            {
                logicalPartIds = new HashSet<uint> { 10, 11, 12, 20 },
                loopPartMaskHiddenPids = new HashSet<uint>(hidden)
            };
        }

        private static List<uint> Sorted(List<uint> pids)
        {
            pids?.Sort();
            return pids;
        }

        // catches: a changed unit set leaving the station parts of the old mask hidden.
        [Fact]
        public void TakePartsNoLongerMasked_ReturnsOnlyWhatTheNewMaskDropped()
        {
            GhostPlaybackState state = MaskedGhost(10, 11, 12);

            Assert.Equal(new List<uint> { 10, 12 },
                Sorted(GhostPlaybackLogic.TakePartsNoLongerMasked(state, new HashSet<uint> { 11, 20 })));
            Assert.Equal(new HashSet<uint> { 11 }, state.loopPartMaskHiddenPids);
            Assert.Null(GhostPlaybackLogic.TakePartsNoLongerMasked(state, new HashSet<uint> { 11 }));

            Assert.Equal(new List<uint> { 11 }, GhostPlaybackLogic.TakePartsNoLongerMasked(state, null));
            Assert.Null(state.loopPartMaskHiddenPids);
            Assert.Null(GhostPlaybackLogic.TakePartsNoLongerMasked(state, null));
        }

        // catches: the unmask showing a part that a decouple or destroy event removed while it
        // was masked (the event takes it out of logicalPartIds).
        [Fact]
        public void TakePartsNoLongerMasked_PartGoneByAnEvent_StaysHidden()
        {
            GhostPlaybackState state = MaskedGhost(10, 11);
            state.logicalPartIds.Remove(10);
            Assert.Equal(new List<uint> { 11 }, GhostPlaybackLogic.TakePartsNoLongerMasked(state, null));

            GhostPlaybackState allGone = MaskedGhost(10);
            allGone.logicalPartIds.Remove(10);
            Assert.Null(GhostPlaybackLogic.TakePartsNoLongerMasked(allGone, null));
            Assert.Null(allGone.loopPartMaskHiddenPids);

            GhostPlaybackState noPartList = MaskedGhost(10);
            noPartList.logicalPartIds = null;
            Assert.Null(GhostPlaybackLogic.TakePartsNoLongerMasked(noPartList, null));
        }

        // catches: ApplyLoopUnitPartMask leaving before the unmask when the ghost lost its mask or
        // the unit set became empty (the ghost object calls cannot run headless).
        [Fact]
        public void SourceGate_ApplyLoopUnitPartMask_UnmasksBeforeItReturnsForNoMask()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Source", "Parsek", "Ghost", "GhostPlaybackLogic.PartEvents.cs")));
            int start = src.IndexOf("void ApplyLoopUnitPartMask(", StringComparison.Ordinal);
            Assert.True(start >= 0);
            string body = src.Substring(start, src.IndexOf("int HideGhostParts(", start, StringComparison.Ordinal) - start);

            int emptySet = body.IndexOf("(units.Count == 0 && state.loopPartMaskHiddenPids == null)", StringComparison.Ordinal);
            int show = body.IndexOf("ShowGhostPartsNoLongerMasked(state, pids)", StringComparison.Ordinal);
            int noMask = body.IndexOf("if (pids == null)", StringComparison.Ordinal);
            int hide = body.IndexOf("HideGhostParts(state, pids)", StringComparison.Ordinal);
            Assert.True(emptySet >= 0 && emptySet < show && show < noMask && noMask < hide,
                $"emptySet={emptySet} show={show} noMask={noMask} hide={hide}");
        }

        // catches: a changed mask keeping the cached unit (and its old mask), and a mission without
        // one paying a rebuild for a new token.
        [Fact]
        public void BuildSignature_CarriesTheMaskSorted_AndNothingWithoutOne()
        {
            RecordingTree tree = BuildTwoStopTree("t-sig");
            var committed = new List<Recording>(tree.Recordings.Values);
            var mission = new Mission("m-sig", "t-sig", "Sig") { LoopPlayback = true };
            string Sign() => MissionLoopUnitBuilder.BuildSignature(
                new List<Mission> { mission }, new[] { tree }, committed, AutoInterval);
            Dictionary<string, HashSet<uint>> Map(params (string Id, uint[] Pids)[] rows)
            {
                var map = new Dictionary<string, HashSet<uint>>();
                foreach (var row in rows) map[row.Id] = new HashSet<uint>(row.Pids);
                return map;
            }

            string none = Sign();
            Assert.DoesNotContain("HP:", none);
            mission.RouteHiddenPartPidsByRecordingId = Map(("dockedA", new uint[0]));
            Assert.Equal(none, Sign());

            mission.RouteHiddenPartPidsByRecordingId = Map(("dockedA", new uint[] { 12, 9 }), ("b", new uint[] { 3 }));
            string masked = Sign();
            Assert.Contains("HP:b=3,~dockedA=9,12,~|", masked);
            Assert.Equal(none, masked.Replace("HP:b=3,~dockedA=9,12,~|", string.Empty));

            mission.RouteHiddenPartPidsByRecordingId = Map(("b", new uint[] { 3 }), ("dockedA", new uint[] { 9, 12 }));
            Assert.Equal(masked, Sign());
            mission.RouteHiddenPartPidsByRecordingId = Map(("b", new uint[] { 3 }), ("dockedA", new uint[] { 9 }));
            Assert.NotEqual(masked, Sign());
        }
    }
}
