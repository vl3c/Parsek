using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One live copy of a looped recording, as the W step of a far watch sees it.</summary>
    internal struct FarWatchLoopCopy
    {
        internal long Cycle;
        /// <summary>The engine slot's copy (the newest launch); every other copy is an overlap copy.</summary>
        internal bool IsSlot;
        /// <summary>The boundary-overlap secondary: the camera never binds it.</summary>
        internal bool IsBoundarySecondary;
        /// <summary>A copy that ended and is held at its end spot: it no longer flies.</summary>
        internal bool EndedHeld;

        internal FarWatchLoopCopy(long cycle, bool isSlot, bool isBoundarySecondary, bool endedHeld)
        {
            Cycle = cycle;
            IsSlot = isSlot;
            IsBoundarySecondary = isBoundarySecondary;
            EndedHeld = endedHeld;
        }
    }

    /// <summary>What W in a far watch does about a newer copy of a plain overlap loop.</summary>
    internal enum FarWatchOverlapCopyStep
    {
        /// <summary>No settled far follow: W walks today's list.</summary>
        NotFollowing,
        /// <summary>A mission loop unit member: the mission's own newest-copy step answers.</summary>
        MissionUnit,
        /// <summary>The watched copy is unknown (a hold between copies): W walks today's list.</summary>
        NoWatchedCycle,
        /// <summary>No live copy newer than the watched one: W walks today's list.</summary>
        NoNewerCopy,
        /// <summary>The newer copy is within the near range of the ship: hand back, then the near watch on it.</summary>
        HandBack,
        /// <summary>The newer copy is far from the ship: the drone follows it.</summary>
        Follow,
        /// <summary>The far-watch decision refused the copy (no reading, settling): nothing moves.</summary>
        Refused,
    }

    /// <summary>
    /// W during a far watch on a plain overlap loop of one recording (design-far-watch.md 13 #30,
    /// owner ruling 2026-11-28): a copy launched while the watched copy still flies joins the W
    /// list. The step enumerates the recording's live copies per cycle and offers the newest one
    /// newer than the watched copy, the same copy a looped mission's W step offers (13 #30 as
    /// built). Its range is read from the ship and routed through the W buttons' decision
    /// (12.2, item 6): within the near range of the ship a hand-back and the near watch on it
    /// (the near watch enters on the slot's copy, which is that copy), far a follow switch.
    /// Pure.
    /// </summary>
    internal static class FarWatchOverlapCopyW
    {
        /// <summary>
        /// The watch mode's hold cycle between copies (the playback engine's watch hold cycle,
        /// pinned equal by FarWatchOverlapCopyWTests). Kept local so this pure helper names no
        /// playback type.
        /// </summary>
        internal const long HoldCycle = -2;

        /// <summary>
        /// The watched copy's cycle: the watch mode's overlap cycle when it names one, else the
        /// slot's cycle (a watch that has not seen a cycle change follows the slot). A hold
        /// between copies (-2) and an unknown cycle give -1: no copy is watched.
        /// </summary>
        internal static long ResolveWatchedCycle(long watchedOverlapCycle, long slotCycle)
        {
            if (watchedOverlapCycle >= 0)
                return watchedOverlapCycle;
            if (watchedOverlapCycle == HoldCycle)
                return -1;
            return slotCycle >= 0 ? slotCycle : -1;
        }

        /// <summary>
        /// The per-cycle enumeration: the newest live copy newer than <paramref name="watchedCycle"/>
        /// (a boundary secondary, an ended copy and a copy with no cycle are not live). False
        /// when there is none or the watched cycle is unknown.
        /// </summary>
        internal static bool TryPickNewerCopy(IReadOnlyList<FarWatchLoopCopy> copies, long watchedCycle,
            out FarWatchLoopCopy newest, out int liveCopies)
        {
            newest = default(FarWatchLoopCopy);
            liveCopies = 0;
            bool found = false;
            if (copies == null)
                return false;
            for (int i = 0; i < copies.Count; i++)
            {
                FarWatchLoopCopy c = copies[i];
                if (c.Cycle < 0 || c.IsBoundarySecondary || c.EndedHeld)
                    continue;
                liveCopies++;
                if (watchedCycle < 0 || c.Cycle <= watchedCycle)
                    continue;
                if (!found || c.Cycle > newest.Cycle)
                {
                    newest = c;
                    found = true;
                }
            }
            return found;
        }

        /// <summary>
        /// The step before the range is read: whether W has a newer copy to offer at all.
        /// <see cref="FarWatchOverlapCopyStep.Follow"/> here means "read the range next".
        /// </summary>
        internal static FarWatchOverlapCopyStep DecideCandidate(bool farFollowingSettled, bool missionUnitMember,
            long watchedCycle, bool newerFound)
        {
            if (!farFollowingSettled)
                return FarWatchOverlapCopyStep.NotFollowing;
            if (missionUnitMember)
                return FarWatchOverlapCopyStep.MissionUnit;
            if (watchedCycle < 0)
                return FarWatchOverlapCopyStep.NoWatchedCycle;
            if (!newerFound)
                return FarWatchOverlapCopyStep.NoNewerCopy;
            return FarWatchOverlapCopyStep.Follow;
        }

        /// <summary>
        /// The W buttons' decision for the newer copy, mapped to the step. The near watch after a
        /// hand-back enters on the slot's copy, so a hand-back needs the copy to be the slot's.
        /// </summary>
        internal static FarWatchOverlapCopyStep MapRoutedDecision(FarWatchWatchRequest routed, bool copyIsSlot)
        {
            switch (routed)
            {
                case FarWatchWatchRequest.HandBackThenNearWatch:
                    return copyIsSlot ? FarWatchOverlapCopyStep.HandBack : FarWatchOverlapCopyStep.Refused;
                case FarWatchWatchRequest.FollowInFarWatch:
                    return FarWatchOverlapCopyStep.Follow;
                default:
                    return FarWatchOverlapCopyStep.Refused;
            }
        }

        /// <summary>Whether W is taken by this step (true) or walks today's list (false).</summary>
        internal static bool ConsumesW(FarWatchOverlapCopyStep step)
        {
            return step == FarWatchOverlapCopyStep.HandBack || step == FarWatchOverlapCopyStep.Follow
                || step == FarWatchOverlapCopyStep.Refused;
        }

        /// <summary>The one Info line of a W that found a newer copy.</summary>
        internal static string FormatStepLine(FarWatchOverlapCopyStep step, FarWatchWatchRequest routed, int index,
            string recordingId, long watchedCycle, long newerCycle, int liveCopies, double distanceToShipMeters,
            bool onShipBody)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "W in far watch: newer copy of the overlap loop rec=#{0} id={1} watchedCycle={2} newerCycle={3} "
                + "liveCopies={4} distToShipKm={5} onShipBody={6} decision={7} step={8}",
                index, recordingId ?? "(null)", watchedCycle, newerCycle, liveCopies,
                double.IsNaN(distanceToShipMeters) || double.IsInfinity(distanceToShipMeters)
                    ? "NaN" : (distanceToShipMeters / 1000.0).ToString("F1", CultureInfo.InvariantCulture),
                onShipBody, routed, step);
        }
    }
}
