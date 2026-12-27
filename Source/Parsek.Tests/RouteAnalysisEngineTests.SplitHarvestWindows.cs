using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step A of docs/dev/done/plans/plan-route-loop-start-choice.md (logistics D13 revised): an
    /// optimizer split keeps a recording's harvest windows (each on the half holding its
    /// StartUT) but still voids the run manifest, so the harvest presence gate keeps the cut
    /// tree on the legacy analysis and nothing a route is built from changes.
    /// </summary>
    public partial class RouteAnalysisEngineTests
    {
        /// <summary>Gives the drill-run root a flight the optimizer cuts: a coast in space until
        /// 250, then landed until the dock at 500.</summary>
        private static void AddCoastThenLandedFlight(Recording root)
        {
            root.VesselName = "Miner";
            root.VesselPersistentId = 4242;
            root.Points.Add(new TrajectoryPoint { ut = 0.0, altitude = 90000, bodyName = "Minmus" });
            root.Points.Add(new TrajectoryPoint { ut = 249.0, altitude = 2000, bodyName = "Minmus" });
            root.Points.Add(new TrajectoryPoint { ut = 250.0, altitude = 10, bodyName = "Minmus" });
            root.Points.Add(new TrajectoryPoint { ut = 500.0, altitude = 10, bodyName = "Minmus" });
            root.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, startUT = 0.0, endUT = 250.0,
                frames = new List<TrajectoryPoint>(),
            });
            root.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, startUT = 250.0, endUT = 500.0,
                frames = new List<TrajectoryPoint>(),
            });
            root.ChildBranchPointId = "bp-dock";
        }

        private static RouteHarvestWindow NamedOreWindow(string id, double startUT, double endUT,
            double startOre, double endOre)
        {
            RouteHarvestWindow w = OreHarvestWindow(startUT, endUT, startOre, endOre);
            w.WindowId = id;
            return w;
        }

        private static string Dict(Dictionary<string, double> d)
        {
            if (d == null) return "<null>";
            return string.Join(",", d.OrderBy(k => k.Key, StringComparer.Ordinal)
                .Select(k => k.Key + "=" + k.Value.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        }

        private static string AnalysisFingerprint(RouteAnalysisResult r)
        {
            var parts = new List<string>
            {
                "status=" + r.Status,
                "eligible=" + r.IsEligible,
                "harvestOrigin=" + r.IsHarvestOrigin,
                "midTree=" + r.IsMidTreeDockedOrigin,
                "reject=" + (r.RejectDetail ?? "<null>"),
                "source=" + (r.SourceRecording?.RecordingId ?? "<null>"),
                "delivery=" + Dict(r.ResourceDeliveryManifest),
                "load=" + Dict(r.ResourceLoadManifest),
                "harvested=" + Dict(r.HarvestedManifest),
                "plausible=" + Dict(r.PlausibleHarvestedManifest),
                "caps=" + (r.HarvestCaps?.Count ?? -1),
                "firstHarvest=" + (r.FirstHarvestWindow?.WindowId ?? "<null>"),
                "stops=" + (r.Stops?.Count ?? -1),
            };
            if (r.Stops != null)
                foreach (RouteAnalysisStop s in r.Stops)
                    parts.Add("stop " + (s.ConnectionWindow?.WindowId ?? "<null>") + " dock=" + s.DockUT
                        + " src=" + (s.SourceRecording?.RecordingId ?? "<null>")
                        + " delivery=" + Dict(s.ResourceDeliveryManifest) + " load=" + Dict(s.ResourceLoadManifest));
            return string.Join("\n", parts);
        }

        private static string RouteDefinition(RouteAnalysisResult analysis, RecordingTree tree)
        {
            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree,
                new RouteBuilder.RouteCreationInputs { Name = "Split Miner", DispatchIntervalSeconds = 600.0 },
                Game.Modes.SANDBOX, () => "route-split-miner");
            Assert.NotNull(outcome.Route);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(outcome.Route, node);
            // The source refs' proof hashes fingerprint each recording's own route data, the
            // windows included, so they differ by construction; every other key must not.
            return string.Join("\n", node.ToString().Split('\n')
                .Where(l => !l.Contains("routeProofHash")));
        }

        // catches: a split that keeps the harvest windows (step A) changing what a KSC-launched
        // miner cut by the optimizer analyzes to - its verdict, origin kind, delivery and load
        // manifests, stops, harvest fields - or the route built from it, compared with the same
        // cut tree with every window dropped (what every split did before step A). Also pins
        // that the windows really survived and that the run manifests are gone (the legacy
        // gate), so the equality is not vacuous.
        [Fact]
        public void AnalyzeTree_KscMinerCutByTheOptimizer_AnalyzesAndBuildsAsWhenTheSplitDroppedTheWindows()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            try
            {
                RecordingTree tree = BuildDrillRunTree(
                    out Recording root, out Recording merge,
                    rootStartOre: 0.0, dockOre: 120.0, undockOre: 20.0,
                    kscOrigin: true);
                AddCoastThenLandedFlight(root);
                root.RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    NamedOreWindow("hw-coast", 100.0, 200.0, 0.0, 10.0),
                    NamedOreWindow("hw-straddle", 200.0, 300.0, 10.0, 40.0),
                    NamedOreWindow("hw-landed", 300.0, 450.0, 40.0, 120.0),
                };

                // Uncut, the miner takes the harvest-data path (sanity for the fixture).
                RouteAnalysisResult uncut = RouteAnalysisEngine.AnalyzeTree(tree);
                Assert.True(uncut.IsEligible, "uncut " + uncut.Status);
                Assert.NotNull(uncut.HarvestedManifest);

                RecordingStore.AddCommittedTreeForTesting(tree);
                RecordingStore.AddRecordingWithTreeForTesting(root);
                RecordingStore.AddRecordingWithTreeForTesting(merge);
                CommittedListOptimizer.RunOptimizationPass();

                RecordingTree stored = RecordingStore.FindCommittedTreeById(tree.Id);
                Assert.Equal(3, stored.Recordings.Count);
                Recording head = stored.Recordings["drill-root"];
                Recording tail = stored.Recordings.Values.Single(r =>
                    r.RecordingId != "drill-root" && r.RecordingId != "drill-merge");
                Assert.Equal(250.0, tail.StartUT);
                Assert.Equal(new[] { "hw-coast", "hw-straddle" },
                    head.RouteHarvestWindows.Select(w => w.WindowId).ToArray());
                Assert.Equal(new[] { "hw-landed" }, tail.RouteHarvestWindows.Select(w => w.WindowId).ToArray());
                Assert.Null(head.RouteRunManifest);
                Assert.Null(tail.RouteRunManifest);

                logLines.Clear();
                RouteAnalysisResult withWindows = RouteAnalysisEngine.AnalyzeTree(stored);
                string withWindowsRoute = RouteDefinition(withWindows, stored);
                Assert.Contains(logLines, l => l.Contains("lineage unresolved/manifest missing -> legacy analysis"));

                var held = stored.Recordings.Values.ToDictionary(r => r.RecordingId, r => r.RouteHarvestWindows);
                foreach (Recording r in stored.Recordings.Values) r.RouteHarvestWindows = null;
                RouteAnalysisResult windowsDropped = RouteAnalysisEngine.AnalyzeTree(stored);
                string windowsDroppedRoute = RouteDefinition(windowsDropped, stored);
                foreach (Recording r in stored.Recordings.Values) r.RouteHarvestWindows = held[r.RecordingId];

                Assert.True(withWindows.IsEligible, "cut " + withWindows.Status);
                Assert.False(withWindows.IsHarvestOrigin);
                Assert.Null(withWindows.HarvestedManifest);
                Assert.Equal(AnalysisFingerprint(windowsDropped), AnalysisFingerprint(withWindows));
                Assert.Equal(windowsDroppedRoute, withWindowsRoute);
            }
            finally
            {
                RecordingStore.ResetForTesting();
                RouteStore.ResetForTesting();
            }
        }
    }
}
