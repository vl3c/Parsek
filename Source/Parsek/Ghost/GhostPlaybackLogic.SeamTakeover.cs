using System;
using System.Collections.Generic;

namespace Parsek
{
    // A loop clock that stands where one recording ends and the next begins (todo LOOPED-SHIP-DRAWN-TWICE-IN-A-WAIT).
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>
        /// Is member <paramref name="i"/> of a loop, whose window ends exactly where the clock stands, drawn by the members that
        /// take its ship over (<see cref="LoopUnit.TakenOverAtItsEnd"/>)? A ship can wait there for hours,
        /// and both would be drawn at one place. While it is itself drawn (<paramref name="isDrawnNow"/>) it stays until all
        /// of them are, so that there is no gap while they are built. Never a docking ship or a member on the
        /// landing's own clock: those have their own rules for the end.
        /// </summary>
        internal static bool IsTakenOverAtItsEnd(
            in LoopUnit unit, int i, double currentUT, double loopUT,
            IReadOnlyList<IPlaybackTrajectory> trajectories, IStationApproachLiveQuery live, bool isDrawnNow, Func<int, bool> isSkipped, Func<int, bool> isDrawn)
        {
            int[] next = unit.TakenOverAtItsEnd(i, loopUT);
            if (next == null || UnitMemberOverlaps(unit) || unit.StationApproachOf(i) != null
                || (unit.HasDescentTrigger && unit.IsDescentMember(i)))
                return false;
            bool any = false;
            foreach (int s in next)
            {
                if (s < 0 || s >= trajectories.Count || trajectories[s] == null || (isSkipped != null && isSkipped(s))
                    || (unit.HasDescentTrigger && unit.IsDescentMember(s))
                    || !IsLoopUTInMemberWindow(loopUT,
                        unit.MemberStartUT(s, trajectories[s].StartUT), unit.MemberEndUT(s, trajectories[s].EndUT))
                    || IsUnitMemberHiddenByStationApproach(unit, s, currentUT, loopUT, live))
                    continue;
                // Nothing of that ship is drawn before its first sample, except by the ending one.
                if (loopUT < PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(trajectories[s]))
                    return false;
                if (isDrawnNow && !isDrawn(s))
                    return false;
                any = true;
            }
            return any;
        }
    }
}
