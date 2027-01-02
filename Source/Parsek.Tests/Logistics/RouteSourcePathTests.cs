using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Flown = Parsek.Tests.Logistics.RouteSplitStayTests.Flown;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Which line of a flight its route is read from (RouteAnalysisEngine.SourcePath.cs): the offer
    /// of a cargo run stays when another piece of that flight is flown or re-flown afterwards, and a
    /// run a Re-Fly replaced is never offered.
    /// </summary>
    [Collection("Sequential")]
    public class RouteSourcePathTests : IDisposable
    {
        private const uint Ship = RouteSplitStayTests.Ship, DepotA = RouteSplitStayTests.DepotA,
            DepotB = RouteSplitStayTests.DepotB, Booster = 501u;
        private readonly List<string> log = new List<string>();

        public RouteSourcePathTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => log.Add(l);
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode Vessel(params (uint pid, double ore)[] parts) => RouteSplitStayTests.Vessel(parts);

        // Launch, drop the booster, dock at depot A, deliver 400 Ore, undock.
        private static Flown CargoRun(out Recording booster, out Recording ship)
        {
            var f = new Flown();
            booster = f.Drop(50.0, 7001u, "Booster");
            ship = f.Leg;
            Deliver(f, 100.0, Ship, DepotA);
            return f;
        }

        private static void Deliver(Flown f, double dockUT, uint ship, uint depot)
        {
            f.Dock(dockUT, new[] { ship }, new[] { depot }, Vessel((ship, 500), (depot, 0)));
            f.Undock(dockUT + 100.0, Vessel((ship, 100)), Vessel((depot, 400)));
        }

        private static List<RouteCandidate> Offered(Flown f) => RouteCandidateFinder.DeriveCandidates(
            new List<RecordingTree> { f.Tree }, new List<Route>());

        private static uint[] StopsOf(RouteAnalysisResult r)
            => r.Stops.Select(s => s.EndpointAtDock.VesselPersistentId - 9000u).ToArray();

        // catches: the route offer gone ("Did not end with an undocking") after a dropped piece was
        // re-flown, or flown on from where it was left; the build and the trim offer reading
        // another line than the analysis.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnotherPieceFlownAfterwards_TheRunStaysOffered(bool reFlown)
        {
            Flown f = CargoRun(out Recording booster, out _);
            RouteAnalysisResult before = RouteAnalysisEngine.AnalyzeTree(f.Tree);
            Assert.True(before.IsEligible, "analysis " + before.Status);

            string flownLast;
            if (reFlown)
                flownLast = f.ReFly(booster, "booster-again", 5000.0).RecordingId;
            else
            {
                flownLast = "booster-on";
                Assert.True(SwitchSegmentBuilder.CreateSwitchContinuationSegment(
                    f.Tree, booster.RecordingId, 7001u, "Booster", 5000.0,
                    SwitchSegmentEntryReason.TrackingStationFly, Guid.NewGuid(), Guid.NewGuid(),
                    flownLast, "bp-on", ut => new TrajectoryPoint { ut = ut, bodyName = "Kerbin" }).Created);
                f.Tree.ActiveRecordingId = flownLast;
            }

            RouteCandidate offered = Assert.Single(Offered(f));
            Assert.Null(offered.OfferedTrim);
            RouteAnalysisResult after = offered.Analysis;
            Assert.Equal(before.SourceRecording.RecordingId, after.SourceRecording.RecordingId);
            Assert.Equal(400.0, Assert.Single(after.Stops).ResourceDeliveryManifest["Ore"]);
            Assert.Contains(log, l => l.Contains("[Route] Route source path: ")
                && l.Contains("active=" + flownLast) && l.Contains("window=" + after.ConnectionWindow.WindowId));
            Assert.DoesNotContain(flownLast, RouteAnalysisEngine.CollectSourcePathRecordingIds(f.Tree));
            Assert.Single(RouteBuilder.ReadDockedStays(after, f.Tree, 0.0, 200.0, _ => double.NaN, _ => double.NaN));
            Assert.Equal(new[] { after.ConnectionWindow.WindowId }, RouteTrimService.CargoWindowIds(f.Tree, after));
        }

        // catches: a delivery the player re-flew and then crashed offered from the replaced try, also
        // when the rows of the replaced try stop at the dock (the docked recording has the depot as a
        // second parent there) and when no piece is active.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DeliveryThatAReFlyReplaced_IsNotOffered(bool pieceActive)
        {
            Flown f = CargoRun(out _, out Recording ship);
            f.ReFly(ship, "ship-again", 90.0);
            if (!pieceActive)
                f.Tree.ActiveRecordingId = null;

            Assert.Equal(RouteAnalysisStatus.MissingRouteProof, RouteAnalysisEngine.AnalyzeTree(f.Tree).Status);
            Assert.Empty(Offered(f));
        }

        // catches: another ship's dock read for a flight whose piece flown last docked itself.
        [Theory]
        [InlineData(DepotA)]
        [InlineData(DepotB)]
        public void PieceFlownLastHasItsOwnDock_ThatLineIsRead(uint flownLastAt)
        {
            Flown f = CargoRun(out Recording booster, out _);
            string ship = f.Tree.ActiveRecordingId;
            f.Leg = booster;
            Deliver(f, 300.0, Booster, DepotB);
            if (flownLastAt == DepotA)
                f.Tree.ActiveRecordingId = ship;

            Assert.Equal(new[] { flownLastAt }, StopsOf(RouteAnalysisEngine.AnalyzeTree(f.Tree)));
            Assert.DoesNotContain(log, l => l.Contains("Route source path:"));
        }

        // catches: with no active piece (the player switched ships before the commit) the docks of
        // two ships of one flight read as two stops of one run.
        [Fact]
        public void NoPieceActive_OneShipsDocksAreRead()
        {
            Flown f = CargoRun(out Recording booster, out _);
            Recording last = f.Leg;
            f.Leg = booster;
            Deliver(f, 120.0, Booster, DepotB);
            f.Leg = last;
            Deliver(f, 300.0, Ship, DepotA + 50u);
            f.Tree.ActiveRecordingId = null;

            Assert.Equal(new[] { DepotA, DepotA + 50u }, StopsOf(RouteAnalysisEngine.AnalyzeTree(f.Tree)));
            Assert.Contains(log, l => l.Contains("Route source path:") && l.Contains("docksNotOnIt=1"));
        }

        // catches: a stay saved while docked lost when another piece is flown afterwards (the closed
        // copy sits on a later leg than the dock).
        [Fact]
        public void SavedWhileDockedThenAnotherPieceReFlown_TheRunStaysOffered()
        {
            var f = new Flown();
            Recording booster = f.Drop(50.0, 7001u, "Booster");
            ConfigNode pair = Vessel((Ship, 500), (DepotA, 0));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            f.ReFly(booster, "booster-again", 5000.0);

            Assert.Equal(new[] { DepotA }, StopsOf(Assert.Single(Offered(f)).Analysis));
        }

        private static RouteConnectionWindow Window(string id, double dockUT, double undockUT) => new RouteConnectionWindow
            { WindowId = id, DockUT = dockUT, UndockUT = undockUT };

        private static Recording Row(string id, double start, double end, params RouteConnectionWindow[] windows) => new Recording
        {
            RecordingId = id, TreeId = "t", ExplicitStartUT = start, ExplicitEndUT = end,
            RouteConnectionWindows = windows.Length > 0 ? windows.ToList() : null,
        };

        private static RecordingTree Tree(params Recording[] rows)
        {
            var tree = new RecordingTree { Id = "t", RootRecordingId = rows[0].RecordingId };
            foreach (Recording row in rows)
                tree.AddOrReplaceRecording(row);
            return tree;
        }

        // catches: of two completed copies of one dock (the stay was flown on twice from a loaded
        // save) the earlier undock read, whatever order the recordings are in.
        [Theory]
        [InlineData(1100.0, 1200.0)]
        [InlineData(1200.0, 1100.0)]
        public void TwoCopiesOfOneDock_TheLastUndockIsRead(double first, double second)
        {
            RecordingTree tree = Tree(Row("row", 100, 120, Window("w", 100, double.NaN)),
                Row("one", 1000, first, Window("w", 100, first)), Row("two", 1000, second, Window("w", 100, second)));
            Assert.Equal(1200.0, Assert.Single(
                RouteWindowPairs.WindowsOf(tree.Recordings, tree.Recordings["row"], null)).UndockUT);
        }

        // catches: another ship's undock at the same moment taken for the one that ended the stay.
        [Fact]
        public void UndockOfAnotherShipAtTheSameMoment_EndsNoStay()
        {
            RecordingTree tree = Tree(Row("row", 100, 120, Window("w", 100, 200)), Row("leg", 120, 200), Row("other", 50, 200));
            tree.Recordings["leg"].ParentBranchPointId = "eva";
            tree.BranchPoints.Add(new BranchPoint { Id = "eva", UT = 120, Type = BranchPointType.EVA,
                ParentRecordingIds = new List<string> { "row" }, ChildRecordingIds = new List<string> { "leg" } });
            var undock = new BranchPoint { Id = "u", UT = 200, Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "other" }, ChildRecordingIds = new List<string>() };
            tree.BranchPoints.Add(undock);
            Recording row = tree.Recordings["row"];

            Assert.Null(RouteSplitStay.FindUndockedLeg(tree, row, row.RouteConnectionWindows[0]));
            undock.ParentRecordingIds.Add("leg");
            Assert.Equal("leg", RouteSplitStay.FindUndockedLeg(tree, row, row.RouteConnectionWindows[0]).RecordingId);
        }

        // catches: a flight whose pieces cannot be followed back to its launch read from the docked
        // piece alone.
        [Fact]
        public void DockThatDoesNotLeadBackToTheLaunch_EveryRecordingIsRead()
        {
            RecordingTree tree = Tree(Row("root", 0, 100), Row("loose", 100, 200, Window("w", 100, 200)));
            Assert.Equal(new[] { "loose", "root" },
                RouteAnalysisEngine.CollectSourcePathRecordingIds(tree).OrderBy(x => x));
        }

        // catches: a flight with no dock that was undocked read from all its pieces although one is
        // active, and the half an undock left without a command part read as a part of the run.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void FlightWithNoEndedDock_TheActiveLineOrAllButTheLeftHalf(bool pieceActive)
        {
            RecordingTree tree = Tree(Row("root", 0, 100), Row("ship", 100, 200), Row("booster", 100, 200), Row("half", 100, 200));
            tree.BranchPoints.Add(new BranchPoint { Id = "b", UT = 100, Type = BranchPointType.Undock,
                ParentRecordingIds = new List<string> { "root" },
                ChildRecordingIds = new List<string> { "ship", "booster", "half" } });
            foreach (string child in new[] { "ship", "booster", "half" })
                tree.Recordings[child].ParentBranchPointId = "b";
            tree.Recordings["half"].UndockedHalf = true;
            tree.ActiveRecordingId = pieceActive ? "ship" : null;
            Assert.Equal(pieceActive ? new[] { "root", "ship" } : new[] { "booster", "root", "ship" },
                RouteAnalysisEngine.CollectSourcePathRecordingIds(tree).OrderBy(x => x));
        }

        // Dock at A, the third ship leaves, the ship undocks; a Re-Fly from the third ship's undock
        // replaces the leg that undocked. The window of A is closed on the dock's own recording.
        private static Recording StayFlownAgain(Flown f, bool away, out Recording carrier, out Recording replaced)
        {
            const uint third = 301u;
            ConfigNode trio = Vessel((Ship, 500), (DepotA, 0), (third, 70));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA, third }, trio);
            carrier = f.Leg;
            if (away)
                f.LeaveAndComeBack(110.0, 140.0, trio);
            f.Undock(150.0, Vessel((Ship, 500), (DepotA, 0)), Vessel((third, 70)));
            replaced = f.Leg;
            f.Undock(200.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            var again = new Recording
            {
                RecordingId = "again", TreeId = f.Tree.Id, ParentBranchPointId = replaced.ParentBranchPointId,
                ExplicitStartUT = 150.0, ExplicitEndUT = 260.0, GhostVisualSnapshot = replaced.GhostVisualSnapshot,
            };
            f.Tree.AddOrReplaceRecording(again);
            f.Tree.BranchPoints.Find(b => b.Id == again.ParentBranchPointId).ChildRecordingIds.Add("again");
            f.Replace(replaced.RecordingId, "again");
            f.Tree.ActiveRecordingId = "again";
            return again;
        }

        // catches: an undock that a Re-Fly replaced counted as the active piece's own, which hides the
        // other ship's finished run.
        [Fact]
        public void ActivePieceWhoseUndockWasReplaced_TheOtherShipsRunIsOffered()
        {
            var f = new Flown();
            Recording booster = f.Drop(50.0, 7001u, "Booster");
            StayFlownAgain(f, away: false, out _, out _);
            f.Leg = booster;
            Deliver(f, 300.0, Booster, DepotB);
            f.Tree.ActiveRecordingId = "again";
            Assert.Equal(new[] { DepotB }, StopsOf(Assert.Single(Offered(f)).Analysis));
        }

        // catches: the undock of another attempt read as the end of the stay of the run that is drawn.
        [Fact]
        public void StayFlownTwice_ItsLegsAreThoseOfTheGivenLine()
        {
            var f = new Flown();
            Recording again = StayFlownAgain(f, away: true, out Recording carrier, out Recording replaced);
            f.Leg = again;
            f.Undock(300.0, Vessel((Ship, 200)), Vessel((DepotA, 300)));
            var docked = new List<Recording> { carrier };
            HashSet<string> line = new HashSet<string>(f.Tree.Recordings.Keys.Where(id => id != "again"));

            Assert.Same(replaced, RouteSplitStay.FindSplitStayLegs(f.Tree, docked, 100.0, out BranchPoint undock, line).Last());
            Assert.Equal(200.0, undock.UT);
            Assert.Same(again, RouteSplitStay.FindSplitStayLegs(f.Tree, docked, 100.0, out undock).Last());
            Assert.Equal(300.0, undock.UT);
        }

        // catches: a stay saved while docked read as never undocked by a mining start, so that what was
        // mined after the undock counts as mined while docked.
        [Fact]
        public void MiningStartAfterAStaySavedWhileDocked_IsKept()
        {
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 0), (DepotA, 0));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            f.Undock(1100.0, Vessel((Ship, 0)), Vessel((DepotA, 0)));
            f.Leg.StartResources = Ore(0);
            f.Leg.RouteHarvestWindows = new List<RouteHarvestWindow>
            {
                new RouteHarvestWindow
                {
                    WindowId = "h", StartUT = 1150.0, EndUT = 1190.0, BodyName = "Kerbin",
                    ActiveConverters = new List<string> { "1:0:Drill" },
                    StartTransportResources = Ore(0), EndTransportResources = Ore(500),
                    PlausibleRates = new Dictionary<string, double> { ["Ore"] = 100.0 },
                },
            };
            // A probe leaves the ship after the mining; nobody recorded which parts either half had.
            f.Undock(1250.0, Vessel((Ship, 500)), Vessel((999u, 0)));
            foreach (Recording rec in f.Tree.Recordings.Values.Where(r => r.StartUT >= 1100.0))
                rec.GhostVisualSnapshot = null;
            f.Dock(1300.0, new[] { Ship }, new[] { DepotB }, Vessel((Ship, 500), (DepotB, 0)));
            f.Undock(1400.0, Vessel((Ship, 0)), Vessel((DepotB, 500)));

            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(f.Tree, RouteAnalysisLogMode.Diagnostic,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });
            Assert.True(r.IsEligible, r.Status + " " + r.TrimRefusalReason + " " + r.RejectDetail);
            Assert.Equal(1150.0, r.HarvestStartUT);
        }

        private static Dictionary<string, ResourceAmount> Ore(double amount) => new Dictionary<string, ResourceAmount>
            { ["Ore"] = new ResourceAmount { amount = amount, maxAmount = 1000.0 } };

        // catches: the retired recordings worked out again, and logged, on every look of the open
        // Logistics window; and an answer kept past a change of the rows.
        [Fact]
        public void RetiredRecordings_AreWorkedOutOnceUntilARowChanges()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            try
            {
                Flown f = CargoRun(out Recording booster, out Recording ship);
                f.Tree.ActiveRecordingId = null;
                RecordingStore.AddCommittedTreeForTesting(f.Tree);
                foreach (Recording rec in f.Tree.Recordings.Values.ToList())
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
                var chip = new Recording { RecordingId = "chip", TreeId = f.Tree.Id, IsDebris = true, ParentAnchorRecordingId = booster.RecordingId };
                f.Tree.AddOrReplaceRecording(chip);
                RecordingStore.AddRecordingWithTreeForTesting(chip);
                RecordingStore.BumpStateVersion();
                var scenario = new ParsekScenario
                {
                    RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                    RecordingRewindRetirements = new List<RecordingRewindRetirement>
                        { new RecordingRewindRetirement { RecordingId = booster.RecordingId } },
                };
                ParsekScenario.SetInstanceForTesting(scenario);

                for (int i = 0; i < 3; i++)
                    Assert.Contains(ship.RecordingId, RouteAnalysisEngine.CollectSourcePathRecordingIds(f.Tree));
                Assert.Single(log, l => l.Contains("Rewind-retirement cascade"));

                scenario.RecordingRewindRetirements.Add(new RecordingRewindRetirement { RecordingId = ship.RecordingId });
                scenario.BumpSupersedeStateVersion();
                Assert.DoesNotContain(ship.RecordingId, RouteAnalysisEngine.CollectSourcePathRecordingIds(f.Tree));
            }
            finally
            {
                RecordingStore.ResetForTesting();
            }
        }

        // catches: two saved missions of one launch, read as one flight, counting a dock twice or as
        // never undocked when its saved row is in the one and the completed copy in the other.
        [Fact]
        public void JoinedMissions_TheDockOfOneAndTheUndockOfTheOther_ReadAsOneStop()
        {
            const string launch = "0123456789abcdef0123456789abcdef";
            var f = new Flown();
            ConfigNode pair = Vessel((Ship, 500), (DepotA, 0));
            f.Dock(100.0, new[] { Ship }, new[] { DepotA }, pair);
            Recording row = f.Leg;
            f.LeaveAndComeBack(120.0, 1000.0, pair);
            Recording visit = f.Leg;
            f.Undock(1100.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            Assert.Same(visit, f.Closed);

            // Cut where the player was away: nothing but the ship's launch says the two belong together.
            RecordingTree earlier = f.Tree;
            var later = new RecordingTree { Id = "later", RootRecordingId = visit.RecordingId, ActiveRecordingId = earlier.ActiveRecordingId };
            foreach (Recording rec in earlier.Recordings.Values.Where(r => r.StartUT >= 1000.0).ToList())
            {
                earlier.Recordings.Remove(rec.RecordingId);
                rec.TreeId = "later";
                later.AddOrReplaceRecording(rec);
            }
            earlier.BranchPoints.RemoveAll(b => b.Id == visit.ParentBranchPointId);
            BranchPoint undock = earlier.BranchPoints.Single(b => b.Type == BranchPointType.Undock);
            earlier.BranchPoints.Remove(undock);
            later.BranchPoints.Add(undock);
            earlier.ActiveRecordingId = row.RecordingId;
            row.ChildBranchPointId = visit.ParentBranchPointId = null;
            row.VesselPersistentId = visit.VesselPersistentId = RouteSplitStayTests.ShipPid;
            row.RecordedVesselGuid = visit.RecordedVesselGuid = launch;
            row.TerminalStateValue = TerminalState.Orbiting;
            row.EndResources = visit.StartResources = Ore(500);

            RecordingTree whole = JoinedFlight.WholeFlightOf(later, new List<RecordingTree> { earlier, later },
                new List<RecordingSupersedeRelation>(), out string refusal);
            Assert.True(whole != null, refusal);
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(whole);
            Assert.True(r.IsEligible, r.Status + " " + r.RejectDetail);
            Assert.Equal(new[] { DepotA }, StopsOf(r));
            Assert.Equal(row.RecordingId, r.SourceRecording.RecordingId);
            Assert.Equal(1100.0, r.Stops[0].ConnectionWindow.UndockUT);
            Assert.Equal(400.0, r.Stops[0].ResourceDeliveryManifest["Ore"]);
            Assert.Equal(RouteAnalysisStatus.MissingRouteProof, RouteAnalysisEngine.AnalyzeTree(earlier).Status);
        }
    }
}
