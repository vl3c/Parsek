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
        private int endCountdownIndex = -1;
        private uint endCountdownSpawnedPid;
        private bool endCountdownGhostHidden;

        /// <summary>Test seam for the spawned vessel's loaded state (by pid).</summary>
        internal System.Func<uint, bool> SpawnedVesselLoadedOverrideForTesting;

        internal bool IsEndCountdownRunning => endCountdownStartRealTime >= 0f;

        internal string EndCountdownReasonForTesting => endCountdownReason;

        /// <summary>
        /// Starts the countdown on the current watch-end hold. <paramref name="spawnedPid"/> is
        /// the end spawn's vessel (0 for a ghost that ended with no spawn).
        /// </summary>
        internal void StartEndCountdown(string reason, int index, string recordingId, uint spawnedPid)
        {
            endCountdownStartRealTime = RealtimeNow();
            endCountdownShown = 0;
            endCountdownReason = reason ?? WatchEndCountdown.ReasonGhostEnded;
            endCountdownIndex = index;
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
                    WatchEndCountdown.FormatTickLine(left, endCountdownReason, endCountdownIndex));
            }
            bool spawnCountdown = endCountdownSpawnedPid != 0;
            if (WatchEndCountdown.ShouldHideGhostForSpawnedVessel(spawnCountdown, !endCountdownGhostHidden,
                    spawnCountdown && IsSpawnedVesselLoaded(endCountdownSpawnedPid)))
            {
                endCountdownGhostHidden = true;
                HideWatchedGhostForSpawnedVessel(endCountdownIndex);
                ParsekLog.Info(WatchEndCountdown.Tag,
                    "watch end countdown: the spawned vessel pid=" + endCountdownSpawnedPid
                    + " is drawn; the held ghost #" + endCountdownIndex + " hides");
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
            int index = endCountdownIndex;
            string recordingId = endCountdownRecordingId;
            uint pid = endCountdownSpawnedPid;
            ParsekLog.Info(WatchEndCountdown.Tag,
                WatchEndCountdown.FormatEndLine(reason, index, RealtimeNow() - endCountdownStartRealTime));
            ClearEndCountdown();
            if (pid == 0 || host == null || host.policy == null)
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
            ParsekLog.Info(WatchEndCountdown.Tag, WatchEndCountdown.FormatInterruptedLine(
                WatchEndCountdown.InterruptedKey, endCountdownReason, endCountdownIndex,
                RealtimeNow() - endCountdownStartRealTime));
            int index = endCountdownIndex;
            string recordingId = endCountdownRecordingId;
            uint pid = endCountdownSpawnedPid;
            ClearEndCountdown();
            watchEndHoldUntilRealTime = -1;
            watchEndHoldMaxRealTime = -1;
            if (pid != 0 && host != null && host.policy != null)
            {
                host.policy.CompleteEndSpawnCountdown(recordingId, pid);
                return true;
            }
            DestroyWatchedGhostAtEnd(index, "watch end countdown skipped");
            ExitWatchModePreservingLineage(endReason: WatchEndWarp.ReasonEndHoldExpired);
            return true;
        }

        /// <summary>Any other end of the watch or of its hold ends the countdown as interrupted.</summary>
        private void InterruptEndCountdown(string by)
        {
            if (!IsEndCountdownRunning)
                return;
            ParsekLog.Info(WatchEndCountdown.Tag, WatchEndCountdown.FormatInterruptedLine(
                by, endCountdownReason, endCountdownIndex, RealtimeNow() - endCountdownStartRealTime));
            ClearEndCountdown();
        }

        private void ClearEndCountdown()
        {
            endCountdownStartRealTime = -1f;
            endCountdownShown = 0;
            endCountdownReason = null;
            endCountdownShipName = null;
            endCountdownRecordingId = null;
            endCountdownIndex = -1;
            endCountdownSpawnedPid = 0;
            endCountdownGhostHidden = false;
        }

        private void DestroyWatchedGhostAtEnd(int idx, string reason)
        {
            var committed = RecordingStore.CommittedRecordings;
            if (host == null || host.Engine == null || idx < 0 || idx >= committed.Count)
                return;
            if (host.Engine.ghostStates.TryGetValue(idx, out GhostPlaybackState held) && held != null)
                host.Engine.DestroyGhost(idx, committed[idx], default(TrajectoryPlaybackFlags), reason: reason);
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
            if (host == null || host.Engine == null)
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
