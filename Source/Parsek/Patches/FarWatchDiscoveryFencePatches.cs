using System;
using System.Globalization;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Pure decisions of the far-watch discovery fences (todo
    /// FAR-WATCH-DRONE-LOAD-BUBBLE-CHANGES-DISCOVERY, design-far-watch.md 10): while the camera
    /// drone is the active vessel, vessels within its load range load, and two stock load hooks
    /// would change career state for them: a rescue contract's stranded vessel becomes Owned
    /// (<c>RecoverAsset.DiscoverAsset</c>), and an asteroid or comet is raised to tracked
    /// (<c>ModuleAsteroid</c> / <c>ModuleComet.PostInit</c> through <c>DiscoveryInfo.SetLevel</c>).
    /// Only the player's own ship coming near them may do that.
    /// </summary>
    internal static class FarWatchDiscoveryFencePolicy
    {
        internal const string Tag = "FarWatchFence";

        /// <summary>The rescue target is discovered only when the drone is not the active vessel.</summary>
        internal static bool ShouldSkipRescueDiscovery(bool droneActive)
        {
            return droneActive;
        }

        /// <summary>
        /// A space object's discovery is held while the drone is active when the new level adds
        /// knowledge it does not have yet (a lowering, or the same level, goes through).
        /// </summary>
        internal static bool ShouldHoldSpaceObjectDiscovery(bool droneActive, bool hostIsSpaceObject,
            bool hostIsDrone, int currentLevel, int newLevel)
        {
            if (!droneActive || !hostIsSpaceObject || hostIsDrone)
                return false;
            return (newLevel & ~currentLevel) != 0;
        }

        internal static string FormatHeldDiscovery(string vesselName, uint pid, int currentLevel, int newLevel)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "held space object discovery while the drone is active vessel='{0}' pid={1} level={2} asked={3}",
                vesselName ?? "?", pid, currentLevel, newLevel);
        }

        internal static string FormatSkippedRescue(string vesselName, uint pid)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "skipped rescue target discovery while the drone is active vessel='{0}' pid={1}",
                vesselName ?? "?", pid);
        }

        internal static MethodBase Resolve(Type t, string method, Type[] args)
        {
            MethodBase m = t != null ? AccessTools.DeclaredMethod(t, method, args) : null;
            string site = (t != null ? t.Name : "?") + "." + method;
            if (m == null)
                ParsekLog.Warn(Tag, "discovery fence target missing " + site
                    + " - that load hook is not fenced during a far watch");
            else
                ParsekLog.Info(Tag, "discovery fence target resolved " + site);
            return m;
        }
    }

    /// <summary>
    /// A rescue contract's stranded vessel is made Owned when it loads (stock
    /// <c>RecoverKerbal</c> / <c>RecoverPart.OnVesselLoad</c> and <c>OnFlightReady</c> both call
    /// <c>RecoverAsset.DiscoverAsset</c>, decompiled 1.12.5). Skipped while the drone is active:
    /// the drone's load range is not the player reaching the target.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchRescueDiscoveryFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchDiscoveryFencePolicy.Resolve(typeof(Contracts.Templates.RecoverAsset), "DiscoverAsset",
                new[] { typeof(Vessel) });
        }

        static bool Prefix(Vessel __0)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchRescueDiscoveryFencePatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return true;
            if (!FarWatchDiscoveryFencePolicy.ShouldSkipRescueDiscovery(CameraDrone.IsActive()))
                return true;
            uint pid = 0;
            string name = null;
            try { pid = __0 != null ? __0.persistentId : 0u; name = __0 != null ? __0.vesselName : null; } catch (Exception) { }
            ParsekLog.VerboseRateLimited(FarWatchDiscoveryFencePolicy.Tag, "rescue-discovery-" + pid,
                FarWatchDiscoveryFencePolicy.FormatSkippedRescue(name, pid), 5.0);
            return false;
        }
    }

    /// <summary>
    /// An asteroid or comet raises its own discovery to tracked when it loads
    /// (<c>ModuleAsteroid.PostInit</c> / <c>ModuleComet.PostInit</c>:
    /// <c>DiscoveryInfo.SetLevel(Level | Presence | StateVectors | Appearance)</c>, decompiled
    /// 1.12.5). The raise is held for a space object while the drone is active.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchSpaceObjectDiscoveryFencePatch
    {
        static MethodBase TargetMethod()
        {
            return FarWatchDiscoveryFencePolicy.Resolve(typeof(DiscoveryInfo), "SetLevel",
                new[] { typeof(DiscoveryLevels) });
        }

        static bool Prefix(DiscoveryInfo __instance, DiscoveryLevels __0, IDiscoverable ___host)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchSpaceObjectDiscoveryFencePatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return true;
            Vessel v = ___host as Vessel;
            if (v == null || __instance == null)
                return true;
            bool spaceObject;
            bool isDrone;
            try
            {
                spaceObject = v.vesselType == VesselType.SpaceObject;
                isDrone = CameraDrone.Is(v);
            }
            catch (Exception)
            {
                return true;
            }
            int current = (int)__instance.Level;
            int asked = (int)__0;
            if (!FarWatchDiscoveryFencePolicy.ShouldHoldSpaceObjectDiscovery(CameraDrone.IsActive(), spaceObject,
                    isDrone, current, asked))
                return true;
            uint pid = 0;
            string name = null;
            try { pid = v.persistentId; name = v.vesselName; } catch (Exception) { }
            ParsekLog.Info(FarWatchDiscoveryFencePolicy.Tag,
                FarWatchDiscoveryFencePolicy.FormatHeldDiscovery(name, pid, current, asked));
            return false;
        }
    }
}
