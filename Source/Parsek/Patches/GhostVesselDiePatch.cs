using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Only Parsek removes a replay from the map (todo ORBIT-DECAY-MODS-MOVE-REPLAYS): a mod that
    /// ends vessels, such as one that burns up a decayed orbit, may not end a ghost map vessel or
    /// the far-watch camera drone.
    ///
    /// What still gets through. Parsek's own removals run inside
    /// <see cref="GhostMapPresence.BeginGhostTeardown"/>. A scene change or a load does not come
    /// here at all: of the stock callers of <c>Vessel.Die()</c> (decompiled KSP 1.12.5: flags,
    /// ground parts, asteroids and comets, a kerbal boarding, a part's death, <c>CheckKill</c>,
    /// contracts, a mission's explosion) none is scene or load code; Unity destroys the vessels
    /// with their scene. And <c>Part.Die()</c> of a loaded root part ends its vessel as its last
    /// step, with the part already detached: refusing that would leave a drone with no parts.
    /// </summary>
    [HarmonyPatch(typeof(Vessel), nameof(Vessel.Die))]
    internal static class GhostVesselDiePatch
    {
        internal const string Tag = "GhostMap";

        /// <summary>A mod may ask again every frame: the caller is looked up this often at most.</summary>
        internal const double CallerLookupSeconds = 30.0;

        static bool Prefix(Vessel __instance)
        {
            if (ParsekGameModeGate.CheckInert("GhostVesselDiePatch.Prefix")) return true; // S9 game-mode gate
            if ((object)__instance == null)
                return true;
            uint pid = __instance.persistentId;
            bool drone = CameraDroneIdentity.IsDrone(pid);
            if (!ShouldRefuse(GhostMapPresence.IsGhostMapVessel(pid), drone,
                    GhostMapPresence.IsGhostTeardownInProgress, drone && RootPartIsDying(__instance)))
                return true;
            NoteRefused(pid, __instance.vesselName, () => CallerAssembly(new StackTrace(false)));
            return false;
        }

        /// <summary>Pure: is this <c>Die()</c> refused?</summary>
        internal static bool ShouldRefuse(bool ghost, bool drone, bool parsekRemoving, bool rootPartDying)
        {
            return (ghost || drone) && !parsekRemoving && !rootPartDying;
        }

        /// <summary>An unloaded vessel has no parts, so nothing of it is dying.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool RootPartIsDying(Vessel v)
        {
            if (!v.loaded)
                return false;
            Part root = v.rootPart;
            return root == null || !root.isAttached || root.State == PartStates.DEAD;
        }

        /// <summary>One line per calling mod and session; a repeated call costs one dictionary read.</summary>
        internal static void NoteRefused(uint pid, string name, Func<string> caller)
        {
            if (!ParsekLog.TryClaimRateLimitSlot("I|GhostMap|die-refused", CallerLookupSeconds, out _))
                return;
            string mod = caller() ?? "(unknown)";
            if (!ParsekLog.TryClaimRateLimitSlot("I|GhostMap|die-refused|" + mod, double.MaxValue, out _))
                return;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "Vessel.Die refused for a replay on the map: pid={0} '{1}' caller={2}"
                + " - only Parsek removes its replays (logged once per caller)",
                pid, name ?? "", mod));
        }

        /// <summary>
        /// Pure: does this frame belong to the refused call itself? In the game the method Harmony puts
        /// in place of <c>Vessel.Die</c> reads as <c>Vessel</c>'s own, so without its row every caller
        /// was named Assembly-CSharp (PP-134, `2026-12-28_2247`); elsewhere it has no declaring type.
        /// </summary>
        internal static bool IsOwnFrame(Type type, string methodName)
        {
            return type == null || type == typeof(GhostVesselDiePatch)
                || type.DeclaringType == typeof(GhostVesselDiePatch)
                || (type == typeof(Vessel) && (methodName ?? "").Contains(nameof(Vessel.Die)));
        }

        /// <summary>The assembly of the first frame outside Harmony, the runtime and this patch.</summary>
        internal static string CallerAssembly(StackTrace trace)
        {
            for (int i = 0; trace != null && i < trace.FrameCount; i++)
            {
                MethodBase method = trace.GetFrame(i)?.GetMethod();
                Type type = method?.DeclaringType;
                if (IsOwnFrame(type, method?.Name))
                    continue;
                string name = type.Assembly.GetName().Name;
                if (name != "0Harmony" && name != "mscorlib" && !name.StartsWith("MonoMod", StringComparison.Ordinal))
                    return name;
            }
            return null;
        }
    }
}
