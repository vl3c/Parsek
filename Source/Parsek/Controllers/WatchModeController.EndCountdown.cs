using System.Globalization;
using System.Runtime.CompilerServices;

// [ERS-exempt] The held ghost is the watched slot's, an index in the raw committed list
// (as WatchModeController.cs).
namespace Parsek
{
    /// <summary>
    /// The watch-end countdown's live half (<see cref="WatchEndCountdown"/>, todo
    /// WATCH-END-COUNTDOWN): it rides the watch-end hold, which keeps the camera where it holds;
    /// each second of the hold posts one screen message, and the hold's expiry (or [ / ]) ends
    /// the watch. For an end spawn the expiry hands the spawned vessel over through the policy
    /// (<see cref="ParsekPlaybackPolicy.CompleteEndSpawnCountdown"/>) instead of the plain exit.
    /// </summary>
    internal partial class WatchModeController
    {
        private float endCountdownStartRealTime = -1f;
        private int endCountdownShown;
        private string endCountdownReason;
        private string endCountdownShipName;
        private string endCountdownRecordingId;
        private uint endCountdownSpawnedPid;
        private bool endCountdownGhostHidden;

        /// <summary>Test seam for the spawned vessel's loaded state (by pid).</summary>
        internal System.Func<uint, bool> SpawnedVesselLoadedOverrideForTesting;

        internal bool IsEndCountdownRunning => endCountdownStartRealTime >= 0f;

        private bool IsLoopEndCountdownRunning =>
            IsEndCountdownRunning && endCountdownReason == WatchEndCountdown.ReasonLoopEnded;

        internal string EndCountdownReasonForTesting => endCountdownReason;

        /// <summary>
        /// The counted-down recording's slot now: resolved by recording id on every use, because
        /// a commit or an optimizer pass inside the countdown can shift the committed list.
        /// </summary>
        private int EndCountdownIndex =>
            WatchEndCountdown.ResolveIndexByRecordingId(PlaybackRows.All, endCountdownRecordingId);

        /// <summary>
        /// Starts the countdown on the current watch-end hold. <paramref name="spawnedPid"/> is
        /// the end spawn's vessel (0 for a ghost that ended with no spawn).
        /// </summary>
        internal void StartEndCountdown(string reason, int index, string recordingId, uint spawnedPid)
        {
            // Never in a Mission Rewatch (the policy already skips it there): its own countdown runs.
            if (!WatchEndCountdown.RunsForWatch(!object.ReferenceEquals(host, null) && host.IsRewatchForWatch))
            {
                ParsekLog.Info(WatchEndCountdown.Tag, WatchEndCountdown.FormatSkippedInRewatchLine(reason, index, recordingId));
                return;
            }
            endCountdownStartRealTime = RealtimeNow();
            endCountdownShown = 0;
            endCountdownReason = reason ?? WatchEndCountdown.ReasonGhostEnded;
            endCountdownRecordingId = recordingId;
            endCountdownSpawnedPid = spawnedPid;
            endCountdownGhostHidden = false;
            endCountdownShipName = ReadPlayerShipNameSafe();
            ParsekLog.Info(WatchEndCountdown.Tag, WatchEndCountdown.FormatStartLine(
                endCountdownReason, index, recordingId, endCountdownShipName, spawnedPid));
            TickEndCountdown();
        }

        /// <summary>Posts the message when the second changes, and hides a stand-in ghost once its real vessel is drawn.</summary>
        internal void TickEndCountdown()
        {
            if (!IsEndCountdownRunning)
                return;
            int left = WatchEndCountdown.SecondsLeft(endCountdownStartRealTime, RealtimeNow());
            if (left > 0 && left != endCountdownShown)
            {
                endCountdownShown = left;
                ParsekLog.ScreenMessage(WatchEndCountdown.FormatMessage(endCountdownShipName, left), 1f);
                ParsekLog.Verbose(WatchEndCountdown.Tag,
                    WatchEndCountdown.FormatTickLine(left, endCountdownReason, EndCountdownIndex));
            }
            bool spawnCountdown = endCountdownSpawnedPid != 0;
            if (WatchEndCountdown.ShouldHideGhostForSpawnedVessel(spawnCountdown, !endCountdownGhostHidden,
                    spawnCountdown && IsSpawnedVesselLoaded(endCountdownSpawnedPid)))
            {
                endCountdownGhostHidden = true;
                int index = EndCountdownIndex;
                HideWatchedGhostForSpawnedVessel(index);
                ParsekLog.Info(WatchEndCountdown.Tag,
                    "watch end countdown: the spawned vessel pid=" + endCountdownSpawnedPid
                    + " is drawn; the held ghost #" + index + " hides");
            }
        }

        /// <summary>
        /// The hold ran out: the countdown ends. Returns true when it handed an end spawn over
        /// (the policy left the watch and announced the vessel), so the caller skips the plain exit.
        /// </summary>
        private bool FinishEndCountdownAtHoldExpiry()
        {
            if (!IsEndCountdownRunning)
                return false;
            string reason = endCountdownReason;
            string recordingId = endCountdownRecordingId;
            uint pid = endCountdownSpawnedPid;
            ParsekLog.Info(WatchEndCountdown.Tag,
                WatchEndCountdown.FormatEndLine(reason, EndCountdownIndex, RealtimeNow() - endCountdownStartRealTime));
            ClearEndCountdown();
            if (pid == 0 || object.ReferenceEquals(host, null) || host.policy == null)
                return false;
            host.policy.CompleteEndSpawnCountdown(recordingId, pid);
            return true;
        }

