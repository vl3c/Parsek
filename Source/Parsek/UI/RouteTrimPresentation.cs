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

        /// <summary>Drawn in the muted grey: docked time, an always-excluded row, or an
        /// unticked row.</summary>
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
        internal const string TailReason = "The flight after the last undock is never part of a route.";
        internal const string DefaultOriginDockedReason =
            "The time docked at the starting depot is never part of a route.";
        internal const string DockedNeedsPreviousReason =
            "Docked time is waiting time: tick the section before it first.";

        internal const string CreateHint =
            "Untick sections from the top to start the route later, or from the bottom to end it earlier.";
        internal const string TrimHint =
            "Docked time is waiting time: it can be ticked only when the section before it is ticked.";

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
        /// A row's Section text: <c>"Launch from KSC, flight to Depot B"</c>,
        /// <c>"Docked at Depot B"</c>, <c>"Flight from Depot B to Depot A"</c>,
        /// <c>"Mining and refining on Minmus"</c>, <c>"After undocking from Depot A"</c>.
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
                    return "Docked at " + Name(row.ToEndpoint, endpointName)
                        + RouteCreationFormatters.ConnectionKindSuffix(row.ConnectionKind);
                case RouteTrimSectionKind.Flight:
                    return "Flight from " + Name(row.FromEndpoint, endpointName)
                        + " to " + Name(row.ToEndpoint, endpointName);
                case RouteTrimSectionKind.Mining:
                    return string.IsNullOrEmpty(row.BodyName)
                        ? "Mining and refining"
                        : "Mining and refining on " + row.BodyName;
                case RouteTrimSectionKind.Tail:
                    return "After undocking from " + Name(row.FromEndpoint, endpointName);
                default:
                    return string.Empty;
            }
        }

        private static string LaunchLegLabel(RouteTrimSection row, Func<RouteEndpoint, string> endpointName)
        {
            string to = Name(row.ToEndpoint, endpointName);
            switch (row.Origin.Kind)
            {
                case RouteCreationFormatters.RouteOriginKind.Ksc:
                    return "Launch from " + RouteCreationFormatters.FormatOriginName(row.Origin, false, "KSC")
                        + ", flight to " + to;
                case RouteCreationFormatters.RouteOriginKind.Depot:
                    return "Flight from " + RouteCreationFormatters.FormatDepotIdentity(row.Origin) + " to " + to;
                case RouteCreationFormatters.RouteOriginKind.Harvest:
                    return "Mining, then the flight to " + to;
                default:
                    return "Flight to " + to;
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
        /// A row's Cargo text: what a docked stop loads and delivers
        /// (<c>"loads 154.4 LiquidFuel; delivers 200.0 LiquidFuel"</c>), what a mining stretch
        /// makes, the Tail's fixed note, empty for a flight. Pure.
        /// </summary>
        internal static string CargoText(RouteTrimSection row, Func<string, string> partTitle)
        {
            if (row == null)
                return string.Empty;
            switch (row.Kind)
            {
                case RouteTrimSectionKind.DockedStop:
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
            if (row.Kind == RouteTrimSectionKind.Tail)
                return TailReason;
            if (row.AlwaysExcluded)
                return row.IsDefaultOrigin ? DefaultOriginDockedReason : TailReason;
            return DockedNeedsPreviousReason;
        }

        /// <summary>
        /// Every row as the window draws it: the texts, the hover (label, cargo and any
        /// reason the box is greyed or the row cannot start or end a route) and the tick
        /// state. Built when the rows or the ticks change, never per frame. Pure.
        /// </summary>
        internal static List<RouteTrimRowView> BuildRows(
            List<RouteTrimSection> rows, bool[] ticks,
            Func<RouteEndpoint, string> endpointName, Func<string, string> partTitle,
            Func<double, string> formatDate)
        {
            var views = new List<RouteTrimRowView>();
            if (rows == null)
                return views;
            for (int i = 0; i < rows.Count; i++)
            {
                RouteTrimSection row = rows[i];
                bool ticked = ticks != null && i < ticks.Length && ticks[i];
                string reason = DisabledReason(rows, ticks, i);
                var view = new RouteTrimRowView
                {
                    Label = SectionLabel(row, endpointName),
                    Starts = formatDate != null ? formatDate(row.StartUT) : row.StartUT.ToString("F0", IC),
                    Takes = RouteCreationFormatters.FormatTransitTime(row.DurationSeconds),
                    Cargo = CargoText(row, partTitle),
                    Ticked = ticked,
                    Tickable = reason == null,
                    DisabledReason = reason,
                    Greyed = !ticked || row.Kind == RouteTrimSectionKind.DockedStop || row.AlwaysExcluded,
                };
                view.Hover = BuildRowHover(row, view);
                views.Add(view);
            }
            return views;
        }

        private static string BuildRowHover(RouteTrimSection row, RouteTrimRowView view)
        {
            var sb = new StringBuilder(view.Label ?? string.Empty);
            if (!string.IsNullOrEmpty(view.Cargo) && row.Kind != RouteTrimSectionKind.Tail)
                sb.Append(": ").Append(view.Cargo);
            sb.Append('.');
            if (view.DisabledReason != null)
                sb.Append(' ').Append(view.DisabledReason);
            else if (row.Kind == RouteTrimSectionKind.Flight && !row.CanStartHere && !row.IsDefaultOrigin
                     && !string.IsNullOrEmpty(row.StartRefusal))
                sb.Append(" A route cannot start here: ")
                  .Append(LowerFirst(RouteTrimRefusals.Sentence(row.StartRefusal)));
            return sb.ToString();
        }

        // ------------------------------------------------------------------ result lines

        /// <summary>
        /// One result sentence for a preview: <c>"Now: KSC -&gt; Depot A. Delivers 200.0
        /// LiquidFuel to Depot A. One run takes 3d 5h."</c> Null for a null or refused
        /// preview (the caller shows the refusal instead). Pure.
        /// </summary>
        internal static string SummaryLine(string prefix, RouteTrimPreview preview, Func<string, string> partTitle)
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
              .Append('.');
            return sb.ToString();
        }

        /// <summary>
        /// The line under the rows for the current ticks: the selection's refusal, the
        /// preview's refusal, or the preview's summary (<c>"After trim: ..."</c> in the trim
        /// form, <c>"Route: ..."</c> in the create form). <paramref name="refused"/> is true
        /// for a refusal sentence. Pure.
        /// </summary>
        internal static string ResultLine(RouteTrimWindowMode mode, RouteTrimSelection selection,
            RouteTrimPreview preview, Func<string, string> partTitle, out bool refused)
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
            return SummaryLine(mode == RouteTrimWindowMode.Create ? RoutePrefix : AfterPrefix, preview, partTitle);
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
        /// Why Apply / Create Paused / Create and Activate is greyed, or null when it is live:
        /// no target, the selection's refusal, the preview's refusal, and for Apply a choice
        /// equal to the route's current trim (an apply would only write a history row). Pure.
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
            if (mode == RouteTrimWindowMode.Trim && SameChoice(selection.Choice, currentChoice))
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
