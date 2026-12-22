using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// ResearchBodies hooks (planets hidden until they are found), resolved by type name so
    /// Parsek has no compile-time reference to the mod. Shapes read from its source, version
    /// 1.13.0 (docs/dev/mod-compatibility-notes.md, "ResearchBodies"):
    /// <list type="bullet">
    /// <item><c>private void ResearchBodiesController.ProcessVesselToSOI(CelestialBody, Vessel)</c>:
    /// the one place a vessel finds a planet. Both of its callers reach it: the SOI change event
    /// and the walk over every vessel at each scene start.</item>
    /// <item><c>public static bool FoundBody(int, CelestialBody, out bool, out CelestialBody)</c>,
    /// <c>public static bool Research(CelestialBody, int)</c>, <c>public static void
    /// LaunchResearchPlan(CelestialBody)</c>, <c>public static void
    /// StopResearchPlan(CelestialBody)</c>: every method that pays or charges.</item>
    /// </list>
    /// When the mod is not loaded each patch class's <c>Prepare</c> answers false and Harmony
    /// skips it without an error.
    /// </summary>
    internal static class ResearchBodiesCompat
    {
        internal const string Tag = "ResearchBodies";
        internal const string ModName = "ResearchBodies";
        internal const string ControllerTypeName = "ResearchBodies.ResearchBodiesController";
        internal const string ProcessVesselMethod = "ProcessVesselToSOI";
        internal const string StopPlanMethod = "StopResearchPlan";

        /// <summary>The methods that pay or charge and take the planet first.</summary>
        internal static readonly string[] PlanetFirstMethods =
            { ProcessVesselMethod, "Research", "LaunchResearchPlan", StopPlanMethod };

        /// <summary>The ones that take it second.</summary>
        internal static readonly string[] PlanetSecondMethods = { "FoundBody" };

        private static bool absenceLogged;

        internal static Type ResolveController()
        {
            return AccessTools.TypeByName(ControllerTypeName);
        }

        /// <summary>The Prepare answer: the mod is loaded. Logs its absence once.</summary>
        internal static bool IsLoaded(string patchName)
        {
            if (ResolveController() != null)
                return true;
            if (!absenceLogged)
            {
                absenceLogged = true;
                ParsekLog.Verbose(Tag, "ResearchBodies not loaded - " + patchName
                    + " and the other ResearchBodies hooks are skipped");
            }
            return false;
        }

        /// <summary><c>ProcessVesselToSOI(CelestialBody, Vessel)</c> on
        /// <paramref name="controller"/>, or null.</summary>
        internal static MethodInfo ResolveProcessVessel(Type controller)
        {
            if (controller == null)
                return null;
            return AccessTools.DeclaredMethod(controller, ProcessVesselMethod,
                new[] { typeof(CelestialBody), typeof(Vessel) });
        }

        /// <summary>The declared methods named in <paramref name="names"/> whose argument
        /// <paramref name="bodyIndex"/> is a planet; <paramref name="missing"/> gets the names
        /// with none.</summary>
        internal static List<MethodBase> FindMoneyMethods(
            Type controller, string[] names, int bodyIndex, List<string> missing)
        {
            var found = new List<MethodBase>();
            for (int i = 0; i < names.Length; i++)
            {
                int before = found.Count;
                if (controller != null)
                    foreach (MethodInfo m in AccessTools.GetDeclaredMethods(controller))
                    {
                        ParameterInfo[] p = m.GetParameters();
                        if (m.Name == names[i] && p.Length > bodyIndex
                            && p[bodyIndex].ParameterType == typeof(CelestialBody))
                            found.Add(m);
                    }
                if (found.Count == before && missing != null)
                    missing.Add(names[i]);
            }
            return found;
        }

        /// <summary><see cref="FindMoneyMethods"/> on the loaded mod, with its log lines.</summary>
        internal static List<MethodBase> ResolveMoneyTargets(string[] names, int bodyIndex)
        {
            var missing = new List<string>();
            List<MethodBase> found = FindMoneyMethods(ResolveController(), names, bodyIndex, missing);
            if (missing.Count > 0)
                ParsekLog.Warn(Tag, "ResearchBodies is loaded but these methods were not found: "
                    + string.Join(", ", missing.ToArray()) + " - money they move may be counted twice after a rewind");
            ParsekLog.Info(Tag, "Money scope resolved on " + found.Count + " of " + names.Length + " method(s)");
            return found;
        }

        /// <summary>Opens the money scope of one mod call. Returns the value to hand to
        /// <see cref="CloseMoneyScope"/>: 0 when none was opened, else the depth before it
        /// plus one.</summary>
        internal static int OpenMoneyScope(MethodBase method, CelestialBody body)
        {
            if (ParsekGameModeGate.CheckInert("ResearchBodies.OpenMoneyScope")) return 0; // S9 game-mode gate
            if (method == null || body == null)
                return 0;
            string reason = ReasonFor(method.Name, body.bodyName);
            return reason == null ? 0 : ModMoneyScope.Open(reason) + 1;
        }

        internal static void CloseMoneyScope(int state)
        {
            if (state > 0)
                ModMoneyScope.CloseTo(state - 1);
        }

        /// <summary>Pure: the ledger reason of the money <paramref name="methodName"/> moves for
        /// a planet.</summary>
        internal static string ReasonFor(string methodName, string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return null;
            return ModMoneyScope.BuildReason(ModName, bodyName, methodName == StopPlanMethod);
        }

        /// <summary>Pure: true when a vessel must not find a planet: a replayed flight's map
        /// vessel or the watch camera's.</summary>
        internal static bool ShouldFenceDiscovery(bool inert, bool ghostOrDrone)
        {
            return !inert && ghostOrDrone;
        }

        internal static void ResetForTesting()
        {
            absenceLogged = false;
        }
    }

    /// <summary>
    /// A replay never finds a planet. ResearchBodies walks every vessel at each scene start and
    /// hears every SOI change, and a ghost map vessel carries its recorded type, so a replayed
    /// flight would find the planet it orbits, be paid for it, and be billed for research every
    /// month it stays there. The flight itself found the planet; the timeline brings that back.
    /// </summary>
    [HarmonyPatch]
    internal static class ResearchBodiesGhostDiscoveryFencePatch
    {
        static bool Prepare()
        {
            return ResearchBodiesCompat.IsLoaded(nameof(ResearchBodiesGhostDiscoveryFencePatch));
        }

        static MethodBase TargetMethod()
        {
            MethodInfo method = ResearchBodiesCompat.ResolveProcessVessel(ResearchBodiesCompat.ResolveController());
            if (method == null)
                ParsekLog.Warn(ResearchBodiesCompat.Tag, "ResearchBodies is loaded but ResearchBodiesController."
                    + ResearchBodiesCompat.ProcessVesselMethod + "(CelestialBody, Vessel) was not found - "
                    + "a replayed flight may find planets. Harmony will skip this patch.");
            else
                ParsekLog.Info(ResearchBodiesCompat.Tag, "Replay discovery fence resolved");
            return method;
        }

        [HarmonyPriority(Priority.First)]
        static bool Prefix(CelestialBody __0, Vessel __1)
        {
            if (__1 == null)
                return true;
            uint pid = __1.persistentId;
            if (!ResearchBodiesCompat.ShouldFenceDiscovery(
                    ParsekGameModeGate.CheckInert("ResearchBodiesGhostDiscoveryFencePatch.Prefix"),
                    GhostMapPresence.IsGhostOrDroneVessel(pid)))
                return true;
            string body = __0 != null ? __0.bodyName : "(none)";
            ParsekLog.VerboseRateLimited(ResearchBodiesCompat.Tag, "fence-" + pid + "-" + body,
                "Replay vessel pid=" + pid + " kept from finding " + body, 60.0);
            return false;
        }
    }

    /// <summary>
    /// Opens a <see cref="ModMoneyScope"/> named after the planet around the ResearchBodies
    /// methods that pay or charge and take the planet first, so its science (reason
    /// <c>None</c>) and its research bills (reason <c>Progression</c>) are filed when they
    /// happen and counted once after a rewind. The finalizer closes the scope also when the
    /// mod's method throws.
    /// </summary>
    [HarmonyPatch]
    internal static class ResearchBodiesMoneyScopePatch
    {
        static bool Prepare()
        {
            return ResearchBodiesCompat.IsLoaded(nameof(ResearchBodiesMoneyScopePatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return ResearchBodiesCompat.ResolveMoneyTargets(ResearchBodiesCompat.PlanetFirstMethods, 0);
        }

        static void Prefix(CelestialBody __0, MethodBase __originalMethod, out int __state)
        {
            __state = ResearchBodiesCompat.OpenMoneyScope(__originalMethod, __0);
        }

        static void Finalizer(int __state)
        {
            ResearchBodiesCompat.CloseMoneyScope(__state);
        }
    }

    /// <summary>The same scope for <c>FoundBody</c>, which takes the planet second.</summary>
    [HarmonyPatch]
    internal static class ResearchBodiesFoundMoneyScopePatch
    {
        static bool Prepare()
        {
            return ResearchBodiesCompat.IsLoaded(nameof(ResearchBodiesFoundMoneyScopePatch));
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return ResearchBodiesCompat.ResolveMoneyTargets(ResearchBodiesCompat.PlanetSecondMethods, 1);
        }

        static void Prefix(CelestialBody __1, MethodBase __originalMethod, out int __state)
        {
            __state = ResearchBodiesCompat.OpenMoneyScope(__originalMethod, __1);
        }

        static void Finalizer(int __state)
        {
            ResearchBodiesCompat.CloseMoneyScope(__state);
        }
    }
}
