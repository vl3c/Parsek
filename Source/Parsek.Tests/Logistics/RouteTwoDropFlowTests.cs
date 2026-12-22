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

        // Launch empty; 100 Ore nobody witnessed is aboard at A and left there; another gain of
        // the same kind on the hop is left at B. A's own window cannot be tied to the flight.
        private static RecordingTree FreeCargoAtBothStops(string aFault, double gainedOnTheHop)
        {
            RecordingTree tree = Tree("dockedB", new[]
                {
                    Rec("root", 0.0, 50.0, null, Manifest(0.0, 100.0, T)),
                    Rec("dockedA", 50.0, 100.0, "bp-dockA", Manifest(100.0, 100.0, T, 201u),
                        Window("w-a", 9001u, 201u, 50.0, 100.0, 100.0, 0.0, 0.0, 100.0)),
                    Rec("hop", 100.0, 200.0, "bp-undockA", Manifest(0.0, gainedOnTheHop, T)),
                    Rec("depotA", 100.0, 110.0, "bp-undockA"),
                    Rec("dockedB", 200.0, 300.0, "bp-dockB", Manifest(gainedOnTheHop, gainedOnTheHop, T, 202u),
                        Window("w-b", 9002u, 202u, 200.0, 300.0, gainedOnTheHop, 0.0, 0.0, gainedOnTheHop)),
                },
                Bp("bp-dockA", BranchPointType.Dock, 50.0, "root", "dockedA"),
                Bp("bp-undockA", BranchPointType.Undock, 100.0, "dockedA", "hop", "depotA"),
                Bp("bp-dockB", BranchPointType.Dock, 200.0, "hop", "dockedB"));
            List<uint> parts = tree.Recordings["dockedA"].RouteConnectionWindows[0].TransportPartPersistentIds;
            if (aFault == "scope-missing")
                parts.Clear();
            else if (aFault == "scope-mismatch")
                parts.Add(999u);
            return tree;
        }

        private static readonly RouteTrimChoice EndAtA = new RouteTrimChoice
        {
            Start = new RouteStartChoice { Kind = RouteStartKind.Default }, EndWindowId = "w-a",
        };

        // catches: ending the loop at A, whose own gain check cannot run, dropping the check that
        // refused the whole flight for free cargo. "none" is the control: A's own check sees it.
        [Theory]
        [InlineData("none", null)]
        [InlineData("scope-missing", RouteAnalysisEngine.TrimRefusal.UntrackedGainInFlight)]
        [InlineData("scope-mismatch", RouteAnalysisEngine.TrimRefusal.UntrackedGainInFlight)]
        public void EarlyEnd_DoesNotSkipTheGainCheckThatRefusedTheFlight(string aFault, string token)
        {
            RecordingTree tree = FreeCargoAtBothStops(aFault, 100.0);
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain,
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet).Status);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, EndAtA);

            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, r.Status);
            Assert.Equal(token, r.TrimRefusalReason);
            Assert.Equal("w-a", r.EndWindowId);
        }

        // catches: the free cargo hidden because another refusal of the whole flight (B's vessel
        // could not be identified) is found before its gain check.
        [Fact]
        public void EarlyEnd_GainBehindAnotherRefusal_StillRefused()
        {
            RecordingTree tree = FreeCargoAtBothStops("scope-missing", 100.0);
            RouteConnectionWindow b = tree.Recordings["dockedB"].RouteConnectionWindows[0];
            b.EndpointAtDock = null;
            b.TransferTargetVesselPid = 0;
            Assert.Equal(RouteAnalysisStatus.MissingEndpointProof,
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet).Status);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, EndAtA);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.UntrackedGainInFlight, r.TrimRefusalReason);
        }

        // catches: the guard refusing an early end when the last dock's check ran and found
        // nothing, or on a flight that qualifies whole.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EarlyEnd_NoGainSeenAnywhere_StaysARoute(bool refusedWhole)
        {
            RecordingTree tree = Flight(hopManifest: true);
            tree.Recordings["dockedA"].RouteConnectionWindows[0].TransportPartPersistentIds.Clear();
            if (refusedWhole)
            {
                RouteConnectionWindow b = tree.Recordings["dockedB"].RouteConnectionWindows[0];
                b.EndpointAtDock = null;
                b.TransferTargetVesselPid = 0;
            }
            Assert.Equal(refusedWhole,
                !RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet).IsEligible);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, EndAtA);
            Assert.True(r.IsEligible, $"refused {r.Status} {r.TrimRefusalReason}");
        }

        // catches: the flow closure of the whole flight (40 Ore more aboard after B, which gave 10)
        // skipped the same way.
        [Fact]
        public void EarlyEnd_DoesNotSkipTheFlowClosureThatRefusedTheFlight()
        {
            RecordingTree tree = Flight(hopManifest: true);
            tree.Recordings["dockedA"].RouteConnectionWindows[0].TransportPartPersistentIds.Clear();
            RouteConnectionWindow b = tree.Recordings["dockedB"].RouteConnectionWindows[0];
            b.UndockTransportResources = Ore(140.0);
            b.DockEndpointResources = Ore(10.0);
            b.UndockEndpointResources = Ore(0.0);
            Assert.Equal(RouteAnalysisStatus.FlowDoesNotClose,
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet).Status);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, EndAtA);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.UntrackedGainInFlight, r.TrimRefusalReason);
        }

        // The flight goes on from B to a third dock whose own check cannot run (the ship lost
        // focus at B's undock) and whose vessel could not be identified, which refuses the whole.
        private static RecordingTree WithUncheckableThirdDock(RecordingTree tree)
        {
            RouteConnectionWindow c = Window("w-c", 0u, 203u, 400.0, 500.0, 0.0, 0.0, 0.0, 0.0);
            c.EndpointAtDock = null;
            tree.AddOrReplaceRecording(Rec("hop2", 300.0, 400.0, "bp-undockB"));
            tree.AddOrReplaceRecording(Rec("depotB", 300.0, 310.0, "bp-undockB"));
            tree.AddOrReplaceRecording(Rec("dockedC", 400.0, 500.0, "bp-dockC", null, c));
            tree.BranchPoints.Add(Bp("bp-undockB", BranchPointType.Undock, 300.0, "dockedB", "hop2", "depotB"));
            tree.BranchPoints.Add(Bp("bp-dockC", BranchPointType.Dock, 400.0, "hop2", "dockedC"));
            tree.ActiveRecordingId = "dockedC";
            Assert.Equal(RouteAnalysisStatus.MissingEndpointProof,
                RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet).Status);
            return tree;
        }

        private static RouteAnalysisResult EndAt(RecordingTree tree, string windowId)
            => RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Default }, EndWindowId = windowId,
            });

        // catches: only the flight's last dock asked, so what a middle dock proves (a gain, or a
        // flow that does not close) refuses the end there but not the end before it.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void EarlyEnd_GainProvenAtAMiddleDock_Refused(bool atTheFlow)
        {
            RecordingTree tree;
            if (atTheFlow)
            {
                tree = Flight(hopManifest: true);
                tree.Recordings["dockedA"].RouteConnectionWindows[0].TransportPartPersistentIds.Add(999u);
                RouteConnectionWindow b = tree.Recordings["dockedB"].RouteConnectionWindows[0];
                b.UndockTransportResources = Ore(140.0);
                b.DockEndpointResources = Ore(10.0);
                b.UndockEndpointResources = Ore(0.0);
            }
            else
            {
                tree = FreeCargoAtBothStops("scope-mismatch", 100.0);
            }
            WithUncheckableThirdDock(tree);
            Assert.Equal(
                atTheFlow ? RouteAnalysisStatus.FlowDoesNotClose : RouteAnalysisStatus.UntrackedCargoGain,
                EndAt(tree, "w-b").Status);

            RouteAnalysisResult r = EndAt(tree, "w-a");
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, r.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.UntrackedGainInFlight, r.TrimRefusalReason);
        }

        // The control: the middle dock's check ran and found nothing.
        [Fact]
        public void EarlyEnd_MiddleDockCheckedAndClean_StaysARoute()
        {
            RecordingTree tree = Flight(hopManifest: true);
            tree.Recordings["dockedA"].RouteConnectionWindows[0].TransportPartPersistentIds.Add(999u);
            WithUncheckableThirdDock(tree);
            RouteAnalysisResult r = EndAt(tree, "w-a");
            Assert.True(r.IsEligible, $"refused {r.Status} {r.TrimRefusalReason}");
        }
    }
}
