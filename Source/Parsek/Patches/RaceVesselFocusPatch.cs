using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Fly and Switch-To reach the vessel they were asked for although the save holds fewer vessels
    /// than the scene (design 7.12).
    ///
    /// <para>Stock (decompiled, KSP 1.12.5) saves first and then hands
    /// <c>FlightDriver.StartAndFocusVessel</c> the vessel's place in <c>FlightGlobals.Vessels</c>:
    /// the Tracking Station's Fly, the Space Center marker's Fly, a switch to a vessel out of range,
    /// the alarm dialogs and the debug menu. The debris stock's own budget leaves out of that save is
    /// still in the live list, so the load, which takes that place in the SAVED list, focuses a later
    /// vessel. Stock has this at its own 250; <see cref="RaceDebrisLimit"/> makes it ordinary. In a
    /// race save the place is therefore looked up in the saved list by the vessel's launch guid.</para>
    ///
    /// <para>A vessel that was itself left out (Fly on a debris piece) is saved after all: the save is
    /// written again with that vessel kept.</para>
    /// </summary>
    internal static class RaceVesselFocus
    {
        internal const string Tag = "Race";
        internal const int NotSaved = -1;

        /// <summary>
        /// Pure: the place to focus in the saved list for the vessel at <paramref name="liveIndex"/>
        /// of the live one. <paramref name="keep"/> writes the save again with the vessel kept and
        /// answers its new list. The number stock passed is answered when it names no live vessel or
        /// the vessel is in neither save.
        /// </summary>
        internal static int Resolve(int liveIndex, IList<Guid> live, IList<Guid> saved, Func<IList<Guid>> keep)
        {
            if (liveIndex < 0 || liveIndex >= live.Count)
                return liveIndex;
            Guid target = live[liveIndex];
            int savedIndex = saved.IndexOf(target);
            bool savedAgain = false;
            if (savedIndex == NotSaved)
            {
                savedAgain = true;
                saved = keep();
                savedIndex = saved.IndexOf(target);
            }
            if (savedIndex == NotSaved)
            {
                ParsekLog.Warn(Tag, Line("Vessel focus: the vessel is not in the save, stock's number stays", target,
                    liveIndex, liveIndex, live.Count, saved.Count));
                return liveIndex;
            }
            if (savedIndex != liveIndex || savedAgain)
                ParsekLog.Info(Tag, Line(savedAgain
                        ? "Vessel focus: the vessel was left out as debris, saved again with it"
                        : "Vessel focus: the save holds fewer vessels than the scene",
                    target, liveIndex, savedIndex, live.Count, saved.Count));
            return savedIndex;
        }

        private static string Line(string what, Guid target, int liveIndex, int savedIndex, int live, int saved)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "{0}: vessel={1} index {2} -> {3} live={4} saved={5}",
                what, target.ToString("N"), liveIndex, savedIndex, live, saved);
        }

        /// <summary>
        /// Pure: true for a flight state that holds live vessels only, as stock's save just built it. One
        /// read from a file has bound none of its vessels yet, and the Mission Rewatch puts its camera
        /// drone, not alive yet, in front of a live build (<c>RewatchSession.BeginEnteringCore</c>); the
        /// number passed along with either already is a place in the saved list.
        /// </summary>
        internal static bool IsBuiltFromLiveVessels(FlightState state)
        {
            if (state?.protoVessels == null || state.protoVessels.Count == 0)
                return false;
            foreach (ProtoVessel vessel in state.protoVessels)
                if (vessel == null || ReferenceEquals(vessel.vesselRef, null))
                    return false;
            return true;
        }

        internal static List<Guid> Ids(FlightState state)
        {
            var ids = new List<Guid>(state.protoVessels.Count);
            foreach (ProtoVessel vessel in state.protoVessels)
                ids.Add(vessel != null ? vessel.vesselID : Guid.Empty);
            return ids;
        }

        private static List<Guid> Ids(List<Vessel> vessels)
        {
            var ids = new List<Guid>(vessels.Count);
            foreach (Vessel vessel in vessels)
                ids.Add(vessel != null ? vessel.id : Guid.Empty);
            return ids;
        }

        /// <summary>Never throws: a focus number that cannot be checked stays stock's.</summary>
        internal static int Correct(Game started, int index)
        {
            try
            {
                return CorrectLive(started, index);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Vessel focus: check failed, stock's number stays: "
                    + ex.GetType().Name + ": " + ex.Message);
                return index;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static int CorrectLive(Game started, int index)
        {
            Game current = HighLogic.CurrentGame;
            List<Vessel> live = FlightGlobals.Vessels;
            if (current == null || !ReferenceEquals(started, current) || live == null
                || !IsBuiltFromLiveVessels(current.flightState))
                return index;
            return Resolve(index, Ids(live), Ids(current.flightState), () =>
            {
                // Updates current.flightState in place, so the Game stock is about to start and
                // persistent.sfs hold the same list.
                FlightStateGhostBudgetPatch.BuildKeeping(live[index], () =>
                    GamePersistence.SaveGame("persistent", HighLogic.SaveFolder, SaveMode.OVERWRITE));
                return Ids(current.flightState);
            });
        }

        /// <summary>
        /// Pure: the live place of the vessel at <paramref name="savedIndex"/> of the saved list, or
        /// the same number when it is not alive there.
        /// </summary>
        internal static int ToLiveIndex(int savedIndex, IList<Guid> saved, IList<Guid> live)
        {
            if (savedIndex < 0 || savedIndex >= saved.Count)
                return savedIndex;
            int liveIndex = live.IndexOf(saved[savedIndex]);
            return liveIndex >= 0 ? liveIndex : savedIndex;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static int SiteVesselLiveIndex(int savedIndex)
        {
            FlightState state = HighLogic.CurrentGame?.flightState;
            List<Vessel> live = FlightGlobals.Vessels;
            return state?.protoVessels == null || live == null
                ? savedIndex
                : ToLiveIndex(savedIndex, Ids(state), Ids(live));
        }
    }

    [HarmonyPatch(typeof(FlightDriver), nameof(FlightDriver.StartAndFocusVessel), typeof(string), typeof(int))]
    internal static class RaceVesselFocusSavedFilePatch
    {
        internal static void Prefix(string stateFileToLoad, ref int vesselToFocusIdx)
        {
            if (!RaceGate.HasRaceMark)
                return;
            if (stateFileToLoad == "persistent")
                vesselToFocusIdx = RaceVesselFocus.Correct(HighLogic.CurrentGame, vesselToFocusIdx);
        }
    }

    [HarmonyPatch(typeof(FlightDriver), nameof(FlightDriver.StartAndFocusVessel), typeof(Game), typeof(int))]
    internal static class RaceVesselFocusGamePatch
    {
        internal static void Prefix(Game stateToLoad, ref int vesselToFocusIdx)
        {
            if (!RaceGate.HasRaceMark)
                return;
            vesselToFocusIdx = RaceVesselFocus.Correct(stateToLoad, vesselToFocusIdx);
        }
    }

    /// <summary>
    /// The launch site's "go to" is the one stock caller that passes a place in the flight state as it
    /// was BEFORE its own save. It is turned into the live place here, which is what
    /// <see cref="RaceVesselFocus.Correct"/> expects. Runs last: the claimed-vessel block reads the
    /// same number as stock wrote it.
    /// </summary>
    [HarmonyPatch(typeof(LaunchSiteFacility), ClaimedVesselLaunchSite.ResumeMethodName)]
    internal static class RaceVesselFocusLaunchSitePatch
    {
        private static readonly AccessTools.FieldRef<LaunchSiteFacility, PreFlightTests.LaunchSiteClear> TestRef =
            AccessTools.FieldRefAccess<LaunchSiteFacility, PreFlightTests.LaunchSiteClear>("launchSiteClearTest");
        private static readonly AccessTools.FieldRef<PreFlightTests.LaunchSiteClear, int> IndexRef =
            AccessTools.FieldRefAccess<PreFlightTests.LaunchSiteClear, int>("obstructingVesselIndex");

        [HarmonyPriority(Priority.Last)]
        internal static void Prefix(LaunchSiteFacility __instance, bool __runOriginal)
        {
            if (!RaceGate.HasRaceMark)
                return;
            if (!__runOriginal)
                return;
            PreFlightTests.LaunchSiteClear test = TestRef(__instance);
            if (test != null)
                IndexRef(test) = RaceVesselFocus.SiteVesselLiveIndex(IndexRef(test));
        }
    }
}
