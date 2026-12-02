using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The rails warp ladder Parsek drives itself, pure: pick the highest rate that still leaves
    /// room to step down before the target, every downshift instant, 1x at the target. Shared by
    /// the harness <c>WarpToUT</c> verb (<c>TestCommandWarpToUT</c>, which keeps its own margins:
    /// 2.5 s of real time a rung, 0.5 s on the bottom rung) and the Mission Rewatch jump
    /// (<see cref="RewatchJumpDrive"/>, a player's margins), so a lane proves the code the player
    /// runs. A margin is the REAL seconds a rung must be able to run before the target: rung
    /// <c>i</c> is allowed while <c>rates[i] * margin &lt;= remaining game seconds</c>.
    /// </summary>
    internal static class WarpLadder
    {
        /// <summary>
        /// The index of the BOTTOM rung: the lowest index above 0 whose rate is above 1x, or -1
        /// when the ladder has none (missing, empty, or only 1x).
        /// </summary>
        internal static int BottomRungIndex(IList<float> warpRates)
        {
            if (warpRates == null) return -1;
            for (int i = 1; i < warpRates.Count; i++)
                if (warpRates[i] > 1.0f) return i;
            return -1;
        }

        /// <summary>The real seconds rung <paramref name="index"/> must be able to run for.</summary>
        internal static double MinRealSecondsForRung(int index, int bottomRungIndex,
            double upperMinRealSeconds, double bottomMinRealSeconds)
            => index > 0 && index == bottomRungIndex ? bottomMinRealSeconds : upperMinRealSeconds;

        /// <summary>
        /// Every downshift (and 1x) is set with stock's instant change: an eased downshift keeps
        /// the clock running near the higher rate for the ramp's length. Upshifts keep stock's ramp.
        /// </summary>
        internal static bool ShouldSetRateInstantly(int desiredIndex, int currentIndex)
            => desiredIndex <= 0 || desiredIndex < currentIndex;

        /// <summary>One-sided: the clock reached (or passed) the target within tolerance.</summary>
        internal static bool HasReached(double currentUT, double targetUT, double toleranceSeconds)
            => currentUT >= targetUT - toleranceSeconds;

        /// <summary>
        /// The rate index to request this frame: the highest <c>i</c> in <c>[0, ceiling]</c> whose
        /// rate is within the optional cap (<paramref name="maxRateCap"/> at or below 0 means none)
        /// and can run its margin before the target. 0 when nothing qualifies, the ladder is
        /// missing or the target is reached. The ceiling is clamped into the ladder (a stale
        /// ceiling never indexes past it); a negative one answers 0.
        /// </summary>
        internal static int SelectRateIndex(double remainingSeconds, IList<float> warpRates, int maxAllowedIndex,
            double maxRateCap, double upperMinRealSeconds, double bottomMinRealSeconds)
        {
            if (warpRates == null || warpRates.Count == 0) return 0;
            if (double.IsNaN(remainingSeconds) || remainingSeconds <= 0.0) return 0;
            int ceiling = maxAllowedIndex;
            if (ceiling > warpRates.Count - 1) ceiling = warpRates.Count - 1;
            bool capped = maxRateCap > 0.0;
            int bottom = BottomRungIndex(warpRates);
            for (int i = ceiling; i > 0; i--)
            {
                double rate = warpRates[i];
                if (rate <= 0.0) continue;
                if (capped && rate > maxRateCap) continue;
                if (rate * MinRealSecondsForRung(i, bottom, upperMinRealSeconds, bottomMinRealSeconds)
                    <= remainingSeconds)
                    return i;
            }
            return 0;
        }
    }
}
