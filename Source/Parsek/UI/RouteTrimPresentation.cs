using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>Which form the Route Trim window is in.</summary>
    internal enum RouteTrimWindowMode
    {
        /// <summary>Opened with no target (the bare seam open): empty chrome.</summary>
        None = 0,

        /// <summary>A stored route's Trim... button: Apply / Cancel.</summary>
        Trim = 1,

        /// <summary>A candidate's Create route button: Create Paused / Create and
        /// Activate / Cancel.</summary>
        Create = 2,
    }

    /// <summary>One drawn row of the Route Trim window, as the presentation built it.</summary>
    internal sealed class RouteTrimRowView
    {
        internal string Label;
        internal string Starts;
        internal string Takes;
        internal string Cargo;

        /// <summary>The row's hover: its full label, and why its box cannot be clicked.</summary>
        internal string Hover;

        /// <summary>Why the box cannot be clicked; null when it can.</summary>
        internal string DisabledReason;

        internal bool Ticked;
        internal bool Tickable;

        /// <summary>The row has a Use box: a leg or the Mining row. A docked row, the Tail
        /// and an always-excluded row draw none (R15).</summary>
        internal bool HasBox;

        /// <summary>Drawn in the muted grey: a row with no box, or an unticked row.</summary>
        internal bool Greyed;
    }

    /// <summary>
    /// Pure presentation of the Route Trim window (plan-route-loop-start-choice.md 2.7): the
    /// row texts, the result sentences under the rows, the button gates and the Trim...
    /// button's greyed reason. Unity-free; <see cref="RouteTrimWindowUI"/> draws what this
    /// builds. Names come in through delegates (the live vessel name, the part title), so
    /// the unit suite drives every sentence without KSP.
    /// </summary>
    internal static class RouteTrimPresentation
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        internal const string TrimTitlePrefix = "Parsek - Trim Route";
        internal const string CreateTitlePrefix = "Parsek - Create Route";

        internal const string UseHeader = "Use";
        internal const string SectionHeader = "Section";
        internal const string StartsHeader = "Starts";
        internal const string TakesHeader = "Takes";
        internal const string CargoHeader = "Cargo";

        internal const string ApplyLabel = "Apply";
        internal const string CreatePausedLabel = "Create Paused";
        internal const string CreateActivateLabel = "Create and Activate";
        internal const string CancelLabel = "Cancel";

        internal const string ApplyTooltip = "Trim the route to the ticked sections.";
        internal const string CreatePausedTooltip =
            "Create the route from the ticked sections, Paused: use Send to test it, then Activate.";
        internal const string CreateActivateTooltip =
            "Create the route from the ticked sections and start it running now.";
        internal const string CancelTooltip = "Close this window without changing anything.";

        /// <summary>The route detail block's Trim... button (owner ruling 2026-12-12: below Log).</summary>
        internal const string TrimButtonLabel = "Trim...";
        internal const string TrimButtonTooltip =
            "Choose which part of the recorded flight this route repeats.";

        internal const string TailCargo = "always left out: a route ends at its last dock";
        internal const string TailReason = "The time after the last dock is never part of a route.";
        internal const string DockedReason = "Time docked is waiting time: it cannot be chosen.";
        internal const string DockedCargo = "waiting time";
        internal const string DockedHoverRule = "Time docked is waiting time: it cannot start or end a route.";
        // Shown only while the legs on both sides are ticked; short so a docked hover
        // stays inside the window's single-line strip.
        internal const string DockedHoverStillWaits = "The route still waits here.";

        /// <summary>A docked row whose recorded wait the loop plays in full (owner ruling O9).</summary>
        internal const string DockedCargoKept = "waiting time, kept";
        internal const string DockedHoverKept = "The route keeps this wait.";

        internal const string CreateHint =
            "Untick sections from the top to start the route later, or from the bottom to end it earlier. "
            + "Grey lines are never chosen.";
        internal const string TrimHint = CreateHint;

        internal const string SameAsNowReason = "The route already repeats these sections.";
        internal const string NoTargetReason = "Nothing to apply.";

        internal const string NowPrefix = "Now";
        internal const string AfterPrefix = "After trim";
        internal const string RoutePrefix = "Route";

        // ------------------------------------------------------------------ title

        /// <summary><c>"Parsek - Trim Route: Fuel run"</c>, <c>"Parsek - Create Route: Fuel
        /// run B to A"</c>, or the bare prefix with no name. Pure.</summary>
        internal static string BuildTitle(RouteTrimWindowMode mode, string name)
        {
            string prefix = mode == RouteTrimWindowMode.Create ? CreateTitlePrefix : TrimTitlePrefix;
            return LogTableWindowFrame.BuildWindowTitle(prefix, name);
        }

        // ------------------------------------------------------------------ rows

        /// <summary>
        /// A row's Section text (R15). A leg reads as what it ends with:
        /// <c>"Launch from KSC, load by docking at Depot A"</c>, <c>"Deliver by docking at
        /// Depot B"</c>, <c>"Deliver and load by grappling Station"</c>; a leg that ends at the
        /// mining site <c>"Fly to the mining site"</c>; <c>"Load by mining on Minmus"</c>;
        /// <c>"Docked at Depot B"</c>; <c>"After docking at Depot A"</c>.
        /// <paramref name="endpointName"/> names a stop (null or a blank answer: its place).
        /// Pure.
        /// </summary>
        internal static string SectionLabel(RouteTrimSection row, Func<RouteEndpoint, string> endpointName)
        {
            if (row == null)
                return string.Empty;
            switch (row.Kind)
            {
                case RouteTrimSectionKind.LaunchLeg:
                    return LaunchLegLabel(row, endpointName);
                case RouteTrimSectionKind.DockedStop:
                    return "Docked at " + Name(row.ToEndpoint, endpointName);
                case RouteTrimSectionKind.Flight:
                    return string.IsNullOrEmpty(row.WindowId)
                        ? "Fly to the mining site"
                        : ArrivalAction(row, endpointName);
                case RouteTrimSectionKind.Mining:
                    return string.IsNullOrEmpty(row.BodyName)
                        ? "Load by mining"
                        : "Load by mining on " + row.BodyName;
                case RouteTrimSectionKind.Tail:
                    return "After docking at " + Name(row.FromEndpoint, endpointName);
                default:
                    return string.Empty;
            }
        }

        /// <summary>
        /// What a leg does where it arrives, from the arrival stop's cargo and connection:
        /// <c>"Deliver by docking at X"</c>, <c>"Load by docking at X"</c>, <c>"Deliver and
        /// load by docking at X"</c>, <c>"Dock at X"</c>; a claw reads <c>"by grappling X"</c>.
        /// Pure.
        /// </summary>
        internal static string ArrivalAction(RouteTrimSection row, Func<RouteEndpoint, string> endpointName)
        {
            string to = Name(row.ToEndpoint, endpointName);
            bool grapple = row.ConnectionKind == RouteConnectionKind.Grapple;
            bool loads = HasCargo(row.Load, row.InventoryLoad);
            bool delivers = HasCargo(row.Delivery, row.InventoryDelivery);
            if (!loads && !delivers)
                return grapple ? "Grapple " + to : "Dock at " + to;
            string verb = loads && delivers ? "Deliver and load" : delivers ? "Deliver" : "Load";
            return verb + (grapple ? " by grappling " : " by docking at ") + to;
        }

        private static bool HasCargo(Dictionary<string, double> resources, List<InventoryPayloadItem> items)
        {
            return (resources != null && resources.Count > 0) || (items != null && items.Count > 0);
        }

        private static string LaunchLegLabel(RouteTrimSection row, Func<RouteEndpoint, string> endpointName)
        {
            bool ksc = row.Origin.Kind == RouteCreationFormatters.RouteOriginKind.Ksc;
            string site = ksc ? RouteCreationFormatters.FormatOriginName(row.Origin, false, "KSC") : null;
            if (string.IsNullOrEmpty(row.WindowId))
                return ksc ? "Launch from " + site + ", fly to the mining site" : "Fly to the mining site";
            string action = ArrivalAction(row, endpointName);
            switch (row.Origin.Kind)
            {
                case RouteCreationFormatters.RouteOriginKind.Ksc:
                    return "Launch from " + site + ", " + LowerFirst(action);
                case RouteCreationFormatters.RouteOriginKind.Depot:
                    return "From " + RouteCreationFormatters.FormatDepotIdentity(row.Origin) + ", " + LowerFirst(action);
                case RouteCreationFormatters.RouteOriginKind.Harvest:
                    return "Mining, then " + LowerFirst(action);
                default:
                    return action;
            }
        }

        private static string Name(RouteEndpoint? endpoint, Func<RouteEndpoint, string> endpointName)
        {
            if (!endpoint.HasValue)
                return "-";
            string name = endpointName != null ? endpointName(endpoint.Value) : null;
            return string.IsNullOrEmpty(name) ? RouteCreationFormatters.FormatEndpointPlace(endpoint) : name;
        }

        /// <summary>
        /// A row's Cargo text: what a leg loads and delivers at the stop it arrives at
        /// (<c>"loads 154.4 LiquidFuel; delivers 200.0 LiquidFuel"</c>), what a mining stretch
        /// makes, <c>"waiting time"</c> for a docked row, the Tail's fixed note. Pure.
        /// </summary>
        internal static string CargoText(RouteTrimSection row, Func<string, string> partTitle)
        {
            if (row == null)
                return string.Empty;
            switch (row.Kind)
            {
                case RouteTrimSectionKind.DockedStop:
                    return DockedCargo;
                case RouteTrimSectionKind.LaunchLeg:
                case RouteTrimSectionKind.Flight:
                {
                    string loads = FormatCargoList(row.Load, row.InventoryLoad, partTitle);
                    string delivers = FormatCargoList(row.Delivery, row.InventoryDelivery, partTitle);
                    if (loads.Length > 0 && delivers.Length > 0)
                        return "loads " + loads + "; delivers " + delivers;
                    if (loads.Length > 0)
                        return "loads " + loads;
                    return delivers.Length > 0 ? "delivers " + delivers : string.Empty;
                }
                case RouteTrimSectionKind.Mining:
                {
                    string makes = FormatCargoList(row.Load, row.InventoryLoad, partTitle);
                    return makes.Length > 0 ? "makes " + makes : string.Empty;
                }
                case RouteTrimSectionKind.Tail:
                    return TailCargo;
                default:
                    return string.Empty;
            }
        }

        /// <summary>Why row <paramref name="index"/>'s box cannot be clicked, or null when it
        /// can. Pure over the tick rule of <see cref="RouteTrimService.IsTickable"/>.</summary>
        internal static string DisabledReason(List<RouteTrimSection> rows, bool[] ticks, int index)
        {
            if (RouteTrimService.IsTickable(rows, ticks, index))
                return null;
            if (rows == null || index < 0 || index >= rows.Count)
                return null;
            RouteTrimSection row = rows[index];
            if (row.Kind == RouteTrimSectionKind.DockedStop)
                return DockedReason;
            return TailReason;
        }

        /// <summary>
        /// True when docked row <paramref name="index"/> is the start depot of the ticked
        /// run: the row directly below it is the first ticked row and is a Flight that can
        /// start a route (a stop start, or the flight leaving a mid-tree Default origin).
        /// A first-ticked Flight that cannot start one leaves the docked row plain. Pure.
        /// </summary>
        internal static bool IsStartDepotRow(List<RouteTrimSection> rows, bool[] ticks, int index)
        {
            if (rows == null || index < 0 || index + 1 >= rows.Count)
                return false;
            if (rows[index].Kind != RouteTrimSectionKind.DockedStop
                || rows[index + 1].Kind != RouteTrimSectionKind.Flight)
                return false;
            if (!rows[index + 1].CanStartHere && !rows[index + 1].IsDefaultOrigin)
                return false;
            if (ticks == null || index + 1 >= ticks.Length || !ticks[index + 1])
                return false;
            for (int i = 0; i <= index; i++)
                if (i < ticks.Length && ticks[i])
                    return false;
            return true;
        }

        /// <summary>
        /// The start depot row's Cargo text: what the route takes from the depot each run
        /// (the preview's scratch route cost, <c>"gives 154.4 LiquidFuel each run"</c>) when
        /// the preview is eligible, else what the recorded flight loaded there
        /// (<c>"loads ..."</c>), else <see cref="DockedCargo"/>. Pure.
        /// </summary>
        internal static string StartDepotCargo(RouteTrimSection row, RouteTrimPreview preview,
            Func<string, string> partTitle)
        {
            Route scratch = preview != null && preview.Eligible ? preview.Scratch : null;
            if (scratch != null)
            {
                string gives = FormatCargoList(scratch.CostManifest, scratch.InventoryCostManifest, partTitle);
                if (gives.Length > 0)
                    return "gives " + gives + " each run";
            }
            string loads = row != null ? FormatCargoList(row.Load, row.InventoryLoad, partTitle) : string.Empty;
            return loads.Length > 0 ? "loads " + loads : DockedCargo;
        }

        /// <summary>
        /// Every row as the window draws it: the texts, the hover (label, cargo and any
        /// reason the box is greyed or the row cannot start or end a route) and the tick
        /// state. Built when the rows or the ticks change, never per frame. Pure.
        /// </summary>
        internal static List<RouteTrimRowView> BuildRows(
            List<RouteTrimSection> rows, bool[] ticks,
            Func<RouteEndpoint, string> endpointName, Func<string, string> partTitle,
            Func<double, string> formatDate, RouteTrimPreview preview = null)
        {
            var views = new List<RouteTrimRowView>();
            if (rows == null)
                return views;
            for (int i = 0; i < rows.Count; i++)
            {
                RouteTrimSection row = rows[i];
                bool ticked = ticks != null && i < ticks.Length && ticks[i];
                string reason = DisabledReason(rows, ticks, i);
                bool hasBox = RouteTrimService.IsChoosable(row);
                bool startDepot = IsStartDepotRow(rows, ticks, i);
                var view = new RouteTrimRowView
                {
                    Label = startDepot
                        ? "Start depot: " + Name(row.ToEndpoint, endpointName)
                        : SectionLabel(row, endpointName),
                    Starts = formatDate != null ? formatDate(row.StartUT) : row.StartUT.ToString("F0", IC),
                    Takes = RouteCreationFormatters.FormatTransitTime(row.DurationSeconds),
                    Cargo = startDepot ? StartDepotCargo(row, preview, partTitle) : CargoText(row, partTitle),
                    Ticked = ticked,
                    Tickable = reason == null,
                    HasBox = hasBox,
                    DisabledReason = reason,
                    Greyed = !hasBox || !ticked,
                };
                if (!startDepot && row.Kind == RouteTrimSectionKind.DockedStop
                    && IsBetweenTickedLegs(ticks, i) && IsKept(row, preview))
                    view.Cargo = DockedCargoKept;
                view.Hover = row.Kind == RouteTrimSectionKind.DockedStop
                    ? BuildDockedHover(rows, ticks, i, view, startDepot, endpointName, preview)
                    : BuildRowHover(row, view, endpointName);
                views.Add(view);
            }
            return views;
        }

        private static string BuildRowHover(RouteTrimSection row, RouteTrimRowView view,
            Func<RouteEndpoint, string> endpointName)
        {
            var sb = new StringBuilder(view.Label ?? string.Empty);
            if (!string.IsNullOrEmpty(view.Cargo) && row.Kind != RouteTrimSectionKind.Tail)
                sb.Append(": ").Append(view.Cargo);
            sb.Append('.');
            if (row.Kind == RouteTrimSectionKind.Flight && row.FromEndpoint.HasValue && row.ToEndpoint.HasValue)
                sb.Append(" Flight from ").Append(Name(row.FromEndpoint, endpointName))
                  .Append(" to ").Append(Name(row.ToEndpoint, endpointName)).Append('.');
            if (view.DisabledReason != null)
                sb.Append(' ').Append(view.DisabledReason);
            else if (row.Kind == RouteTrimSectionKind.Flight && !row.CanStartHere && !row.IsDefaultOrigin
                     && !string.IsNullOrEmpty(row.StartRefusal))
                sb.Append(" A route cannot start here: ")
                  .Append(LowerFirst(RouteTrimRefusals.Sentence(row.StartRefusal)));
            return sb.ToString();
        }

        // "Docked at X for 10m. Time docked is waiting time: ...", the start depot's cargo
        // first, and what the route does there (DockedWaitText) while the legs on both sides are ticked.
        private static string BuildDockedHover(List<RouteTrimSection> rows, bool[] ticks, int index,
            RouteTrimRowView view, bool startDepot, Func<RouteEndpoint, string> endpointName,
            RouteTrimPreview preview)
        {
            RouteTrimSection row = rows[index];
            var sb = new StringBuilder();
            if (startDepot)
                sb.Append(view.Label).Append(": ").Append(view.Cargo).Append(". ");
            sb.Append("Docked at ").Append(Name(row.ToEndpoint, endpointName))
              .Append(" for ").Append(RouteCreationFormatters.FormatTransitTime(row.DurationSeconds))
              .Append(". ").Append(DockedHoverRule);
            if (IsBetweenTickedLegs(ticks, index))
                sb.Append(' ').Append(DockedWaitText(row, preview));
            return sb.ToString();
        }

        private static bool IsBetweenTickedLegs(bool[] ticks, int index)
        {
            return ticks != null && index > 0 && index + 1 < ticks.Length && ticks[index - 1] && ticks[index + 1];
        }

        private static bool IsKept(RouteTrimSection row, RouteTrimPreview preview)
        {
            return preview != null && preview.Eligible && RouteTrimService.KeptSecondsIn(row, preview) > 0.0;
        }

        // What the route does at a stop it leaves again: waits the pause of the stop, or keeps the
        // recorded wait. The plain sentence for a stay shorter than the pause and while unknown.
        private static string DockedWaitText(RouteTrimSection row, RouteTrimPreview preview)
        {
            if (IsKept(row, preview))
                return DockedHoverKept;
            double leftOut = RouteTrimService.LeftOutSecondsIn(row, preview);
            if (leftOut > 0.0)
                // Rounded first: the format drops the fraction, and 10 s between two dates of a year
                // in can come out a hair under 10.
                return "The route waits " + RouteCreationFormatters.FormatTransitTime(
                    Math.Round(Math.Max(0.0, row.DurationSeconds - leftOut), 3)) + " here.";
            return DockedHoverStillWaits;
        }

        /// <summary>
        /// The docked-time clause of a result sentence (R15): the time docked inside the
        /// real span of <paramref name="preview"/>, the route the sentence describes
        /// (<see cref="RouteTrimService.DockedSecondsInsideSpan"/>), <c>", 35s of it docked
        /// at Depot A"</c> for one stop, <c>", 1h 5m of it docked at stops"</c> for several,
        /// empty when none or for a null or refused preview. A stop whose wait the loop leaves
        /// out is not named. Pure.
        /// </summary>
        internal static string DockedClause(List<RouteTrimSection> rows, RouteTrimPreview preview,
            Func<RouteEndpoint, string> endpointName)
        {
            var docked = new List<int>();
            double seconds = RouteTrimService.DockedSecondsInsideSpan(rows, preview, docked);
            if (docked.Count == 0 || !(seconds > 0.0))
                return string.Empty;
            string where = docked.Count == 1 ? Name(rows[docked[0]].ToEndpoint, endpointName) : "stops";
            return ", " + RouteCreationFormatters.FormatTransitTime(seconds) + " of it docked at " + where;
        }

        // ------------------------------------------------------------------ result lines

        /// <summary>
        /// One result sentence for a preview: <c>"Now: KSC -&gt; Depot A. Delivers 200.0
        /// LiquidFuel to Depot A. One run takes 3d 5h."</c>, with <paramref name="dockedClause"/>
        /// (<see cref="DockedClause"/>) after the run length, then <see cref="RunGapSentence"/>. Null for a null or refused
        /// preview (the caller shows the refusal instead). Pure.
        /// </summary>
        internal static string SummaryLine(string prefix, RouteTrimPreview preview, Func<string, string> partTitle,
            string dockedClause = null)
        {
            if (preview == null || !preview.Eligible)
                return null;
            var sb = new StringBuilder();
            sb.Append(prefix).Append(": ")
              .Append(string.IsNullOrEmpty(preview.OriginName) ? "-" : preview.OriginName)
              .Append(" -> ")
              .Append(string.IsNullOrEmpty(preview.DestinationName) ? "-" : preview.DestinationName)
              .Append(". ");
            var clauses = new List<string>();
            for (int i = 0; i < preview.Stops.Count; i++)
            {
                RouteTrimPreviewStop stop = preview.Stops[i];
                if (stop == null)
                    continue;
                string at = string.IsNullOrEmpty(stop.Name) ? "-" : stop.Name;
                string pickup = FormatCargoList(stop.Pickup, stop.InventoryPickup, partTitle);
                if (pickup.Length > 0)
                    clauses.Add("picks up " + pickup + " at " + at);
                string delivery = FormatCargoList(stop.Delivery, stop.InventoryDelivery, partTitle);
                if (delivery.Length > 0)
                    clauses.Add("delivers " + delivery + " to " + at);
            }
            sb.Append(clauses.Count > 0 ? UpperFirst(string.Join(", ", clauses.ToArray())) : "Carries nothing")
              .Append(". One run takes ")
              .Append(RouteCreationFormatters.FormatTransitTime(preview.TransitSeconds))
              .Append(dockedClause ?? string.Empty)
              .Append('.')
              .Append(RunGapSentence(preview));
            return sb.ToString();
        }

        /// <summary>
        /// The time between two runs as a sentence of its own, with its leading space: <c>" Runs about
        /// every 2y 42d."</c>, or that no launch was found yet. Empty while neither is known. The player
        /// sees it before he creates the route (owner ruling, docs/dev/route-and-loop-rules.md, design
        /// rule 4). Pure.
        /// </summary>
        internal static string RunGapSentence(RouteTrimPreview preview)
        {
            string gap = LogisticsRoutePresentation.FormatRunGap(preview.RunGapSeconds, preview.LongestRunGapSeconds);
            return gap != null ? " Runs " + gap + "."
                : preview.NoLaunchFound ? " No launch that meets its station was found yet." : string.Empty;
        }

        /// <summary>
        /// The line under the rows for the current ticks: the selection's refusal, the
        /// preview's refusal, or the preview's summary (<c>"After trim: ..."</c> in the trim
        /// form, <c>"Route: ..."</c> in the create form). <paramref name="refused"/> is true
        /// for a refusal sentence. Pure.
        /// </summary>
        internal static string ResultLine(RouteTrimWindowMode mode, RouteTrimSelection selection,
            RouteTrimPreview preview, Func<string, string> partTitle, out bool refused,
            string dockedClause = null)
        {
            refused = false;
            if (mode == RouteTrimWindowMode.None)
                return null;
            if (!selection.Ok)
            {
                refused = true;
                return selection.Sentence ?? RouteTrimRefusals.UnknownSentence;
            }
            if (preview == null || !preview.Eligible)
            {
                refused = true;
                return preview?.Sentence ?? RouteTrimRefusals.UnknownSentence;
            }
            return SummaryLine(mode == RouteTrimWindowMode.Create ? RoutePrefix : AfterPrefix, preview, partTitle,
                dockedClause);
        }

        /// <summary>
        /// The one amber line under the result: a mining start's ghost note, or what the
        /// trim no longer delivers, said by the cut that drops it. Null when there is
        /// nothing to warn about. Pure.
        /// </summary>
        internal static string WarningLine(RouteTrimChoice choice, RouteTrimPreview preview,
            string miningBodyName, Func<string, string> partTitle)
        {
            if (preview == null || !preview.Eligible)
                return null;
            if (RouteTrimChoice.StartKindOf(choice) == RouteStartKind.Harvest)
            {
                string first = preview.Stops.Count > 0 && preview.Stops[0] != null
                    ? preview.Stops[0].Name : null;
                return "The ghost shows the miner working"
                    + (string.IsNullOrEmpty(miningBodyName) ? string.Empty : " on " + miningBodyName)
                    + ", then the flight to " + (string.IsNullOrEmpty(first) ? "the first stop" : first) + ".";
            }
            int count;
            string lost = FormatLost(preview, partTitle, out count);
            if (lost.Length == 0)
                return null;
            bool startCut = RouteTrimChoice.StartKindOf(choice) != RouteStartKind.Default;
            bool endCut = choice != null && !string.IsNullOrEmpty(choice.EndWindowId);
            string pronoun = count > 1 ? "them" : "it";
            if (startCut && !endCut)
                return UpperFirst(lost) + " came aboard before the new start, so the route no longer delivers "
                    + pronoun + ".";
            if (endCut && !startCut)
                return UpperFirst(lost) + (count > 1 ? " were" : " was")
                    + " unloaded after the new end, so the route no longer delivers " + pronoun + ".";
            return "The route no longer delivers " + lost + ".";
        }

        /// <summary>
        /// The amber line for docked time the route has to play as recorded (owner ruling O9):
        /// <c>"The route keeps the recorded wait at Depot B (56s)."</c>, or for several stops
        /// <c>"The route keeps the recorded waits at stops (1h 5m)."</c>. Null when none is kept
        /// or while it is not known. Any other warning goes first. Pure.
        /// </summary>
        internal static string KeptStayLine(List<RouteTrimSection> rows, RouteTrimPreview preview,
            Func<RouteEndpoint, string> endpointName)
        {
            if (preview == null || preview.KeptStays == null || preview.KeptStays.Count == 0)
                return null;
            var docked = new List<int>();
            double seconds = RouteTrimService.DockedSecondsInsideSpan(rows, preview, docked);
            if (docked.Count == 0 || !(seconds > 0.0))
                return null;
            return "The route keeps the recorded " + (docked.Count == 1
                    ? "wait at " + Name(rows[docked[0]].ToEndpoint, endpointName)
                    : "waits at stops")
                + " (" + RouteCreationFormatters.FormatTransitTime(seconds) + ").";
        }

        private static string FormatLost(RouteTrimPreview preview, Func<string, string> partTitle, out int count)
        {
            var parts = new List<string>();
            if (preview.NoLongerDelivered != null)
            {
                var keys = new List<string>(preview.NoLongerDelivered.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                    parts.Add(RouteCreationFormatters.FormatResourceLine(keys[i], preview.NoLongerDelivered[keys[i]]));
            }
            if (preview.NoLongerDeliveredParts != null)
            {
                var names = new List<string>(preview.NoLongerDeliveredParts.Keys);
                names.Sort(StringComparer.Ordinal);
                for (int i = 0; i < names.Count; i++)
                {
                    string title = partTitle != null ? partTitle(names[i]) : null;
                    string label = string.IsNullOrEmpty(title) ? names[i] : title;
                    int qty = preview.NoLongerDeliveredParts[names[i]];
                    parts.Add(qty > 1 ? label + " x" + qty.ToString(IC) : label);
                }
            }
            count = parts.Count;
            return string.Join(", ", parts.ToArray());
        }

        /// <summary>
        /// A resource and stored-part list, amount first like every Logistics cargo text:
        /// <c>"150.0 LiquidFuel, 30.0 Oxidizer, Jetpack x2"</c>. Empty when both are empty.
        /// Pure.
        /// </summary>
        internal static string FormatCargoList(Dictionary<string, double> resources,
            List<InventoryPayloadItem> items, Func<string, string> partTitle)
        {
            var parts = new List<string>();
            if (resources != null && resources.Count > 0)
            {
                var keys = new List<string>(resources.Keys);
                keys.Sort(StringComparer.Ordinal);
                for (int i = 0; i < keys.Count; i++)
                    parts.Add(RouteCreationFormatters.FormatResourceLine(keys[i], resources[keys[i]]));
            }
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++)
                    if (items[i] != null)
                        parts.Add(RouteCreationFormatters.FormatInventoryLine(items[i], partTitle));
            }
            return string.Join(", ", parts.ToArray());
        }

        // ------------------------------------------------------------------ buttons

        /// <summary>True when two choices trim the route the same way (null and a Default
        /// choice with no end are the untrimmed route). Pure.</summary>
        internal static bool SameChoice(RouteTrimChoice a, RouteTrimChoice b)
        {
            bool aDefault = RouteTrimChoice.IsDefaultChoice(a);
            bool bDefault = RouteTrimChoice.IsDefaultChoice(b);
            if (aDefault || bDefault)
                return aDefault && bDefault;
            if (RouteTrimChoice.StartKindOf(a) != RouteTrimChoice.StartKindOf(b))
                return false;
            string aStart = a.Start != null ? a.Start.WindowId : null;
            string bStart = b.Start != null ? b.Start.WindowId : null;
            return string.Equals(aStart ?? string.Empty, bStart ?? string.Empty, StringComparison.Ordinal)
                && string.Equals(a.EndWindowId ?? string.Empty, b.EndWindowId ?? string.Empty, StringComparison.Ordinal);
        }

        /// <summary>
        /// The trim an apply of <paramref name="selection"/> would store: the previewed
        /// scratch route's own choice when the preview is eligible (an end the analysis
        /// derived, <see cref="RouteAnalysisResult.EndWindowDerived"/>,
        /// included), else the selection's. Null for the untrimmed route. Pure.
        /// </summary>
        internal static RouteTrimChoice SettledChoice(RouteTrimSelection selection, RouteTrimPreview preview)
        {
            Route scratch = preview != null && preview.Eligible ? preview.Scratch : null;
            return scratch != null ? RouteTrimService.CurrentChoice(scratch) : selection.Choice;
        }

        /// <summary>
        /// Why Apply / Create Paused / Create and Activate is greyed, or null when it is live:
        /// no target, the selection's refusal, the preview's refusal, and for Apply a choice
        /// that settles to the route's current trim (<see cref="SettledChoice"/>: an apply
        /// would rebuild the same route and only write a history row). Pure.
        /// </summary>
        internal static string ConfirmDisabledReason(RouteTrimWindowMode mode, RouteTrimSelection selection,
            RouteTrimPreview preview, RouteTrimChoice currentChoice)
        {
            if (mode == RouteTrimWindowMode.None)
                return NoTargetReason;
            if (!selection.Ok)
                return selection.Sentence ?? RouteTrimRefusals.UnknownSentence;
            if (preview == null)
                return RouteTrimRefusals.UnknownSentence;
            if (!preview.Eligible)
                return preview.Sentence ?? RouteTrimRefusals.UnknownSentence;
            if (mode == RouteTrimWindowMode.Trim && SameChoice(SettledChoice(selection, preview), currentChoice))
                return SameAsNowReason;
            return null;
        }

        /// <summary>
        /// The Trim... button's greyed reason for an <see cref="RouteTrimService.ApplyGate"/>
        /// token, without the sentence's full stop (the detail block's hover style), or null
        /// when the gate is open. Pure.
        /// </summary>
        internal static string TrimButtonDisabledReason(string gateToken)
        {
            if (string.IsNullOrEmpty(gateToken))
                return null;
            string sentence = RouteTrimRefusals.Sentence(gateToken);
            return sentence.EndsWith(".", StringComparison.Ordinal)
                ? sentence.Substring(0, sentence.Length - 1)
                : sentence;
        }

        /// <summary>The trim form closes itself once its route cannot be trimmed any more:
        /// deleted, dormant, no longer Paused, a run under way, or its mission gone (any
        /// <see cref="RouteTrimService.ApplyGate"/> token). Pure.</summary>
        internal static bool ShouldCloseTrimForm(string gateToken)
        {
            return !string.IsNullOrEmpty(gateToken);
        }

        /// <summary>The ticks as a <c>1</c> / <c>0</c> string, row order (the seam's
        /// <c>ticks=</c>). Pure.</summary>
        internal static string TicksToken(bool[] ticks)
        {
            if (ticks == null || ticks.Length == 0)
                return "-";
            var sb = new StringBuilder(ticks.Length);
            for (int i = 0; i < ticks.Length; i++)
                sb.Append(ticks[i] ? '1' : '0');
            return sb.ToString();
        }

        /// <summary>The muted hint under the result lines: how the boxes work in this form.
        /// Null with no target. Pure.</summary>
        internal static string HintLine(RouteTrimWindowMode mode)
        {
            switch (mode)
            {
                case RouteTrimWindowMode.Create: return CreateHint;
                case RouteTrimWindowMode.Trim: return TrimHint;
                default: return null;
            }
        }

        private static string UpperFirst(string s)
        {
            if (string.IsNullOrEmpty(s))
                return s;
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }

        private static string LowerFirst(string s)
        {
            if (string.IsNullOrEmpty(s))
                return s;
            return char.ToLowerInvariant(s[0]) + s.Substring(1);
        }
    }
}
