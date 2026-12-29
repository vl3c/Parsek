using System;
using System.Collections.Generic;

namespace Parsek
{
    // A ship left in orbit round the launch planet when the looped ship leaves for another planet (a probe, a stage; todo
    // LOOP-SHIP-LEFT-AT-HOME-JUMPS-AT-THE-ARRIVAL). Every ship of a mission has one loop clock, and that clock stands or
    // skips time while the traveller waits at the edge of its target or flies a shorter way there. Neither is
    // a whole lap of an orbit at home, so from the exit on such a ship reads its own orbit by the live time.
    internal static partial class GhostPlaybackLogic
    {
        // The map keeps the line and icon of such an orbit up this much longer than its recorded window, in whole steps: the
        // lead changes every frame while the clock stands, and the stored window is logged when it changes.
        private const double LeftAtHomeBoundsStepSeconds = 100.0 * 21600.0;

        /// <summary>True when a recording is a ship left at the launch planet that goes on by the live time at
        /// <paramref name="loopUT"/>. Pure.</summary>
        internal static bool GoesOnAtHome(in LoopUnit unit, string recordingId, double loopUT)
            => recordingId != null && unit.ReaimPlan?.GoOnAtHome is Parsek.Reaim.LeftAtHome left && left.Ids.Contains(recordingId)
                && (loopUT >= unit.ReaimPlan.Value.RecordedSoiExitUT || left.SinceTheLaunch?.Contains(recordingId) == true);

        /// <summary>How far ahead of the loop clock such a ship reads its orbit: the live time since the clock of this launch
        /// came to the exit, less what the clock has run since. Whatever a launch waits or leaves out before the exit is none
        /// of it: the ship stood or jumped with the clock there. One flown before a wait docked at a station at home did not
        /// (<see cref="ClimbLeadSeconds"/>), and goes on as it did. 0 when the clock does not read
        /// <paramref name="loopUT"/> now. Pure apart from the remembered exit.</summary>
        internal static double LeftAtHomeLeadSeconds(in LoopUnit unit, double currentUT, double loopUT, string recordingId)
        {
            if (unit.ReaimPlan?.GoOnAtHome?.SinceTheLaunch?.Contains(recordingId) == true)
                return SinceTheLaunchLeadSeconds(unit, currentUT, loopUT);
            Parsek.Reaim.LeftAtHome left = unit.ReaimPlan?.GoOnAtHome;
            SpanLoopFrame frame = ComputeUnitLoopFrame(unit, currentUT);
            if (left == null || !frame.Resolved || Math.Abs(frame.LoopUT - loopUT) > CoastLeadAgreeSeconds)
                return 0.0;
            double exitUT = unit.ReaimPlan.Value.RecordedSoiExitUT, launchUT = unit.LaunchUTForCycle(frame.CycleIndex);
            if (!left.TryGetExit(frame.CycleIndex, launchUT, out double exitLiveUT))
            {
                exitLiveUT = ExitLiveUT(unit, frame.CycleIndex, exitUT);
                left.RememberExit(frame.CycleIndex, launchUT, exitLiveUT);
            }
            double lead = currentUT - exitLiveUT - (loopUT - exitUT);
            return Math.Abs(lead) > CoastLeadAgreeSeconds ? lead : 0.0;
        }

        // When the clock of launch `cycle` comes to the exit, NaN when it never does. The search ends within a millisecond after
        // it, and the clock runs there unless it stands on the exit itself.
        private static double ExitLiveUT(in LoopUnit unit, long cycle, double exitUT)
        {
            if (!TryResolveLiveUTOfLaunch(unit, cycle, exitUT, out double liveUT))
                return double.NaN;
            SpanLoopFrame at = ComputeUnitLoopFrame(unit, liveUT);
            double past = at.Resolved && at.CycleIndex == cycle ? at.LoopUT - exitUT : 0.0;
            return past > 0.0 && past < 0.01 ? liveUT - past : liveUT;
        }

        // On its recorded orbit, or past the end of its recording on the one it was left on (LoopTails): the orbits behind the
        // recorded ones, which a launch that is turned has in a list of its own. One that meets a moon there has several,
        // which hang on the loop clock.
        private static bool FliesOneOrbitAtHome(IPlaybackTrajectory traj, double loopUT)
        {
            if (MemberFliesOrbitAt(traj, loopUT))
                return true;
            List<OrbitSegment> orbits = traj.OrbitSegments;
            int last = (orbits?.Count ?? 0) - 1;
            if (last < 0 || !orbits[last].isPredicted || !(orbits[last].eccentricity < 1.0) || !(loopUT <= orbits[last].endUT))
                return false;
            for (int i = last; i >= 0 && orbits[i].isPredicted; i--)
            {
                if (!TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(orbits[i], orbits[last]))
                    return false;
                if (loopUT >= orbits[i].startUT)
                    return true;
            }
            return false;
        }

        // Too long at either end is harmless: the loop clock says which orbit is drawn.
        private static bool WidenBoundsAtHome(double leadSeconds, ref double startUT, ref double endUT)
        {
            if (leadSeconds == 0.0)
                return false;
            double by = Math.Ceiling(Math.Abs(leadSeconds) / LeftAtHomeBoundsStepSeconds) * LeftAtHomeBoundsStepSeconds;
            // The bounds come less the lead, and so stand still while the clock stands and the lead grows.
            startUT -= by;
            endUT += by;
            return true;
        }
    }
}
