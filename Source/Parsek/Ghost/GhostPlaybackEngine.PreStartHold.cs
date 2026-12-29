using System.Globalization;

namespace Parsek
{
    internal partial class GhostPlaybackEngine
    {
        /// <summary>
        /// The pre-start hold (the Mission Rewatch countdown, design-mission-rewatch.md 5.4 as
        /// built, owner ruling 2026-12-01 10:29Z): a slot <see cref="IsPreStartHeld"/> names is
        /// rendered through the in-range path with the clock pinned at its activation start, so
        /// the ghost stands at its first recorded point (the pad pose) with no visual effects,
        /// instead of being destroyed as before its start. False (nothing done) for every other
        /// slot, at or past its activation start, or outside the hold window; the caller then
        /// runs the before-start branch (or, past the start, the in-range path).
        /// </summary>
        private bool TryRenderPreStartHold(int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f,
            FrameContext ctx, double activationStartUT,
            bool hasPointData,
            ref GhostPlaybackState state, ref bool ghostActive)
        {
            // Only before the activation start; at or past it the caller renders as usual.
            if (ctx.currentUT >= activationStartUT)
                return false;
            bool held = IsPreStartHeld != null && IsPreStartHeld(i);
            bool rewatchHeld = GhostPlaybackLogic.IsInPreStartHoldWindow(
                held, ctx.currentUT, activationStartUT);
            bool placedPartHeld = !rewatchHeld && IsInPlacedPartHold(traj, ctx.currentUT, activationStartUT);
            if (!rewatchHeld && !placedPartHeld)
            {
                preStartHeldLogged.Remove(i);
                return false;
            }
            if (preStartHeldLogged.Add(i))
            {
                if (rewatchHeld)
                    ParsekLog.Info("Engine", string.Format(CultureInfo.InvariantCulture,
                        "Pre-start hold: ghost #{0} \"{1}\" drawn at its first point currentUT={2} startUT={3}",
                        i, traj.VesselName ?? "?", ctx.currentUT.ToString("F2", CultureInfo.InvariantCulture),
                        activationStartUT.ToString("F2", CultureInfo.InvariantCulture)));
                else
                    ParsekLog.Info("Engine", string.Format(CultureInfo.InvariantCulture,
                        "Placed part hold: ghost #{0} \"{1}\" drawn at its first recorded pose from its placement currentUT={2} placedUT={3} firstSampleUT={4} rec={5}",
                        i, traj.VesselName ?? "?", ctx.currentUT.ToString("F2", CultureInfo.InvariantCulture),
                        traj.StartUT.ToString("F2", CultureInfo.InvariantCulture),
                        activationStartUT.ToString("F2", CultureInfo.InvariantCulture),
                        traj.RecordingId ?? "?"));
            }
            completedEventFired.Remove(i);
            earlyDestroyedDebrisCompleted.Remove(i);
            FrameContext held0 = ctx;
            held0.currentUT = activationStartUT;
            RenderInRangeGhost(i, traj, f, held0, suppressVisualFx: true,
                hasPointData,
                allowEarlyDestroyedDebrisCompletion: false,
                ref state, ref ghostActive);
            return true;
        }

        /// <summary>
        /// The placed-part hold on a loop's clock: true while a pass is between the placement and the first
        /// sample. Both clocks then stand at that sample, <paramref name="loopUT"/> and the live time the pass
        /// reaches it at: the planet's turn and the replay offset are differences of the two, so one moved
        /// alone puts the part off its place by what the planet turns in the gap.
        /// </summary>
        internal bool HoldPlacedPartOfLoop(int i, IPlaybackTrajectory traj, long cycle, GhostPlaybackState state,
            ref double loopUT, ref double liveUT)
        {
            double firstSampleUT = ResolveGhostActivationStartUT(traj);
            if (!IsInPlacedPartHold(traj, loopUT, firstSampleUT))
                return false;
            ParsekLog.VerboseRateLimited("Engine", "placed-part-hold-loop|" + traj.RecordingId, string.Format(
                CultureInfo.InvariantCulture,
                "Placed part hold: loop ghost #{0} \"{1}\" drawn at its first recorded pose cycle={2} loopUT={3:F2} placedUT={4:F2} firstSampleUT={5:F2} rec={6}",
                i, traj.VesselName ?? "?", cycle, loopUT, traj.StartUT, firstSampleUT, traj.RecordingId ?? "?"), 30.0);
            liveUT += firstSampleUT - loopUT;
            loopUT = firstSampleUT;
            MoveLoopTurnBackLiveUT(state, liveUT);
            return true;
        }

        /// <summary>
        /// The placed-part hold for one slot: numeric checks first (the clock inside the gap
        /// between the recording's start and its first sample, a surface first sample), the
        /// host's placed-part question last, so a slot outside the gap costs no tree lookup.
        /// </summary>
        internal bool IsInPlacedPartHold(IPlaybackTrajectory traj, double currentUT, double activationStartUT)
        {
            if (IsPlacedGroundPart == null || traj == null)
                return false;
            double holdStartUT = traj.StartUT;
            if (!GhostPlaybackLogic.IsInPlacedPartHoldWindow(
                    true, true, currentUT, holdStartUT, activationStartUT))
                return false;
            if (!GhostPlaybackLogic.IsFirstSampleOnSurface(traj.TrackSections, activationStartUT))
                return false;
            return IsPlacedGroundPart(traj);
        }
    }
}
