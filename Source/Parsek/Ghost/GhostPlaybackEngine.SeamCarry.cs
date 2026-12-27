using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The seam between two recordings: the ending ghost drawn on until the next ones are there (SeamCarry).
    internal partial class GhostPlaybackEngine
    {
        // The rows carried this frame that wait for their successors' ghosts.
        private readonly List<int> seamCarriedRows = new List<int>();

        // IsGhostDrawnNow, made once so that asking allocates nothing.
        private Func<int, bool> isGhostDrawnNow;

        /// <summary>
        /// Is row <paramref name="i"/>'s ghost carried across its seam at <paramref name="ut"/>, and from which UT?
        /// Only a ghost that is already drawn, and only while a recording that takes its ship over is played.
        /// </summary>
        private bool IsCarriedAcrossSeam(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, double ut,
            GhostPlaybackState state, out double baseUT)
        {
            baseUT = double.NaN;
            if (f.seamSuccessors == null || !HasLoadedGhostVisuals(state) || state.explosionFired
                || completedEventFired.Contains(i)
                || !(ut <= f.seamUntilUT + SeamCarry.MaxBuildWaitSeconds)
                || ut < traj.EndUT - SeamCarry.MaxGapSeconds
                // A launch aimed anew is drawn from another trajectory, whose end is not this seam.
                || Math.Abs(f.seamUntilUT - traj.EndUT) > SeamCarry.MaxGapSeconds + 1e-6)
                return false;
            baseUT = SeamCarry.BaseUT(traj);
            return HasPlayedSeamSuccessor(f.seamSuccessors)
                && SeamCarry.IsCarried(ut, baseUT, f.seamUntilUT, f.seamWaitsForBuild, AreSeamSuccessorsDrawn(f.seamSuccessors));
        }

        private bool HasPlayedSeamSuccessor(int[] successors)
        {
            for (int k = 0; k < successors.Length; k++)
                if (!IsSkippedThisFrame(successors[k]))
                    return true;
            return false;
        }

        private bool AreSeamSuccessorsDrawn(int[] successors)
        {
            for (int k = 0; k < successors.Length; k++)
                if (!IsSkippedThisFrame(successors[k]) && !IsGhostDrawnNow(successors[k]))
                    return false;
            return true;
        }

        private bool IsGhostDrawnNow(int index) => HasDrawnGhost(index) && IsGhostMeshActive(ghostStates[index]);

        private bool IsSkippedThisFrame(int index) =>
            frameFlags != null && index < frameFlags.Length && frameFlags[index].skipGhost;

        /// <summary>
        /// A mission loop's member whose window ended at a seam, the loop clock in the pause before the next
        /// members or while their ghosts are built: it is drawn on instead of hidden. A member the mission trimmed is not at its
        /// seam, and a successor outside the unit does not take it over.
        /// </summary>
        private bool IsUnitMemberCarriedAcrossSeam(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, IReadOnlyList<IPlaybackTrajectory> trajectories,
            GhostPlaybackLogic.LoopUnit unit, double spanLoopUT, double memberEndUT, long unitCycle, GhostPlaybackState state)
        {
            if (f.seamSuccessors == null || state == null || state.loopCycleIndex != unitCycle
                || memberEndUT < traj.EndUT - 1e-6
                || !IsCarriedAcrossSeam(i, traj, f, spanLoopUT, state, out _))
                return false;
            for (int k = 0; k < f.seamSuccessors.Length; k++)
            {
                int s = f.seamSuccessors[k];
                if (s < trajectories.Count
                    && currentLoopUnits.TryGetUnitForMember(s, out GhostPlaybackLogic.LoopUnit other)
                    && other.OwnerIndex == unit.OwnerIndex
                    && unit.MemberStartUT(s, trajectories[s].StartUT) <= f.seamUntilUT + 1e-6)
                    return true;
            }
            return false;
        }

        /// <summary>Where the ghost was a moment before its last sample, read by placing it there.</summary>
        private Vector3d ReadPositionBeforeSeam(
            int i, IPlaybackTrajectory traj, GhostPlaybackState state, double baseUT, out double baselineSeconds)
        {
            double beforeUT = Math.Max(ResolveGhostActivationStartUT(traj), baseUT - SeamCarry.MotionBaselineSeconds);
            baselineSeconds = baseUT - beforeUT;
            if (!(baselineSeconds > 0))
                return Vector3d.zero;
            state.anchorRetiredThisFrame = false;
            PositionInRangeGhost(i, traj, state, beforeUT, true, out _);
            if (state.anchorRetiredThisFrame)
                baselineSeconds = 0;
            return ReadGhostWorldPosition(state);
        }

        /// <summary>Moves the ghost, placed at its last sample, on by its own motion.</summary>
        private void CarryGhostAcrossSeam(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, GhostPlaybackState state,
            Vector3d before, double baselineSeconds, double carrySeconds)
        {
            Vector3d offset = SeamCarry.Offset(before, ReadGhostWorldPosition(state), baselineSeconds, carrySeconds);
            (positioner as ISeamCarryPositioner)?.CarryOn(state, offset);
            if (f.seamWaitsForBuild)
                seamCarriedRows.Add(i);
            ParsekLog.VerboseRateLimited("SeamCarry", "carried-" + (traj.RecordingId ?? i.ToString(CultureInfo.InvariantCulture)),
                string.Format(CultureInfo.InvariantCulture,
                    "Ending ghost carried across the seam: #{0} \"{1}\" id={2} endUT={3:F3} carriedS={4:F3} offsetM={5:F2} successors={6} untilUT={7:F3}",
                    i, traj.VesselName, traj.RecordingId, traj.EndUT, carrySeconds, offset.magnitude,
                    f.seamSuccessors.Length, f.seamUntilUT), 1.0);
        }

        /// <summary>
        /// After every row had its turn: a carried ghost whose successors came up this frame goes off in it, so the ship is
        /// not drawn twice. A watched one stays until the watch has moved on. A kerbal it shows in his seat goes in the
        /// frame his own ghost comes up, which is some frames before the ship he left does (todo SEAT-DISMOUNT-KERBAL-TWICE).
        /// </summary>
        private void HideCarriedGhostsTakenOver(TrajectoryPlaybackFlags[] flags)
        {
            for (int k = 0; k < seamCarriedRows.Count; k++)
            {
                int i = seamCarriedRows[k];
                if (ghostStates.TryGetValue(i, out GhostPlaybackState carried) && carried != null
                    && SeamCarry.IsSeatedKerbalTakenOver(flags, i, carried.heldDismountEvaRecordingId,
                        isGhostDrawnNow ?? (isGhostDrawnNow = IsGhostDrawnNow)))
                    GhostPlaybackLogic.ReleaseHeldDismountKerbalPart(carried, i, "as his own ghost is drawn");
                if (i >= flags.Length || flags[i].seamSuccessors == null || (IsGhostHeld != null && IsGhostHeld(i))
                    || !ghostStates.TryGetValue(i, out GhostPlaybackState state) || !HasLoadedGhostVisuals(state)
                    || !AreSeamSuccessorsDrawn(flags[i].seamSuccessors) || !IsGhostMeshActive(state))
                    continue;
                DeactivateGhostMesh(state);
                ResetGhostAppearanceTracking(state);
            }
            seamCarriedRows.Clear();
        }
    }
}
