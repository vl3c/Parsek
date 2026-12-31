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

        // catches: the open dock missed because the hop after it was cut in two by the optimizer.
        // The second half names no parent branch point; the walk from the last dock must step
        // back to the first half through the chain, or everything before the hop is unseen.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]   // the mirror: with a whole stay, stop A must not drop out either
        public void HopSplitByTheOptimizer_EarlierDockIsStillRead(bool evaDuringStay)
        {
            RecordingTree tree = Flight(evaDuringStay);
            Recording first = Rec("hop", 200.0, 250.0, "bp-undockA");
            Recording second = Rec("hop2", 250.0, 300.0);
            first.ChainId = second.ChainId = "h";
            first.ChainIndex = 0;
            second.ChainIndex = 1;
            tree.AddOrReplaceRecording(first);
            tree.AddOrReplaceRecording(second);
            tree.BranchPoints.Single(b => b.Id == "bp-dockB").ParentRecordingIds = new List<string> { "hop2" };

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);

            if (evaDuringStay)
            {
                Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, r.Status);
                Assert.Equal("w-a", r.ConnectionWindow.WindowId);
                return;
            }
            Assert.True(r.IsEligible, "analysis " + r.Status);
            Assert.Equal(new[] { 9001u, 9002u }, r.Stops.Select(s => s.EndpointAtDock.VesselPersistentId));
        }

        // catches: a dock before the loop's start refusing the route. The flight starts loose,
        // its stay at B was split, and it loads nothing the route owes: the loop starts at the
        // undock from A, and depot A pays for what is delivered at C.
        [Fact]
        public void OpenDockBeforeTheResolvedOrigin_StaysLegal()
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(kscRoot: false, withStages: false,
                thirdStop: true, startWindow: RouteTrimTests.LoadAtB(undockUT: double.NaN));

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);

            Assert.True(r.IsEligible, $"analysis {r.Status} {r.RejectDetail}");
            Assert.True(r.IsMidTreeDockedOrigin);
            Assert.Equal("w-a", r.OriginConnectionWindow.WindowId);
        }

        // Stops B, A, C from the pad; every dock is a whole one but the named one, which has no
        // undock. All of them carry no part lists, so every later ship reads as having left it.
        private static RecordingTree ThreeStops(string openId)
        {
            RouteConnectionWindow b = RouteTrimTests.DeliverAtA("w-b", 1000.0, 1500.0, RouteTrimTests.DepotBPid);
            RouteConnectionWindow a = RouteTrimTests.LoadAtB(RouteTrimTests.DeliveryDockUT, 3000.0);
            a.WindowId = "w-a";
            a.TransferTargetVesselPid = RouteTrimTests.DepotAPid;
            a.EndpointAtDock = RouteTrimTests.Depot(RouteTrimTests.DepotAPid);
            if (openId == "w-b")
                b.UndockUT = double.NaN;
            if (openId == "w-a")
                a.UndockUT = double.NaN;
            return RouteTrimTests.BuildKscShuttleTree(withStages: false, startWindow: b, deliveryWindow: a, thirdStop: true);
        }

        // catches: a trimmed loop refused for a split stay it does not hold. The untrimmed loop
        // holds it and is refused.
        [Fact]
        public void OpenDockOutsideTheTrimmedLoop_StaysLegal()
        {
            RecordingTree openB = ThreeStops("w-b");
            RecordingTree openA = ThreeStops("w-a");
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain,
                RouteAnalysisEngine.AnalyzeTree(openB, RouteAnalysisLogMode.Quiet).Status);
            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain,
                RouteAnalysisEngine.AnalyzeTree(openA, RouteAnalysisLogMode.Quiet).Status);

            RouteAnalysisResult start = RouteAnalysisEngine.AnalyzeTree(
                openB, RouteAnalysisLogMode.Quiet, RouteTrimTests.StopAt("w-a"));
            RouteAnalysisResult end = RouteAnalysisEngine.AnalyzeTree(
                openA, RouteAnalysisLogMode.Quiet, new RouteTrimChoice { EndWindowId = "w-b" });

            Assert.True(start.IsEligible, $"start after the open dock: {start.Status} {start.TrimRefusalReason}");
            Assert.True(end.IsEligible, $"end before the open dock: {end.Status} {end.TrimRefusalReason}");
        }

        // The mirror: the open dock inside the trimmed loop, between the start and the end.
        [Theory]
        [InlineData(null)]
        [InlineData("w-c")]
        public void OpenDockInsideTheTrimmedLoop_IsRefused(string endWindowId)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(withStages: false, thirdStop: true,
                deliveryWindow: RouteTrimTests.DeliverAtA(undockUT: double.NaN));
            RouteTrimChoice trim = RouteTrimTests.StopAt("w-b");
            trim.EndWindowId = endWindowId;

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, trim);

            Assert.Equal(RouteAnalysisStatus.UntrackedCargoGain, r.Status);
            Assert.Equal("w-a", r.ConnectionWindow.WindowId);
            Assert.Equal("w-b", r.StartWindowId);
        }

        // A mining start: the open dock at A is before the drill (legal) or after it (refused).
        [Theory]
        [InlineData("survivor", 3100.0, 3400.0, true)]
        [InlineData("transit", 1600.0, 2000.0, false)]
        public void MiningStart_OnlyAnOpenDockAfterTheDrillIsRefused(
            string leg, double from, double to, bool legal)
        {
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(withStages: false, thirdStop: true,
                deliveryWindow: RouteTrimTests.DeliverAtA(undockUT: double.NaN));
            tree.Recordings[leg].RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "h-drill", StartUT = from, EndUT = to, BodyName = "Mun", SituationAtOpen = 1,
                    StartTransportResources = Ore(0.0), EndTransportResources = Ore(10.0),
                },
            };
            var trim = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, trim);

            RouteAnalysisStatus expected = legal ? RouteAnalysisStatus.Eligible : RouteAnalysisStatus.UntrackedCargoGain;
            Assert.True(expected == r.Status, $"{r.Status} {r.TrimRefusalReason} {r.RejectDetail}");
            Assert.Equal(RouteStartKind.Harvest, r.StartKind);
        }

        // The mining start of a flight that loaded at B from 1000 and undocked at 1500 with B's
        // window left open, its only dock before the delivery at A.
        private static RouteAnalysisResult MineAroundOpenStay(bool open, bool otherShipLeaves,
            bool carriedOn, params RouteHarvestWindow[] drills)
            => MineAroundOpenStay(open, otherShipLeaves, carriedOn, false, drills);

        private static RouteAnalysisResult MineAroundOpenStay(bool open, bool otherShipLeaves,
            bool carriedOn, bool rock, RouteHarvestWindow[] drills)
        {
            RouteConnectionWindow b = RouteTrimTests.LoadAtB(undockUT: open ? double.NaN : RouteTrimTests.StartUndockUT);
            RouteConnectionWindow a = RouteTrimTests.DeliverAtA();
            if (rock)
            {
                b.TransferKind = RouteConnectionKind.Grapple;
                b.DockEndpointResources = null;
            }
            if (carriedOn)
            {
                b.TransportPartPersistentIds = new List<uint> { T };
                b.EndpointPartPersistentIds = new List<uint> { 201u };
                a.TransportPartPersistentIds = new List<uint> { T, 201u };
                a.EndpointPartPersistentIds = new List<uint> { 202u };
            }
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(withStages: false, startWindow: b, deliveryWindow: a);
            if (otherShipLeaves)
                tree.BranchPoints.Add(Bp("bp-other", BranchPointType.Undock, 1050.0, "dockedB", "other"));
            foreach (RouteHarvestWindow w in drills)
            {
                Recording leg = tree.Recordings[w.StartUT < RouteTrimTests.StartUndockUT ? "dockedB" : "transit"];
                (leg.RouteHarvestWindows = leg.RouteHarvestWindows ?? new List<RouteHarvestWindow>()).Add(w);
            }
            return RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });
        }

        private static RouteHarvestWindow DrillAt(string id, double start, double end)
            => new RouteHarvestWindow
            {
                WindowId = id, StartUT = start, EndUT = end, BodyName = "Mun", SituationAtOpen = 1,
                StartTransportResources = Ore(0.0), EndTransportResources = Ore(10.0),
            };

        // catches: Ore taken on while docked at B read as mined, and so free on every run,
        // because B's window has no undock (another ship left B, or an EVA split the stay).
        [Theory]
        [InlineData(false, false)]   // control: the undock is on the window
        [InlineData(true, false)]
        [InlineData(true, true)]     // another ship leaving B does not end this ship's stay
        public void MiningStart_DrillDuringAnOpenDock_IsNotMining(bool open, bool otherShipLeaves)
        {
            RouteAnalysisResult r = MineAroundOpenStay(open, otherShipLeaves, false, DrillAt("h-docked", 1100.0, 1400.0));

            Assert.Equal(RouteAnalysisStatus.NoDeliveryManifest, r.Status);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, r.TrimRefusalReason);
        }

        // The mirror: a drill after the undock the tree holds is mining, and the start is that
        // drill, not the docked one.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MiningStart_DrillAfterAnOpenDock_StartsThere(bool open)
        {
            RouteAnalysisResult r = MineAroundOpenStay(open, open, false,
                DrillAt("h-docked", 1100.0, 1400.0), DrillAt("h-free", 1600.0, 2000.0));

            Assert.True(r.IsEligible, $"{r.Status} {r.TrimRefusalReason}");
            Assert.Equal(1600.0, r.HarvestStartUT);
        }

        // A ship with its own rover (T + 12) docked to a depot with a side ship (201 + 202) from
        // 1000 to 1500, B's window left open; extra undocks and the vessel after each are given.
        private static RouteAnalysisResult MineAroundUndocks(uint[] afterB,
            (double ut, string from, string to, uint[] parts)[] extra, params RouteHarvestWindow[] drills)
            => MineAroundUndocks(afterB, extra, null, drills);

        // backgroundCause: B's undock stored as the background recorder does, a joint break with that cause.
        private static RouteAnalysisResult MineAroundUndocks(uint[] afterB,
            (double ut, string from, string to, uint[] parts)[] extra, string backgroundCause, RouteHarvestWindow[] drills)
        {
            RouteConnectionWindow b = RouteTrimTests.LoadAtB(undockUT: double.NaN);
            RouteConnectionWindow a = RouteTrimTests.DeliverAtA();
            b.TransportPartPersistentIds = new List<uint> { T, 12u };
            b.EndpointPartPersistentIds = new List<uint> { 201u, 202u };
            a.TransportPartPersistentIds = new List<uint> { T };
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(withStages: false, startWindow: b, deliveryWindow: a);
            if (backgroundCause != null)
            {
                BranchPoint undock = tree.BranchPoints.Find(bp => bp.Id == "undockB-bp");
                undock.Type = BranchPointType.JointBreak;
                undock.SplitCause = backgroundCause;
            }
            if (afterB != null)
                tree.Recordings["transit"].RouteRunManifest = new RouteRunCargoManifest
                {
                    TransportPartPersistentIds = new List<uint>(afterB),
                };
            foreach (var e in extra)
            {
                // The line goes on in a new leg after the undock; the old leg ends there.
                Recording leg = tree.Recordings[e.from];
                int next = leg.ChainIndex + 1;
                foreach (Recording r in tree.Recordings.Values)
                    if (r.ChainId == leg.ChainId && r.ChainIndex >= next)
                        r.ChainIndex++;
                Recording after = RouteTrimTests.Leg(e.to, 20, leg.ChainId, next, e.ut, leg.EndUT);
                var snapshot = new ConfigNode("VESSEL");
                foreach (uint pid in e.parts ?? new uint[0])
                    snapshot.AddNode("PART").AddValue("persistentId", pid.ToString());
                after.GhostVisualSnapshot = snapshot;
                leg.ExplicitEndUT = e.ut;
                tree.AddOrReplaceRecording(after);
                foreach (BranchPoint bp in tree.BranchPoints)
                    for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
                        if (bp.ParentRecordingIds[i] == e.from)
                            bp.ParentRecordingIds[i] = e.to;
                tree.BranchPoints.Add(Bp("bp-" + e.to, BranchPointType.Undock, e.ut, e.from, e.to));
            }
            foreach (RouteHarvestWindow w in drills)
                foreach (Recording r in tree.Recordings.Values)
                    if (r.ChainId == "C0" && r.StartUT <= w.StartUT && w.StartUT < r.EndUT)
                        (r.RouteHarvestWindows = r.RouteHarvestWindows ?? new List<RouteHarvestWindow>()).Add(w);
            return RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });
        }

        // catches: the stay at B stretched to the ship's own rover leaving it at 2200, so the
        // drill at 1600 read as docked and the route was refused.
        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]   // the undock at B with no part list cannot be judged: refused
        public void MiningStart_ShipDropsItsRoverAfterTheDrill_TheStayEndsAtTheRealUndock(bool known, bool legal)
        {
            RouteAnalysisResult r = MineAroundUndocks(known ? new uint[] { T, 12u } : null,
                new[] { (2200.0, "transit", "transit2", new uint[] { T }) }, DrillAt("h-free", 1600.0, 2000.0));

            Assert.True(legal == r.IsEligible, $"{r.Status} {r.TrimRefusalReason}");
            if (legal)
                Assert.Equal(1600.0, r.HarvestStartUT);
            else
                Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, r.TrimRefusalReason);
        }

        // The mirror: the ship's rover, or the depot's side ship, leaving during the stay does not
        // end it, also when the real undock left no parts to read.
        [Theory]
        [InlineData(new uint[] { T, 201u, 202u }, true)]
        [InlineData(new uint[] { T, 12u, 201u }, true)]
        [InlineData(new uint[] { T, 201u, 202u }, false)]
        public void MiningStart_SomethingElseLeavesDuringTheStay_StillDocked(uint[] docked, bool known)
        {
            RouteAnalysisResult r = MineAroundUndocks(known ? new uint[] { T } : null,
                new[] { (1050.0, "dockedB", "dockedB2", docked) }, DrillAt("h-docked", 1100.0, 1400.0));

            Assert.False(r.IsEligible, "a drill at the depot read as mined");
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, r.TrimRefusalReason);
        }

        // catches: the undock of a ship the player was not flying, stored as a joint break with
        // the cause UNDOCK, not read, so the stay never ended and the drill after it was refused.
        [Theory]
        [InlineData("UNDOCK", true, true)]
        [InlineData("UNDOCK", false, true)]      // no part list: still an undock
        [InlineData("DECOUPLE", true, false)]
        public void MiningStart_UndockOfAnUnfocusedShip_EndsTheStay(string cause, bool known, bool legal)
        {
            RouteAnalysisResult r = MineAroundUndocks(known ? new uint[] { T, 12u } : null,
                new (double, string, string, uint[])[0], cause, new[] { DrillAt("h-free", 1600.0, 2000.0) });

            Assert.True(legal == r.IsEligible, $"{r.Status} {r.TrimRefusalReason}");
        }

        // The undock from a depot with no command part does not cut the ship's recording, and its stay
        // reads as before the depot's own recording existed: open, so the drill after it is refused.
        [Theory]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public void MiningStart_UndockOfADepotWithNoCommandPart_LeavesTheStayAsItWas(bool half, bool legal)
        {
            RouteConnectionWindow b = RouteTrimTests.LoadAtB(undockUT: double.NaN);
            RecordingTree tree = RouteTrimTests.BuildKscShuttleTree(
                withStages: false, startWindow: b, deliveryWindow: RouteTrimTests.DeliverAtA());
            BranchPoint undock = tree.BranchPoints.Find(bp => bp.Id == "undockB-bp");
            undock.Type = BranchPointType.JointBreak;
            undock.SplitCause = "UNDOCK";
            Recording depot = Rec("depot", undock.UT, undock.UT + 60.0, undock.Id);
            depot.IsDebris = true;
            depot.UndockedHalf = half;
            tree.AddOrReplaceRecording(depot);
            undock.ChildRecordingIds = new List<string> { "depot" };
            tree.Recordings["transit"].RouteHarvestWindows = new List<RouteHarvestWindow> { DrillAt("h-free", 1600.0, 2000.0) };

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });

            Assert.True(legal == r.IsEligible, $"{r.Status} {r.TrimRefusalReason}");
        }

        // The open dock joined ship 1+2 to vessel 5+6; the cell gives the transport's vessel after an
        // undock and the later dock's transport.
        [Theory]
        [InlineData(new uint[] { 1, 2 }, new uint[] { 1, 2 }, 2)]          // the ship alone
        [InlineData(new uint[] { 5, 6 }, new uint[] { 5, 6 }, 2)]          // the other vessel alone
        [InlineData(new uint[] { 1, 5, 6 }, new uint[] { 1 }, 1)]          // the ship's rover left
        [InlineData(new uint[] { 1, 2, 5 }, new uint[] { 1, 2 }, 1)]       // the depot's side ship left
        [InlineData(new uint[] { 1, 2, 5 }, new uint[] { 1, 2, 5 }, 2)]    // left with a piece of the depot
        [InlineData(new uint[] { 1, 2, 5 }, null, 1)]
        [InlineData(new uint[] { 9 }, new uint[] { 1 }, 0)]
        [InlineData(null, new uint[] { 1 }, 0)]
        public void ReadStayAfterUndock_ReadsThePartLists(uint[] after, uint[] carrier, int expected)
        {
            Assert.Equal((RouteAnalysisEngine.StayAfterUndock)expected, RouteAnalysisEngine.ReadStayAfterUndock(
                Sides(new uint[] { 1, 2 }, new uint[] { 5, 6 }),
                carrier == null ? null : new List<uint>(carrier),
                after == null ? null : new List<uint>(after)));
            Assert.Equal(RouteAnalysisEngine.StayAfterUndock.Unknown, RouteAnalysisEngine.ReadStayAfterUndock(
                Sides(null, new uint[] { 5 }), null, new List<uint> { 5 }));
        }

        // The mirror: a payload the ship docked to and carried to the delivery is part of the
        // ship, so what it mines with the payload aboard is mined.
        [Fact]
        public void MiningStart_DrillWithACarriedPayload_IsMining()
        {
            RouteAnalysisResult r = MineAroundOpenStay(true, false, true, DrillAt("h-carried", 1100.0, 1400.0));

            Assert.True(r.IsEligible, $"{r.Status} {r.TrimRefusalReason}");
            Assert.Equal(1100.0, r.HarvestStartUT);
        }

        // The mirror: a grabbed rock (no tanks) is what the drill mines, not a depot.
        [Fact]
        public void MiningStart_DrillOnAGrabbedRock_IsMining()
        {
            RouteAnalysisResult r = MineAroundOpenStay(true, false, false, true,
                new[] { DrillAt("h-rock", 1100.0, 1400.0) });

            Assert.True(r.IsEligible, $"{r.Status} {r.TrimRefusalReason}");
            Assert.Equal(1100.0, r.HarvestStartUT);
        }

        // catches: a dock with no undock and no time passing without a word (it cannot be
        // placed before or after the loop).
        [Fact]
        public void OpenDockWithNoTime_IsLogged()
        {
            RecordingTree tree = Flight(true);
            tree.Recordings["dockedA"].RouteConnectionWindows[0].DockUT = double.NaN;
            var log = new List<string>();
            ParsekLog.TestSinkForTesting = l => log.Add(l);

            RouteAnalysisEngine.AnalyzeTree(tree);

            Assert.Contains(log, l => l.Contains("[Route]") && l.Contains("dock with no recorded undock and no time")
                && l.Contains("window=w-a"));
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

        // catches: a pair read as never parted although a part of the ship is on the other side of
        // the later dock (it left a module on the station and the station was flown back to it).
        [Theory]
        [InlineData(new uint[] { 2, 5, 6 }, new uint[] { 1 }, true)]
        [InlineData(new uint[] { 1, 5, 6 }, new uint[] { 7 }, false)]   // the control: another vessel
        [InlineData(new uint[] { 1, 5, 6 }, null, false)]               // the later dock's far side unread
        public void CameFromOpenDock_PartOfTheShipOnTheOtherSide_Parted(uint[] carrier, uint[] far, bool expected)
        {
            RouteConnectionWindow open = Sides(new uint[] { 1, 2 }, new uint[] { 5, 6 });
            Assert.Equal(expected, RouteAnalysisEngine.CameFromOpenDock(open, Sides(carrier, far)));
        }

        // The ship (T and a module) docks at the station and leaves the module there, so its undock
        // cannot be booked: the module is on the station's side. The station then flies the re-dock.
        // catches: the route offered with its one stop at the player's own ship, paid by the station.
        [Fact]
        public void ModuleLeftOnTheStation_StationFliesTheRedock_IsRefusedNotAStopAtTheShip()
        {
            const uint module = 101u;
            const uint shipPid = 7000u;
            RouteConnectionWindow a = Window("w-a", 9001u, 201u, 100.0, double.NaN, 500.0, 0.0, 0.0, 500.0);
            a.TransportPartPersistentIds = new List<uint> { T, module };
            ConfigNode ship = Snapshot(T);
            ConfigNode station = Snapshot(201u, module);
            Assert.False(RouteProofCapture.CompleteRouteConnectionWindowAtUndock(a, 200.0, ship, station));
            Assert.False(a.IsComplete);

            RouteConnectionWindow b = Window("w-b", shipPid, T, 300.0, 400.0, 500.0, 400.0, 0.0, 100.0);
            b.TransportPartPersistentIds = new List<uint> { 201u, module };
            BranchPoint redock = Bp("bp-dockB", BranchPointType.Dock, 300.0, "stationLeg", "dockedB");
            redock.ParentRecordingIds.Add("shipLeg");
            RecordingTree tree = Tree("dockedB", new[]
                {
                    Rec("root", 0.0, 100.0),
                    Rec("dockedA", 100.0, 200.0, "bp-dockA", window: a),
                    Rec("shipLeg", 200.0, 300.0, "bp-undockA"),
                    Rec("stationLeg", 200.0, 300.0, "bp-undockA"),
                    Rec("dockedB", 300.0, 400.0, "bp-dockB", window: b),
                },
                Bp("bp-dockA", BranchPointType.Dock, 100.0, "root", "dockedA"),
                Bp("bp-undockA", BranchPointType.Undock, 200.0, "dockedA", "shipLeg", "stationLeg"),
                redock);

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);

            Assert.True(r.Status == RouteAnalysisStatus.UntrackedCargoGain,
                $"{r.Status} stop at {r.Stops?[0].EndpointAtDock.VesselPersistentId}");
            Assert.Equal("w-a", r.ConnectionWindow.WindowId);
        }

        private static ConfigNode Snapshot(params uint[] parts)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (uint part in parts)
                vessel.AddNode("PART").AddValue("persistentId", part.ToString());
            return vessel;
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
