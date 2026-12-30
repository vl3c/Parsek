using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // The camera's hold at the end of a watched loop: how long the player sees it, and the live station it
    // stays with when the watched ship docked there (design-far-watch.md 13 #31).
    internal partial class WatchModeController
    {
        /// <summary>Real seconds an end hold shows at least, at any warp: its game-time end alone is 0.03 s at 100x.</summary>
        internal const float LineEndHoldRealSeconds = (float)GhostPlayback.OverlapExplosionHoldSeconds;

        private bool lineEndHold;               // the hold is the end of a watched line, not an explosion
        private float lineEndHoldShown;         // unpaused real seconds of it so far

        private string stationHoldRecordingId;  // null: no hold at a station
        private LoopStationApproachPlan stationHoldPlan;
        private Vector3d stationHoldOffset;

        private void StartLineEndHold(int index, IPlaybackTrajectory traj)
        {
            lineEndHold = true;
            lineEndHoldShown = 0f;
            stationHoldRecordingId = null;
            if (!host.Engine.TryGetStationDockLineEnd(index, out LoopStationApproachPlan plan, out GhostPlaybackState ended))
                return;
            if (!host.Positioner.TryReadStationHoldOffset(plan, traj, ended, out stationHoldOffset, out bool asDrawn))
            {
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "station hold: no place beside the live station pid={0} for #{1}, the camera holds where it is",
                    plan.StationPid, index));
                return;
            }
            stationHoldRecordingId = watchedRecordingId;
            stationHoldPlan = plan;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "station hold: the camera stays with the live station pid={0} after the dock of #{1} offsetM={2:F1} from={3}",
                plan.StationPid, index, stationHoldOffset.magnitude, asDrawn ? "last-drawn" : "dock-place"));
            MoveHoldAnchorWithStation();
        }

        /// <summary>Where the camera's hold beside the live station is now. False when the hold is at no station, a copy is
        /// watched again, or the station is gone.</summary>
        internal bool TryResolveStationHoldPosition(out Vector3d position)
        {
            position = Vector3d.zero;
            return stationHoldRecordingId != null && stationHoldRecordingId == watchedRecordingId
                && watchedOverlapCycleIndex < 0
                && host.Positioner.TryResolveBesideStation(
                    stationHoldPlan.StationPid, stationHoldPlan.StationGuid, stationHoldOffset, out position);
        }

        // Not inlined: the anchor's transform is a Unity call.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void MoveHoldAnchorWithStation()
        {
            if (stationHoldRecordingId != null && overlapCameraAnchor != null && TryResolveStationHoldPosition(out Vector3d at))
                overlapCameraAnchor.transform.position = at;
        }

        /// <summary>
        /// Pure: an end hold whose game time is over goes on until the player has seen
        /// <see cref="LineEndHoldRealSeconds"/> of it, unless the mission's next launch already flies
        /// (<paramref name="nextLaunchFlies"/>), which the camera must not miss.
        /// </summary>
        internal static bool KeepsLineEndHold(bool isLineEndHold, float shownSeconds, bool nextLaunchFlies)
        {
            return isLineEndHold && !nextLaunchFlies && shownSeconds < LineEndHoldRealSeconds;
        }

        private bool KeepsLineEndHoldNow()
        {
            if (!lineEndHold)
                return false;
            lineEndHoldShown += UnpausedFrameSecondsNow();
            return KeepsLineEndHold(true, lineEndHoldShown, IsNextLaunchOfMissionFlying());
        }

        private void NoteLineEndHoldOver()
        {
            if (!lineEndHold)
                return;
            lineEndHold = false;
            ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                "line end hold over: #{0} shownS={1:F1} pastDueS={2:F1} station={3}",
                watchedRecordingIndex, lineEndHoldShown, CurrentUTNow() - overlapRetargetAfterUT,
                stationHoldRecordingId != null ? stationHoldPlan.StationPid : 0u));
        }

        // A mission whose copies overlap always has a newer one in flight: that one is no reason to cut the hold short.
        private bool IsNextLaunchOfMissionFlying()
        {
            var rows = PlaybackRows.All;
            if (host.Engine.IsSelfOverlapUnitMember(watchedRecordingIndex)
                || !host.Engine.TryGetUnitThroughLineRoot(watchedRecordingIndex, out int root)
                || root < 0 || root >= rows.Count || rows[root] == null)
                return false;
            Recording rec = rows[root];
            return host.Engine.TryResolveUnitMemberPlaybackUT(
                    root, CurrentUTNow(), rec.StartUT, rec.EndUT, out double loopUT, out bool betweenLaunches)
                && !betweenLaunches && loopUT >= rec.StartUT && loopUT <= rec.EndUT;
        }
    }
}
