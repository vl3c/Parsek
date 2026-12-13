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
        internal int CurrentRateIndex;
        /// <summary>The live warp rate (inside an eased change it lags the rung).</summary>
        internal float CurrentRate;
        /// <summary>The rate index stock applied after the jump's last request (-1 before the first).</summary>
        internal int LastAppliedIndex;
        /// <summary>The jump's last request (-1 before the first).</summary>
        internal int LastRequestedIndex;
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
    }

    /// <summary>
    /// The Mission Rewatch jump's drive, pure (docs/dev/design-mission-rewatch.md 13): a real rails
    /// warp Parsek steps itself (owner, 2026-12-01: "i prefer going through warp, makes it feel
    /// like actually watching the missions instead of teleporting"), on the shared
    /// stepped slowdown (<see cref="WarpLadder.SteppedRateIndex"/>: one rung at a time, each
    /// settling <see cref="RewatchDecisions.WarpStepSettleRealSeconds"/>, every change silent),
    /// slowing to <see cref="SeamRateCap"/> across every chain seam of the mission so the far
    /// watch's hand-over to the next piece (the watched successor's warp-hide exemption) sees the
    /// seam, and 1x at the target. A stock
    /// warp key or a rate the jump did not set cancels it; the rate is then the player's.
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
                RewatchDecisions.WarpStepSettleRealSeconds, RewatchDecisions.WarpStepEaseRealSeconds, tickRealS);
            return cap < index ? cap : index;
        }

        private static int SelectRateIndexUncapped(double nowUT, double targetUT, double seamUT, IList<float> rates,
            int ceilingIndex, double tickRealS)
        {
            double dwell = RewatchDecisions.WarpStepSettleRealSeconds;
            double ease = RewatchDecisions.WarpStepEaseRealSeconds;
            int index = WarpLadder.SteppedRateIndex(targetUT - nowUT, rates, ceilingIndex, 0, dwell, ease, tickRealS);
            if (double.IsNaN(seamUT) || rates == null)
                return index;
            int capFloor = 0;
            for (int k = 1; k < rates.Count; k++)
                if (rates[k] > 0.0 && rates[k] <= SeamRateCap)
                    capFloor = k;
            int seamCap = WarpLadder.SteppedRateIndex(seamUT - SeamLeadSeconds - nowUT, rates, ceilingIndex, capFloor,
                dwell, ease, tickRealS);
            return seamCap < index ? seamCap : index;
        }

        /// <summary>
        /// One Update of a running jump: leave when the visit left Watching, a warp key went down
        /// or the rate moved without the jump; wait while paused; at the target, 1x then Arrived;
        /// otherwise request the ladder's rung when it differs from the last request (a rung stock
        /// clamped is not asked again every frame).
        /// </summary>
        internal static RewatchJumpTickResult DecideTick(RewatchJumpTickInputs i)
        {
            var r = new RewatchJumpTickResult { Step = RewatchJumpStep.Hold, RateIndex = i.CurrentRateIndex };
            if (!i.Watching)
                return Cancel("state-" + (i.StateName ?? "unknown"));
            if (i.WarpKeyPressed)
                return Cancel("warp-key");
            if (i.LastAppliedIndex >= 0 && i.CurrentRateIndex != i.LastAppliedIndex)
                return Cancel("rate-changed");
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
            if (desired == i.LastRequestedIndex && i.CurrentRateIndex == i.LastAppliedIndex)
                return r;
            r.Step = RewatchJumpStep.SetRate;
            r.RateIndex = desired;
            // A step is stock's eased change (WarpStepEaseRealSeconds), up as well as down: the
            // stepped slowdown plans each ramp's game time. A step down is eased only as a planned
            // one-rung step from a settled rate: stock's ease starts from its previous target rate,
            // so a step down while the climb still eases would first jump back up to the top rung.
            r.Instant = desired < i.CurrentRateIndex
                && !WarpLadder.CanEaseStepDown(i.CurrentRateIndex, desired, i.CurrentRate, i.Rates);
            // An instant step down from a climb still easing goes no higher than the live rate.
            if (r.Instant)
                r.RateIndex = WarpLadder.InstantStepDownIndex(desired, i.CurrentRate, i.Rates);
            return r;
        }

        /// <summary>
        /// Whether a cancel leaves the warp rate where it is. Only when the player or stock moved
        /// the rate (a warp key, a rate the jump did not set): that rate is the player's. Every
        /// other stop (the row's `x`, a retarget that cannot start, the visit leaving Watching)
        /// drops the rate the jump set back to 1x, so the clock never keeps running at a rate
        /// nobody chose.
        /// </summary>
        internal static bool CancelKeepsRate(string reason)
        {
            return reason == "warp-key" || reason == "rate-changed";
        }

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
