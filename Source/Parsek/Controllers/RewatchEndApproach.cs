using System.Collections.Generic;

namespace Parsek
{
    /// <summary>What one Watching Update of the approach to the watched line's end does (design-mission-rewatch.md 4, 11.21).</summary>
    internal enum RewatchEndApproachStep
    {
        /// <summary>No end to approach (no line end UT, no profile): the far watch's end starts the countdown, as before.</summary>
        None,
        /// <summary>Nothing to do this Update.</summary>
        Hold,
        /// <summary>Time warp is above what the remaining time allows: lower it to <c>RateIndex</c> (instant).</summary>
        CapWarp,
        /// <summary>The clock reached the end UT minus the countdown: enter Ending now.</summary>
        StartEnding,
    }

    /// <summary>The inputs of one approach Update: plain values, so the decision is pure.</summary>
    internal struct RewatchEndApproachInputs
    {
        /// <summary>The end UT of the line the far watch follows, or NaN.</summary>
        internal double EndUT;
        internal double NowUT;
        /// <summary>A jump runs or is queued: its drive owns the warp.</summary>
        internal bool JumpRunning;
        internal bool Paused;
        /// <summary>Stock's physics (LOW) warp: its indices are not the rails rates the ladder reads.</summary>
        internal bool LowMode;
        internal int CurrentRateIndex;
        internal float CurrentRate;
        internal IList<float> Rates;
    }

    /// <summary>The decision of one approach Update.</summary>
    internal struct RewatchEndApproachResult
    {
        internal RewatchEndApproachStep Step;
        internal int RateIndex;
        /// <summary>StartEnding with the clock not at 1x (a big frame, a jump's warp): the countdown drops it.</summary>
        internal bool Overshoot;
        /// <summary>Game seconds from now to the countdown's start (negative once past it).</summary>
        internal double RemainingSeconds;
    }

    /// <summary>
    /// The end countdown starts before the mission's end (owner, 2026-12-02 18:57Z; design
    /// 11.21), pure: in Watching the session knows the end UT of the line the far watch follows;
    /// the <see cref="RewatchDecisions.EndCountdownSeconds"/> countdown starts that many game
    /// seconds before it, at 1x, while the ghost is still drawn and followed, so the leave comes
    /// at about the end and the camera drone never stands unheld. While the player's warp is above
    /// 1x it is lowered as the end approaches, on the jump's own ladder and margins
    /// (<see cref="WarpLadder"/>, <see cref="RewatchJumpDrive"/>), so the clock reaches the
    /// countdown's start at 1x; it is never raised.
    /// </summary>
    internal static class RewatchEndApproach
    {
        /// <summary>The UT the countdown starts at: the end UT minus the countdown.</summary>
        internal static double CountdownStartUT(double endUT)
            => endUT - RewatchDecisions.EndCountdownSeconds;

        /// <summary>A usable end UT: finite.</summary>
        internal static bool HasEnd(double endUT)
            => !double.IsNaN(endUT) && !double.IsInfinity(endUT);

        /// <summary>
        /// Ending starts now: the end is known and the clock is at or past the end UT minus the
        /// countdown (at 1x, or overshot under warp).
        /// </summary>
        internal static bool ShouldStartEndingEarly(double endUT, double nowUT)
            => HasEnd(endUT) && !double.IsNaN(nowUT) && nowUT >= CountdownStartUT(endUT);

        /// <summary>
        /// The rate index the approach allows: the shared ladder's pick for the game seconds left
        /// to the countdown's start (the jump's margins), when the current index is above it;
        /// otherwise the current index (never raised).
        /// </summary>
        internal static int CappedRateIndex(double endUT, double nowUT, IList<float> rates, int currentIndex)
        {
            if (!HasEnd(endUT) || rates == null || rates.Count == 0 || currentIndex <= 0)
                return currentIndex;
            double remaining = CountdownStartUT(endUT) - nowUT;
            int pick = WarpLadder.SelectRateIndex(remaining, rates, rates.Count - 1, 0.0,
                RewatchJumpDrive.UpperMinRealSeconds, RewatchJumpDrive.BottomMinRealSeconds);
            return currentIndex > pick ? pick : currentIndex;
        }

        /// <summary>
        /// One Watching Update: no end, nothing; at or past the countdown's start, Ending (an
        /// overshoot when not at 1x); a running jump, a pause or a physics warp leave the rate
        /// alone (the jump owns it; physics warp is 4x at most and the overshoot start covers
        /// it); else lower the rate when the ladder allows less than the current one.
        /// </summary>
        internal static RewatchEndApproachResult Decide(RewatchEndApproachInputs i)
        {
            var r = new RewatchEndApproachResult
            {
                Step = RewatchEndApproachStep.Hold,
                RateIndex = i.CurrentRateIndex,
                RemainingSeconds = HasEnd(i.EndUT) ? CountdownStartUT(i.EndUT) - i.NowUT : double.NaN,
            };
            if (!HasEnd(i.EndUT))
            {
                r.Step = RewatchEndApproachStep.None;
                return r;
            }
            if (ShouldStartEndingEarly(i.EndUT, i.NowUT))
            {
                r.Step = RewatchEndApproachStep.StartEnding;
                r.Overshoot = !RewatchDecisions.IsWarpAt1x(i.CurrentRateIndex, i.CurrentRate);
                return r;
            }
            if (i.JumpRunning || i.Paused || i.LowMode)
                return r;
            int capped = CappedRateIndex(i.EndUT, i.NowUT, i.Rates, i.CurrentRateIndex);
            if (capped < i.CurrentRateIndex)
            {
                r.Step = RewatchEndApproachStep.CapWarp;
                r.RateIndex = capped;
            }
            return r;
        }
    }
}
