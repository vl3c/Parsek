using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Lane RVR-27 (<c>harness/scenarios/RVR-27-old-route-drops-docked-wait.toml</c>): a save
    /// written before supply routes left out docked time, loaded in the middle of a run. The
    /// <c>old-ground-route</c> preset adds the two-stop relay route to
    /// <c>rover-relay-c-recorded</c>'s own ParsekScenario, 60 s into a run it launched at UT 350.4,
    /// with the pickup at B flown; the xUnit cell below plays that save through the lane's clock and
    /// is where the lane's numbers come from.
    /// </summary>
    [Collection("Sequential")]
    public class OldGroundRouteLaneTests : IDisposable
    {
        private const double SaveUT = 410.3999999999167;
        private const double LaunchUT = 350.4;
        private const double FirstDock = 44.38;
        private const double Recorded = 162.74;
        private const double Cut = 116.02;
        internal const string RouteId = "0c1d9b7a4e5f46d2a3b8c7e6f5041327";
        internal const string RouteName = "RVR27 Relay";

        private readonly List<string> logLines = new List<string>();

        public OldGroundRouteLaneTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResetAll();
        }

        public void Dispose()
        {
            ResetAll();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetAll()
        {
            GhostPlaybackLogic.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.PickupDebitApplierForTesting = null;
            RouteOrchestrator.InventoryPickupApplierForTesting = null;
        }

        private sealed class OpenEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static void InstallCargo()
        {
            RouteOrchestrator.PickupDebitApplierForTesting = (endpoint, manifest, e) =>
                new RouteOrchestrator.OriginDebitOutcome
                {
                    ActualDebited = new Dictionary<string, double>(manifest),
                    OriginVesselPid = endpoint.VesselPersistentId
                };
            RouteOrchestrator.InventoryPickupApplierForTesting = (endpoint, manifest, e) =>
                new RouteOrchestrator.InventoryPickupOutcome
                {
                    ActualPickedUp = manifest,
                    EndpointVesselPid = endpoint.VesselPersistentId
                };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (route, ut, env, cycleId, stop, completes) =>
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = route.Id,
                    RouteCycleId = cycleId, RouteStopIndex = stop
                });
        }

        private static void CommitRelayTree()
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1)
                .Single(t => t.Id == RoverRelayCOracleTests.TreeId);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(tree);
        }

        private static void Tick(double from, double to)
        {
            for (double ut = from; ut <= to + 1e-9; ut += 1.0)
                RouteOrchestrator.Tick(ut, new OpenEnv());
        }

        /// <summary>
        /// The route state of the old save, as the production writer puts it in the PARSEK node:
        /// the route the relay flight builds, activated at <see cref="LaunchUT"/> and ticked to the
        /// save's clock with no body radius, so its docked time is not read and it keeps its recorded run as every earlier build did.
        /// </summary>
        private static ConfigNode BuildOldRouteNodes()
        {
            ResetAll();
            InstallCargo();
            CommitRelayTree();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new RouteStaySwitchTests.Bodies { KerbinRadius = double.NaN };
            RecordingTree tree = RecordingStore.CommittedTrees.Single();
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Route route = RouteBuilder.BuildRoute(analysis, tree,
                new RouteBuilder.RouteCreationInputs { Name = RouteName, DispatchIntervalSeconds = 1.0 },
                Game.Modes.SANDBOX, () => RouteId, RouteStatus.Paused, allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            RouteStore.AddRoute(route);
            Assert.True(RouteOrchestrator.TryActivate(route, LaunchUT));
            Tick(LaunchUT + 1.0, SaveUT);
            Assert.True(RouteOrchestrator.IsRunUnderWay(route));
            Assert.False(route.HasCutRun);
            var parent = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(parent);
            Assert.Single(parent.GetNode("ROUTES").GetNodes("ROUTE"));
            Assert.False(parent.GetNode("ROUTES").GetNode("ROUTE").HasValue("runLength"));
            return parent;
        }

        // catches: an existing route that is flying a run at the load losing or repeating a window,
        // or getting a run of its own for the shorter timing. Every number is the lane's.
        [Fact]
        public void OldSaveMidRun_EndsThatRunAsItWas_ThenDropsTheDockedWait()
        {
            ConfigNode saved = BuildOldRouteNodes();
            ResetAll();
            InstallCargo();
            CommitRelayTree();
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new RouteStaySwitchTests.Bodies();
            RouteEventLog.LoadFrom(saved);
            RouteStore.LoadRoutesFrom(saved);
            Route route = Assert.Single(RouteStore.CommittedRoutes);
            logLines.Clear();

            Tick(SaveUT + 1.0, 500.0);
            Assert.False(route.HasCutRun);
            Assert.Equal("394.78:RouteCargoPickedUp", Moves());

            Tick(501.0, 650.0);
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Assert.Equal(LaunchUT + Recorded, route.LoopAnchorUT, 3);
            Assert.Equal(string.Join(" ",
                F(LaunchUT + FirstDock) + ":RouteCargoPickedUp", F(LaunchUT + Recorded) + ":RouteCargoDelivered",
                F(LaunchUT + Recorded + FirstDock) + ":RouteCargoPickedUp", F(LaunchUT + Recorded + Cut) + ":RouteCargoDelivered"), Moves());
            Assert.Equal("513.14 557.52 629.16", string.Join(" ",
                F(LaunchUT + Recorded), F(LaunchUT + Recorded + FirstDock), F(LaunchUT + Recorded + Cut)));
            Assert.Equal(2, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);
            Assert.Single(logLines, l => l.Contains("Route run length: route ") && l.Contains("site=running"));
        }

        private static string F(double ut) => ut.ToString("0.00", CultureInfo.InvariantCulture);

        private static string Moves()
        {
            return string.Join(" ", RouteEventLog.Events
                .Where(e => e.Type == RouteEventType.RouteCargoPickedUp || e.Type == RouteEventType.RouteCargoDelivered)
                .Select(e => F(e.RunUT) + ":" + e.Type));
        }

        /// <summary>
        /// The <c>old-ground-route</c> preset (<c>SyntheticRecordingTests.InjectOldGroundRoute</c>):
        /// adds <see cref="BuildOldRouteNodes"/> to the staged save's own ParsekScenario. Adds no
        /// recording and purges nothing. Refuses a save at another UT, without the relay tree, or
        /// that already holds a route, before anything is written.
        /// </summary>
        internal static void AddOldRouteToSave(string saveDir, string targetSave)
        {
            string added = OldRouteText();
            foreach (string file in new[] { "persistent.sfs", targetSave }.Distinct())
            {
                string path = Path.Combine(saveDir, file);
                if (File.Exists(path))
                    File.WriteAllText(path, AddToScenario(File.ReadAllText(path), added));
            }
        }

        private static string OldRouteText()
        {
            try
            {
                var added = new StringBuilder();
                foreach (ConfigNode node in BuildOldRouteNodes().GetNodes())
                    ScenarioWriter.WriteNode(added, node, node.name, 2);
                return added.ToString();
            }
            finally
            {
                ResetAll();
            }
        }

        private static string AddToScenario(string save, string nodes)
        {
            string[] lines = save.Split(new[] { "\r\n", "\n" }, StringSplitOptions.None);
            Assert.Contains(lines, l => l.Trim() == "UT = " + SaveUT.ToString("R", CultureInfo.InvariantCulture));
            Assert.Contains(lines, l => l.Trim() == "id = " + RoverRelayCOracleTests.TreeId);
            Assert.DoesNotContain(lines, l => l.Trim() == "ROUTES");
            int close = ScenarioWriter.FindParsekScenarioCloseLine(lines);
            Assert.True(close > 0, "the save has no ParsekScenario");
            List<string> result = lines.ToList();
            result.InsertRange(close, nodes.Replace("\r\n", "\n").TrimEnd('\n').Split('\n'));
            return string.Join(save.Contains("\r\n") ? "\r\n" : "\n", result);
        }

        // catches: the preset writing a node the save loader does not read back.
        [Fact]
        public void TheAddedNodes_ReadBackFromTheSaveText()
        {
            string fixture = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "rover-relay-c-recorded", "persistent.sfs");
            string dir = Path.Combine(Path.GetTempPath(), "old-ground-route-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir, "persistent.sfs");
            Directory.CreateDirectory(dir);
            try
            {
                File.Copy(fixture, path);
                AddOldRouteToSave(dir, "persistent.sfs");
                ConfigNode root = ConfigNode.Load(path);
                ConfigNode scenario = (root.GetNode("GAME") ?? root).GetNodes("SCENARIO")
                    .Single(n => n.GetValue("name") == "ParsekScenario");
                Assert.Equal(3, scenario.GetNodes("RECORDING_TREE").Length);
                Route route = Route.DeserializeFrom(scenario.GetNode("ROUTES").GetNode("ROUTE"));
                Assert.Equal(RouteId, route.Id);
                Assert.Equal(RouteStatus.Active, route.Status);
                Assert.Equal(LaunchUT, route.LoopAnchorUT, 3);
                Assert.False(route.HasCutRun);
                RouteEventLog.ResetForTesting();
                Assert.True(RouteEventLog.LoadFrom(scenario) >= 2);
                // A save that already holds a route is refused.
                Assert.ThrowsAny<Exception>(() => AddOldRouteToSave(dir, "persistent.sfs"));
            }
            finally
            {
                Directory.Delete(dir, recursive: true);
            }
        }
    }
}
