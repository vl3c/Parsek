using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The watch warp cap on stock's rate requests (design-far-watch.md 8.6): while a ghost is
    /// watched, stock's private <c>TimeWarp.setRate</c> (the funnel of every warp key, button,
    /// <c>TimeWarp.SetRate</c> call and warp-to step) gets its rails rate index lowered to the
    /// cap before stock applies it, and a request stock would have announced gets the cap's
    /// message. Inert with no watched ghost, in physics (LOW) warp, and on any exception.
    /// </summary>
    [HarmonyPatch]
    internal static class WatchWarpCapRatePatch
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(TimeWarp), "setRate",
                new[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
        }

        static void Prefix(TimeWarp __instance, ref int rateIdx, ref bool instantChange, bool postScreenMessage)
        {
            if (ParsekGameModeGate.CheckInert("WatchWarpCapRatePatch.Prefix")) return; // S9 game-mode gate
            try
            {
                if (__instance == null || __instance.Mode != TimeWarp.Modes.HIGH || rateIdx <= 0)
                    return;
                WatchWarpCapController cap = ParsekFlight.Instance != null ? ParsekFlight.Instance.WatchWarpCap : null;
                if (cap == null)
                    return;
                int allowed;
                WatchWarpCapWindow window;
                Recording rec;
                if (!cap.TryGetAllowedRateIndex(__instance.warpRates, out allowed, out window, out rec))
                    return;
                int requested = rateIdx;
                if (rateIdx > allowed)
                    rateIdx = allowed;
                // A step down out of a rate the cap no longer allows is instant: stock's 1 s ease
                // (stock's own per-tick re-request, its warp-to and the player's step key all ask
                // for one) would cover thousands of game seconds above the cap.
                if (!instantChange && WatchWarpCap.ForceInstantStepDown(__instance.current_rate_index, allowed, rateIdx))
                    instantChange = true;
                if (requested > allowed)
                    cap.NoteRequestCapped(__instance.warpRates, requested, allowed, postScreenMessage, window, rec);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(WatchWarpCap.Tag, "rate-patch-threw",
                    "watch warp cap rate patch threw " + ex.GetType().Name + "; stock's request applies", 5.0);
            }
        }
    }

    /// <summary>
    /// The same cap on stock's rails limit (<c>TimeWarp.getMaxOnRailsRateIdx</c>), so stock's
    /// own warp-to (an alarm or maneuver warp) climbs only to the cap instead of asking for a
    /// faster rate every frame. Runs after the far watch's any-rate prefix and stock alike.
    /// </summary>
    [HarmonyPatch]
    internal static class WatchWarpCapLimitPatch
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(TimeWarp), "getMaxOnRailsRateIdx",
                new[] { typeof(int), typeof(bool), typeof(ClearToSaveStatus).MakeByRefType() });
        }

        static void Postfix(TimeWarp __instance, ref int __result)
        {
            if (ParsekGameModeGate.CheckInert("WatchWarpCapLimitPatch.Postfix")) return; // S9 game-mode gate
            try
            {
                if (__instance == null || __result <= 0)
                    return;
                WatchWarpCapController cap = ParsekFlight.Instance != null ? ParsekFlight.Instance.WatchWarpCap : null;
                if (cap == null)
                    return;
                int allowed;
                WatchWarpCapWindow window;
                Recording rec;
                if (cap.TryGetAllowedRateIndex(__instance.warpRates, out allowed, out window, out rec) && __result > allowed)
                    __result = allowed;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(WatchWarpCap.Tag, "limit-patch-threw",
                    "watch warp cap limit patch threw " + ex.GetType().Name + "; stock's limit applies", 5.0);
            }
        }
    }
}
