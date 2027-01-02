using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight saved as two missions flies as the same supply route as the flight saved as one (todo
    /// MINER-ROUTE-NOT-OFFERED). The flight is a committed one, cut in memory in its parking orbit the
    /// way a look at another ship cut it up to 1.0.6: the later mission has an id, a start and a
    /// manifest of its own, and nothing says the two belong together but the ship's launch id.
    /// </summary>
    [Collection("Sequential")]
    public class JoinedFlightReplayTests : IDisposable
    {
        private const string Fixture = "depot-route-recorded", Tree = "c9ef80ee91b34de2b3717a4fb8bd1226";
        private const string Orbiting = "a85a7ae00da043c28e13fe221630ce85", Later = "later-mission";

        private readonly LoopWorld world;
        private readonly ITestOutputHelper output;

        public JoinedFlightReplayTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            RecordingPaths.SaveRootOverrideForTesting = null;
        }

        /// <summary>Cuts the committed flight at <paramref name="leftUT"/>; the ship is recorded again
        /// from <paramref name="backUT"/>, as another mission.</summary>
        private static RecordingTree CutInTwo(RecordingTree tree, double leftUT, double backUT)
        {
            Recording tip = tree.Recordings[Orbiting];
            string dock = tip.ChildBranchPointId;
            Recording root = RecordingOptimizer.SplitAtUT(tip, backUT);
            if (leftUT < backUT)
                Assert.NotNull(RecordingOptimizer.SplitAtUT(tip, leftUT)); // the stretch nobody recorded
            Dictionary<string, ResourceAmount> aboard = root.EndResources;
            root.RecordingId = "root-of-the-later-mission";
            root.VesselName = tip.VesselName;
            root.VesselPersistentId = tip.VesselPersistentId;
            root.RecordedVesselGuid = tip.RecordedVesselGuid;
            root.MergeState = tip.MergeState;
            root.StartSituation = "Orbiting";
            root.StartResources = aboard;
            tip.EndResources = aboard;
            tip.TerminalStateValue = TerminalState.Orbiting;
            tip.ChildBranchPointId = null;
            root.ChildBranchPointId = dock;
            tip.ChainId = tree.Recordings[tree.RootRecordingId].ChainId;
            root.ChainId = null;
            root.ChainIndex = -1;

            var later = new RecordingTree
            {
                Id = Later, TreeName = "again", RootRecordingId = root.RecordingId,
                ActiveRecordingId = tree.ActiveRecordingId,
            };
            tree.ActiveRecordingId = tip.RecordingId;
            foreach (BranchPoint at in tree.BranchPoints.Where(b => b.UT > backUT).ToList())
            {
                tree.BranchPoints.Remove(at);
                later.BranchPoints.Add(at);
                for (int i = 0; i < at.ParentRecordingIds.Count; i++)
                    if (at.ParentRecordingIds[i] == tip.RecordingId)
                        at.ParentRecordingIds[i] = root.RecordingId;
            }
            foreach (Recording rec in tree.Recordings.Values.Where(r => r.StartUT > backUT).ToList())
            {
                tree.Recordings.Remove(rec.RecordingId);
                later.AddOrReplaceRecording(rec);
            }
            later.AddOrReplaceRecording(root);
            foreach (Recording rec in later.Recordings.Values)
            {
                rec.TreeId = Later;
                // What was recorded beside the ship names the recording the ship then had.
                for (int i = 0; i < rec.TrackSections.Count; i++)
                {
                    TrackSection at = rec.TrackSections[i];
                    if (at.anchorRecordingId != tip.RecordingId && at.anchorRecordingId != tree.RootRecordingId)
                        continue;
                    at.anchorRecordingId = root.RecordingId;
                    rec.TrackSections[i] = at;
                }
            }
            RecordingStore.AddRecordingWithTreeForTesting(root, Later);
            RecordingStore.CommittedTrees.RemoveAll(t => t.Id == Later);
            RecordingStore.AddCommittedTreeForTesting(later);
            RecordingStore.BumpStateVersion();
            return later;
        }

        [Theory]
        [InlineData(2700.0, 2700.0)]
        [InlineData(2700.0, 2860.6)]
        [InlineData(3850.28020460173, 3923.2202046016637)]
        public void AFlightSavedAsTwoMissions_FliesAsTheRouteOfTheFlightSavedAsOne(double leftUT, double backUT)
        {
            LoopFlight one = LoopFlight.Fixture(world, Fixture, Tree).AsRoute();
            Assert.Null(one.Refusal);
            AuditResult asOne = RuleAudit.Run(one, 2);
            LoopFlight.ResetStores();

            LoopFlight.Fixture(world, Fixture, Tree);
            RecordingTree earlier = RecordingStore.CommittedTrees.Single(t => t.Id == Tree);
            RecordingTree later = CutInTwo(earlier, leftUT, backUT);
            Assert.False(RouteAnalysisEngine.AnalyzeTree(earlier).IsEligible);
            Assert.Equal(RouteAnalysisStatus.UndockedStartOrigin, RouteAnalysisEngine.AnalyzeTree(later).Status);

            RecordingTree whole = JoinedFlight.WholeFlightOf(later, RecordingStore.CommittedTrees,
                new List<RecordingSupersedeRelation>(), out string refusal);
            Assert.True(whole != null, refusal);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(whole);
            Assert.True(analysis.IsEligible, analysis.Status + " " + analysis.RejectDetail);
            RouteCandidate offered = Assert.Single(RouteCandidateFinder.DeriveCandidates(
                RecordingStore.CommittedTrees, RouteStore.CommittedRoutes));
            Assert.Equal(Tree + "+" + Later, offered.Tree.Id);
            LoopFlight two = LoopFlight.FromStore(world, Fixture, Tree);
            two.Tree = offered.Tree;
            two.NowUT = one.NowUT;
            two.AsRoute();
            Assert.Null(two.Refusal);
            AuditResult asTwo = RuleAudit.Run(two, 2);
            output.WriteLine(asOne.Table());
            output.WriteLine(asTwo.Table());

            Assert.Equal(one.Route.IsKscOrigin, two.Route.IsKscOrigin);
            Assert.Equal(one.Route.TransitDuration, two.Route.TransitDuration, 6);
            Assert.Equal(one.Route.RunSeconds, two.Route.RunSeconds, 6);
            Assert.Equal(one.Route.Stops[0].DeliveryManifest, two.Route.Stops[0].DeliveryManifest);
            Assert.Equal(new[] { Tree, Later }, two.Route.SourceRefs.Select(r => r.TreeId).Distinct());
            Assert.Equal(one.Unit.SpanStartUT, two.Unit.SpanStartUT, 6);
            Assert.Equal(one.Unit.SpanEndUT, two.Unit.SpanEndUT, 6);
            Assert.Equal(asOne.Launches.Select(l => Math.Round(l.LaunchUT, 3)), asTwo.Launches.Select(l => Math.Round(l.LaunchUT, 3)));
            Assert.Equal(asOne.Rows.Select(r => r.Event.Kind), asTwo.Rows.Select(r => r.Event.Kind));
            Assert.InRange(asTwo.Worst(LoopEventKind.Dock), 0.0, asOne.Worst(LoopEventKind.Dock) + 0.5);
            Assert.InRange(asTwo.WorstJump, 0.0, asOne.WorstJump + 0.5);

            // The route is stored with the two missions' ids and reads the same flight back.
            var node = new ConfigNode("ROUTE");
            two.Route.SerializeInto(node);
            Route loaded = Route.DeserializeFrom(node);
            Assert.Equal(offered.Tree.Id, loaded.BackingMissionTreeId);
            Assert.Same(offered.Tree, JoinedFlight.Find(RecordingStore.CommittedTrees, loaded.BackingMissionTreeId));
        }

        /// <summary>A watch of the launch goes on over the seam, with and without a stretch nobody recorded, through
        /// the docking to the end of the flight, and a rewatch's end is there (todo
        /// REWATCH-STOPS-BEFORE-THE-LATER-MISSIONS).</summary>
        [Theory]
        [InlineData(2700.0, 2700.0)]
        [InlineData(2700.0, 2860.6)]
        [InlineData(0.0, 0.0)]
        public void AWatchOfTheLaunch_GoesOnThroughTheLaterMissionsDocking(double leftUT, double backUT)
        {
            string name = backUT > 0.0 ? Fixture : Saved, later = backUT > 0.0 ? Later : SavedLater;
            LoopFlight.Fixture(world, name, Tree);
            if (backUT > 0.0)
                CutInTwo(RecordingStore.CommittedTrees.Single(t => t.Id == Tree), leftUT, backUT);
            string both = Tree + "+" + later;
            // The saved ship's cargo is read from its file, as in the game.
            RecordingPaths.SaveRootOverrideForTesting = Path.Combine(FixtureCorpus.HarnessSavesRoot(), name);
            Assert.Equal(both, MissionFlight.RewatchedTreeId(Tree));

            IReadOnlyList<Recording> rows = RecordingStore.CommittedRecordings;
            Recording at = RewatchSession.ResolveRoot(both);
            var flown = new List<Recording> { at };
            for (int next; (next = GhostPlaybackLogic.FindNextWatchTarget(
                     at, rows, RecordingStore.CommittedTrees, _ => true)) >= 0;)
            {
                at = rows[next];
                Assert.DoesNotContain(at, flown);
                flown.Add(at);
            }
            output.WriteLine(string.Join("\n", flown.Select(r => r.RecordingId + " " + r.TreeId + " "
                + r.StartUT.ToString("F2") + ".." + r.EndUT.ToString("F2") + " " + r.TerminalStateValue)));
            Assert.Equal(new[] { Tree, later }, flown.Select(r => r.TreeId).Distinct());
            Assert.Contains(flown, r => r.StartUT > 17000.0 && r.TreeId == later);

            double end = RewatchSession.BuildWatchedLineEndCore(both, flown[0].RecordingId).EndUT;
            double seam = flown.Last(r => r.TreeId == Tree).EndUT;
            Assert.True(end > StationDockUT, "the rewatch would end at " + end + ", the seam is at " + seam);
        }

        // ------------------------------------------------------------------ lane MINE-21

        private const string Saved = "depot-route-two-missions", SavedLater = "2b7c1d5e90f34a6c8d1e4f7a0b3c6d92";
        private const double ActivatedUT = 36200.0, StationDockUT = 17478.248634212287;

        /// <summary>The save lane MINE-21 loads, as a load in the flight scene leaves it: the ship the first
        /// mission ended as is dropped from memory. Holds the lane's numbers.</summary>
        [Fact]
        public void LaneMine21_TheSavedFlightGivesTheRoute_AndItsLaunchAndDock()
        {
            LoopFlight f = LoopFlight.Fixture(world, Saved, Tree);
            Recording tip = f.Tree.Recordings[f.Tree.RootRecordingId];
            Assert.Null(tip.EndResources);
            tip.VesselSnapshot = null;
            string dump = Environment.GetEnvironmentVariable("PARSEK_LANE_LINE_DUMP");
            var lines = new List<string>();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = lines.Add;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RecordingPaths.SaveRootOverrideForTesting = Path.Combine(FixtureCorpus.HarnessSavesRoot(), Saved);
            try
            {
                RouteCandidateFinder.DeriveCandidatesAndNearMisses(
                    out List<RouteCandidate> candidates, out List<RouteNearMiss> misses);
                RouteCandidate offered = Assert.Single(candidates);
                Assert.Null(tip.VesselSnapshot);
                Assert.Equal(Tree + "+" + SavedLater, offered.Tree.Id);
                Assert.DoesNotContain(misses, m => m.Tree.Id == Tree || m.Tree.Id == SavedLater);

                Route route = RouteCreationService.CreatePausedFromCandidate(offered, "MINE21 Fuel Run",
                    RouteCreationDialog.ComputeRootToUndockSpan(offered.Analysis, offered.Tree),
                    Game.Modes.SANDBOX, ActivatedUT - 5.0, null).Route;
                Assert.True(route.IsKscOrigin);
                RouteStop stop = Assert.Single(route.Stops);
                Assert.Equal(3620499050u, stop.Endpoint.VesselPersistentId);
                Assert.Equal(80.280352, stop.DeliveryManifest["LiquidFuel"], 5);
                Assert.Equal(98.120435, stop.DeliveryManifest["Oxidizer"], 5);
                Assert.True(RouteOrchestrator.TryActivate(route, ActivatedUT));

                GhostPlaybackLogic.LoopUnit unit = RouteOrchestrator.ResolveLoopUnit(route, ActivatedUT).Value;
                double launch = unit.RelaunchSchedule.NextLaunchAfter(ActivatedUT);
                // Lane LSD-19 flew the same flight as one mission: launch 37087.66, dock 53145.66.
                Assert.Equal(37087.66, launch, 2);
                Assert.Equal(53145.66, launch + StationDockUT - unit.SpanStartUT, 2);
                Assert.Equal(StationApproachMode.LiveApproach, unit.StationApproach.Mode);
                Assert.Empty(RouteCandidateFinder.DeriveCandidates(RecordingStore.CommittedTrees, RouteStore.CommittedRoutes));
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
                if (!string.IsNullOrEmpty(dump))
                    File.WriteAllLines(Path.Combine(dump, "mine21.txt"), lines);
            }
        }
    }
}
