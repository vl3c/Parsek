using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Captures the completion kinds stock sets on a progress node (todo
    /// REPLAY-MANNED-UPGRADE-LOST). Every crew-sensitive node calls
    /// <c>ProgressNode.CrewSensitiveComplete(Vessel / ProtoVessel)</c> on each achievement,
    /// before it completes the node (decompiled KSP 1.12.5); on a node already complete that
    /// call is the only trace of a crewed or uncrewed repeat. The prefix keeps the flags (and
    /// whether the node was already complete) as they were, the postfix hands them to <see cref="GameStateRecorder.OnMilestoneKindsChanged"/>,
    /// which stages one event per kind turned on. Nothing here changes stock state.
    /// <para>In a multiplayer save it also notes the ship of a first fly-by (<see cref="FlybyCapture"/>): this call
    /// names it, and the completion that follows does not.</para>
    /// </summary>
    [HarmonyPatch]
    internal static class MilestoneKindCapturePatch
    {
        internal struct KindsBefore
        {
            internal bool Valid;
            internal bool Complete;
            internal bool Manned;
            internal bool Unmanned;
        }

        static IEnumerable<MethodBase> TargetMethods()
        {
            return ResolveTargetMethodsForTesting();
        }

        internal static List<MethodBase> ResolveTargetMethodsForTesting()
        {
            var methods = new List<MethodBase>();
            foreach (Type host in new[] { typeof(Vessel), typeof(ProtoVessel) })
            {
                MethodBase m = AccessTools.DeclaredMethod(typeof(ProgressNode), "CrewSensitiveComplete",
                    new[] { host });
                if (m == null)
                    ParsekLog.Warn("GameStateRecorder",
                        $"ProgressNode.CrewSensitiveComplete({host.Name}) not found - crewed / uncrewed " +
                        "milestone kinds are not captured from it");
                else
                    methods.Add(m);
            }
            return methods;
        }

        static void Prefix(ProgressNode __instance, out KindsBefore __state)
        {
            __state = default(KindsBefore);
            if (ParsekGameModeGate.CheckInert("MilestoneKindCapturePatch.Prefix")) return; // S9 game-mode gate
            if (__instance == null)
                return;
            __state = new KindsBefore
            {
                Valid = true,
                Complete = __instance.IsComplete,
                Manned = __instance.IsCompleteManned,
                Unmanned = __instance.IsCompleteUnmanned
            };
        }

        static void Postfix(ProgressNode __instance, object __0, KindsBefore __state)
        {
            if (!__state.Valid || __instance == null)
                return;
            try
            {
                if ((__instance.IsCompleteManned && !__state.Manned)
                    || (__instance.IsCompleteUnmanned && !__state.Unmanned))
                {
                    GameStateRecorder.OnMilestoneKindsChanged(__instance, __state.Manned, __state.Unmanned,
                        __state.Complete, ReadUniversalTime());
                }
                if (FactCapture.Armed && !__state.Complete)
                    FlybyCapture.Report(__instance, __0 as Vessel);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("GameStateRecorder",
                    $"MilestoneKindCapturePatch: kind capture threw {ex.GetType().Name}: {ex.Message}");
            }
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadUniversalTime()
        {
            return Planetarium.GetUniversalTime();
        }
    }
}
