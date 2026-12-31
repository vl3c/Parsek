using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// The on-rails warp limit while a far watch owns the warp (design-far-watch.md 8.4): the
    /// private <c>TimeWarp.getMaxOnRailsRateIdx</c> grants every rate the player asks for (owner
    /// ruling 2026-11-29), because stock would read the drone; the return-point ceiling is the
    /// far watch's one limit. Inert outside a far watch; any exception falls through to stock's
    /// own method.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchWarpLimitPatch
    {
        private static AccessTools.FieldRef<TimeWarp, double> minPeAllowedRef;

        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(TimeWarp), "getMaxOnRailsRateIdx",
                new[] { typeof(int), typeof(bool), typeof(ClearToSaveStatus).MakeByRefType() });
        }

        static bool Prefix(TimeWarp __instance, int tgtRateIdx, bool lookAhead, ref ClearToSaveStatus reason, ref int __result)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchWarpLimitPatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return true;
            try
            {
                FarWatchController fw = ParsekFlight.Instance != null ? ParsekFlight.Instance.FarWatch : null;
                FarWatchWarpResult r;
                if (fw == null || !fw.TryEvaluateFarWatchWarpLimit(__instance, tgtRateIdx, lookAhead, out r))
                    return true;
                __result = r.RateIndex;
                reason = r.Reason;
                if (minPeAllowedRef == null)
                    minPeAllowedRef = AccessTools.FieldRefAccess<TimeWarp, double>("minPeAllowed");
                minPeAllowedRef(__instance) = r.MinPeAllowed;
                return false;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("FarWatchWarp", "warp-limit-patch-threw",
                    "warp-limit patch threw " + ex.GetType().Name + "; stock's limit applies", 5.0);
                return true;
            }
        }
    }

    /// <summary>
    /// Stock's automatic HIGH / LOW warp-mode switch during a far watch (8.4): stock's
    /// <c>TimeWarp.Update</c> switches to LOW from the drone's state (never landed, in an
    /// atmosphere), so while the far watch owns the warp (HandoverOut and Following) that switch
    /// is refused and rails warp stays (owner ruling 2026-11-29); the far watch's rails step
    /// (<see cref="FarWatchController.ApplyRailsWarpMode"/>) undoes a LOW mode at 1x. A switch
    /// with the modifier key held (the player's own physics-warp request) is left alone.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchWarpModePatch
    {
        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(TimeWarp), "setMode", new[] { typeof(TimeWarp.Modes) });
        }

        static bool Prefix(TimeWarp.Modes mode, ref bool __result)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchWarpModePatch.Prefix")) return true; // S9 game-mode gate
            if (!CameraDroneIdentity.Exists)
                return true;
            try
            {
                FarWatchController fw = ParsekFlight.Instance != null ? ParsekFlight.Instance.FarWatch : null;
                if (fw == null || !fw.ShouldRefuseStockModeSwitch(mode))
                    return true;
                if (GameSettings.MODIFIER_KEY != null && GameSettings.MODIFIER_KEY.GetKey(false))
                    return true;
                __result = false;
                ParsekLog.InfoRateLimited("FarWatchWarp", "warp-mode-refused-" + mode,
                    "stock warp mode switch to " + mode + " refused: the player's warp mode stands during a far watch", 5.0);
                return false;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("FarWatchWarp", "warp-mode-patch-threw",
                    "warp-mode patch threw " + ex.GetType().Name + "; stock's switch applies", 5.0);
                return true;
            }
        }
    }

    /// <summary>
    /// A warp raise while a far watch puts the player's ship back (8.4): every warp key, button and
    /// <c>TimeWarp.SetRate</c> call goes through stock's private <c>setRate</c>, and one that asks for
    /// more than the present rate is refused until the ship stands. Stock's own warp-to is let through:
    /// its coroutine ends when the rate is still 1x after its request. Any exception leaves it to stock.
    /// </summary>
    [HarmonyPatch]
    internal static class FarWatchReturnWarpPatch
    {
        private static AccessTools.FieldRef<TimeWarp, bool> autoWarpEngagedRef;

        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(TimeWarp), "setRate",
                new[] { typeof(int), typeof(bool), typeof(bool), typeof(bool), typeof(bool) });
        }

        static bool Prefix(TimeWarp __instance, int rateIdx, ref bool __result)
        {
            if (ParsekGameModeGate.CheckInert("FarWatchReturnWarpPatch.Prefix")) return true; // S9 game-mode gate
            try
            {
                FarWatchController fw = ParsekFlight.Instance != null ? ParsekFlight.Instance.FarWatch : null;
                if (__instance == null || fw == null || rateIdx <= __instance.current_rate_index)
                    return true;
                if (autoWarpEngagedRef == null)
                    autoWarpEngagedRef = AccessTools.FieldRefAccess<TimeWarp, bool>("autoWarpEngaged");
                if (!fw.RefusesWarpRaise(__instance.current_rate_index, rateIdx, autoWarpEngagedRef(__instance)))
                    return true;
                __result = false;
                return false;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("FarWatchWarp", "return-warp-patch-threw",
                    "return-warp patch threw " + ex.GetType().Name + "; stock's request applies", 5.0);
                return true;
            }
        }
    }
}
