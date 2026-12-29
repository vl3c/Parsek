using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>One mod method that decides whether the mod acts on a vessel.</summary>
    internal sealed class OrbitModGate
    {
        internal readonly string ModName;
        internal readonly string AssemblyName;
        internal readonly string TypeName;
        internal readonly string MethodName;
        /// <summary>The answer that leaves a vessel alone.</summary>
        internal readonly bool LeaveAlone;

        internal OrbitModGate(string modName, string assemblyName, string typeName, string methodName, bool leaveAlone)
        {
            ModName = modName;
            AssemblyName = assemblyName;
            TypeName = typeName;
            MethodName = methodName;
            LeaveAlone = leaveAlone;
        }
    }

    /// <summary>
    /// Mods that lower, hold or list the orbit of every vessel take a ghost map vessel for a real
    /// ship (todo ORBIT-DECAY-MODS-MOVE-REPLAYS). Each asks one method of its own whether a vessel
    /// counts; for a ghost and for the far-watch camera drone Parsek gives the answer that leaves
    /// it alone. Another mod of the kind is one row of <see cref="Gates"/>. Resolved by type name,
    /// so Parsek has no compile-time reference to any of them. Shapes read from the sources named
    /// in docs/dev/mod-compatibility-notes.md, "Orbit decay and station keeping mods".
    /// </summary>
    internal static class OrbitModFence
    {
        internal const string Tag = "OrbitMods";
        internal const string SpaceWeather = "Space Weather and Atmospheric Orbital Decay";
        internal const string SpaceWeatherAssembly = "SpaceWeatherAndAtmosphericOrbitalDecay";
        internal const string SpaceWeatherType = "SpaceWeatherAndAtmosphericOrbitalDecay.OrbitalDecay";
        internal const string SpaceWeatherMethod = "IsValidVessel";
        internal const string OrbitalKeeper = "Orbital Keeper";
        internal const string OrbitalKeeperAssembly = "OrbitalKeeper";
        internal const string OrbitalKeeperModuleType = "OrbitalKeeper.VesselKeepModule";
        internal const string OrbitalKeeperModuleMethod = "IsValidOrbitForKeeping";
        internal const string OrbitalKeeperListType = "OrbitalKeeper.OrbitalKeepUI";
        internal const string OrbitalKeeperListMethod = "IsFleetVesselEligible";

        internal static readonly OrbitModGate[] Gates =
        {
            // 3.1.0: private bool IsValidVessel(Vessel)
            new OrbitModGate(SpaceWeather, SpaceWeatherAssembly, SpaceWeatherType, SpaceWeatherMethod, false),
            // 2.3.3: public static bool IsValidOrbitForKeeping(Vessel), private static bool IsFleetVesselEligible(Vessel)
            new OrbitModGate(OrbitalKeeper, OrbitalKeeperAssembly, OrbitalKeeperModuleType,
                OrbitalKeeperModuleMethod, false),
            new OrbitModGate(OrbitalKeeper, OrbitalKeeperAssembly, OrbitalKeeperListType,
                OrbitalKeeperListMethod, false),
            // 1.0.0: private static bool ShouldExemptVessel(Vessel)
            new OrbitModGate("Orbital Decay - Next", "OrbitalDecay", "OrbitalDecay.DecayCalculator",
                "ShouldExemptVessel", true),
        };

        /// <summary>The gate's method when it is <c>bool M(Vessel)</c>, else null.</summary>
        internal static MethodInfo FindMethod(Type type, OrbitModGate gate)
        {
            MethodInfo method = type == null ? null
                : AccessTools.DeclaredMethod(type, gate.MethodName, new[] { typeof(Vessel) });
            return method != null && method.ReturnType == typeof(bool) ? method : null;
        }

        /// <summary>The methods to hook that leave a vessel alone by answering <paramref name="leaveAlone"/>.</summary>
        internal static List<MethodBase> Resolve(bool leaveAlone, Func<string, Type> typeByName)
        {
            var found = new List<MethodBase>();
            for (int i = 0; i < Gates.Length; i++)
            {
                OrbitModGate gate = Gates[i];
                if (gate.LeaveAlone != leaveAlone)
                    continue;
                Type type = typeByName(gate.TypeName);
                if (type == null)
                    continue;
                MethodInfo method = FindMethod(type, gate);
                if (method == null)
                {
                    ParsekLog.WarnRateLimited(Tag, "missing|" + gate.TypeName, gate.ModName + " is loaded but "
                        + gate.TypeName + "." + gate.MethodName + " was not found - it may treat replays as ships", 60.0);
                    continue;
                }
                ParsekLog.VerboseRateLimited(Tag, "hooked|" + gate.TypeName, gate.ModName + ": "
                    + gate.MethodName + " leaves replays alone (answer=" + gate.LeaveAlone + ")", 60.0);
                found.Add(method);
            }
            return found;
        }

        /// <summary>True when the vessel is Parsek's own and the mod's method must not run for it.</summary>
        internal static bool IsParsekVessel(Vessel v)
        {
            if (ParsekGameModeGate.CheckInert("OrbitModFence.IsParsekVessel")) return false; // S9 game-mode gate
            return (object)v != null && GhostMapPresence.IsGhostOrDroneVessel(v.persistentId);
        }
    }

    /// <summary>The gates that leave a vessel alone when they answer no.</summary>
    [HarmonyPatch]
    internal static class GhostOrbitModRefusePatch
    {
        // Harmony throws on a patch class whose TargetMethods is empty.
        static bool Prepare() => OrbitModFence.Resolve(false, AccessTools.TypeByName).Count > 0;

        static IEnumerable<MethodBase> TargetMethods() => OrbitModFence.Resolve(false, AccessTools.TypeByName);

        internal static bool Prefix(Vessel __0, ref bool __result)
        {
            if (!OrbitModFence.IsParsekVessel(__0))
                return true;
            __result = false;
            return false;
        }
    }

    /// <summary>The gates that leave a vessel alone when they answer yes.</summary>
    [HarmonyPatch]
    internal static class GhostOrbitModExemptPatch
    {
        static bool Prepare() => OrbitModFence.Resolve(true, AccessTools.TypeByName).Count > 0;

        static IEnumerable<MethodBase> TargetMethods() => OrbitModFence.Resolve(true, AccessTools.TypeByName);

        internal static bool Prefix(Vessel __0, ref bool __result)
        {
            if (!OrbitModFence.IsParsekVessel(__0))
                return true;
            __result = true;
            return false;
        }
    }
}
