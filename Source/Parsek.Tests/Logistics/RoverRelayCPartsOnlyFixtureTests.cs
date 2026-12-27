using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The harness fixture <c>rover-relay-c-parts-only</c> (lane RVR-33): the rover C relay with
    /// its two fuel transfers edited out (<c>harness/tools/build_rover_relay_c_parts_only.py</c>).
    /// Both stops move stored parts and no resource. These cells hold what the lane's header
    /// predicts.
    /// </summary>
    [Collection("Sequential")]
    public class RoverRelayCPartsOnlyFixtureTests : IDisposable
    {
        private const string TreeId = "88c012a6eed94bf09ff73397a4a31410";
        private readonly List<string> logLines = new List<string>();

        public RoverRelayCPartsOnlyFixtureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new RouteStaySwitchTests.Bodies();
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static RecordingTree Load()
            => StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-parts-only", -1).Single(t => t.Id == TreeId);

        private static string Parts(IEnumerable<InventoryPayloadItem> items)
            => string.Join(",", items.Select(i => i.PartName + "x" + i.Quantity).OrderBy(s => s, StringComparer.Ordinal));

        private static int Count<T>(ICollection<T> items) => items?.Count ?? 0;

        // catches: a stop with no resource in its lists read as no stop, or fuel left in the fixture.
        [Fact]
        public void BothStopsMovePartsAndNoResource()
        {
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(Load(), RouteAnalysisLogMode.Quiet);
            Assert.True(whole.IsEligible, whole.Status.ToString());
            Assert.Equal(2, whole.Stops.Count);
            foreach (RouteAnalysisStop stop in whole.Stops)
            {
                Assert.Equal(0, Count(stop.ResourceDeliveryManifest));
                Assert.Equal(0, Count(stop.ResourceLoadManifest));
            }
            Assert.Equal("DeployedCentralStationx1,evaChutex1,evaScienceKitx1", Parts(whole.Stops[0].InventoryLoadManifest));
            Assert.Equal(0, Count(whole.Stops[0].InventoryDeliveryManifest));
            Assert.Equal("DeployedCentralStationx1,evaChutex1,evaScienceKitx2", Parts(whole.Stops[1].InventoryDeliveryManifest));
            Assert.Equal(0, Count(whole.Stops[1].InventoryLoadManifest));
        }

        // catches: the create press building another route than the lane's log lines expect.
        [Fact]
        public void CreatePaused_ChargesNoResource()
        {
            RecordingTree tree = Load();
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            RouteCandidateFinder.DeriveCandidatesAndNearMisses(new[] { tree }, new List<Route>(), null,
                out List<RouteCandidate> candidates, out _, null);
            Route route = RouteCreationService.CreatePausedFromCandidate(Assert.Single(candidates), null,
                LogisticsWindowUI.ResolveWindowCreateInterval(candidates[0]), Game.Modes.SANDBOX, 410.4).Route;
            Assert.NotNull(route);
            Assert.Equal(0, Count(route.CostManifest));
            Assert.Equal(2, route.Stops.Count);
            Assert.All(route.Stops, s => Assert.Equal(0, Count(s.DeliveryManifest) + Count(s.PickupManifest)));
            Assert.Contains(logLines, l => l.Contains("Built route id=") && l.Contains(
                "stops=2 stop-resources=0 stop-inventory=0 stop-pickup=0 stop-inventory-pickup=3 mode=SANDBOX"));
            string stops = Assert.Single(logLines, l => l.Contains("Built multi-stop route id="));
            Assert.Matches(@"stops=2 \[#0:\S*,pid=90564594,body=Kerbin,deliver=0,pickup=0 #1:\S*,body=Kerbin,deliver=0,pickup=0\]", stops);
        }
    }
}
