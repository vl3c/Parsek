using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using CommNet;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// The map goes by the active vessel. In a far watch and in a Mission Rewatch that is the hidden
    /// camera, so what stock grants the ship you fly is given here to the ship you watch.
    /// </summary>
    internal static class WatchedShipOnTheMap
    {
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool IsWatchedByTheCamera(Vessel v)
        {
            WatchModeController watch = ParsekFlight.Instance != null ? ParsekFlight.Instance.WatchMode : null;
            return v != null && watch != null && CameraDrone.IsActive()
                && IsTheWatchedShip(v.persistentId, watch.WatchedMapVesselPid);
        }

        /// <summary>PURE: 0 = no ship is watched, or it has no map vessel now.</summary>
        internal static bool IsTheWatchedShip(uint pid, uint watchedPid) => watchedPid != 0u && pid == watchedPid;

        /// <summary>The recording <paramref name="shown"/> stands for: the watched one for the camera, else
        /// its own replay. Null for a real ship, and for a camera nothing is watched with.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static string RecordingShownBy(Vessel shown)
        {
            if (!CameraDroneIdentity.IsDrone(shown.persistentId, shown.id))
                return GhostMapPresence.FindRecordingIdByVesselPid(shown.persistentId);
            WatchModeController watch = ParsekFlight.Instance != null ? ParsekFlight.Instance.WatchMode : null;
            int row = watch != null ? watch.WatchedRecordingIndex : -1;
            IReadOnlyList<Recording> rows = PlaybackRows.All;
            return row >= 0 && row < rows.Count && rows[row] != null ? rows[row].RecordingId : null;
        }
    }

    /// <summary>
    /// Stock's map filters never hide the active vessel (<c>MapViewFiltering.checkAgainstFilter</c>,
    /// KSP 1.12.5): in a far watch or Mission Rewatch the ship being watched is let through the same
    /// way. Icon, orbit line, Parsek's lines and its marker all ask this method. The numbers on the
    /// filter buttons do not.
    /// </summary>
    [HarmonyPatch(typeof(MapViewFiltering), "checkAgainstFilter")]
    internal static class WatchedShipMapFilterPatch
    {
        static void Postfix(Vessel v, ref bool __result)
        {
            if (!__result && CameraDroneIdentity.Exists)
                __result = WatchedShipOnTheMap.IsWatchedByTheCamera(v);
        }
    }

    /// <summary>
    /// The map's CommNet view while the vessel it is drawn around is a replay or the camera
    /// (<see cref="GhostCommNetView"/>): the drawing (<c>UpdateDisplay</c>) and a press of the view
    /// button (<c>SwitchMode</c>).
    /// </summary>
    [HarmonyPatch]
    internal static class GhostCommNetViewPatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(CommNetUI), "UpdateDisplay");
            yield return AccessTools.Method(typeof(CommNetUI), "SwitchMode");
        }

        static void Prefix(Vessel ___vessel, out Vessel __state)
        {
            __state = null;
            try
            {
                if (!Lend(___vessel, out __state))
                    __state = null;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(GhostCommNetMath.Tag, "commnet-view-error",
                    "Map CommNet view left to stock: " + ex.GetType().Name + ": " + ex.Message, 30.0);
            }
        }

        static void Finalizer(Vessel __state)
        {
            if (!ReferenceEquals(__state, null))
                GhostCommNetView.TakeBack(__state);
        }

        // UpdateDisplay takes the active vessel whenever there is one, whatever was focused before.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool Lend(Vessel focused, out Vessel shown)
        {
            shown = FlightGlobals.ActiveVessel;
            if (shown == null)
                shown = focused;
            return shown != null && GhostMapPresence.IsGhostOrDroneVessel(shown.persistentId)
                && GhostCommNetView.Lend(shown, WatchedShipOnTheMap.RecordingShownBy(shown));
        }
    }
}
