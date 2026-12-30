using System;
using System.Collections.Generic;

namespace Parsek
{
    // The launches whose first coast after an undock starts at the real station (StationLeaveCoast). It is put on whatever
    // path a launch has without it (as recorded, aimed at a moon or a station, a re-aimed window), last of all, by the
    // flight scene and by every surface of the map alike.
    internal static partial class GhostPlaybackLogic
    {
        /// <summary>How the launch in the air at <paramref name="liveUT"/>, or the copy <paramref name="copyCycle"/>, of row
        /// <paramref name="index"/> leaves its station (<see cref="BesideStationPaths.LeaveOf"/>); null for none.</summary>
        internal static StationLeaveCoast LeaveOf(
            LoopUnitSet units, int index, double liveUT, long copyCycle = PrimaryCopyCycle)
            => units?.BesideStations != null && units.TryGetUnitForMember(index, out LoopUnit unit)
                ? units.BesideStations.LeaveOf(units, index, unit, liveUT, copyCycle) : null;

        /// <summary>That, and the way over from the path it was on when its station was moved
        /// (<see cref="BesideStationPaths.ChangeOf"/>); null for neither.</summary>
        internal static LaunchPathChange PathChangeOf(
            LoopUnitSet units, int index, double liveUT, long copyCycle = PrimaryCopyCycle)
            => units?.BesideStations != null && units.TryGetUnitForMember(index, out LoopUnit unit)
                ? units.BesideStations.ChangeOf(units, index, unit, liveUT, copyCycle) : null;

        /// <summary>The launch <paramref name="copyCycle"/> names, or the primary's at <paramref name="liveUT"/>. Pure.</summary>
        internal static bool TryResolveCycle(in LoopUnit unit, double liveUT, long copyCycle, out long cycle)
        {
            cycle = copyCycle;
            return copyCycle != PrimaryCopyCycle || TryComputeUnitLoopUT(unit, liveUT, out _, out cycle);
        }

        /// <summary>Puts the coasts from a real station into <paramref name="trajectories"/>, for the members of
        /// <paramref name="unit"/>. Returns how many changed.</summary>
        internal static int SubstituteLeaves(
            LoopUnitSet units, in LoopUnit unit, double liveUT, IList<IPlaybackTrajectory> trajectories)
        {
            int substituted = 0;
            for (int m = 0; (units.BesideStations != null || units.WaysOut != null) && trajectories != null && m < unit.MemberIndices.Length; m++)
            {
                int i = unit.MemberIndices[m];
                if (i < 0 || i >= trajectories.Count || trajectories[i] == null)
                    continue;
                IPlaybackTrajectory leaving = LeavingTrajectory(units, i, trajectories[i], liveUT, PrimaryCopyCycle);
                if (ReferenceEquals(leaving, trajectories[i]))
                    continue;
                trajectories[i] = leaving;
                substituted++;
            }
            return substituted;
        }

        /// <summary><paramref name="flown"/>, what a copy of row <paramref name="index"/> plays, with its launch's coast from
        /// a real station and its own way on out of its last planet (<see cref="Reaim.PredictedWaysOut"/>), or itself.</summary>
        internal static IPlaybackTrajectory LeavingTrajectory(
            LoopUnitSet units, int index, IPlaybackTrajectory flown, double liveUT, long copyCycle)
        {
            IPlaybackTrajectory leaving = PathChangeOf(units, index, liveUT, copyCycle)?.TrajectoryOf(flown) ?? flown;
            return leaving != null && units?.WaysOut != null && units.TryGetUnitForMember(index, out LoopUnit unit)
                ? WayOutOf(units, unit, leaving.RecordingId, leaving.OrbitSegments, ResolveReaimWindow(unit, liveUT, copyCycle))
                    ?.TrajectoryOf(leaving) ?? leaving : leaving;
        }

        /// <summary>The way out of its last planet that launch <paramref name="launch"/> of <paramref name="unit"/> flies on the
        /// orbits <paramref name="drawn"/> of row <paramref name="recordingId"/>, or null.</summary>
        internal static Reaim.PredictedWaysOut.WayOut WayOutOf(
            LoopUnitSet units, in LoopUnit unit, string recordingId, List<OrbitSegment> drawn, long launch)
        {
            double leavesUT = LeavesUTOf(units, unit, drawn, launch);
            if (double.IsNaN(leavesUT) || !TryComputeCycleSpanEndLiveUT(unit, launch, out double endsUT))
                return null;
            return units.WaysOut.Known(drawn, launch, endsUT)
                ?? (TryResolveLiveUTOfLaunch(unit, launch, leavesUT, out double liveUT)
                    ? units.WaysOut.Make(recordingId, drawn, launch, endsUT, liveUT) : null);
        }

        /// <summary>Names the way out of launch <paramref name="launch"/> for a cache of what is made from it; 0 for none.</summary>
        internal static ulong WayOutDigest(LoopUnitSet units, in LoopUnit unit, List<OrbitSegment> recorded, long launch)
        {
            double leavesUT = LeavesUTOf(units, unit, recorded, launch);
            return !double.IsNaN(leavesUT) && TryResolveLiveUTOfLaunch(unit, launch, leavesUT, out double liveUT)
                ? (ulong)BitConverter.DoubleToInt64Bits(liveUT) | 1UL : 0UL;
        }

        private static double LeavesUTOf(LoopUnitSet units, in LoopUnit unit, List<OrbitSegment> orbits, long launch)
            => units?.WaysOut == null || launch < 0 || !unit.IsReaim || unit.DrawsEachLaunch ? double.NaN : units.WaysOut.LeavesUT(orbits);
    }
}
