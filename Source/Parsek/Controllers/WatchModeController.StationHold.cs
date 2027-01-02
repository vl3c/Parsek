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
        private long lineEndHoldCycle;          // the launch of the mission whose line ended

        private string stationHoldRecordingId;  // null: no hold at a station
        private LoopStationApproachPlan stationHoldPlan;
        private Vector3d stationHoldOffset;

        /// <summary>The launch of its loop the watch is on, or the one whose end it holds at; -1 for none.</summary>
        internal long WatchedLaunch => watchedOverlapCycleIndex >= 0 ? watchedOverlapCycleIndex
            : watchedOverlapCycleIndex == GhostPlaybackEngine.WatchHoldCycleIndex && (lineEndHold || IsLoopEndCountdownRunning)
                ? lineEndHoldCycle : -1L;

        internal void StartLineEndHold(int index, IPlaybackTrajectory traj, long endedCycle)
        {
            lineEndHold = true;
            lineEndHoldShown = 0f;
            stationHoldRecordingId = null;
            StartHoldAtStation(index, traj);
            StartLoopEndCountdownIfTheWatchEnds(index, traj, endedCycle);
        }

        private void StartHoldAtStation(int index, IPlaybackTrajectory traj)
        {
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

        /// <summary>Pure: the mission's first recording flies, and in a later launch than the one whose line ended.
        /// In the same launch it is only another ship of that launch, still under way (a dropped stage ends first).</summary>
        internal static bool IsNextLaunch(bool rootFlies, long rootCycle, long endedCycle)
        {
            return rootFlies && rootCycle > endedCycle;
        }

        internal bool KeepsLineEndHoldNow()
        {
            if (!lineEndHold && !IsLoopEndCountdownRunning)
                return false;
            lineEndHoldShown += UnpausedFrameSecondsNow();
            bool nextLaunch = TryReadMissionRoot(CurrentUTNow(), out long cycle, out bool flies)
                && IsNextLaunch(flies, cycle, lineEndHoldCycle);
            if (IsLoopEndCountdownRunning)
            {
                if (!nextLaunch)
                {
                    TickEndCountdown();
                    if (WatchEndCountdown.SecondsLeft(endCountdownStartRealTime, RealtimeNow()) > 0)
                        return true;
                    FinishEndCountdownAtHoldExpiry();
                    return false;
                }
                InterruptEndCountdown(WatchEndCountdown.InterruptedNextLaunch);
            }
            return KeepsLineEndHold(lineEndHold, lineEndHoldShown, nextLaunch);
        }

        /// <summary>
        /// The watched line of a loop ended, quietly or in a crash: the end countdown runs when the watch ends with this hold
        /// (<see cref="WatchEndCountdown.CountsAtLoopEnd"/>). The post-hold step
        /// (<see cref="TryResolveOverlapRetarget"/>) then finds no ship to go to and the watch hands back.
        /// </summary>
        internal void StartLoopEndCountdownIfTheWatchEnds(int index, IPlaybackTrajectory traj, long endedCycle)
        {
            lineEndHoldCycle = endedCycle;
            double now = CurrentUTNow();
            double holdEnd = now + LineEndHoldRealSeconds * System.Math.Max(1f, CurrentWarpRateNow());
            bool known = TryReadMissionRoot(now, out _, out bool fliesNow);
            long cycleThen = -1;
            bool fliesThen = false;
            known = known && TryReadMissionRoot(holdEnd, out cycleThen, out fliesThen);
            bool counts = WatchEndCountdown.CountsAtLoopEnd(known, fliesNow, fliesThen, cycleThen, lineEndHoldCycle);
            ParsekLog.Verbose(WatchEndCountdown.Tag, string.Format(CultureInfo.InvariantCulture,
                "watch end countdown: loop end rec=#{0} cycle={1} counts={2} missionKnown={3} firstShipFlies={4} atHoldEnd={5} cycleAtHoldEnd={6}",
                index, lineEndHoldCycle, counts, known, fliesNow, fliesThen, cycleThen));
            if (!counts || !WatchEndCountdown.RunsForWatch(host.IsRewatchForWatch))
                return;
            if (host.policy != null)
                host.policy.DropWarpForEndCountdown(index, traj?.VesselName, watchedRecordingId);
            StartEndCountdown(WatchEndCountdown.ReasonLoopEnded, index, watchedRecordingId, 0u);
        }

        /// <summary>The hold gave way to something else (an explosion, a copy to follow, the watch's end).</summary>
        private void DropLineEndHold()
        {
            lineEndHold = false;
            if (IsLoopEndCountdownRunning)
                InterruptEndCountdown(WatchEndCountdown.InterruptedHoldOver);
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

        // The mission's first recording at an instant, the ship the watch goes on to after a hold. False for a
        // mission whose copies overlap: it always has a newer one in flight, and the hold goes to that one.
        private bool TryReadMissionRoot(double ut, out long cycle, out bool flies)
        {
            cycle = -1;
            flies = false;
            var rows = PlaybackRows.All;
            if (host.Engine.IsSelfOverlapUnitMember(watchedRecordingIndex)
                || !host.Engine.TryGetUnitThroughLineRoot(watchedRecordingIndex, out int root)
                || root < 0 || root >= rows.Count || rows[root] == null)
                return false;
            return host.Engine.TryReadUnitMemberFlight(root, ut, rows[root].StartUT, rows[root].EndUT, out cycle, out flies);
        }
    }
}
