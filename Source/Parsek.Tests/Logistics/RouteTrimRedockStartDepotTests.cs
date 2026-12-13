using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// todo ROUTE-TRIM-STOP-START-SPAN-CUT (review follow-up): a Stop start whose loop
    /// docks BACK into the start depot at its last dock. The depot is a background vessel
    /// of the tree, so the re-dock is a two-parent Dock [transport, depot leg], and the
    /// start undock's depot child is an ancestor of the last dock too. The transporter's
    /// line must not take it as the transport's own leg: it follows only the transport's
    /// parent at a merge (the parent that is not the dock target), and where that cannot
    /// be told (no target pid) an undock with both children on the line falls back to the
    /// plain rule, so the depot's leg is cut or the build refuses, never drawn on top of
    /// the live depot.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTrimRedockStartDepotTests : IDisposable
    {
        private const double RedockUT = 3500.0;
        private const uint TransportPid = 4242;

        private readonly List<string> logLines = new List<string>();

        public RouteTrimRedockStartDepotTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The KSC shuttle tree (transit keeps the transport line, depotB peels at the
        // start undock), and survivor docks back into depot B at 3500 (window w-b2), then
        // undocks into final and depotB2. withPids stamps the vessel pids and the re-dock's
        // target the way CreateMergeBranch does.
        private static RecordingTree BuildRedockTree(bool withPids)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(withStages: false);
            tree.Recordings["depotB"].ExplicitEndUT = RedockUT;
            tree.Recordings["survivor"].ExplicitEndUT = RedockUT;
            Recording dockedB2 = RouteTrimTests.Leg("dockedB2", 9, "C0", 5, RedockUT, 3800.0);
            RouteConnectionWindow w = RouteTrimTests.DeliverAtC();
            w.WindowId = "w-b2";
            w.TransferTargetVesselPid = RouteTrimTests.DepotBPid;
            w.EndpointAtDock = RouteTrimTests.Depot(RouteTrimTests.DepotBPid);
            dockedB2.RouteConnectionWindows = new List<RouteConnectionWindow> { w };
            tree.AddOrReplaceRecording(dockedB2);
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("final", 10, "C0", 6, 3800.0, 4200.0));
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("depotB2", 11, "C1", 1, 3800.0, 4000.0));
            var redock = new BranchPoint
            {
                Id = "redockB-bp",
                Type = BranchPointType.Dock,
                UT = RedockUT,
                ParentRecordingIds = new List<string> { "survivor", "depotB" },
                ChildRecordingIds = new List<string> { "dockedB2" }
            };
            tree.BranchPoints.Add(redock);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undockB2-bp",
                Type = BranchPointType.Undock,
                UT = 3800.0,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "dockedB2" },
                ChildRecordingIds = new List<string> { "final", "depotB2" }
            });
            if (withPids)
            {
                foreach (string id in new[] { "root", "dockedB", "transit", "dockedA", "survivor", "final" })
                    tree.Recordings[id].VesselPersistentId = TransportPid;
                tree.Recordings["depotB"].VesselPersistentId = RouteTrimTests.DepotBPid;
                tree.Recordings["depotA"].VesselPersistentId = RouteTrimTests.DepotAPid;
                redock.TargetVesselPersistentId = RouteTrimTests.DepotBPid;
            }
            return tree;
        }

        private static HashSet<string> StopStartSelection(RecordingTree tree)
        {
            double start = RouteTrimTests.StartUndockUT;
            var all = new HashSet<string>(RouteBackingMission.ComputeExcludedIntervalKeys(tree, RedockUT, 0.0));
            all.UnionWith(RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, start, RedockUT));
            all.UnionWith(RouteBackingMission.ComputeStopStartExcludedIntervalKeys(tree, start, RedockUT));
            return all;
        }

        // catches: the transporter's line following every parent of the re-dock, so both
        // start-undock children read as the transport's and depot B's leg from the start
        // undock to the re-dock stays drawn on top of the live depot.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RedockIntoStartDepot_DepotLegIsCut(bool withPids)
        {
            RecordingTree tree = BuildRedockTree(withPids);

            HashSet<string> plain = RouteBackingMission.ComputeStartExcludedIntervalKeys(
                tree, RouteTrimTests.StartUndockUT);
            Assert.Contains("depotB", plain);

            HashSet<string> selection = StopStartSelection(tree);
            Assert.Contains("depotB", selection);
            Assert.DoesNotContain("transit", selection);
            Assert.DoesNotContain("survivor", selection);

            Assert.Contains(logLines, l => l.Contains("ComputeStartExcludedIntervalKeys:")
                && l.Contains(withPids
                    ? "transporterChildrenOnLine=1 transporterChildrenKept=1 unresolvedMerges=0"
                    : "transporterChildrenOnLine=2 transporterChildrenKept=0 unresolvedMerges=1 -> plain rule"));
        }

        // catches: the build drawing depot B's leg (the reviewer's probe: eligible, built,
        // ExcludedIntervalKeys without depotB, the depot drawn from the start undock to
        // the re-dock on top of the live one). Both shapes build with the depot cut and
        // the transport's leg drawn over the loop span.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void RedockIntoStartDepot_BuildCutsTheDepot(bool withPids)
        {
            RecordingTree tree = BuildRedockTree(withPids);
            RouteTrimChoice choice = RouteTrimTests.StopAt("w-b");
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, choice);
            Assert.True(analysis.IsEligible, analysis.Status + " " + analysis.TrimRefusalReason);

            RouteBuilder.RouteBuildOutcome outcome = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(3000.0), Game.Modes.SANDBOX, trim: choice);

            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            HashSet<string> excluded = outcome.Route.ExcludedIntervalKeys;
            Assert.Contains("depotB", excluded);
            Assert.DoesNotContain("transit", excluded);
            Assert.DoesNotContain("survivor", excluded);
            var effective = new HashSet<string>(excluded);
            effective.UnionWith(RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, outcome.Route));
            Assert.Contains("depotB", effective);
            Assert.DoesNotContain("transit", effective);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, effective, out double start, out double end));
            Assert.Equal(RouteTrimTests.StartUndockUT, start, 6);
            Assert.Equal(RedockUT, end, 6);
        }

        // catches: the plain naming (no re-dock) changing under the narrower line: the
        // transport's leg stays drawn, depot B's leg is cut.
        [Fact]
        public void NormalNaming_NoRedock_Unchanged()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(withStages: false);
            double start = RouteTrimTests.StartUndockUT;
            double lastDock = RouteTrimTests.DeliveryDockUT;

            HashSet<string> plain = RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, start);
            HashSet<string> stop = RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, start, lastDock);
            HashSet<string> stopStart = RouteBackingMission.ComputeStopStartExcludedIntervalKeys(tree, start, lastDock);

            Assert.True(plain.SetEquals(stop), "plain=[" + string.Join(",", plain.OrderBy(s => s)) + "] stop=["
                + string.Join(",", stop.OrderBy(s => s)) + "]");
            Assert.Contains("depotB", stop);
            Assert.DoesNotContain("transit", stop);
            Assert.DoesNotContain("transit", stopStart);
        }

        // catches: a mining start whose span holds an undock that cannot be told apart
        // (both children on the line through an unresolved merge) drawing the depot as
        // the carrier instead of refusing.
        [Fact]
        public void HarvestStart_AmbiguousUndockBeforeT_FailsClosed()
        {
            RecordingTree tree = BuildRedockTree(withPids: false);

            HashSet<string> keys = RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                tree, 1600.0, new List<string> { "dockedB2" }, RedockUT);

            Assert.Empty(keys);
            Assert.Contains(logLines, l => l.Contains("ComputeHarvestStartExcludedIntervalKeys:")
                && l.Contains("cannot tell the depot side") && l.Contains("ambiguousUndocks=1"));
        }

        // catches: the narrower line (re-dock target known) dropping the transport's own
        // leg: a mining start after the start undock keeps transit as the carrier and
        // cuts depot B's leg.
        [Fact]
        public void HarvestStart_RedockTargetKnown_DepotNotTheCarrier()
        {
            RecordingTree tree = BuildRedockTree(withPids: true);

            HashSet<string> keys = RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                tree, 1600.0, new List<string> { "dockedB2" }, RedockUT);

            Assert.Contains("depotB", keys);
            Assert.DoesNotContain("transit", keys);
        }
    }
}
