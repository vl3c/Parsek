using System;
using HarmonyLib;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Hides the mod notices <see cref="RewatchModNotices"/> names while a Mission Rewatch runs.
    /// Decompiled KSP 1.12.5 <c>ScreenMessages</c>: every public <c>PostScreenMessage</c>
    /// overload ends in the private instance <c>PostMessage(ScreenMessage current, string msg,
    /// ScreenMessagesText textPrefab, float duration, ScreenMessageStyle style)</c>, which calls
    /// the six-argument overload with <c>defaultColor</c>; the color overloads call the six-argument
    /// one directly. That one returns null itself while a scene load is in progress, so a null
    /// result is a stock outcome its callers already meet. A Prefix there returns null for a
    /// hidden text and leaves every other message to stock. It also hides what a stock science or
    /// progress source posts (<see cref="RewatchStockNotices"/>; the sources are the targets of
    /// <see cref="RewatchStockNoticeSourcePatch"/>).
    /// </summary>
    [HarmonyPatch(typeof(ScreenMessages), "PostMessage", new Type[]
    {
        typeof(ScreenMessage), typeof(string), typeof(ScreenMessagesText), typeof(float),
        typeof(ScreenMessageStyle), typeof(Color)
    })]
    internal static class RewatchModNoticePatch
    {
        static bool Prefix(string __1, ref ScreenMessage __result)
        {
            if (ParsekGameModeGate.CheckInert("RewatchModNoticePatch.Prefix")) return true; // S9 game-mode gate
            bool hide;
            string source = null;
            try
            {
                hide = RewatchModNotices.ShouldHide(__1, RewatchHooks.CallIsRunning());
                if (!hide)
                {
                    source = RewatchStockNotices.OpenSource;
                    hide = RewatchStockNotices.ShouldHideScreen(__1, RewatchHooks.CallIsInVisitFlight(), source);
                }
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("Rewatch", "mod-notice-check-threw",
                    "mod notice check threw " + ex.GetType().Name + ": " + ex.Message + "; left to stock", 30.0);
                return true;
            }
            if (!hide) return true;
            __result = null;
            if (source != null)
            {
                ParsekLog.VerboseRateLimited("Rewatch", "stock-notice-hidden-" + source,
                    RewatchStockNotices.FormatHiddenScreen(source, __1), 10.0);
                return false;
            }
            ParsekLog.VerboseRateLimited("Rewatch", "mod-notice-hidden-" + __1,
                "Mod notice hidden during the rewatch: '" + __1 + "'", 10.0);
            return false;
        }
    }
}
