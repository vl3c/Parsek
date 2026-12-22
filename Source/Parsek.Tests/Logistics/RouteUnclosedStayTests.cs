using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A dock the ship left without its undock landing on the dock's own window
    /// (<c>RouteAnalysisEngine.CheckUnclosedWindows</c>, todo ROUTE-SPLIT-STAY-FREE-CARGO): an
    /// EVA or another ship's departure during the stay ends the recording that carries the
    /// window, so the window stays open and the stop would drop out of the route with its cargo
    /// free. Such a flight is refused; an open window the later transport never left, or never
    /// was part of, stays legal.
    /// </summary>
    [Collection("Sequential")]
    public class RouteUnclosedStayTests : System.IDisposable
    {
        public RouteUnclosedStayTests()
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

        private static Recording Rec(string id, double start, double end, string parentBp = null,
            RouteRunCargoManifest manifest = null, RouteConnectionWindow window = null)
        {
            return new Recording
            {
                RecordingId = id,
                TreeId = "tree-unclosed-stay",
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
            var tree = new RecordingTree { Id = "tree-unclosed-stay", RootRecordingId = recs[0].RecordingId, ActiveRecordingId = active };
            foreach (Recording r in recs) tree.AddOrReplaceRecording(r);
            tree.BranchPoints.AddRange(bps);
            return tree;
        }

        // The empty tanker docks depot A (100), a kerbal goes out and back in (120-140), 500 Ore is
        // loaded, undock (200), dock depot B (300) and deliver the 500, undock (400).
        // EVA splits leave no run manifests; the window of A stays on the leg the EVA ended.
        private static RecordingTree Flight(bool evaDuringStay)
        {
            RouteConnectionWindow a = Window("w-a", 9001u, 201u, 100.0,
                evaDuringStay ? double.NaN : 200.0, 0.0, 500.0, 500.0, 0.0);
            if (evaDuringStay)
            {
                a.UndockTransportResources = null;
                a.UndockEndpointResources = null;
            }
            RouteConnectionWindow b = Window("w-b", 9002u, 202u, 300.0, 400.0, 500.0, 0.0, 0.0, 500.0);
            var recs = new List<Recording>
            {
                Rec("root", 0.0, 100.0),
                Rec("dockedA", 100.0, evaDuringStay ? 120.0 : 200.0, "bp-dockA", window: a),
            };
            var bps = new List<BranchPoint> { Bp("bp-dockA", BranchPointType.Dock, 100.0, "root", "dockedA") };
            string beforeUndock = "dockedA";
            if (evaDuringStay)
            {
                Recording kerbal = Rec("kerbal", 120.0, 140.0, "bp-eva");
                kerbal.EvaCrewName = "Bill Kerman";
                recs.Add(Rec("dockedA2", 120.0, 140.0, "bp-eva"));
                recs.Add(kerbal);
                recs.Add(Rec("dockedA3", 140.0, 200.0, "bp-board"));
                bps.Add(Bp("bp-eva", BranchPointType.EVA, 120.0, "dockedA", "dockedA2", "kerbal"));
                BranchPoint board = Bp("bp-board", BranchPointType.Board, 140.0, "dockedA2", "dockedA3");
                board.ParentRecordingIds.Add("kerbal");
                bps.Add(board);
                beforeUndock = "dockedA3";
            }
            recs.Add(Rec("hop", 200.0, 300.0, "bp-undockA"));
            recs.Add(Rec("depotA", 200.0, 210.0, "bp-undockA"));
            recs.Add(Rec("dockedB", 300.0, 400.0, "bp-dockB", window: b));
            bps.Add(Bp("bp-undockA", BranchPointType.Undock, 200.0, beforeUndock, "hop", "depotA"));
            bps.Add(Bp("bp-dockB", BranchPointType.Dock, 300.0, "hop", "dockedB"));
            return Tree("dockedB", recs.ToArray(), bps.ToArray());
        }

        // Control: without the EVA the pickup at A is a stop of the route.
        [Fact]
        public void Control_NoEva_TheOreComesFromDepotA()
        {
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(Flight(false), RouteAnalysisLogMode.Quiet);
            Assert.True(r.IsEligible, "analysis " + r.Status);
            Assert.Contains(r.Stops, s => s.EndpointAtDock.VesselPersistentId == 9001u);
        }

        // catches: the flight offered as a one-stop run from the Space Center, which makes 500
        // Ore from nothing on every run.
        [Fact]
        public void EvaDuringTheStay_IsRefusedNamingTheOpenWindow()
        {
            var log = new List<string>();
            ParsekLog.TestSinkForTesting = l => log.Add(l);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(Flight(true));

            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, r.Status);
            Assert.Equal("w-a", r.ConnectionWindow.WindowId);
            Assert.Contains("an earlier dock has no recorded undocking",
                RouteCreationFormatters.FormatRejectMessage(r.Status, r.RejectDetail));
            Assert.Contains(log, l => l.Contains("[Route]") && l.Contains("dock with no recorded undock")
                && l.Contains("window=w-a") && l.Contains("laterWindow=w-b"));
        }

        // catches: the refusal reaching the LAST dock, where an open window only means the ship
        // is still docked at the end of the flight.
        [Fact]
        public void StillDockedAtTheLastStop_StaysLegal()
        {
            RecordingTree tree = Flight(false);
            RouteConnectionWindow b = tree.Recordings["dockedB"].RouteConnectionWindows[0];
            RouteConnectionWindow a = tree.Recordings["dockedA"].RouteConnectionWindows[0];
            // A as a delivery, so the one completed stop makes a route by itself.
            a.DockTransportResources = Ore(500.0);
            a.UndockTransportResources = Ore(0.0);
            a.DockEndpointResources = Ore(0.0);
            a.UndockEndpointResources = Ore(500.0);
            b.UndockUT = double.NaN;

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);

            Assert.True(r.IsEligible, "analysis " + r.Status);
            Assert.Equal(9001u, Assert.Single(r.Stops).EndpointAtDock.VesselPersistentId);
        }

        // catches: a payload the ship docked to and carried on to the delivery dock (its window
        // never closes, because the two never parted) read as a dock it left.
        [Fact]
        public void PayloadDockedToAndCarriedOn_StaysLegal()
        {
            RecordingTree tree = Flight(true);
            tree.Recordings["dockedB"].RouteConnectionWindows[0].TransportPartPersistentIds =
                new List<uint> { T, 201u };

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);

            Assert.True(r.IsEligible, "analysis " + r.Status);
        }

        private static RouteConnectionWindow Sides(uint[] ship, uint[] far)
            => new RouteConnectionWindow
            {
                TransportPartPersistentIds = ship == null ? null : new List<uint>(ship),
                EndpointPartPersistentIds = far == null ? null : new List<uint>(far),
            };

        // The open dock joined ship 1+2 to vessel 5+6; the cell gives the later dock's transport.
        [Theory]
        [InlineData(new uint[] { 1, 2 }, true)]          // the ship, parted
        [InlineData(new uint[] { 5, 6 }, true)]          // the other vessel, parted
        [InlineData(new uint[] { 1, 2, 5 }, true)]       // the ship with a piece of the other vessel
        [InlineData(new uint[] { 1, 2, 5, 6 }, false)]   // never parted
        [InlineData(new uint[] { 1, 5, 6 }, false)]      // never parted, a stage dropped since
        [InlineData(new uint[] { 8, 9 }, false)]         // another ship
        [InlineData(null, true)]                         // no part list: cannot be ruled out
        public void CameFromOpenDock_ReadsThePartLists(uint[] carrier, bool expected)
        {
            RouteConnectionWindow open = Sides(new uint[] { 1, 2 }, new uint[] { 5, 6 });
            Assert.Equal(expected, RouteAnalysisEngine.CameFromOpenDock(open, Sides(carrier, new uint[] { 7 })));
        }

        // catches: an open window with no part lists of its own read as proof of anything.
        [Fact]
        public void CameFromOpenDock_OpenWindowWithoutParts_CannotBeRuledOut()
        {
            Assert.True(RouteAnalysisEngine.CameFromOpenDock(Sides(null, new uint[] { 5 }), Sides(new uint[] { 9 }, null)));
            Assert.True(RouteAnalysisEngine.CameFromOpenDock(Sides(new uint[] { 1 }, null), Sides(new uint[] { 9 }, null)));
        }
    }
}
