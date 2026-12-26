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
    /// Reads and raises what the loaded ResearchBodies mod knows about each planet (todo
    /// RESEARCHBODIES-SUPPORT), by reflection on its public members, version 1.13.0:
    /// <c>ResearchBodies.ResearchBodies.APIReady</c> / <c>Instance</c> / <c>Enabled</c>,
    /// <c>Database.instance.CelestialBodies</c> (one <c>CelestialBodyInfo</c> per planet with
    /// <c>isResearched</c>, <c>researchState</c> and <c>ignore</c>, known from the start) and
    /// <c>ResearchBodiesController.instance</c>, which turns a value into the stock discovery
    /// level and the map picture.
    /// </summary>
    internal sealed class ResearchBodiesLive
    {
        internal const string Tag = "ResearchBodies";
        internal const string AssemblyName = "ResearchBodies";

        private const BindingFlags StaticMembers =
            BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
        private const BindingFlags InstanceMembers =
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly FieldInfo apiReady;
        private readonly FieldInfo scenarioInstance;
        private readonly PropertyInfo enabled;
        private readonly FieldInfo databaseInstance;
        private readonly FieldInfo celestialBodies;
        private readonly FieldInfo isResearched;
        private readonly FieldInfo researchState;
        private readonly FieldInfo ignore;
        private readonly FieldInfo controllerInstance;
        private readonly MethodInfo setDiscoveryLevel;
        private readonly MethodInfo setContractWeight;
        private readonly MethodInfo mapEntered;

        private ResearchBodiesLive(Type scenario, Type database, Type info, Type controller)
        {
            apiReady = scenario.GetField("APIReady", StaticMembers);
            scenarioInstance = scenario.GetField("Instance", StaticMembers);
            enabled = scenario.GetProperty("Enabled", StaticMembers);
            databaseInstance = database.GetField("instance", StaticMembers);
            celestialBodies = database.GetField("CelestialBodies", InstanceMembers);
            isResearched = info.GetField("isResearched", InstanceMembers);
            researchState = info.GetField("researchState", InstanceMembers);
            ignore = info.GetField("ignore", InstanceMembers);
            controllerInstance = controller.GetField("instance", StaticMembers);
            setDiscoveryLevel = controller.GetMethod("SetIndividualBodyDiscoveryLevel", InstanceMembers);
            setContractWeight = controller.GetMethod("setCBContractWeight", StaticMembers);
            mapEntered = controller.GetMethod("onMapEntered", InstanceMembers);
        }

        /// <summary>The binding to the loaded mod, or null when it is not loaded or has another
        /// shape (one Warn naming what is missing).</summary>
        internal static ResearchBodiesLive TryBind()
        {
            Type scenario = AccessTools.TypeByName("ResearchBodies.ResearchBodies");
            if (scenario == null && !LoadedMods.IsLoaded(AssemblyName))
                return null;
            return Bind(scenario,
                AccessTools.TypeByName("ResearchBodies.Database"),
                AccessTools.TypeByName("ResearchBodies.CelestialBodyInfo"),
                AccessTools.TypeByName("ResearchBodies.ResearchBodiesController"));
        }

        internal static ResearchBodiesLive Bind(Type scenario, Type database, Type info, Type controller)
        {
            string missing;
            ResearchBodiesLive live = null;
            if (scenario == null || database == null || info == null || controller == null)
                missing = "a type";
            else
            {
                live = new ResearchBodiesLive(scenario, database, info, controller);
                missing = live.Missing();
            }
            if (missing.Length == 0)
                return live;
            ParsekLog.Warn(Tag, "ResearchBodies is loaded but Parsek cannot read it, missing: " + missing
                + " - planets found before a rewind will not come back at their date");
            return null;
        }

        private string Missing()
        {
            var names = new List<string>();
            if (apiReady == null) names.Add("APIReady");
            if (scenarioInstance == null) names.Add("Instance");
            if (enabled == null) names.Add("Enabled");
            if (databaseInstance == null) names.Add("Database.instance");
            if (celestialBodies == null) names.Add("Database.CelestialBodies");
            if (isResearched == null || isResearched.FieldType != typeof(bool)) names.Add("isResearched");
            if (researchState == null || researchState.FieldType != typeof(int)) names.Add("researchState");
            if (ignore == null || ignore.FieldType != typeof(bool)) names.Add("ignore");
            if (controllerInstance == null) names.Add("ResearchBodiesController.instance");
            if (setDiscoveryLevel == null || setDiscoveryLevel.GetParameters().Length != 1)
                names.Add("SetIndividualBodyDiscoveryLevel");
            return string.Join(", ", names.ToArray());
        }

        /// <summary>
        /// Every planet the mod hides at the start and knows something about, by body name.
        /// False when its data is not the loaded save's: between two scenes, before its own load
        /// ran, or with the mod switched off in this save.
        /// </summary>
        internal bool TryRead(out Dictionary<string, ResearchBodiesProgress> state)
        {
            state = null;
            IDictionary bodies = LiveBodies();
            if (bodies == null)
                return false;
            state = new Dictionary<string, ResearchBodiesProgress>(StringComparer.Ordinal);
            foreach (DictionaryEntry entry in bodies)
            {
                string name = BodyName(entry.Key);
                if (name == null || entry.Value == null || (bool)ignore.GetValue(entry.Value))
                    continue;
                ResearchBodiesProgress p = ReadInfo(entry.Value);
                if (!p.IsNothing)
                    state[name] = p;
            }
            return true;
        }

        /// <summary>
        /// Raises each planet to what <paramref name="known"/> holds, never lowers one, and shows
        /// it. Returns how many changed; 0 also when the mod is not live.
        /// </summary>
        internal int RaiseTo(IDictionary<string, ResearchBodiesProgress> known)
        {
            IDictionary bodies = known == null || known.Count == 0 ? null : LiveBodies();
            if (bodies == null)
                return 0;
            var changed = new List<string>();
            var raised = new List<DictionaryEntry>();
            foreach (DictionaryEntry entry in bodies)
            {
                string name = BodyName(entry.Key);
                ResearchBodiesProgress want;
                if (name == null || entry.Value == null || (bool)ignore.GetValue(entry.Value)
                    || !known.TryGetValue(name, out want))
                    continue;
                ResearchBodiesProgress live = ReadInfo(entry.Value);
                if (live.Covers(want))
                    continue;
                ResearchBodiesProgress next = ResearchBodiesProgress.Merge(live, want);
                // Found before the percentage: the mod's level setter never returns for a hidden
                // planet above 10%.
                isResearched.SetValue(entry.Value, next.Found);
                researchState.SetValue(entry.Value, next.Percent);
                raised.Add(entry);
                changed.Add(name + " " + live.Encode() + " -> " + next.Encode());
            }
            for (int i = 0; i < raised.Count; i++)
                Show(raised[i]);
            if (raised.Count > 0)
            {
                RefreshMap();
                ParsekLog.Info(Tag, "Planet knowledge brought back: planets=" + raised.Count.ToString(IC)
                    + " [" + string.Join("; ", changed.ToArray()) + "]");
            }
            return raised.Count;
        }

        /// <summary>The planets still hidden, by body name; empty when the mod is not live.</summary>
        internal List<string> HiddenPlanets()
        {
            var hidden = new List<string>();
            IDictionary bodies = LiveBodies();
            if (bodies == null)
                return hidden;
            foreach (DictionaryEntry entry in bodies)
            {
                string name = BodyName(entry.Key);
                if (name != null && entry.Value != null && !(bool)ignore.GetValue(entry.Value)
                    && ReadInfo(entry.Value).IsNothing)
                    hidden.Add(name);
            }
            return hidden;
        }

        /// <summary>Test seam: puts one planet at exactly <paramref name="value"/>, down too, as a
        /// load of an older save does.</summary>
        internal bool SetForTesting(string bodyName, ResearchBodiesProgress value)
        {
            IDictionary bodies = LiveBodies();
            if (bodies == null)
                return false;
            foreach (DictionaryEntry entry in bodies)
            {
                if (BodyName(entry.Key) != bodyName || entry.Value == null)
                    continue;
                isResearched.SetValue(entry.Value, value.Found);
                researchState.SetValue(entry.Value, value.Percent);
                Show(entry);
                return true;
            }
            return false;
        }

        private ResearchBodiesProgress ReadInfo(object info)
        {
            return ResearchBodiesProgress.Of((bool)isResearched.GetValue(info), (int)researchState.GetValue(info));
        }

        private IDictionary LiveBodies()
        {
            // Enabled reads through Instance, so the order matters.
            if (!(bool)apiReady.GetValue(null) || !IsAlive(scenarioInstance.GetValue(null))
                || !(bool)enabled.GetValue(null, null))
                return null;
            object database = databaseInstance.GetValue(null);
            return IsAlive(database) ? celestialBodies.GetValue(database) as IDictionary : null;
        }

        /// <summary>Unity's own null check: the mod never clears its controller field, so a
        /// destroyed one is still there.</summary>
        private static bool IsAlive(object target)
        {
            var unityObject = target as UnityEngine.Object;
            return (object)unityObject != null ? unityObject != null : target != null;
        }

        private static string BodyName(object key)
        {
            var body = key as CelestialBody;
            return (object)body != null && !string.IsNullOrEmpty(body.bodyName) ? body.bodyName : null;
        }

        /// <summary>The mod's own setters for one planet. With no controller in this scene its
        /// next one shows every planet when it starts.</summary>
        private void Show(DictionaryEntry entry)
        {
            object controller = controllerInstance.GetValue(null);
            if (!IsAlive(controller))
                return;
            object pair = Activator.CreateInstance(
                setDiscoveryLevel.GetParameters()[0].ParameterType, entry.Key, entry.Value);
            if (setContractWeight != null && setContractWeight.GetParameters().Length == 2)
                setContractWeight.Invoke(null, new[] { pair, (object)false });
            setDiscoveryLevel.Invoke(controller, new[] { pair });
        }

        private void RefreshMap()
        {
            object controller = controllerInstance.GetValue(null);
            if (mapEntered == null || !IsAlive(controller))
                return;
            // Its coroutine waits for the map's icons, so only where a map is drawn.
            if (IsMapDrawn())
                mapEntered.Invoke(controller, null);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsMapDrawn()
        {
            return HighLogic.LoadedScene == GameScenes.TRACKSTATION || MapView.MapIsEnabled;
        }
    }
}
