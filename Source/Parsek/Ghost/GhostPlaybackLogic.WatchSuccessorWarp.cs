using System.Globalization;

namespace Parsek
{
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// Game seconds before the watched recording's end from which its successor is exempt
        /// from the warp mesh hide: the successor's ghost is built only from its own start, so a
        /// lead only keeps the exemption off a successor that starts long before the seam.
        /// </summary>
        internal const double WatchSuccessorWarpLeadSeconds = 120.0;

        /// <summary>
        /// Pure: is <paramref name="index"/> the watched recording's successor (the slot the
        /// watch moves to at its end) with the clock within
        /// <see cref="WatchSuccessorWarpLeadSeconds"/> of the watched recording's end or past it
        /// (the watch's end hold)? Such a slot is exempt from the warp mesh hide, as the watched
        /// ghost and a continuation coast's takeover are (todo WATCH-CHAIN-SEAM-WARP-HIDDEN).
        /// </summary>
        internal static bool IsWatchSuccessorWarpExempt(int index, int watchedIndex, int successorIndex,
            double currentUT, double watchedEndUT)
        {
            if (watchedIndex < 0 || successorIndex < 0 || index != successorIndex || index == watchedIndex)
                return false;
            if (double.IsNaN(currentUT) || double.IsNaN(watchedEndUT))
                return false;
            return currentUT >= watchedEndUT - WatchSuccessorWarpLeadSeconds;
        }

        /// <summary>
        /// <c>warp hide: watched recording's successor stays built #&lt;i&gt; watched=#&lt;w&gt;
        /// warp=&lt;x&gt;x ut=&lt;ut&gt;</c>.
        /// </summary>
        internal static string FormatWatchSuccessorWarpExemptLine(int index, int watchedIndex,
            float warpRate, double currentUT)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "warp hide: watched recording's successor stays built #{0} watched=#{1} warp={2}x ut={3}",
                index, watchedIndex, warpRate.ToString("0.##", ic), currentUT.ToString("F1", ic));
        }
    }
}
