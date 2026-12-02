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
        /// <summary>Time warp is above what the remaining time allows: set it to <c>RateIndex</c> (instant, silent).</summary>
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
        /// <summary>Stock's physics (LOW) warp: <c>Rates</c> is then the physics ladder.</summary>
        internal bool LowMode;
        internal int CurrentRateIndex;
        internal float CurrentRate;
        /// <summary>The ladder of the current warp mode (rails or physics), read live each Update.</summary>
        internal IList<float> Rates;
        /// <summary>
        /// Real seconds one Update can last: the larger of the physics tick and the last frame's
        /// real time (a frame can run several physics ticks).
        /// </summary>
        internal double TickRealS;
        /// <summary>Real seconds at 1x wanted before the countdown (<see cref="RewatchDecisions.EndSettleRealSeconds"/>).</summary>
        internal double SettleRealS;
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
        /// <summary>The clock is inside the settle: at most the settle's game seconds (at 1x) before the countdown.</summary>
        internal bool InSettleWindow;
    }

    /// <summary>
    /// The end countdown starts before the mission's end (owner, 2026-12-02 18:57Z; design
    /// 11.21), pure: in Watching the session knows the end UT of the line the far watch follows;
    /// the <see cref="RewatchDecisions.EndCountdownSeconds"/> countdown starts that many game
    /// seconds before it, at 1x, while the ghost is still drawn and followed, so the leave comes
    /// at about the end and the camera drone never stands unheld. Before the countdown the clock
    /// runs <see cref="RewatchDecisions.EndSettleRealSeconds"/> at 1x so the renderers settle
    /// (playtest 2026-12-02 ~21:30Z): a warp above 1x is brought down to 1x within a few frames
    /// of reaching the settle (<see cref="EventWarpCap"/>, silent, instant), never earlier, and a
    /// warp raised inside the settle goes back to 1x. Before that the player warps freely.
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

        /// <summary>The physics tick used when none is known (stock's 0.02 s).</summary>
        internal const double DefaultTickRealS = 0.02;

        /// <summary>
        /// The rate index the end approach allows (design 11.21), never above
        /// <paramref name="currentIndex"/>. <paramref name="remainingGameS"/> is the game time to
        /// the countdown's start; the settle begins <paramref name="settleRealS"/> before it (at
        /// 1x a game second is a real second). Inside the settle: 1x (index 0). Before it, a rung
        /// is allowed while one Update at it (<paramref name="tickRealS"/> real seconds) covers at
        /// most half of the game time left to the settle (the far watch's overshoot guard,
        /// <see cref="FarWatchWarpLimits.CeilingRateIndex"/>): the player's rate is untouched
        /// until about two frames before the settle at that rate, then the rate falls within a
        /// few frames, each Update at most halving what is left, and reaches 1x with at most two
        /// frames of the lowest rung left over, so about <paramref name="settleRealS"/> of 1x
        /// remains on any ladder (stock's 5x bottom or a mod's 10x, any top). The current rung is
        /// returned when the ladder is unknown and the settle has not begun.
        /// </summary>
        internal static int EventWarpCap(double remainingGameS, IList<float> rates, int currentIndex,
            double tickRealS, double settleRealS)
        {
            if (currentIndex <= 0 || double.IsNaN(remainingGameS))
                return currentIndex;
            double lead = remainingGameS - (double.IsNaN(settleRealS) || settleRealS < 0.0 ? 0.0 : settleRealS);
            if (!(lead > 0.0))
                return 0;
            if (rates == null || rates.Count == 0)
                return currentIndex;
            double tick = tickRealS > 0.0 && !double.IsInfinity(tickRealS) ? tickRealS : DefaultTickRealS;
            int top = currentIndex < rates.Count ? currentIndex : rates.Count - 1;
            int best = 0;
            for (int k = 1; k <= top; k++)
            {
                double r = rates[k];
                if (r > 0.0 && r * tick <= lead / 2.0)
                    best = k;
            }
            return best;
        }

        /// <summary>
        /// One Watching Update: no end, nothing; at or past the countdown's start, Ending (an
        /// overshoot when not at 1x); a running jump or a pause leave the rate alone (the jump
        /// owns it); else, rails or physics warp alike, cap the rate at
        /// <see cref="EventWarpCap"/> when it is above it.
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
            r.InSettleWindow = !(r.RemainingSeconds > i.SettleRealS);
            if (i.JumpRunning || i.Paused)
                return r;
            int capped = EventWarpCap(r.RemainingSeconds, i.Rates, i.CurrentRateIndex, i.TickRealS, i.SettleRealS);
            if (capped < i.CurrentRateIndex)
            {
                r.Step = RewatchEndApproachStep.CapWarp;
                r.RateIndex = capped;
            }
            return r;
        }
    }
}
