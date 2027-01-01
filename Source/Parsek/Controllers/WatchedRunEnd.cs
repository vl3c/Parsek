using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A watched route run that is over while the next launch is held. The scenes draw no ship of such a mission
    /// (<c>MissionLoopUnitBuilder.WaitingOwners</c>), and with back-to-back launches it goes in the frame the run ends,
    /// before the watch has had its end: the hold at the last place and the countdown that every end of a run has
    /// (design-far-watch.md 13, items 16 and 31). So the flight scene keeps the unit the watch is on, standing in the wait after
    /// that run, until the watch has left it or a launch leaves. A mission that is paused, stopped or deleted has no unit to
    /// keep, and one whose ship is still under way keeps none: there the watch ends at once.
    /// </summary>
    internal sealed class WatchedRunEnd
    {
        private GhostPlaybackLogic.LoopUnitSet live;
        private GhostPlaybackLogic.LoopUnitSet view;
        private GhostPlaybackLogic.LoopUnit ended;

        /// <summary>The set without the kept unit, as the units were resolved last.</summary>
        internal GhostPlaybackLogic.LoopUnitSet Live => live;

        internal bool IsKept { get; private set; }

        /// <summary>
        /// The set to publish for <paramref name="nowLive"/>: itself, or with the ended unit in it.
        /// </summary>
        /// <param name="published">What was published the frame before: the unit the watch is on is taken from there.</param>
        /// <param name="waitingOwners">The units left out of <paramref name="nowLive"/> because their launch is held; null for
        /// none.</param>
        /// <param name="watchedOwnerRow">The row whose clock the watched one is on; -1 while nothing is watched.</param>
        /// <param name="watchedLaunch">The launch the watch is on, or whose end it holds at; -1 for none.</param>
        internal GhostPlaybackLogic.LoopUnitSet Publish(
            GhostPlaybackLogic.LoopUnitSet built, GhostPlaybackLogic.LoopUnitSet nowLive, GhostPlaybackLogic.LoopUnitSet published,
            IReadOnlyList<int> waitingOwners, int watchedOwnerRow, long watchedLaunch, double currentUT)
        {
            bool sameLive = ReferenceEquals(nowLive, live);
            live = nowLive;
            bool held = watchedOwnerRow >= 0 && !nowLive.IsMember(watchedOwnerRow)
                && built.TryGetUnitForMember(watchedOwnerRow, out GhostPlaybackLogic.LoopUnit waits)
                && IsWaiting(waitingOwners, waits.OwnerIndex);
            if (IsKept && (!held || !IsSameUnit(built, ended, watchedOwnerRow)))
            {
                IsKept = false;
                view = null;
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "ended run let go: owner=#{0} launch={1} UT={2:F2} because {3}", ended.OwnerIndex, ended.Launches.EndedLaunch, currentUT,
                    watchedOwnerRow < 0 ? "the watch left it" : nowLive.IsMember(watchedOwnerRow) ? "a launch left" : "its mission is not held any more"));
            }
            else if (!IsKept && held && published != null
                && TryEnd(built, published, watchedOwnerRow, watchedLaunch, currentUT, out ended))
            {
                IsKept = true;
                sameLive = false;
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "ended run kept for the watch: owner=#{0} launch={1} UT={2:F2}, its next launch is held", ended.OwnerIndex, ended.Launches.EndedLaunch, currentUT));
            }
            if (!IsKept)
                return nowLive;
            if (view == null || !sameLive)
                view = nowLive.WithUnitBack(ended);
            return view;
        }

        private static bool IsWaiting(IReadOnlyList<int> waitingOwners, int owner)
        {
            for (int i = 0; i < (waitingOwners?.Count ?? 0); i++)
                if (waitingOwners[i] == owner)
                    return true;
            return false;
        }

        // The rows are places in the committed list: a build over another list names other recordings by them.
        private static bool IsSameUnit(GhostPlaybackLogic.LoopUnitSet built, in GhostPlaybackLogic.LoopUnit unit, int row)
        {
            if (!built.TryGetUnitForMember(row, out GhostPlaybackLogic.LoopUnit now) || now.OwnerIndex != unit.OwnerIndex
                || now.MemberIndices.Length != unit.MemberIndices.Length)
                return false;
            for (int i = 0; i < now.MemberIndices.Length; i++)
                if (now.MemberIndices[i] != unit.MemberIndices[i])
                    return false;
            return true;
        }

        /// <summary>The unit of <paramref name="row"/> in <paramref name="published"/> after its launch
        /// <paramref name="launch"/>, when its clock says that one is over. Pure.</summary>
        internal static bool TryEnd(
            GhostPlaybackLogic.LoopUnitSet built, GhostPlaybackLogic.LoopUnitSet published, int row, long launch, double currentUT,
            out GhostPlaybackLogic.LoopUnit after)
        {
            after = default;
            if (launch < 0 || !published.TryGetUnitForMember(row, out GhostPlaybackLogic.LoopUnit unit) || !IsSameUnit(built, unit, row)
                || GhostPlaybackLogic.UnitMemberOverlaps(unit)
                || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, currentUT, out _, out long now, out bool waits)
                || !(now > launch || (now == launch && waits)))
                return false;
            EndedRunLaunches over = EndedRunLaunches.TryCreate(unit.Launches, launch);
            if (over == null)
                return false;
            after = unit.WithLaunches(over);
            return true;
        }
    }
}