        /// <summary>
        /// [ or ] during the countdown: the watch ends at once, the end spawn's hand-off
        /// included. Returns false when no countdown runs (the key keeps its usual exit).
        /// </summary>
        internal bool TrySkipEndCountdownByKey()
        {
            if (!IsEndCountdownRunning)
                return false;
            if (TryCompleteEndSpawnCountdownEarly(WatchEndCountdown.InterruptedKey, skipCameraRestore: false))
                return true;
            int index = EndCountdownIndex;
            bool loop = IsLoopEndCountdownRunning;
            InterruptEndCountdown(WatchEndCountdown.InterruptedKey);
            watchEndHoldUntilRealTime = -1;
            watchEndHoldMaxRealTime = -1;
            // A loop's ghost belongs to its loop, which hides it once nobody holds there.
            if (!loop)
                DestroyWatchedGhostAtEnd(index, "watch end countdown skipped");
            ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonEndHoldExpired);
            return true;
        }

        /// <summary>
        /// Anything that ends the watch during an end spawn's countdown (the player's ship
        /// destroyed, a far watch's own end, a switch, a key) still makes the spawn's hand-off
        /// (arm the far watch's end spawn, leave the watch for the spawn, announce the vessel),
        /// which the 1x path made in the spawn's frame before the countdown existed
        /// (<see cref="WatchEndCountdown.DecideOnInterrupt"/>). Returns true when it did: the
        /// hand-off left the watch, so the caller's own exit is done.
        /// </summary>
        internal bool TryCompleteEndSpawnCountdownEarly(string by, bool skipCameraRestore)
        {
            if (WatchEndCountdown.DecideOnInterrupt(IsEndCountdownRunning, endCountdownSpawnedPid != 0, by)
                != WatchEndCountdownInterrupt.CompleteHandOff
                || object.ReferenceEquals(host, null) || host.policy == null)
                return false;
            string recordingId = endCountdownRecordingId;
            uint pid = endCountdownSpawnedPid;
            ParsekLog.Info(WatchEndCountdown.Tag, WatchEndCountdown.FormatInterruptedLine(
                by, endCountdownReason, EndCountdownIndex, RealtimeNow() - endCountdownStartRealTime)
                + " - the spawn's hand-off runs now");
            ClearEndCountdown();
            watchEndHoldUntilRealTime = -1;
            watchEndHoldMaxRealTime = -1;
            host.policy.CompleteEndSpawnCountdown(recordingId, pid, skipCameraRestore);
            return true;
        }

        /// <summary>Any other end of the watch or of its hold ends the countdown as interrupted.</summary>
        private void InterruptEndCountdown(string by)
        {
            if (!IsEndCountdownRunning)
                return;
            ParsekLog.Info(WatchEndCountdown.Tag, WatchEndCountdown.FormatInterruptedLine(
                by, endCountdownReason, EndCountdownIndex, RealtimeNow() - endCountdownStartRealTime));
            ClearEndCountdown();
        }

        private void ClearEndCountdown()
        {
            endCountdownStartRealTime = -1f;
            endCountdownShown = 0;
            endCountdownReason = null;
            endCountdownShipName = null;
            endCountdownRecordingId = null;
            endCountdownSpawnedPid = 0;
            endCountdownGhostHidden = false;
        }

        private void DestroyWatchedGhostAtEnd(int idx, string reason)
        {
            var committed = PlaybackRows.All;
            if (object.ReferenceEquals(host, null) || host.Engine == null || idx < 0 || idx >= committed.Count)
                return;
            if (host.Engine.ghostStates.TryGetValue(idx, out GhostPlaybackState held) && held != null
                && !StaysAfterTheWatch(idx))
                host.Engine.DestroyGhost(idx, committed[idx], default(TrajectoryPlaybackFlags), reason: reason);
        }

        /// <summary>The ship is still there after the watch: its ghost waits for the day it is recovered or gone.</summary>
        private bool StaysAfterTheWatch(int idx)
        {
            bool stays = host.policy != null && host.policy.WaitsForItsRemoval(idx);
            if (stays)
                ParsekLog.Info("CameraFollow", string.Format(CultureInfo.InvariantCulture,
                    "The watched ghost stays after the watch: #{0} waits until its ship is recovered or gone", idx));
            return stays;
        }

        private bool IsSpawnedVesselLoaded(uint pid)
        {
            if (SpawnedVesselLoadedOverrideForTesting != null)
                return SpawnedVesselLoadedOverrideForTesting(pid);
            return IsSpawnedVesselLoadedCore(pid);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static bool IsSpawnedVesselLoadedCore(uint pid)
        {
            Vessel v = FlightRecorder.FindVesselByPid(pid);
            return v != null && v.loaded;
        }

        private void HideWatchedGhostForSpawnedVessel(int idx)
        {
            if (object.ReferenceEquals(host, null) || host.Engine == null)
                return;
            if (host.Engine.ghostStates.TryGetValue(idx, out GhostPlaybackState state) && state != null)
                SetGhostInactiveCore(state);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void SetGhostInactiveCore(GhostPlaybackState state)
        {
            if (state.ghost != null)
                state.ghost.SetActive(false);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static string ReadPlayerShipNameSafe()
        {
            try
            {
                Vessel ship = FarWatchPlayerVessel.Resolve();
                return ship != null ? Recording.ResolveLocalizedName(ship.vesselName) : null;
            }
            catch (System.Exception)
            {
                return null;
            }
        }
    }
}
