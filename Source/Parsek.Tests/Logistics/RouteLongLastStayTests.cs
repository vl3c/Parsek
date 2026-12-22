using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The loop of a route ends at its last dock, however long the ship then stayed there
    /// (todo ROUTE-LONG-LAST-STAY-CUTS-HOP): the end trim
    /// (<see cref="RouteBackingMission.ComputeExcludedIntervalKeys"/>) cuts at the undock that
    /// ends the last stay, never at the undock the last hop started from, and
    /// <see cref="RouteBuilder.BuildRoute"/> refuses a run of several stops whose loop does not
    /// reach every dock, because an unreached stop is skipped each run without a word.
    /// </summary>
    [Collection("Sequential")]
    public class RouteLongLastStayTests : System.IDisposable
    {
        public RouteLongLastStayTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Undock from stop B at 1500, hop, dock at the last stop A at 2500, undock at lastUndockUT.
        // The station half kept focus at B's undock (stock's usual case), so the transport's hop is
        // a recording of its own.
        private static RecordingTree Relay(bool kscRoot, double lastUndockUT)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(kscRoot: kscRoot, withStages: false,
                deliveryWindow: RouteTrimTests.DeliverAtA(undockUT: lastUndockUT));
            // The depot left behind stops being recorded soon after the undock (15 to 17 s in the
            // two recorded relays), well before the transport's next dock.
            Restretch(tree, "depotB", "C0", 2, 1500.0, 1515.0);
            tree.Recordings["transit"].ChainId = "CT";
            tree.Recordings["transit"].ChainIndex = 0;
            Restretch(tree, "dockedA", "CT", 1, 2500.0, lastUndockUT);
            Restretch(tree, "survivor", "CT", 2, lastUndockUT, lastUndockUT + 600.0);
            Restretch(tree, "depotA", "C2", 0, lastUndockUT, lastUndockUT + 300.0);
            tree.BranchPoints.Single(b => b.Id == "undockB-bp").ChildRecordingIds =
                new List<string> { "depotB", "transit" };
            tree.BranchPoints.Single(b => b.Id == "undockA-bp").UT = lastUndockUT;
            return tree;
        }

        private static void Restretch(RecordingTree tree, string id, string chainId, int chainIndex,
            double startUT, double endUT)
        {
            Recording old = tree.Recordings[id];
            Recording leg = RouteTrimTests.Leg(id, old.TreeOrder, chainId, chainIndex, startUT, endUT);
            leg.RouteConnectionWindows = old.RouteConnectionWindows;
            leg.ParentBranchPointId = old.ParentBranchPointId;
            leg.ChildBranchPointId = old.ChildBranchPointId;
            tree.AddOrReplaceRecording(leg);
        }

        private static RouteBuilder.RouteBuildOutcome Build(RecordingTree tree, RouteAnalysisResult analysis)
            => RouteBuilder.BuildRoute(analysis, tree, RouteTrimTests.Inputs(5000.0), Game.Modes.SANDBOX,
                idFactory: () => "long-stay", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);

        // catches: the end trim taking the undock before the last dock because it is the nearer
        // one (stay 1300 s after a 1000 s hop). Stay 500 s is the control. Mid-flight start: the
        // build refused; KSC start: it built a loop that never reached stop A.
        [Theory]
        [InlineData(false, 3000.0)]
        [InlineData(false, 3800.0)]
        [InlineData(true, 3000.0)]
        [InlineData(true, 3800.0)]
        public void TheLastHopIsKept(bool kscRoot, double lastUndockUT)
        {
            RecordingTree tree = Relay(kscRoot, lastUndockUT);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, "analysis " + analysis.Status);

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, analysis);

            Assert.True(outcome.RejectReason == null, "Create refused: " + outcome.RejectReason);
            HashSet<string> excluded = outcome.Route.ExcludedIntervalKeys;
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out _, out double end));
            Assert.True(end >= 2500.0 && !excluded.Contains("transit"),
                $"route built with stops={outcome.Route.Stops.Count}, but its loop ends at {end:R}, "
                + $"the last dock is at 2500; excluded={string.Join(",", excluded.OrderBy(k => k))}");
        }

        // The same cut on a tree whose recorded stack kept the STATION's identity: the hop is
        // the leg peeled at stop B's undock (todo ROUTE-LAST-LEG-CUT-BY-NEAREST-UNDOCK, merged
        // into this one). With no undock recorded after the last dock the previous one was
        // always the nearest.
        [Theory]
        [InlineData(1600.0)]        // a stay longer than the hop
        [InlineData(double.NaN)]    // no undock after the last dock
        public void StationDominant_ThePeeledHopIsKept(double lastUndockUT)
        {
            RecordingTree tree = RouteIntermediateStopRenderTests.BuildTwoDocksAtBThenCTree("t-long-stay");
            BranchPoint last = tree.BranchPoints.Single(b => b.Id == "bp-undockC");
            if (double.IsNaN(lastUndockUT))
            {
                tree.BranchPoints.Remove(last);
                tree.Recordings.Remove("tugC");
                tree.Recordings.Remove("stationC");
                tree.Recordings["stackC"].ChildBranchPointId = null;
            }
            else
            {
                last.UT = lastUndockUT;
                tree.Recordings["stackC"].ExplicitEndUT = lastUndockUT;
                foreach (string child in last.ChildRecordingIds)
                {
                    tree.Recordings[child].ExplicitStartUT = lastUndockUT;
                    tree.Recordings[child].ExplicitEndUT = lastUndockUT + 50.0;
                }
            }

            HashSet<string> keys = RouteBackingMission.ComputeExcludedIntervalKeys(tree, 800.0, 100.0);

            Assert.DoesNotContain("tug2", keys);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, keys, out _, out double end));
            Assert.Equal(800.0, end);
        }

        // Starts loose, loads at B (the origin), drops at A, drops at C (dock 3500). Depot A
        // stays recorded for 700 s after the undock at 3000, past the last dock.
        private static RecordingTree DepotLeftBehindOutlivesTheLoop(double lastUndockUT)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(kscRoot: false, withStages: false, thirdStop: true);
            Restretch(tree, "depotA", "C2", 0, 3000.0, 3700.0);
            Restretch(tree, "dockedC", "C0", 5, 3500.0, lastUndockUT);
            Restretch(tree, "final", "C0", 6, lastUndockUT, lastUndockUT + 400.0);
            Restretch(tree, "depotC", "C5", 0, lastUndockUT, lastUndockUT + 200.0);
            tree.Recordings["dockedC"].RouteConnectionWindows[0].UndockUT = lastUndockUT;
            tree.BranchPoints.Single(b => b.Id == "undockC-bp").UT = lastUndockUT;
            return tree;
        }

        // catches: a depot left at a middle stop and recorded past the last dock stretching the
        // loop over it, which refused the build (derivedEnd=3700). At 4200 the old nearest-undock
        // pick cut that depot by luck; at 3800 the route never built.
        [Theory]
        [InlineData(3800.0)]
        [InlineData(4200.0)]
        public void MidFlightStart_DepotLeftAtAMiddleStop_DoesNotStretchTheLoop(double lastUndockUT)
        {
            RecordingTree tree = DepotLeftBehindOutlivesTheLoop(lastUndockUT);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, "analysis " + analysis.Status);

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, analysis);

            Assert.True(outcome.RejectReason == null, "Create refused: " + outcome.RejectReason);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, outcome.Route.ExcludedIntervalKeys, out double start, out double end));
            Assert.Equal(1500.0, start);
            Assert.Equal(3500.0, end);
            Assert.Contains("depotA", outcome.Route.ExcludedIntervalKeys);
        }

        // The flight starts docked at its depot, undocks at 200, docks at the only stop at 300 and
        // undocks at lastUndockUT; the depot's own leg is recorded to 900. stationDominant: the
        // docked recording's line follows the depot, and the hop is the peeled leg.
        private static RecordingTree StartDockedAtItsDepot(bool stationDominant, double lastUndockUT)
        {
            Recording root = RouteTrimTests.Leg("root", 0, "C0", 0, 0.0, 200.0);
            root.RouteOriginProof = RouteBuilderTests.BoundDockedOriginProof(7001u);
            Recording hop = RouteTrimTests.Leg("hop", 1, stationDominant ? "C1" : "C0", stationDominant ? 0 : 1, 200.0, 300.0);
            Recording depot = RouteTrimTests.Leg("depot", 2, stationDominant ? "C0" : "C1", stationDominant ? 1 : 0, 200.0, 900.0);
            Recording dockedA = RouteTrimTests.Leg("dockedA", 3, hop.ChainId, hop.ChainIndex + 1, 300.0, lastUndockUT);
            dockedA.RouteConnectionWindows = new List<RouteConnectionWindow>
                { RouteTrimTests.DeliverAtA(dockUT: 300.0, undockUT: lastUndockUT) };
            Recording away = RouteTrimTests.Leg("away", 4, hop.ChainId, hop.ChainIndex + 2, lastUndockUT, lastUndockUT + 50.0);
            Recording depotA = RouteTrimTests.Leg("depotA", 5, "C2", 0, lastUndockUT, lastUndockUT + 50.0);
            var tree = new RecordingTree { Id = "tree-trim", RootRecordingId = "root" };
            foreach (Recording r in new[] { root, hop, depot, dockedA, away, depotA })
                tree.AddOrReplaceRecording(r);
            BranchPoint Bp(string id, BranchPointType type, double ut, string parent, params string[] children)
                => new BranchPoint
                {
                    Id = id, Type = type, UT = ut,
                    ParentRecordingIds = new List<string> { parent },
                    ChildRecordingIds = new List<string>(children)
                };
            tree.BranchPoints.Add(stationDominant
                ? Bp("undock-start", BranchPointType.Undock, 200.0, "root", "depot", "hop")
                : Bp("undock-start", BranchPointType.Undock, 200.0, "root", "hop", "depot"));
            tree.BranchPoints.Add(Bp("dock-a", BranchPointType.Dock, 300.0, "hop", "dockedA"));
            tree.BranchPoints.Add(Bp("undock-a", BranchPointType.Undock, lastUndockUT, "dockedA", "away", "depotA"));
            return tree;
        }

        // catches: the start depot's own leg drawn over the live depot, and the loop running on
        // to that leg's end (900) instead of the dock, on a one-stop route.
        [Theory]
        [InlineData(false, 360.0)]
        [InlineData(false, 600.0)]
        [InlineData(true, 360.0)]
        [InlineData(true, 600.0)]
        public void StartDockedAtADepot_TheDepotsOwnLegIsCut(bool stationDominant, double lastUndockUT)
        {
            RecordingTree tree = StartDockedAtItsDepot(stationDominant, lastUndockUT);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, "analysis " + analysis.Status);
            Assert.Single(analysis.Stops);

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, analysis);

            Assert.True(outcome.RejectReason == null, "Create refused: " + outcome.RejectReason);
            HashSet<string> excluded = outcome.Route.ExcludedIntervalKeys;
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.True(start == 0.0 && end == 300.0,
                $"loop {start:R}..{end:R}, expected 0..300; excluded={string.Join(",", excluded.OrderBy(k => k))}");
        }

        // catches: the same on the owner's recorded rover relay (hop 61.64 s, last stay 61.14 s), with the last undock
        // moved later by extraStay seconds and nothing else changed. 0 is the control.
        [Theory]
        [InlineData(0.0)]
        [InlineData(5.0)]
        public void RecordedRelay_StayingLongerAtTheLastStop_StillReachesIt(double extraStay)
        {
            const string LastStay = "b9df0ee0";
            RecordingTree tree = RoverRelayCOracleTests.LoadTree();
            Recording stay = tree.Recordings.Values.Single(r => r.RecordingId.StartsWith(LastStay));
            BranchPoint lastUndock = tree.BranchPoints.Single(b => b.Type == BranchPointType.Undock
                && b.ParentRecordingIds.Contains(stay.RecordingId));
            lastUndock.UT += extraStay;
            stay.ExplicitEndUT += extraStay;
            stay.RouteConnectionWindows.Single().UndockUT += extraStay;
            foreach (string child in lastUndock.ChildRecordingIds)
                tree.Recordings[child].ExplicitStartUT = lastUndock.UT;

            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, "analysis " + analysis.Status);
            double lastDock = analysis.Stops.Max(s => s.DockUT);
            RouteBuilder.RouteBuildOutcome outcome = Build(tree, analysis);

            Assert.True(outcome.RejectReason == null, "Create refused: " + outcome.RejectReason);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, outcome.Route.ExcludedIntervalKeys, out _, out double end));
            Assert.True(end >= lastDock - 1e-6,
                $"route built with stops={outcome.Route.Stops.Count}; last dock at {lastDock:R}, loop ends at {end:R}");
        }

        // catches: the start trim following the end trim's one-sided rule too strictly. The
        // origin undock's branch point a frame before or after the start time is still that
        // undock, so the leg peeled there is still found (the plain rule cuts it).
        [Theory]
        [InlineData(-0.02)]
        [InlineData(0.0)]
        [InlineData(0.02)]
        public void StartTrim_OriginUndockAFrameOff_StillFindsItsPeeledLeg(double offset)
        {
            RecordingTree tree = Relay(kscRoot: true, lastUndockUT: 3800.0);
            tree.BranchPoints.Single(b => b.Id == "undockB-bp").UT = 1500.0 + offset;

            HashSet<string> keys = RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, 1500.0);

            Assert.Contains("transit", keys);
        }

        // catches: a KSC run of several stops building a loop that ends before its last dock.
        // Stop A's dock hangs on nothing here (the leg that flew to it is not linked to the
        // docked recording), so the mission's line ends at 1600, 900 s short of the dock.
        [Fact]
        public void KscRun_LastStopOutsideTheLoop_IsRefusedAtCreate()
        {
            RecordingTree tree = Relay(kscRoot: true, lastUndockUT: 3000.0);
            Restretch(tree, "transit", "CT", 0, 1500.0, 1600.0);
            Restretch(tree, "dockedA", "CA", 0, 2500.0, 3000.0);
            Restretch(tree, "survivor", "CA", 1, 3000.0, 3600.0);
            tree.Recordings["dockedA"].ParentBranchPointId = null;
            tree.BranchPoints.RemoveAll(b => b.Id == "dockA-bp");
            tree.ActiveRecordingId = null;
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, "analysis " + analysis.Status);
            Assert.Equal(2, analysis.Stops.Count);
            var log = new List<string>();
            ParsekLog.TestSinkForTesting = l => log.Add(l);

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, analysis);

            Assert.Null(outcome.Route);
            Assert.Equal("origin-span-mismatch", outcome.RejectReason);
            Assert.Contains(log, l => l.Contains("[Route]") && l.Contains("a stop is outside the loop")
                && l.Contains("lastDock=2500") && l.Contains("derivedEnd=1600"));
        }

        // catches: that check asking for an exact end on a KSC run, where a leg recorded past
        // the last dock (here the depot left at stop B) is kept and only lengthens the loop.
        [Fact]
        public void KscRun_LegRecordedPastTheLastDock_StillBuilds()
        {
            RecordingTree tree = Relay(kscRoot: true, lastUndockUT: 3000.0);
            Restretch(tree, "depotB", "C0", 2, 1500.0, 2700.0);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, analysis);

            Assert.True(outcome.RejectReason == null, "Create refused: " + outcome.RejectReason);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(
                tree, outcome.Route.ExcludedIntervalKeys, out _, out double end));
            Assert.Equal(2700.0, end);
        }
    }
}
