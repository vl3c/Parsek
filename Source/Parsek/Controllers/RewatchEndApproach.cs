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
        /// <summary>Time warp is above what the remaining time allows: set it to <c>RateIndex</c> (silent; <c>Instant</c> says how).</summary>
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
        /// The most real seconds one Update can advance: the larger of the physics tick and
        /// Unity's maximumDeltaTime.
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
        /// <summary>
        /// CapWarp sets the rate instantly: inside the settle, or any step that is not a planned
        /// one-rung step from a settled rate (<see cref="WarpLadder.CanEaseStepDown"/>).
        /// </summary>
        internal bool Instant;
    }

    /// <summary>
    /// The end countdown starts before the mission's end (owner, 2026-12-02 18:57Z; design
    /// 11.21), pure: in Watching the session knows the end UT of the line the far watch follows;
    /// the <see cref="RewatchDecisions.EndCountdownSeconds"/> countdown starts that many game
    /// seconds before it, at 1x, while the ghost is still drawn and followed, so the leave comes
    /// at about the end and the camera drone never stands unheld. Before the countdown the clock
    /// runs <see cref="RewatchDecisions.EndSettleRealSeconds"/> at 1x so the renderers settle
    /// (playtest 2026-12-02 ~21:30Z): a warp above 1x steps down one rung at a time, each
    /// running <see cref="RewatchDecisions.WarpStepSettleRealSeconds"/> (owner card 2026-12-03),
    /// reaching 1x as the settle begins (<see cref="EventWarpCap"/>, silent, each planned step
    /// eased), and a warp raised above the cap (inside the settle or before it) goes back at once. Before that the player warps freely.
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
        internal const double DefaultTickRealS = WarpLadder.DefaultTickRealS;

        /// <summary>
        /// The rate index the end approach allows (design 11.21), never above
        /// <paramref name="currentIndex"/>. <paramref name="remainingGameS"/> is the game time to
        /// the countdown's start; the settle begins <paramref name="settleRealS"/> before it (at
        /// 1x a game second is a real second). Inside the settle: 1x (index 0). Before it, the
        /// stepped slowdown toward the settle (<see cref="WarpLadder.SteppedRateIndex"/>, owner
        /// card 2026-12-03): the player's rate is untouched until the rungs below it need the time
        /// left, then the warp steps down one rung at a time, each running
        /// <paramref name="dwellRealS"/>, and reaches 1x as the settle begins, on any ladder. The
        /// current rung is returned when the ladder is unknown and the settle has not begun.
        /// </summary>
        internal static int EventWarpCap(double remainingGameS, IList<float> rates, int currentIndex,
            double tickRealS, double settleRealS, double dwellRealS, double easeRealS)
        {
            if (currentIndex <= 0 || double.IsNaN(remainingGameS))
                return currentIndex;
            double lead = remainingGameS - (double.IsNaN(settleRealS) || settleRealS < 0.0 ? 0.0 : settleRealS);
            if (!(lead > 0.0))
                return 0;
            if (rates == null || rates.Count == 0)
                return currentIndex;
            return WarpLadder.SteppedRateIndex(lead, rates, currentIndex, 0, dwellRealS, easeRealS, tickRealS);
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
            int capped = EventWarpCap(r.RemainingSeconds, i.Rates, i.CurrentRateIndex, i.TickRealS, i.SettleRealS,
                RewatchDecisions.WarpStepSettleRealSeconds, RewatchDecisions.WarpStepEaseRealSeconds);
            if (capped < i.CurrentRateIndex)
            {
                r.Step = RewatchEndApproachStep.CapWarp;
                r.RateIndex = capped;
                r.Instant = r.InSettleWindow
                    || !WarpLadder.CanEaseStepDown(i.CurrentRateIndex, capped, i.CurrentRate, i.Rates);
                // An instant cap from a warp still climbing (the player's raise) goes to the
                // highest rung at or below the live rate, never up to the cap first.
                if (r.Instant)
                    r.RateIndex = WarpLadder.InstantStepDownIndex(capped, i.CurrentRate, i.Rates);
            }
            return r;
        }
    }
}
