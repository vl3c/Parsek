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
    }
}
