using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// The live half of <see cref="WatchPivotEase"/>. Playback (Update) writes the parts' new
    /// middle onto the ghost's camera pivot at once; the watch camera (LateUpdate, before the
    /// frame is drawn) puts the pivot of the ghost on screen where the ease has it, so only the
    /// watched ghost eases. The horizon proxy and the ghost's sounds hang on the same pivot.
    /// </summary>
    internal partial class WatchModeController
    {
        private WatchPivotEaseState pivotEase;
        private Transform easedPivot;
        private GhostPlaybackState easedPivotState;
        private long easedPivotCycle;

        [MethodImpl(MethodImplOptions.NoInlining)]
        private void TickWatchPivotEase(GhostPlaybackState state)
        {
            Transform pivot = state != null ? state.cameraPivot : null;
            if (pivot == null)
                return;
            // A chain-seam hand-over gives the same ghost to a new state; a loop's next cycle puts
            // the same state's ghost back to its start.
            bool sameGhost = ReferenceEquals(pivot, easedPivot)
                && (!ReferenceEquals(state, easedPivotState) || state.loopCycleIndex == easedPivotCycle);
            if (!ReferenceEquals(pivot, easedPivot))
                EndWatchPivotEase();
            easedPivot = pivot;
            easedPivotState = state;
            easedPivotCycle = state.loopCycleIndex;

            Vector3 shownBefore = pivotEase.Shown;
            Vector3 shown = WatchPivotEase.Step(ref pivotEase, sameGhost, state.cameraPivotCentre, RealtimeNow(),
                out WatchPivotEaseEvent happened);
            if (pivot.localPosition != shown)
                pivot.localPosition = shown;

            if (happened == WatchPivotEaseEvent.Started)
                ParsekLog.VerboseRateLimited("CameraFollow", "watch-pivot-ease-start", string.Format(CultureInfo.InvariantCulture,
                    "Watch camera centre ease started: ghost=#{0} \"{1}\" move={2:F2}m seconds={3:F1} centre=({4:F2},{5:F2},{6:F2})",
                    watchedRecordingIndex, state.vesselName, (pivotEase.Centre - shownBefore).magnitude, WatchPivotEase.Seconds,
                    pivotEase.Centre.x, pivotEase.Centre.y, pivotEase.Centre.z), 1.0);
            else if (happened == WatchPivotEaseEvent.Ended)
                ParsekLog.VerboseRateLimited("CameraFollow", "watch-pivot-ease-end", string.Format(CultureInfo.InvariantCulture,
                    "Watch camera centre ease ended: ghost=#{0} centre=({1:F2},{2:F2},{3:F2})", watchedRecordingIndex,
                    pivotEase.Centre.x, pivotEase.Centre.y, pivotEase.Centre.z), 1.0);
        }

        /// <summary>The camera left the ghost: its pivot goes to the parts' middle, ease or not.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void EndWatchPivotEase()
        {
            if (pivotEase.Active && easedPivot != null)
                easedPivot.localPosition = pivotEase.Centre;
            pivotEase = default(WatchPivotEaseState);
            easedPivot = null;
            easedPivotState = null;
        }
    }
}
