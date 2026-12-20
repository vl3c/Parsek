using System.Globalization;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// Pure presentation helper for the Logistics window "Next delivery" /
    /// "Rechecks in" countdown (H1). Decides WHICH countdown branch to show for a
    /// route given its status, the throttled next-dock-crossing seconds (from
    /// <see cref="RouteOrchestrator.TryComputeSecondsToNextDockCrossing"/>), and the
    /// wait-state retry UT (<see cref="Route.NextEligibilityCheckUT"/>). Unity-free
    /// and side-effect-free, so it is unit tested directly off the IMGUI path
    /// (mirrors <see cref="LogisticsButtonState"/>). This helper only picks the branch
    /// and the seconds; <see cref="LogisticsRoutePresentation"/> renders the Next cell,
    /// its dated hover and the detail line from them.
    /// </summary>
    internal static class LogisticsCountdownPresentation
    {
        /// <summary>Which countdown line the detail panel should render.</summary>
        internal enum CountdownBranch
        {
            /// <summary>No countdown (not ghost-driving, out of span, or no data).</summary>
            None = 0,

            /// <summary>"Rechecks in {countdown}": a blocked wait-state route with a
            /// pending eligibility retry UT, or a station-locked schedule with no launch
            /// scheduled yet (when it scans again, lock plan gap 7).</summary>
            RechecksIn = 1,

            /// <summary>"Next delivery {countdown}": a live next-dock-crossing
            /// countdown.</summary>
            NextDelivery = 2,

            /// <summary>(M5 D8) "Next launch window {countdown}": a windowed
            /// (zero-drift scheduled / re-aim synodic) route's countdown to the
            /// next DELIVERABLE dispatch window's LAUNCH - the honest, stable
            /// number for those bases (per-launch knob timings / loiter cuts
            /// make the exact dock offset builder-internal).</summary>
            NextWindow = 3,
        }

        /// <summary>
        /// Outcome of <see cref="ResolveDetailCountdown"/>: the branch to render plus
        /// the seconds-from-now to feed the window's <c>FormatCountdown</c> call.
        /// </summary>
        internal readonly struct CountdownDecision
        {
            internal CountdownDecision(CountdownBranch branch, double seconds)
            {
                Branch = branch;
                Seconds = seconds;
            }

            /// <summary>The branch to render.</summary>
            internal CountdownBranch Branch { get; }

            /// <summary>Seconds from now to the displayed instant (next dock crossing
            /// for <see cref="CountdownBranch.NextDelivery"/>, next eligibility
            /// recheck for <see cref="CountdownBranch.RechecksIn"/>); 0 for
            /// <see cref="CountdownBranch.None"/>.</summary>
            internal double Seconds { get; }
        }

        /// <summary>
        /// True for the two blocked-but-flying wait states whose detail line shows
        /// the retry-recheck countdown instead of the next-delivery countdown. These
        /// are ghost-driving (the ghost still flies) but transfer nothing until the
        /// wait clears, and they carry a <see cref="Route.NextEligibilityCheckUT"/>
        /// set by the wait-state applier
        /// (<c>RouteStatus.WaitingForResources</c> / <c>DestinationFull</c>).
        /// </summary>
        internal static bool IsWaitState(RouteStatus status)
        {
            return status == RouteStatus.WaitingForResources
                || status == RouteStatus.DestinationFull;
        }

        /// <summary>
        /// Picks the detail-panel countdown branch for a route. The wait-state
        /// retry countdown takes precedence: a blocked route
        /// (<see cref="IsWaitState"/> with a pending
        /// <paramref name="nextEligibilityCheckUT"/> still in the future) shows
        /// "Rechecks in {NextEligibilityCheckUT - now}". Otherwise, when the throttled
        /// next-dock-crossing accessor yielded a finite, positive
        /// <paramref name="secondsToNextDockCrossing"/>
        /// (<paramref name="hasNextCrossing"/> true), it shows
        /// "Next delivery {seconds}". When neither applies it returns
        /// <see cref="CountdownBranch.None"/> (the window draws nothing / a dash).
        /// Pure: no logging (the orchestrator accessor owns the rate-limited log).
        /// </summary>
        /// <param name="status">The route's current status.</param>
        /// <param name="nextEligibilityCheckUT">The route's pending wait-state retry
        /// UT, or null when not waiting.</param>
        /// <param name="hasNextCrossing">Whether the throttled accessor produced a
        /// finite next-dock-crossing.</param>
        /// <param name="secondsToNextDockCrossing">Seconds to the next dock crossing
        /// when <paramref name="hasNextCrossing"/> is true.</param>
        /// <param name="nowUT">Current game UT.</param>
        internal static CountdownDecision ResolveDetailCountdown(
            RouteStatus status,
            double? nextEligibilityCheckUT,
            bool hasNextCrossing,
            double secondsToNextDockCrossing,
            double nowUT)
        {
            return ResolveDetailCountdown(
                status, nextEligibilityCheckUT, hasNextCrossing, secondsToNextDockCrossing,
                hasNextWindow: false, secondsToNextWindow: 0.0, nowUT: nowUT);
        }

        /// <summary>
        /// (M5 D8) Windowed-basis-aware overload: a windowed route (zero-drift
        /// scheduled / re-aim synodic) shows the countdown to its next
        /// DELIVERABLE dispatch window's LAUNCH (<paramref name="hasNextWindow"/>,
        /// from <c>RouteOrchestrator.TryComputeSecondsToNextDispatchWindow</c>)
        /// instead of the flat next-dock formula the H1 helper refuses for those
        /// bases. Precedence: the wait-state retry countdown still wins (a
        /// blocked route shows when it rechecks), then the window launch, then
        /// the flat dock crossing. A flat route always presents
        /// <paramref name="hasNextWindow"/> = false, so its branch selection is
        /// byte-identical to the 5-arg overload. Pure.
        /// </summary>
        internal static CountdownDecision ResolveDetailCountdown(
            RouteStatus status,
            double? nextEligibilityCheckUT,
            bool hasNextCrossing,
            double secondsToNextDockCrossing,
            bool hasNextWindow,
            double secondsToNextWindow,
            double nowUT)
        {
            return ResolveDetailCountdown(
                status, nextEligibilityCheckUT, hasNextCrossing, secondsToNextDockCrossing,
                hasNextWindow, secondsToNextWindow, 0.0, nowUT);
        }

        /// <summary>
        /// The windowed overload, plus a station-locked schedule with no launch scheduled yet
        /// (lock plan gap 7): <paramref name="secondsToScheduleRecheck"/> &gt; 0 when no window
        /// is scheduled and the schedule scans again that many seconds from now. It shows as
        /// the existing recheck branch ("Tries the held run again on ..."), after the wait-state
        /// retry and the window launch and before the flat dock crossing, so an active route
        /// that waits for its first window never reads "No run scheduled". 0 keeps the result
        /// identical to the seven-argument overload. Pure.
        /// </summary>
        internal static CountdownDecision ResolveDetailCountdown(
            RouteStatus status,
            double? nextEligibilityCheckUT,
            bool hasNextCrossing,
            double secondsToNextDockCrossing,
            bool hasNextWindow,
            double secondsToNextWindow,
            double secondsToScheduleRecheck,
            double nowUT)
        {
            // Wait-state retry countdown takes precedence: a blocked route shows when
            // it will next recheck eligibility, not a next-delivery time it cannot
            // currently meet.
            if (IsWaitState(status) && nextEligibilityCheckUT.HasValue)
            {
                double until = nextEligibilityCheckUT.Value - nowUT;
                if (until > 0.0)
                    return new CountdownDecision(CountdownBranch.RechecksIn, until);
            }

            // (M5 D8) Windowed next-dispatch-window launch countdown.
            if (hasNextWindow && secondsToNextWindow > 0.0)
                return new CountdownDecision(CountdownBranch.NextWindow, secondsToNextWindow);

            // A station-locked schedule that has found no launch yet: when it scans again.
            if (!hasNextWindow && secondsToScheduleRecheck > 0.0)
                return new CountdownDecision(CountdownBranch.RechecksIn, secondsToScheduleRecheck);

            // Live next-dock-crossing countdown.
            if (hasNextCrossing && secondsToNextDockCrossing > 0.0)
                return new CountdownDecision(CountdownBranch.NextDelivery, secondsToNextDockCrossing);

            return new CountdownDecision(CountdownBranch.None, 0.0);
        }
    }
}
