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
            all.UnionWith(RouteBackingMission.ComputeStopStartExcludedIntervalKeys(tree, start, RedockUT, out _));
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
            HashSet<string> stopStart = RouteBackingMission.ComputeStopStartExcludedIntervalKeys(tree, start, lastDock, out _);

            Assert.True(plain.SetEquals(stop), "plain=[" + string.Join(",", plain.OrderBy(s => s)) + "] stop=["
                + string.Join(",", stop.OrderBy(s => s)) + "]");
            Assert.Contains("depotB", stop);
            Assert.DoesNotContain("transit", stop);
            Assert.DoesNotContain("transit", stopStart);
        }

        // The re-dock tree with the transport mining Ore on transit (1600..2000): a
        // mining start at T = 1600, after the start undock (1500), whose span runs to
        // the re-dock (3500).
        private static RecordingTree WithDrillOnTransit(RecordingTree tree)
        {
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "h-drill", StartUT = HarvestUT, EndUT = 2000.0,
                    StartTransportResources = Res(("Ore", 0.0), ("ElectricCharge", 50.0)),
                    EndTransportResources = Res(("Ore", 60.0), ("ElectricCharge", 20.0)),
                    BodyName = "Mun", Latitude = 4.0, Longitude = 5.0, Altitude = 6.0, SituationAtOpen = 1
                }
            };
            return tree;
        }

        private const double HarvestUT = 1600.0;

        private static Dictionary<string, ResourceAmount> Res(params (string name, double amount)[] entries)
        {
            var d = new Dictionary<string, ResourceAmount>();
            foreach (var e in entries)
                d[e.name] = new ResourceAmount { amount = e.amount, maxAmount = 1000.0 };
            return d;
        }

        private static RouteTrimChoice HarvestChoice()
        {
            return new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
        }

        private static RouteBuilder.RouteBuildOutcome Build(RecordingTree tree, RouteTrimChoice choice)
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, choice);
            Assert.True(analysis.IsEligible, analysis.Status + " " + analysis.TrimRefusalReason);
            return RouteBuilder.BuildRoute(analysis, tree, RouteTrimTests.Inputs(100000.0),
                Game.Modes.SANDBOX, trim: choice);
        }

        // catches (review blocker on the first fail-closed cut): a mining start whose
        // start undock cannot be told apart (no re-dock target pid, so both of its
        // children are on the transporter's line) returning an EMPTY set. The mining
        // span check is one-sided on the start (an earlier derived start is clipped by
        // the floor), so the empty set built a route that drew depot A and depot B over
        // the live depots (reviewer probe: ExcludedIntervalKeys [depotB/seg1,
        // root/seg2@dock1, root/seg3], span 0..3500). The ambiguous undock is skipped,
        // the rest still applies, and with one carrier candidate at T the depot's leg is
        // cut as a pre-start separation: both shapes build with both depots cut.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HarvestStart_Redock_BuildCutsBothDepots(bool withPids)
        {
            RecordingTree tree = WithDrillOnTransit(BuildRedockTree(withPids));

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, HarvestChoice());

            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            HashSet<string> excluded = outcome.Route.ExcludedIntervalKeys;
            Assert.Contains("depotA", excluded);
            Assert.Contains("depotB", excluded);
            Assert.DoesNotContain("transit", excluded);
            Assert.Equal(HarvestUT, outcome.Route.SpanStartFloorUT, 6);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.Equal(RouteTrimTests.StartUndockUT, start, 6);
            Assert.Equal(RedockUT, end, 6);

            var effective = new HashSet<string>(excluded);
            effective.UnionWith(RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, outcome.Route));
            Assert.Contains("depotA", effective);
            Assert.Contains("depotB", effective);
            Assert.DoesNotContain("transit", effective);
            Assert.DoesNotContain(logLines, l => l.Contains("start-trim-unresolved"));
        }

        // catches: the ambiguous start undock before T refusing the mining start, or
        // returning an empty set, where the transport's interval is the only carrier
        // candidate at T, so the depot's leg is cut as a pre-start separation.
        [Fact]
        public void HarvestStart_AmbiguousUndockBeforeT_OneCandidate_CutsTheDepot()
        {
            RecordingTree tree = WithDrillOnTransit(BuildRedockTree(withPids: false));

            HashSet<string> keys = RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                tree, HarvestUT, new List<string> { "dockedB2" }, RedockUT, out string unresolved);

            Assert.Null(unresolved);
            Assert.Contains("depotA", keys);
            Assert.Contains("depotB", keys);
            Assert.DoesNotContain("transit", keys);
            Assert.Contains(logLines, l => l.Contains("ComputeHarvestStartExcludedIntervalKeys:")
                && l.Contains("cannot tell the depot side of an undock before the mining start")
                && l.Contains("ambiguousUndocks=1") && l.Contains("carrierCandidates=1")
                && l.Contains("-> one carrier candidate"));
        }

        // The re-dock tree with the chains naming depot B as the docked recording's
        // continuation (the docked recording kept the depot's identity): depot B's leg
        // out of the start undock is root/seg1 (1500..3500) of the launch line, and
        // the transport's leg is the peeled transit line.
        private static RecordingTree ChainsFollowDepotB(RecordingTree tree)
        {
            tree.Recordings["depotB"].ChainId = "C0";
            tree.Recordings["depotB"].ChainIndex = 2;
            int k = 0;
            foreach (string id in new[] { "transit", "dockedA", "survivor", "dockedB2", "final" })
            {
                tree.Recordings[id].ChainId = "C9";
                tree.Recordings[id].ChainIndex = k++;
            }
            return tree;
        }

        // catches: the ambiguous start undock before T (no re-dock target pid) skipped
        // where the docked recording kept the depot's identity: depot B's leg (root/seg1)
        // then reads as a carrier beside the transport's own interval and would be drawn
        // over the live depot. Two carrier candidates at T: the trim reports it and the
        // build refuses start-trim-unresolved.
        [Fact]
        public void HarvestStart_AmbiguousUndockBeforeT_DepotOnTheLaunchLine_Refuses()
        {
            RecordingTree tree = WithDrillOnTransit(ChainsFollowDepotB(BuildRedockTree(withPids: false)));

            RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                tree, HarvestUT, new List<string> { "dockedB2" }, RedockUT, out string unresolved);
            Assert.Equal("ambiguous-undock-before-start", unresolved);
            Assert.Contains(logLines, l => l.Contains("ComputeHarvestStartExcludedIntervalKeys:")
                && l.Contains("carrierCandidates=2") && l.Contains("unresolved=ambiguous-undock-before-start"));

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, HarvestChoice());
            Assert.Null(outcome.Route);
            Assert.Equal("start-trim-unresolved", outcome.RejectReason);
            Assert.Contains(logLines, l => l.Contains("BuildRoute rejected: start-trim-unresolved")
                && l.Contains("start=harvest") && l.Contains("cause=ambiguous-undock-before-start"));
        }

        // The KSC shuttle tree where survivor docks back into depot A, the stop it
        // undocked from at 3000, at 3500 (window w-a2), then undocks into final and
        // depotA2. Without the target pid the re-dock is an unresolved merge, so the
        // undock at 3000, inside a Stop start's span (1500..3500), has both children on
        // the transporter's line.
        private static RecordingTree BuildRedockIntoATree(bool withPids)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(withStages: false);
            tree.Recordings["depotA"].ExplicitEndUT = RedockUT;
            tree.Recordings["survivor"].ExplicitEndUT = RedockUT;
            Recording dockedA2 = RouteTrimTests.Leg("dockedA2", 9, "C0", 5, RedockUT, 3800.0);
            RouteConnectionWindow w = RouteTrimTests.DeliverAtC();
            w.WindowId = "w-a2";
            w.TransferTargetVesselPid = RouteTrimTests.DepotAPid;
            w.EndpointAtDock = RouteTrimTests.Depot(RouteTrimTests.DepotAPid);
            dockedA2.RouteConnectionWindows = new List<RouteConnectionWindow> { w };
            tree.AddOrReplaceRecording(dockedA2);
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("final", 10, "C0", 6, 3800.0, 4200.0));
            tree.AddOrReplaceRecording(RouteTrimTests.Leg("depotA2", 11, "C2", 1, 3800.0, 4000.0));
            var redock = new BranchPoint
            {
                Id = "redockA-bp",
                Type = BranchPointType.Dock,
                UT = RedockUT,
                ParentRecordingIds = new List<string> { "survivor", "depotA" },
                ChildRecordingIds = new List<string> { "dockedA2" }
            };
            tree.BranchPoints.Add(redock);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undockA2-bp",
                Type = BranchPointType.Undock,
                UT = 3800.0,
                SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "dockedA2" },
                ChildRecordingIds = new List<string> { "final", "depotA2" }
            });
            if (withPids)
            {
                foreach (string id in new[] { "root", "dockedB", "transit", "dockedA", "survivor", "final" })
                    tree.Recordings[id].VesselPersistentId = TransportPid;
                tree.Recordings["depotB"].VesselPersistentId = RouteTrimTests.DepotBPid;
                tree.Recordings["depotA"].VesselPersistentId = RouteTrimTests.DepotAPid;
                redock.TargetVesselPersistentId = RouteTrimTests.DepotAPid;
            }
            return tree;
        }

        // catches: a Stop start whose span holds an undock that cannot be told apart
        // returning an empty set and relying on the span check. Depot A's leg
        // (3000..3500) ends inside the span, so it moves neither end: the empty set
        // built a route that drew depot A over the live depot. The build refuses
        // start-trim-unresolved; with the target pid the undock is told apart and the
        // route builds with depot A cut.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StopStart_AmbiguousUndockInSpan_RefusesOrCutsTheDepot(bool withPids)
        {
            RecordingTree tree = BuildRedockIntoATree(withPids);

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, RouteTrimTests.StopAt("w-b"));

            if (!withPids)
            {
                Assert.Null(outcome.Route);
                Assert.Equal("start-trim-unresolved", outcome.RejectReason);
                Assert.Contains(logLines, l => l.Contains("BuildRoute rejected: start-trim-unresolved")
                    && l.Contains("start=stop") && l.Contains("cause=ambiguous-undock-in-span"));
                Assert.Equal("The recorded flight cannot be cut cleanly at that point.",
                    RouteTrimRefusals.Sentence(outcome.RejectReason));
                return;
            }
            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            HashSet<string> excluded = outcome.Route.ExcludedIntervalKeys;
            Assert.Contains("depotA", excluded);
            Assert.Contains("depotB", excluded);
            Assert.DoesNotContain("transit", excluded);
            Assert.DoesNotContain("survivor", excluded);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.Equal(RouteTrimTests.StartUndockUT, start, 6);
            Assert.Equal(RedockUT, end, 6);
        }

        // catches: the same ambiguous in-span undock on a mining start building (its
        // span check is one-sided on the start, so it could not refuse either).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void HarvestStart_AmbiguousUndockInSpan_RefusesOrCutsTheDepot(bool withPids)
        {
            RecordingTree tree = WithDrillOnTransit(BuildRedockIntoATree(withPids));

            RouteBuilder.RouteBuildOutcome outcome = Build(tree, HarvestChoice());

            if (!withPids)
            {
                Assert.Null(outcome.Route);
                Assert.Equal("start-trim-unresolved", outcome.RejectReason);
                Assert.Contains(logLines, l => l.Contains("BuildRoute rejected: start-trim-unresolved")
                    && l.Contains("start=harvest") && l.Contains("cause=ambiguous-undock-in-span"));
                return;
            }
            Assert.True(outcome.Route != null, "reject " + outcome.RejectReason);
            HashSet<string> excluded = outcome.Route.ExcludedIntervalKeys;
            Assert.Contains("depotA", excluded);
            Assert.Contains("depotB", excluded);
            Assert.DoesNotContain("transit", excluded);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.Equal(RouteTrimTests.StartUndockUT, start, 6);
            Assert.Equal(RedockUT, end, 6);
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
