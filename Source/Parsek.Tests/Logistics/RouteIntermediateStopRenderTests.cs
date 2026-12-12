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
                .WithStop(new RouteStop { RecordedDockUT = 2500 })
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
    }
}
