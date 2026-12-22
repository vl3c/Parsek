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
            if (!unit.IsReaim)
                return -1;
            if (copyCycle != PrimaryCopyCycle)
                return copyCycle >= 0 ? copyCycle : -1;
            return TryComputeUnitLoopUT(unit, liveUT, out double _, out long cycle) ? cycle : -1;
        }

        /// <summary>
        /// The window whose trajectory a reader draws for that copy: <see cref="ResolveReaimWindow"/>,
        /// or -1 (the recorded trajectory) while <see cref="DrawsRecordedLaunchBeforeAnchor"/>. Pure.
        /// </summary>
        internal static long ResolveDrawnReaimWindow(
            in LoopUnit unit, double liveUT, long copyCycle = PrimaryCopyCycle)
        {
            return DrawsRecordedLaunchBeforeAnchor(unit, liveUT)
                ? -1
                : ResolveReaimWindow(unit, liveUT, copyCycle);
        }

        /// <summary>
        /// True while the first copy flies its early launch, before the unit's anchor. It is window
        /// 0's copy, but it is drawn from the recording: a window's trajectory has orbit segments
        /// only, so on it the flight ghost would lose the climb from the pad and stand still between
        /// the recorded orbits. The launch side of a window is the recorded one, so nothing else
        /// differs. A window that turns its launch side (plan-reaim-departure-restitch.md P4) must
        /// carry the recorded launch sections and end this rule. Pure.
        /// </summary>
        internal static bool DrawsRecordedLaunchBeforeAnchor(in LoopUnit unit, double liveUT)
        {
            return unit.IsReaim && liveUT < unit.PhaseAnchorUT;
        }
    }
}
