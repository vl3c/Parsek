namespace Parsek
{
    // The one map from a live UT (or a copy's loop cycle) to the re-aim window of the copy a reader
    // draws. Copy N of a re-aim unit flies window N; the span clock names the copy, launch hold
    // included (a copy launches up to one launch-body day before its window's nominal start), so no
    // reader divides the live time by the cadence itself (ReaimWindowForCopyTests gates it).
    internal static partial class GhostPlaybackLogic
    {
        /// <summary><see cref="ResolveReaimWindow"/>'s copy argument for the unit's primary copy,
        /// whichever one the span clock plays at the live UT.</summary>
        internal const long PrimaryCopyCycle = long.MinValue;

        /// <summary>
        /// The re-aim window of one copy of <paramref name="unit"/> at <paramref name="liveUT"/>:
        /// <paramref name="copyCycle"/> itself for a copy that knows its cycle (a ghost state's
        /// <c>loopCycleIndex</c>, the early second ghost's <c>SecondaryCycleIndex</c>), the span
        /// clock's cycle for <see cref="PrimaryCopyCycle"/>. -1 when no window is meant: no copy
        /// flies yet, the unit is not re-aimed, or the copy is none of the loop's (the first run's
        /// kept fall, <see cref="FirstRunFallCycleIndex"/>). Pure.
        /// </summary>
        internal static long ResolveReaimWindow(
            in LoopUnit unit, double liveUT, long copyCycle = PrimaryCopyCycle)
        {
            if (!unit.IsReaim && !unit.DrawsEachLaunch)
                return -1;
            if (copyCycle != PrimaryCopyCycle)
                return copyCycle >= 0 ? copyCycle : -1;
            return unit.Launches.TryGetActive(liveUT, out long cycle) ? cycle : -1;
        }

        /// <summary>Whether the pieces of a turned flight that are no members of the unit take a window's turn too. Pure.</summary>
        internal static bool TurnsPieces(in LoopUnit unit)
            => unit.ReaimPlan.HasValue && unit.ReaimPlan.Value.SubstitutesPieces && unit.ReaimSchedule.HasValue
                && unit.LaterPieceTransferSegments != null && !string.IsNullOrEmpty(unit.LaterPieceTransferRecordingId);

        /// <summary>How the coasts of a landing past a moon are aimed in a window, and by how much its path is turned there. False
        /// for every other loop and for a window that is flown as recorded.</summary>
        internal static bool TryGetPassedMoonAim(in LoopUnit unit, long window, out Parsek.Reaim.IMoonWindowAim aim, out double turnDeg)
        {
            aim = null;
            turnDeg = 0.0;
            if (unit.ReaimPlan?.PassedMoons == null || unit.ReaimPlan.Value.MoonAim == null || unit.ArrivalTurnSource == null)
                return false;
            turnDeg = unit.ArrivalTurnSource.TurnDegrees(window);
            aim = turnDeg != 0.0 ? unit.ReaimPlan.Value.MoonAimIn(window) : null;
            return aim != null;
        }

        /// <summary>
        /// The stages and debris of a landing past a moon that rode with the ship when it let them go on its aimed coast. They are
        /// no unit members, so only this puts them beside it, unless they are turned as pieces: that does it too, and twice is a
        /// step too far. <paramref name="recorded"/> itself for everything else.
        /// </summary>
        internal static IPlaybackTrajectory LetGoBesideItsShip(
            in LoopUnit unit, int index, IPlaybackTrajectory recorded, Parsek.Reaim.IMoonWindowAim aim, double turnDeg)
        {
            if (recorded == null || recorded.LoopSyncParentIdx < 0 || System.Array.IndexOf(unit.MemberIndices, index) >= 0
                || System.Array.IndexOf(unit.MemberIndices, recorded.LoopSyncParentIdx) < 0
                || (TurnsPieces(unit) && unit.ReaimPlan.Value.TryGetSubstitutedPiece(recorded.RecordingId, out _, out _, out _)))
                return recorded;
            return aim.TrajectoryOf(recorded, turnDeg) ?? recorded;
        }

        /// <summary>
        /// One rate-limited line per recording while a re-aim window's ghost is drawn on its
        /// recorded launch (<see cref="Parsek.Reaim.ReaimedTrajectory.DrawnSourceAt"/>). The primary
        /// and the early second ghost are keyed apart by their loop cycle.
        /// </summary>
        internal static void LogRecordedLaunchDraw(IPlaybackTrajectory recording, GhostPlaybackState state, double ut)
        {
            if (recording == null || state == null)
                return;
            ParsekLog.VerboseRateLimited("Reaim",
                $"recorded-launch|{recording.RecordingId}|{state.loopCycleIndex}",
                System.Globalization.CultureInfo.InvariantCulture,
                $"re-aim ghost drawn on its recorded launch: rec={recording.RecordingId} cycle={state.loopCycleIndex} " +
                $"loopUT={ut:F2} sinceStart={ut - recording.StartUT:F1}s " +
                $"section={TrajectoryMath.FindTrackSectionForUT(recording.TrackSections, ut)} " +
                $"body={state.lastInterpolatedBodyName} alt={state.lastInterpolatedAltitude:F0}",
                5.0);
        }
    }
}
