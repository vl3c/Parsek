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
            bool hasPointData, bool hasInterpolatedPoints, bool hasSurfaceData, bool hasOrbitData,
            ref GhostPlaybackState state, ref bool ghostActive)
        {
            // Only before the activation start; at or past it the caller renders as usual.
            if (ctx.currentUT >= activationStartUT)
                return false;
            bool held = IsPreStartHeld != null && IsPreStartHeld(i);
            if (!GhostPlaybackLogic.IsInPreStartHoldWindow(held, ctx.currentUT, activationStartUT))
            {
                preStartHeldLogged.Remove(i);
                return false;
            }
            if (preStartHeldLogged.Add(i))
                ParsekLog.Info("Engine", string.Format(CultureInfo.InvariantCulture,
                    "Pre-start hold: ghost #{0} \"{1}\" drawn at its first point currentUT={2} startUT={3}",
                    i, traj.VesselName ?? "?", ctx.currentUT.ToString("F2", CultureInfo.InvariantCulture),
                    activationStartUT.ToString("F2", CultureInfo.InvariantCulture)));
            completedEventFired.Remove(i);
            earlyDestroyedDebrisCompleted.Remove(i);
            FrameContext held0 = ctx;
            held0.currentUT = activationStartUT;
            RenderInRangeGhost(i, traj, f, held0, suppressVisualFx: true,
                hasPointData, hasInterpolatedPoints, hasSurfaceData, hasOrbitData,
                allowEarlyDestroyedDebrisCompletion: false,
                ref state, ref ghostActive);
            return true;
        }
    }
}
