using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Pins the M2 gain-side flow-closure check (plan D6) and the D5
    /// boundary-bridging scope rules (review BLOCKER 1). Fixtures model the
    /// two canonical mining runs:
    /// <list type="bullet">
    ///   <item>the DEPOT run - recording starts DOCKED to the depot (combined
    ///   root), undocks (split child = the transport), drills, docks at the
    ///   colony (merge child carries the window);</item>
    ///   <item>the KSC run - launch recording is the root, drills, docks at
    ///   the colony.</item>
    /// </list>
    /// </summary>
    [Collection("Sequential")]
    public class RouteHarvestAnalysisTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        // Canonical part pids: 100 = transport, 200 = origin depot tank,
        // 300 = colony endpoint part.
        private const uint TransportPid = 100;
        private const uint DepotPid = 200;
        private const uint ColonyPid = 300;
        private const double DockUT = 500.0;
        private const double UndockUT = 600.0;

        public RouteHarvestAnalysisTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
        }

        public void Dispose()
        {
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Fixture helpers
        // ------------------------------------------------------------------

        private static ResourceAmount RA(double amount, double max = 1000.0)
        {
            return new ResourceAmount { amount = amount, maxAmount = max };
        }

        private static Dictionary<string, ResourceAmount> Ore(double amount)
        {
            return new Dictionary<string, ResourceAmount> { ["Ore"] = RA(amount) };
        }

        private static RouteRunCargoManifest CompleteManifest(
            uint[] pids,
            Dictionary<string, ResourceAmount> start,
            Dictionary<string, ResourceAmount> end)
        {
            return new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint>(pids),
                StartTransportResources = start,
                EndTransportResources = end,
                EndCaptured = true
            };
        }

        private static RouteHarvestWindow HarvestWindow(
            double startUT, double endUT,
            Dictionary<string, ResourceAmount> start,
            Dictionary<string, ResourceAmount> end,
            bool openedAtStart = false, bool closedAtStop = false,
            string body = "Minmus", int situation = 1)
        {
            return new RouteHarvestWindow
            {
                WindowId = "hw-" + startUT,
                StartUT = startUT,
                EndUT = endUT,
                OpenedAtRecordingStart = openedAtStart,
                ClosedAtRecordingStop = closedAtStop,
                StartTransportResources = start,
                EndTransportResources = end,
                BodyName = body,
                Latitude = 10.0,
                Longitude = 20.0,
                Altitude = 30.0,
                SituationAtOpen = situation
            };
        }

        // Delivery window at the colony: transport-scoped manifests are the
        // gain-check inputs (dockOre = transport contents AT dock).
        private static RouteConnectionWindow ColonyWindow(
            double dockOre, double undockOre,
            double endpointDockOre = 0.0, double endpointUndockOre = -1.0)
        {
            if (endpointUndockOre < 0.0)
                endpointUndockOre = endpointDockOre + (dockOre - undockOre);
            return new RouteConnectionWindow
            {
                WindowId = "colony-window",
                DockUT = DockUT,
                UndockUT = UndockUT,
                TransferTargetVesselPid = 9001,
                TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = new List<uint> { TransportPid },
                EndpointPartPersistentIds = new List<uint> { ColonyPid },
                DockTransportResources = Ore(dockOre),
                UndockTransportResources = Ore(undockOre),
                DockEndpointResources = Ore(endpointDockOre),
                UndockEndpointResources = Ore(endpointUndockOre),
                EndpointAtDock = new RouteEndpoint
                {
                    VesselPersistentId = 9001,
                    BodyName = "Minmus",
                    Latitude = 1.0,
                    Longitude = 2.0,
                    Altitude = 3.0,
                    IsSurface = true
                },
                TransferEndpointSituation = 1
            };
        }

        /// <summary>
        /// Depot-run tree: root = combined depot+transport (scope
        /// {100, 200}), Undock BP, solo = transport alone (scope {100}),
        /// Dock BP, merge = transport+colony (scope {100, 300}) carrying the
        /// window. UTs: root 0, solo 100, merge 500 (== DockUT).
        /// </summary>
        private static RecordingTree BuildDepotTree(
            out Recording root, out Recording solo, out Recording merge,
            double rootStartOre = 0.0)
        {
            root = new Recording
            {
                RecordingId = "root",
                TreeId = "tree-depot",
                ExplicitStartUT = 0.0,
                ExplicitEndUT = 100.0,
                RouteOriginProof = new RouteOriginProof { StartDockedOriginVesselPid = 7777 },
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, DepotPid }, Ore(rootStartOre), Ore(rootStartOre))
            };
            solo = new Recording
            {
                RecordingId = "solo",
                TreeId = "tree-depot",
                ExplicitStartUT = 100.0,
                ExplicitEndUT = 500.0,
                ParentBranchPointId = "bp-undock",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid }, Ore(0.0), Ore(120.0))
            };
            merge = new Recording
            {
                RecordingId = "merge",
                TreeId = "tree-depot",
                ExplicitStartUT = DockUT,
                ExplicitEndUT = UndockUT,
                ParentBranchPointId = "bp-dock",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, ColonyPid }, Ore(120.0), Ore(120.0))
            };

            var tree = new RecordingTree
            {
                Id = "tree-depot",
                RootRecordingId = root.RecordingId,
                ActiveRecordingId = merge.RecordingId
            };
            tree.AddOrReplaceRecording(root);
            tree.AddOrReplaceRecording(solo);
            tree.AddOrReplaceRecording(merge);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-undock",
                UT = 100.0,
                Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { root.RecordingId },
                ChildRecordingIds = new List<string> { solo.RecordingId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock",
                UT = DockUT,
                Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { solo.RecordingId },
                ChildRecordingIds = new List<string> { merge.RecordingId }
            });
            return tree;
        }

        /// <summary>
        /// KSC-run tree: root = launch (scope {100}), Dock BP, merge (scope
        /// {100, 300}) carrying the window.
        /// </summary>
        private static RecordingTree BuildKscTree(
            out Recording root, out Recording merge,
            double rootStartOre = 0.0, double rootEndOre = 120.0)
        {
            root = new Recording
            {
                RecordingId = "root",
                TreeId = "tree-ksc",
                ExplicitStartUT = 0.0,
                ExplicitEndUT = DockUT,
                StartBodyName = "Kerbin",
                LaunchSiteName = "LaunchPad",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid }, Ore(rootStartOre), Ore(rootEndOre))
            };
            merge = new Recording
            {
                RecordingId = "merge",
                TreeId = "tree-ksc",
                ExplicitStartUT = DockUT,
                ExplicitEndUT = UndockUT,
                ParentBranchPointId = "bp-dock",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, ColonyPid }, Ore(rootEndOre), Ore(rootEndOre))
            };
            var tree = new RecordingTree
            {
                Id = "tree-ksc",
                RootRecordingId = root.RecordingId,
                ActiveRecordingId = merge.RecordingId
            };
            tree.AddOrReplaceRecording(root);
            tree.AddOrReplaceRecording(merge);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock",
                UT = DockUT,
                Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { root.RecordingId },
                ChildRecordingIds = new List<string> { merge.RecordingId }
            });
            return tree;
        }

        private static HashSet<uint> WindowScope()
        {
            return new HashSet<uint> { TransportPid };
        }

        // ------------------------------------------------------------------
        // Lineage
        // ------------------------------------------------------------------

        // catches: a merge branch point with both a transport parent and the
        // endpoint's background parent picking the wrong leg (the depot/colony
        // BG recording must never enter the transport lineage).
        [Fact]
        public void CollectTransportLineage_DisambiguatesMergeParentsByPartPids()
        {
            RecordingTree tree = BuildDepotTree(out Recording root, out Recording solo, out Recording merge);
            var colonyBg = new Recording
            {
                RecordingId = "colony-bg",
                TreeId = tree.Id,
                ExplicitStartUT = 50.0,
                ExplicitEndUT = DockUT,
                RouteRunManifest = CompleteManifest(new[] { ColonyPid }, Ore(500.0), Ore(500.0))
            };
            tree.AddOrReplaceRecording(colonyBg);
            tree.BranchPoints[1].ParentRecordingIds.Add(colonyBg.RecordingId);

            List<RouteHarvestAnalysis.LineageLeg> lineage =
                RouteHarvestAnalysis.CollectTransportLineage(
                    tree, merge, WindowScope(), out string fallback);

            Assert.Null(fallback);
            Assert.NotNull(lineage);
            Assert.Equal(3, lineage.Count);
            Assert.Equal("root", lineage[0].Rec.RecordingId);
            Assert.Equal("solo", lineage[1].Rec.RecordingId);
            Assert.Equal("merge", lineage[2].Rec.RecordingId);
        }

        // catches: scope ambiguity resolved by picking the larger overlap
        // (pids are craft-baked, not launch-unique) instead of degrading.
        [Fact]
        public void CollectTransportLineage_AmbiguousLineage_FallsBackLegacy_Logs()
        {
            RecordingTree tree = BuildDepotTree(out _, out Recording solo, out Recording merge);
            // Second dock parent whose scope ALSO overlaps the transport pid.
            var phantom = new Recording
            {
                RecordingId = "phantom",
                TreeId = tree.Id,
                ExplicitStartUT = 60.0,
                ExplicitEndUT = DockUT,
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, ColonyPid }, Ore(0.0), Ore(0.0))
            };
            tree.AddOrReplaceRecording(phantom);
            tree.BranchPoints[1].ParentRecordingIds.Add(phantom.RecordingId);

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.LegacyFallback, result.Outcome);
            Assert.Contains("ambiguous-merge-parents", result.LegacyReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") &&
                l.Contains("legacy analysis") &&
                l.Contains("ambiguous-merge-parents"));
        }

        // ------------------------------------------------------------------
        // Gain verdicts
        // ------------------------------------------------------------------

        // catches: a fully-witnessed harvest gain failing the check (the
        // scenario-family-4 happy path at the pure level).
        [Fact]
        public void CheckTransportGains_CoveredGain_Ok()
        {
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge);
            root.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(150.0, 400.0, Ore(0.0), Ore(120.0))
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, result.Outcome);
            Assert.NotNull(result.HarvestedManifest);
            Assert.Equal(120.0, result.HarvestedManifest["Ore"], 6);
            Assert.NotNull(result.FirstHarvestWindow);
            Assert.Equal(150.0, result.FirstHarvestWindow.StartUT);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("gains covered"));
        }

        // catches: an unwitnessed gain admitted, or the reject not naming the
        // resource and quantities.
        [Fact]
        public void CheckTransportGains_UncoveredGain_NamesResourceAndQuantity()
        {
            RecordingTree tree = BuildKscTree(out _, out Recording merge);
            // No harvest windows anywhere.

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal("Ore", result.RejectResource);
            Assert.Equal(120.0, result.RejectGained, 6);
            Assert.Equal(0.0, result.RejectHarvested, 6);
            Assert.Equal("Ore: 120.0 gained, 0.0 harvested", result.RejectDetail);
        }

        // catches (CHEAT-INFINITE-PROPELLANT-SUPPLY-ROUTE): a harvest made with
        // Infinite propellant / electricity on covering the gain, so a route would
        // repeat converter output whose inputs were never drained.
        [Fact]
        public void CheckTransportGains_FreeInputsCheatHarvest_RejectsAndSaysWhy()
        {
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge);
            RouteHarvestWindow cheat = HarvestWindow(150.0, 400.0, Ore(0.0), Ore(120.0));
            cheat.FreeInputsCheat = true;
            root.RouteHarvestWindows = new List<RouteHarvestWindow> { cheat };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal(1, result.FreeInputsCheatSkipped);
            Assert.Equal("Ore", result.RejectResource);
            Assert.Equal(0.0, result.RejectHarvested, 6);
            Assert.Equal("Ore: 120.0 gained, 0.0 harvested" + RouteHarvestAnalysis.FreeInputsCheatDetailNote,
                result.RejectDetail);
            Assert.Null(result.FirstHarvestWindow);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("not credited")
                && l.Contains("Infinite propellant or Infinite electricity"));
        }

        // catches: a chain-boundary catch-up burst (leg N end < leg N+1
        // start) not bridging even though a converter was witnessed active at
        // the boundary - the run would falsely reject.
        [Fact]
        public void CheckTransportGains_BoundaryDelta_BridgedWhenWindowOpenAtBoundary()
        {
            RecordingTree tree = BuildChainKscTree(
                out Recording leg1, out Recording leg2, out Recording merge,
                leg1EndOre: 50.0, leg2StartOre: 80.0);
            // Leg 1 drilled 0 -> 50 and its window closed at the chain stop;
            // leg 2 reopened at start and drilled 80 -> 120. The +30 boundary
            // delta is the catch-up burst the bridge must credit.
            leg1.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(150.0, 300.0, Ore(0.0), Ore(50.0), closedAtStop: true)
            };
            leg2.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(300.0, 450.0, Ore(80.0), Ore(120.0), openedAtStart: true)
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, result.Outcome);
            // 50 (leg1 window) + 30 (bridged boundary) + 40 (leg2 window).
            Assert.Equal(120.0, result.HarvestedManifest["Ore"], 6);
        }

        // catches (HARVEST-ROUTE-PLAUSIBILITY-CAP): a catch-up burst bridged
        // across a zero-length chain seam credited per run. The seam has no
        // elapsed time, so its plausible share is 0; the windows (150 s and
        // 150 s at 1 Ore/s, limit 225 each) are not capped. The witnessed total
        // still covers the gain.
        [Fact]
        public void CheckTransportGains_BoundaryBurst_PlausibleShareIsRateTimesGap()
        {
            RecordingTree tree = BuildChainKscTree(
                out Recording leg1, out Recording leg2, out Recording merge,
                leg1EndOre: 50.0, leg2StartOre: 80.0);
            var rates = new Dictionary<string, double> { ["Ore"] = 1.0 };
            RouteHarvestWindow w1 = HarvestWindow(150.0, 300.0, Ore(0.0), Ore(50.0), closedAtStop: true);
            w1.PlausibleRates = rates;
            RouteHarvestWindow w2 = HarvestWindow(300.0, 450.0, Ore(80.0), Ore(120.0), openedAtStart: true);
            w2.PlausibleRates = rates;
            leg1.RouteHarvestWindows = new List<RouteHarvestWindow> { w1 };
            leg2.RouteHarvestWindows = new List<RouteHarvestWindow> { w2 };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, result.Outcome);
            Assert.Equal(120.0, result.HarvestedManifest["Ore"], 6);
            Assert.Equal(90.0, result.PlausibleHarvestedManifest["Ore"], 6);
            Assert.Single(result.HarvestCaps);
            Assert.Equal(120.0, result.HarvestCaps[0].Recorded, 6);
            Assert.Equal(90.0, result.HarvestCaps[0].Cap, 6);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("plausibility cap applies") && l.Contains("Ore:recorded=120"));
        }

        // ------------------------------------------------------------------
        // The recorder stops and starts while the drills run (todo
        // MINER-ROUTE-NOT-OFFERED): a quickload inside one recording, and a
        // switch away and back that starts a continuation leg.
        // ------------------------------------------------------------------

        // catches: a run rejected as an untracked gain because the player
        // quickloaded while mining. The save's window ends at UT 200 with 50 Ore,
        // the resumed recorder's starts at UT 210 with 55.
        [Fact]
        public void CheckTransportGains_QuickloadWhileMining_CreditsTheSecondsBetweenTheWindows()
        {
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge);
            var rates = new Dictionary<string, double> { ["Ore"] = 1.0 };
            RouteHarvestWindow saved = HarvestWindow(150.0, 200.0, Ore(0.0), Ore(50.0), closedAtStop: true);
            saved.PlausibleRates = rates;
            RouteHarvestWindow resumed = HarvestWindow(210.0, 300.0, Ore(55.0), Ore(120.0), openedAtStart: true);
            resumed.PlausibleRates = rates;
            root.RouteHarvestWindows = new List<RouteHarvestWindow> { resumed, saved };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, result.Outcome);
            Assert.Equal(120.0, result.HarvestedManifest["Ore"], 6);
            Assert.Equal(120.0, result.PlausibleHarvestedManifest["Ore"], 6);
        }

        // catches: cargo that came aboard between two windows credited as mined where no
        // converter ran across the gap, or beyond what the converters could make in it.
        [Theory]
        [InlineData(true, true, false, 5.0, 5.0)]
        [InlineData(true, false, false, 0.0, 0.0)]  // the second window opened by itself: the drill stood still between
        [InlineData(false, true, false, 0.0, 0.0)]  // the first one closed by itself
        [InlineData(true, true, true, 0.0, 0.0)]    // free-inputs cheat
        public void CollectResumedWindowGains_NeedsBothRecorderEdges(
            bool closedAtStop, bool openedAtStart, bool cheat, double witnessed, double plausible)
        {
            RouteHarvestWindow a = HarvestWindow(150.0, 200.0, Ore(0.0), Ore(50.0), closedAtStop: closedAtStop);
            a.FreeInputsCheat = cheat;
            RouteHarvestWindow b = HarvestWindow(210.0, 300.0, Ore(55.0), Ore(120.0), openedAtStart: openedAtStart);

            List<RouteHarvestAnalysis.BridgedHarvestGain> gains = RouteHarvestAnalysis.CollectResumedWindowGains(
                new List<RouteHarvestWindow> { a, b }, 0.0, DockUT);

            Assert.Equal(witnessed > 0.0 ? 1 : 0, gains.Count);
            if (gains.Count == 1)
            {
                Assert.Equal(witnessed, gains[0].Witnessed["Ore"], 6);
                Assert.Equal(plausible, gains[0].Plausible["Ore"], 6);
                Assert.Equal(210.0, gains[0].BoundaryUT);
            }
        }

        [Fact]
        public void CollectResumedWindowGains_LimitsToTheRateOverTheGap_AndToTheRunsWindows()
        {
            var rates = new Dictionary<string, double> { ["Ore"] = 1.0 };
            RouteHarvestWindow a = HarvestWindow(150.0, 200.0, Ore(0.0), Ore(50.0), closedAtStop: true);
            a.PlausibleRates = rates;
            RouteHarvestWindow b = HarvestWindow(210.0, 300.0, Ore(110.0), Ore(120.0), openedAtStart: true);
            b.PlausibleRates = rates;
            var windows = new List<RouteHarvestWindow> { a, b };

            RouteHarvestAnalysis.BridgedHarvestGain gain = Assert.Single(
                RouteHarvestAnalysis.CollectResumedWindowGains(windows, 0.0, DockUT));
            Assert.Equal(60.0, gain.Witnessed["Ore"], 6);
            Assert.Equal(10.0 * RouteHarvestCapture.PlausibilityMargin, gain.Plausible["Ore"], 6);

            // A window that starts after the dock belongs to the next part of the flight.
            Assert.Empty(RouteHarvestAnalysis.CollectResumedWindowGains(windows, 0.0, 205.0));
            // Two readings that overlap have no seconds between them.
            b.StartUT = 190.0;
            Assert.Empty(RouteHarvestAnalysis.CollectResumedWindowGains(windows, 0.0, DockUT));
        }

        // The flight of the playtest: mine, switch away while the drills run, switch back 50 s
        // later (the continuation leg starts), mine on, dock. Both legs measured, so the run is
        // covered: 50 + 30 while away + 40. The same when the ship dropped a stage in its first
        // leg, whose manifest names the parts of the launch.
        // catches: the bridge wanting equal part sets where the anchor walk takes fewer parts,
        // which refused such a flight as an untracked gain.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CheckTransportGains_SwitchAwayAndBackWhileMining_Covered(bool droppedAStage)
        {
            RecordingTree tree = BuildChainKscTree(
                out Recording leg1, out Recording leg2, out Recording merge,
                leg1EndOre: 50.0, leg2StartOre: 80.0);
            if (droppedAStage)
                leg1.RouteRunManifest.TransportPartPersistentIds.Add(777u);
            leg2.ParentRecordingId = null;
            leg2.ParentBranchPointId = "bp-switch";
            leg2.ExplicitStartUT = 350.0;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-switch",
                UT = 300.0,
                Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { leg1.RecordingId },
                ChildRecordingIds = new List<string> { leg2.RecordingId }
            });
            leg1.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(150.0, 300.0, Ore(0.0), Ore(50.0), closedAtStop: true)
            };
            leg2.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(350.0, 450.0, Ore(80.0), Ore(120.0), openedAtStart: true)
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, result.Outcome);
            Assert.Equal(120.0, result.HarvestedManifest["Ore"], 6);

            // What the game did before: the first leg's windows and manifest end were lost.
            leg1.RouteHarvestWindows = null;
            leg1.RouteRunManifest.EndCaptured = false;
            leg1.RouteRunManifest.EndTransportResources = null;
            Assert.NotEqual(HarvestGainOutcome.Covered, RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic).Outcome);
        }

        // A boundary window without rates leaves the bridge uncapped.
        [Fact]
        public void CheckTransportGains_BoundaryWindowWithoutRates_BridgeUncapped()
        {
            RecordingTree tree = BuildChainKscTree(
                out Recording leg1, out Recording leg2, out Recording merge,
                leg1EndOre: 50.0, leg2StartOre: 80.0);
            RouteHarvestWindow w1 = HarvestWindow(150.0, 300.0, Ore(0.0), Ore(50.0), closedAtStop: true);
            RouteHarvestWindow w2 = HarvestWindow(300.0, 450.0, Ore(80.0), Ore(120.0), openedAtStart: true);
            w2.PlausibleRates = new Dictionary<string, double> { ["Ore"] = 1.0 };
            leg1.RouteHarvestWindows = new List<RouteHarvestWindow> { w1 };
            leg2.RouteHarvestWindows = new List<RouteHarvestWindow> { w2 };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(120.0, result.PlausibleHarvestedManifest["Ore"], 6);
            Assert.Empty(result.HarvestCaps);
        }

        [Fact]
        public void ClampDeliveriesToPlausibleHarvest_SharesBudgetInStopOrder()
        {
            var first = new Dictionary<string, double> { ["Ore"] = 60.0, ["LiquidFuel"] = 10.0 };
            var second = new Dictionary<string, double> { ["Ore"] = 40.0 };
            var plausible = new Dictionary<string, double> { ["Ore"] = 75.0, ["LiquidFuel"] = 10.0 };

            List<HarvestCapEntry> caps = RouteHarvestAnalysis.ClampDeliveriesToPlausibleHarvest(
                new List<Dictionary<string, double>> { first, second }, plausible);

            Assert.Equal(60.0, first["Ore"], 6);
            Assert.Equal(10.0, first["LiquidFuel"], 6);
            Assert.Equal(15.0, second["Ore"], 6);
            Assert.Single(caps);
            Assert.Equal(100.0, caps[0].Recorded, 6);
            Assert.Equal(75.0, caps[0].Cap, 6);
        }

        // A stop whose share drops to nothing loses the resource rather than
        // carrying a zero delivery; a null plausible manifest changes nothing.
        [Fact]
        public void ClampDeliveriesToPlausibleHarvest_ExhaustedBudget_RemovesResource()
        {
            var first = new Dictionary<string, double> { ["Ore"] = 50.0 };
            var second = new Dictionary<string, double> { ["Ore"] = 40.0 };

            RouteHarvestAnalysis.ClampDeliveriesToPlausibleHarvest(
                new List<Dictionary<string, double>> { first, second },
                new Dictionary<string, double> { ["Ore"] = 50.0 });

            Assert.Equal(50.0, first["Ore"], 6);
            Assert.False(second.ContainsKey("Ore"));

            var untouched = new Dictionary<string, double> { ["Ore"] = 50.0 };
            Assert.Empty(RouteHarvestAnalysis.ClampDeliveriesToPlausibleHarvest(
                new List<Dictionary<string, double>> { untouched }, null));
            Assert.Equal(50.0, untouched["Ore"], 6);
        }

        // ------------------------------------------------------------------
        // HARVEST-WINDOW-EDGE-FRAME: one physics frame of production lands
        // before the harvest poll reads the window's start manifest (MINE-5b's
        // first flight: gained 3.0634875677206495, harvested 3.0634523481529912,
        // a 3.52e-5 gap that is MINE-5a's measured rate 0.0017610771798682616 x
        // 0.0200 s). Synthetic numbers below: drills at 0.012 Ore/s over a 250 s
        // window witness 3.0 Ore, one 0.02 s frame is 2.4e-4 Ore.
        // ------------------------------------------------------------------

        private const double EdgeRate = 0.012;
        private const double OneFrameOre = EdgeRate * 0.02;

        private static RouteHarvestWindow EdgeFrameWindow(double startOre, double endOre, bool withRates = true)
        {
            RouteHarvestWindow w = HarvestWindow(150.0, 400.0, Ore(startOre), Ore(endOre));
            if (withRates)
                w.PlausibleRates = new Dictionary<string, double> { ["Ore"] = EdgeRate };
            return w;
        }

        // catches: a window whose start manifest already carries one frame of
        // production (the gain is anchored before it) rejecting the whole run
        // as an untracked cargo gain; and the fix inflating the witnessed or
        // plausible manifests the D8 debit reduction and the route credit read.
        [Fact]
        public void CheckTransportGains_OpenEdgeFrameBeforeStartRead_CoveredWithoutInflatingManifests()
        {
            double dockOre = 3.0 + OneFrameOre;
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge,
                rootStartOre: 0.0, rootEndOre: dockOre);
            root.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                EdgeFrameWindow(OneFrameOre, dockOre)
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(dockOre, 0.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, result.Outcome);
            Assert.Equal(3.0, result.HarvestedManifest["Ore"], 9);
            Assert.Equal(3.0, result.PlausibleHarvestedManifest["Ore"], 9);
            Assert.Empty(result.HarvestCaps);
            // The edge slack is the verdict's only extra term: rate x 1.5 x 0.08 s x 2 edges.
            Assert.Equal(EdgeRate * RouteHarvestCapture.PlausibilityMargin
                    * RouteHarvestCapture.HarvestEdgeFrameSeconds * RouteHarvestCapture.HarvestWindowEdges,
                result.HarvestEdgeSlack["Ore"], 12);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("gains covered") && l.Contains("edgeSlackUsed=1"));
        }

        // catches: the edge slack masking a real untracked gain. A gap of a
        // full second of production at the window's rate is far outside two
        // physics frames and must keep rejecting.
        [Fact]
        public void CheckTransportGains_GapBeyondEdgeBound_StillRejects()
        {
            double gap = EdgeRate * 1.0;
            double dockOre = 3.0 + gap;
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge,
                rootStartOre: 0.0, rootEndOre: dockOre);
            root.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                EdgeFrameWindow(gap, dockOre)
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(dockOre, 0.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal("Ore", result.RejectResource);
            Assert.Equal(3.0, result.RejectHarvested, 9);
        }

        // catches: an unbounded window (an unmodeled converter, no rates)
        // granting edge slack. Without a rate there is no physical bound on a
        // frame's production (a catch-up burst can land in one frame), so the
        // check stays fail closed.
        [Fact]
        public void CheckTransportGains_OpenEdgeFrame_WindowWithoutRates_FailsClosed()
        {
            double dockOre = 3.0 + OneFrameOre;
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge,
                rootStartOre: 0.0, rootEndOre: dockOre);
            root.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                EdgeFrameWindow(OneFrameOre, dockOre, withRates: false)
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(dockOre, 0.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
        }

        // The per-window slack: rated routable resources only, open or unbounded
        // windows none.
        [Fact]
        public void ComputeWindowEdgeSlack_RatedClosedWindowOnly()
        {
            RouteHarvestWindow w = EdgeFrameWindow(0.0, 3.0);
            w.PlausibleRates["ElectricCharge"] = 5.0;
            Dictionary<string, double> slack = RouteHarvestCapture.ComputeWindowEdgeSlack(w);
            Assert.Equal(EdgeRate * 1.5 * 0.08 * 2, slack["Ore"], 12);
            Assert.False(slack.ContainsKey("ElectricCharge"));

            Assert.Empty(RouteHarvestCapture.ComputeWindowEdgeSlack(EdgeFrameWindow(0.0, 3.0, withRates: false)));
            RouteHarvestWindow open = EdgeFrameWindow(0.0, 3.0);
            open.EndTransportResources = null;
            Assert.Empty(RouteHarvestCapture.ComputeWindowEdgeSlack(open));
            Assert.Empty(RouteHarvestCapture.ComputeWindowEdgeSlack(null));
        }

        // catches (mirror direction): the edge slack letting the route credit
        // more than was witnessed, or reporting a "capped" route for a frame of
        // production. A delivery one frame above the plausible harvest is
        // trimmed to it, and no cap is reported; a delivery beyond the slack
        // still reports one.
        [Fact]
        public void ClampDeliveriesToPlausibleHarvest_WithinEdgeSlack_TrimsWithoutReportingCap()
        {
            var slack = new Dictionary<string, double> { ["Ore"] = 4 * OneFrameOre };
            var delivery = new Dictionary<string, double> { ["Ore"] = 3.0 + OneFrameOre };
            List<HarvestCapEntry> caps = RouteHarvestAnalysis.ClampDeliveriesToPlausibleHarvest(
                new List<Dictionary<string, double>> { delivery },
                new Dictionary<string, double> { ["Ore"] = 3.0 }, slack);
            Assert.Equal(3.0, delivery["Ore"], 12);
            Assert.Empty(caps);

            var beyond = new Dictionary<string, double> { ["Ore"] = 3.5 };
            caps = RouteHarvestAnalysis.ClampDeliveriesToPlausibleHarvest(
                new List<Dictionary<string, double>> { beyond },
                new Dictionary<string, double> { ["Ore"] = 3.0 }, slack);
            Assert.Equal(3.0, beyond["Ore"], 12);
            Assert.Single(caps);
        }

        // catches: a boundary delta bridged WITHOUT a window open at the
        // boundary - an unexplained between-leg gain must stay unaccounted.
        [Fact]
        public void CheckTransportGains_BoundaryDelta_UnbridgedFailsClosed()
        {
            RecordingTree tree = BuildChainKscTree(
                out Recording leg1, out Recording leg2, out Recording merge,
                leg1EndOre: 50.0, leg2StartOre: 80.0);
            // Windows exist but neither flags the boundary (closed mid-leg,
            // opened mid-leg) - bridge condition (c) fails.
            leg1.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(150.0, 250.0, Ore(0.0), Ore(50.0))
            };
            leg2.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(320.0, 450.0, Ore(80.0), Ore(120.0))
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal("Ore", result.RejectResource);
            Assert.Equal(120.0, result.RejectGained, 6);
            Assert.Equal(90.0, result.RejectHarvested, 6);
            Assert.Equal("Ore: 120.0 gained, 90.0 harvested", result.RejectDetail);
        }

        // BLOCKER-1 pin (plan D5 scope fix): the dock-merge child's start
        // manifest is scoped to the COMBINED transport+colony stack. Bridging
        // across the dock seam would credit the colony's entire inventory as
        // "harvested" - the false-admit + zero-debit exploit. The seam must
        // never be a bridge operand even when a window was open at the stop.
        [Fact]
        public void CheckTransportGains_DockSeam_NeverBridged_DepotContentsNotHarvested()
        {
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge);
            // Combined-stack start manifest at the dock: 620 Ore (transport's
            // 120 + the colony's 500). If the dock seam bridged, the +500
            // delta would cover any gain.
            merge.RouteRunManifest = CompleteManifest(
                new[] { TransportPid, ColonyPid }, Ore(620.0), Ore(620.0));
            // A stalled drill window closed at the root's stop satisfies the
            // would-be witness condition (c) - the seam must still not bridge.
            root.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(450.0, 499.0, Ore(120.0), Ore(120.0), closedAtStop: true)
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal("Ore", result.RejectResource);
            Assert.Equal(0.0, result.RejectHarvested, 6);
        }

        // catches (M2 review follow-up, MINOR 1): the window span filter is
        // INCLUSIVE (<= DockUT), so a window on the dock-merge child opened at
        // exactly DockUT (reachable via the mergeUT Planetarium fallback + a
        // same-frame birth) would credit post-dock COMBINED-STACK production
        // as harvested if the leg scan ran past the arrival leg. The scan is
        // bounded at arrivalIdx - the merge child's windows never enter the
        // sum.
        [Fact]
        public void CheckTransportGains_MergeChildWindowAtExactDockUT_DoesNotCount()
        {
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge);
            // No windows on the pre-dock lineage: the 120 Ore gain is
            // unwitnessed. The merge child carries a window opened at exactly
            // DockUT whose delta would fully cover the gain if counted.
            merge.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(DockUT, DockUT + 50.0, Ore(120.0), Ore(240.0))
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal("Ore", result.RejectResource);
            Assert.Equal(120.0, result.RejectGained, 6);
            Assert.Equal(0.0, result.RejectHarvested, 6);
            // The merge-child window must not even surface as the D7 endpoint.
            Assert.Null(result.FirstHarvestWindow);
        }

        // BLOCKER-1 scope pin: a later leg with a part the earlier one lacks (something
        // came aboard across the seam, and its cargo with it) must not bridge the boundary
        // delta even with the boundary witness flags set. The mirror, a part dropped before
        // the seam, can only lower the delta and bridges
        // (CheckTransportGains_SwitchAwayAndBackWhileMining_Covered).
        [Fact]
        public void CheckTransportGains_MismatchedPidScopeSeam_NotBridged()
        {
            RecordingTree tree = BuildChainKscTree(
                out Recording leg1, out Recording leg2, out Recording merge,
                leg1EndOre: 0.0, leg2StartOre: 100.0);
            // Leg 2 carries an extra part (150): the +100 may have come with it.
            leg2.RouteRunManifest = CompleteManifest(
                new[] { TransportPid, 150u }, Ore(100.0), Ore(100.0));
            leg2.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(300.0, 450.0, Ore(100.0), Ore(100.0), openedAtStart: true)
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(100.0, 0.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal("Ore", result.RejectResource);
            Assert.Equal(100.0, result.RejectGained, 6);
            Assert.Equal(0.0, result.RejectHarvested, 6);
        }

        // finding-6 pin: on the start-docked depot run the gain anchor is the
        // undock-split child (the first scope-matching leg), NOT the tree
        // root - the combined root's depot tanks must never mask gains.
        [Fact]
        public void CheckTransportGains_AnchorIsFirstScopeMatchingLeg_NotTreeRoot()
        {
            // The depot root starts STUFFED with ore (500). Anchored at the
            // root, the gain would read max(0, 120 - 500) = 0 and an
            // unwitnessed drill run would slip through (the inert check the
            // round-2 review caught).
            RecordingTree tree = BuildDepotTree(
                out Recording root, out Recording solo, out Recording merge,
                rootStartOre: 500.0);

            HarvestGainCheckResult uncovered = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, uncovered.Outcome);
            Assert.Equal(120.0, uncovered.RejectGained, 6);
            Assert.Equal("solo", uncovered.AnchorLeg.RecordingId);

            // With the drill witnessed on the solo leg the same run is covered.
            solo.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(150.0, 400.0, Ore(0.0), Ore(120.0))
            };
            HarvestGainCheckResult covered = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, covered.Outcome);
            Assert.Equal("solo", covered.AnchorLeg.RecordingId);
        }

        // D2 direction pin: an undefined-name positive gain counts as
        // UNACCOUNTED even when a window's raw deltas would cover it - the
        // harvested side is an admission-direction output and excludes
        // undefined names, so the check fails closed.
        [Fact]
        public void CheckTransportGains_UndefinedNameGain_Unaccounted()
        {
            ResourceTransferability.DefinitionLookupOverrideForTesting =
                CrpFixtures.DefinedLookup;
            RecordingTree tree = BuildKscTree(out Recording root, out Recording merge);
            string undefined = CrpFixtures.UninstalledModResource;
            root.RouteRunManifest = CompleteManifest(
                new[] { TransportPid },
                new Dictionary<string, ResourceAmount> { [undefined] = RA(0.0) },
                new Dictionary<string, ResourceAmount> { [undefined] = RA(80.0) });
            root.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(150.0, 400.0,
                    new Dictionary<string, ResourceAmount> { [undefined] = RA(0.0) },
                    new Dictionary<string, ResourceAmount> { [undefined] = RA(80.0) })
            };
            RouteConnectionWindow window = ColonyWindow(0.0, 0.0);
            window.DockTransportResources =
                new Dictionary<string, ResourceAmount> { [undefined] = RA(80.0) };
            window.UndockTransportResources =
                new Dictionary<string, ResourceAmount> { [undefined] = RA(80.0) };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, window, RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal(undefined, result.RejectResource);
            Assert.Equal(80.0, result.RejectGained, 6);
            Assert.Equal(0.0, result.RejectHarvested, 6);
        }

        // D3-rule-3 pin: a VOIDED manifest (BG transit cleared it to null)
        // degrades the whole tree to the legacy analysis.
        [Fact]
        public void CheckTransportGains_VoidedManifest_LegacyPath()
        {
            RecordingTree tree = BuildDepotTree(out _, out Recording solo, out Recording merge);
            solo.RouteRunManifest = null; // voided on background transition

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.LegacyFallback, result.Outcome);
            Assert.Contains("manifest-missing", result.LegacyReason);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") &&
                l.Contains("legacy analysis") &&
                l.Contains("manifest-missing"));
        }

        // catches: a pre-M2 recording (no run manifests at all) engaging the
        // gain check instead of degrading.
        [Fact]
        public void CheckTransportGains_NoRunManifest_LegacyPath()
        {
            RecordingTree tree = BuildDepotTree(out Recording root, out Recording solo, out Recording merge);
            root.RouteRunManifest = null;
            solo.RouteRunManifest = null;
            merge.RouteRunManifest = null;

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.LegacyFallback, result.Outcome);
        }

        // round-2 correction 5 pin: a start-only (ForceStop-shaped) manifest
        // is NOT complete - the presence gate requires both halves.
        [Fact]
        public void CheckTransportGains_StartOnlyManifest_LegacyPath()
        {
            RecordingTree tree = BuildDepotTree(out _, out Recording solo, out Recording merge);
            solo.RouteRunManifest.EndCaptured = false;

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.LegacyFallback, result.Outcome);
            Assert.Contains("manifest-incomplete", result.LegacyReason);
        }

        // AST-3 (2026-11-15): launch -> Klaw grab of a rock (Dock BP) -> drill the
        // held rock -> release (Undock BP) -> fly to the colony and deliver. The
        // drilled Ore is aboard when the released transport's leg starts, so an
        // anchor on that leg read it as zero gain and zero harvest, and the
        // undocked-start gate then refused the route (delivered 0.8, harvested 0).
        // The structural grapple hold is crossed: the anchor is the launch leg and
        // the hold's harvest window counts.
        private const uint RockPid = 400;

        private static RecordingTree BuildGrabDrillReleaseTree(
            out Recording launch, out Recording hold, out Recording released, out Recording merge,
            RouteConnectionKind holdKind = RouteConnectionKind.Grapple)
        {
            launch = new Recording
            {
                RecordingId = "launch", TreeId = "tree-rock",
                ExplicitStartUT = 0.0, ExplicitEndUT = 100.0,
                RouteRunManifest = CompleteManifest(new[] { TransportPid }, Ore(0.0), Ore(0.0))
            };
            hold = new Recording
            {
                RecordingId = "hold", TreeId = "tree-rock",
                ExplicitStartUT = 100.0, ExplicitEndUT = 200.0,
                ParentBranchPointId = "bp-grab",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, RockPid }, Ore(0.0), Ore(0.8)),
                RouteHarvestWindows = new List<RouteHarvestWindow>
                {
                    HarvestWindow(120.0, 150.0, Ore(0.0), Ore(0.8), body: "Kerbin", situation: 32)
                },
                RouteConnectionWindows = new List<RouteConnectionWindow>
                {
                    new RouteConnectionWindow
                    {
                        WindowId = "rock-grab", DockUT = 100.0, UndockUT = 200.0,
                        TransferKind = holdKind,
                        TransportPartPersistentIds = new List<uint> { TransportPid },
                        EndpointPartPersistentIds = new List<uint> { RockPid },
                        DockTransportResources = Ore(0.0),
                        UndockTransportResources = Ore(0.8),
                    }
                }
            };
            released = new Recording
            {
                RecordingId = "released", TreeId = "tree-rock",
                ExplicitStartUT = 200.0, ExplicitEndUT = DockUT,
                ParentBranchPointId = "bp-release",
                RouteRunManifest = CompleteManifest(new[] { TransportPid }, Ore(0.8), Ore(0.8))
            };
            merge = new Recording
            {
                RecordingId = "merge", TreeId = "tree-rock",
                ExplicitStartUT = DockUT, ExplicitEndUT = UndockUT,
                ParentBranchPointId = "bp-dock",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, ColonyPid }, Ore(0.8), Ore(0.0))
            };
            var tree = new RecordingTree
            {
                Id = "tree-rock", RootRecordingId = launch.RecordingId,
                ActiveRecordingId = merge.RecordingId
            };
            tree.AddOrReplaceRecording(launch);
            tree.AddOrReplaceRecording(hold);
            tree.AddOrReplaceRecording(released);
            tree.AddOrReplaceRecording(merge);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-grab", UT = 100.0, Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { launch.RecordingId },
                ChildRecordingIds = new List<string> { hold.RecordingId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-release", UT = 200.0, Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { hold.RecordingId },
                ChildRecordingIds = new List<string> { released.RecordingId }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock", UT = DockUT, Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { released.RecordingId },
                ChildRecordingIds = new List<string> { merge.RecordingId }
            });
            return tree;
        }

        [Fact]
        public void CheckTransportGains_OreDrilledOnAHeldRock_CountsAsHarvest()
        {
            RecordingTree tree = BuildGrabDrillReleaseTree(out _, out _, out _, out Recording merge);

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(0.8, 0.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.Covered, result.Outcome);
            Assert.Equal("launch", result.AnchorLeg.RecordingId);
            Assert.Equal(0.8, result.HarvestedManifest["Ore"], 6);
        }

        [Fact]
        public void CheckTransportGains_DockedHoldNotAGrapple_KeepsTheReleaseAsAnchor()
        {
            // The same shape with a docking-port hold is a real composition
            // change: the anchor stays after the Undock, as before.
            RecordingTree tree = BuildGrabDrillReleaseTree(
                out _, out _, out _, out Recording merge, RouteConnectionKind.DockingPort);

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(0.8, 0.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal("released", result.AnchorLeg.RecordingId);
            Assert.False(result.HarvestedManifest.ContainsKey("Ore")
                && result.HarvestedManifest["Ore"] > 0.0);
        }

        // round-2 correction 2b pin: pre-anchor windows (drilling while still
        // docked at the origin depot) must not inflate the harvested total.
        [Fact]
        public void CheckTransportGains_PreAnchorWindow_DoesNotInflateHarvested()
        {
            RecordingTree tree = BuildDepotTree(out Recording root, out Recording solo, out Recording merge);
            // Window on the combined ROOT (before the undock-split anchor at
            // UT 100): its delta must be excluded by the span filter.
            root.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                HarvestWindow(10.0, 90.0, Ore(0.0), Ore(120.0))
            };

            HarvestGainCheckResult result = RouteHarvestAnalysis.CheckTransportGains(
                tree, merge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);

            Assert.Equal(HarvestGainOutcome.UntrackedGain, result.Outcome);
            Assert.Equal(0.0, result.RejectHarvested, 6);
        }

        // ------------------------------------------------------------------
        // A payload dropped by a staging the vessel flew on past, after an
        // atmosphere-exit split (SplitParentLinks moves that staging onto the
        // later segment)
        // ------------------------------------------------------------------

        // Stack launches at 0, drops the payload at UT 200 (a decouple it flies on
        // past) and keeps flying to 400; the payload docks at the colony (500).
        // With split=true the stack is cut at its atmosphere exit (UT 100) and the
        // staging names the later segment, as the optimizer now writes it.
        private static RecordingTree BuildFlownPastPayloadTree(bool split, out Recording merge)
        {
            var stack = new Recording
            {
                RecordingId = "stack", TreeId = "tree-payload",
                ExplicitStartUT = 0.0, ExplicitEndUT = 400.0,
                StartBodyName = "Kerbin", LaunchSiteName = "LaunchPad",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, DepotPid }, Ore(0.0), Ore(0.0))
            };
            var payload = new Recording
            {
                RecordingId = "payload", TreeId = "tree-payload",
                ExplicitStartUT = 200.0, ExplicitEndUT = DockUT,
                ParentBranchPointId = "bp-stage",
                RouteRunManifest = CompleteManifest(new[] { TransportPid }, Ore(0.0), Ore(120.0))
            };
            merge = new Recording
            {
                RecordingId = "merge", TreeId = "tree-payload",
                ExplicitStartUT = DockUT, ExplicitEndUT = UndockUT,
                ParentBranchPointId = "bp-dock",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, ColonyPid }, Ore(120.0), Ore(120.0))
            };
            var tree = new RecordingTree
            {
                Id = "tree-payload", RootRecordingId = "stack", ActiveRecordingId = "merge"
            };
            tree.AddOrReplaceRecording(stack);
            tree.AddOrReplaceRecording(payload);
            tree.AddOrReplaceRecording(merge);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-stage", UT = 200.0, Type = BranchPointType.JointBreak, SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "stack" },
                ChildRecordingIds = new List<string> { "payload" }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock", UT = DockUT, Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { "payload" },
                ChildRecordingIds = new List<string> { "merge" }
            });
            if (split)
            {
                stack.ExplicitEndUT = 100.0;
                stack.ChainId = "stack-chain";
                stack.ChainIndex = 0;
                var tail = new Recording
                {
                    RecordingId = "stack-tail", TreeId = "tree-payload",
                    ExplicitStartUT = 100.0, ExplicitEndUT = 400.0,
                    ChainId = "stack-chain", ChainIndex = 1,
                    RouteRunManifest = CompleteManifest(
                        new[] { TransportPid, DepotPid }, Ore(0.0), Ore(0.0))
                };
                SplitParentLinks.RepointToTail(tree, "stack", tail, 100.0, null, "test");
                tree.AddOrReplaceRecording(tail);
                Assert.Equal(new[] { "stack-tail" }, tree.BranchPoints[0].ParentRecordingIds);
            }
            return tree;
        }

        // catches: the lineage walk stopping at the later segment of a split (it has
        // no branch point and no parent link of its own) once the staging that dropped
        // the payload names it, instead of reaching the launch as it does unsplit.
        [Fact]
        public void CollectTransportLineage_FlownPastStagingAfterASplit_ReachesTheLaunch()
        {
            RecordingTree flat = BuildFlownPastPayloadTree(false, out Recording flatMerge);
            List<RouteHarvestAnalysis.LineageLeg> unsplit =
                RouteHarvestAnalysis.CollectTransportLineage(flat, flatMerge, WindowScope(), out string f1);
            Assert.Null(f1);
            Assert.Equal(new[] { "stack", "payload", "merge" },
                unsplit.ConvertAll(l => l.Rec.RecordingId).ToArray());

            RecordingTree split = BuildFlownPastPayloadTree(true, out Recording splitMerge);
            List<RouteHarvestAnalysis.LineageLeg> lineage =
                RouteHarvestAnalysis.CollectTransportLineage(split, splitMerge, WindowScope(), out string f2);
            Assert.Null(f2);
            Assert.Equal(new[] { "stack", "stack-tail", "payload", "merge" },
                lineage.ConvertAll(l => l.Rec.RecordingId).ToArray());
            Assert.True(lineage[1].HasParentSeam);
            Assert.True(lineage[1].ChainSeam);
            Assert.True(lineage[2].HasParentSeam);
            Assert.Equal(BranchPointType.JointBreak, lineage[2].SeamType);

            // The verdict is the unsplit one.
            HarvestGainCheckResult flatResult = RouteHarvestAnalysis.CheckTransportGains(
                flat, flatMerge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);
            HarvestGainCheckResult splitResult = RouteHarvestAnalysis.CheckTransportGains(
                split, splitMerge, ColonyWindow(120.0, 20.0), RouteAnalysisLogMode.Diagnostic);
            Assert.Equal(flatResult.Outcome, splitResult.Outcome);
            Assert.Equal(flatResult.AnchorLeg?.RecordingId, splitResult.AnchorLeg?.RecordingId);
            Assert.Equal(flatResult.RejectGained, splitResult.RejectGained, 6);
        }

        // ------------------------------------------------------------------
        // Chain-seam fixture (KSC root -> chain link -> leg2 -> Dock -> merge)
        // ------------------------------------------------------------------

        private static RecordingTree BuildChainKscTree(
            out Recording leg1, out Recording leg2, out Recording merge,
            double leg1EndOre, double leg2StartOre)
        {
            leg1 = new Recording
            {
                RecordingId = "leg1",
                TreeId = "tree-chain",
                ExplicitStartUT = 0.0,
                ExplicitEndUT = 300.0,
                StartBodyName = "Kerbin",
                LaunchSiteName = "LaunchPad",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid }, Ore(0.0), Ore(leg1EndOre))
            };
            leg2 = new Recording
            {
                RecordingId = "leg2",
                TreeId = "tree-chain",
                ExplicitStartUT = 300.0,
                ExplicitEndUT = DockUT,
                // Chain-segment link: ParentRecordingId, no branch point.
                ParentRecordingId = "leg1",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid }, Ore(leg2StartOre), Ore(120.0))
            };
            merge = new Recording
            {
                RecordingId = "merge",
                TreeId = "tree-chain",
                ExplicitStartUT = DockUT,
                ExplicitEndUT = UndockUT,
                ParentBranchPointId = "bp-dock",
                RouteRunManifest = CompleteManifest(
                    new[] { TransportPid, ColonyPid }, Ore(120.0), Ore(120.0))
            };
            var tree = new RecordingTree
            {
                Id = "tree-chain",
                RootRecordingId = leg1.RecordingId,
                ActiveRecordingId = merge.RecordingId
            };
            tree.AddOrReplaceRecording(leg1);
            tree.AddOrReplaceRecording(leg2);
            tree.AddOrReplaceRecording(merge);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock",
                UT = DockUT,
                Type = BranchPointType.Dock,
                ParentRecordingIds = new List<string> { leg2.RecordingId },
                ChildRecordingIds = new List<string> { merge.RecordingId }
            });
            return tree;
        }
    }
}
