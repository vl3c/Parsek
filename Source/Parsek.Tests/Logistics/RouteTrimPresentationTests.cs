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

        private static List<RouteTrimSection> FourRows()
        {
            // Launch from KSC -> Docked at A -> Flight A to B -> Tail after B.
            return new List<RouteTrimSection>
            {
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.LaunchLeg, StartUT = 100, DurationSeconds = 3600,
                    ToEndpoint = Ep(1), CanStartHere = true,
                    Origin = new RouteCreationFormatters.RouteOriginIdentity
                    {
                        Kind = RouteCreationFormatters.RouteOriginKind.Ksc,
                        BodyName = "Kerbin",
                        LaunchSiteName = "LaunchPad",
                    },
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.DockedStop, StartUT = 3700, DurationSeconds = 600,
                    ToEndpoint = Ep(1),
                    Load = new Dictionary<string, double> { { "LiquidFuel", 154.4 } },
                    Delivery = new Dictionary<string, double> { { "Ore", 200.0 } },
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Flight, StartUT = 4300, DurationSeconds = 7200,
                    FromEndpoint = Ep(1), ToEndpoint = Ep(2), CanStartHere = true,
                },
                new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Tail, StartUT = 11500, DurationSeconds = 60,
                    FromEndpoint = Ep(2), AlwaysExcluded = true,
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

        [Fact]
        public void SectionLabels_ReadAsTheFlight()
        {
            List<RouteTrimSection> rows = FourRows();
            Assert.StartsWith("Launch from ", RouteTrimPresentation.SectionLabel(rows[0], Names));
            Assert.EndsWith(", flight to Depot A", RouteTrimPresentation.SectionLabel(rows[0], Names));
            Assert.Equal("Docked at Depot A", RouteTrimPresentation.SectionLabel(rows[1], Names));
            Assert.Equal("Flight from Depot A to Depot B", RouteTrimPresentation.SectionLabel(rows[2], Names));
            Assert.Equal("After undocking from Depot B", RouteTrimPresentation.SectionLabel(rows[3], Names));
            Assert.Equal(string.Empty, RouteTrimPresentation.SectionLabel(null, Names));
        }

        [Fact]
        public void SectionLabel_GrappledStopAndMiningRow()
        {
            var grappled = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.DockedStop, ToEndpoint = Ep(2),
                ConnectionKind = RouteConnectionKind.Grapple,
            };
            Assert.Equal("Docked at Depot B (grappled)", RouteTrimPresentation.SectionLabel(grappled, Names));
            var mining = new RouteTrimSection { Kind = RouteTrimSectionKind.Mining, BodyName = "Minmus" };
            Assert.Equal("Mining and refining on Minmus", RouteTrimPresentation.SectionLabel(mining, Names));
            mining.BodyName = null;
            Assert.Equal("Mining and refining", RouteTrimPresentation.SectionLabel(mining, Names));
        }

        [Fact]
        public void Cargo_DockedStopMiningAndTail()
        {
            List<RouteTrimSection> rows = FourRows();
            Assert.Equal("loads 154.4 LiquidFuel; delivers 200.0 Ore",
                RouteTrimPresentation.CargoText(rows[1], null));
            Assert.Equal(string.Empty, RouteTrimPresentation.CargoText(rows[2], null));
            Assert.Equal(RouteTrimPresentation.TailCargo, RouteTrimPresentation.CargoText(rows[3], null));
            var mining = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.Mining,
                Load = new Dictionary<string, double> { { "Ore", 50.0 } },
            };
            Assert.Equal("makes 50.0 Ore", RouteTrimPresentation.CargoText(mining, null));
            rows[1].Load = null;
            Assert.Equal("delivers 200.0 Ore", RouteTrimPresentation.CargoText(rows[1], null));
        }

        [Fact]
        public void FormatCargoList_SortsResourcesAndAppendsParts()
        {
            var res = new Dictionary<string, double> { { "Oxidizer", 30.0 }, { "LiquidFuel", 150.0 } };
            Assert.Equal("150.0 LiquidFuel, 30.0 Oxidizer",
                RouteTrimPresentation.FormatCargoList(res, null, null));
            Assert.Equal(string.Empty, RouteTrimPresentation.FormatCargoList(null, null, null));
        }

        [Fact]
        public void DisabledReasons_FollowTheTickRule()
        {
            List<RouteTrimSection> rows = FourRows();
            bool[] ticks = { true, true, true, false };
            Assert.Null(RouteTrimPresentation.DisabledReason(rows, ticks, 0));
            Assert.Null(RouteTrimPresentation.DisabledReason(rows, ticks, 1));
            Assert.Equal(RouteTrimPresentation.TailReason, RouteTrimPresentation.DisabledReason(rows, ticks, 3));
            bool[] noLaunch = { false, false, true, false };
            Assert.Equal(RouteTrimPresentation.DockedNeedsPreviousReason,
                RouteTrimPresentation.DisabledReason(rows, noLaunch, 1));
            rows[1].AlwaysExcluded = true;
            rows[1].IsDefaultOrigin = true;
            Assert.Equal(RouteTrimPresentation.DefaultOriginDockedReason,
                RouteTrimPresentation.DisabledReason(rows, ticks, 1));
        }

        [Fact]
        public void BuildRows_CarriesTicksGreysAndHovers()
        {
            List<RouteTrimSection> rows = FourRows();
            bool[] ticks = { false, false, true, false };
            List<RouteTrimRowView> views = RouteTrimPresentation.BuildRows(rows, ticks, Names, null,
                ut => "T" + ut.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Assert.Equal(4, views.Count);
            Assert.Equal("T100", views[0].Starts);
            Assert.False(views[0].Ticked);
            Assert.True(views[0].Greyed);
            Assert.True(views[0].Tickable);
            Assert.False(views[1].Tickable);
            Assert.Contains(RouteTrimPresentation.DockedNeedsPreviousReason, views[1].Hover);
            Assert.StartsWith("Docked at Depot A: loads 154.4 LiquidFuel", views[1].Hover);
            Assert.True(views[2].Ticked);
            Assert.False(views[2].Greyed);
            Assert.Equal("Flight from Depot A to Depot B.", views[2].Hover);
            Assert.False(views[3].Tickable);
            Assert.Equal("After undocking from Depot B. " + RouteTrimPresentation.TailReason, views[3].Hover);
            Assert.Empty(RouteTrimPresentation.BuildRows(null, null, null, null, null));
        }

        [Fact]
        public void RowHover_NamesWhyAFlightCannotStartARoute()
        {
            List<RouteTrimSection> rows = FourRows();
            rows[2].CanStartHere = false;
            rows[2].StartRefusal = RouteTrimRefusals.DockedFirst;
            List<RouteTrimRowView> views = RouteTrimPresentation.BuildRows(rows,
                new[] { true, true, true, false }, Names, null, null);
            Assert.Contains("A route cannot start here: a route cannot start with time docked", views[2].Hover);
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

        [Fact]
        public void SummaryLine_ReadsOriginStopsAndTime()
        {
            string line = RouteTrimPresentation.SummaryLine("Now", Preview(), null);
            Assert.StartsWith("Now: KSC -> Depot B. Picks up 10.0 LiquidFuel at Depot A, "
                + "delivers 200.0 LiquidFuel to Depot B. One run takes ", line);
            Assert.EndsWith(".", line);
            Assert.Null(RouteTrimPresentation.SummaryLine("Now", null, null));
            Assert.Null(RouteTrimPresentation.SummaryLine("Now", new RouteTrimPreview(), null));
            var empty = new RouteTrimPreview { Eligible = true, OriginName = "KSC" };
            Assert.StartsWith("Now: KSC -> -. Carries nothing. One run takes ",
                RouteTrimPresentation.SummaryLine("Now", empty, null));
        }

        [Fact]
        public void ResultLine_PrefixPerFormAndRefusals()
        {
            var ok = new RouteTrimSelection { Choice = new RouteTrimChoice() };
            Assert.StartsWith("Route: ", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Create, ok, Preview(), null, out bool refused));
            Assert.False(refused);
            Assert.StartsWith("After trim: ", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Trim, ok, Preview(), null, out refused));
            Assert.False(refused);

            var bad = new RouteTrimSelection { Refusal = RouteTrimRefusals.Gap, Sentence = "Gap sentence." };
            Assert.Equal("Gap sentence.", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Trim, bad, Preview(), null, out refused));
            Assert.True(refused);

            var notEligible = new RouteTrimPreview { Eligible = false, Sentence = "No." };
            Assert.Equal("No.", RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Create, ok, notEligible, null, out refused));
            Assert.True(refused);
            Assert.Equal(RouteTrimRefusals.UnknownSentence, RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.Create, ok, null, null, out refused));
            Assert.Null(RouteTrimPresentation.ResultLine(
                RouteTrimWindowMode.None, ok, Preview(), null, out refused));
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
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Source", "Parsek", "UI", "RouteTrimWindowUI.cs"));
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
            string src = System.IO.File.ReadAllText(System.IO.Path.Combine(
                root, "Source", "Parsek", "UI", "RouteTrimWindowUI.cs"));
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
