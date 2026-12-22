using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// todo ROUTE-TRIM-STOP-START-SPAN-CUT: a Stop start at rover B on the rover C relay
    /// (the hand-flown tree of <see cref="RoverRelayCOracleTests"/>, the same tree the
    /// harness fixture <c>rover-relay-c-recorded</c> carries, lane RVR-24).
    ///
    /// <para>The recording docked at B keeps B's identity, so the composition's line
    /// follows B out of the start undock (B's leg is the <c>/seg1</c> interval of the
    /// launch line) and the transport's leg to A is the peeled child of that undock. The
    /// plain start trim cut every origin-undock child, the transport's leg included, and
    /// the stop-start carrier check read the launch line (B's leg) as the carrier, so the
    /// selection spanned B's leg [212.54 .. 227.76] instead of the transport's
    /// [212.54 .. 274.18] and the build refused <c>origin-span-mismatch</c>.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RoverRelayCStopStartTrimTests : IDisposable
    {
        private const string StartWindowId = "dock-155.8200000000059-target-90564594";
        private const string LaunchRecordingId = RoverRelayCOracleTests.RootRecordingId;
        private const string DepotBLegKey = LaunchRecordingId + "/seg1";
        private const string DepotBRecordingId = "9fed706a8b85498e9f20a06aa80c3464";
        private const string TransportRecordingId = "5c8476924adb4a1d8bf0215034b69e78";
        private const double StartUndockUT = 212.54000000003492;
        private const double DeliveryDockUT = 274.18000000004059;

        private readonly List<string> logLines = new List<string>();

        public RoverRelayCStopStartTrimTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResourceTransferability.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
        }

        public void Dispose()
        {
            MissionStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static RouteTrimChoice StopAtB()
        {
            return new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = StartWindowId }
            };
        }

        // The lane's route: created Paused from the Default (KSC-origin) candidate.
        private static Route BuildDefaultPausedRoute(RecordingTree tree)
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, $"default analysis must be eligible, got {analysis.Status}");
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, RouteTrimTests.Inputs(1000.0), Game.Modes.SANDBOX,
                idFactory: () => "relay-c", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);
            Assert.Null(built.RejectReason);
            return built.Route;
        }

        private static RouteTrimApplyContext Context(RecordingTree tree)
        {
            return new RouteTrimApplyContext
            {
                Tree = tree,
                CurrentUT = 5000.0,
                EndpointName = e => "Depot " + e.VesselPersistentId,
                EventEmitter = ev => { }
            };
        }

        // catches: the Stop start at B refused origin-span-mismatch (derived end 227.76,
        // B's leg) because the start trim cut the transport's own leg out of the start
        // undock; and the trimmed route's origin draw / delivery not being B's 154.4
        // LiquidFuel and three parts.
        [Fact]
        public void Trim_StopStartAtRoverB_AppliesWithTheTransportLegAsTheSpan()
        {
            RecordingTree tree = RoverRelayCOracleTests.LoadTree();
            Route route = BuildDefaultPausedRoute(tree);

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, StopAtB(), Context(tree));

            Assert.True(outcome.Applied, outcome.Refusal + " " + outcome.RefusalDetail);
            Assert.Equal(RouteStartKind.Stop, route.StartKind);
            Assert.Equal(StartWindowId, route.StartWindowId);
            Assert.Equal(StartUndockUT, route.DispatchWindowEpochUT, 6);
            Assert.Equal(StartUndockUT, route.RecordedOriginUndockUT, 6);
            Assert.Equal(DeliveryDockUT, route.RecordedDockUT, 6);
            Assert.Equal(61.64, route.TransitDuration, 3);

            // B pays what A gets: 154.4 LiquidFuel and three stored parts, nothing minted.
            Assert.False(route.IsKscOrigin);
            Assert.Equal(RoverRelayCOracleTests.RoverBPid, route.Origin.VesselPersistentId);
            Assert.Single(route.CostManifest);
            Assert.Equal(154.4, route.CostManifest["LiquidFuel"], 3);
            Assert.Equal(3, route.InventoryCostManifest.Count);
            RouteStop stop = Assert.Single(route.Stops);
            Assert.Equal(RoverRelayCOracleTests.LanderAPid, stop.Endpoint.VesselPersistentId);
            Assert.Single(stop.DeliveryManifest);
            Assert.Equal(154.4, stop.DeliveryManifest["LiquidFuel"], 3);
            Assert.Equal(3, stop.InventoryDeliveryManifest.Count);

            // B's leg out of the start undock is cut, the transport's leg is drawn.
            HashSet<string> excluded = route.ExcludedIntervalKeys;
            Assert.Contains(DepotBLegKey, excluded);
            Assert.DoesNotContain(TransportRecordingId, excluded);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, excluded, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 6);
            Assert.Equal(DeliveryDockUT, end, 6);

            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim applied:")
                && l.Contains("newSpan=212.54000000003492..274.18000000004059")
                && l.Contains("transit=61.64"));
            Assert.DoesNotContain(logLines, l => l.Contains("origin-span-mismatch"));
        }

        // catches: the Trim window greying the B start row (its dry build refused), or the
        // M-MIS-9 auto-exclude re-deriving the plain start trim after the trim and so
        // hiding the transport's leg again.
        [Fact]
        public void StopStartAtRoverB_RowOfferedAndAutoExcludeKeepsTheTransportLeg()
        {
            RecordingTree tree = RoverRelayCOracleTests.LoadTree();
            RouteTrimSectionSet set = RouteTrimService.BuildSections(
                tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet), null);
            RouteTrimSection flight = set.Rows.Single(r =>
                r.Kind == RouteTrimSectionKind.Flight && r.FromWindowId == StartWindowId);
            Assert.True(flight.CanStartHere, flight.StartRefusal);
            Assert.Null(flight.StartRefusal);

            Route route = BuildDefaultPausedRoute(tree);
            Assert.True(RouteTrimService.Apply(route, StopAtB(), Context(tree)).Applied);

            HashSet<string> auto = RouteBackingMission.ComputeAutoExcludedNewIntervalKeys(tree, route);
            Assert.DoesNotContain(TransportRecordingId, auto);
            var effective = new HashSet<string>(route.ExcludedIntervalKeys);
            effective.UnionWith(auto);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, effective, out double start, out double end));
            Assert.Equal(StartUndockUT, start, 6);
            Assert.Equal(DeliveryDockUT, end, 6);
        }

        // catches: the plain start trim (a Default mid-tree origin) changing: with no
        // transporter dock given it still cuts every origin-undock child.
        [Fact]
        public void StartTrim_WithoutTheTransporterDock_IsThePlainRule()
        {
            RecordingTree tree = RoverRelayCOracleTests.LoadTree();

            HashSet<string> plain = RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, StartUndockUT);
            HashSet<string> nan = RouteBackingMission.ComputeStartExcludedIntervalKeys(tree, StartUndockUT, double.NaN);
            HashSet<string> stop = RouteBackingMission.ComputeStartExcludedIntervalKeys(
                tree, StartUndockUT, DeliveryDockUT);

            Assert.True(plain.SetEquals(nan));
            Assert.Contains(TransportRecordingId, plain);
            Assert.DoesNotContain(TransportRecordingId, stop);
            Assert.True(stop.IsSubsetOf(plain));
        }

        // catches (mining start, same shape): a depot that undocked before T while the
        // docked recording kept its identity being read as the carrier at T (its /seg1
        // key's base is on the transport's line), so it stays drawn past T.
        [Fact]
        public void HarvestStart_DepotLegOfAnEarlierUndock_NotReadAsTheCarrier()
        {
            RecordingTree tree = RoverRelayCOracleTests.LoadTree();

            HashSet<string> keys = RouteBackingMission.ComputeHarvestStartExcludedIntervalKeys(
                tree, 220.0, new List<string> { RoverRelayCOracleTests.DeliveryRecordingId }, DeliveryDockUT);

            Assert.Contains(DepotBLegKey, keys);
            Assert.DoesNotContain(TransportRecordingId, keys);
            Assert.Contains(logLines, l => l.Contains("ComputeHarvestStartExcludedIntervalKeys:")
                && l.Contains("carriers=[" + TransportRecordingId + "]"));
            Assert.DoesNotContain(DepotBRecordingId, keys);
            Assert.True(RouteBackingMission.TryComputeSelectionSpan(tree, keys, out double start, out double end));
            Assert.True(start <= 220.0 + 1e-6, start.ToString("R", CultureInfo.InvariantCulture));
            Assert.True(end >= DeliveryDockUT - 1e-6, end.ToString("R", CultureInfo.InvariantCulture));
        }
    }
}
