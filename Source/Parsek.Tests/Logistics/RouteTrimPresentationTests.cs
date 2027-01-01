using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The Route Trim window's pure presentation (plan-route-loop-start-choice.md 2.7):
    /// titles, row texts and hovers, the tick reasons, the result and warning lines, the
    /// button gates and the detail block's Trim... reason. Unity-free.
    /// </summary>
    public class RouteTrimPresentationTests
    {
        private static RouteEndpoint Ep(uint pid) =>
            new RouteEndpoint { VesselPersistentId = pid, BodyName = "Kerbin" };

        private static string Names(RouteEndpoint e) =>
            e.VesselPersistentId == 1 ? "Depot A" : e.VesselPersistentId == 2 ? "Depot B" : null;

        private static RouteCreationFormatters.RouteOriginIdentity Ksc() =>
            new RouteCreationFormatters.RouteOriginIdentity
            {
                Kind = RouteCreationFormatters.RouteOriginKind.Ksc,
                BodyName = "Kerbin",
                LaunchSiteName = "LaunchPad",
            };

        private static List<RouteTrimSection> FourRows()
        {
            // R15 shape of a load-then-deliver shuttle: launch leg loading at A, docked at
            // A (waiting), the leg from A delivering at B, the tail from B's dock.
            return new List<RouteTrimSection>
            {
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.LaunchLeg, StartUT = 100, DurationSeconds = 3600,
                    WindowId = "w-a", ToEndpoint = Ep(1), CanStartHere = true, Origin = Ksc(),
                    Load = new Dictionary<string, double> { { "LiquidFuel", 154.4 } },
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.DockedStop, StartUT = 3700, DurationSeconds = 600,
                    WindowId = "w-a", ToEndpoint = Ep(1),
                    Load = new Dictionary<string, double> { { "LiquidFuel", 154.4 } },
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Flight, StartUT = 4300, DurationSeconds = 7200,
                    WindowId = "w-b", FromWindowId = "w-a",
                    FromEndpoint = Ep(1), ToEndpoint = Ep(2), CanStartHere = true,
                    Delivery = new Dictionary<string, double> { { "Ore", 200.0 } },
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Tail, StartUT = 11500, DurationSeconds = 60,
                    WindowId = "w-b", FromEndpoint = Ep(2), AlwaysExcluded = true,
                },
            };
        }

        // ------------------------------------------------------------------ title

        [Fact]
        public void Title_NamesTheFormAndTheRoute()
        {
            Assert.Equal("Parsek - Trim Route: Fuel run",
                RouteTrimPresentation.BuildTitle(RouteTrimWindowMode.Trim, "Fuel run"));
            Assert.Equal("Parsek - Create Route: Fuel run",
                RouteTrimPresentation.BuildTitle(RouteTrimWindowMode.Create, "Fuel run"));
            Assert.Equal("Parsek - Trim Route",
                RouteTrimPresentation.BuildTitle(RouteTrimWindowMode.None, null));
        }

        // ------------------------------------------------------------------ rows

        // catches (R15): a row not reading as the leg it is (what it does where it
        // arrives), the docked row or the tail with the old wording.
        [Fact]
        public void SectionLabels_ReadAsTheFlight()
        {
            List<RouteTrimSection> rows = FourRows();
            Assert.Equal("Launch from KSC, load by docking at Depot A", RouteTrimPresentation.SectionLabel(rows[0], Names));
            Assert.Equal("Docked at Depot A", RouteTrimPresentation.SectionLabel(rows[1], Names));
            Assert.Equal("Deliver by docking at Depot B", RouteTrimPresentation.SectionLabel(rows[2], Names));
            Assert.Equal("Docked at Depot B, then undocked", RouteTrimPresentation.SectionLabel(rows[3], Names));
            Assert.Equal(string.Empty, RouteTrimPresentation.SectionLabel(null, Names));
        }

        // catches (R15): any leg label form wrong: deliver / load / both / neither, the
        // grapple wording, the launch, depot and harvest prefixes, a leg arriving at the
        // mining site, the Mining row.
        [Fact]
        public void SectionLabel_EveryLegForm()
        {
            var leg = new RouteTrimSection { Kind = RouteTrimSectionKind.Flight, WindowId = "w", ToEndpoint = Ep(2) };
            Assert.Equal("Dock at Depot B", RouteTrimPresentation.SectionLabel(leg, Names));
            leg.Delivery = new Dictionary<string, double> { { "Ore", 1.0 } };
            Assert.Equal("Deliver by docking at Depot B", RouteTrimPresentation.SectionLabel(leg, Names));
            leg.InventoryLoad = new List<InventoryPayloadItem> { new InventoryPayloadItem { PartName = "evaJetpack", Quantity = 1 } };
            Assert.Equal("Deliver and load by docking at Depot B", RouteTrimPresentation.SectionLabel(leg, Names));
            leg.Delivery = null;
            Assert.Equal("Load by docking at Depot B", RouteTrimPresentation.SectionLabel(leg, Names));
            leg.ConnectionKind = RouteConnectionKind.Grapple;
            Assert.Equal("Load by grappling Depot B", RouteTrimPresentation.SectionLabel(leg, Names));
            leg.InventoryLoad = null;
            Assert.Equal("Grapple Depot B", RouteTrimPresentation.SectionLabel(leg, Names));

            var launch = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.LaunchLeg, WindowId = "w", ToEndpoint = Ep(1), Origin = Ksc(),
                Delivery = new Dictionary<string, double> { { "Ore", 1.0 } },
            };
            Assert.Equal("Launch from KSC, deliver by docking at Depot A", RouteTrimPresentation.SectionLabel(launch, Names));
            launch.Origin = new RouteCreationFormatters.RouteOriginIdentity
            {
                Kind = RouteCreationFormatters.RouteOriginKind.Depot, DepotVesselName = "Fuel Depot",
            };
            Assert.Equal("From Fuel Depot, deliver by docking at Depot A", RouteTrimPresentation.SectionLabel(launch, Names));
            launch.Origin = new RouteCreationFormatters.RouteOriginIdentity
            {
                Kind = RouteCreationFormatters.RouteOriginKind.Harvest,
            };
            Assert.Equal("Mining, then deliver by docking at Depot A", RouteTrimPresentation.SectionLabel(launch, Names));
            launch.Origin = new RouteCreationFormatters.RouteOriginIdentity();
            Assert.Equal("Deliver by docking at Depot A", RouteTrimPresentation.SectionLabel(launch, Names));

            // A leg cut before a Mining row arrives nowhere.
            launch.WindowId = null;
            launch.Origin = Ksc();
            Assert.Equal("Launch from KSC, fly to the mining site", RouteTrimPresentation.SectionLabel(launch, Names));
            launch.Origin = new RouteCreationFormatters.RouteOriginIdentity();
            Assert.Equal("Fly to the mining site", RouteTrimPresentation.SectionLabel(launch, Names));
            var toMine = new RouteTrimSection { Kind = RouteTrimSectionKind.Flight, FromEndpoint = Ep(1) };
            Assert.Equal("Fly to the mining site", RouteTrimPresentation.SectionLabel(toMine, Names));

            var mining = new RouteTrimSection { Kind = RouteTrimSectionKind.Mining, BodyName = "Minmus" };
            Assert.Equal("Load by mining on Minmus", RouteTrimPresentation.SectionLabel(mining, Names));
            mining.BodyName = null;
            Assert.Equal("Load by mining", RouteTrimPresentation.SectionLabel(mining, Names));

            var grappledDock = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.DockedStop, ToEndpoint = Ep(2), ConnectionKind = RouteConnectionKind.Grapple,
            };
            Assert.Equal("Docked at Depot B", RouteTrimPresentation.SectionLabel(grappledDock, Names));
        }

        [Fact]
        public void Cargo_LegsDockedMiningAndTail()
        {
            List<RouteTrimSection> rows = FourRows();
            Assert.Equal("loads 154.4 LiquidFuel", RouteTrimPresentation.CargoText(rows[0], null));
            Assert.Equal(RouteTrimPresentation.DockedCargo, RouteTrimPresentation.CargoText(rows[1], null));
            Assert.Equal("delivers 200.0 Ore", RouteTrimPresentation.CargoText(rows[2], null));
            Assert.Equal(RouteTrimPresentation.TailCargo, RouteTrimPresentation.CargoText(rows[3], null));
            rows[2].Load = new Dictionary<string, double> { { "LiquidFuel", 10.0 } };
            Assert.Equal("loads 10.0 LiquidFuel; delivers 200.0 Ore", RouteTrimPresentation.CargoText(rows[2], null));
            var mining = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.Mining,
                Load = new Dictionary<string, double> { { "Ore", 50.0 } },
            };
            Assert.Equal("makes 50.0 Ore", RouteTrimPresentation.CargoText(mining, null));
            Assert.Equal(string.Empty, RouteTrimPresentation.CargoText(
                new RouteTrimSection { Kind = RouteTrimSectionKind.Flight }, null));
        }

        [Fact]
        public void FormatCargoList_SortsResourcesAndAppendsParts()
        {
            var res = new Dictionary<string, double> { { "Oxidizer", 30.0 }, { "LiquidFuel", 150.0 } };
            Assert.Equal("150.0 LiquidFuel, 30.0 Oxidizer",
                RouteTrimPresentation.FormatCargoList(res, null, null));
            Assert.Equal(string.Empty, RouteTrimPresentation.FormatCargoList(null, null, null));
        }

        // catches (R15): a docked row with a reason that suggests a tick could free it.
        [Fact]
        public void DisabledReasons_DockedAndTailNeverChosen()
        {
            List<RouteTrimSection> rows = FourRows();
            bool[] ticks = { true, false, true, false };
            Assert.Null(RouteTrimPresentation.DisabledReason(rows, ticks, 0));
            Assert.Equal(RouteTrimPresentation.DockedReason, RouteTrimPresentation.DisabledReason(rows, ticks, 1));
            Assert.Null(RouteTrimPresentation.DisabledReason(rows, ticks, 2));
            Assert.Equal(RouteTrimPresentation.TailReason, RouteTrimPresentation.DisabledReason(rows, ticks, 3));
            rows[1].AlwaysExcluded = true;
            rows[1].IsDefaultOrigin = true;
            Assert.Equal(RouteTrimPresentation.DockedReason, RouteTrimPresentation.DisabledReason(rows, ticks, 1));
        }

        // catches (R15): a docked row or the tail drawn with a box, a leg without one,
        // the grey state wrong, or the hovers losing the cargo, the departure or the
        // docked-time rule.
        [Fact]
        public void BuildRows_BoxesGreysAndHovers()
        {
            List<RouteTrimSection> rows = FourRows();
            bool[] ticks = { true, false, true, false };
            List<RouteTrimRowView> views = RouteTrimPresentation.BuildRows(rows, ticks, Names, null,
                ut => "T" + ut.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(4, views.Count);
            Assert.Equal("T100", views[0].Starts);
            Assert.Equal(new[] { true, false, true, false }, views.Select(v => v.HasBox).ToArray());
            Assert.Equal(new[] { true, false, true, false }, views.Select(v => v.Tickable).ToArray());
            Assert.Equal(new[] { false, true, false, true }, views.Select(v => v.Greyed).ToArray());
            Assert.Equal("Launch from KSC, load by docking at Depot A: loads 154.4 LiquidFuel.", views[0].Hover);
            Assert.Equal("Docked at Depot A", views[1].Label);
            Assert.Equal(RouteTrimPresentation.DockedCargo, views[1].Cargo);
            Assert.Equal("Docked at Depot A for 10m 0s. " + RouteTrimPresentation.DockedHoverRule + " "
                + RouteTrimPresentation.DockedHoverStillWaits, views[1].Hover);
            Assert.Equal("Deliver by docking at Depot B: delivers 200.0 Ore. Flight from Depot A to Depot B.",
                views[2].Hover);
            Assert.Equal("Docked at Depot B, then undocked. " + RouteTrimPresentation.TailReason, views[3].Hover);

            // One side unticked: no still-waits note; an unticked leg greys but keeps its box.
            views = RouteTrimPresentation.BuildRows(rows, new[] { true, false, false, false }, Names, null, null);
            Assert.DoesNotContain(RouteTrimPresentation.DockedHoverStillWaits, views[1].Hover);
            Assert.True(views[2].HasBox);
            Assert.True(views[2].Greyed);
            Assert.Empty(RouteTrimPresentation.BuildRows(null, null, null, null, null));
        }

        // catches (R15): the start depot line missing for a stop start, showing for a
        // launch start, or not reading the previewed route's cost (and its fallback).
        [Fact]
        public void BuildRows_StartDepotLine()
        {
            List<RouteTrimSection> rows = FourRows();
            bool[] stopStart = { false, false, true, false };
            var preview = new RouteTrimPreview
            {
                Eligible = true,
                Scratch = new Route
                {
                    CostManifest = new Dictionary<string, double> { { "LiquidFuel", 150.0 } },
                    InventoryCostManifest = new List<InventoryPayloadItem>
                    {
                        new InventoryPayloadItem { PartName = "evaJetpack", Quantity = 3 }
                    },
                },
            };
            List<RouteTrimRowView> views = RouteTrimPresentation.BuildRows(rows, stopStart, Names,
                n => n == "evaJetpack" ? "Jetpack" : null, null, preview);
            Assert.True(RouteTrimPresentation.IsStartDepotRow(rows, stopStart, 1));
            Assert.Equal("Start depot: Depot A", views[1].Label);
            Assert.Equal("gives 150.0 LiquidFuel, Jetpack x3 each run", views[1].Cargo);
            Assert.False(views[1].HasBox);
            Assert.StartsWith("Start depot: Depot A: gives 150.0 LiquidFuel, Jetpack x3 each run. Docked at Depot A for ",
                views[1].Hover);

            // An ineligible preview falls back to what the flight loaded there.
            views = RouteTrimPresentation.BuildRows(rows, stopStart, Names, null, null,
                new RouteTrimPreview { Eligible = false });
            Assert.Equal("Start depot: Depot A", views[1].Label);
            Assert.Equal("loads 154.4 LiquidFuel", views[1].Cargo);
            views = RouteTrimPresentation.BuildRows(rows, stopStart, Names, null, null);
            Assert.Equal("loads 154.4 LiquidFuel", views[1].Cargo);

            // A launch start keeps the plain docked line.
            views = RouteTrimPresentation.BuildRows(rows, new[] { true, false, true, false }, Names, null, null, preview);
            Assert.Equal("Docked at Depot A", views[1].Label);
            Assert.False(RouteTrimPresentation.IsStartDepotRow(rows, new[] { true, false, true, false }, 1));
            Assert.False(RouteTrimPresentation.IsStartDepotRow(rows, new bool[4], 1));

            // A first-ticked flight that cannot start a route (nothing loaded at A): the
            // docked row stays plain, so it never reads "Start depot" over a refusal.
            List<RouteTrimSection> noStart = FourRows();
            noStart[2].CanStartHere = false;
            noStart[2].StartRefusal = RouteAnalysisEngine.TrimRefusal.StartWindowNoLoad;
            Assert.False(RouteTrimPresentation.IsStartDepotRow(noStart, stopStart, 1));
            views = RouteTrimPresentation.BuildRows(noStart, stopStart, Names, null, null, preview);
            Assert.Equal("Docked at Depot A", views[1].Label);
            Assert.DoesNotContain(views, v => v.Label.StartsWith("Start depot", StringComparison.Ordinal));
            // A mid-tree Default origin's flight starts a route though CanStartHere is false.
            noStart[2].IsDefaultOrigin = true;
            Assert.True(RouteTrimPresentation.IsStartDepotRow(noStart, stopStart, 1));

            // A mining start: the row below the Mining row is no docked row.
            var mined = new List<RouteTrimSection>
            {
                new RouteTrimSection { Kind = RouteTrimSectionKind.LaunchLeg, Origin = Ksc() },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Mining, CanStartHere = true },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Flight, WindowId = "w", ToEndpoint = Ep(2) },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Tail, AlwaysExcluded = true },
            };
            views = RouteTrimPresentation.BuildRows(mined, new[] { false, true, true, false }, Names, null, null, preview);
            Assert.DoesNotContain(views, v => v.Label.StartsWith("Start depot", StringComparison.Ordinal));
        }

        [Fact]
        public void RowHover_NamesWhyAFlightCannotStartARoute()
        {
            List<RouteTrimSection> rows = FourRows();
            rows[2].CanStartHere = false;
            rows[2].StartRefusal = RouteTrimRefusals.DepartsMining;
            List<RouteTrimRowView> views = RouteTrimPresentation.BuildRows(rows,
                new[] { true, false, true, false }, Names, null, null);
            Assert.Contains("A route cannot start here: a route that mines starts at the mining site", views[2].Hover);
        }

        private static RouteTrimPreview Span(double start, double end, bool eligible = true) =>
            new RouteTrimPreview
            {
                Eligible = eligible, SpanStartUT = start, SpanEndUT = end, TransitSeconds = end - start,
            };

        // catches (R15): the docked time inside a run said wrong: counted with nothing
        // docked inside, a stop start counting its own depot, the name or the plural, or
        // the ticks read instead of the previewed route's real span.
        [Fact]
        public void DockedClause_NamesTheDockedTimeInsideTheRealSpan()
        {
            List<RouteTrimSection> rows = FourRows();
            // Launch start to B's dock: A's docked row is inside.
            Assert.Equal(", 10m 0s of it docked at Depot A",
                RouteTrimPresentation.DockedClause(rows, Span(100, 11500), Names));
            // Stop start at A: the span starts at A's undock, its own depot is outside.
            Assert.Equal(string.Empty, RouteTrimPresentation.DockedClause(rows, Span(4300, 11500), Names));
            // An end at A's dock: the dock after the end is outside.
            Assert.Equal(string.Empty, RouteTrimPresentation.DockedClause(rows, Span(100, 3700), Names));
            // No preview, or a refused one: no clause.
            Assert.Equal(string.Empty, RouteTrimPresentation.DockedClause(rows, null, Names));
            Assert.Equal(string.Empty, RouteTrimPresentation.DockedClause(rows, Span(100, 11500, eligible: false), Names));
            Assert.Equal(string.Empty, RouteTrimPresentation.DockedClause(null, Span(100, 11500), Names));

            var three = new List<RouteTrimSection>
            {
                rows[0], rows[1], rows[2],
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.DockedStop, StartUT = 11500, DurationSeconds = 3300, ToEndpoint = Ep(2),
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Flight, StartUT = 14800, DurationSeconds = 1000,
                    WindowId = "w-c", ToEndpoint = Ep(3),
                },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Tail, StartUT = 15800, AlwaysExcluded = true },
            };
            Assert.Equal(", 1h 5m of it docked at stops",
                RouteTrimPresentation.DockedClause(three, Span(100, 15800), Names));
            Assert.Equal(", 55m 0s of it docked at Depot B",
                RouteTrimPresentation.DockedClause(three, Span(4300, 15800), Names));
            Assert.Equal(", 10m 0s of it docked at Depot A",
                RouteTrimPresentation.DockedClause(three, Span(100, 11500), Names));
        }

        // catches (O9): a stop with several docks counted whole when only one of its waits is kept,
        // a wait outside the run named, or the plural wrong.
        [Fact]
        public void KeptStayLine_CountsOnlyTheKeptWaitsInsideTheRun()
        {
            List<RouteTrimSection> rows = FourRows();
            rows.Insert(3, new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.DockedStop, StartUT = 11500, DurationSeconds = 3300, ToEndpoint = Ep(2),
            });
            double dockA = rows[1].StartUT;
            RouteTrimPreview preview = Span(100, 15800);
            Assert.Null(RouteTrimPresentation.KeptStayLine(rows, preview, Names));

            preview.KeptStays = new List<RouteDockedStay>();
            preview.LeftOut = new List<RouteStayCut>();
            Assert.Null(RouteTrimPresentation.KeptStayLine(rows, preview, Names));
            Assert.Equal(string.Empty, RouteTrimPresentation.DockedClause(rows, preview, Names));

            // Two docks at A in one row: the first wait is left out, the second kept.
            preview.LeftOut.Add(new RouteStayCut { StartUT = dockA + 5, EndUT = dockA + 295 });
            preview.KeptStays.Add(new RouteDockedStay
            {
                DockUT = dockA + 400, UndockUT = dockA + 600, StaySeconds = 200,
            });
            Assert.Equal("The route keeps the recorded wait at Depot A (3m 20s).",
                RouteTrimPresentation.KeptStayLine(rows, preview, Names));
            Assert.Equal(", 3m 20s of it docked at Depot A", RouteTrimPresentation.DockedClause(rows, preview, Names));

            preview.KeptStays.Add(new RouteDockedStay { DockUT = 11500, UndockUT = 14800, StaySeconds = 3300 });
            // The wait the route makes at a stop, not a second short of it.
            var leftOut = new RouteTrimPreview
            {
                Eligible = true, KeptStays = new List<RouteDockedStay>(),
                LeftOut = new List<RouteStayCut> { new RouteStayCut { StartUT = dockA + 5, EndUT = dockA + 595.0000001 } },
            };
            Assert.EndsWith(" The route waits 10s here.", RouteTrimPresentation.BuildRows(
                rows, new[] { true, false, true, false, false }, Names, null, null, leftOut)[1].Hover);
            Assert.Equal("The route keeps the recorded waits at stops (58m 20s).",
                RouteTrimPresentation.KeptStayLine(rows, preview, Names));
            preview.SpanEndUT = 11500;
            Assert.Equal("The route keeps the recorded wait at Depot A (3m 20s).",
                RouteTrimPresentation.KeptStayLine(rows, preview, Names));
            preview.Eligible = false;
            Assert.Null(RouteTrimPresentation.KeptStayLine(rows, preview, Names));
        }

        // catches (review of R15): the provenance clamp drops the last stop and the run
        // ends at an earlier dock than the last ticked leg; the clause claimed the dock
        // past that end, more docked time than the run (and its TransitSeconds) holds.
        [Fact]
        public void DockedClause_ClampDerivedEarlierEnd_LeavesLaterDocksOut()
        {
            List<RouteTrimSection> rows = FourRows();
            var three = new List<RouteTrimSection>
            {
                rows[0], rows[1], rows[2],
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.DockedStop, StartUT = 11500, DurationSeconds = 3300, ToEndpoint = Ep(2),
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Flight, StartUT = 14800, DurationSeconds = 1000,
                    WindowId = "w-c", ToEndpoint = Ep(3),
                },
                new RouteTrimSection { Kind = RouteTrimSectionKind.Tail, StartUT = 15800, AlwaysExcluded = true },
            };
            // Every leg from A's undock ticked, but the clamp ends the run at B's dock.
            RouteTrimPreview clamped = Span(4300, 11500);
            Assert.Equal(string.Empty, RouteTrimPresentation.DockedClause(three, clamped, Names));
            Assert.True(RouteTrimService.DockedSecondsInsideSpan(three, clamped, null) <= clamped.TransitSeconds);
            RouteTrimPreview whole = Span(100, 15800);
            Assert.True(RouteTrimService.DockedSecondsInsideSpan(three, whole, null) <= whole.TransitSeconds);
        }

        // ------------------------------------------------------------------ result lines

        private static RouteTrimPreview Preview()
        {
            var p = new RouteTrimPreview
            {
                Eligible = true, OriginName = "KSC", DestinationName = "Depot B", TransitSeconds = 3600,
            };
            p.Stops.Add(new RouteTrimPreviewStop
            {
                Name = "Depot A",
                Pickup = new Dictionary<string, double> { { "LiquidFuel", 10.0 } },
            });
            p.Stops.Add(new RouteTrimPreviewStop
            {
                Name = "Depot B",
                Delivery = new Dictionary<string, double> { { "LiquidFuel", 200.0 } },
            });
            return p;
        }

        // catches: the cargo listed a second time under the rows, whose Cargo column has it.
        [Fact]
        public void SummaryLine_ReadsOriginDestinationAndTimeWithoutTheCargo()
        {
            Assert.Equal("Now: KSC -> Depot B. One run takes 1h 0m.",
                RouteTrimPresentation.SummaryLine("Now", Preview()));
            Assert.Equal("Now: KSC -> Depot B. One run takes 1h 0m, 35s of it docked at Depot A.",
                RouteTrimPresentation.SummaryLine("Now", Preview(), ", 35s of it docked at Depot A"));
            Assert.Null(RouteTrimPresentation.SummaryLine("Now", null));
            Assert.Null(RouteTrimPresentation.SummaryLine("Now", new RouteTrimPreview()));
            var empty = new RouteTrimPreview { Eligible = true, OriginName = "KSC" };
            Assert.StartsWith("Now: KSC -> -. One run takes ",
                RouteTrimPresentation.SummaryLine("Now", empty));
        }

        // The player sees the time between two deliveries before he creates the route (design rule 4 of
        // docs/dev/route-and-loop-rules.md).
        [Fact]
        public void SummaryLine_SaysHowFarApartTheRunsAre()
        {
            RouteTrimPreview p = Preview();
            p.RunGapSeconds = p.LongestRunGapSeconds = 7200.0;
            Assert.EndsWith(" One run takes 1h 0m. Runs about every 2h 0m.", RouteTrimPresentation.SummaryLine("Route", p));
            p.LongestRunGapSeconds = 18000.0;
            Assert.EndsWith(" Runs about every 2h 0m, at times only after 5h 0m.", RouteTrimPresentation.SummaryLine("Route", p));
            p.RunGapSeconds = p.LongestRunGapSeconds = double.NaN;
            p.NoLaunchFound = true;
            Assert.EndsWith(" No launch that meets its station was found yet.", RouteTrimPresentation.SummaryLine("Route", p));
        }

        [Fact]
        public void ResultLine_PrefixPerFormAndRefusals()
        {
            var ok = new RouteTrimSelection { Choice = new RouteTrimChoice() };
            Assert.StartsWith("Route: ", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Create, ok, Preview(), out bool refused));
            Assert.False(refused);
            Assert.StartsWith("After trim: ", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Trim, ok, Preview(), out refused));
            Assert.False(refused);
            Assert.EndsWith(", 2m of it docked at stops.", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Trim, ok, Preview(), out refused, ", 2m of it docked at stops"));

            var bad = new RouteTrimSelection { Refusal = RouteTrimRefusals.Gap, Sentence = "Gap sentence." };
            Assert.Equal("Gap sentence.", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Trim, bad, Preview(), out refused));
            Assert.True(refused);

            var notEligible = new RouteTrimPreview { Eligible = false, Sentence = "No." };
            Assert.Equal("No.", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Create, ok, notEligible, out refused));
            Assert.True(refused);
            Assert.Equal(RouteTrimRefusals.UnknownSentence, RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Create, ok, null, out refused));
            Assert.Null(RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.None, ok, Preview(), out refused));
        }

        [Fact]
        public void WarningLine_SaysWhichCutDropsADelivery()
        {
            RouteTrimPreview p = Preview();
            Assert.Null(RouteTrimPresentation.WarningLine(null, p, null, null));

            p.NoLongerDelivered["Ore"] = 50.0;
            var startCut = new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = "w1" },
            };
            Assert.Equal("50.0 Ore came aboard before the new start, so the route no longer delivers it.",
                RouteTrimPresentation.WarningLine(startCut, p, null, null));

            var endCut = new RouteTrimChoice { EndWindowId = "w2" };
            p.NoLongerDelivered["LiquidFuel"] = 10.0;
            Assert.Equal("10.0 LiquidFuel, 50.0 Ore were unloaded after the new end, so the route "
                + "no longer delivers them.", RouteTrimPresentation.WarningLine(endCut, p, null, null));

            var both = new RouteTrimChoice { Start = startCut.Start, EndWindowId = "w2" };
            Assert.Equal("The route no longer delivers 10.0 LiquidFuel, 50.0 Ore.",
                RouteTrimPresentation.WarningLine(both, p, null, null));

            Assert.Null(RouteTrimPresentation.WarningLine(both, null, null, null));
        }

        [Fact]
        public void WarningLine_PartsUseTheirTitle()
        {
            RouteTrimPreview p = Preview();
            p.NoLongerDeliveredParts["evaJetpack"] = 2;
            var endCut = new RouteTrimChoice { EndWindowId = "w2" };
            Assert.Equal("Jetpack x2 was unloaded after the new end, so the route no longer delivers it.",
                RouteTrimPresentation.WarningLine(endCut, p, null, n => n == "evaJetpack" ? "Jetpack" : null));
        }

        [Fact]
        public void WarningLine_MiningStartDescribesTheGhost()
        {
            var harvest = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
            Assert.Equal("The ghost shows the miner working on Minmus, then the flight to Depot A.",
                RouteTrimPresentation.WarningLine(harvest, Preview(), "Minmus", null));
            var noStops = new RouteTrimPreview { Eligible = true };
            Assert.Equal("The ghost shows the miner working, then the flight to the first stop.",
                RouteTrimPresentation.WarningLine(harvest, noStops, null, null));

            // catches: a delivery the mining start drops named nowhere in the window.
            RouteTrimPreview drops = Preview();
            drops.NoLongerDelivered["Ore"] = 50.0;
            Assert.Equal("The ghost shows the miner working on Minmus, then the flight to Depot A. "
                + "50.0 Ore came aboard before the new start, so the route no longer delivers it.",
                RouteTrimPresentation.WarningLine(harvest, drops, "Minmus", null));
        }

        // ------------------------------------------------------------------ buttons

        [Fact]
        public void SameChoice_TreatsNullAndDefaultAsUntrimmed()
        {
            var stop1 = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = "w1" } };
            var stop1Again = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = "w1" } };
            var stop2 = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = "w2" } };
            Assert.True(RouteTrimPresentation.SameChoice(null, new RouteTrimChoice()));
            Assert.True(RouteTrimPresentation.SameChoice(stop1, stop1Again));
            Assert.False(RouteTrimPresentation.SameChoice(stop1, stop2));
            Assert.False(RouteTrimPresentation.SameChoice(null, stop1));
            Assert.False(RouteTrimPresentation.SameChoice(new RouteTrimChoice { EndWindowId = "w3" }, null));
            Assert.True(RouteTrimPresentation.SameChoice(
                new RouteTrimChoice { EndWindowId = "w3" }, new RouteTrimChoice { EndWindowId = "w3" }));
        }

        [Fact]
        public void ConfirmDisabledReason_GreysAnInvalidOrUnchangedChoice()
        {
            var ok = new RouteTrimSelection { Choice = new RouteTrimChoice() };
            Assert.Equal(RouteTrimPresentation.NoTargetReason, RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.None, ok, Preview(), null));
            var bad = new RouteTrimSelection { Refusal = RouteTrimRefusals.NothingTicked, Sentence = "Tick." };
            Assert.Equal("Tick.", RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Create, bad, Preview(), null));
            Assert.Equal(RouteTrimRefusals.UnknownSentence, RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Create, ok, null, null));
            Assert.Equal("No.", RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Create, ok, new RouteTrimPreview { Sentence = "No." }, null));
            // The create form builds the untrimmed route too; only Apply refuses a no-op.
            Assert.Null(RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Create, ok, Preview(), null));
            Assert.Equal(RouteTrimPresentation.SameAsNowReason, RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Trim, ok, Preview(), null));
            var cut = new RouteTrimSelection { Choice = new RouteTrimChoice { EndWindowId = "w2" } };
            Assert.Null(RouteTrimPresentation.ConfirmDisabledReason(
                RouteTrimWindowMode.Trim, cut, Preview(), null));
        }

        [Fact]
        public void TrimButtonReason_IsTheGateSentenceWithoutItsFullStop()
        {
            Assert.Null(RouteTrimPresentation.TrimButtonDisabledReason(null));
            Assert.Null(RouteTrimPresentation.TrimButtonDisabledReason(string.Empty));
            Assert.Equal("Pause the route to trim it",
                RouteTrimPresentation.TrimButtonDisabledReason(RouteTrimRefusals.RouteNotPaused));
            Assert.Equal("A run is under way; trim after it has delivered",
                RouteTrimPresentation.TrimButtonDisabledReason(RouteTrimRefusals.RunInFlight));
            Assert.True(RouteTrimPresentation.ShouldCloseTrimForm(RouteTrimRefusals.RouteMissing));
            Assert.False(RouteTrimPresentation.ShouldCloseTrimForm(null));
        }

        [Fact]
        public void TicksTokenAndHint()
        {
            Assert.Equal("1101", RouteTrimPresentation.TicksToken(new[] { true, true, false, true }));
            Assert.Equal("-", RouteTrimPresentation.TicksToken(null));
            Assert.Equal("-", RouteTrimPresentation.TicksToken(new bool[0]));
            Assert.Equal(RouteTrimPresentation.CreateHint, RouteTrimPresentation.HintLine(RouteTrimWindowMode.Create));
            Assert.Equal(RouteTrimPresentation.TrimHint, RouteTrimPresentation.HintLine(RouteTrimWindowMode.Trim));
            Assert.Equal("Untick sections from the top to start the route later, or from the bottom to end it "
                + "earlier. Grey lines are never chosen.", RouteTrimPresentation.TrimHint);
            Assert.Null(RouteTrimPresentation.HintLine(RouteTrimWindowMode.None));
        }

        [Fact]
        public void TrimButton_LabelAndHover()
        {
            Assert.Equal("Trim...", RouteTrimPresentation.TrimButtonLabel);
            Assert.Equal("Choose which part of the recorded flight this route repeats.",
                RouteTrimPresentation.TrimButtonTooltip);
        }

        // catches: the in-game layout nits coming back: a clipped Cargo cell (the Docked
        // row's cargo list cut off at the window's right edge), and the hover strip going
        // missing while nothing is hovered (it is the other windows' TooltipEchoBox, drawn
        // every frame between the result and hint lines and the buttons).
        [Fact]
        public void WindowSource_CargoCellWraps_AndHoverStripAlwaysDrawsAboveTheButtons()
        {
            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                root, "Source", "Parsek", "UI", "RouteTrimWindowUI.cs")));
            src = System.Text.RegularExpressions.Regex.Replace(src, @"//[^\n]*", "");
            Assert.Contains("new TooltipEchoBox(TooltipEchoBox.DefaultSpacing, TooltipEchoBox.SingleLine);", src);
            int body = src.IndexOf("private void DrawWindow(int windowID)", StringComparison.Ordinal);
            Assert.True(body >= 0, "DrawWindow not found");
            int results = src.IndexOf("DrawResultLines();", body, StringComparison.Ordinal);
            int strip = src.IndexOf("tooltipEcho.Draw();", body, StringComparison.Ordinal);
            int buttons = src.IndexOf("DrawButtons();", body, StringComparison.Ordinal);
            Assert.True(results > body && strip > results && buttons > strip,
                "the hover strip is not drawn between the result lines and the buttons");
            Assert.Contains("cargoCellLabel = new GUIStyle(bodyCellLabel) { wordWrap = true };", src);
            Assert.Contains("mutedCargoCellLabel = new GUIStyle(mutedCellLabel) { wordWrap = true };", src);
            Assert.Contains("row.Greyed ? mutedCargoCellLabel : cargoCellLabel, GUILayout.Width(ColW_Cargo)", src);
            // A grey line has no box at all (R15): an empty label in the Use column.
            Assert.Contains("GUILayout.Label(new GUIContent(\"\", row.Hover), cell, GUILayout.Width(ColW_Use));", src);
        }

        // catches: the trim form's Apply and Cancel shrinking back to one button width, or
        // the create form's Create Paused / Create and Activate / Cancel widening with them.
        // Apply and Cancel each span the create form's two confirm buttons and the gap
        // GUILayout puts between them (the larger of the facing margins).
        [Fact]
        public void WindowButtons_TrimFormSpansTheCreatePair_CreateFormKeepsItsWidths()
        {
            Assert.Equal(2f * RouteTrimWindowUI.ButtonWidth + 4f, RouteTrimWindowUI.TrimFormButtonWidth(4, 4));
            Assert.Equal(2f * RouteTrimWindowUI.ButtonWidth + 6f, RouteTrimWindowUI.TrimFormButtonWidth(2, 6));
            Assert.Equal(2f * RouteTrimWindowUI.ButtonWidth + 5f, RouteTrimWindowUI.TrimFormButtonWidth(5, 0));

            string root = System.IO.Path.GetFullPath(System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string src = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(System.IO.Path.Combine(
                root, "Source", "Parsek", "UI", "RouteTrimWindowUI.cs")));
            src = System.Text.RegularExpressions.Regex.Replace(src, @"//[^\n]*", "");
            int body = src.IndexOf("private void DrawButtons()", StringComparison.Ordinal);
            Assert.True(body >= 0, "DrawButtons not found");
            int end = src.IndexOf("private void DrawConfirmButton(", body, StringComparison.Ordinal);
            string buttons = src.Substring(body, end - body);
            Assert.Contains("RectOffset margin = GUI.skin.button.margin;", buttons);
            Assert.Contains("float cancelWidth = ButtonWidth;", buttons);
            Assert.Contains("cancelWidth = TrimFormButtonWidth(margin.right, margin.left);", buttons);
            Assert.Contains("RouteTrimPresentation.ApplyTooltip, cancelWidth);", buttons);
            Assert.Contains("RouteTrimPresentation.CreatePausedTooltip, ButtonWidth);", buttons);
            Assert.Contains("RouteTrimPresentation.CreateActivateTooltip, ButtonWidth);", buttons);
            Assert.Contains("RouteTrimPresentation.CancelTooltip), GUILayout.Width(cancelWidth))", buttons);
            Assert.Contains("GUILayout.Width(width));", src.Substring(end));
        }

        // catches: the window minimum falling below the trim form's button row, so a
        // window dragged narrow clips Cancel at its right edge (the minimum was 620 while
        // the row needs 684), or the minimum outgrowing the first-open width.
        [Fact]
        public void Sizing_TheMinimumWidthFitsTheTrimFormButtonRow()
        {
            int margin = RouteTrimWindowUI.SkinButtonMarginPx;
            Assert.Equal(4, margin);
            float row = RouteTrimWindowUI.TrimFormButtonWidth(margin, margin)
                        + 2f * margin
                        + RouteTrimWindowUI.TrimFormButtonWidth(margin, margin);
            Assert.True(RouteTrimWindowUI.MinWindowWidth
                        >= row + 2f * RouteTrimWindowUI.WindowEdgeInsetPx,
                "the minimum width no longer fits the trim form's Apply and Cancel");
            float createRow = 3f * RouteTrimWindowUI.ButtonWidth + 4f * margin;
            Assert.True(RouteTrimWindowUI.MinWindowWidth
                        >= createRow + 2f * RouteTrimWindowUI.WindowEdgeInsetPx,
                "the minimum width no longer fits the create form's three buttons");
            Assert.Equal(684f, RouteTrimWindowUI.MinWindowWidth);
            Assert.True(RouteTrimWindowUI.MinWindowWidth < RouteTrimWindowUI.DefaultWindowWidth,
                "the minimum width must stay below the first-open width");
        }
    }
}
