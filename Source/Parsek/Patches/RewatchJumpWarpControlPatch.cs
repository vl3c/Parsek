using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using KSP.UI;

namespace Parsek
{
    /// <summary>
    /// The player's own stock warp controls, seen for the Mission Rewatch jump
    /// (docs/dev/design-mission-rewatch.md 13, owner 2026-12-19: a jump ends only on the player's
    /// own warp input) and the warp to a supply route's next run (<see cref="RouteRunWarp"/>). Stock's warp keys are polled by the jump itself; these are the mouse
    /// controls (decompiled KSP 1.12.5): the warp gauge's eight buttons
    /// (<c>UITimeWarpController.ClickTimewarp0</c> to <c>7</c>, each <c>CancelAutoWarp</c> then
    /// <c>SetRate(n)</c>), stock's warp-to (<c>TimeWarp.WarpTo</c>, called by the map's "Warp Here",
    /// a maneuver node's Warp and "warp to next morning") and the alarm app's warp button
    /// (<c>AlarmClockUIFrame.OnWarpTo</c>). The alarm clock's own warp steps
    /// (<c>AlarmClockScenario.HandleWarpActions</c>) and stock's limits call none of these, so a
    /// rate they change is planned around, not taken as the player's. Each prefix only notes the
    /// source; it never changes stock's behaviour.
    /// </summary>
    [HarmonyPatch]
    internal static class RewatchJumpWarpControlPatch
    {
        internal const int GaugeButtonCount = 8;

        static IEnumerable<MethodBase> TargetMethods()
        {
            List<MethodBase> methods = ResolveTargetMethodsForTesting();
            if (methods.Count < GaugeButtonCount + 2)
                ParsekLog.Warn("Rewatch", "Jump warp control patch resolved " + methods.Count + " of "
                    + (GaugeButtonCount + 2) + " stock warp controls; a missing one changes the rate as a stock limit would");
            return methods;
        }

        internal static List<MethodBase> ResolveTargetMethodsForTesting()
        {
            var result = new List<MethodBase>();
            for (int i = 0; i < GaugeButtonCount; i++)
            {
                MethodInfo m = AccessTools.Method(typeof(UITimeWarpController), "ClickTimewarp" + i, Type.EmptyTypes);
                if (m != null) result.Add(m);
            }
            MethodInfo warpTo = AccessTools.Method(typeof(TimeWarp), "WarpTo",
                new[] { typeof(double), typeof(double), typeof(double) });
            if (warpTo != null) result.Add(warpTo);
            MethodInfo alarm = AccessTools.Method(typeof(AlarmClockUIFrame), "OnWarpTo", Type.EmptyTypes);
            if (alarm != null) result.Add(alarm);
            return result;
        }

        /// <summary>The source token the jump logs for a patched method.</summary>
        internal static string SourceFor(string methodName)
        {
            if (string.IsNullOrEmpty(methodName)) return "unknown";
            if (methodName.StartsWith("ClickTimewarp", StringComparison.Ordinal))
                return "gauge-" + methodName.Substring("ClickTimewarp".Length);
            if (methodName == "WarpTo") return "warp-to";
            if (methodName == "OnWarpTo") return "alarm-app-warp";
            return methodName;
        }

        /// <summary>
        /// Whether a gauge click reaches stock's rate change: stock's private
        /// <c>UITimeWarpController.CanSetHighRate</c> (decompiled, UITimeWarpController.cs 246)
        /// returns before <c>CancelAutoWarp</c> / <c>SetRate</c> unless the TIMEWARP control is
        /// unlocked and the game allows high warp. A click stock refuses changes nothing, so it
        /// does not stop the jump. Other sources always count.
        /// </summary>
        internal static bool CountsAsPlayerWarpControl(string source, bool timeWarpUnlocked, bool canTimeWarpHigh)
        {
            if (source == null || !source.StartsWith("gauge-", StringComparison.Ordinal))
                return true;
            return timeWarpUnlocked && canTimeWarpHigh;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadTimeWarpUnlocked()
        {
            return InputLockManager.IsUnlocked(ControlTypes.TIMEWARP);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool ReadCanTimeWarpHigh()
        {
            Game game = HighLogic.CurrentGame;
            return game == null || game.Parameters == null || game.Parameters.Flight == null
                || game.Parameters.Flight.CanTimeWarpHigh;
        }

        static void Prefix(MethodBase __originalMethod)
        {
            if (ParsekGameModeGate.CheckInert("RewatchJumpWarpControlPatch.Prefix")) return; // S9 game-mode gate
            try
            {
                if (!RewatchSession.IsJumpRunning && !RouteRunWarp.IsRunning)
                    return;
                string source = SourceFor(__originalMethod != null ? __originalMethod.Name : null);
                bool gauge = source.StartsWith("gauge-", StringComparison.Ordinal);
                if (gauge && !CountsAsPlayerWarpControl(source, ReadTimeWarpUnlocked(), ReadCanTimeWarpHigh()))
                {
                    ParsekLog.VerboseRateLimited("Rewatch", "jump-gauge-click-refused",
                        "Jump: stock refuses the warp gauge click source=" + source + ", the jump goes on", 5.0);
                    return;
                }
                RewatchSession.NotePlayerWarpControl(source);
                RouteRunWarp.NotePlayerWarpControl(source);
            }
            catch (Exception ex)
            {
                ParsekLog.WarnRateLimited("Rewatch", "jump-warp-control-patch-threw",
                    "jump warp control patch threw " + ex.GetType().Name + "; the stock control runs as usual", 5.0);
            }
        }
    }
}
