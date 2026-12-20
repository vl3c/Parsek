using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>What one Update of a running jump does (design-mission-rewatch.md 13).</summary>
    internal enum RewatchJumpStep
    {
        /// <summary>Keep the rate (it is the one the ladder wants, or stock clamped it and the request stands).</summary>
        Hold,
        /// <summary>The game is paused: the jump waits.</summary>
        Paused,
        /// <summary>Request <c>RateIndex</c> from stock (instant for a downshift).</summary>
        SetRate,
        /// <summary>The clock reached the target at 1x.</summary>
        Arrived,
        /// <summary>The jump stops here; <c>Reason</c> says why. <see cref="RewatchJumpDrive.CancelKeepsRate"/> says whether the rate stays.</summary>
        Cancel,
        /// <summary>Stock is in physics (LOW) warp at 1x: switch it to rails before the ladder runs (the ladder's rungs are rails rates).</summary>
        RailsMode,
    }

    /// <summary>The inputs of one jump tick: plain values, so the decision is pure.</summary>
    internal struct RewatchJumpTickInputs
    {
        internal bool Watching;
        internal string StateName;
        internal bool Paused;
        /// <summary>A stock time warp key (increase, decrease, stop) went down this frame.</summary>
        internal bool WarpKeyPressed;
        /// <summary>
        /// The player used one of stock's warp controls since the last tick (the warp gauge's
        /// buttons, a "Warp to" of the map or a maneuver node, the alarm app's warp; seen by
        /// <c>RewatchJumpWarpControlPatch</c>).
        /// </summary>
        internal bool PlayerWarpControl;
        internal int CurrentRateIndex;
        /// <summary>The live warp rate (inside an eased change it lags the rung).</summary>
        internal float CurrentRate;
        /// <summary>The rate index stock applied after the jump's last request (-1 before the first).</summary>
        internal int LastAppliedIndex;
        /// <summary>The jump's last request (-1 before the first).</summary>
        internal int LastRequestedIndex;
        /// <summary>
        /// The rate moved without the player since the jump's last request (stock's limits, an
        /// alarm, another Parsek step) and the jump has not asked its rung again since.
        /// </summary>
        internal bool ReaskPending;
        /// <summary>Real seconds now (unscaled).</summary>
        internal double RealNow;
        /// <summary>Real seconds of the jump's last request or of the last rate move it saw (NaN: none).</summary>
        internal double LastRateEventReal;
        internal double NowUT;
        internal double TargetUT;
        /// <summary>The next chain seam still to clear (<see cref="RewatchJumpDrive.NextSeamUT"/>), or NaN.</summary>
        internal double SeamUT;
        internal IList<float> Rates;
        internal int CeilingIndex;
        /// <summary>Stock's warp mode is physics (LOW): its rate indices are not the rails rates the ladder reads.</summary>
        internal bool LowMode;
        /// <summary>The most real seconds one Update can advance (the larger of the physics tick and Unity's maximumDeltaTime).</summary>
        internal double TickRealS;
        /// <summary>
        /// True when a stretch under the watch warp cap (<see cref="WatchWarpCap"/>) lies at or
        /// ahead of the watched ghost; false (the default) leaves the jump uncapped.
        /// </summary>
        internal bool CapAhead;
        /// <summary>Game seconds until that stretch, 0 inside one; read only with <see cref="CapAhead"/>.</summary>
        internal double CapSecondsAhead;
    }

    /// <summary>The decision of one jump tick.</summary>
    internal struct RewatchJumpTickResult
    {
        internal RewatchJumpStep Step;
        internal int RateIndex;
        internal bool Instant;
        internal string Reason;
        /// <summary>The rate index differs from the one the jump last applied, and no player input moved it.</summary>
        internal bool Moved;
    }

    /// <summary>
    /// The Mission Rewatch jump's drive, pure (docs/dev/design-mission-rewatch.md 13): a real rails
    /// warp Parsek steps itself (owner, 2026-12-01: "i prefer going through warp, makes it feel
    /// like actually watching the missions instead of teleporting"), on the shared
    /// stepped slowdown (<see cref="WarpLadder.SteppedRateIndex"/>: one rung at a time, each
    /// settling <see cref="RewatchDecisions.WarpStepSettleRealSeconds"/>, every change silent),
    /// slowing to <see cref="SeamRateCap"/> across every chain seam of the mission so the far
    /// watch's hand-over to the next piece (the watched successor's warp-hide exemption) sees the
    /// seam, and 1x at the target. Only the player's own warp input (a stock warp key or one of
    /// stock's warp controls) cancels it, and the rate is then the player's; a rate stock or an
    /// alarm changes is planned around (owner, 2026-12-19).
    /// </summary>
    internal static class RewatchJumpDrive
    {
        /// <summary>The clock is at the target within this (one 1x frame plus rounding).</summary>
        internal const double ArrivalToleranceSeconds = 0.25;
        /// <summary>
        /// The highest rate a chain seam is crossed at. 100x is the rate the watched successor's
        /// warp-hide exemption was built for (todo WATCH-CHAIN-SEAM-WARP-HIDDEN, the owner's
        /// Steam rewatch at 100x): the successor is built from 120 game seconds before the seam,
        /// over a second of real time here.
        /// </summary>
        internal const double SeamRateCap = 100.0;
        /// <summary>Game seconds after a seam the cap still holds, while the watch moves to the next piece.</summary>
        internal const double SeamPassSeconds = 60.0;
        /// <summary>
        /// Game seconds before a seam the cap already holds: the successor is built from 120 game
        /// seconds before the seam, so the descent to the cap ends there and those 120 s run at
        /// the cap (1.2 real seconds at 100x), not inside the last ease into it.
        /// </summary>
        internal const double SeamLeadSeconds = 120.0;
        /// <summary>
        /// The highest rung of a jump's slowdown that still holds
        /// <see cref="RewatchDecisions.WarpStepSettleRealSeconds"/> (owner, 2026-12-19, from the
        /// stock warp-to comparison): a rung above it eases straight on into the next, as stock's
        /// alarm clock steps its warp down; 1000x and below, where the watched scene renders and
        /// the far watch hands over, keep the settle of the owner's 2026-12-03 ruling.
        /// </summary>
        internal const double HoldMaxRate = 1000.0;
        /// <summary>
        /// Real seconds the rate must stay where stock or an alarm moved it before the jump asks
        /// its rung again (once); a request stock grants lower stays granted until the plan changes.
        /// </summary>
        internal const double ReaskRealSeconds = 1.0;
        /// <summary>
        /// The fastest rung a jump climbs to (owner, 2026-12-19). Stock's own rails ladder tops at
        /// 100000x; a warp mod's (BetterTimeWarp: 1e6, 1e7) goes on, and one frame at 1e7 covers
        /// several orbits of a small moon (Ike's 65,518 s), so the bodies strobe. Stock's warp-to
        /// picks the highest rung that still takes over 2.5 real s for the whole trip (decompiled
        /// <c>TimeWarp.getMaxWarpRateForTravel</c>), which for the 26 Ms Duna flyby is 1e6.
        /// </summary>
        internal const double MaxJumpRate = 1e6;

        /// <summary>
        /// The highest rung index whose rate is at most <see cref="MaxJumpRate"/> (by rate, not by
        /// index: ladders differ); 0 for a ladder with no such rung.
        /// </summary>
        internal static int CeilingIndexFor(IList<float> rates)
        {
            int ceiling = 0;
            if (rates == null)
                return ceiling;
            for (int k = 0; k < rates.Count; k++)
                if (rates[k] > 0.0 && rates[k] <= MaxJumpRate)
                    ceiling = k;
            return ceiling;
        }

        /// <summary>
        /// The first seam not yet cleared: the smallest seam UT whose pass window
        /// (<see cref="SeamPassSeconds"/>) still runs past <paramref name="nowUT"/> and that lies
        /// before the target; NaN when none. Order of <paramref name="seams"/> does not matter.
        /// </summary>
        internal static double NextSeamUT(IList<double> seams, double nowUT, double targetUT)
        {
            double best = double.NaN;
            if (seams == null)
                return best;
            for (int i = 0; i < seams.Count; i++)
            {
                double s = seams[i];
                if (double.IsNaN(s) || s + SeamPassSeconds <= nowUT || s >= targetUT)
                    continue;
                if (double.IsNaN(best) || s < best)
                    best = s;
            }
            return best;
        }

        /// <summary>
        /// The rate index for this frame: the stepped slowdown toward the target
        /// (<see cref="WarpLadder.SteppedRateIndex"/>, each rung settles
        /// <see cref="RewatchDecisions.WarpStepSettleRealSeconds"/> on the way down to 1x at the
        /// target), and above <see cref="SeamRateCap"/> only while the same stepped slowdown can
        /// still bring it down to the highest rung at or under the cap by <see cref="SeamLeadSeconds"/>
        /// before the next seam (from there through the seam's pass window the cap holds).
        /// </summary>
        internal static int SelectRateIndex(double nowUT, double targetUT, double seamUT, IList<float> rates,
            int ceilingIndex, double tickRealS)
        {
            return SelectRateIndex(nowUT, targetUT, seamUT, double.NaN, rates, ceilingIndex, tickRealS);
        }

        /// <summary>
        /// <see cref="SelectRateIndex(double, double, double, IList{float}, int, double)"/> under the
        /// watch warp cap (design-far-watch.md 8.6): at most the cap's rung inside a capped
        /// stretch (<paramref name="capSecondsAhead"/> 0), and before one the same stepped
        /// slowdown down to the cap's rung by the stretch's start. NaN: no stretch ahead.
        /// </summary>
        internal static int SelectRateIndex(double nowUT, double targetUT, double seamUT, double capSecondsAhead,
            IList<float> rates, int ceilingIndex, double tickRealS)
        {
            int index = SelectRateIndexUncapped(nowUT, targetUT, seamUT, rates, ceilingIndex, tickRealS);
            if (double.IsNaN(capSecondsAhead) || rates == null)
                return index;
            int cap = WarpLadder.SteppedRateIndex(capSecondsAhead, rates, ceilingIndex, WatchWarpCap.CapIndex(rates),
                RewatchDecisions.WarpStepSettleRealSeconds, RewatchDecisions.WarpStepEaseRealSeconds, tickRealS,
                HoldMaxRate);
            return cap < index ? cap : index;
        }

        private static int SelectRateIndexUncapped(double nowUT, double targetUT, double seamUT, IList<float> rates,
            int ceilingIndex, double tickRealS)
        {
            double dwell = RewatchDecisions.WarpStepSettleRealSeconds;
            double ease = RewatchDecisions.WarpStepEaseRealSeconds;
            int index = WarpLadder.SteppedRateIndex(targetUT - nowUT, rates, ceilingIndex, 0, dwell, ease, tickRealS,
                HoldMaxRate);
            if (double.IsNaN(seamUT) || rates == null)
                return index;
            int capFloor = 0;
            for (int k = 1; k < rates.Count; k++)
                if (rates[k] > 0.0 && rates[k] <= SeamRateCap)
                    capFloor = k;
            int seamCap = WarpLadder.SteppedRateIndex(seamUT - SeamLeadSeconds - nowUT, rates, ceilingIndex, capFloor,
                dwell, ease, tickRealS, HoldMaxRate);
            return seamCap < index ? seamCap : index;
        }

        /// <summary>
        /// One Update of a running jump: leave when the visit left Watching or the player used a
        /// warp key or one of stock's warp controls; wait while paused; at the target, 1x then
        /// Arrived; otherwise the ladder's rung. A rate that moved without the player
        /// (<see cref="RewatchJumpTickResult.Moved"/>: stock's limits, an alarm) is planned from:
        /// above the plan it steps down at once, below it the rung is asked again once, after
        /// <see cref="ReaskRealSeconds"/> of quiet. A rung stock granted lower than asked stays
        /// until the plan changes (each request fires stock's rate-changed event). A step up is
        /// instant (owner, 2026-12-19: start at the top rate at once); a planned one-rung step
        /// down eases and waits for the previous ease to finish.
        /// </summary>
        internal static RewatchJumpTickResult DecideTick(RewatchJumpTickInputs i)
        {
            var r = new RewatchJumpTickResult { Step = RewatchJumpStep.Hold, RateIndex = i.CurrentRateIndex };
            if (!i.Watching)
                return Cancel("state-" + (i.StateName ?? "unknown"));
            if (i.WarpKeyPressed)
                return Cancel("warp-key");
            if (i.PlayerWarpControl)
                return Cancel("warp-control");
            r.Moved = i.LastAppliedIndex >= 0 && i.CurrentRateIndex != i.LastAppliedIndex;
            if (i.Paused)
            {
                r.Step = RewatchJumpStep.Paused;
                return r;
            }
            if (i.LowMode)
            {
                // A physics warp the player had on when pressing `>`: drop it to 1x, then the
                // far watch's rails-mode step switches stock to rails (it only switches at 1x).
                if (i.CurrentRateIndex > 0)
                {
                    r.Step = RewatchJumpStep.SetRate;
                    r.RateIndex = 0;
                    r.Instant = true;
                    return r;
                }
                r.Step = RewatchJumpStep.RailsMode;
                return r;
            }
            if (WarpLadder.HasReached(i.NowUT, i.TargetUT, ArrivalToleranceSeconds))
            {
                if (i.CurrentRateIndex > 0)
                {
                    r.Step = RewatchJumpStep.SetRate;
                    r.RateIndex = 0;
                    r.Instant = true;
                    return r;
                }
                r.Step = RewatchJumpStep.Arrived;
                return r;
            }
            int desired = SelectRateIndex(i.NowUT, i.TargetUT, i.SeamUT,
                i.CapAhead ? i.CapSecondsAhead : double.NaN, i.Rates, i.CeilingIndex, i.TickRealS);
            if (desired == i.CurrentRateIndex)
                return r;
            if (desired > i.CurrentRateIndex)
            {
                // The same rung asked again: only once after a move, after a quiet second; a
                // request stock granted lower is the steady state.
                if (desired == i.LastRequestedIndex)
                {
                    bool moved = r.Moved || i.ReaskPending;
                    if (!moved)
                    {
                        r.Reason = "granted-lower";
                        return r;
                    }
                    bool quiet = double.IsNaN(i.LastRateEventReal) || i.RealNow - i.LastRateEventReal >= ReaskRealSeconds;
                    if (r.Moved || !quiet)
                    {
                        r.Reason = "reask-wait";
                        return r;
                    }
                }
                r.Step = RewatchJumpStep.SetRate;
                r.RateIndex = desired;
                r.Instant = true;
                return r;
            }
            if (desired == i.LastRequestedIndex && i.CurrentRateIndex == i.LastAppliedIndex)
                return r;
            // A planned one-rung step waits while the ease into the current rung still runs:
            // stock's next ease starts from its previous TARGET, so a step taken now would be
            // instant (the rungs above HoldMaxRate have no hold to absorb the ease's end). It
            // waits only while one more tick at the LIVE rate, which mid-ease is still near the
            // rung above, leaves the lower rung's whole descent in time; otherwise (a retarget or
            // a fresh press close ahead) the step is the instant one below.
            if (desired == i.CurrentRateIndex - 1 && !r.Moved
                && WarpLadder.IsEasingDownInto(i.CurrentRateIndex, i.CurrentRate, i.Rates)
                && EaseWaitKeepsTheStep(i, desired))
            {
                r.Reason = "ease-running";
                return r;
            }
            r.Step = RewatchJumpStep.SetRate;
            r.RateIndex = desired;
            // A planned step down is stock's eased change (WarpStepEaseRealSeconds): the stepped
            // slowdown plans each ramp's game time. It is eased only as a one-rung step from a
            // settled rate: stock's ease starts from its previous target rate.
            r.Instant = !WarpLadder.CanEaseStepDown(i.CurrentRateIndex, desired, i.CurrentRate, i.Rates);
            // An instant step down from a rate still easing goes no higher than the live rate.
            if (r.Instant)
                r.RateIndex = WarpLadder.InstantStepDownIndex(desired, i.CurrentRate, i.Rates);
            return r;
        }

        /// <summary>
        /// The rung the plan would pick one tick later at the live rate still allows
        /// <paramref name="desired"/>: a wait for the running ease costs no more than its budget.
        /// </summary>
        internal static bool EaseWaitKeepsTheStep(RewatchJumpTickInputs i, int desired)
        {
            double tick = i.TickRealS > 0.0 && !double.IsInfinity(i.TickRealS) ? i.TickRealS : WarpLadder.DefaultTickRealS;
            double advance = Math.Max(0.0, (double)i.CurrentRate) * tick;
            if (double.IsNaN(advance))
                return false;
            double capAhead = i.CapAhead ? Math.Max(0.0, i.CapSecondsAhead - advance) : double.NaN;
            int later = SelectRateIndex(i.NowUT + advance, i.TargetUT, i.SeamUT, capAhead, i.Rates, i.CeilingIndex,
                i.TickRealS);
            return later >= desired;
        }

        /// <summary>
        /// Whether a cancel leaves the warp rate where it is. Only when the player moved the rate
        /// (a warp key, a stock warp control): that rate is the player's. Every other stop (the
        /// row's `x`, a retarget that cannot start, the visit leaving Watching, the watched
        /// end-spawn drop) drops the rate the jump set back to 1x, so the clock never keeps
        /// running at a rate nobody chose.
        /// </summary>
        internal static bool CancelKeepsRate(string reason)
        {
            return reason == CancelWarpKey || reason == CancelWarpControl;
        }

        internal const string CancelWarpKey = "warp-key";
        internal const string CancelWarpControl = "warp-control";

        private static RewatchJumpTickResult Cancel(string reason)
        {
            return new RewatchJumpTickResult { Step = RewatchJumpStep.Cancel, Reason = reason };
        }

        /// <summary>
        /// The one screen message of a jump start (an event that changed something):
        /// <c>Warping to Descent (Minmus), T+30d 0:50:00</c>; the body is left out when unknown.
        /// </summary>
        internal static string FormatStartMessage(string label, string body, string clock)
        {
            string what = string.IsNullOrEmpty(label) ? "the moment" : label;
            string where = string.IsNullOrEmpty(body) ? "" : " (" + body + ")";
            return "Warping to " + what + where + (string.IsNullOrEmpty(clock) ? "" : ", " + clock);
        }

        /// <summary>The F key in the visit's flight toggles the rewatched mission's Profile window: only while Watching.</summary>
        internal static bool FKeyTogglesProfile(RewatchState state, bool textFieldFocused)
        {
            return state == RewatchState.Watching && !textFieldFocused;
        }

        /// <summary>
        /// Whether a jump request can start now: the visit is Watching and the target is ahead of
        /// the clock. Null when it can, else the refusal token.
        /// </summary>
        internal static string ValidateRequest(RewatchState state, double nowUT, RewatchJumpRequest request)
        {
            if (state != RewatchState.Watching)
                return RefusedNotWatching;
            if (double.IsNaN(request.TargetUT) || double.IsInfinity(request.TargetUT))
                return RefusedNoTarget;
            if (!RewatchJumpRows.IsAhead(request.TargetUT, nowUT))
                return RefusedPassed;
            return null;
        }

        internal const string RefusedNotWatching = "jump-not-watching";
        internal const string RefusedNoTarget = "jump-no-target";
        internal const string RefusedPassed = "jump-target-passed";

        internal static string FormatUT(double ut) => ut.ToString("F1", CultureInfo.InvariantCulture);
    }
}
