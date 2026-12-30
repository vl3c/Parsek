using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Reads and changes the loaded ScrapYard mod's store of used parts and its build counts
    /// (todo SCRAPYARD-PARTS-LOST-AFTER-A-REWIND), by reflection. Shapes read from its source,
    /// version 2.2.2.1 and the newer source on GitHub: <c>ScrapYard.ScrapYard</c> (a scenario)
    /// with <c>Instance</c>, <c>TheInventory</c> (<c>PartInventory</c>) and <c>PartTracker</c>.
    /// </summary>
    internal sealed class ScrapYardLive
    {
        internal const string Tag = "ScrapYard";
        internal const string AssemblyName = "ScrapYard";
        internal const string InventoryTypeName = "ScrapYard.PartInventory";
        internal const string PartTypeName = "ScrapYard.InventoryPart";
        internal const string TrackerTypeName = "ScrapYard.PartTracker";

        private const BindingFlags Members = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private static readonly object[] NoArgs = new object[0];

        private readonly Type partType;
        private readonly Type trackObjectType;
        private readonly PropertyInfo instance;
        private readonly PropertyInfo theInventory;
        private readonly PropertyInfo partTracker;
        private readonly PropertyInfo inventoryEnabled;
        private readonly FieldInfo internalInventory;
        private readonly MethodInfo addPart;
        private readonly MethodInfo removePart;
        private readonly ConstructorInfo newPart;
        private readonly PropertyInfo partName;
        private readonly PropertyInfo partId;
        private readonly PropertyInfo partState;
        private readonly PropertyInfo trackerModule;
        private readonly PropertyInfo timesRecovered;
        private readonly PropertyInfo trackerEnabled;
        private readonly FieldInfo buildTracker;
        private readonly FieldInfo[] counters;

        // A part in the store keeps its id and its count of recoveries, so each is read once.
        private Dictionary<object, KeyValuePair<uint, int>> partKeys =
            new Dictionary<object, KeyValuePair<uint, int>>(ByReference.Instance);

        private ScrapYardLive(Type scenario, Type inventory, Type part, Type tracker)
        {
            partType = part;
            instance = scenario.GetProperty("Instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            theInventory = scenario.GetProperty("TheInventory", Members);
            partTracker = scenario.GetProperty("PartTracker", Members);
            inventoryEnabled = inventory.GetProperty("InventoryEnabled", Members);
            internalInventory = inventory.GetField("internalInventory", Members);
            addPart = inventory.GetMethod("AddPart", Members, null, new[] { part }, null);
            removePart = inventory.GetMethod("RemovePart", Members, null, new[] { typeof(uint) }, null);
            newPart = part.GetConstructor(Members, null, Type.EmptyTypes, null);
            partName = part.GetProperty("Name", Members);
            partId = part.GetProperty("ID", Members);
            partState = part.GetProperty("State", Members);
            trackerModule = part.GetProperty("TrackerModule", Members);
            timesRecovered = trackerModule?.PropertyType.GetProperty("TimesRecovered", Members);
            trackerEnabled = tracker.GetProperty("TrackerEnabled", Members);
            buildTracker = tracker.GetField("_buildTracker", Members);
            trackObjectType = tracker.GetNestedType("TrackObject", BindingFlags.Public | BindingFlags.NonPublic);
            counters = new FieldInfo[ScrapYardBuilds.CounterNames.Length];
            for (int i = 0; i < counters.Length; i++)
                counters[i] = trackObjectType?.GetField(ScrapYardBuilds.CounterNames[i], Members);
        }

        /// <summary>The binding to the loaded mod, or null when it is not loaded or has another
        /// shape (one Warn naming what is missing).</summary>
        internal static ScrapYardLive TryBind()
        {
            Type scenario = AccessTools.TypeByName("ScrapYard.ScrapYard");
            if (scenario == null && !LoadedMods.IsLoaded(AssemblyName))
                return null;
            return Bind(scenario,
                AccessTools.TypeByName(InventoryTypeName),
                AccessTools.TypeByName(PartTypeName),
                AccessTools.TypeByName(TrackerTypeName));
        }

        internal static ScrapYardLive Bind(Type scenario, Type inventory, Type part, Type tracker)
        {
            string missing;
            ScrapYardLive live = null;
            if (scenario == null || inventory == null || part == null || tracker == null)
                missing = "a type";
            else
            {
                live = new ScrapYardLive(scenario, inventory, part, tracker);
                missing = live.Missing();
            }
            if (missing.Length == 0)
            {
                ParsekLog.Info(Tag, "ScrapYard found - its used parts and build counts follow the timeline");
                return live;
            }
            ParsekLog.Warn(Tag, "ScrapYard is loaded but Parsek cannot read it, missing: " + missing
                + " - its used parts and build counts go back with a rewind and do not return");
            return null;
        }

        private string Missing()
        {
            var names = new List<string>();
            if (instance == null) names.Add("Instance");
            if (theInventory == null) names.Add("TheInventory");
            if (partTracker == null) names.Add("PartTracker");
            if (inventoryEnabled == null) names.Add("InventoryEnabled");
            if (internalInventory == null || !typeof(IEnumerable).IsAssignableFrom(internalInventory.FieldType))
                names.Add("internalInventory");
            if (addPart == null) names.Add("AddPart");
            if (removePart == null) names.Add("RemovePart");
            if (newPart == null) names.Add("InventoryPart()");
            if (partName == null) names.Add("InventoryPart.Name");
            if (partId == null || partId.PropertyType != typeof(uint)) names.Add("InventoryPart.ID");
            if (partState == null || !partState.CanWrite) names.Add("InventoryPart.State");
            if (timesRecovered == null || timesRecovered.PropertyType != typeof(int)) names.Add("TimesRecovered");
            if (trackerEnabled == null) names.Add("TrackerEnabled");
            if (buildTracker == null || !typeof(IDictionary).IsAssignableFrom(buildTracker.FieldType))
                names.Add("_buildTracker");
            for (int i = 0; i < counters.Length; i++)
                if (counters[i] == null || counters[i].FieldType != typeof(int))
                    names.Add(ScrapYardBuilds.CounterNames[i]);
            return string.Join(", ", names.ToArray());
        }

        /// <summary>The mod's scenario of this scene; null between two scenes and before its own
        /// start (its settings read through this instance).</summary>
        internal object Scenario()
        {
            object scenario = instance.GetValue(null, null);
            return scenario == null || IsDestroyed(scenario) ? null : scenario;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsDestroyed(object scenario)
        {
            var unity = scenario as UnityEngine.Object;
            return !ReferenceEquals(unity, null) && unity == null;
        }

        internal bool InventoryEnabled(object scenario) =>
            (bool)inventoryEnabled.GetValue(theInventory.GetValue(scenario, null), null);

        internal bool TrackerEnabled(object scenario) =>
            (bool)trackerEnabled.GetValue(partTracker.GetValue(scenario, null), null);

        /// <summary>The parts in the store by id. Reads the store itself, so it also answers
        /// while the mod loads, before its settings can be read.</summary>
        internal Dictionary<uint, ScrapYardPart> ReadParts(object scenario)
        {
            var parts = new Dictionary<uint, ScrapYardPart>();
            var keys = new Dictionary<object, KeyValuePair<uint, int>>(ByReference.Instance);
            foreach (object part in (IEnumerable)internalInventory.GetValue(theInventory.GetValue(scenario, null)))
            {
                if (part == null)
                    continue;
                KeyValuePair<uint, int> key;
                if (!partKeys.TryGetValue(part, out key))
                    key = new KeyValuePair<uint, int>((uint)partId.GetValue(part, null),
                        (int)timesRecovered.GetValue(trackerModule.GetValue(part, null), null));
                keys[part] = key;
                parts[key.Key] = new ScrapYardPart { Times = key.Value, Source = part };
            }
            partKeys = keys;
            return parts;
        }

        /// <summary>The mod's own node of a part, as text.</summary>
        internal string ReadNode(object part)
        {
            return ((ConfigNode)partState.GetValue(part, null))?.ToString();
        }

        /// <summary>Puts a part of a row back into the store.</summary>
        internal bool Store(object scenario, string node)
        {
            ConfigNode parsed = string.IsNullOrEmpty(node) ? null : ConfigNode.Parse(node);
            if (parsed == null || parsed.nodes.Count == 0)
                return false;
            object part = newPart.Invoke(NoArgs);
            partState.SetValue(part, parsed.nodes[0], null);
            return addPart.Invoke(theInventory.GetValue(scenario, null), new[] { part }) != null;
        }

        internal bool Take(object scenario, uint id)
        {
            return removePart.Invoke(theInventory.GetValue(scenario, null), new object[] { id }) != null;
        }

        /// <summary>The mod's counters by part type (<see cref="ScrapYardBuilds.CounterNames"/>).</summary>
        internal Dictionary<string, int[]> ReadCounts(object scenario)
        {
            var counts = new Dictionary<string, int[]>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in Tracked(scenario))
            {
                var values = new int[counters.Length];
                for (int i = 0; i < counters.Length; i++)
                    values[i] = (int)counters[i].GetValue(entry.Value);
                counts[(string)partName.GetValue(entry.Key, null)] = values;
            }
            return counts;
        }

        /// <summary>One number that moves with every counted build, for a cheap look: each part
        /// of a build is one use of its type.</summary>
        internal long ReadUses(object scenario)
        {
            long uses = 0;
            FieldInfo total = counters[3];
            foreach (DictionaryEntry entry in Tracked(scenario))
                uses += (int)total.GetValue(entry.Value);
            return uses;
        }

        /// <summary>Raises the mod's counters to <paramref name="counts"/>, never lowers one.
        /// Returns how many part types changed.</summary>
        internal int RaiseCounts(object scenario, Dictionary<string, int[]> counts)
        {
            IDictionary tracked = Tracked(scenario);
            var byName = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in tracked)
                byName[(string)partName.GetValue(entry.Key, null)] = entry.Value;
            int changed = 0;
            foreach (KeyValuePair<string, int[]> kv in counts)
            {
                object track;
                if (!byName.TryGetValue(kv.Key, out track))
                {
                    var node = new ConfigNode(partType.FullName);
                    node.AddValue("_name", kv.Key);
                    node.AddValue("_dryCost", "0");
                    node.AddValue("_timesRecovered", "0");
                    node.AddValue("_inventoried", "False");
                    object part = newPart.Invoke(NoArgs);
                    partState.SetValue(part, node, null);
                    tracked[part] = track = Activator.CreateInstance(trackObjectType);
                }
                bool raised = false;
                for (int i = 0; i < counters.Length; i++)
                    if ((int)counters[i].GetValue(track) < kv.Value[i])
                    {
                        counters[i].SetValue(track, kv.Value[i]);
                        raised = true;
                    }
                if (raised)
                    changed++;
            }
            if (changed > 0)
                ParsekLog.Info(Tag, "build counts raised for " + changed.ToString(IC) + " part type(s)");
            return changed;
        }

        private IDictionary Tracked(object scenario) =>
            (IDictionary)buildTracker.GetValue(partTracker.GetValue(scenario, null));

        private sealed class ByReference : IEqualityComparer<object>
        {
            internal static readonly ByReference Instance = new ByReference();
            bool IEqualityComparer<object>.Equals(object x, object y) => ReferenceEquals(x, y);
            int IEqualityComparer<object>.GetHashCode(object obj) => RuntimeHelpers.GetHashCode(obj);
        }
    }
}
