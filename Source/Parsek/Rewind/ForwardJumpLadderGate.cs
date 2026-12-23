using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>
    /// A forward jump in flight is refused while a loaded kerbal holds a ladder, as stock
    /// refuses rails warp (decompiled KSP 1.12.5, <c>TimeWarp.getMaxOnRailsRateIdx</c>: any
    /// vessel of <c>FlightGlobals.VesselsLoaded</c> with <c>isEVA</c> and
    /// <c>KerbalEVA.OnALadder</c> holds the rate at 0, <c>NOT_WHILE_ON_A_LADDER</c>). The jump
    /// carries every loaded vessel along its own orbit, and a kerbal on a ladder is a vessel a
    /// few metres from his ship: after some orbits he would come out far away from it.
    /// The greyed Forward and Warp to buttons and the jump itself read this one predicate.
    /// </summary>
    internal static class ForwardJumpLadderGate
    {
        /// <summary>The hover line on a greyed forward jump control.</summary>
        internal const string HoverText = "Not while a kerbal is on a ladder";

        /// <summary>Whether a loaded kerbal holds a ladder now; false outside flight.</summary>
        internal static bool KerbalOnLadderNow()
        {
            // The scene read first: headless there is no FlightGlobals to touch.
            return HighLogic.LoadedSceneIsFlight && AnyLoadedKerbalOnLadderCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool AnyLoadedKerbalOnLadderCore()
        {
            var loaded = FlightGlobals.VesselsLoaded;
            for (int i = 0; loaded != null && i < loaded.Count; i++)
            {
                Vessel v = loaded[i];
                if (v == null || !v.isEVA)
                    continue;
                KerbalEVA eva = v.evaController;
                if (eva != null && eva.OnALadder)
                    return true;
            }
            return false;
        }
    }
}
