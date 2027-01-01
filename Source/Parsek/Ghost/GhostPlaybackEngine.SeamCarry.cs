using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    /// <summary>A ship that broke up, whose ghost is drawn on without the parts it lost until the ghosts of the
    /// ships it broke into are there.</summary>
    internal sealed class BreakupSeam
    {
        /// <summary>The parts those ships have (<see cref="BreakupCarriedParts.OfNextShips"/>); null when none goes on.</summary>
        internal HashSet<uint> ShipParts;
        /// <summary>The lost parts have exploded and are off the ghost.</summary>
        internal bool LossPlayed;
    }

    // The seam between two recordings: the ending ghost drawn on until the next ones are there (SeamCarry).
    internal partial class GhostPlaybackEngine
    {
        // The rows carried this frame that wait for their successors' ghosts.
        private readonly List<int> seamCarriedRows = new List<int>();

        // IsGhostDrawnNow and IsSkippedThisFrame, made once so that asking allocates nothing.
        private Func<int, bool> isGhostDrawnNow;
        private Func<int, bool> isSkippedThisFrame;

        // The members drawn this frame at the very end of their windows, where others take over as soon as they are drawn.
        private readonly List<(int Row, GhostPlaybackLogic.LoopUnit Unit, double CurrentUT, double LoopUT)> waitingToBeTakenOver =
            new List<(int, GhostPlaybackLogic.LoopUnit, double, double)>();

        /// <summary>
        /// Is row <paramref name="i"/>'s ghost carried across its seam at <paramref name="ut"/>, and from which UT?
        /// Only a ghost that is already drawn, and only while a recording that takes its ship over is played.
        /// </summary>
        internal bool IsCarriedAcrossSeam(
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
                && SeamCarry.IsCarried(ut, baseUT, f.seamUntilUT, f.seamWaitsForBuild, AreSeamSuccessorsDrawn(f.seamSuccessors))
                && (!EndsInABreakup(traj, f) || ShipGoesOn(traj, state));
        }

        /// <summary>Did the ship of a ghost that ends at a seam break up there?</summary>
        internal static bool EndsInABreakup(IPlaybackTrajectory traj, TrajectoryPlaybackFlags f)
            => traj.TerminalStateValue == TerminalState.Destroyed && !f.endIsLinkedOldTip;

        // Asked of the recordings once a ghost, in the first frame past its last sample.
        private bool ShipGoesOn(IPlaybackTrajectory traj, GhostPlaybackState state)
        {
            if (state.breakupSeam == null)
                state.breakupSeam = new BreakupSeam { ShipParts = ResolvePartsOfNextShips?.Invoke(traj) };
            return state.breakupSeam.ShipParts != null;
        }

        /// <summary>
        /// The UT up to which the part events of a carried ghost that broke up are applied: that of the last frame before
        /// the seam. The events of its last tick take off it the very pieces it is to show until their own ghosts do.
        /// </summary>
        internal static double PartsUTOfABreakup(GhostPlaybackState state, double playbackUT)
            => state.drawnUT < playbackUT ? state.drawnUT : playbackUT;

        /// <summary>
        /// The first frame past the end of a ship that broke up, while its ghost is carried: the parts it lost explode now,
        /// as they would at its end, and only the parts of the ships it goes on in stay.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void LosePartsAtSeam(int i, IPlaybackTrajectory traj, GhostPlaybackState state, float warpRate)
        {
            BreakupSeam seam = state.breakupSeam;
            if (seam?.ShipParts == null || seam.LossPlayed)
                return;
            seam.LossPlayed = true;
            bool quiet = GhostPlaybackLogic.IsQuietDestroyedEnd(traj);
            bool seen = GhostPlaybackLogic.ShouldPlayExplosionFx(warpRate, false,
                GhostPlaybackLogic.ResolveExplosionViewDistance(state), GhostPlaybackLogic.ExplosionInViewMaxMeters);
            if (!quiet && seen)
            {
                // Which of them went down in the water: those splash and do not explode.
                EvaluateGhostSplashAtEnd(i, traj, state, traj.EndUT,
                    GhostPlaybackLogic.ShouldSuppressVisualFx(warpRate), allowTransientEffects: true);
                GhostPlaybackLogic.TryPlayVesselEndBlasts(state, GhostVisualBuilder.GetGhostSnapshot(traj),
                    state.reentryFxInfo != null ? state.reentryFxInfo.vesselLength : GhostVisualBuilder.ComputeGhostLength(state.ghost),
                    state.audioPaused, $"ghost #{i} \"{traj.VesselName}\"", ResolvePartsCarriedOn?.Invoke(traj));
            }
            int lost = GhostPlaybackLogic.TakeOffPartsExcept(state, seam.ShipParts);
            ParsekLog.Verbose("SeamCarry", string.Format(CultureInfo.InvariantCulture,
                "Broken ship drawn on until its next recording is: #{0} \"{1}\" id={2} endUT={3:F2} shipParts={4} partsOff={5} explosion={6}",
                i, traj.VesselName, traj.RecordingId, traj.EndUT, seam.ShipParts.Count, lost,
                quiet ? "quiet-end" : seen ? "played" : "out-of-view"));
        }

        /// <summary>The end of a ghost whose loss was played at its seam: the rest of it goes without another explosion.</summary>
        private static bool EndCarriedBreakup(GhostPlaybackState state, IPlaybackTrajectory traj, int recIdx)
        {
            if (state.explosionFired || state.breakupSeam == null || !state.breakupSeam.LossPlayed)
                return false;
            state.explosionFired = true;
            GhostPlaybackLogic.HideAllGhostParts(state);
            ParsekLog.VerboseRateLimited("SeamCarry", "breakup-end-" + recIdx.ToString(CultureInfo.InvariantCulture),
                "Broken ship's old ghost ends: #" + recIdx.ToString(CultureInfo.InvariantCulture) + " \"" + traj?.VesselName
                + "\", its lost parts exploded at the seam", 5.0);
            return true;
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

        /// <summary><see cref="GhostPlaybackLogic.IsTakenOverAtItsEnd"/> of this frame's ghosts.</summary>
        private bool IsUnitMemberTakenOver(
            in GhostPlaybackLogic.LoopUnit unit, int i, double currentUT, double loopUT,
            IReadOnlyList<IPlaybackTrajectory> trajectories, bool isDrawnNow)
            => GhostPlaybackLogic.IsTakenOverAtItsEnd(unit, i, currentUT, loopUT, trajectories, this, isDrawnNow,
                isSkippedThisFrame ?? (isSkippedThisFrame = IsSkippedThisFrame), isGhostDrawnNow ?? (isGhostDrawnNow = IsGhostDrawnNow));

        /// <summary>Does this member go off because others draw its ship where the clock stands? The watched one stays until the
        /// watch has moved on.</summary>
        private bool IsUnitMemberTakenOverNow(
            in GhostPlaybackLogic.LoopUnit unit, int i, FrameContext ctx, double loopUT,
            IReadOnlyList<IPlaybackTrajectory> trajectories, GhostPlaybackState state, long unitCycle)
        {
            if (i == ctx.protectedIndex || unit.TakenOverAtItsEnd(i, loopUT) == null)
                return false;
            if (IsUnitMemberTakenOver(unit, i, ctx.currentUT, loopUT, trajectories,
                    isDrawnNow: state != null && state.loopCycleIndex == unitCycle && IsGhostDrawnNow(i)))
                return true;
            waitingToBeTakenOver.Add((i, unit, ctx.currentUT, loopUT));
            return false;
        }

        /// <summary>After every row had its turn: a member whose ship the others came up with this frame goes off in it.</summary>
        private void HideMembersTakenOver(IReadOnlyList<IPlaybackTrajectory> trajectories)
        {
            foreach ((int row, GhostPlaybackLogic.LoopUnit unit, double currentUT, double loopUT) in waitingToBeTakenOver)
                if (ghostStates.TryGetValue(row, out GhostPlaybackState state) && IsGhostDrawnNow(row)
                    && !(IsGhostHeld != null && IsGhostHeld(row))
                    && IsUnitMemberTakenOver(unit, row, currentUT, loopUT, trajectories, isDrawnNow: true))
                {
                    DeactivateGhostMesh(state);
                    ResetGhostAppearanceTracking(state);
                }
            waitingToBeTakenOver.Clear();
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
            return ReadUnturnedPosition(state);
        }

        /// <summary>The placed root less what it was moved by because the ship is turned another way on an orbit. Such a move
        /// is not motion: with one reading on an orbit and one on a point it would carry the ghost off by it, many times.</summary>
        private Vector3d ReadUnturnedPosition(GhostPlaybackState state)
            => (Vector3d)ReadGhostWorldPosition(state) - ((positioner as ISeamCarryPositioner)?.MassShiftOf(state) ?? Vector3d.zero);

        /// <summary>Moves the ghost, placed at its last sample, on by its own motion.</summary>
        private void CarryGhostAcrossSeam(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, GhostPlaybackState state,
            Vector3d before, double baselineSeconds, double carrySeconds)
        {
            Vector3d offset = SeamCarry.Offset(before, ReadUnturnedPosition(state), baselineSeconds, carrySeconds);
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
