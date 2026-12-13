using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// todo ROUTE-ORIGIN-PEELED-TRANSPORT-REFUSED (lane LSD-5, 2026-12-13): a Default route
    /// whose origin is a docked depot mid-tree, where the docked recording kept the depot's
    /// identity (KSP keeps the station dominant at a dock). On the origin undock the
    /// composition's line follows the depot, and the transport's leg to the delivery is the
    /// PEELED child of that undock. The plain start trim cut every origin-undock child, the
    /// transport's leg included, so the selection ended with the depot's own post-undock leg
    /// and the build refused <c>origin-span-mismatch</c> although the analysis was eligible.
    ///
    /// <para>The shape is <see cref="RouteTrimTests.BuildKscShuttleTree"/> with a non-KSC
    /// root (a Default mid-tree origin at depot B, window w-b) and the line roles swapped at
    /// the origin undock: depotB continues the launch chain C0 and is the undock's first
    /// child, transit / dockedA / survivor fly on chain CT.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteOriginPeeledTransportTests : IDisposable
    {
        private const double StartUndockUT = RouteTrimTests.StartUndockUT;
        private const double DeliveryDockUT = RouteTrimTests.DeliveryDockUT;

        private readonly List<string> logLines = new List<string>();

        public RouteOriginPeeledTransportTests()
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

        internal static RecordingTree BuildPeeledTransportTree(bool thirdStop = false)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                kscRoot: false, withStages: false, thirdStop: thirdStop);
            SetChain(tree, "depotB", "C0", 2);
            SetChain(tree, "transit", "CT", 0);
            SetChain(tree, "dockedA", "CT", 1);
            SetChain(tree, "survivor", "CT", 2);
            BranchPoint undock = tree.BranchPoints.Single(b => b.Id == "undockB-bp");
            undock.ChildRecordingIds = new List<string> { "depotB", "transit" };
            return tree;
        }

        // Three stops, peeled at the origin B AND at the middle stop A: depot A also keeps
        // the docked recording's identity (it continues chain CT), and the transport flies
        // on as the peeled child survivor (chain CS) to its last dock at C (3500).
        internal static RecordingTree BuildTwoPeelThreeStopTree()
        {
            RecordingTree tree = BuildPeeledTransportTree(thirdStop: true);
            SetChain(tree, "depotA", "CT", 2);
            SetChain(tree, "survivor", "CS", 0);
            SetChain(tree, "dockedC", "CS", 1);
            SetChain(tree, "final", "CS", 2);
            BranchPoint undock = tree.BranchPoints.Single(b => b.Id == "undockA-bp");
            undock.ChildRecordingIds = new List<string> { "depotA", "survivor" };
            return tree;
        }

        // The set a Default route on that tree was built with under the plain rule (before
        // the peeled rule): the end trim at the last dock plus the plain start trim.
        private static HashSet<string> PlainRuleBuiltSet(RecordingTree tree)
        {
            var keys = new HashSet<string>(
                RouteBackingMission.ComputeExcludedIntervalKeys(tree, RouteTrimTests.ThirdDockUT, 0.0));
            keys.UnionWith(RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, StartUndockUT));
            return keys;
        }

        private static string Keys(IEnumerable<string> keys)
        {
            return string.Join(",", keys.OrderBy(k => k, StringComparer.Ordinal));
        }

        private static void SetChain(RecordingTree tree, string id, string chainId, int chainIndex)
        {
            tree.Recordings[id].ChainId = chainId;
            tree.Recordings[id].ChainIndex = chainIndex;
        }

        private static RouteBuilder.RouteBuildOutcome BuildDefault(RecordingTree tree)
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, $"default analysis must be eligible, got {analysis.Status}");
            Assert.True(analysis.IsMidTreeDockedOrigin);
            return RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "peeled", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);
        }

        // The depot's own leg out of the origin undock: the selectable interval of the
        // depot's line (owner head root) that starts at the undock.
        private static string DepotLegKey(RecordingTree tree)
        {
            var keys = new List<string>();
            foreach (MissionCompositionNode root in
                     MissionCompositionBuilder.Build(MissionStructureBuilder.Build(tree)))
                CollectKeysStartingAt(root, StartUndockUT, keys);
            return keys.Single(k => k != "transit");
        }

        private static void CollectKeysStartingAt(MissionCompositionNode node, double ut, List<string> into)
        {
            if (node == null)
                return;
            if (node.IsSelectable && !string.IsNullOrEmpty(node.HeadLegId)
                && !string.IsNullOrEmpty(node.OwnerHeadId) && Math.Abs(node.StartUT - ut) < 1e-6)
                into.Add(node.HeadLegId);
            for (int i = 0; i < node.Children.Count; i++)
                CollectKeysStartingAt(node.Children[i], ut, into);
        }

        // catches: the Default mid-tree origin cutting the transport's peeled leg (the plain
        // start trim), so the selection ends with the depot's own leg and Create refuses
        // origin-span-mismatch; and the depot's post-undock leg left drawn on top of the
        // live depot once the transport's leg is kept.
        [Fact]
        public void Build_DefaultOrigin_PeeledTransport_BuildsWithTheTransportLeg()
        {
            RecordingTree tree = BuildPeeledTransportTree();
            string depotLeg = DepotLegKey(tree);

            RouteBuilder.RouteBuildOutcome outcome = BuildDefault(tree);

            Assert.True(outcome.RejectReason == null, "reject " + outcome.RejectReason);
            Route route = outcome.Route;
            Assert.Equal(RouteStartKind.Default, route.StartKind);
            Assert.Equal(StartUndockUT, route.RecordedOriginUndockUT);
            Assert.Equal(DeliveryDockUT, route.RecordedDockUT);
            Assert.Equal(DeliveryDockUT - StartUndockUT, route.TransitDuration);

            HashSet<string> excluded = route.ExcludedIntervalKeys;
            Assert.DoesNotContain("transit", excluded);
            Assert.Contains(depotLeg, excluded);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 6);
            Assert.Equal(DeliveryDockUT, end, 6);

            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("ComputeStartExcludedIntervalKeys:")
                && l.Contains("transporterChildrenOnLine=1 transporterChildrenKept=1")
                && l.Contains("peeledTransport=1 -> stop-start rule"));
            Assert.DoesNotContain(logLines, l => l.Contains("origin-span-mismatch"));
        }

        // catches: the M-MIS-9 auto-exclude re-deriving the plain start trim for a Default
        // route and so hiding the transport's leg the build kept (the route would render the
        // docked origin depot's stretch only), and the Trim window's dry build refusing the
        // Default row.
        [Fact]
        public void AutoExclude_DefaultOrigin_PeeledTransport_AgreesWithTheBuild()
        {
            RecordingTree tree = BuildPeeledTransportTree();
            Route route = BuildDefault(tree).Route;
            Assert.NotNull(route);

            logLines.Clear();
            HashSet<string> auto = RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route);
            Assert.DoesNotContain("transit", auto);
            // Built under the peeled rule, the route keeps it on re-derivation.
            Assert.Contains(logLines, l => l.Contains("ComputeOriginStartExcludedIntervalKeys:")
                && l.Contains("savedRule=peeled -> stop-start rule"));
            var effective = new HashSet<string>(route.ExcludedIntervalKeys);
            effective.UnionWith(auto);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, effective, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 6);
            Assert.Equal(DeliveryDockUT, end, 6);

            HashSet<string> shared = RouteBackingMission.ComputeOriginStartExcludedIntervalKeys(
                tree, StartUndockUT, DeliveryDockUT, isStopStart: false,
                out string unresolved, out bool peeled);
            Assert.True(peeled);
            Assert.Null(unresolved);
            Assert.True(shared.IsSubsetOf(route.ExcludedIntervalKeys));
        }

        // catches: the Default rule changing for a mid-tree origin whose transport flew on
        // along the composition's line (the shape every Default mid-tree route that built
        // before had): the set must stay the plain start trim exactly, with its plain log line.
        [Fact]
        public void Build_DefaultOrigin_ThroughLineTransport_KeepsThePlainSet()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(kscRoot: false, withStages: false);

            HashSet<string> shared = RouteBackingMission.ComputeOriginStartExcludedIntervalKeys(
                tree, StartUndockUT, DeliveryDockUT, isStopStart: false,
                out string unresolved, out bool peeled);
            HashSet<string> plain = RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, StartUndockUT);
            Assert.False(peeled);
            Assert.Null(unresolved);
            Assert.True(shared.SetEquals(plain));
            Assert.Contains("depotB", plain);
            Assert.DoesNotContain("transit", plain);

            logLines.Clear();
            RouteBuilder.RouteBuildOutcome outcome = BuildDefault(tree);
            Assert.True(outcome.RejectReason == null, "reject " + outcome.RejectReason);
            var expected = new HashSet<string>(
                RouteBackingMission.ComputeExcludedIntervalKeys(tree, DeliveryDockUT, 0.0));
            expected.UnionWith(plain);
            Assert.True(expected.SetEquals(outcome.Route.ExcludedIntervalKeys),
                "got " + string.Join(",", outcome.Route.ExcludedIntervalKeys.OrderBy(k => k, StringComparer.Ordinal)));

            // One start-trim line, the plain one: no transporter fields, no stop-start set.
            string line = Assert.Single(logLines, l => l.Contains("ComputeStartExcludedIntervalKeys:"));
            Assert.DoesNotContain("transporterChildrenOnLine", line);
            Assert.DoesNotContain("peeledTransport", line);
            Assert.Contains("originUndockChildren=2", line);
            Assert.DoesNotContain(logLines, l => l.Contains("ComputeStopStartExcludedIntervalKeys:"));
        }

        // catches: the auto-exclude re-deriving the peeled rule for a SAVED multi-stop
        // Default route that built under the plain rule (the depot at the middle stop also
        // kept its identity, so the leg peeled there supplied the span end): it would add
        // the depot's own leg root/seg1 to a set that still cuts the transport's leg, and
        // the loop span would shrink from 1500..3500 to 3000..3500 against a 2000 s
        // TransitDuration. A saved route keeps the rule it was built under.
        [Fact]
        public void AutoExclude_TwoPeelThreeStops_SavedUnderThePlainRule_KeepsThePlainRule()
        {
            RecordingTree tree = BuildTwoPeelThreeStopTree();
            HashSet<string> saved = PlainRuleBuiltSet(tree);
            Assert.Contains("transit", saved);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, saved, out double savedStart, out double savedEnd));
            Assert.Equal(StartUndockUT, savedStart, 6);
            Assert.Equal(RouteTrimTests.ThirdDockUT, savedEnd, 6);

            var route = new Route
            {
                Id = "saved-plain",
                StartKind = RouteStartKind.Default,
                RecordedOriginUndockUT = StartUndockUT,
                RecordedDockUT = RouteTrimTests.ThirdDockUT,
                TransitDuration = RouteTrimTests.ThirdDockUT - StartUndockUT,
                SourceRefs = tree.Recordings.Keys
                    .Select(id => new RouteSourceRef { RecordingId = id }).ToList(),
                ExcludedIntervalKeys = new HashSet<string>(saved)
            };

            logLines.Clear();
            HashSet<string> auto = RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route);
            Assert.True(auto.Count == 0, "auto-excluded " + Keys(auto));
            var effective = new HashSet<string>(route.ExcludedIntervalKeys);
            effective.UnionWith(auto);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, effective, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 6);
            Assert.Equal(RouteTrimTests.ThirdDockUT, end, 6);
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("ComputeOriginStartExcludedIntervalKeys:")
                && l.Contains("peeledTransport=1")
                && l.Contains("savedRule=plain -> plain rule"));
            Assert.Contains(logLines, l => l.Contains("ComputeAutoExcludedNewIntervalKeys:")
                && l.Contains("startTrimAdded=0"));
        }

        // catches: a NEW Create of the same two-peel three-stop route not taking the peeled
        // rule (the transport's leg out of the origin undock cut, the depot's leg drawn).
        [Fact]
        public void Build_TwoPeelThreeStops_NewCreate_TakesThePeeledRule()
        {
            RecordingTree tree = BuildTwoPeelThreeStopTree();

            RouteBuilder.RouteBuildOutcome outcome = BuildDefault(tree);

            Assert.True(outcome.RejectReason == null, "reject " + outcome.RejectReason);
            Route route = outcome.Route;
            Assert.Equal(RouteTrimTests.ThirdDockUT, route.RecordedDockUT);
            Assert.Equal(RouteTrimTests.ThirdDockUT - StartUndockUT, route.TransitDuration);
            HashSet<string> excluded = route.ExcludedIntervalKeys;
            Assert.DoesNotContain("transit", excluded);
            Assert.Contains("root/seg1", excluded);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 6);
            Assert.Equal(RouteTrimTests.ThirdDockUT, end, 6);
            Assert.Contains(logLines, l => l.Contains("peeledTransport=1 -> stop-start rule"));

            // Re-derived from its own saved set, it keeps the peeled rule and adds nothing.
            logLines.Clear();
            HashSet<string> auto = RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route);
            Assert.True(auto.Count == 0, "auto-excluded " + Keys(auto));
            Assert.Contains(logLines, l => l.Contains("ComputeOriginStartExcludedIntervalKeys:")
                && l.Contains("savedRule=peeled -> stop-start rule"));
        }
    }
}
