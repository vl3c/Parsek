using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The run-level cargo balance on a flight of two docks with one recording per leg, as the
    /// recorder makes them (todo ROUTE-TWO-DROPS-REFUSED): the gain check and the flow closure
    /// start at the leg after the first undock, so what the first stop gave or took is already in
    /// that leg's start amounts and must not be counted again, neither as cargo given away (two
    /// drops read as over-delivered) nor as cargo taken on (an earlier pickup hides a later gain
    /// nobody witnessed).
    /// </summary>
    [Collection("Sequential")]
    public class RouteTwoDropFlowTests : System.IDisposable
    {
        public RouteTwoDropFlowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private const uint T = 100u;

        private static Dictionary<string, ResourceAmount> Ore(double amount)
            => new Dictionary<string, ResourceAmount>
               { ["Ore"] = new ResourceAmount { amount = amount, maxAmount = 1000.0 } };

        private static RouteRunCargoManifest Manifest(double start, double end, params uint[] parts)
            => new RouteRunCargoManifest
            {
                TransportPartPersistentIds = new List<uint>(parts),
                StartTransportResources = Ore(start),
                EndTransportResources = Ore(end),
                EndCaptured = true,
            };

        private static Recording Rec(string id, double start, double end, string parentBp = null,
            RouteRunCargoManifest manifest = null, RouteConnectionWindow window = null)
        {
            return new Recording
            {
                RecordingId = id,
                TreeId = "tree-two-drops",
                VesselName = "Tanker",
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                ParentBranchPointId = parentBp,
                RouteRunManifest = manifest,
                RouteConnectionWindows = window == null
                    ? null : new List<RouteConnectionWindow> { window },
            };
        }

        // aboard / depot: Ore in the transport and in the depot at the dock and at the undock.
        private static RouteConnectionWindow Window(string id, uint depotPid, uint depotPart,
            double dockUT, double undockUT, double aboardAtDock, double aboardAtUndock,
            double depotAtDock, double depotAtUndock)
        {
            return new RouteConnectionWindow
            {
                WindowId = id,
                DockUT = dockUT,
                UndockUT = undockUT,
                TransferTargetVesselPid = depotPid,
                TransferKind = RouteConnectionKind.DockingPort,
                TransportPartPersistentIds = new List<uint> { T },
                EndpointPartPersistentIds = new List<uint> { depotPart },
                DockTransportResources = Ore(aboardAtDock),
                UndockTransportResources = Ore(aboardAtUndock),
                DockEndpointResources = Ore(depotAtDock),
                UndockEndpointResources = Ore(depotAtUndock),
                EndpointAtDock = new RouteEndpoint
                {
                    VesselPersistentId = depotPid, BodyName = "Kerbin",
                    Latitude = 1.0, Longitude = depotPid, Altitude = 3.0, IsSurface = true,
                },
                TransferEndpointSituation = 1,
            };
        }

        private static BranchPoint Bp(string id, BranchPointType type, double ut, string parent, params string[] children)
            => new BranchPoint
            {
                Id = id, Type = type, UT = ut,
                ParentRecordingIds = new List<string> { parent },
                ChildRecordingIds = new List<string>(children),
            };

        private static RecordingTree Tree(string active, Recording[] recs, params BranchPoint[] bps)
        {
            recs[0].StartBodyName = "Kerbin";
            recs[0].LaunchSiteName = "LaunchPad";
            var tree = new RecordingTree { Id = "tree-two-drops", RootRecordingId = recs[0].RecordingId, ActiveRecordingId = active };
            foreach (Recording r in recs) tree.AddOrReplaceRecording(r);
            tree.BranchPoints.AddRange(bps);
            return tree;
        }

        // Launch with 200 Ore, leave 100 at A (docked 50-100), 100 at B (docked 200-300). The ship
        // kept focus at both docks, so every leg carries a complete run manifest.
        private static RecordingTree Flight(bool hopManifest)
        {
            return Tree("dockedB", new[]
                {
                    Rec("root", 0.0, 50.0, null, Manifest(200.0, 200.0, T)),
                    Rec("dockedA", 50.0, 100.0, "bp-dockA", Manifest(200.0, 200.0, T, 201u),
                        Window("w-a", 9001u, 201u, 50.0, 100.0, 200.0, 100.0, 0.0, 100.0)),
                    Rec("hop", 100.0, 200.0, "bp-undockA", hopManifest ? Manifest(100.0, 100.0, T) : null),
                    Rec("depotA", 100.0, 110.0, "bp-undockA"),
                    Rec("dockedB", 200.0, 300.0, "bp-dockB", Manifest(100.0, 100.0, T, 202u),
                        Window("w-b", 9002u, 202u, 200.0, 300.0, 100.0, 0.0, 0.0, 100.0)),
                },
                Bp("bp-dockA", BranchPointType.Dock, 50.0, "root", "dockedA"),
                Bp("bp-undockA", BranchPointType.Undock, 100.0, "dockedA", "hop", "depotA"),
                Bp("bp-dockB", BranchPointType.Dock, 200.0, "hop", "dockedB"));
        }

        // catches: the first drop counted against what the ship carried after it.
        // false is the control (the ship lost focus at A's undock, so its hop has no manifest).
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoDropsOfWhatWasLaunched_IsARoute(bool hopManifest)
        {
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(Flight(hopManifest), RouteAnalysisLogMode.Quiet);
            Assert.True(r.IsEligible, $"refused {r.Status} \"{r.RejectDetail}\"");
            Assert.Equal(2, r.Stops.Count);
        }

        // Launch empty, take 100 Ore at A, arrive at B with atB aboard and leave all of it there.
        private static RecordingTree PickupThenDrop(double atB)
        {
            return Tree("dockedB", new[]
                {
                    Rec("root", 0.0, 50.0, null, Manifest(0.0, 0.0, T)),
                    Rec("dockedA", 50.0, 100.0, "bp-dockA", Manifest(100.0, 100.0, T, 201u),
                        Window("w-a", 9001u, 201u, 50.0, 100.0, 0.0, 100.0, 100.0, 0.0)),
                    Rec("hop", 100.0, 200.0, "bp-undockA", Manifest(100.0, atB, T)),
                    Rec("depotA", 100.0, 110.0, "bp-undockA"),
                    Rec("dockedB", 200.0, 300.0, "bp-dockB", Manifest(atB, atB, T, 202u),
                        Window("w-b", 9002u, 202u, 200.0, 300.0, atB, 0.0, 0.0, atB)),
                },
                Bp("bp-dockA", BranchPointType.Dock, 50.0, "root", "dockedA"),
                Bp("bp-undockA", BranchPointType.Undock, 100.0, "dockedA", "hop", "depotA"),
                Bp("bp-dockB", BranchPointType.Dock, 200.0, "hop", "dockedB"));
        }

        // The control: what was taken at A is what arrives at B.
        [Fact]
        public void PickupThenDrop_IsARoute()
        {
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(PickupThenDrop(100.0), RouteAnalysisLogMode.Quiet);
            Assert.True(r.IsEligible, $"refused {r.Status} \"{r.RejectDetail}\"");
            Assert.Equal(2, r.Stops.Count);
        }

        // catches: the 100 Ore loaded at A explaining another 100 that appeared on the way to B.
        [Fact]
        public void GainOnTheHop_IsNotHiddenByTheEarlierPickup()
        {
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(PickupThenDrop(200.0), RouteAnalysisLogMode.Quiet);
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, r.Status);
            Assert.Equal("Ore: 100.0 gained, 0.0 harvested", r.RejectDetail);
        }
    }
}
