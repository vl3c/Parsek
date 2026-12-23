using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The harness fixture <c>rover-relay-c-trimmed-only</c> (lane RVR-26): the rover C relay
    /// with an unfinished dock edited into its drive from the runway to B
    /// (<c>harness/tools/build_rover_relay_c_trimmed_only.py</c>). These cells hold what the
    /// lane's header predicts.
    /// </summary>
    [Collection("Sequential")]
    public class RoverRelayCTrimmedOnlyFixtureTests : IDisposable
    {
        private const string Fixture = "rover-relay-c-trimmed-only";
        private const string TreeId = "88c012a6eed94bf09ff73397a4a31410";
        private const string WindowB = "dock-155.8200000000059-target-90564594";
        private const string WindowA = "dock-274.18000000004059-target-2123618197";

        private readonly List<string> logLines = new List<string>();

        public RoverRelayCTrimmedOnlyFixtureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RouteEndpointNames.ResetForTesting();
            // A preview builds the loop unit to learn the run's length.
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new RouteStaySwitchTests.Bodies();
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteEndpointNames.ResetForTesting();
            VesselNameStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static RecordingTree Load()
            => StructureListBdockFixtureTests.LoadFixtureTrees(Fixture, -1).Single(t => t.Id == TreeId);

        // catches: the edited dock no longer refusing the whole flight (the lane would then
        // test an ordinary candidate), or the offered part or its amounts moving.
        [Fact]
        public void WholeFlightRefused_OnlyTheRunFromBIsOffered()
        {
            RecordingTree tree = Load();
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, whole.Status);
            foreach (string end in new[] { WindowB, WindowA })
                Assert.False(RouteAnalysisEngine.AnalyzeTree(
                    tree, RouteAnalysisLogMode.Quiet, RouteTrimTests.EndAt(end)).IsEligible, end);

            var cache = new RouteTrimService.TrimOfferCache(RouteTrimService.SearchOffer);
            cache.BeginSweep(1);
            RouteCandidateFinder.DeriveCandidatesAndNearMisses(new[] { tree }, new List<Route>(), null,
                out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses, cache.Offer);
            cache.EndSweep();
            Assert.Empty(nearMisses);
            RouteCandidate offer = Assert.Single(candidates);
            Assert.Equal("start=Stop:" + WindowB, RouteTrimChoice.Describe(offer.OfferedTrim));
            Assert.Equal(154.4, offer.Analysis.OriginDrawManifest["LiquidFuel"], 3);
            RouteAnalysisStop stop = Assert.Single(offer.Analysis.Stops);
            Assert.Equal(154.4, stop.ResourceDeliveryManifest["LiquidFuel"], 3);
            Assert.Equal(3, stop.InventoryDeliveryManifest.Count);
        }

        // catches: the Create Route window opening with other legs ticked than the lane reads.
        [Fact]
        public void CreateRouteWindow_OpensWithTheLegFromBTicked()
        {
            RecordingTree tree = Load();
            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree,
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet),
                RouteTrimTests.EndAt(null, startWindowId: WindowB));
            Assert.Null(set.Refusal);
            Assert.Equal("0010", RouteTrimPresentation.TicksToken(RouteTrimService.TicksOf(set.Rows)));
            Assert.Contains(logLines, l => l.Contains("Trim sections: tree=88c012a6 rows=4 cargoWindows=2")
                && l.Contains("whole=UntrackedCargoGain"));
        }

        // catches: the offered part losing time to a stay outside it (B is its start depot, A its
        // end), or the row, the Create Route window and the route naming different lengths.
        [Fact]
        public void OfferedPart_HoldsNoWait_AndRunsAsRecorded()
        {
            GhostPlaybackLogic.ResetForTesting();
            RecordingStore.ResetForTesting();
            try
            {
                RecordingTree tree = Load();
                foreach (Recording rec in tree.Recordings.Values)
                    RecordingStore.AddCommittedInternal(rec);
                RecordingStore.CommittedTrees.Add(tree);
                var search = RouteTrimService.SearchOffer(
                    tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet));
                int choices = 60, builds = 4;
                search.Step(ref choices, ref builds);
                var runs = new CandidateRunLengths();
                runs.BeginSweep(1);
                Assert.Equal(61.64, LogisticsWindowUI.CandidateRunSeconds(runs, search.Offer), 3);

                Route route = RouteCreationService.CreatePausedFromCandidate(search.Offer, null,
                    LogisticsWindowUI.ResolveWindowCreateInterval(search.Offer), Game.Modes.SANDBOX, 410.4,
                    search.Offer.OfferedTrim).Route;
                Assert.False(route.HasCutRun);
                Assert.Empty(route.StayCutPlan.Cuts);
                // The dock whose undock was never recorded is no wait of this run.
                Assert.Empty(RouteTrimService.Preview(tree, search.Offer.OfferedTrim).KeptStays);
                Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 420.0));
                Assert.True(RouteOrchestrator.TryComputeSecondsToNextDockCrossing(route, 430.0, out double seconds));
                Assert.Equal(51.64, seconds, 3);
                Assert.Equal(61.64, RouteOrchestrator.NextRunTransitSeconds(route, 430.0), 3);
            }
            finally
            {
                RouteStore.ResetForTesting();
                RecordingStore.ResetForTesting();
                GhostPlaybackLogic.ResetForTesting();
            }
        }

        // Run 2026-12-22_1815 read "vessel #90564594 -> A" in the list and "Kerbin (surface)"
        // for A in the window: the windows store pids only, and A's stored pid (2123618197) is
        // the one it flew under before the dock; the undock gave it 4280917262.
        // catches: a depot or a stop named by its pid or its place while a recording names it.
        [Fact]
        public void PlayerText_NamesTheDepotAndTheStopByTheirVessels()
        {
            List<RecordingTree> trees = StructureListBdockFixtureTests.LoadFixtureTrees(Fixture, 3);
            foreach (RecordingTree t in trees)
            {
                foreach (Recording rec in t.Recordings.Values)
                    RecordingStore.AddCommittedInternal(rec);
                RecordingStore.AddCommittedTreeInternal(t);
            }
            RecordingTree tree = trees.Single(t => t.Id == TreeId);
            RouteTrimChoice fromB = RouteTrimTests.EndAt(null, startWindowId: WindowB);
            RouteAnalysisResult offered = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, fromB);
            Assert.True(offered.IsEligible);

            Assert.Equal("B", LogisticsWindowUI.FormatCandidateOriginShort(offered, tree));
            Assert.Equal("depot B", LogisticsWindowUI.FormatCandidateOrigin(offered, tree));
            Assert.Equal("A", RouteCreationFormatters.EndpointNameOrPlace(offered.ConnectionWindow.EndpointAtDock.Value));

            RouteTrimPreview preview = RouteTrimService.Preview(tree, fromB);
            Assert.Equal("B", preview.OriginName);
            Assert.Equal("A", preview.DestinationName);
            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree,
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet), fromB);
            string[] labels = RouteTrimPresentation.BuildRows(set.Rows, RouteTrimService.TicksOf(set.Rows),
                e => RouteCreationFormatters.EndpointVesselName(e), null, ut => "", preview).Select(r => r.Label).ToArray();
            Assert.DoesNotContain(labels, l => l.Contains("Kerbin") || l.Contains("#"));
            Assert.Contains(labels, l => l.Contains(" A"));

            // The line lane RVR-26 pins.
            Assert.Contains(logLines, l => l.Contains(
                "Endpoint named by a recording: pid=2123618197 root=0 name='A' source=recording-pid"));

            // The live name wins over the recorded one.
            RouteEndpointNames.LiveNameForTesting = e => e.VesselPersistentId == 90564594u ? "B live" : null;
            Assert.Equal("B live", LogisticsWindowUI.FormatCandidateOriginShort(offered, tree));
            Assert.Equal("A", RouteTrimService.Preview(tree, fromB).DestinationName);
        }

        // catches: the create press building another route than the lane's log lines and tank
        // reads expect.
        [Fact]
        public void CreatePaused_BuildsTheRunFromBToA()
        {
            RecordingTree tree = Load();
            var search = RouteTrimService.SearchOffer(
                tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet));
            int choices = 60, builds = 4;
            search.Step(ref choices, ref builds);
            RouteCandidate offer = search.Offer;
            Assert.Contains(logLines, l => l.Contains("Trim offer: tree=88c012a6 default=UntrackedCargoGain "
                + "offered=[start=Stop:" + WindowB + "] tried=") && l.Contains(" builds=1 "));

            Route route = RouteCreationService.CreatePausedFromCandidate(offer, null,
                LogisticsWindowUI.ResolveWindowCreateInterval(offer), Game.Modes.SANDBOX, 410.4, offer.OfferedTrim).Route;

            Assert.NotNull(route);
            Assert.Equal("C", route.Name);
            Assert.Equal(61.64, route.TransitDuration, 3);
            Assert.Equal(154.4, route.CostManifest["LiquidFuel"], 3);
            Assert.Equal(3, route.InventoryCostManifest.Count);
            Assert.Single(route.Stops);
            Assert.Contains(logLines, l => l.Contains("RouteAnalysis trim eligible") && l.Contains("originDocks=1 ")
                && l.Contains("stops=1 droppedStops=0 clampReduced=2 clampDropped=0 "));
            Assert.Contains(logLines, l => l.Contains("Built route id=") && l.Contains(
                "stops=1 stop-resources=1 stop-inventory=3 stop-pickup=0 stop-inventory-pickup=0 mode=SANDBOX"));
        }
    }
}
