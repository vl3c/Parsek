using System.Collections.Generic;
using Parsek.Logistics;

namespace Parsek
{
    /// <summary>
    /// Pure presentation helper for the main-window Logistics button: the
    /// hard-broken-state detection that drives the red tint. Unity-free and
    /// side-effect-free so it is unit tested directly (mirrors
    /// <see cref="SelectiveSpawnUI"/>, the pure static helper class backing the
    /// Real Spawn Control button). The button itself is drawn in
    /// <see cref="ParsekUI"/> with a plain "Logistics" label.
    /// </summary>
    internal static class LogisticsButtonState
    {
        /// <summary>
        /// True when any status in the sequence is a hard-broken route state
        /// (<see cref="RouteStatus.EndpointLost"/>,
        /// <see cref="RouteStatus.MissingSourceRecording"/>, or
        /// <see cref="RouteStatus.SourceChanged"/>). The broken set is NOT
        /// duplicated here: it is delegated to <see cref="RouteStatusPolicy.Broken"/>,
        /// the single source of truth whose exhaustive switch fails loudly when a
        /// new RouteStatus is added without being classified, so the button tint
        /// and the policy can never diverge. Returns false on a null sequence and
        /// early-returns on the first broken status.
        /// </summary>
        internal static bool AnyRouteHardBroken(IEnumerable<RouteStatus> statuses)
        {
            if (statuses == null)
                return false;
            foreach (RouteStatus status in statuses)
            {
                if (RouteStatusPolicy.Broken(status))
                    return true;
            }
            return false;
        }

        internal const string NormalTooltip = "Supply routes that repeat a delivery you already flew.";
        internal const string BrokenTooltip = "A supply route cannot deliver. Open to see which one.";

        /// <summary>
        /// The button's hover: the reason of the red colour while it is red, else what the window
        /// is for (owner, 2026-12-29). <paramref name="red"/> is the value that tints the button,
        /// so the colour and its reason never differ. Pure.
        /// </summary>
        internal static string Tooltip(bool red) => red ? BrokenTooltip : NormalTooltip;
    }
}
