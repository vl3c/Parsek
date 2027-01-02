using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Flown = Parsek.Tests.Logistics.RouteSplitStayTests.Flown;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// One recorded flight backs one route (owner, 2026-12-16), whichever line of it is read now, and
    /// the Trim window of that route keeps showing the line the route was made from.
    /// </summary>
    [Collection("Sequential")]
    public class RouteOnePerFlightTests : IDisposable
    {
        private const uint Ship = RouteSplitStayTests.Ship, DepotA = RouteSplitStayTests.DepotA,
            DepotB = RouteSplitStayTests.DepotB, DepotC = 203u, Booster = 501u;
        private readonly List<string> log = new List<string>();

        public RouteOnePerFlightTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = l => log.Add(l);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
        }

        public void Dispose()
        {
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static ConfigNode Vessel(params (uint pid, double ore)[] parts) => RouteSplitStayTests.Vessel(parts);

        private static void Deliver(Flown f, double dockUT, uint ship, uint depot)
        {
            f.Dock(dockUT, new[] { ship }, new[] { depot }, Vessel((ship, 500), (depot, 0)));
            f.Undock(dockUT + 100.0, Vessel((ship, 100)), Vessel((depot, 400)));
        }

        private static Route Create(RecordingTree tree)
        {
            RouteAnalysisResult r = RouteAnalysisEngine.AnalyzeTree(tree);
            Assert.True(r.IsEligible, "analysis " + r.Status);
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(r, tree, RouteTrimTests.Inputs(100000.0),
                Game.Modes.SANDBOX, idFactory: () => "one", initialStatus: RouteStatus.Paused, allowIntervalBelowTransit: true);
            Assert.True(built.Route != null, "build " + built.RejectReason);
            return built.Route;
        }

        private static List<RouteCandidate> Offered(Flown f, Route route) => RouteCandidateFinder.DeriveCandidates(
            new List<RecordingTree> { f.Tree }, new List<Route> { route });

        private static uint[] StopsOf(Route r) => r.Stops.Select(s => s.Endpoint.VesselPersistentId - 9000u).ToArray();

        private static void AssertTrimStillWorks(Flown f, Route route, uint[] stops)
        {
            RecordingStore.AddCommittedTreeForTesting(f.Tree);
            RouteTrimSectionSet rows = RouteTrimService.BuildSections(route);
            Assert.Null(rows.Refusal);
            Assert.Equal(stops.Length, rows.CargoWindowIds.Count);
            Assert.Equal(stops, rows.Rows.Where(r => r.Kind == RouteTrimSectionKind.LaunchLeg || r.Kind == RouteTrimSectionKind.Flight)
                .Select(r => r.ToEndpoint.Value.VesselPersistentId - 9000u));
            RouteTrimApplyContext ctx = RouteTrimService.LiveContext(route, 9000.0, Game.Modes.SANDBOX, null);
            ctx.SourceState = RouteStore.SourceStateNone;
            ctx.EventEmitter = _ => { };
            RouteTrimApplyOutcome applied = RouteTrimService.Apply(route, null, ctx);
            Assert.True(applied.Applied, applied.Refusal + " " + applied.RefusalDetail);
            Assert.Equal(stops, StopsOf(route));
        }

        // catches: the flight offered again when its route was made by an older build, whose source is
        // the piece a return within 10 seconds appended: the dock is read on the saved row now.
        [Fact]
        public void RouteWhoseSourceIsTheAppendedPiece_TheFlightIsNotOfferedAgain()
        {
            var f = new Flown();
            RouteConnectionWindow closed = f.Dock(100.0, new[] { Ship }, new[] { DepotA }, Vessel((Ship, 500), (DepotA, 0)));
            Recording row = f.Leg;
            f.Undock(200.0, Vessel((Ship, 100)), Vessel((DepotA, 400)));
            var piece = new Recording
            {
                RecordingId = "piece", TreeId = f.Tree.Id, ExplicitStartUT = 150.0, ExplicitEndUT = 200.0,
                ChainId = "c", ChainIndex = 1, ChildBranchPointId = row.ChildBranchPointId,
                RouteConnectionWindows = new List<RouteConnectionWindow> { closed },
            };
            row.ChainId = "c";
            row.ChainIndex = 0;
            row.ExplicitEndUT = 150.0;
            row.ChildBranchPointId = null;
            f.Tree.BranchPoints.Single(b => b.Type == BranchPointType.Undock).ParentRecordingIds = new List<string> { "piece" };
            f.Tree.AddOrReplaceRecording(piece);
            // The older build read the closed window alone.
            row.RouteConnectionWindows = null;
            Route route = Create(f.Tree);
            Assert.Contains(route.SourceRefs, s => s.RecordingId == "piece");
            RouteConnectionWindow open = closed.DeepClone();
            open.UndockUT = double.NaN;
            open.UndockTransportResources = open.UndockEndpointResources = null;
            row.RouteConnectionWindows = new List<RouteConnectionWindow> { open };
            Assert.Equal(row.RecordingId, RouteAnalysisEngine.AnalyzeTree(f.Tree).SourceRecording.RecordingId);

            Assert.Empty(Offered(f, route));
            AssertTrimStillWorks(f, route, new[] { DepotA });
        }

        // catches: the flight offered again, and the Trim window of its route showing the booster's
        // flight, after the booster was flown to a dock of its own.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AnotherPieceDocksLater_TheFlightIsNotOfferedAgain_AndTheTrimKeepsItsLine(bool pieceActive)
        {
            var f = new Flown();
            Recording booster = f.Drop(50.0, 7001u, "Booster");
            Deliver(f, 100.0, Ship, DepotA);
            Deliver(f, 300.0, Ship, DepotC);
            Route route = Create(f.Tree);
            f.Leg = booster;
            Deliver(f, 5000.0, Booster, DepotB);
            if (!pieceActive)
                f.Tree.ActiveRecordingId = null;

            Assert.Empty(Offered(f, route));
            Assert.Single(Offered(f, null));
            AssertTrimStillWorks(f, route, new[] { DepotA, DepotC });
        }

        // catches: a mission of a joined flight offered on its own beside the route of the whole, also
        // when none of its recordings is a source of that route.
        [Theory]
        [InlineData("a", true)]
        [InlineData("b", true)]
        [InlineData("ab", false)]
        [InlineData(null, false)]
        public void RouteOfAJoinedFlight_CountsForEachOfItsMissions(string treeId, bool backs)
        {
            var route = new Route
            {
                BackingMissionTreeId = "a+b",
                SourceRefs = new List<RouteSourceRef> { new RouteSourceRef { RecordingId = "r", TreeId = "a" } },
            };
            Assert.Equal(backs, RouteCandidateFinder.TreeBacksRoute(treeId, new List<Route> { null, route }));
        }
    }
}
