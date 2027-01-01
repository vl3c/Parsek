using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// The cargo rows of a route's details block: per delivering stop one row for each resource
    /// and each stored-part type it recorded, with the player's setting for it
    /// (<see cref="RouteCargoSettings"/>). Pure; the window draws the rows from its cached list
    /// and applies a click through <see cref="RouteCargoConfig"/>.
    /// </summary>
    internal static class RouteCargoPresentation
    {
        internal const string DeliverTooltip = "Ticked: each run delivers this. Untick to leave it out.";
        internal const string SlotsLabel = "Slots:";
        internal const string SlotsTooltip =
            "Inventory slots this part may fill at the destination. Runs stop adding it when it fills this many.";
        internal const string FewerSlotsTooltip = "Let this part fill fewer inventory slots at the destination";
        internal const string MoreSlotsTooltip = "Let this part fill more inventory slots at the destination, if there is room";
        internal const string AtFewestReason = "Already at one inventory slot. Untick the part to leave it out";
        internal const string AtMostReason = "Already at the most inventory slots (99)";
        internal const string LeftOutReason = "This part is left out. Tick it to set its inventory slots";

        /// <summary>A row's text after its tick box, with a gap between them: the skin draws the text
        /// against the box (owner 2027-01-01; the link picker's two spaces).</summary>
        internal static string TickText(string label) => "  " + label;

        // Holds "1x Probodobodyne Experiment Control Station", the longest stock name seen in a delivery.
        internal const float ItemWidth = 330f;
        internal const float SlotsLabelWidth = 55f;
        internal const float SlotsValueWidth = 28f;

        internal sealed class Row
        {
            /// <summary>The line that names a stop, over its rows; null on an item row.</summary>
            internal string Heading;
            internal int StopIndex;
            /// <summary>The resource name or the part name.</summary>
            internal string Item;
            internal bool IsPart;
            /// <summary>"LiquidFuel 200.0" or "2x EVA Science Kit": the recorded amount of a run.</summary>
            internal string Label;
            internal bool Deliver;
            internal int Spaces;

            /// <summary>Why the "-" (or the "+") of the slots is greyed; null when it works.</summary>
            internal string StepBlockedReason(int delta)
            {
                if (!Deliver)
                    return LeftOutReason;
                if (RouteCargoSettings.StepSpaces(Spaces, delta) != Spaces)
                    return null;
                return delta < 0 ? AtFewestReason : AtMostReason;
            }
        }

        /// <summary>
        /// The rows of <paramref name="stops"/>: the resources of a stop by name, then its part types
        /// by part name, the variants of a part added up. With more than one delivering stop each stop's
        /// rows follow a line that names it. <paramref name="stopNames"/> is indexed like the stops.
        /// </summary>
        internal static List<Row> BuildRows(
            IReadOnlyList<RouteStop> stops, IReadOnlyList<string> stopNames, Func<string, string> partTitle)
        {
            var byStop = new List<List<Row>>();
            for (int i = 0; stops != null && i < stops.Count; i++)
            {
                List<Row> items = ItemsOf(stops[i], i, partTitle);
                if (items.Count > 0)
                    byStop.Add(items);
            }
            var rows = new List<Row>();
            foreach (List<Row> items in byStop)
            {
                if (byStop.Count > 1)
                {
                    int i = items[0].StopIndex;
                    string name = stopNames != null && i < stopNames.Count ? stopNames[i] : null;
                    rows.Add(new Row
                    {
                        StopIndex = i,
                        Heading = "At " + (string.IsNullOrEmpty(name)
                            ? "stop " + (i + 1).ToString(CultureInfo.InvariantCulture) : name) + ":",
                    });
                }
                rows.AddRange(items);
            }
            return rows;
        }

        private static List<Row> ItemsOf(RouteStop stop, int stopIndex, Func<string, string> partTitle)
        {
            var resources = new List<Row>();
            if (stop?.DeliveryManifest != null)
                foreach (KeyValuePair<string, double> kv in stop.DeliveryManifest)
                    if (!string.IsNullOrEmpty(kv.Key) && kv.Value > 0.0)
                        resources.Add(NewRow(stop, stopIndex, kv.Key, isPart: false,
                            label: kv.Key + " " + kv.Value.ToString("F1", CultureInfo.InvariantCulture)));

            var units = new Dictionary<string, int>(StringComparer.Ordinal);
            if (stop?.InventoryDeliveryManifest != null)
                foreach (InventoryPayloadItem item in stop.InventoryDeliveryManifest)
                {
                    if (string.IsNullOrEmpty(item?.PartName))
                        continue;
                    units.TryGetValue(item.PartName, out int sum);
                    units[item.PartName] = sum + Math.Max(1, item.Quantity);
                }
            var parts = new List<Row>();
            foreach (KeyValuePair<string, int> kv in units)
            {
                string title = partTitle?.Invoke(kv.Key);
                parts.Add(NewRow(stop, stopIndex, kv.Key, isPart: true,
                    label: kv.Value.ToString(CultureInfo.InvariantCulture) + "x "
                        + (string.IsNullOrEmpty(title) ? kv.Key : title)));
            }

            resources.Sort((a, b) => string.CompareOrdinal(a.Item, b.Item));
            parts.Sort((a, b) => string.CompareOrdinal(a.Item, b.Item));
            resources.AddRange(parts);
            return resources;
        }

        private static Row NewRow(RouteStop stop, int stopIndex, string item, bool isPart, string label)
        {
            return new Row
            {
                StopIndex = stopIndex,
                Item = item,
                IsPart = isPart,
                Label = label,
                Deliver = RouteCargoSettings.Delivers(stop, item, isPart),
                Spaces = isPart ? RouteCargoSettings.SpacesFor(stop, item) : 0,
            };
        }
    }
}
