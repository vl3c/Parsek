using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// The warp ladders Parsek drives itself, pure. <see cref="SelectRateIndex"/>: the highest
    /// rate that still leaves room to step down before the target, every downshift instant, 1x
    /// at the target, used by the harness <c>WarpToUT</c> verb (<c>TestCommandWarpToUT</c>, its
    /// own margins: 2.5 s of real time to enter a rung, 0.5 s to stay on it or to step down to a
    /// lower one). A margin is the REAL seconds a rung must be able to run before the target:
    /// rung <c>i</c> is allowed while <c>rates[i] * margin &lt;= remaining game seconds</c>. <see cref="SteppedRateIndex"/>: the
    /// stepped slowdown the Mission Rewatch jump (<see cref="RewatchJumpDrive"/>) and end
    /// approach (<see cref="RewatchEndApproach"/>) use.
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

        /// <summary>
        /// The real seconds rung <paramref name="index"/> must be able to run for: the bottom
        /// rung's own margin on the bottom rung, <paramref name="holdMinRealSeconds"/> on a rung
        /// at or below the one the warp is on (<paramref name="currentIndex"/>: staying, or
        /// stepping down), <paramref name="enterMinRealSeconds"/> on a rung above it.
        /// </summary>
        internal static double MinRealSecondsForRung(int index, int bottomRungIndex, int currentIndex,
            double enterMinRealSeconds, double holdMinRealSeconds, double bottomMinRealSeconds)
        {
            if (index > 0 && index == bottomRungIndex) return bottomMinRealSeconds;
            return index > 0 && index <= currentIndex ? holdMinRealSeconds : enterMinRealSeconds;
        }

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
        /// The stepped slowdown (owner, 2026-12-03: "transition through the warp thresholds so the
        /// game has time to adjust rendering and settle ... permitting the game to settle for
        /// each"), shared by the Mission Rewatch jump and the rewatch end approach, modelled on
        /// stock's own warp-to (decompiled `TimeWarp.autoWarpTo` / `setRate` / `FixedUpdate`):
        /// every step down is stock's eased change, the rate lerping linearly to the next rung
        /// over <paramref name="rampRealS"/> real seconds (stock's lerp is 1 s), and each rung
        /// above the floor then holds <paramref name="holdRealS"/>. Answers the highest rung
        /// <c>k</c> in <c>(floor, ceiling]</c> that, after one more Update at it
        /// (<paramref name="tickRealS"/>, the most one Update can advance), still leaves the game
        /// time of the whole descent below it: for each lower rung <c>j</c> from <c>k-1</c> down
        /// to the floor, the ramp into it (<c>(rates[j+1] + rates[j]) / 2 * ramp</c>, a linear
        /// lerp's average rate) plus, above the floor, its hold (<c>rates[j] * hold</c>). So a
        /// descent visits every rung on its way to the floor and reaches the floor at about zero
        /// remaining; with no ramp it is a plain instant step and hold. Answers the floor when
        /// nothing above it fits or the time is up (NaN, zero or less), the ceiling when the
        /// ceiling is at or below the floor, and 0 for a missing ladder. Rungs at or below 0 are
        /// skipped.
        /// </summary>
        internal static int SteppedRateIndex(double remainingGameS, IList<float> rates, int ceilingIndex,
            int floorIndex, double holdRealS, double rampRealS, double tickRealS)
        {
            return SteppedRateIndex(remainingGameS, rates, ceilingIndex, floorIndex, holdRealS, rampRealS, tickRealS,
                double.PositiveInfinity);
        }

        /// <summary>
        /// <see cref="SteppedRateIndex(double, IList{float}, int, int, double, double, double)"/> with
        /// the hold only on rungs at or under <paramref name="holdMaxRate"/>: a rung above it eases
        /// straight on into the next one, as stock's alarm clock steps its warp down (decompiled
        /// <c>AlarmClockScenario.HandleWarpActions</c> / <c>WarpTransitionCalculator.UTTo1Times</c>:
        /// one 1 s ease per rung, no dwell). Positive infinity holds every rung. A rung above the
        /// threshold also budgets the ease's per-tick overshoot (half a physics tick of its rate
        /// drop), which the hold absorbs on the other rungs.
        /// </summary>
        internal static int SteppedRateIndex(double remainingGameS, IList<float> rates, int ceilingIndex,
            int floorIndex, double holdRealS, double rampRealS, double tickRealS, double holdMaxRate)
        {
            if (rates == null || rates.Count == 0) return 0;
            int top = Math.Min(ceilingIndex, rates.Count - 1);
            if (top <= 0) return 0;
            int floor = Math.Max(0, floorIndex);
            if (top <= floor) return top;
            if (double.IsNaN(remainingGameS) || remainingGameS <= 0.0) return floor;
            double hold = holdRealS > 0.0 && !double.IsInfinity(holdRealS) ? holdRealS : 0.0;
            double ramp = rampRealS > 0.0 && !double.IsInfinity(rampRealS) ? rampRealS : 0.0;
            double tick = tickRealS > 0.0 && !double.IsInfinity(tickRealS) ? tickRealS : DefaultTickRealS;
            int best = floor;
            double below = 0.0;
            double lower = rates[floor] > 0.0 ? rates[floor] : 1.0;
            for (int k = floor + 1; k <= top; k++)
            {
                double rate = rates[k];
                if (rate <= 0.0) continue;
                // The step from this rung into the one below it.
                below += (rate + lower) / 2.0 * ramp;
                // A rung with no hold after its ease has nothing to absorb the ease's overshoot:
                // stock sets the lerped rate once per physics tick and the tick then runs at it
                // (decompiled TimeWarp.FixedUpdate), a left sum over a falling rate that covers
                // half a tick of the rate drop more than the linear lerp.
                if (rate > holdMaxRate && ramp > 0.0)
                    below += (rate - lower) * DefaultTickRealS / 2.0;
                if (remainingGameS - rate * tick < below) break;
                best = k;
                // Above the floor a rung holds before the next step, up to the hold's top rate.
                if (rate <= holdMaxRate)
                    below += rate * hold;
                lower = rate;
            }
            return best;
        }

        /// <summary>Stock's physics tick, used when no frame bound is known.</summary>
        internal const double DefaultTickRealS = 0.02;

        /// <summary>
        /// Whether a step down from <paramref name="currentIndex"/> to <paramref name="targetIndex"/>
        /// may use stock's eased change. A non-instant <c>TimeWarp.SetRate</c> lerps from stock's
        /// previous TARGET rate, not the live one (decompiled <c>assumeWarpRate</c>: <c>last_rate =
        /// tgt_rate</c>), so an eased step is smooth and on the stepped slowdown's plan only when it
        /// is one rung down and the live rate has settled on the current rung. Any other step down
        /// (several rungs, a rate still easing, a warp the player or stock just raised) would first
        /// run at the old target's full rate for up to a second, so it is set instantly.
        /// </summary>
        internal static bool CanEaseStepDown(int currentIndex, int targetIndex, double liveRate, IList<float> rates)
        {
            if (rates == null || currentIndex <= 0 || currentIndex >= rates.Count || targetIndex != currentIndex - 1)
                return false;
            double rung = rates[currentIndex];
            if (!(rung > 0.0) || double.IsNaN(liveRate))
                return false;
            return Math.Abs(liveRate - rung) <= rung * SettledRateTolerance;
        }

        /// <summary>
        /// Whether an eased step down into <paramref name="currentIndex"/> still runs: the live
        /// rate is above the rung by more than <see cref="SettledRateTolerance"/> (stock lerps
        /// from its previous target for 1 s, decompiled <c>TimeWarp.FixedUpdate</c>). The next
        /// planned one-rung step waits for it, so every eased step starts from a settled rung.
        /// </summary>
        internal static bool IsEasingDownInto(int currentIndex, double liveRate, IList<float> rates)
        {
            if (rates == null || currentIndex < 0 || currentIndex >= rates.Count || double.IsNaN(liveRate))
                return false;
            double rung = rates[currentIndex];
            return rung > 0.0 && liveRate > rung * (1.0 + SettledRateTolerance);
        }

        /// <summary>The live rate is settled on its rung within this fraction of the rung's rate.</summary>
        internal const double SettledRateTolerance = 0.01;

        /// <summary>
        /// The rung an instant step down sets: <paramref name="targetIndex"/>, or, when the live
        /// rate is still below that rung (stock still easing a warp the player just raised), the
        /// highest rung at or below the live rate. A step down never raises the clock's rate, so
        /// an instant cap from a climbing warp never jumps up to the cap first.
        /// </summary>
        internal static int InstantStepDownIndex(int targetIndex, double liveRate, IList<float> rates)
        {
            if (rates == null || targetIndex <= 0 || targetIndex >= rates.Count || double.IsNaN(liveRate))
                return targetIndex;
            double ceiling = liveRate * (1.0 + SettledRateTolerance);
            int k = targetIndex;
            while (k > 0 && rates[k] > ceiling)
                k--;
            return k;
        }

        /// <summary>
        /// The rate index to request this frame: the highest <c>i</c> in <c>[0, ceiling]</c> whose
        /// rate is within the optional cap (<paramref name="maxRateCap"/> at or below 0 means none)
        /// and can run its margin before the target (<see cref="MinRealSecondsForRung"/>, which
        /// reads <paramref name="currentIndex"/>, the rung the warp is on now). 0 when nothing
        /// qualifies, the ladder is missing or the target is reached. The ceiling is clamped into
        /// the ladder (a stale ceiling never indexes past it); a negative one answers 0.
        /// </summary>
        internal static int SelectRateIndex(double remainingSeconds, IList<float> warpRates, int maxAllowedIndex,
            double maxRateCap, int currentIndex, double enterMinRealSeconds, double holdMinRealSeconds,
            double bottomMinRealSeconds)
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
                if (rate * MinRealSecondsForRung(i, bottom, currentIndex, enterMinRealSeconds,
                        holdMinRealSeconds, bottomMinRealSeconds) <= remainingSeconds)
                    return i;
            }
            return 0;
        }
    }
}
