using System;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>What the shipyard patches read from the two mods, resolved by name.</summary>
    internal static class ShipyardMods
    {
        internal const string OrbitalYardType = "Konstruction.OrbitalKonstructorModule";
        internal const string LaunchMethod = "LaunchVessel";
        internal const string PadsAssembly = "Launchpad";
        internal const string PadControlType = "ExtraplanetaryLaunchpads.ELBuildControl";
        internal const string PadBuildMethod = "BuildAndLaunchCraft";
        internal const string PadReleaseMethod = "ReleaseVessel";
        internal const string PadBuilder = "builder";
        internal const string PadCapture = "capture";
        internal const string NearbyType = "USITools.LogisticsTools";
        internal const string NearbyMethod = "AnyNearbyVessels";

        /// <summary>The method a patch hooks, or null with one warning when the mod is there but changed.</summary>
        internal static MethodInfo Find(Type type, string name, Func<MethodInfo, bool> known, string consequence)
        {
            if (type == null) return null;
            MethodInfo method = AccessTools.DeclaredMethod(type, name);
            if (method != null && known(method)) return method;
            ParsekLog.Warn(ShipyardBuilds.Tag, type.FullName + "." + name + " is not the known one: " + consequence);
            return null;
        }

        internal static bool TakesNothing(MethodInfo m) => m.GetParameters().Length == 0;

        /// <summary>The dock a craft is built at: a part module, and whether it holds the craft (capture).</summary>
        internal static PropertyInfo Builder(Type control)
        {
            PropertyInfo builder = control?.GetProperty(PadBuilder, BindingFlags.Public | BindingFlags.Instance);
            return builder != null && builder.PropertyType.GetProperty(PadCapture)?.PropertyType == typeof(bool)
                ? builder : null;
        }

        internal static Vessel YardOf(object control, out bool holdsCraft)
        {
            PropertyInfo property = Builder(control.GetType());
            object dock = property?.GetValue(control, null);
            holdsCraft = dock != null && (bool)property.PropertyType.GetProperty(PadCapture).GetValue(dock, null);
            var module = dock as PartModule;
            return module != null ? module.vessel : null;
        }

        internal static void Note(Vessel ship, Vessel yard, string mod)
        {
            if (ship == null || yard == null || ship == yard)
            {
                ParsekLog.Warn(ShipyardBuilds.Tag, mod + " built a ship, but "
                    + (ship == null || ship == yard ? "the ship" : "the base") + " was not found: no link");
                return;
            }
            ShipyardBuilds.Note(new ShipyardBuild
            {
                ShipPid = ship.persistentId,
                ShipGuid = AnchorDetector.TryReadLiveVesselGuid(ship),
                YardPid = yard.persistentId,
                YardGuid = AnchorDetector.TryReadLiveVesselGuid(yard),
                YardName = Recording.ResolveLocalizedName(yard.vesselName) ?? "Unknown",
                Mod = mod,
                UT = Planetarium.GetUniversalTime()
            });
        }
    }

    /// <summary>
    /// Konstruction's orbital shipyard: takes the materials, spawns the ship 100 m away and asks for
    /// the focus on it. The new ship is not loaded yet, so stock answers with a save and a reload of the
    /// flight scene (decompiled FlightGlobals.setActiveVessel, KSP 1.12.5): the ship is read off the
    /// vessel list, never off the active vessel. That save holds the ship and the base that has paid, so
    /// the build is noted before it (onVesselSwitchingToUnloaded); when stock refuses the focus, the
    /// postfix notes it.
    /// </summary>
    [HarmonyPatch]
    internal static class KonstructionShipyardPatch
    {
        private static MethodInfo Resolve() => ShipyardMods.Find(AccessTools.TypeByName(ShipyardMods.OrbitalYardType),
            ShipyardMods.LaunchMethod, ShipyardMods.TakesNothing, "ships built with it are not linked to their base");

        static bool Prepare() => AccessTools.TypeByName(ShipyardMods.OrbitalYardType) != null && Resolve() != null;

        static MethodBase TargetMethod() => Resolve();

        // The base, while the mod's method runs.
        private static Vessel building;

        static void Prefix() => building = FlightGlobals.ActiveVessel;

        static void Postfix()
        {
            if (building != null) NoteBuild(FlightGlobals.Vessels.LastOrDefault());
        }

        static void Finalizer() => building = null;

        /// <summary>True when the focus goes to the ship of a build under way.</summary>
        internal static bool NoteBeforeStockSaves(Vessel ship) => building != null && NoteBuild(ship);

        private static bool NoteBuild(Vessel ship)
        {
            Vessel yard = building;
            building = null;
            if (ParsekGameModeGate.CheckInert("KonstructionShipyardPatch.NoteBuild")) return false; // S9 game-mode gate
            ShipyardMods.Note(ship, yard, "Konstruction");
            return true;
        }
    }

    /// <summary>
    /// Extraplanetary Launchpads finishes a craft: at a pad or a survey site it stands free with the
    /// focus on it; at a dock it is joined to the dock a few frames later and is no ship yet.
    /// </summary>
    [HarmonyPatch]
    internal static class LaunchpadsBuildPatch
    {
        private static MethodInfo Resolve() => ShipyardMods.Find(AccessTools.TypeByName(ShipyardMods.PadControlType),
            ShipyardMods.PadBuildMethod, m => ShipyardMods.TakesNothing(m) && ShipyardMods.Builder(m.DeclaringType) != null,
            "ships built with Extraplanetary Launchpads are not linked to their base");

        static bool Prepare() => AccessTools.TypeByName(ShipyardMods.PadControlType) != null && Resolve() != null;

        static MethodBase TargetMethod() => Resolve();

        static void Postfix(object __instance)
        {
            if (ParsekGameModeGate.CheckInert("LaunchpadsBuildPatch.Postfix")) return; // S9 game-mode gate
            Vessel craft = FlightGlobals.ActiveVessel;
            Vessel yard = ShipyardMods.YardOf(__instance, out bool holdsCraft);
            if (holdsCraft) ShipyardBuilds.NoteAttaching(AnchorDetector.TryReadLiveVesselGuid(craft));
            else ShipyardMods.Note(craft, yard, "ExtraplanetaryLaunchpads");
        }
    }

    /// <summary>
    /// Extraplanetary Launchpads lets a craft go from its dock: the undock makes the ship, the last
    /// vessel of the list (as the mod reads it), and the focus follows 15 frames later.
    /// </summary>
    [HarmonyPatch]
    internal static class LaunchpadsReleasePatch
    {
        private static MethodInfo Resolve() => ShipyardMods.Find(AccessTools.TypeByName(ShipyardMods.PadControlType),
            ShipyardMods.PadReleaseMethod, m => ShipyardMods.Builder(m.DeclaringType) != null,
            "ships released from its docks are not linked to their base");

        static bool Prepare() => AccessTools.TypeByName(ShipyardMods.PadControlType) != null && Resolve() != null;

        static MethodBase TargetMethod() => Resolve();

        static void Postfix(object __instance)
        {
            if (ParsekGameModeGate.CheckInert("LaunchpadsReleasePatch.Postfix")) return; // S9 game-mode gate
            ShipyardMods.Note(FlightGlobals.Vessels.LastOrDefault(),
                ShipyardMods.YardOf(__instance, out _), "ExtraplanetaryLaunchpads");
        }
    }

    /// <summary>
    /// Konstruction's shipyard refuses to build with a vessel within 200 m. A replay's map vessel is in
    /// that list too and is no obstacle, so the answer is asked again without the replays.
    /// </summary>
    [HarmonyPatch]
    internal static class NearbyVesselsReplayPatch
    {
        private static MethodInfo Resolve() => ShipyardMods.Find(AccessTools.TypeByName(ShipyardMods.NearbyType),
            ShipyardMods.NearbyMethod, Known, "a replay passing a shipyard can block a build");

        internal static bool Known(MethodInfo m)
            => m.IsStatic && m.ReturnType == typeof(bool)
                && m.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(double), typeof(Vessel) });

        static bool Prepare() => AccessTools.TypeByName(ShipyardMods.NearbyType) != null && Resolve() != null;

        static MethodBase TargetMethod() => Resolve();

        static void Postfix(double __0, Vessel __1, ref bool __result)
        {
            if (!__result || __1 == null) return;
            if (ParsekGameModeGate.CheckInert("NearbyVesselsReplayPatch.Postfix")) return; // S9 game-mode gate
            Vector3d here = __1.GetWorldPos3D();
            foreach (Vessel v in FlightGlobals.Vessels)
                if (v != null && v != __1 && !GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)
                    && Vector3d.Distance(v.GetWorldPos3D(), here) <= __0)
                    return;
            __result = false;
            ParsekLog.Info(ShipyardBuilds.Tag, "Only replays are near '" + __1.vesselName + "': no vessel in the way");
        }
    }
}
