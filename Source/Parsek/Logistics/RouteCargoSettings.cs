using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// What the player chose for the cargo of one delivering stop (owner rulings 2026-12-27): per
    /// recorded resource and per stored-part TYPE (the KSP part name, every variant together)
    /// whether the route delivers it there, and per part type how many inventory spaces that type
    /// may fill at the destination. <see cref="RouteStop.CargoSettings"/> is null while nothing is
    /// set, and an item with no entry delivers, a part into <see cref="DefaultSpaces"/>, so a route
    /// saved before the settings existed reads the same as a new one.
    ///
    /// <para>The planner (<see cref="RouteDeliveryPlanner"/>) is the only place that applies the
    /// number of spaces; the launch check, the claims of ships under way and the window read it
    /// through that planner.</para>
    /// </summary>
    internal sealed class RouteCargoSettings
    {
        internal const int DefaultSpaces = 1;
        internal const int MaxSpaces = 99;

        internal const string NodeName = "CARGO_SETTING";
        private const string ResourceKey = "resource";
        private const string PartKey = "part";
        private const string DeliverKey = "deliver";
        private const string SpacesKey = "spaces";

        private readonly HashSet<string> resourcesLeftOut = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> partsLeftOut = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> spacesByPart = new Dictionary<string, int>(StringComparer.Ordinal);

        internal bool IsDefault => resourcesLeftOut.Count == 0 && partsLeftOut.Count == 0 && spacesByPart.Count == 0;

        internal static int ClampSpaces(int spaces) => Math.Max(1, Math.Min(MaxSpaces, spaces));

        /// <summary>The number of spaces one press of - (-1) or + (+1) gives.</summary>
        internal static int StepSpaces(int spaces, int delta) => ClampSpaces(spaces + delta);

        /// <summary>True when <paramref name="stop"/> receives the item: a resource by name, or a
        /// stored part by its part name.</summary>
        internal static bool Delivers(RouteStop stop, string name, bool isPart)
        {
            RouteCargoSettings set = stop?.CargoSettings;
            return set == null || string.IsNullOrEmpty(name)
                || !(isPart ? set.partsLeftOut : set.resourcesLeftOut).Contains(name);
        }

        /// <summary>How many inventory spaces stored parts named <paramref name="partName"/> may
        /// fill at <paramref name="stop"/>'s destination.</summary>
        internal static int SpacesFor(RouteStop stop, string partName)
        {
            return stop?.CargoSettings != null && !string.IsNullOrEmpty(partName)
                && stop.CargoSettings.spacesByPart.TryGetValue(partName, out int spaces)
                    ? spaces : DefaultSpaces;
        }

        /// <summary>Sets whether the item is delivered; true when that changed anything.</summary>
        internal static bool SetDelivers(RouteStop stop, string name, bool isPart, bool deliver)
        {
            if (stop == null || string.IsNullOrEmpty(name) || Delivers(stop, name, isPart) == deliver)
                return false;
            RouteCargoSettings set = stop.CargoSettings ?? (stop.CargoSettings = new RouteCargoSettings());
            HashSet<string> leftOut = isPart ? set.partsLeftOut : set.resourcesLeftOut;
            if (deliver)
                leftOut.Remove(name);
            else
                leftOut.Add(name);
            DropWhenDefault(stop);
            return true;
        }

        /// <summary>Sets the number of inventory spaces of a part type (clamped to 1 to
        /// <see cref="MaxSpaces"/>); true when that changed anything.</summary>
        internal static bool SetSpaces(RouteStop stop, string partName, int spaces)
        {
            spaces = ClampSpaces(spaces);
            if (stop == null || string.IsNullOrEmpty(partName) || SpacesFor(stop, partName) == spaces)
                return false;
            RouteCargoSettings set = stop.CargoSettings ?? (stop.CargoSettings = new RouteCargoSettings());
            if (spaces == DefaultSpaces)
                set.spacesByPart.Remove(partName);
            else
                set.spacesByPart[partName] = spaces;
            DropWhenDefault(stop);
            return true;
        }

        private static void DropWhenDefault(RouteStop stop)
        {
            if (stop.CargoSettings.IsDefault)
                stop.CargoSettings = null;
        }

        /// <summary>The resources <paramref name="stop"/> receives: the recorded ones less those
        /// left out (the recorded dictionary itself when none is).</summary>
        internal static Dictionary<string, double> DeliveredResources(RouteStop stop)
        {
            if (stop?.CargoSettings == null || stop.DeliveryManifest == null)
                return stop?.DeliveryManifest;
            var kept = new Dictionary<string, double>();
            foreach (KeyValuePair<string, double> kv in stop.DeliveryManifest)
                if (Delivers(stop, kv.Key, isPart: false))
                    kept[kv.Key] = kv.Value;
            return kept;
        }

        /// <summary>The stored parts <paramref name="stop"/> receives: the recorded ones less
        /// those left out (the recorded list itself when none is).</summary>
        internal static List<InventoryPayloadItem> DeliveredParts(RouteStop stop)
        {
            if (stop?.CargoSettings == null || stop.InventoryDeliveryManifest == null)
                return stop?.InventoryDeliveryManifest;
            return stop.InventoryDeliveryManifest.FindAll(
                item => item == null || Delivers(stop, item.PartName, isPart: true));
        }

        // ------------------------------------------------------------------
        // Codec: one CARGO_SETTING child of the STOP per item that is not at its default
        // ------------------------------------------------------------------

        internal static void Serialize(ConfigNode stopNode, RouteStop stop, CultureInfo ic)
        {
            RouteCargoSettings set = stop.CargoSettings;
            if (set == null)
                return;
            foreach (string name in Sorted(set.resourcesLeftOut))
            {
                ConfigNode n = stopNode.AddNode(NodeName);
                n.AddValue(ResourceKey, name);
                n.AddValue(DeliverKey, "False");
            }
            var parts = new HashSet<string>(set.partsLeftOut, StringComparer.Ordinal);
            parts.UnionWith(set.spacesByPart.Keys);
            foreach (string name in Sorted(parts))
            {
                ConfigNode n = stopNode.AddNode(NodeName);
                n.AddValue(PartKey, name);
                if (set.partsLeftOut.Contains(name))
                    n.AddValue(DeliverKey, "False");
                if (set.spacesByPart.TryGetValue(name, out int spaces))
                    n.AddValue(SpacesKey, spaces.ToString(ic));
            }
        }

        internal static void Deserialize(ConfigNode stopNode, RouteStop stop, CultureInfo ic)
        {
            foreach (ConfigNode n in stopNode.GetNodes(NodeName))
            {
                string resource = n.GetValue(ResourceKey);
                string part = n.GetValue(PartKey);
                bool isPart = string.IsNullOrEmpty(resource);
                string name = isPart ? part : resource;
                if (bool.TryParse(n.GetValue(DeliverKey), out bool deliver))
                    SetDelivers(stop, name, isPart, deliver);
                if (isPart && int.TryParse(n.GetValue(SpacesKey), NumberStyles.Integer, ic, out int spaces))
                    SetSpaces(stop, name, spaces);
            }
        }

        /// <summary>Adds what is set on <paramref name="stop"/> to <paramref name="entries"/>, each as
        /// <c>&lt;stop index&gt;:&lt;item&gt;=&lt;off or the number of spaces&gt;</c>.</summary>
        internal static void Describe(RouteStop stop, int stopIndex, List<string> entries)
        {
            RouteCargoSettings set = stop?.CargoSettings;
            if (set == null)
                return;
            string at = stopIndex.ToString(CultureInfo.InvariantCulture) + ":";
            foreach (string name in Sorted(set.resourcesLeftOut))
                entries.Add(at + name + "=off");
            foreach (string name in Sorted(set.partsLeftOut))
                entries.Add(at + name + "=off");
            foreach (string name in Sorted(set.spacesByPart.Keys))
                entries.Add(at + name + "=" + set.spacesByPart[name].ToString(CultureInfo.InvariantCulture));
        }

        private static List<string> Sorted(IEnumerable<string> names)
        {
            var list = new List<string>(names);
            list.Sort(StringComparer.Ordinal);
            return list;
        }
    }
}
