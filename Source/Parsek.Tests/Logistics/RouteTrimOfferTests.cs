using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Rows = Parsek.Logistics.RouteTrimSectionKind;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A flight that is refused as a supply route but a part of which can be one (todo
    /// ROUTES-FINISH-1-0-6 C5): which part is offered, that its Create Route window works, and
    /// that a flight with no such part keeps its place and reason in the refused list. The
    /// flights are <see cref="RouteTrimTests"/>' shuttle: launch, load Ore 40 at B (1000-1500),
    /// deliver Ore 30 and the launch LiquidFuel 50 at A (2500-3000), with a third stop C (3500).
    /// </summary>
    [Collection("Sequential")]
    public class RouteTrimOfferTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteTrimOfferTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ----------------------------------------------------------------- flights

        private static RouteConnectionWindow Unidentified(RouteConnectionWindow w)
        {
            w.EndpointAtDock = null;
            w.TransferTargetVesselPid = 0;
            return w;
        }

        private static RecordingTree WithOpenDock(RecordingTree tree, string recordingId, double dockUT)
        {
            Recording rec = tree.Recordings[recordingId];
            if (rec.RouteConnectionWindows == null)
                rec.RouteConnectionWindows = new List<RouteConnectionWindow>();
            rec.RouteConnectionWindows.Add(new RouteConnectionWindow
            {
                WindowId = "w-open", DockUT = dockUT, UndockUT = double.NaN,
                TransferTargetVesselPid = 555, TransferKind = RouteConnectionKind.DockingPort,
                EndpointAtDock = RouteTrimTests.Depot(555),
            });
            return tree;
        }

        private static RouteConnectionWindow DeliverAtB()
            => RouteTrimTests.DeliverAtA("w-b", 1000.0, RouteTrimTests.StartUndockUT, RouteTrimTests.DepotBPid);

        // Launch, a dock at 500 whose undock was never recorded, load at B, deliver at A.
        private static RecordingTree WorksFromB(bool withStages = true)
            => WithOpenDock(RouteTrimTests.BuildKscShuttleTree(withStages: withStages), "root", 500.0);

        // Docks 1000 apart, `docks` of them: an odd one loads Ore 40, an even one delivers it,
        // and the last cannot be identified. Every dock leaves its depot behind.
        private static RecordingTree LongFlight(int docks, Func<int, bool> unidentified)
        {
            var tree = new RecordingTree { Id = "tree-long", RootRecordingId = "root" };
            int order = 0;
            Recording root = RouteTrimTests.Leg("root", order++, "C0", 0, 0.0, 1000.0);
            root.StartBodyName = "Kerbin";
            root.LaunchSiteName = "LaunchPad";
            tree.AddOrReplaceRecording(root);
            string arriving = "root";
            for (int k = 1; k <= docks; k++)
            {
                double dock = 1000.0 * k, undock = dock + 500.0;
                bool loads = k % 2 == 1;
                var w = new RouteConnectionWindow
                {
                    WindowId = "w-" + k, DockUT = dock, UndockUT = undock,
                    TransferTargetVesselPid = (uint)(700 + k), TransferKind = RouteConnectionKind.DockingPort,
                    DockTransportResources = RouteTrimTests.R(("Ore", loads ? 0.0 : 40.0)),
                    UndockTransportResources = RouteTrimTests.R(("Ore", loads ? 40.0 : 0.0)),
                    DockEndpointResources = RouteTrimTests.R(("Ore", loads ? 40.0 : 0.0)),
                    UndockEndpointResources = RouteTrimTests.R(("Ore", loads ? 0.0 : 40.0)),
                    EndpointAtDock = RouteTrimTests.Depot((uint)(700 + k)), TransferEndpointSituation = 4,
                };
                Recording docked = RouteTrimTests.Leg("docked" + k, order++, "C0", 2 * k - 1, dock, undock);
                docked.RouteConnectionWindows =
                    new List<RouteConnectionWindow> { unidentified(k) ? Unidentified(w) : w };
                tree.AddOrReplaceRecording(docked);
                tree.AddOrReplaceRecording(RouteTrimTests.Leg("hop" + k, order++, "C0", 2 * k, undock, dock + 1000.0));
                tree.AddOrReplaceRecording(RouteTrimTests.Leg("depot" + k, order++, "D" + k, 0, undock, undock + 100.0));
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "dock-bp" + k, Type = BranchPointType.Dock, UT = dock,
                    ParentRecordingIds = new List<string> { arriving },
                    ChildRecordingIds = new List<string> { "docked" + k },
                });
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "undock-bp" + k, Type = BranchPointType.Undock, UT = undock, SplitCause = "UNDOCK",
                    ParentRecordingIds = new List<string> { "docked" + k },
                    ChildRecordingIds = new List<string> { "hop" + k, "depot" + k },
                });
                arriving = "hop" + k;
            }
            foreach (Recording rec in tree.Recordings.Values)
                rec.TreeId = tree.Id;
            return tree;
        }

        // ----------------------------------------------------------------- helpers

        private static RouteAnalysisResult Whole(RecordingTree tree)
            => RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);

        private static RouteCandidate OfferOf(RecordingTree tree)
        {
            var search = RouteTrimService.SearchOffer(tree, Whole(tree));
            int choices = 1000, builds = 1000;
            search.Step(ref choices, ref builds);
            Assert.True(search.Done);
            return search.Offer;
        }

        private static void Sweep(RouteTrimService.TrimOfferCache cache, int version, IEnumerable<RecordingTree> trees,
            out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses,
            IReadOnlyList<Route> routes = null, ICollection<string> dismissed = null)
        {
            cache.BeginSweep(version);
            RouteCandidateFinder.DeriveCandidatesAndNearMisses(trees.ToList(), routes ?? new List<Route>(),
                dismissed, out candidates, out nearMisses, cache.Offer);
            cache.EndSweep();
        }

        private static double Ore(Dictionary<string, double> amounts) => amounts["Ore"];

        // ----------------------------------------------------------------- which part

        // catches: the flight not offered, or its start depot not paying for what A gets.
        [Fact]
        public void WorksOnlyFromALaterStop_ThatStartIsOffered()
        {
            RecordingTree tree = WorksFromB();
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, Whole(tree).Status);

            RouteCandidate offer = OfferOf(tree);

            Assert.NotNull(offer);
            Assert.Equal("start=Stop:w-b", RouteTrimChoice.Describe(offer.OfferedTrim));
            Assert.True(offer.Analysis.IsEligible);
            Assert.Equal(30.0, Ore(offer.Analysis.OriginDrawManifest), 6);
            RouteAnalysisStop stop = Assert.Single(offer.Analysis.Stops);
            Assert.Equal(30.0, Ore(stop.ResourceDeliveryManifest), 6);
            Assert.False(stop.ResourceDeliveryManifest.ContainsKey("LiquidFuel"));
        }

        // catches: the later refused stop keeping the good first leg off the list.
        [Fact]
        public void WorksOnlyWithAnEarlierEnd_ThatEndIsOffered()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                startWindow: DeliverAtB(), deliveryWindow: Unidentified(RouteTrimTests.DeliverAtA()));
            Assert.Equal(RouteAnalysisStatus.MissingEndpointProof, Whole(tree).Status);

            RouteCandidate offer = OfferOf(tree);

            Assert.Equal("start=Default end=w-b", RouteTrimChoice.Describe(offer.OfferedTrim));
            Assert.Equal(30.0, Ore(Assert.Single(offer.Analysis.Stops).ResourceDeliveryManifest), 6);
        }

        // catches: a later start offered though the launch start works too (ruling R6).
        [Fact]
        public void TwoPartsWork_TheLaunchStartIsOffered()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                thirdStop: true, thirdWindow: Unidentified(RouteTrimTests.DeliverAtC()));

            RouteCandidate offer = OfferOf(tree);

            Assert.Equal("start=Default end=w-a", RouteTrimChoice.Describe(offer.OfferedTrim));
            RouteTrimChoice other = RouteTrimTests.EndAt("w-a", startWindowId: "w-b");
            Assert.Null(RouteTrimService.ProbeRefusal(tree,
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, other), other));
        }

        // catches: a part offered whose loop holds a dock nobody saw the end of (free cargo), or
        // a flight with nothing to offer searched for ever.
        [Theory]
        [InlineData("unidentified-everywhere")]
        [InlineData("open-dock-between")]
        [InlineData("open-dock-between-three-stops")]
        public void NoPartWorks_NothingOffered(string flight)
        {
            RecordingTree tree;
            if (flight == "unidentified-everywhere")
                tree = RouteTrimTests.BuildKscShuttleTree(startWindow: Unidentified(RouteTrimTests.LoadAtB()),
                    deliveryWindow: Unidentified(RouteTrimTests.DeliverAtA()));
            else
                tree = WithOpenDock(RouteTrimTests.BuildKscShuttleTree(
                    thirdStop: flight == "open-dock-between-three-stops"), "transit", 2000.0);
            Assert.False(Whole(tree).IsEligible);

            Assert.Null(OfferOf(tree));
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim offer:") && l.Contains("offered=none"));
        }

        // The control of the open dock cases: a dock after the end is not in the loop.
        [Fact]
        public void OpenDockAfterTheLastGoodStop_TheRunBeforeItIsOffered()
        {
            RecordingTree tree = WithOpenDock(
                RouteTrimTests.BuildKscShuttleTree(thirdStop: true), "survivor", 3200.0);
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, Whole(tree).Status);
            Assert.Equal("start=Default end=w-a", RouteTrimChoice.Describe(OfferOf(tree).OfferedTrim));
        }

        // catches: a refused flight that mined its cargo not offered from the mining site, or
        // offered with the fuel it brought from the launch. The dock at 500 cannot be
        // identified, so the launch start fails and only the mining is left.
        [Fact]
        public void MinedCargoAfterAnUnidentifiedDock_IsOfferedFromTheMiningSite()
        {
            RecordingTree tree = RouteHarvestStartTests.BuildMinedDeliveryTree();
            tree.Recordings["root"].RouteConnectionWindows = new List<RouteConnectionWindow>
            {
                Unidentified(RouteTrimTests.DeliverAtA("w-x", 500.0, 600.0)),
            };
            Assert.Equal(RouteAnalysisStatus.MissingEndpointProof, Whole(tree).Status);

            RouteCandidate offer = OfferOf(tree);

            Assert.Equal("start=Harvest", RouteTrimChoice.Describe(offer.OfferedTrim));
            RouteAnalysisStop stop = Assert.Single(offer.Analysis.Stops);
            Assert.Equal(30.0, Ore(stop.ResourceDeliveryManifest), 6);
            Assert.False(stop.ResourceDeliveryManifest.ContainsKey("LiquidFuel"));
            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree, Whole(tree), offer.OfferedTrim);
            Assert.Equal(Rows.Mining, set.Rows.First(r => r.Ticked).Kind);
        }

        // catches: the same flight not offered when it lost its mining record (LostMiningRecord).
        [Fact]
        public void MinedCargoOfALostRecord_IsOfferedFromTheMiningSiteToo()
        {
            RecordingTree tree = RouteHarvestStartTests.BuildMinedDeliveryTree();
            RouteConnectionWindow early = Unidentified(RouteTrimTests.DeliverAtA("w-x", 500.0, 600.0));
            early.UndockTransportResources = new Dictionary<string, ResourceAmount>();
            tree.Recordings["root"].RouteConnectionWindows = new List<RouteConnectionWindow> { early };
            tree.Recordings["mine"].RouteHarvestWindows = null;
            tree.Recordings["mine"].PartEvents.Add(new PartEvent
            {
                ut = 1200.0, partPersistentId = 7, partName = "RadialDrill", eventType = PartEventType.ConverterActivated
            });

            RouteCandidate offer = OfferOf(tree);

            Assert.Equal("start=Harvest", RouteTrimChoice.Describe(offer.OfferedTrim));
            Assert.Equal(1200.0, offer.Analysis.HarvestStartUT);
            Assert.Equal(30.0, Ore(Assert.Single(offer.Analysis.Stops).ResourceDeliveryManifest), 6);
        }

        // catches: a trimmed launch start judged by other rules than a flight that stopped there.
        [Theory]
        [InlineData("w-b")]
        [InlineData("w-a")]
        public void LaunchStartWithAnEnd_ReadsAsIfTheFlightStoppedThere(string end)
        {
            foreach (RouteConnectionWindow first in new[] { RouteTrimTests.LoadAtB(), DeliverAtB() })
            {
                RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(startWindow: first,
                    thirdStop: true, thirdWindow: Unidentified(RouteTrimTests.DeliverAtC()));
                RouteAnalysisResult trimmed = RouteAnalysisEngine.AnalyzeTree(
                    tree, RouteAnalysisLogMode.Quiet, RouteTrimTests.EndAt(end));
                tree.Recordings["dockedC"].RouteConnectionWindows = null;
                if (end == "w-b")
                    tree.Recordings["dockedA"].RouteConnectionWindows = null;
                RouteAnalysisResult cut = Whole(tree);
                if (trimmed.TrimRefusalReason == RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing)
                {
                    // Neither may end at a stop that only gives.
                    Assert.Equal(RouteAnalysisStatus.LastStopOnlyLoads, cut.Status);
                    continue;
                }
                Assert.Equal(cut.Status, trimmed.Status);
                Assert.Equal(cut.Stops.Count, trimmed.Stops.Count);
                for (int i = 0; i < cut.Stops.Count; i++)
                    Assert.Equal(cut.Stops[i].ResourceDeliveryManifest, trimmed.Stops[i].ResourceDeliveryManifest);
            }
        }

        // ----------------------------------------------------------------- a last stop that only loads

        // catches (owner, 2026-12-29): a flight that only took cargo offered as a route, which
        // would empty the depot every run and give nothing back.
        [Fact]
        public void OnlyTookCargo_IsNotOffered()
        {
            RecordingTree tree = LongFlight(1, k => false);
            Sweep(new RouteTrimService.TrimOfferCache(RouteTrimService.SearchOffer), 1, new[] { tree },
                out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses);
            Assert.Empty(candidates);
            RouteNearMiss refused = Assert.Single(nearMisses);
            Assert.Same(tree, refused.Tree);
            Assert.Equal(RouteAnalysisStatus.LastStopOnlyLoads, refused.Status);
            Assert.Equal("At its last stop this flight only took cargo aboard. "
                + "A route must end at a stop that receives cargo.",
                LogisticsRejectPresentation.DescribeNearMiss(refused.Status, refused.NotFinished, refused.RejectDetail));
            Assert.Equal("Last stop received no cargo",
                LogisticsNearMissPresentation.ShortReason(refused.Status, refused.NotFinished));
            Assert.Contains(logLines, l => l.Contains("DeriveCandidates:") && l.Contains("lastStopOnlyLoads=1"));
            // The announcement after the commit reads the same list.
            Assert.Empty(RouteCandidateFinder.DeriveCandidates(new[] { tree }, new List<Route>()));

            RouteAnalysisEngine.AnalyzeTree(tree);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("the last stop only loads")
                && l.Contains("window=w-1"));
        }

        // catches (owner, 2026-12-29): the whole flight offered though its last stop only loads,
        // or nothing offered of it.
        [Fact]
        public void LastStopOnlyLoads_IsOfferedUpToTheLastDelivery()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                thirdStop: true, thirdWindow: RouteTrimTests.PickupOnlyAtC());
            Sweep(new RouteTrimService.TrimOfferCache(RouteTrimService.SearchOffer), 1, new[] { tree },
                out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses);
            RouteCandidate offer = Assert.Single(candidates);
            Assert.Empty(nearMisses);
            Assert.Equal("start=Default end=w-a", RouteTrimChoice.Describe(offer.OfferedTrim));
            Assert.Equal(30.0, Ore(offer.Analysis.Stops[offer.Analysis.Stops.Count - 1].ResourceDeliveryManifest), 6);

            // The Create Route window: the legs up to A ticked, and why the last one is refused.
            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree, Whole(tree), offer.OfferedTrim);
            Assert.Equal(new[] { "w-b", "w-a" }, set.Rows.Where(row => row.Ticked).Select(row => row.WindowId));
            bool[] all = set.Rows.Select(row => !row.AlwaysExcluded && row.Kind != Rows.DockedStop).ToArray();
            RouteTrimSelection whole = RouteTrimService.SelectionToChoice(set.Rows, all);
            Assert.True(RouteTrimChoice.IsDefaultChoice(whole.Choice));
            RouteTrimPreview refused = RouteTrimService.Preview(tree, whole.Choice);
            Assert.False(refused.Eligible);
            Assert.Equal("A route must end at a stop that receives cargo.", refused.Sentence);
        }

        // catches (owner, 2026-12-29): a route made before the rule offered a second time, not
        // readable in its Trim window, or given back whole once the player cut it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StoredRoute_WhoseLastStopOnlyLoads_StaysAsItWasMade(bool deliversEarlier)
        {
            RecordingTree tree = deliversEarlier
                ? RouteTrimTests.BuildKscShuttleTree(thirdStop: true, thirdWindow: RouteTrimTests.PickupOnlyAtC())
                : LongFlight(1, k => false);
            RouteAnalysisResult whole = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Quiet, storedWhole: true);
            Assert.True(whole.IsEligible);
            var node = new ConfigNode("ROUTE");
            RouteBuilder.BuildRoute(whole, tree, RouteTrimTests.Inputs(), Game.Modes.SANDBOX,
                initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true).Route.SerializeInto(node);
            Route route = Route.DeserializeFrom(node);
            int stops = route.Stops.Count;
            Assert.Null(route.Stops[stops - 1].DeliveryManifest);

            Sweep(new RouteTrimService.TrimOfferCache(RouteTrimService.SearchOffer), 1, new[] { tree },
                out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses, new[] { route });
            Assert.Empty(candidates);
            Assert.Empty(nearMisses);

            RecordingStore.AddCommittedTreeForTesting(tree);
            RouteTrimSectionSet set = RouteTrimService.BuildSections(route);
            Assert.True(set.Rows[set.Rows.Count - 2].CanEndHere, set.Rows[set.Rows.Count - 2].EndRefusal);
            RouteTrimPreview now = RouteTrimService.Preview(tree, null, storedWhole: true);
            Assert.True(now.Eligible, now.RefusalDetail);
            Assert.Equal(stops, now.Stops.Count);

            var ctx = new RouteTrimApplyContext { Tree = tree, CurrentUT = 5000.0 };
            Assert.True(RouteTrimService.Apply(route, null, ctx).Applied);
            Assert.Equal(stops, route.Stops.Count);
            if (!deliversEarlier)
                return;
            Assert.True(RouteTrimService.Apply(route, RouteTrimTests.EndAt("w-a"), ctx).Applied);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing,
                RouteTrimService.Apply(route, null, ctx).RefusalDetail);
        }

        // The controls: load then deliver, and mine then deliver, are offered whole.
        [Theory]
        [InlineData("load-then-deliver")]
        [InlineData("mine-then-deliver")]
        public void LastStopReceivesCargo_IsOfferedWhole(string flight)
        {
            RecordingTree tree = flight == "load-then-deliver"
                ? LongFlight(2, k => false)
                : RouteHarvestStartTests.BuildMinedDeliveryTree();
            Sweep(new RouteTrimService.TrimOfferCache(RouteTrimService.SearchOffer), 1, new[] { tree },
                out List<RouteCandidate> candidates, out _);
            Assert.Null(Assert.Single(candidates).OfferedTrim);
        }

        // ----------------------------------------------------------------- cost

        // catches: the ends tried from the front, so a long flight costs its whole length and
        // offers its shortest run.
        [Fact]
        public void TwelveDocks_LongestRunFoundFirst()
        {
            RecordingTree tree = LongFlight(12, k => k == 12);
            var search = RouteTrimService.SearchOffer(tree, Whole(tree));
            int choices = 1000, builds = 1000;
            search.Step(ref choices, ref builds);

            Assert.Equal("start=Default end=w-10", RouteTrimChoice.Describe(search.Offer.OfferedTrim));
            Assert.Equal(2, search.Tried);
            Assert.Equal(1, search.Builds);
            Assert.Equal(998, choices);
            Assert.Equal(999, builds);
        }

        // catches: a search with no bound per sweep, one that starts over every sweep, or one
        // repeated after it finished.
        [Fact]
        public void NothingWorks_SearchIsBoundedResumesAndIsRememberedAfterwards()
        {
            RecordingTree tree = LongFlight(12, k => k % 2 == 0);
            RouteTrimService.TrimOfferCache cache = CountingCache(out Func<int> tried);
            int sweeps = 0, total = 0;
            while (!logLines.Any(l => l.Contains("Trim offer:")))
            {
                Sweep(cache, 1, new[] { tree }, out _, out List<RouteNearMiss> waiting);
                Assert.Equal(RouteAnalysisStatus.MissingEndpointProof, Assert.Single(waiting).Status);
                Assert.True(tried() - total <= RouteTrimService.TrimOfferCache.ChoicesPerSweep);
                total = tried();
                Assert.True(++sweeps < 10, "never ends");
            }
            Assert.True(sweeps > 1, "one sweep did everything: " + total);
            Assert.Contains(logLines, l => l.Contains("offered=none tried=" + total + " "));

            Sweep(cache, 1, new[] { tree }, out List<RouteCandidate> none, out _);
            Assert.Empty(none);
            Assert.Equal(total, tried());
        }

        // The window's cache, and how many choices its searches have tried so far.
        private static RouteTrimService.TrimOfferCache CountingCache(out Func<int> tried)
        {
            var started = new List<RouteTrimService.TrimOfferSearch>();
            tried = () => started.Sum(s => s.Tried);
            return new RouteTrimService.TrimOfferCache((tree, whole) =>
            {
                started.Add(RouteTrimService.SearchOffer(tree, whole));
                return started[started.Count - 1];
            });
        }

        // catches: a commit elsewhere making the row vanish while the search runs again, an
        // answer kept for a tree that was loaded anew, or one that never notices a commit.
        [Fact]
        public void Cache_SearchesAgainOnlyWhenTheRecordingsChange()
        {
            RecordingTree blocker = LongFlight(12, k => k % 2 == 0);
            RecordingTree tree = WorksFromB();
            RouteTrimService.TrimOfferCache cache = CountingCache(out Func<int> tried);
            Sweep(cache, 1, new[] { tree }, out List<RouteCandidate> found, out _);
            RouteCandidate first = Assert.Single(found);
            int once = tried();

            Sweep(cache, 1, new[] { tree }, out found, out _);
            Assert.Same(first, Assert.Single(found));
            Assert.Equal(once, tried());

            // The other flight uses up the sweep's choices first.
            Sweep(cache, 2, new[] { blocker, tree }, out found, out _);
            Assert.Same(first, Assert.Single(found));
            for (int i = 0; i < 4; i++)
                Sweep(cache, 2, new[] { blocker, tree }, out found, out _);
            Assert.NotSame(first, Assert.Single(found));

            RecordingTree reloaded = WorksFromB();
            Sweep(cache, 3, new[] { blocker, reloaded }, out found, out _);
            Assert.Empty(found);

            Sweep(cache, 3, new RecordingTree[] { LongFlight(2, k => false) }, out _, out _);
            Assert.Equal(0, cache.Count);
        }

        // ----------------------------------------------------------------- the lists

        // catches: the flight in both lists or neither, the prompt's sweep (no offers) changed,
        // or a dismissed or still re-flyable flight searched.
        [Fact]
        public void Lists_OfferedFlightMovesToTheCandidates()
        {
            RecordingTree tree = WorksFromB();
            var cache = new RouteTrimService.TrimOfferCache(RouteTrimService.SearchOffer);
            Sweep(cache, 1, new[] { tree }, out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses);
            Assert.Same(tree, Assert.Single(candidates).Tree);
            Assert.Empty(nearMisses);
            Assert.Contains(logLines, l => l.Contains("DeriveCandidates:") && l.Contains("trimmedOnly=1"));

            RouteCandidateFinder.DeriveCandidatesAndNearMisses(new[] { tree }, new List<Route>(), null,
                out candidates, out nearMisses);
            Assert.Empty(candidates);
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, Assert.Single(nearMisses).Status);
            Assert.Empty(RouteCandidateFinder.DeriveCandidates(new[] { tree }, new List<Route>()));

            Sweep(cache, 1, new[] { tree }, out candidates, out nearMisses, dismissed: new[] { tree.Id });
            Assert.Empty(candidates);
            Assert.Empty(nearMisses);
            Assert.Equal(0, cache.Count);

            tree.Recordings["root"].MergeState = MergeState.NotCommitted;
            Sweep(cache, 1, new[] { tree }, out candidates, out nearMisses);
            Assert.True(Assert.Single(nearMisses).NotFinished);
            Assert.Equal(0, cache.Count);
        }

        // ----------------------------------------------------------------- the window

        // catches: no rows for a refused flight, the wrong legs ticked, or a ticked whole flight
        // answered with the generic sentence instead of the reason the list gave.
        [Fact]
        public void Window_OpensWithTheOfferedLegsTicked_AndSaysWhyTheRestIsRefused()
        {
            RecordingTree tree = WorksFromB();
            RouteCandidate offer = OfferOf(tree);
            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree, Whole(tree), offer.OfferedTrim);

            Assert.Null(set.Refusal);
            Assert.Equal(new[] { Rows.LaunchLeg, Rows.DockedStop, Rows.Flight, Rows.Tail }, set.Rows.Select(r => r.Kind));
            Assert.Equal(new[] { "w-b", "w-a" }, set.CargoWindowIds);
            bool[] ticks = RouteTrimService.TicksOf(set.Rows);
            Assert.Equal(new[] { false, false, true, false }, ticks);
            RouteTrimSelection chosen = RouteTrimService.SelectionToChoice(set.Rows, ticks);
            RouteTrimPreview preview = RouteTrimService.Preview(tree, chosen.Choice);
            Assert.True(preview.Eligible, preview.RefusalDetail);
            Assert.Equal(50.0, preview.NoLongerDelivered["LiquidFuel"], 6);

            ticks[0] = true;
            RouteTrimPreview whole = RouteTrimService.Preview(
                tree, RouteTrimService.SelectionToChoice(set.Rows, ticks).Choice);
            Assert.False(whole.Eligible);
            Assert.Equal(RouteCreationFormatters.FormatRejectMessage(
                RouteAnalysisStatus.UntrackedCargoGain, "an earlier dock has no recorded undocking"), whole.Sentence);
        }

        // catches: the legs up to an early end not ticked, or the row after it still a start.
        [Fact]
        public void Window_EarlierEnd_TicksTheLegsBeforeIt()
        {
            RecordingTree tree = LongFlight(4, k => k == 4);
            RouteCandidate offer = OfferOf(tree);
            RouteTrimSectionSet set = RouteTrimService.BuildSections(tree, Whole(tree), offer.OfferedTrim);
            Assert.Equal(new[] { "w-1", "w-2" }, set.Rows.Where(r => r.Ticked).Select(r => r.WindowId));
            RouteTrimSection second = set.Rows.First(r => r.FromWindowId == "w-1");
            Assert.True(second.CanStartHere, second.StartRefusal);
            Assert.False(set.Rows.First(r => r.FromWindowId == "w-3").CanStartHere);
        }

        // catches: a route stored from the whole refused flight, a wrong interval or transit, a
        // route that cannot be trimmed again, or its flight still offered next to it.
        [Fact]
        public void Create_StoresTheOfferedPart_WhichCanBeTrimmedAgain_AndLeavesTheLists()
        {
            RecordingTree tree = WorksFromB();
            RouteCandidate offer = OfferOf(tree);
            double interval = LogisticsWindowUI.ResolveWindowCreateInterval(offer);
            Assert.Equal(1000.0, interval, 6);

            RouteCreationService.RouteCreateOutcome whole = RouteCreationService.CreatePausedFromCandidate(
                offer, "R", interval, Game.Modes.SANDBOX, 5000.0);
            Assert.Null(whole.Route);
            Assert.Equal(RouteTrimRefusals.NotEligible, whole.RejectReason);
            Assert.Empty(RouteStore.CommittedRoutes);

            Route route = RouteCreationService.CreatePausedFromCandidate(
                offer, "R", interval, Game.Modes.SANDBOX, 5000.0, offer.OfferedTrim).Route;
            Assert.NotNull(route);
            Assert.Equal(1000.0, route.TransitDuration, 6);
            Assert.Equal(1, route.CadenceMultiplier);
            Assert.Equal(30.0, Ore(route.CostManifest), 6);

            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route back = Route.DeserializeFrom(node);
            Assert.Equal("start=Stop:w-b", RouteTrimChoice.Describe(RouteTrimService.CurrentChoice(back)));
            RouteTrimSectionSet again = RouteTrimService.BuildSections(
                tree, Whole(tree), RouteTrimService.CurrentChoice(back));
            Assert.Equal(new[] { false, false, true, false }, RouteTrimService.TicksOf(again.Rows));

            Sweep(new RouteTrimService.TrimOfferCache(RouteTrimService.SearchOffer), 1, new[] { tree },
                out List<RouteCandidate> candidates, out List<RouteNearMiss> nearMisses, new[] { back });
            Assert.Empty(candidates);
            Assert.Empty(nearMisses);
        }

        // catches: the Transit column of a launch start with an earlier end measured to the
        // first stop, not to the end.
        [Fact]
        public void Transit_EarlierEnd_IsLaunchToThatEnd()
        {
            RouteCandidate offer = OfferOf(LongFlight(4, k => k == 4));
            Assert.Equal(2000.0, RouteCreationDialog.ComputeRootToUndockSpan(offer.Analysis, offer.Tree), 6);
        }
    }
}
