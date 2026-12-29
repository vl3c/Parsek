using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Parsek.Logistics;
using Parsek.TestCommands;
using Xunit;
using F = Parsek.Tests.Logistics.RouteTrimTests;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The trim service (plan-route-loop-start-choice.md 2.1, 2.8): the Trim window's rows,
    /// the tick rules, the ticks-to-choice mapping, the preview, the apply and its field
    /// classification, creation with a choice and the seam's pure helpers. Fixtures are the
    /// KSC shuttle trees of <see cref="RouteTrimTests"/>.
    /// </summary>
    [Collection("Sequential")]
    public class RouteTrimServiceTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteTrimServiceTests()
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

        private static RouteAnalysisResult DefaultAnalysis(RecordingTree tree)
        {
            return RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
        }

        private static RouteTrimSectionSet Sections(RecordingTree tree, RouteTrimChoice current = null)
        {
            return RouteTrimService.BuildSections(tree, DefaultAnalysis(tree), current);
        }

        private static RouteTrimSectionKind[] Kinds(RouteTrimSectionSet set)
        {
            return set.Rows.Select(r => r.Kind).ToArray();
        }

        private static Route BuildDefaultPausedRoute(RecordingTree tree, double interval = 1000.0)
        {
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Assert.True(analysis.IsEligible, $"default analysis must be eligible, got {analysis.Status}");
            RouteBuilder.RouteBuildOutcome built = RouteBuilder.BuildRoute(
                analysis, tree, F.Inputs(interval), Game.Modes.SANDBOX,
                idFactory: () => "route-trim-1", initialStatus: RouteStatus.Paused,
                allowIntervalBelowTransit: true);
            Assert.Null(built.RejectReason);
            return built.Route;
        }

        private RouteTrimApplyContext Context(RecordingTree tree, List<RouteEvent> emitted = null)
        {
            return new RouteTrimApplyContext
            {
                Tree = tree,
                CurrentUT = 5000.0,
                EndpointName = e => "Depot " + e.VesselPersistentId,
                EventEmitter = emitted != null ? (Action<RouteEvent>)(ev => emitted.Add(ev)) : null
            };
        }

        private static string Serialize(Route route)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            return node.ToString();
        }

        private static RouteTrimChoice Default()
        {
            return new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Default } };
        }

        // -----------------------------------------------------------------
        // Sections
        // -----------------------------------------------------------------

        // catches (R15): the rows of a load-then-deliver KSC shuttle missing the launch
        // leg, the docked row at the stop a leg leaves, the leg between the stops or the
        // tail, a docked row at the last stop, or an untrimmed route not ticked whole.
        [Fact]
        public void Sections_KscShuttle_RowsWindowsAndTicks()
        {
            RouteTrimSectionSet set = Sections(F.BuildKscShuttleTree());

            Assert.Null(set.Refusal);
            Assert.Equal(new[] { "w-b", "w-a" }, set.CargoWindowIds);
            Assert.Equal(new[]
            {
                RouteTrimSectionKind.LaunchLeg, RouteTrimSectionKind.DockedStop,
                RouteTrimSectionKind.Flight, RouteTrimSectionKind.Tail
            }, Kinds(set));

            RouteTrimSection launch = set.Rows[0];
            Assert.Equal(0.0, launch.StartUT);
            Assert.Equal(1000.0, launch.DurationSeconds);
            Assert.Equal("w-b", launch.WindowId);
            Assert.Equal(1, launch.CargoWindowNumber);
            Assert.True(launch.CanStartHere);

            RouteTrimSection flight = set.Rows[2];
            Assert.Equal(F.StartUndockUT, flight.StartUT);
            Assert.Equal(F.DeliveryDockUT - F.StartUndockUT, flight.DurationSeconds);
            Assert.Equal("w-b", flight.FromWindowId);
            Assert.Equal("w-a", flight.WindowId);
            Assert.Equal(2, flight.CargoWindowNumber);
            Assert.True(flight.CanStartHere, flight.StartRefusal);
            Assert.True(flight.CanEndHere, flight.EndRefusal);

            RouteTrimSection docked = set.Rows[1];
            Assert.Equal(1000.0, docked.StartUT);
            Assert.Equal(500.0, docked.DurationSeconds);
            Assert.False(docked.Ticked);

            // The tail starts at the last dock: the time docked there is never a route's.
            RouteTrimSection tail = set.Rows[3];
            Assert.True(tail.AlwaysExcluded);
            Assert.Equal(F.DeliveryDockUT, tail.StartUT);
            Assert.Equal(1100.0, tail.DurationSeconds);
            Assert.Equal("w-a", tail.WindowId);

            Assert.Equal(new[] { true, false, true, false }, RouteTrimService.TicksOf(set.Rows));
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim sections:")
                && l.Contains("rows=4") && l.Contains("cargoWindows=2") && l.Contains("docked=1"));
        }

        // catches (R15): a single-delivery KSC tree given a docked row (no leg leaves its
        // only stop), so the window would show a grey line between the leg and the tail.
        [Fact]
        public void Sections_SingleDelivery_OneLegAndTheTail()
        {
            RouteTrimSectionSet set = Sections(SingleDeliveryTree());

            Assert.Null(set.Refusal);
            Assert.Equal(new[] { "w-a" }, set.CargoWindowIds);
            Assert.Equal(new[] { RouteTrimSectionKind.LaunchLeg, RouteTrimSectionKind.Tail }, Kinds(set));
            Assert.Equal(new[] { true, false }, RouteTrimService.TicksOf(set.Rows));
            Assert.Equal(50.0, set.Rows[0].Delivery["LiquidFuel"], 6);
            RouteTrimSelection sel = RouteTrimService.SelectionToChoice(set.Rows, RouteTrimService.TicksOf(set.Rows));
            Assert.True(sel.Ok, sel.Refusal);
            Assert.True(RouteTrimChoice.IsDefaultChoice(sel.Choice));
        }

        // A KSC launch that docks once, at depot A, and delivers there.
        internal static RecordingTree SingleDeliveryTree()
        {
            Recording root = F.Leg("root", 0, "C0", 0, 0.0, F.DeliveryDockUT);
            root.StartBodyName = "Kerbin";
            root.LaunchSiteName = "LaunchPad";
            Recording dockedA = F.Leg("dockedA", 1, "C0", 1, F.DeliveryDockUT, 3000.0);
            Recording survivor = F.Leg("survivor", 2, "C0", 2, 3000.0, 3600.0);
            Recording depotA = F.Leg("depotA", 3, "C2", 0, 3000.0, 3300.0);
            RouteConnectionWindow w = F.DeliverAtA();
            w.DockTransportResources = F.R(("LiquidFuel", 50.0));
            w.UndockTransportResources = F.R(("LiquidFuel", 0.0));
            w.DockEndpointResources = F.R(("LiquidFuel", 0.0));
            w.UndockEndpointResources = F.R(("LiquidFuel", 50.0));
            dockedA.RouteConnectionWindows = new List<RouteConnectionWindow> { w };
            var tree = new RecordingTree { Id = "tree-single", RootRecordingId = "root" };
            foreach (Recording rec in new[] { root, dockedA, survivor, depotA })
                tree.AddOrReplaceRecording(rec);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "dockA-bp", Type = BranchPointType.Dock, UT = F.DeliveryDockUT,
                ParentRecordingIds = new List<string> { "root" },
                ChildRecordingIds = new List<string> { "dockedA" }
            });
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "undockA-bp", Type = BranchPointType.Undock, UT = 3000.0, SplitCause = "UNDOCK",
                ParentRecordingIds = new List<string> { "dockedA" },
                ChildRecordingIds = new List<string> { "survivor", "depotA" }
            });
            return tree;
        }

        // catches: a row's end offer disagreeing with the analysis of that end (the
        // launch leg arrives at the pickup-only stop, where no route may end), or the
        // docked rows carrying the wrong stop manifests.
        [Fact]
        public void Sections_KscShuttle_EndOfferFollowsTheAnalysis_ManifestsFollowTheStop()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            RouteTrimSectionSet set = Sections(tree);
            RouteAnalysisResult endAtB = RouteAnalysisEngine.AnalyzeTree(
                tree, RouteAnalysisLogMode.Quiet, F.EndAt("w-b"));

            Assert.False(endAtB.IsEligible);
            Assert.False(set.Rows[0].CanEndHere);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, set.Rows[0].EndRefusal);
            // Each leg carries the cargo of the stop it arrives at (R15); the docked row
            // keeps its load for the start depot line.
            Assert.Equal(40.0, set.Rows[0].Load["Ore"], 6);
            Assert.Null(set.Rows[0].Delivery);
            Assert.Equal(RouteConnectionKind.DockingPort, set.Rows[0].ConnectionKind);
            Assert.Equal(40.0, set.Rows[1].Load["Ore"], 6);
            Assert.Equal(30.0, set.Rows[2].Delivery["Ore"], 6);
            Assert.Equal(50.0, set.Rows[2].Delivery["LiquidFuel"], 6);
        }

        // catches: a delivery-only stop offered as a start, or the middle stop of a
        // three-stop run not offered as an end.
        [Fact]
        public void Sections_ThreeStops_DeliveryStopCannotStart_MiddleStopCanEnd()
        {
            RouteTrimSectionSet set = Sections(F.BuildKscShuttleTree(thirdStop: true));

            Assert.Equal(new[] { "w-b", "w-a", "w-c" }, set.CargoWindowIds);
            Assert.Equal(new[]
            {
                RouteTrimSectionKind.LaunchLeg, RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Flight,
                RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Flight, RouteTrimSectionKind.Tail
            }, Kinds(set));
            Assert.Equal(new[] { true, false, true, false, true, false }, RouteTrimService.TicksOf(set.Rows));
            Assert.Equal(F.ThirdDockUT, set.Rows[5].StartUT);
            RouteTrimSection fromA = set.Rows[4];
            Assert.Equal(RouteTrimSectionKind.Flight, fromA.Kind);
            Assert.Equal("w-a", fromA.FromWindowId);
            Assert.False(fromA.CanStartHere);
            Assert.False(string.IsNullOrEmpty(fromA.StartRefusal));
            Assert.True(set.Rows[2].CanEndHere, set.Rows[2].EndRefusal);
            Assert.True(fromA.CanEndHere, fromA.EndRefusal);
        }

        // catches (review finding 2): a row offering a start the builder refuses. A
        // probe released in transit and recorded past the dock stretches the span, so
        // the stop start analyses eligible but cannot be built; the row says so.
        [Fact]
        public void Sections_StartTheBuilderRefuses_NotOffered()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            tree.AddOrReplaceRecording(F.Leg("probe", 9, "C5", 0, 2000.0, 9000.0));
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "probe-bp",
                Type = BranchPointType.JointBreak,
                UT = 2000.0,
                SplitCause = "DECOUPLE",
                ParentRecordingIds = new List<string> { "transit" },
                ChildRecordingIds = new List<string> { "probe" }
            });
            Assert.True(RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, F.StopAt("w-b")).IsEligible);

            RouteTrimSectionSet set = Sections(tree);

            RouteTrimSection flight = set.Rows[2];
            Assert.Equal("w-b", flight.FromWindowId);
            Assert.False(flight.CanStartHere);
            Assert.Equal("origin-span-mismatch", flight.StartRefusal);
            Assert.Equal("The recorded flight cannot be cut cleanly at that point.",
                RouteTrimRefusals.Sentence(flight.StartRefusal));
            RouteTrimPreview preview = RouteTrimService.Preview(tree, F.StopAt("w-b"));
            Assert.False(preview.Eligible);
            Assert.Equal("origin-span-mismatch", preview.RefusalDetail);
            Assert.Contains(logLines, l => l.Contains("probe eligible but build refused")
                && l.Contains("reason=origin-span-mismatch"));
        }

        // catches (review finding 2): the start at a stop before a stop the clamp drops
        // refused, or offered by the row while the preview refuses it.
        [Fact]
        public void Sections_StartBeforeADroppedStop_OfferedAndBuilds()
        {
            RecordingTree tree = F.BuildDroppedMiddleStopTree();

            RouteTrimSectionSet set = Sections(tree);

            RouteTrimSection flight = set.Rows[2];
            Assert.Equal("w-b", flight.FromWindowId);
            Assert.True(flight.CanStartHere, flight.StartRefusal);
            RouteTrimPreview preview = RouteTrimService.Preview(tree, F.StopAt("w-b"));
            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);
            Assert.Equal(F.ThirdDockUT, preview.SpanEndUT);
        }

        // catches (review finding 3): a route whose loop ends before the flight's last
        // stop (the clamp dropped it) ticked to the last stop, so the window would show
        // and re-apply a longer run than the route makes.
        [Fact]
        public void Sections_DerivedEnd_TicksStopAtTheRealEnd()
        {
            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true, thirdWindow: F.KerbinFuelOnlyAtC());
            Route route = BuildDefaultPausedRoute(tree);

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>()));

            Assert.True(outcome.Applied, outcome.Refusal + " " + outcome.RefusalDetail);
            Assert.Equal("w-a", route.EndWindowId);
            Assert.Equal(F.DeliveryDockUT, route.RecordedDockUT);
            RouteTrimChoice current = RouteTrimService.CurrentChoice(route);
            Assert.Equal("w-a", current.EndWindowId);
            Assert.Equal(new[] { false, false, true, false, false, false },
                RouteTrimService.TicksOf(Sections(tree, current).Rows));
        }

        // catches (todo ROUTES-FINISH-1-0-6 T4.1c, review D-3): with a stop start whose
        // clamp-derived end is stored (end=w-a), ticking the leg on to the dropped last
        // stop names no end, so Apply was live although it rebuilds the same route and
        // writes a Trimmed history row. The comparison reads the previewed route's
        // settled end.
        [Fact]
        public void ConfirmDisabledReason_DerivedEndTickedToTheLastStop_SameAsNow()
        {
            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true, thirdWindow: F.KerbinFuelOnlyAtC());
            Route route = BuildDefaultPausedRoute(tree);
            Assert.True(RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>())).Applied);
            RouteTrimChoice current = RouteTrimService.CurrentChoice(route);
            Assert.Equal("start=Stop:w-b end=w-a", RouteTrimChoice.Describe(current));
            List<RouteTrimSection> rows = Sections(tree, current).Rows;

            RouteTrimSelection toLast = RouteTrimService.SelectionToChoice(
                rows, new[] { false, false, true, false, true, false });
            Assert.True(toLast.Ok, toLast.Refusal);
            Assert.Null(toLast.Choice.EndWindowId);
            RouteTrimPreview preview = RouteTrimService.Preview(tree, toLast.Choice);
            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);
            Assert.Equal("w-a", preview.Scratch.EndWindowId);

            Assert.Equal(RouteTrimPresentation.SameAsNowReason, RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Trim, toLast, preview, current));
            // The create form is not compared with anything.
            Assert.Null(RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Create, toLast, preview, current));
            // A real change still enables Apply: back to the whole flight.
            RouteTrimSelection whole = RouteTrimService.SelectionToChoice(
                rows, new[] { true, false, true, false, true, false });
            Assert.Null(RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Trim, whole, RouteTrimService.Preview(tree, whole.Choice), current));
        }

        // catches: the ticks not following a stored trim (start and end).
        [Fact]
        public void Sections_TicksFollowTheCurrentTrim()
        {
            Assert.Equal(new[] { false, false, true, false },
                RouteTrimService.TicksOf(Sections(F.BuildKscShuttleTree(), F.StopAt("w-b")).Rows));
            Assert.Equal(new[] { true, false, true, false, false, false },
                RouteTrimService.TicksOf(Sections(F.BuildKscShuttleTree(thirdStop: true), F.EndAt("w-a")).Rows));
        }

        // catches (P2b): a mid-tree Default origin given a launch leg, or its docked
        // time tickable, or the flight leaving it not read as the Default start.
        [Fact]
        public void Sections_MidTreeOrigin_DockedOriginExcluded_FlightIsTheDefaultStart()
        {
            RouteTrimSectionSet set = Sections(F.BuildKscShuttleTree(kscRoot: false));

            Assert.Null(set.Refusal);
            Assert.Equal(new[] { "w-b", "w-a" }, set.CargoWindowIds);
            Assert.Equal(new[]
            {
                RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Flight, RouteTrimSectionKind.Tail
            }, Kinds(set));
            Assert.True(set.Rows[0].IsDefaultOrigin);
            Assert.True(set.Rows[0].AlwaysExcluded);
            Assert.True(set.Rows[1].IsDefaultOrigin);
            Assert.True(set.Rows[1].CanStartHere);
            Assert.Equal(new[] { false, true, false }, RouteTrimService.TicksOf(set.Rows));

            RouteTrimSelection sel = RouteTrimService.SelectionToChoice(set.Rows, RouteTrimService.TicksOf(set.Rows));
            Assert.True(sel.Ok, sel.Refusal);
            Assert.True(RouteTrimChoice.IsDefaultChoice(sel.Choice));
        }

        // catches: rows built for a missing tree or a tree the route analysis refuses.
        [Fact]
        public void Sections_MissingTreeOrIneligible_Refused()
        {
            Assert.Equal(RouteTrimRefusals.SourceMissing,
                RouteTrimService.BuildSections(null, null, null).Refusal);
            Assert.Equal(RouteTrimRefusals.NotEligible,
                RouteTrimService.BuildSections(new RecordingTree { Id = "empty" }, null, null).Refusal);
            Assert.Equal(RouteTrimRefusals.SourceMissing,
                RouteTrimService.BuildSections(new Route { Id = "r", BackingMissionTreeId = "no-such-tree" }).Refusal);
            Assert.Empty(RouteTrimService.CargoWindowIds(null, null));
        }

        // -----------------------------------------------------------------
        // Tick rules
        // -----------------------------------------------------------------

        // catches (R15): a docked row or the tail ever left ticked, or a leg's tick
        // dragging a docked row along (the R11 carry is gone).
        [Fact]
        public void NormalizeTicks_DockedAndTailNeverTicked_LegsKeepTheirTicks()
        {
            List<RouteTrimSection> rows = Sections(F.BuildKscShuttleTree()).Rows;

            Assert.Equal(new[] { true, false, false, false },
                RouteTrimService.NormalizeTicks(rows, new[] { true, true, false, true }, 2));
            Assert.Equal(new[] { false, false, true, false },
                RouteTrimService.NormalizeTicks(rows, new[] { false, true, true, false }, 2));
            Assert.Equal(new[] { true, false, true, false },
                RouteTrimService.NormalizeTicks(rows, new[] { true, true, true, true }, -1));
            Assert.Equal(new bool[0], RouteTrimService.NormalizeTicks(null, null, 0));
        }

        // catches (R15): a docked row clickable at all (after a ticked leg or not), the
        // tail or an always-excluded row clickable, or a leg not clickable.
        [Fact]
        public void IsTickable_LegsAlways_DockedAndTailNever()
        {
            List<RouteTrimSection> rows = Sections(F.BuildKscShuttleTree(thirdStop: true)).Rows;

            Assert.True(RouteTrimService.IsTickable(rows, new bool[6], 0));
            Assert.False(RouteTrimService.IsTickable(rows, new bool[6], 1));
            Assert.False(RouteTrimService.IsTickable(rows, new[] { true, true, true, true, true, true }, 1));
            Assert.False(RouteTrimService.IsTickable(rows, new[] { true, false, true, false, true, false }, 3));
            Assert.True(RouteTrimService.IsTickable(rows, new bool[6], 2));
            Assert.True(RouteTrimService.IsTickable(rows, new bool[6], 4));
            Assert.False(RouteTrimService.IsTickable(rows, new[] { true, true, true, true, true, true }, 5));
            Assert.False(RouteTrimService.IsTickable(rows, null, 9));

            List<RouteTrimSection> midTree = Sections(F.BuildKscShuttleTree(kscRoot: false)).Rows;
            Assert.False(RouteTrimService.IsTickable(midTree, new[] { true, true, true }, 0));
            Assert.True(RouteTrimService.IsTickable(midTree, new bool[3], 1));
        }

        // -----------------------------------------------------------------
        // Ticks to choice
        // -----------------------------------------------------------------

        // catches: every refusal of a selection the window must not apply.
        [Fact]
        public void SelectionToChoice_Refusals()
        {
            List<RouteTrimSection> rows = Sections(F.BuildKscShuttleTree(thirdStop: true)).Rows;

            Assert.Equal(RouteTrimRefusals.NothingTicked,
                RouteTrimService.SelectionToChoice(rows, new bool[6]).Refusal);
            // An unticked middle leg is a gap even with no docked row ticked.
            Assert.Equal(RouteTrimRefusals.Gap,
                RouteTrimService.SelectionToChoice(rows, new[] { true, false, false, false, true, false }).Refusal);
            RouteTrimSelection tail = RouteTrimService.SelectionToChoice(rows, new[] { false, false, true, false, true, true });
            Assert.Equal(RouteTrimRefusals.TailTicked, tail.Refusal);
            Assert.False(tail.Ok);
            Assert.Equal(RouteTrimRefusals.Sentence(RouteTrimRefusals.TailTicked), tail.Sentence);
            // A ticked docked row (never made by the window) is refused the same way.
            Assert.Equal(RouteTrimRefusals.TailTicked,
                RouteTrimService.SelectionToChoice(rows, new[] { true, true, true, false, false, false }).Refusal);
        }

        // catches: a flight row that cannot start a route applied as the start. The
        // selection passes the start through (the row's probe ends at the flight's last
        // stop, the selection may end earlier) and the preview refuses it with the
        // row's own reason.
        [Fact]
        public void SelectionToChoice_FlightThatCannotStart_PreviewRefusesWithItsReason()
        {
            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true);
            List<RouteTrimSection> rows = Sections(tree).Rows;
            RouteTrimSelection sel = RouteTrimService.SelectionToChoice(
                rows, new[] { false, false, false, false, true, false });

            Assert.True(sel.Ok, sel.Refusal);
            Assert.Equal("start=Stop:w-a", RouteTrimChoice.Describe(sel.Choice));
            Assert.False(string.IsNullOrEmpty(rows[4].StartRefusal));
            RouteTrimPreview preview = RouteTrimService.Preview(tree, sel.Choice);
            Assert.False(preview.Eligible);
            Assert.Equal(rows[4].StartRefusal, preview.RefusalDetail);
        }

        // catches (todo ROUTES-FINISH-1-0-6 T4.1b, review D-2): a stop start ticked to
        // end before a last stop that only loads refused with that last stop's
        // end-stop-delivers-nothing, because the row's start probe ended at the flight's
        // last stop; the end-at-A route analyses and builds.
        [Fact]
        public void SelectionToChoice_StopStartEndingBeforeAPickupOnlyLastStop_Builds()
        {
            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true, thirdWindow: F.PickupOnlyAtC());
            Assert.True(RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                F.EndAt("w-a", startWindowId: "w-b")).IsEligible);
            List<RouteTrimSection> rows = Sections(tree).Rows;
            Assert.Equal(new[]
            {
                RouteTrimSectionKind.LaunchLeg, RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Flight,
                RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Flight, RouteTrimSectionKind.Tail
            }, rows.Select(r => r.Kind).ToArray());

            // The row's hint: the start is offered, since a route ending at A builds.
            Assert.True(rows[2].CanStartHere, rows[2].StartRefusal);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("start offered with an earlier end")
                && l.Contains("end=w-a"));

            RouteTrimSelection sel = RouteTrimService.SelectionToChoice(
                rows, new[] { false, false, true, false, false, false });
            Assert.True(sel.Ok, sel.Refusal);
            Assert.Equal("start=Stop:w-b end=w-a", RouteTrimChoice.Describe(sel.Choice));
            RouteTrimPreview preview = RouteTrimService.Preview(tree, sel.Choice);
            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);

            // Ticked on to the pickup-only stop, the preview still refuses the end there.
            RouteTrimSelection toC = RouteTrimService.SelectionToChoice(
                rows, new[] { false, false, true, false, true, false });
            Assert.True(toC.Ok, toC.Refusal);
            RouteTrimPreview toCPreview = RouteTrimService.Preview(tree, toC.Choice);
            Assert.False(toCPreview.Eligible);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing, toCPreview.RefusalDetail);
        }

        // catches (R15): the mapping from ticked legs to start and end over the
        // three-stop tree (all, start later, end earlier, the middle leg only), a docked
        // row between two ticked legs read as a gap, or trimming back to every leg not
        // restoring the Default choice.
        [Fact]
        public void SelectionToChoice_MapsStartAndEnd()
        {
            List<RouteTrimSection> two = Sections(F.BuildKscShuttleTree()).Rows;
            RouteTrimSelection all = RouteTrimService.SelectionToChoice(two, new[] { true, false, true, false });
            Assert.True(all.Ok, all.Refusal);
            Assert.True(RouteTrimChoice.IsDefaultChoice(all.Choice));

            RouteTrimSelection depot = RouteTrimService.SelectionToChoice(two, new[] { false, false, true, false });
            Assert.Equal(RouteStartKind.Stop, depot.Choice.Start.Kind);
            Assert.Equal("w-b", depot.Choice.Start.WindowId);
            Assert.Null(depot.Choice.EndWindowId);

            List<RouteTrimSection> three = Sections(F.BuildKscShuttleTree(thirdStop: true)).Rows;
            RouteTrimSelection threeAll = RouteTrimService.SelectionToChoice(
                three, new[] { true, false, true, false, true, false });
            Assert.True(threeAll.Ok, threeAll.Refusal);
            Assert.True(RouteTrimChoice.IsDefaultChoice(threeAll.Choice));

            RouteTrimSelection endEarlier = RouteTrimService.SelectionToChoice(
                three, new[] { true, false, true, false, false, false });
            Assert.Equal(RouteStartKind.Default, endEarlier.Choice.Start.Kind);
            Assert.Equal("w-a", endEarlier.Choice.EndWindowId);

            RouteTrimSelection middleOnly = RouteTrimService.SelectionToChoice(
                three, new[] { false, false, true, false, false, false });
            Assert.Equal(RouteStartKind.Stop, middleOnly.Choice.Start.Kind);
            Assert.Equal("w-b", middleOnly.Choice.Start.WindowId);
            Assert.Equal("w-a", middleOnly.Choice.EndWindowId);

            RouteTrimSelection startLater = RouteTrimService.SelectionToChoice(
                two, new[] { false, false, true, false });
            Assert.True(startLater.Ok, startLater.Refusal);

            // Trimmed, then every leg ticked again: back to the untrimmed route.
            bool[] trimmed = RouteTrimService.TicksOf(Sections(F.BuildKscShuttleTree(thirdStop: true), F.EndAt("w-a")).Rows);
            Assert.Equal(new[] { true, false, true, false, false, false }, trimmed);
            trimmed[4] = true;
            RouteTrimSelection restored = RouteTrimService.SelectionToChoice(three, trimmed);
            Assert.True(restored.Ok, restored.Refusal);
            Assert.True(RouteTrimChoice.IsDefaultChoice(restored.Choice));
        }

        // catches (R15): the time docked inside a run counted wrong: a stop start's own
        // depot or a dock after the end counted, a middle dock missed, or the ticks read
        // instead of the route's real span (an end the clamp derives earlier).
        [Fact]
        public void DockedSecondsInsideSpan_CountsOnlyTheDocksInsideTheRealSpan()
        {
            RecordingTree twoTree = F.BuildKscShuttleTree();
            List<RouteTrimSection> two = Sections(twoTree).Rows;
            var docked = new List<int>();
            RouteTrimPreview whole = RouteTrimService.Preview(twoTree, Default());
            Assert.True(whole.Eligible, whole.Refusal + " " + whole.RefusalDetail);
            Assert.Equal(500.0, RouteTrimService.DockedSecondsInsideSpan(two, whole, docked));
            Assert.Equal(new[] { 1 }, docked);
            Assert.True(500.0 <= whole.TransitSeconds);
            // A stop start: its own depot ends at the span's start, outside.
            RouteTrimPreview atB = RouteTrimService.Preview(twoTree, F.StopAt("w-b"));
            Assert.True(atB.Eligible, atB.Refusal + " " + atB.RefusalDetail);
            Assert.Equal(0.0, RouteTrimService.DockedSecondsInsideSpan(two, atB, null));
            // No preview, or a refused one: nothing.
            Assert.Equal(0.0, RouteTrimService.DockedSecondsInsideSpan(two, null, null));
            Assert.Equal(0.0, RouteTrimService.DockedSecondsInsideSpan(two,
                RouteTrimService.Preview(null, Default()), null));
            Assert.Equal(0.0, RouteTrimService.DockedSecondsInsideSpan(null, whole, null));

            RecordingTree threeTree = F.BuildKscShuttleTree(thirdStop: true);
            List<RouteTrimSection> three = Sections(threeTree).Rows;
            RouteTrimPreview threeWhole = RouteTrimService.Preview(threeTree, Default());
            Assert.True(threeWhole.Eligible, threeWhole.Refusal + " " + threeWhole.RefusalDetail);
            docked.Clear();
            Assert.Equal(1000.0, RouteTrimService.DockedSecondsInsideSpan(three, threeWhole, docked));
            Assert.Equal(new[] { 1, 3 }, docked);
            Assert.True(1000.0 <= threeWhole.TransitSeconds);
            RouteTrimPreview threeAtB = RouteTrimService.Preview(threeTree, F.StopAt("w-b"));
            Assert.True(threeAtB.Eligible, threeAtB.Refusal + " " + threeAtB.RefusalDetail);
            Assert.Equal(500.0, RouteTrimService.DockedSecondsInsideSpan(three, threeAtB, null));
            Assert.True(500.0 <= threeAtB.TransitSeconds);
            // An end at the second stop: its own dock and later are outside.
            RouteTrimPreview threeEndA = RouteTrimService.Preview(threeTree, F.EndAt("w-a"));
            Assert.True(threeEndA.Eligible, threeEndA.Refusal + " " + threeEndA.RefusalDetail);
            docked.Clear();
            Assert.Equal(500.0, RouteTrimService.DockedSecondsInsideSpan(three, threeEndA, docked));
            Assert.Equal(new[] { 1 }, docked);
            Assert.True(500.0 <= threeEndA.TransitSeconds);
        }

        // catches (review of R15): the clamp drops the last stop, the analysis derives an
        // earlier end, and the docked clause still counted the dock past it (more docked
        // time than the run holds) because the third leg was ticked.
        [Fact]
        public void DockedSecondsInsideSpan_ClampDerivedEarlierEnd_ExcludesLaterDocks()
        {
            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true, thirdWindow: F.KerbinFuelOnlyAtC());
            List<RouteTrimSection> rows = Sections(tree).Rows;
            RouteTrimPreview preview = RouteTrimService.Preview(tree, F.StopAt("w-b"));
            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);
            Assert.Equal(F.DeliveryDockUT, preview.SpanEndUT);
            var docked = new List<int>();
            double seconds = RouteTrimService.DockedSecondsInsideSpan(rows, preview, docked);
            Assert.Equal(0.0, seconds);
            Assert.Empty(docked);
            Assert.True(seconds <= preview.TransitSeconds);
        }

        // catches: a Mining row not read as the Harvest start, or a run ending on it.
        [Fact]
        public void SelectionToChoice_MiningRow_HarvestStart_NeverAnEnd()
        {
            var rows = new List<RouteTrimSection>
            {
                new RouteTrimSection { Kind = RouteTrimSectionKind.Mining, CanStartHere = true },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Flight, WindowId = "w-x", CanStartHere = true },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Tail, WindowId = "w-x", AlwaysExcluded = true }
            };

            RouteTrimSelection harvest = RouteTrimService.SelectionToChoice(rows, new[] { true, true, false });
            Assert.True(harvest.Ok, harvest.Refusal);
            Assert.Equal(RouteStartKind.Harvest, harvest.Choice.Start.Kind);
            Assert.Null(harvest.Choice.EndWindowId);
            Assert.Equal(RouteTrimRefusals.EndsAtMining,
                RouteTrimService.SelectionToChoice(rows, new[] { true, false, false }).Refusal);
        }

        // -----------------------------------------------------------------
        // Preview
        // -----------------------------------------------------------------

        // catches (C1): a depot start's preview not naming the Kerbin cargo it no
        // longer delivers, or a wrong span.
        [Fact]
        public void Preview_DepotStart_NamesWhatIsNoLongerDelivered()
        {
            RouteTrimPreview preview = RouteTrimService.Preview(F.BuildKscShuttleTree(), F.StopAt("w-b"));

            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);
            Assert.Single(preview.Stops);
            Assert.Equal(F.StartUndockUT, preview.SpanStartUT);
            Assert.Equal(F.DeliveryDockUT, preview.SpanEndUT);
            Assert.Equal(F.DeliveryDockUT - F.StartUndockUT, preview.TransitSeconds);
            Assert.Equal(50.0, preview.NoLongerDelivered["LiquidFuel"], 6);
            Assert.False(preview.NoLongerDelivered.ContainsKey("Ore"));
            Assert.Equal(30.0, preview.Stops[0].Delivery["Ore"], 6);
        }

        // catches: the summary line reading "Route: KSC -> -. Delivers ... to -." when no
        // live vessel answers for a stop, while the table rows name its place.
        [Fact]
        public void Preview_UnresolvedStopName_FallsBackToThePlace()
        {
            RouteTrimPreview preview = RouteTrimService.Preview(F.BuildKscShuttleTree(), F.StopAt("w-b"),
                endpointName: _ => null);

            Assert.True(preview.Eligible, preview.Refusal + " " + preview.RefusalDetail);
            Assert.Single(preview.Stops);
            string place = RouteCreationFormatters.FormatEndpointPlace(preview.Stops[0].Endpoint);
            Assert.NotEqual("-", place);
            Assert.Equal(place, preview.Stops[0].Name);
            Assert.Equal(place, preview.DestinationName);
            Assert.Equal("Depot", RouteTrimService.NameOrPlace(_ => "Depot", preview.Stops[0].Endpoint));
            Assert.Equal(place, RouteTrimService.NameOrPlace(_ => "", preview.Stops[0].Endpoint));
            string line = RouteTrimPresentation.SummaryLine("Route", preview, null);
            Assert.DoesNotContain("-> -", line);
            Assert.Contains("-> " + place, line);
        }

        // catches: a preview with no tree or an ineligible choice reading as eligible.
        [Fact]
        public void Preview_Refusals_CarryTokenAndDetail()
        {
            RouteTrimPreview none = RouteTrimService.Preview(null, Default());
            Assert.False(none.Eligible);
            Assert.Equal(RouteTrimRefusals.SourceMissing, none.Refusal);

            RouteTrimPreview harvest = RouteTrimService.Preview(F.BuildKscShuttleTree(),
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });
            Assert.False(harvest.Eligible);
            Assert.Equal(RouteTrimRefusals.NotEligible, harvest.Refusal);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, harvest.RefusalDetail);
            Assert.Equal(RouteTrimRefusals.Sentence(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest),
                harvest.Sentence);
        }

        // -----------------------------------------------------------------
        // Apply
        // -----------------------------------------------------------------

        // catches: an apply that does not rebuild the definition, changes identity or
        // runtime state, or writes no Trimmed history row.
        [Fact]
        public void Apply_DepotStart_RewritesTheDefinitionAndWritesTheHistoryRow()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = BuildDefaultPausedRoute(tree);
            route.Name = "Shuttle";
            route.CompletedCycles = 3;
            var emitted = new List<RouteEvent>();

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, emitted));

            Assert.True(outcome.Applied, outcome.Refusal + " " + outcome.RefusalDetail);
            Assert.Equal("route-trim-1", route.Id);
            Assert.Equal("Shuttle", route.Name);
            Assert.Equal(3, route.CompletedCycles);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(RouteStartKind.Stop, route.StartKind);
            Assert.Equal("w-b", route.StartWindowId);
            Assert.False(route.IsKscOrigin);
            Assert.Single(route.Stops);
            Assert.Equal(F.StartUndockUT, route.DispatchWindowEpochUT);
            Assert.Equal(F.DeliveryDockUT - F.StartUndockUT, route.TransitDuration);
            Assert.Equal(F.StartUndockUT + route.DispatchInterval, route.NextDispatchUT);

            RouteEvent e = Assert.Single(emitted);
            Assert.Equal(RouteEventType.RouteTrimmed, e.Type);
            Assert.Equal(5000.0, e.UT);
            Assert.Equal("route-trim-1", e.RouteId);
            Assert.Equal("Depot " + F.DepotBPid, e.RouteTrimFrom);
            Assert.Equal("Depot " + F.DepotAPid, e.RouteTrimTo);
            Assert.Contains("Stop", e.RouteEndpointReason);

            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim applied:")
                && l.Contains("stops=2->1"));
        }

        // catches: a trim, which builds the stops anew, setting the cargo of a stop it keeps back to the
        // default.
        [Fact]
        public void Apply_KeepsTheCargoSettingsOfTheStopItKeeps()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = BuildDefaultPausedRoute(tree);
            RouteStop kept = route.Stops.Single(s => s.Endpoint.VesselPersistentId == F.DepotAPid);
            string item = kept.DeliveryManifest.Keys.First();
            Assert.True(RouteCargoSettings.SetDelivers(kept, item, isPart: false, deliver: false));

            Assert.True(RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>())).Applied);

            RouteStop stop = Assert.Single(route.Stops);
            Assert.NotSame(kept, stop);
            Assert.False(RouteCargoSettings.Delivers(stop, item, isPart: false));
            Assert.Contains(logLines, l => l.Contains("Trim applied:") && l.Contains("cargoSettingsKept=1"));
        }

        // catches: a trim that forgets the runs a restart dropped, so that the next ships take ids whose docks are in the
        // log already and bring nothing.
        [Fact]
        public void Apply_RunsARestartDropped_CountAsSkipped_NoIdComesBack()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = BuildDefaultPausedRoute(tree);
            route.CompletedCycles = 5;
            route.SkippedCycles = 1;
            route.DroppedRunIds = new List<string> { "cycle-6", "cycle-7" };

            Assert.True(RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>())).Applied);

            Assert.Null(route.DroppedRunIds);
            Assert.Equal(5, route.CompletedCycles);
            Assert.Equal(3, route.SkippedCycles);
            Assert.Equal("cycle-8", RouteOrchestrator.NextCycleId(route));
        }

        // catches (R10): a trim that cannot be undone exactly by trimming back to the
        // Default choice.
        [Fact]
        public void Apply_ThenDefault_RestoresTheDefinition()
        {
            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true);
            Route route = BuildDefaultPausedRoute(tree);
            string before = Serialize(route);

            Assert.True(RouteTrimService.Apply(route, F.EndAt("w-a", "w-b"), Context(tree, new List<RouteEvent>())).Applied);
            Assert.NotEqual(before, Serialize(route));
            Assert.True(RouteTrimService.Apply(route, Default(), Context(tree, new List<RouteEvent>())).Applied);

            Assert.Equal(before, Serialize(route));
            Assert.Null(RouteTrimService.CurrentChoice(route));
        }

        // catches (review finding 4): Apply not copying the end window (or the start)
        // of a trim that names both, so the stored choice would not rebuild the route.
        [Fact]
        public void Apply_StopStartWithEnd_StoresTheWholeChoice()
        {
            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true);
            Route route = BuildDefaultPausedRoute(tree);
            RouteTrimChoice choice = F.EndAt("w-a", "w-b");

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, choice, Context(tree, new List<RouteEvent>()));

            Assert.True(outcome.Applied, outcome.Refusal + " " + outcome.RefusalDetail);
            Assert.Equal(RouteStartKind.Stop, route.StartKind);
            Assert.Equal("w-b", route.StartWindowId);
            Assert.Equal("w-a", route.EndWindowId);
            Assert.Equal(-1.0, route.SpanStartFloorUT);
            Assert.Equal(F.DeliveryDockUT, route.RecordedDockUT);
            RouteTrimChoice current = RouteTrimService.CurrentChoice(route);
            Assert.Equal(RouteStartKind.Stop, current.Start.Kind);
            Assert.Equal("w-b", current.Start.WindowId);
            Assert.Equal("w-a", current.EndWindowId);
        }

        // catches (C3, lock plan R-4): the destination lock reading a trimmed route's dropped
        // stops. The destination is the built route's FIRST kept station stop that is not the
        // start station: the untrimmed Space Center route (stops B, A, C) is timed to B, the
        // route trimmed to start docked at B and end at A to A. (The fixture's depots
        // sit on the Mun's surface; the cell reads them as orbital stations, since the point is
        // which stops the trim keeps.)
        [Fact]
        public void Apply_Trim_DestinationIsTheFirstKeptStationStop()
        {
            RouteBackingMission.RouteDestinationStation Resolve(Route r)
            {
                var orbital = new Route
                {
                    Origin = r.Origin,
                    IsKscOrigin = r.IsKscOrigin,
                    RecordedDockUT = r.RecordedDockUT,
                    Stops = r.Stops.Select(st =>
                    {
                        RouteEndpoint e = st.Endpoint;
                        e.IsSurface = false;
                        return new RouteStop { Endpoint = e, RecordedDockUT = st.RecordedDockUT };
                    }).ToList(),
                };
                return RouteBackingMission.ResolveDestinationStation(orbital);
            }

            RecordingTree tree = F.BuildKscShuttleTree(thirdStop: true);
            Route route = BuildDefaultPausedRoute(tree);
            Assert.False(RouteBackingMission.ResolveDestinationStation(route).Found, "a surface depot is no station");
            RouteBackingMission.RouteDestinationStation before = Resolve(route);
            Assert.True(before.Found);
            Assert.Equal(0, before.StopIndex);
            Assert.Equal(F.DepotBPid, before.StationPid);
            Assert.Equal(1000.0, before.DockUT);

            RouteTrimApplyOutcome trim = RouteTrimService.Apply(
                route, F.EndAt("w-a", "w-b"), Context(tree, new List<RouteEvent>()));
            Assert.True(trim.Applied, trim.Refusal + " " + trim.RefusalDetail);
            RouteBackingMission.RouteDestinationStation after = Resolve(route);
            Assert.True(after.Found);
            Assert.Equal(F.DepotAPid, after.StationPid);
            Assert.Equal(F.DeliveryDockUT, after.DockUT);
        }

        // catches: each standing refusal, in the gate order, leaving the route untouched.
        [Fact]
        public void Apply_Refusals_LeaveTheRouteUntouched()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            var cases = new List<(string token, Action<Route, RouteTrimApplyContext> arrange, RouteTrimChoice choice)>
            {
                (RouteTrimRefusals.RouteNotPaused, (r, c) => r.Status = RouteStatus.Active, null),
                (RouteTrimRefusals.RouteNotPaused, (r, c) => r.SendOnceArmed = true, null),
                (RouteTrimRefusals.RouteNotPaused, (r, c) => r.PauseAfterCurrentCycle = true, null),
                (RouteTrimRefusals.RunInFlight, (r, c) => r.PendingDeliveryUT = 2400.0, null),
                (RouteTrimRefusals.RouteDormant, (r, c) => c.IsDormant = true, null),
                (RouteTrimRefusals.SourceMissing, (r, c) => c.Tree = null, null),
                (RouteTrimRefusals.SourceMissing, (r, c) => c.SourceState = "changed", null),
                (RouteTrimRefusals.NotEligible, (r, c) => { },
                    new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } }),
                (RouteTrimRefusals.BreaksLink, (r, c) => r.LinkedRouteId = "partner", null),
            };
            foreach (var tc in cases)
            {
                Route route = BuildDefaultPausedRoute(tree);
                var emitted = new List<RouteEvent>();
                RouteTrimApplyContext ctx = Context(tree, emitted);
                tc.arrange(route, ctx);
                string before = Serialize(route);

                RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, tc.choice ?? F.StopAt("w-b"), ctx);

                Assert.False(outcome.Applied, tc.token);
                Assert.Equal(tc.token, outcome.Refusal);
                Assert.Equal(before, Serialize(route));
                Assert.Empty(emitted);
            }
            Assert.Equal(RouteTrimRefusals.RouteMissing,
                RouteTrimService.Apply(null, Default(), Context(tree)).Refusal);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim refused:")
                && l.Contains("reason=" + RouteTrimRefusals.BreaksLink));
        }

        // catches: adoptions of an endpoint the trimmed route still visits dropped, or
        // one it no longer visits kept.
        [Fact]
        public void Apply_KeepsAdoptionsOfEndpointsThatRemain_DropsTheRest()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = BuildDefaultPausedRoute(tree);
            route.AdoptedEndpointParts = new List<RouteEndpointAdoptedParts>
            {
                new RouteEndpointAdoptedParts { EndpointVesselPersistentId = F.DepotBPid },
                new RouteEndpointAdoptedParts { EndpointVesselPersistentId = F.DepotAPid },
                new RouteEndpointAdoptedParts { EndpointVesselPersistentId = 4242 }
            };

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>()));

            Assert.True(outcome.Applied);
            Assert.Equal(2, outcome.AdoptionsKept);
            Assert.Equal(1, outcome.AdoptionsDropped);
            Assert.DoesNotContain(route.AdoptedEndpointParts, a => a.EndpointVesselPersistentId == 4242u);
        }

        // catches: a history row written with no live UT (a bogus timeline position).
        [Fact]
        public void Apply_NoLiveUT_SkipsTheHistoryRowWithAWarning()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = BuildDefaultPausedRoute(tree);
            var emitted = new List<RouteEvent>();
            RouteTrimApplyContext ctx = Context(tree, emitted);
            ctx.CurrentUT = 0.0;

            Assert.True(RouteTrimService.Apply(route, F.StopAt("w-b"), ctx).Applied);
            Assert.Empty(emitted);
            Assert.Contains(logLines, l => l.Contains("[WARN]") && l.Contains("Trimmed event SKIPPED"));
        }

        // -----------------------------------------------------------------
        // Field classification gate
        // -----------------------------------------------------------------

        // The table lives here, beside the gate, because only the gate reads it: Apply's
        // CopyDefinition / ResetCaches are what it checks.
        /// <summary>How a <see cref="Route"/> field behaves under a trim (plan 2.1).</summary>
        internal enum RouteTrimFieldClass
        {
            /// <summary>Not classified: the gate test reds until it is.</summary>
            Unclassified = 0,

            /// <summary>Copied from the freshly built scratch route (the definition, and the
            /// clock fields, which come out as a freshly created Paused route's).</summary>
            Definition = 1,

            /// <summary>Kept: who the route is (id, name, cadence N, priority, link, created UT).</summary>
            Identity = 2,

            /// <summary>Kept: what the route has done (status, counters, holds, adoption).</summary>
            Runtime = 3,

            /// <summary>Not saved; reset so the next read rebuilds it from the new definition.</summary>
            Cache = 4,

            /// <summary>Reset to its no-hold default: the last hold names the old definition's
            /// endpoints, and the next tick records a hold of the new one.</summary>
            ClearedHold = 5
        }

        /// <summary>
        /// Every <see cref="Route"/> field and property by name, as a trim treats it. A name
        /// this switch does not list is <see cref="RouteTrimFieldClass.Unclassified"/>, which
        /// the classification gate below reds on, so a field added later cannot be silently
        /// left stale by a trim.
        /// </summary>
        private static RouteTrimFieldClass ClassifyRouteMember(string name)
        {
            switch (name)
            {
                case nameof(Route.RecordingIds):
                case nameof(Route.SourceRefs):
                case nameof(Route.Origin):
                case nameof(Route.Stops):
                case nameof(Route.IsKscOrigin):
                case nameof(Route.OriginSiteName):
                case nameof(Route.IsHarvestOrigin):
                case nameof(Route.HarvestCaps):
                case nameof(Route.CostManifest):
                case nameof(Route.InventoryCostManifest):
                case nameof(Route.TransitDuration):
                case nameof(Route.RunLengthSeconds):
                case nameof(Route.HasCutRun):
                case nameof(Route.RunSeconds):
                case nameof(Route.DispatchInterval):
                case nameof(Route.DispatchWindowEpochUT):
                case nameof(Route.DispatchWindowPeriod):
                case nameof(Route.NextDispatchUT):
                case nameof(Route.CurrentCycleStartUT):
                case nameof(Route.NextEligibilityCheckUT):
                case nameof(Route.CurrentSegmentIndex):
                case nameof(Route.PendingDeliveryUT):
                case nameof(Route.PendingStopIndex):
                case nameof(Route.FlyingRunId):
                case nameof(Route.BackingMissionTreeId):
                case nameof(Route.ExcludedIntervalKeys):
                case nameof(Route.RecordedDockUT):
                case nameof(Route.RecordedOriginUndockUT):
                case nameof(Route.SpanStartFloorUT):
                case nameof(Route.StartKind):
                case nameof(Route.StartWindowId):
                case nameof(Route.EndWindowId):
                case nameof(Route.DockMemberRecordingId):
                case nameof(Route.LoopAnchorUT):
                case nameof(Route.LastObservedLoopCycleIndex):
                case nameof(Route.WindowAnchorCycleIndex):
                case nameof(Route.ReaimWindowBasisEngaged):
                case nameof(Route.CursorSeedPending):
                case nameof(Route.CursorSeedFromUT):
                case nameof(Route.LaunchesCheckedUT):
                case nameof(Route.HeldLaunches):
                case nameof(Route.LaunchesAtHome):
                case nameof(Route.LaunchesHomeToTell):
                case nameof(Route.NextLaunchUT):
                case nameof(Route.NextLaunchWaitSeconds):
                case nameof(Route.NextLaunchHeld):
                case nameof(Route.BackingCadenceSeconds):
                case nameof(Route.BackingPhaseAnchorUT):
                case nameof(Route.BackingLaunches):
                case nameof(Route.CountedLaunch):
                case nameof(Route.CountedLaunchUT):
                case nameof(Route.CountedDock):
                case nameof(Route.CountedUntilUT):
                case nameof(Route.TrueWindowsFromUT):
                case nameof(Route.LoopRules107FromUT):
                case nameof(Route.ShipsFromUT):
                case nameof(Route.OpenRuns):
                case nameof(Route.DroppedRunIds):
                case nameof(Route.HasBackingClock):
                case nameof(Route.HasCountedLaunch):
                case nameof(Route.RunsTodaysTiming):
                case nameof(Route.CountsTodaysLaunches):
                case nameof(Route.LadderBaseCycle):
                case nameof(Route.LadderBaseUT):
                case nameof(Route.LadderBaseRung):
                case nameof(Route.LadderBaseLaps):
                case nameof(Route.LadderBaseCoastLapSeconds):
                case nameof(Route.LadderBaseWaits):
                case nameof(Route.LadderBaseCircling):
                case nameof(Route.LadderNextCycle):
                case nameof(Route.LadderNextUT):
                case nameof(Route.LadderNextRung):
                case nameof(Route.LadderNextLaps):
                case nameof(Route.LadderNextCoastLapSeconds):
                case nameof(Route.LadderNextWaits):
                case nameof(Route.LastUsedUndockUT):
                case nameof(Route.LadderNextCircling):
                case nameof(Route.HasLadderBase):
                case nameof(Route.CountsLaunchChain):
                case nameof(Route.ForgotLaunchChain):
                case nameof(Route.HasLadderNext):
                case nameof(Route.IsLoopRoute):
                    return RouteTrimFieldClass.Definition;
                case nameof(Route.Id):
                case nameof(Route.Name):
                case nameof(Route.CadenceMultiplier):
                case nameof(Route.DispatchPriority):
                case nameof(Route.LinkedRouteId):
                case nameof(Route.CreatedUT):
                    return RouteTrimFieldClass.Identity;
                case nameof(Route.Status):
                case nameof(Route.PreMissingStatus):
                case nameof(Route.PauseAfterCurrentCycle):
                case nameof(Route.SendOnceArmed):
                case nameof(Route.CompletedCycles):
                case nameof(Route.SkippedCycles):
                case nameof(Route.LastConsumedPartnerCycle):
                case nameof(Route.LastPartialDeliverySummary):
                case nameof(Route.LastPartialDeliveryUT):
                case nameof(Route.LastPartialDeliveryCycleId):
                case nameof(Route.AdoptedEndpointParts):
                case nameof(Route.OldLaunchCapChecked):
                case nameof(Route.RunsWhenBack):
                    return RouteTrimFieldClass.Runtime;
                case nameof(Route.LastHoldKind):
                case nameof(Route.LastHoldDetail):
                case nameof(Route.LastHoldShortfall):
                case nameof(Route.LastHoldUT):
                    return RouteTrimFieldClass.ClearedHold;
                case nameof(Route.AutoExcludedNewIntervalKeys):
                case nameof(Route.AutoExcludeTopologySignature):
                case nameof(Route.IntermediateStopRenderCache):
                case nameof(Route.IntermediateStopRenderSignature):
                case nameof(Route.StayCutPlan):
                case nameof(Route.StayCutPlanSignature):
                case nameof(Route.StayCutPlanMissingBody):
                case nameof(Route.StayLoopCuts):
                case nameof(Route.StaySwitch):
                case nameof(Route.CachedLoopUnit):
                case nameof(Route.LoopUnitBuilderSignature):
                case nameof(Route.LoopUnitTopologySignature):
                case nameof(Route.LoopUnitStationReadingsEpoch):
                case nameof(Route.LoopUnitInputsInPlace):
                case nameof(Route.BaseReadings):
                case nameof(Route.PendingCirclingFuel):
                case nameof(Route.PendingRoomClaims):
                case nameof(Route.JudgesLaunch):
                    return RouteTrimFieldClass.Cache;
                default:
                    return RouteTrimFieldClass.Unclassified;
            }
        }

        /// <summary>
        /// Every <see cref="RouteStop"/> field: all Definition, because a trim replaces the
        /// stop list with the scratch route's (whose fire cursors are a fresh route's -1).
        /// </summary>
        private static RouteTrimFieldClass ClassifyRouteStopMember(string name)
        {
            switch (name)
            {
                case nameof(RouteStop.Endpoint):
                case nameof(RouteStop.ConnectionKind):
                case nameof(RouteStop.DeliveryManifest):
                case nameof(RouteStop.InventoryDeliveryManifest):
                case nameof(RouteStop.PickupManifest):
                case nameof(RouteStop.InventoryPickupManifest):
                case nameof(RouteStop.SegmentIndexBefore):
                case nameof(RouteStop.DeliveryOffsetSeconds):
                case nameof(RouteStop.RecordedDockUT):
                case nameof(RouteStop.LastFiredCycleIndex):
                case nameof(RouteStop.CargoSettings): // carried over from the stop it was
                    return RouteTrimFieldClass.Definition;
                default:
                    return RouteTrimFieldClass.Unclassified;
            }
        }

        private static IEnumerable<MemberInfo> RouteMembers(Type type)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            foreach (FieldInfo f in type.GetFields(flags))
                if (!f.Name.Contains("k__BackingField"))
                    yield return f;
            foreach (PropertyInfo p in type.GetProperties(flags))
                yield return p;
        }

        private static object Read(MemberInfo m, object target)
        {
            return m is FieldInfo f ? f.GetValue(target) : ((PropertyInfo)m).GetValue(target, null);
        }

        // catches: a Route or RouteStop field added later that no trim rule covers, so a
        // trim silently leaves it stale.
        [Fact]
        public void Classification_EveryRouteAndStopMemberIsClassified()
        {
            var unclassified = RouteMembers(typeof(Route))
                .Where(m => ClassifyRouteMember(m.Name) == RouteTrimFieldClass.Unclassified)
                .Select(m => "Route." + m.Name)
                .Concat(RouteMembers(typeof(RouteStop))
                    .Where(m => ClassifyRouteStopMember(m.Name) == RouteTrimFieldClass.Unclassified)
                    .Select(m => "RouteStop." + m.Name))
                .ToList();
            Assert.True(unclassified.Count == 0, "unclassified: " + string.Join(", ", unclassified));
            Assert.Equal(RouteTrimFieldClass.Unclassified, ClassifyRouteMember("NoSuchField"));
        }

        // catches: Apply copying a field the classification calls Identity or Runtime,
        // missing a Definition field, or leaving a Cache field set.
        [Fact]
        public void Classification_ApplyHonoursEveryClass()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = BuildDefaultPausedRoute(tree);
            route.CachedLoopUnit = null;
            route.AutoExcludeTopologySignature = "sig";
            route.LoopUnitBuilderSignature = "builder";
            route.StayCutPlan = new RouteStayCutPlan();
            route.StayCutPlanSignature = "plan";
            route.StayCutPlanMissingBody = "Kerbin";
            route.StayLoopCuts = new List<GhostPlaybackLogic.LoopCut>();
            route.StaySwitch = new RouteStaySwitchState();
            route.BaseReadings = new RouteBaseReadings();
            route.Name = "Kept";
            route.DispatchPriority = 7;
            route.RecordHold(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo, "Ore", 12.5, 4000.0);
            // A station ladder base counts the old cursors: the trim takes the scratch's (none).
            route.LadderBaseCycle = 7; route.LadderBaseUT = 3000.0; route.LadderBaseRung = 1;
            route.LadderNextCycle = 8; route.LadderNextUT = 5000.0; route.LadderNextRung = 4;
            Assert.True(route.HasLadderBase);
            var before = new Dictionary<string, object>();
            foreach (MemberInfo m in RouteMembers(typeof(Route)))
                before[m.Name] = Read(m, route);

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>()));
            Assert.True(outcome.Applied);
            Route scratch = outcome.Preview.Scratch;
            Assert.False(route.HasLadderBase);
            Assert.False(route.HasLadderNext);

            foreach (MemberInfo m in RouteMembers(typeof(Route)))
            {
                object now = Read(m, route);
                switch (ClassifyRouteMember(m.Name))
                {
                    case RouteTrimFieldClass.Definition:
                        Assert.True(Equals(Read(m, scratch), now), "definition not copied: " + m.Name);
                        break;
                    case RouteTrimFieldClass.Identity:
                        Assert.True(Equals(before[m.Name], now), "identity changed: " + m.Name);
                        break;
                    case RouteTrimFieldClass.Runtime:
                        if (m.Name != nameof(Route.AdoptedEndpointParts))
                            Assert.True(Equals(before[m.Name], now), "runtime changed: " + m.Name);
                        break;
                    case RouteTrimFieldClass.Cache:
                        Type t = m is FieldInfo fi ? fi.FieldType : ((PropertyInfo)m).PropertyType;
                        object empty = t.IsValueType ? Activator.CreateInstance(t) : null;
                        // The stay switch at the end of the trim may have built it again already.
                        Assert.True(Equals(empty, now) || !Equals(before[m.Name], now), "cache not reset: " + m.Name);
                        break;
                    case RouteTrimFieldClass.ClearedHold:
                        Assert.False(Equals(before[m.Name], now), "hold not set before the trim: " + m.Name);
                        Assert.True(Equals(Read(m, new Route()), now), "hold not cleared: " + m.Name);
                        break;
                }
            }
        }

        // catches (todo ROUTES-FINISH-1-0-6 T4.1c, review D-4): a trim keeping the last
        // hold, so the Logistics window showed a hold naming a depot the trimmed route no
        // longer visits until the next tick; a refused trim must keep it.
        [Fact]
        public void Apply_ClearsTheLastHold_ARefusalKeepsIt()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            Route route = BuildDefaultPausedRoute(tree);
            route.RecordHold(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo, "Ore", 12.5, 4000.0);

            RouteTrimApplyOutcome refused = RouteTrimService.Apply(route, F.StopAt("w-none"),
                Context(tree, new List<RouteEvent>()));
            Assert.False(refused.Applied);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo, route.LastHoldKind);
            Assert.Equal("Ore", route.LastHoldDetail);

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, F.StopAt("w-b"),
                Context(tree, new List<RouteEvent>()));

            Assert.True(outcome.Applied, outcome.Refusal + " " + outcome.RefusalDetail);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, route.LastHoldKind);
            Assert.Null(route.LastHoldDetail);
            Assert.Equal(0.0, route.LastHoldShortfall);
            Assert.Equal(-1.0, route.LastHoldUT);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("hold cleared reason=trim-applied"));
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim applied:")
                && l.Contains("holdCleared=OriginLacksCargo:Ore"));
        }

        // -----------------------------------------------------------------
        // Creation with a choice
        // -----------------------------------------------------------------

        // catches: a route created trimmed differing from one created whole and trimmed
        // after, or a refused trim at create storing a route.
        [Fact]
        public void Create_WithChoice_EqualsCreateThenTrim()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            var candidate = new RouteCandidate { Tree = tree, Analysis = DefaultAnalysis(tree) };

            RouteCreationService.RouteCreateOutcome trimmed = RouteCreationService.CreatePausedFromCandidate(
                candidate, "A", 1000.0, Game.Modes.SANDBOX, 100.0, F.StopAt("w-b"));
            RouteCreationService.RouteCreateOutcome whole = RouteCreationService.CreatePausedFromCandidate(
                candidate, "B", 1000.0, Game.Modes.SANDBOX, 100.0);
            Assert.Null(trimmed.RejectReason);
            Assert.Null(whole.RejectReason);
            Assert.True(RouteTrimService.Apply(whole.Route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>())).Applied);

            foreach (MemberInfo m in RouteMembers(typeof(Route)))
            {
                if (ClassifyRouteMember(m.Name) != RouteTrimFieldClass.Definition)
                    continue;
                if (m.Name == nameof(Route.RecordingIds) || m.Name == nameof(Route.SourceRefs)
                    || m.Name == nameof(Route.Origin) || m.Name == nameof(Route.Stops)
                    || m.Name == nameof(Route.CostManifest) || m.Name == nameof(Route.InventoryCostManifest)
                    || m.Name == nameof(Route.HarvestCaps) || m.Name == nameof(Route.ExcludedIntervalKeys))
                    continue; // reference-typed: compared through the codec below
                Assert.True(Equals(Read(m, trimmed.Route), Read(m, whole.Route)), "differs: " + m.Name);
            }
            Assert.Equal(Serialize(StripIdentity(trimmed.Route)), Serialize(StripIdentity(whole.Route)));

            RouteCreationService.RouteCreateOutcome refused = RouteCreationService.CreatePausedFromCandidate(
                candidate, "C", 1000.0, Game.Modes.SANDBOX, 100.0,
                new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } });
            Assert.Null(refused.Route);
            Assert.Equal(RouteTrimRefusals.NotEligible, refused.RejectReason);
            Assert.Equal(RouteAnalysisEngine.TrimRefusal.NoContributingHarvest, refused.TrimRefusalDetail);
            Assert.Equal(2, RouteStore.CommittedRoutes.Count);
        }

        private static Route StripIdentity(Route route)
        {
            route.Id = "x";
            route.Name = "x";
            route.CreatedUT = 0.0;
            return route;
        }

        // catches: the trimmed create interval not keeping the N the untrimmed span gave.
        [Fact]
        public void TrimmedInterval_KeepsTheDefaultN()
        {
            RecordingTree tree = F.BuildKscShuttleTree();
            RouteAnalysisResult def = DefaultAnalysis(tree);
            RouteAnalysisResult stop = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, F.StopAt("w-b"));
            double defaultSpan = RouteAnalysisEngine.ResolveRunSpanSeconds(def, tree);
            double stopSpan = RouteAnalysisEngine.ResolveRunSpanSeconds(stop, tree);

            Assert.Equal(F.DeliveryDockUT, defaultSpan, 6);
            Assert.Equal(F.DeliveryDockUT - F.StartUndockUT, stopSpan, 6);
            Assert.Equal(stopSpan, RouteCreationService.TrimmedInterval(def, stop, tree, 1000.0), 6);
            Assert.Equal(2 * stopSpan, RouteCreationService.TrimmedInterval(def, stop, tree, 2 * defaultSpan), 6);
            Assert.True(double.IsNaN(RouteAnalysisEngine.ResolveRunSpanSeconds(null, tree)));
        }

        // -----------------------------------------------------------------
        // Refusal sentences, history row, run-in-flight
        // -----------------------------------------------------------------

        // catches: a refusal token the window would show as the generic sentence.
        [Fact]
        public void Sentence_EveryTokenHasItsOwnSentence()
        {
            var tokens = new List<string>();
            foreach (Type t in new[] { typeof(RouteTrimRefusals), typeof(RouteAnalysisEngine.TrimRefusal) })
                foreach (FieldInfo f in t.GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
                    if (f.IsLiteral && f.FieldType == typeof(string) && f.Name != nameof(RouteTrimRefusals.UnknownSentence))
                        tokens.Add((string)f.GetRawConstantValue());
            Assert.True(tokens.Count >= 28, "token count " + tokens.Count);
            var generic = tokens.Where(tok => RouteTrimRefusals.Sentence(tok) == RouteTrimRefusals.UnknownSentence
                                              && tok != RouteTrimRefusals.NotEligible).ToList();
            Assert.True(generic.Count == 0, "generic: " + string.Join(", ", generic));
            Assert.Equal(RouteTrimRefusals.UnknownSentence, RouteTrimRefusals.Sentence("no-such-token"));
        }

        // catches: the Trimmed history row reading wrong, or a trimmed event not
        // surviving a save.
        [Fact]
        public void TrimmedRow_LabelAndCodecRoundTrip()
        {
            Assert.Equal("Trimmed: now runs from Depot B to Depot A", RouteHistoryBuilder.TrimmedLabel("Depot B", "Depot A"));
            Assert.Equal("Trimmed", RouteHistoryBuilder.TrimmedLabel(null, ""));
            Assert.Contains("Depot A", RouteHistoryBuilder.TrimmedLabel(null, "Depot A"));

            var e = new RouteEvent
            {
                Type = RouteEventType.RouteTrimmed,
                UT = 123.5,
                RouteId = "r1",
                RouteStopIndex = -1,
                RouteEndpointReason = "start=Stop:w-b",
                RouteTrimFrom = "Depot B",
                RouteTrimTo = "Depot A"
            };
            var parent = new ConfigNode("ROUTE_EVENT_LOG");
            e.SerializeInto(parent);
            RouteEvent back = RouteEvent.DeserializeFrom(parent.nodes[0], out string reason);
            Assert.NotNull(back);
            Assert.Null(reason);
            Assert.Equal(RouteEventType.RouteTrimmed, back.Type);
            Assert.Equal("Depot B", back.RouteTrimFrom);
            Assert.Equal("Depot A", back.RouteTrimTo);
        }

        // catches: the trim gate reading another run-under-way rule than Send and the
        // window's Add docked modules button.
        [Fact]
        public void IsRunUnderWay_PendingDeliveryOrInTransit()
        {
            Assert.False(RouteOrchestrator.IsRunUnderWay(null));
            Assert.False(RouteOrchestrator.IsRunUnderWay(new Route { Status = RouteStatus.Paused }));
            Assert.True(RouteOrchestrator.IsRunUnderWay(new Route { Status = RouteStatus.InTransit }));
            Assert.True(RouteOrchestrator.IsRunUnderWay(new Route { Status = RouteStatus.Paused, PendingDeliveryUT = 10.0 }));
        }

        // -----------------------------------------------------------------
        // Seam helpers
        // -----------------------------------------------------------------

        // catches: the trim args parsing too much or too little.
        [Theory]
        [InlineData("default", null, true, true, 0, 0, 0)]
        [InlineData("mining", null, true, true, 2, 0, 0)]
        [InlineData("stop:2", "3", true, true, 1, 2, 3)]
        [InlineData(null, "2", false, true, 0, 0, 2)]
        [InlineData(null, null, true, false, 0, 0, 0)]
        [InlineData("stop:0", null, true, false, 0, 0, 0)]
        [InlineData("stop:x", null, true, false, 0, 0, 0)]
        [InlineData("stop:-1", null, true, false, 0, 0, 0)]
        [InlineData("Default", null, true, false, 0, 0, 0)]
        [InlineData("default", "0", true, false, 0, 0, 0)]
        [InlineData("default", "1.5", true, false, 0, 0, 0)]
        public void Seam_TryParseTrimArgs(string start, string end, bool required, bool ok,
            int kind, int startNumber, int endNumber)
        {
            bool parsed = TestCommandRouteCommand.TryParseTrimArgs(start, end, required,
                out TestCommandRouteCommand.RouteTrimArgs args);
            Assert.Equal(ok, parsed);
            if (!ok)
                return;
            Assert.Equal((RouteStartKind)kind, args.StartKind);
            Assert.Equal(startNumber, args.StartNumber);
            Assert.Equal(endNumber, args.EndNumber);
            Assert.Equal(start != null || end != null, args.Any);
        }

        // catches: window numbers resolved off by one, past the last window accepted,
        // or an end at the last window kept as a trim.
        [Fact]
        public void Seam_ResolveAndFormatTheChoice()
        {
            var ids = new List<string> { "w-b", "w-a", "w-c" };
            Assert.True(TestCommandRouteCommand.TryParseTrimArgs("stop:1", "2", true, out var args));
            Assert.True(TestCommandRouteCommand.TryResolveTrimChoice(args, ids, out RouteTrimChoice choice));
            Assert.Equal(RouteStartKind.Stop, choice.Start.Kind);
            Assert.Equal("w-b", choice.Start.WindowId);
            Assert.Equal("w-a", choice.EndWindowId);
            Assert.Equal("stop:1", TestCommandRouteCommand.FormatStartArg(choice, ids));
            Assert.Equal(2, TestCommandRouteCommand.EndNumberOf(choice, ids));

            Assert.True(TestCommandRouteCommand.TryParseTrimArgs("default", "3", true, out args));
            Assert.True(TestCommandRouteCommand.TryResolveTrimChoice(args, ids, out choice));
            Assert.True(RouteTrimChoice.IsDefaultChoice(choice));
            Assert.Equal("default", TestCommandRouteCommand.FormatStartArg(choice, ids));
            Assert.Equal(3, TestCommandRouteCommand.EndNumberOf(choice, ids));
            Assert.Equal("default", TestCommandRouteCommand.FormatStartArg(null, ids));

            Assert.True(TestCommandRouteCommand.TryParseTrimArgs("stop:4", null, true, out args));
            Assert.False(TestCommandRouteCommand.TryResolveTrimChoice(args, ids, out _));
            Assert.True(TestCommandRouteCommand.TryParseTrimArgs("default", "4", true, out args));
            Assert.False(TestCommandRouteCommand.TryResolveTrimChoice(args, ids, out _));
            Assert.True(TestCommandRouteCommand.TryParseTrimArgs("mining", null, true, out args));
            Assert.True(TestCommandRouteCommand.TryResolveTrimChoice(args, ids, out choice));
            Assert.Equal("mining", TestCommandRouteCommand.FormatStartArg(choice, ids));
        }

        // catches: the refusal msg losing its token or detail, the sections payload
        // keys drifting, or the actions not dispatched as route operations.
        [Fact]
        public void Seam_MsgPayloadAndActions()
        {
            Assert.Equal("trim-not-eligible no-later-window",
                TestCommandRouteCommand.TrimRefusedMsg(RouteTrimRefusals.NotEligible, "no-later-window"));
            Assert.Equal("trim-breaks-link", TestCommandRouteCommand.TrimRefusedMsg(RouteTrimRefusals.BreaksLink, null));
            Assert.Equal("trim-not-eligible", TestCommandRouteCommand.TrimRefusedMsg(null, null));

            List<KeyValuePair<string, string>> body = TestCommandRouteCommand.BuildSectionsPayloadBody(
                Sections(F.BuildKscShuttleTree()).Rows);
            Assert.Equal(24, body.Count);
            Assert.Equal(new KeyValuePair<string, string>("section0", "LaunchLeg"), body[0]);
            Assert.Equal(new KeyValuePair<string, string>("section0window", "1"), body[1]);
            Assert.Contains(new KeyValuePair<string, string>("section1ticked", "false"), body);
            Assert.Contains(new KeyValuePair<string, string>("section3", "Tail"), body);
            Assert.Contains(new KeyValuePair<string, string>("section3window", "-"), body);
            Assert.Contains(new KeyValuePair<string, string>("section3ticked", "false"), body);
            Assert.Contains(new KeyValuePair<string, string>("section2canStart", "true"), body);
            Assert.Empty(TestCommandRouteCommand.BuildSectionsPayloadBody(null));

            Assert.Contains("trim", TestCommandRouteCommand.KnownActions);
            Assert.Contains("sections", TestCommandRouteCommand.KnownActions);
            Assert.True(TestCommandRouteCommand.IsRouteOperation("trim"));
            Assert.True(TestCommandRouteCommand.IsRouteOperation("sections"));
        }
    }
}
