using System;
using System.Runtime.CompilerServices;
using HarmonyLib;

namespace Parsek.Patches
{
    /// <summary>
    /// Opens the <see cref="EvaConstructionPickupScope"/> around stock's
    /// <c>EVAConstructionModeEditor.PickupPart()</c> (private, no arguments) and closes it in
    /// a finalizer, so the pocket classifier can tell the <c>onVesselWillDestroy</c> that
    /// <c>PickupPart</c>'s own <c>hoveredPart.vessel.Die()</c> raises from any other death.
    /// Decompiled KSP 1.12.5: <c>PickupPart</c> reads <c>Mouse.HoveredPart</c> into a local at
    /// its first non-guard instruction and nothing between that read and <c>Die()</c> assigns
    /// <c>Mouse.HoveredPart</c> or the part's <c>vessel</c>, so the prefix's read names the
    /// part and the vessel that die. A call that returns early (a stale attach, a vessel that
    /// is not Debris / DroppedPart, <c>CanPartBeEdited</c> false) kills nothing, and its scope
    /// closes unused.
    /// </summary>
    [HarmonyPatch(typeof(EVAConstructionModeEditor), "PickupPart")]
    internal static class EvaConstructionPickupScopePatch
    {
        private const string Tag = EvaConstructionPickupScope.Tag;

        static void Prefix(out bool __state)
        {
            __state = false;
            if (ParsekGameModeGate.CheckInert("EvaConstructionPickupScopePatch.Prefix")) return; // S9 game-mode gate
            __state = OpenFor(ReadHoveredPartCore());
        }

        static Exception Finalizer(Exception __exception, bool __state)
        {
            if (__state)
                EvaConstructionPickupScope.Close();
            return __exception;
        }

        /// <summary>
        /// Opens the scope for <paramref name="part"/> and its vessel; false (nothing opened)
        /// when there is no part or it has no vessel. The prefix calls it with the hovered
        /// part; an in-game test calls it directly and closes with
        /// <see cref="EvaConstructionPickupScope.Close"/>.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        internal static bool OpenFor(Part part)
        {
            try
            {
                if (part == null)
                {
                    ParsekLog.Verbose(Tag, "Pick-up scope not opened: no hovered part");
                    return false;
                }
                Vessel vessel = part.vessel;
                if (vessel == null)
                {
                    ParsekLog.Verbose(Tag, "Pick-up scope not opened: the hovered part has no vessel");
                    return false;
                }
                EvaConstructionPickupScope.Open(
                    vessel, vessel.persistentId, part, part.persistentId,
                    part.partInfo != null ? part.partInfo.name : null);
                return true;
            }
            catch (Exception ex)
            {
                ParsekLog.Warn(Tag, "Pick-up scope not opened: reading the hovered part threw: " + ex.Message);
                return false;
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Part ReadHoveredPartCore()
        {
            return Mouse.HoveredPart;
        }
    }
}
