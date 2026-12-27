using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// Pure presentation helper for the Logistics window's "recently committed
    /// trees not yet eligible" near-miss subsection (M3). Maps the reason a
    /// committed tree is NOT a Supply Run candidate to player-facing text. Two
    /// reason families exist: the six
    /// <see cref="RouteAnalysisStatus"/> reject values (delegated verbatim to
    /// <see cref="RouteCreationFormatters.FormatRejectMessage"/> so the strings are
    /// never duplicated) and the separate not-finished gate
    /// (<see cref="RouteCandidateFinder.IsTreeFinished(RecordingTree, string)"/>), which has no
    /// <see cref="RouteAnalysisStatus"/> and gets the one new hand-written string
    /// here. Unity-free and side-effect-free so it is unit tested directly off the
    /// IMGUI path (mirrors <see cref="LogisticsDeliveryPresentation"/> and the other
    /// Logistics*Presentation siblings).
    /// </summary>
    internal static class LogisticsRejectPresentation
    {
        /// <summary>
        /// Describes why a committed recording tree is not yet a Supply Run
        /// candidate. When <paramref name="notFinished"/> is true the flight is not
        /// committed yet or is being re-flown, and <paramref name="status"/> is ignored.
        /// Otherwise the reason is the analysis status reject message from
        /// <see cref="RouteCreationFormatters.FormatRejectMessage"/>.
        /// </summary>
        internal static string DescribeNearMiss(
            RouteAnalysisStatus status, bool notFinished)
        {
            return DescribeNearMiss(status, notFinished, null);
        }

        /// <summary>
        /// Detail-carrying overload (M2, plan finding 12): passes the
        /// analysis reject detail (e.g. the unaccounted
        /// <see cref="RouteAnalysisStatus.UntrackedCargoGain"/> quantity,
        /// <c>"Ore: 120.0 gained, 100.0 harvested"</c>) through to
        /// <see cref="RouteCreationFormatters.FormatRejectMessage(RouteAnalysisStatus, string)"/>
        /// so the near-miss row names the amount. Without this hop the
        /// near-miss list would show only the generic reject text.
        /// </summary>
        internal static string DescribeNearMiss(
            RouteAnalysisStatus status, bool notFinished, string rejectDetail)
        {
            if (notFinished)
                return LogisticsRejectClauses.NotFinished;

            return RouteCreationFormatters.FormatRejectMessage(status, rejectDetail);
        }
    }
}
