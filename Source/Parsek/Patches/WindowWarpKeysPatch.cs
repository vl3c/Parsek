using System;
using System.Reflection;
using HarmonyLib;

namespace Parsek
{
    /// <summary>
    /// Lets stock's <c>TimeWarp.Update</c> read a warp key pressed while the pointer is over a
    /// Parsek window; every rule is in <see cref="ParsekWindowWarpKeys"/>. The mask is put back in
    /// a Finalizer, so an exception inside stock's Update cannot leave the control open.
    /// </summary>
    [HarmonyPatch]
    internal static class WindowWarpKeysPatch
    {
        private const int NotOpened = -1;

        static MethodBase TargetMethod()
        {
            return AccessTools.Method(typeof(TimeWarp), "Update", Type.EmptyTypes);
        }

        static void Prefix(TimeWarp __instance, out int __state)
        {
            __state = NotOpened;
            if (ParsekGameModeGate.CheckInert("WindowWarpKeysPatch.Prefix")) return; // S9 game-mode gate
            try
            {
                if (ParsekWindowWarpKeys.OpenForUpdate())
                    __state = __instance.current_rate_index;
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited(ParsekWindowWarpKeys.Tag, "open-threw",
                    "warp key check threw " + ex.GetType().Name + "; stock's lock applies", 5.0);
            }
        }

        static void Finalizer(TimeWarp __instance, int __state)
        {
            if (__state == NotOpened) return;
            ParsekWindowWarpKeys.CloseAfterUpdate(__state, __instance.current_rate_index);
        }
    }
}
