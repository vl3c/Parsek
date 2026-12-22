using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using F = Parsek.Tests.Logistics.RouteTrimTests;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The dry build of a trimmed route's loop unit (plan-route-loop-start-choice.md 3 T3, plan
    /// plan-routes-1-0-6.md T4.1d): a trim whose loop cannot be built, or ends before a stop's
    /// dock, is refused by the row, the preview, the apply and a trimmed create. An inter-body
    /// start in a parking orbit is not one of them: its unit builds and is re-aimed.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTrimLoopUnitTests : IDisposable
    {
        private const string LoopSentence =
            "That part of the flight cannot be repeated: the ship would never reach every stop.";

        private readonly List<string> logLines = new List<string>();

        public RouteTrimLoopUnitTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
        }

        public void Dispose()
        {
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            MissionStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // The KSC shuttle whose leg to the last dock was recorded only until half a second
        // before that dock: inside the builder's one-second span tolerance, but the loop ends
        // before the dock, so no run ever delivers.
        private static RecordingTree LegEndsBeforeTheDock()
        {
            RecordingTree tree = F.BuildKscShuttleTree(withStages: false);
            tree.AddOrReplaceRecording(F.Leg("transit", 2, "C0", 2, F.StartUndockUT, F.DeliveryDockUT - 0.5));
            return tree;
        }

        private static Route DefaultPausedRoute(RecordingTree tree)
        {
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet), tree, F.Inputs(),
                Game.Modes.SANDBOX, idFactory: () => "route-loop-unit", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);
            Assert.Null(built.RejectReason);
            return built.Route;
        }

        private static bool BuildUnit(Route route, RecordingTree tree, IBodyInfo bodies,
            out GhostPlaybackLogic.LoopUnit unit)
        {
            return MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                RouteBackingMission.BuildMission(route, 0.0), new List<RecordingTree> { tree },
                tree.Recordings.Values.ToList(), 30.0, bodies, TransitedBodyRotationMode.Loose, false, out unit);
        }

        // catches: the preview offering a trim whose loop ends before the dock (the route would
        // fly for ever and never deliver), or its confirm button staying live.
        [Fact]
        public void Preview_LoopEndsBeforeTheDock_RefusedWithItsSentence()
        {
            RecordingTree tree = LegEndsBeforeTheDock();
            RouteTrimChoice choice = F.StopAt("w-b");
            RouteBuilder.RouteBuildOutcome built = F.BuildStop(tree);
            Assert.Null(built.RejectReason);
            Assert.True(BuildUnit(built.Route, tree, null, out GhostPlaybackLogic.LoopUnit unit));
            Assert.False(RouteLoopClock.IsDockUTInSpan(unit, built.Route.RecordedDockUT));

            RouteTrimPreview preview = RouteTrimService.Preview(tree, choice);

            Assert.False(preview.Eligible);
            Assert.Null(preview.Scratch);
            Assert.Equal(RouteTrimRefusals.NotEligible, preview.Refusal);
            Assert.Equal(RouteTrimRefusals.LoopNotBuildable, preview.RefusalDetail);
            Assert.Equal(LoopSentence, preview.Sentence);
            var selection = new RouteTrimSelection { Choice = choice };
            Assert.Equal(LoopSentence, RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Trim, selection, preview, null));
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim loop unit refused")
                && l.Contains("built=1") && l.Contains("dockOutsideSpan=" + F.DeliveryDockUT.ToString("R")));
        }

        // catches: the leg's row still offered as a start the preview then refuses.
        [Fact]
        public void Sections_LoopEndsBeforeTheDock_RowCannotStart()
        {
            RecordingTree tree = LegEndsBeforeTheDock();

            RouteTrimSectionSet set = RouteTrimService.BuildSections(
                tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet), null);

            RouteTrimSection leg = set.Rows.Single(r => r.FromWindowId == "w-b" && r.Kind == RouteTrimSectionKind.Flight);
            Assert.False(leg.CanStartHere);
            Assert.Equal(RouteTrimRefusals.LoopNotBuildable, leg.StartRefusal);
        }

        // catches: the apply (the seam's action=trim, or a stale window) storing such a trim,
        // or a trimmed create storing the route.
        [Fact]
        public void ApplyAndCreate_LoopEndsBeforeTheDock_StoreNothing()
        {
            RecordingTree tree = LegEndsBeforeTheDock();
            Route route = DefaultPausedRoute(tree);
            var before = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, before);

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, F.StopAt("w-b"),
                new RouteTrimApplyContext { Tree = tree, CurrentUT = 5000.0 });

            Assert.False(outcome.Applied);
            Assert.Equal(RouteTrimRefusals.LoopNotBuildable, outcome.RefusalDetail);
            Assert.Equal(LoopSentence, outcome.Sentence);
            var after = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, after);
            Assert.Equal(before.ToString(), after.ToString());
            Assert.Empty(RouteEventLog.Events);

            var candidate = new RouteCandidate
            {
                Tree = tree,
                Analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet)
            };
            RouteCreationService.RouteCreateOutcome created = RouteCreationService.CreatePausedFromCandidate(
                candidate, "Trimmed", 1000.0, Game.Modes.SANDBOX, 5000.0, F.StopAt("w-b"));

            Assert.Null(created.Route);
            Assert.Equal(RouteTrimRefusals.NotEligible, created.RejectReason);
            Assert.Equal(RouteTrimRefusals.LoopNotBuildable, created.TrimRefusalDetail);
            Assert.Empty(RouteStore.CommittedRoutes);
        }

        // catches: a loop with no member at all read as fine, and a probe that leaves its
        // derived caches on the route (the route's own first build would then log nothing).
        [Fact]
        public void Refusal_NoMemberInTheLoop_Refused_AndAProbeLeavesTheRouteAsItWas()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = F.BuildStop(tree).Route;
            Assert.Null(RouteTrimService.LoopUnitRefusal(tree, route, F.StopAt("w-b")));
            Assert.Null(route.IntermediateStopRenderSignature);
            Assert.Null(route.AutoExcludeTopologySignature);

            foreach (MissionCompositionNode root in MissionCompositionBuilder.Build(MissionStructureBuilder.Build(tree)))
                ExcludeAll(root, route.ExcludedIntervalKeys);
            Assert.Equal(RouteTrimRefusals.LoopNotBuildable, RouteTrimService.LoopUnitRefusal(tree, route, F.StopAt("w-b")));
            Assert.Contains(logLines, l => l.Contains("Trim loop unit refused") && l.Contains("built=0"));
        }

        private static void ExcludeAll(MissionCompositionNode node, HashSet<string> into)
        {
            if (!string.IsNullOrEmpty(node.HeadLegId))
                into.Add(node.HeadLegId);
            foreach (MissionCompositionNode child in node.Children)
                ExcludeAll(child, into);
        }

        // ---- The inter-body start in a parking orbit (plan T3's named case) -----------------

        private static OrbitSegment Seg(string body, double startUT, double endUT, double sma, double ecc)
        {
            return new OrbitSegment
            {
                bodyName = body, startUT = startUT, endUT = endUT,
                semiMajorAxis = sma, eccentricity = ecc, epoch = startUT
            };
        }

        // Launch, load at depot B in Kerbin orbit, undock into a parking orbit, transfer to Duna
        // and deliver there. recordedCoast false: the coast around the Sun was never recorded.
        private static RecordingTree DunaRunFromAParkingOrbit(bool recordedCoast)
        {
            const double soiExit = F.StartUndockUT + 200.0;
            const double soiEntry = F.DeliveryDockUT - 200.0;
            RecordingTree tree = F.BuildKscShuttleTree(withStages: false);
            tree.Recordings["root"].OrbitSegments.Add(Seg("Kerbin", 300.0, 1000.0, 700000.0, 0.0));
            Recording transit = tree.Recordings["transit"];
            transit.OrbitSegments.Add(Seg("Kerbin", F.StartUndockUT, soiExit, 700000.0, 0.0));
            if (recordedCoast)
                transit.OrbitSegments.Add(Seg("Sun", soiExit, soiEntry, 1.5e10, 0.2));
            transit.OrbitSegments.Add(Seg("Duna", soiEntry, F.DeliveryDockUT, 500000.0, 0.1));
            return tree;
        }

        // Characterization: the loop of a trim that starts in the parking orbit builds, holds the
        // dock and is re-aimed, launch member or not, so the preview offers it. Without a
        // recorded coast no re-aim is possible and the loop runs on the flat interval; that is
        // the untrimmed route's own fallback on the same flight, so the trim is not refused.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Preview_InterBodyStartInAParkingOrbit_Offered_ReaimedLikeTheUntrimmedRoute(bool recordedCoast)
        {
            RecordingTree tree = DunaRunFromAParkingOrbit(recordedCoast);
            var bodies = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();

            RouteTrimPreview preview = RouteTrimService.Preview(tree, F.StopAt("w-b"));

            Assert.True(preview.Eligible, preview.RefusalDetail);
            Assert.True(BuildUnit(preview.Scratch, tree, bodies, out GhostPlaybackLogic.LoopUnit unit));
            Assert.Equal(F.StartUndockUT, unit.SpanStartUT);
            Assert.True(RouteLoopClock.IsDockUTInSpan(unit, preview.Scratch.RecordedDockUT));
            Assert.Equal(recordedCoast, unit.IsReaim);
            Assert.True(BuildUnit(DefaultPausedRoute(tree), tree, bodies, out GhostPlaybackLogic.LoopUnit untrimmed));
            Assert.Equal(recordedCoast, untrimmed.IsReaim);
        }
    }
}
