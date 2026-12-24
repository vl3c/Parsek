using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Skips the per-frame step of the mod Trajectories (<c>Trajectories.Trajectories.Update()</c>)
    /// while a ghost is watched, near or far, and while a Mission Rewatch runs, its start and its
    /// return included (<see cref="TrajectoriesWatchOff"/>). The step reads its keys itself, with
    /// no input lock group, so an input lock does not stop them. When the mod is not loaded,
    /// Prepare answers false and Harmony skips the class without an error.
    /// </summary>
    [HarmonyPatch]
    internal static class TrajectoriesWatchPatch
    {
        internal static readonly TrajectoriesWatchOff WatchOff = new TrajectoriesWatchOff();

        internal static MethodBase Resolve(Type stepType)
        {
            return stepType != null
                ? AccessTools.DeclaredMethod(stepType, TrajectoriesWatchOff.StepMethodName, Type.EmptyTypes)
                : null;
        }

        static bool Prepare()
        {
            Type stepType = AccessTools.TypeByName(TrajectoriesWatchOff.StepTypeName);
            if (stepType == null) return false;
            if (Resolve(stepType) != null) return true;
            ParsekLog.Warn(TrajectoriesWatchOff.Tag,
                "Trajectories is loaded but its Update was not found: it stays on during a watch");
            return false;
        }

        static MethodBase TargetMethod() => Resolve(AccessTools.TypeByName(TrajectoriesWatchOff.StepTypeName));

        static bool Prefix()
        {
            if (ParsekGameModeGate.CheckInert("Trajectories.Update")) return true; // S9 game-mode gate
            ParsekFlight flight = ParsekFlight.Instance;
            return WatchOff.AllowStep((flight != null && flight.HoldsFlightCameraForWatch)
                || RewatchHooks.CallIsRunning());
        }
    }
}
