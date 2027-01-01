using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The clock of debris that rides its looping parent (LoopSyncParentIdx). It is no loop-unit
    // member itself, so the watch camera and the far watch ask here for the recorded UT that
    // TryUpdateLoopSyncedDebris draws it at.
    internal partial class GhostPlaybackEngine
    {
        /// <summary>
        /// The recorded UT debris <paramref name="index"/> stands at while its parent replays on a
        /// loop clock: the parent's mission unit clock or the parent's own loop, by the renderer's
        /// rules (<see cref="TryUpdateLoopSyncedDebris"/>). Where the debris has overlapping copies,
        /// copy <paramref name="copyCycle"/> while it flies, else the newest. The clock runs on
        /// before the drop and past the debris' own end, as a member's does. False with
        /// <paramref name="loopUT"/> = <paramref name="currentUT"/> when the entry replays on no
        /// parent's clock (it loops or is a member itself, its parent does not loop) or draws no copy
        /// now: dropped outside the shown part of the parent's flight, before the loop's first launch,
        /// every overlapping copy ended, a dropped stage this launch leaves out. <paramref name="parentWaits"/>: between two launches, when
        /// nothing of the loop is drawn and the clock is parked at the span's end.
        /// </summary>
        internal bool TryResolveLoopRiderPlaybackUT(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, double currentUT,
            double autoLoopIntervalSeconds, long copyCycle, out double loopUT, out bool parentWaits)
        {
            loopUT = currentUT;
            parentWaits = false;
            if (trajectories == null || index < 0 || index >= trajectories.Count)
                return false;
            IPlaybackTrajectory traj = trajectories[index];
            if (traj == null || currentLoopUnits.IsMember(index) || ShouldLoopPlayback(traj)
                || !IsRidingLoopingParent(traj, trajectories))
                return false;

            int parentIdx = traj.LoopSyncParentIdx;
            IPlaybackTrajectory parent = trajectories[parentIdx];
            double clock;
            if (!GhostPlaybackLogic.ShouldSourceDebrisFromUnitSpan(
                    parentIdx, currentLoopUnits, out GhostPlaybackLogic.LoopUnit unit))
            {
                if (!TryComputeLoopPlaybackUT(
                        parent, currentUT, autoLoopIntervalSeconds, out clock, out _, out parentWaits, parentIdx))
                    return false;
                loopUT = clock;
                return true;
            }

            if (IsRiderOutsideShownParent(unit, parentIdx, parent, traj))
                return false;
            bool falls = GhostPlaybackLogic.DebrisHasLoopFall(unit, traj);
            if (RiderUsesOverlapSchedule(unit, falls))
                return TryResolveOverlapCopyUT(
                    unit, currentUT, traj.StartUT, traj.EndUT, falls, copyCycle, ref loopUT);
            if (!TryComputeRiderSpanClock(
                    unit, index, traj, currentUT, falls, out clock, out _, out bool inInterCycleTail,
                    out bool fallPlays, out _))
                return false;
            loopUT = clock;
            parentWaits = inInterCycleTail && !fallPlays;
            return true;
        }

        /// <summary>
        /// The recording whose loop draws <paramref name="index"/>: itself, or the looping parent
        /// that debris rides (<see cref="TryUpdateLoopSyncedDebris"/>). A watch asks this recording
        /// whether the loop still draws what it follows. Itself again once the parent loops no more,
        /// or when the debris came off outside the shown part of the parent's flight.
        /// </summary>
        internal int LoopClockOwnerOf(int index, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            IPlaybackTrajectory traj = trajectories != null && index >= 0 && index < trajectories.Count
                ? trajectories[index] : null;
            if (traj == null || currentLoopUnits.IsMember(index) || ShouldLoopPlayback(traj)
                || !IsRidingLoopingParent(traj, trajectories))
                return index;
            int parentIdx = traj.LoopSyncParentIdx;
            return GhostPlaybackLogic.ShouldSourceDebrisFromUnitSpan(
                    parentIdx, currentLoopUnits, out GhostPlaybackLogic.LoopUnit unit)
                && IsRiderOutsideShownParent(unit, parentIdx, trajectories[parentIdx], traj)
                ? index : parentIdx;
        }

        /// <summary>
        /// The newest launch of the loop that draws <paramref name="index"/> (a mission's, its own, its parent's) at
        /// <paramref name="currentUT"/>, in the count of <c>GhostPlaybackState.loopCycleIndex</c>. It moves with the clock,
        /// a ghost state only on the engine's next frame. -1 when no loop draws it or none has launched.
        /// </summary>
        internal long NewestLaunchOf(
            int index, IReadOnlyList<IPlaybackTrajectory> trajectories, double currentUT, double autoLoopIntervalSeconds)
        {
            if (trajectories == null || index < 0 || index >= trajectories.Count)
                return -1;
            int owner = LoopClockOwnerOf(index, trajectories);
            if (currentLoopUnits.TryGetUnitForMember(owner, out GhostPlaybackLogic.LoopUnit unit))
            {
                if (GhostPlaybackLogic.UnitMemberOverlaps(unit))
                    return currentUT >= unit.PhaseAnchorUT
                        ? (long)System.Math.Floor((currentUT - unit.PhaseAnchorUT) / unit.OverlapCadenceSeconds) : -1;
                return GhostPlaybackLogic.TryComputeUnitLoopUT(unit, currentUT, out _, out long launch, out _) ? launch : -1;
            }
            return trajectories[owner] != null && ShouldLoopPlayback(trajectories[owner])
                && TryComputeLoopPlaybackUT(
                    trajectories[owner], currentUT, autoLoopIntervalSeconds, out _, out long cycle, out _, owner) ? cycle : -1;
        }

        /// <summary>True while a loop draws the recording: a mission's, its own, or its parent's.</summary>
        internal bool IsDrawnByALoop(int index, IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            int owner = LoopClockOwnerOf(index, trajectories);
            return currentLoopUnits.IsMember(owner)
                || (trajectories != null && owner >= 0 && owner < trajectories.Count
                    && trajectories[owner] != null && ShouldLoopPlayback(trajectories[owner]));
        }

        /// <summary>
        /// True when the debris came off outside the part of the parent member's flight the mission
        /// shows (a trimmed start or end): debris of a segment left out, never drawn.
        /// </summary>
        private static bool IsRiderOutsideShownParent(
            in GhostPlaybackLogic.LoopUnit unit, int parentIdx, IPlaybackTrajectory parent, IPlaybackTrajectory debris)
        {
            return debris.StartUT < unit.MemberStartUT(parentIdx, parent.StartUT) - LoopTiming.BoundaryEpsilon
                || debris.StartUT > unit.MemberEndUT(parentIdx, parent.EndUT) + LoopTiming.BoundaryEpsilon;
        }

        /// <summary>
        /// True when the debris of a unit member is drawn as one copy per launch on its own window:
        /// the mission overlaps itself, or the debris falls on past the span end in a unit whose
        /// cycles are uniform.
        /// </summary>
        private static bool RiderUsesOverlapSchedule(in GhostPlaybackLogic.LoopUnit unit, bool debrisHasFall)
        {
            return GhostPlaybackLogic.UnitMemberOverlaps(unit)
                || (debrisHasFall && GhostPlaybackLogic.UnitHasUniformCycles(unit));
        }

        /// <summary>
        /// The single span-clock instance of a unit member's debris: the parent's span clock, its
        /// relaunch schedule, cuts and holds included. In the wait between two launches a predicted
        /// fall plays on to the next one (<paramref name="fallPlays"/>, the clock then runs past the
        /// debris' end once it came down); without one the clock is parked and nothing is drawn.
        /// False with <paramref name="leftOut"/> for a dropped stage the launch does not draw
        /// (<see cref="LaunchTimings.LeavesOutDroppedStage"/>).
        /// </summary>
        internal static bool TryComputeRiderSpanClock(
            in GhostPlaybackLogic.LoopUnit unit, int index, IPlaybackTrajectory debris, double currentUT,
            bool debrisHasFall, out double loopUT, out long cycle, out bool inInterCycleTail,
            out bool fallPlays, out bool leftOut)
        {
            fallPlays = false;
            leftOut = false;
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(
                    unit, currentUT, out loopUT, out cycle, out inInterCycleTail))
                return false;
            if (unit.Launches.LeavesOutDroppedStage(index, cycle))
            {
                leftOut = true;
                string row = index.ToString(CultureInfo.InvariantCulture);
                string launch = cycle.ToString(CultureInfo.InvariantCulture);
                ParsekLog.VerboseOnChange("Engine", "dropped-stage-left-out-" + row, launch,
                    "dropped stage #" + row + " rec=" + (debris.RecordingId ?? "?")
                        + " parent #" + debris.LoopSyncParentIdx.ToString(CultureInfo.InvariantCulture)
                        + " launch=" + launch
                        + " not drawn: after its changed laps it would come down beside its place");
                return false;
            }
            if (inInterCycleTail && debrisHasFall
                && GhostPlaybackLogic.TryComputeFallLoopUT(unit, cycle, currentUT, out double fallUT))
            {
                loopUT = fallUT;
                fallPlays = true;
            }
            return true;
        }

        /// <summary>
        /// The clock of one overlapping copy of a unit piece (a member or its debris) on its own
        /// window: copy <paramref name="copyCycle"/> while it flies, else the newest copy that has not
        /// ended. False, <paramref name="loopUT"/> untouched, when no copy flies.
        /// </summary>
        private static bool TryResolveOverlapCopyUT(
            in GhostPlaybackLogic.LoopUnit unit, double currentUT, double startUT, double endUT,
            bool hasFall, long copyCycle, ref double loopUT)
        {
            double duration = endUT - startUT;
            if (!(duration > 0))
                return false;
            double scheduleStartUT = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(
                unit.PhaseAnchorUT, unit.SpanStartUT, startUT);
            double cycleSeconds = GhostPlaybackLogic.MemberOverlapCycleSeconds(unit, duration, hasFall);
            if (copyCycle >= 0)
            {
                double phase = currentUT - (scheduleStartUT + copyCycle * cycleSeconds);
                if (phase >= 0 && phase <= duration)
                {
                    loopUT = startUT + phase;
                    return true;
                }
            }
            if (!GhostPlaybackLogic.TryComputeNewestOverlapPlaybackUT(
                    currentUT,
                    GhostPlaybackLogic.UnitMemberOverlaps(unit)
                        ? unit.OverlapCadenceSeconds
                        : GhostPlaybackLogic.UnitLaunchCadenceSeconds(unit),
                    duration, startUT, scheduleStartUT,
                    out double newestUT, out long newestCycle, hasFall)
                // The newest copy that has ended is not drawn until the next launch: read on the
                // spacing the engine draws the copies with.
                || GhostPlaybackLogic.HasOverlapCopyEnded(
                    currentUT, newestCycle, scheduleStartUT, cycleSeconds, duration))
                return false;
            loopUT = newestUT;
            return true;
        }
    }
}
