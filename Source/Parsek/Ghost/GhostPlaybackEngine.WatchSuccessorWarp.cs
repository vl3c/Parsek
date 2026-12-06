using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The watched recording's successor keeps its mesh at high warp (todo
    /// WATCH-CHAIN-SEAM-WARP-HIDDEN): at a chain seam or a same-vessel branch the watch moves to
    /// the next recording's ghost (the policy's auto-follow, <c>FindNextWatchTarget</c> and
    /// <c>TransferWatchToNextSegment</c>), which needs that ghost built. Above 50x outside map
    /// view the warp mesh hide returned before the successor was ever built, so the watch held
    /// its ended ghost until the player opened map view or the hold ran out, and a far watch's
    /// drone jumped to wherever the successor was by then.
    /// </summary>
    internal partial class GhostPlaybackEngine
    {
        /// <summary>
        /// Delegate set by the policy: is slot <c>index</c> the successor of the watched slot
        /// <c>watchedIndex</c> (the auto-follow's own pick) with the clock at <c>currentUT</c>
        /// near or past the watched recording's end
        /// (<see cref="GhostPlaybackLogic.IsWatchSuccessorWarpExempt"/>)? Arguments: index,
        /// watched index, current UT.
        /// </summary>
        internal System.Func<int, int, double, bool> IsWatchSuccessorWarpExemptSlot;

        /// <summary>Is index <paramref name="i"/> the watched recording's successor, due now?</summary>
        internal bool IsWatchSuccessorSlot(int i, FrameContext ctx)
        {
            int watched = ctx.protectedIndex;
            return IsWatchSuccessorWarpExemptSlot != null && watched >= 0 && watched != i
                && IsWatchSuccessorWarpExemptSlot(i, watched, ctx.currentUT);
        }

        /// <summary>
        /// The successor's warp-hide exemption, read inside the watched exemption
        /// (<see cref="ExemptWatchedGhostFromWarpHide"/>), with one rate-limited line.
        /// </summary>
        private bool ExemptWatchSuccessorFromWarpHide(int i, FrameContext ctx)
        {
            if (!IsWatchSuccessorSlot(i, ctx))
                return false;
            ParsekLog.InfoRateLimited("Engine", "warp-hide-watch-successor-" + i.ToString(CultureInfo.InvariantCulture),
                GhostPlaybackLogic.FormatWatchSuccessorWarpExemptLine(i, ctx.protectedIndex, ctx.warpRate, ctx.currentUT), 5.0);
            return true;
        }
    }
}
