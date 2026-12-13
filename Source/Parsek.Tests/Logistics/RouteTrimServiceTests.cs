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

        // catches: the rows of a KSC tree missing the launch leg, a docked row, the
        // flight between the stops or the tail, or an untrimmed route not ticked whole.
        [Fact]
        public void Sections_KscShuttle_RowsWindowsAndTicks()
        {
            RouteTrimSectionSet set = Sections(F.BuildKscShuttleTree());

            Assert.Null(set.Refusal);
            Assert.Equal(new[] { "w-b", "w-a" }, set.CargoWindowIds);
            Assert.Equal(new[]
            {
                RouteTrimSectionKind.LaunchLeg, RouteTrimSectionKind.DockedStop,
                RouteTrimSectionKind.Flight, RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Tail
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

            RouteTrimSection tail = set.Rows[4];
            Assert.True(tail.AlwaysExcluded);
            Assert.Equal(3000.0, tail.StartUT);
            Assert.Equal(600.0, tail.DurationSeconds);

            Assert.Equal(new[] { true, true, true, true, false }, RouteTrimService.TicksOf(set.Rows));
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Trim sections:")
                && l.Contains("rows=5") && l.Contains("cargoWindows=2"));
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
            Assert.Equal(40.0, set.Rows[1].Load["Ore"], 6);
            Assert.Equal(30.0, set.Rows[3].Delivery["Ore"], 6);
            Assert.Equal(50.0, set.Rows[3].Delivery["LiquidFuel"], 6);
        }

        // catches: a delivery-only stop offered as a start, or the middle stop of a
        // three-stop run not offered as an end.
        [Fact]
        public void Sections_ThreeStops_DeliveryStopCannotStart_MiddleStopCanEnd()
        {
            RouteTrimSectionSet set = Sections(F.BuildKscShuttleTree(thirdStop: true));

            Assert.Equal(new[] { "w-b", "w-a", "w-c" }, set.CargoWindowIds);
            Assert.Equal(7, set.Rows.Count);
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
            Assert.Equal(new[] { false, false, true, true, false, false, false },
                RouteTrimService.TicksOf(Sections(tree, current).Rows));
        }

        // catches: the ticks not following a stored trim (start and end).
        [Fact]
        public void Sections_TicksFollowTheCurrentTrim()
        {
            Assert.Equal(new[] { false, false, true, true, false },
                RouteTrimService.TicksOf(Sections(F.BuildKscShuttleTree(), F.StopAt("w-b")).Rows));
            Assert.Equal(new[] { true, true, true, true, false, false, false },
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
                RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Flight,
                RouteTrimSectionKind.DockedStop, RouteTrimSectionKind.Tail
            }, Kinds(set));
            Assert.True(set.Rows[0].IsDefaultOrigin);
            Assert.True(set.Rows[0].AlwaysExcluded);
            Assert.True(set.Rows[1].IsDefaultOrigin);
            Assert.True(set.Rows[1].CanStartHere);
            Assert.Equal(new[] { false, true, true, false }, RouteTrimService.TicksOf(set.Rows));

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
            Assert.Empty(RouteTrimService.CargoWindowIds(null));
        }

        // -----------------------------------------------------------------
        // Tick rules
        // -----------------------------------------------------------------

        // catches (R11): a moving row not carrying its docked row, a docked row left
        // ticked after the row before it, or the tail ever ticked.
        [Fact]
        public void NormalizeTicks_MovingRowCarriesItsDockedRow_TailNeverTicked()
        {
            List<RouteTrimSection> rows = Sections(F.BuildKscShuttleTree()).Rows;

            Assert.Equal(new[] { true, true, false, false, false },
                RouteTrimService.NormalizeTicks(rows, new[] { true, true, false, true, true }, 2));
            Assert.Equal(new[] { false, false, true, true, false },
                RouteTrimService.NormalizeTicks(rows, new[] { false, false, true, false, false }, 2));
            Assert.Equal(new[] { false, false, true, false, false },
                RouteTrimService.NormalizeTicks(rows, new[] { false, true, true, false, true }, -1));
            Assert.Equal(new bool[0], RouteTrimService.NormalizeTicks(null, null, 0));
        }

        // catches: a docked row clickable before the row arriving there, or the tail
        // and an always-excluded row clickable at all.
        [Fact]
        public void IsTickable_DockedOnlyAfterItsRow_TailNever()
        {
            List<RouteTrimSection> rows = Sections(F.BuildKscShuttleTree()).Rows;

            Assert.True(RouteTrimService.IsTickable(rows, new[] { false, false, false, false, false }, 0));
            Assert.False(RouteTrimService.IsTickable(rows, new[] { false, false, false, false, false }, 1));
            Assert.True(RouteTrimService.IsTickable(rows, new[] { true, false, false, false, false }, 1));
            Assert.False(RouteTrimService.IsTickable(rows, new[] { true, true, true, true, true }, 4));
            Assert.False(RouteTrimService.IsTickable(rows, null, 9));

            List<RouteTrimSection> midTree = Sections(F.BuildKscShuttleTree(kscRoot: false)).Rows;
            Assert.False(RouteTrimService.IsTickable(midTree, new[] { true, true, true, true }, 0));
        }

        // -----------------------------------------------------------------
        // Ticks to choice
        // -----------------------------------------------------------------

        // catches: every refusal of a selection the window must not apply.
        [Fact]
        public void SelectionToChoice_Refusals()
        {
            List<RouteTrimSection> rows = Sections(F.BuildKscShuttleTree()).Rows;

            Assert.Equal(RouteTrimRefusals.NothingTicked,
                RouteTrimService.SelectionToChoice(rows, new bool[5]).Refusal);
            Assert.Equal(RouteTrimRefusals.Gap,
                RouteTrimService.SelectionToChoice(rows, new[] { true, false, true, true, false }).Refusal);
            Assert.Equal(RouteTrimRefusals.DockedFirst,
                RouteTrimService.SelectionToChoice(rows, new[] { false, true, true, true, false }).Refusal);
            RouteTrimSelection tail = RouteTrimService.SelectionToChoice(rows, new[] { false, false, true, true, true });
            Assert.Equal(RouteTrimRefusals.TailTicked, tail.Refusal);
            Assert.False(tail.Ok);
            Assert.Equal(RouteTrimRefusals.Sentence(RouteTrimRefusals.TailTicked), tail.Sentence);
        }

        // catches: a flight row that cannot start a route accepted as the start.
        [Fact]
        public void SelectionToChoice_FlightThatCannotStart_RefusedWithItsReason()
        {
            List<RouteTrimSection> rows = Sections(F.BuildKscShuttleTree(thirdStop: true)).Rows;
            RouteTrimSelection sel = RouteTrimService.SelectionToChoice(
                rows, new[] { false, false, false, false, true, true, false });

            Assert.False(sel.Ok);
            Assert.Equal(rows[4].StartRefusal, sel.Refusal);
        }

        // catches: the mapping from ticks to start and end (Default, Stop start, end at
        // the middle stop, its docked row ticked or not, and both).
        [Fact]
        public void SelectionToChoice_MapsStartAndEnd()
        {
            List<RouteTrimSection> two = Sections(F.BuildKscShuttleTree()).Rows;
            RouteTrimSelection all = RouteTrimService.SelectionToChoice(two, new[] { true, true, true, true, false });
            Assert.True(all.Ok);
            Assert.True(RouteTrimChoice.IsDefaultChoice(all.Choice));

            RouteTrimSelection depot = RouteTrimService.SelectionToChoice(two, new[] { false, false, true, true, false });
            Assert.Equal(RouteStartKind.Stop, depot.Choice.Start.Kind);
            Assert.Equal("w-b", depot.Choice.Start.WindowId);
            Assert.Null(depot.Choice.EndWindowId);

            List<RouteTrimSection> three = Sections(F.BuildKscShuttleTree(thirdStop: true)).Rows;
            RouteTrimSelection middle = RouteTrimService.SelectionToChoice(
                three, new[] { true, true, true, true, false, false, false });
            Assert.Equal(RouteStartKind.Default, middle.Choice.Start.Kind);
            Assert.Equal("w-a", middle.Choice.EndWindowId);

            RouteTrimSelection middleUndocked = RouteTrimService.SelectionToChoice(
                three, new[] { true, true, true, false, false, false, false });
            Assert.Equal("w-a", middleUndocked.Choice.EndWindowId);

            RouteTrimSelection both = RouteTrimService.SelectionToChoice(
                three, new[] { false, false, true, true, false, false, false });
            Assert.Equal(RouteStartKind.Stop, both.Choice.Start.Kind);
            Assert.Equal("w-b", both.Choice.Start.WindowId);
            Assert.Equal("w-a", both.Choice.EndWindowId);
        }

        // catches: a Mining row not read as the Harvest start, or a run ending on it.
        [Fact]
        public void SelectionToChoice_MiningRow_HarvestStart_NeverAnEnd()
        {
            var rows = new List<RouteTrimSection>
            {
                new RouteTrimSection { Kind = RouteTrimSectionKind.Mining, CanStartHere = true },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Flight, WindowId = "w-x", CanStartHere = true },
                new RouteTrimSection { Kind = RouteTrimSectionKind.DockedStop, WindowId = "w-x" },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Tail, AlwaysExcluded = true }
            };

            RouteTrimSelection harvest = RouteTrimService.SelectionToChoice(rows, new[] { true, true, true, false });
            Assert.True(harvest.Ok);
            Assert.Equal(RouteStartKind.Harvest, harvest.Choice.Start.Kind);
            Assert.Null(harvest.Choice.EndWindowId);
            Assert.Equal(RouteTrimRefusals.EndsAtMining,
                RouteTrimService.SelectionToChoice(rows, new[] { true, false, false, false }).Refusal);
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
            Cache = 4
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
                case nameof(Route.IsHarvestOrigin):
                case nameof(Route.HarvestCaps):
                case nameof(Route.CostManifest):
                case nameof(Route.InventoryCostManifest):
                case nameof(Route.TransitDuration):
                case nameof(Route.DispatchInterval):
                case nameof(Route.DispatchWindowEpochUT):
                case nameof(Route.DispatchWindowPeriod):
                case nameof(Route.NextDispatchUT):
                case nameof(Route.CurrentCycleStartUT):
                case nameof(Route.NextEligibilityCheckUT):
                case nameof(Route.CurrentSegmentIndex):
                case nameof(Route.PendingDeliveryUT):
                case nameof(Route.PendingStopIndex):
                case nameof(Route.BackingMissionTreeId):
                case nameof(Route.ExcludedIntervalKeys):
                case nameof(Route.CreationTreeRecordingIds):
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
                case nameof(Route.LastHoldKind):
                case nameof(Route.LastHoldDetail):
                case nameof(Route.LastHoldShortfall):
                case nameof(Route.LastHoldUT):
                case nameof(Route.LastPartialDeliverySummary):
                case nameof(Route.LastPartialDeliveryUT):
                case nameof(Route.LastPartialDeliveryCycleId):
                case nameof(Route.AdoptedEndpointParts):
                    return RouteTrimFieldClass.Runtime;
                case nameof(Route.AutoExcludedNewIntervalKeys):
                case nameof(Route.AutoExcludeTopologySignature):
                case nameof(Route.IntermediateStopRenderCache):
                case nameof(Route.IntermediateStopRenderSignature):
                case nameof(Route.CachedLoopUnit):
                case nameof(Route.LoopUnitBuilderSignature):
                case nameof(Route.LoopUnitTopologySignature):
                case nameof(Route.LoopUnitStationReadingsEpoch):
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
            route.Name = "Kept";
            route.DispatchPriority = 7;
            var before = new Dictionary<string, object>();
            foreach (MemberInfo m in RouteMembers(typeof(Route)))
                before[m.Name] = Read(m, route);

            RouteTrimApplyOutcome outcome = RouteTrimService.Apply(route, F.StopAt("w-b"), Context(tree, new List<RouteEvent>()));
            Assert.True(outcome.Applied);
            Route scratch = outcome.Preview.Scratch;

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
                        Assert.True(Equals(empty, now), "cache not reset: " + m.Name);
                        break;
                }
            }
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
                    || m.Name == nameof(Route.HarvestCaps) || m.Name == nameof(Route.ExcludedIntervalKeys)
                    || m.Name == nameof(Route.CreationTreeRecordingIds))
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
            double defaultSpan = RouteBuilder.ResolveRunSpanSeconds(def, tree);
            double stopSpan = RouteBuilder.ResolveRunSpanSeconds(stop, tree);

            Assert.Equal(F.DeliveryDockUT, defaultSpan, 6);
            Assert.Equal(F.DeliveryDockUT - F.StartUndockUT, stopSpan, 6);
            Assert.Equal(stopSpan, RouteCreationService.TrimmedInterval(def, stop, tree, 1000.0), 6);
            Assert.Equal(2 * stopSpan, RouteCreationService.TrimmedInterval(def, stop, tree, 2 * defaultSpan), 6);
            Assert.True(double.IsNaN(RouteBuilder.ResolveRunSpanSeconds(null, tree)));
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
            Assert.Equal(30, body.Count);
            Assert.Equal(new KeyValuePair<string, string>("section0", "LaunchLeg"), body[0]);
            Assert.Equal(new KeyValuePair<string, string>("section0window", "1"), body[1]);
            Assert.Contains(new KeyValuePair<string, string>("section4window", "-"), body);
            Assert.Contains(new KeyValuePair<string, string>("section4ticked", "false"), body);
            Assert.Contains(new KeyValuePair<string, string>("section2canStart", "true"), body);
            Assert.Empty(TestCommandRouteCommand.BuildSectionsPayloadBody(null));

            Assert.Contains("trim", TestCommandRouteCommand.KnownActions);
            Assert.Contains("sections", TestCommandRouteCommand.KnownActions);
            Assert.True(TestCommandRouteCommand.IsRouteOperation("trim"));
            Assert.True(TestCommandRouteCommand.IsRouteOperation("sections"));
        }
    }
}
