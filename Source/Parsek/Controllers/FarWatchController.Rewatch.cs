using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Mission Rewatch on the far watch (docs/dev/design-mission-rewatch.md 5.4): the rewatch
    /// flight starts with the camera drone as the active vessel and no player ship, so the far
    /// watch adopts it straight into Following, never hands back, and every end request leaves
    /// the rewatch (through <see cref="RewatchHooks"/>) instead.
    /// </summary>
    // [ERS-exempt] The rewatched root is adopted by its committed-list index, the index space
    // WatchModeController and the playback engine key on (as FarWatchController.cs).
    internal sealed partial class FarWatchController
    {
        private bool rewatch;
        // The rewatch's root, followed from the first frame: before its ghost exists (or before
        // the drone's first follow write moved it to the ghost) watch mode is entered by the
        // per-frame retry in UpdateRewatchFollowingEntry.
        private int rewatchRootIndex = -1;

        internal bool IsRewatch => rewatch;

        /// <summary>The slot is the rewatched root (its ghost is held at its first point before its start).</summary>
        internal bool IsRewatchRootIndex(int index)
        {
            return rewatch && rewatchRootIndex >= 0 && index == rewatchRootIndex;
        }

        /// <summary>
        /// Adopts the rewatch flight's drone (5.4, trigger RewatchAdopt, Idle -> Following): no
        /// ship, no hand-over out, no ship camera capture; the input lock is set (quicksave and
        /// quickload included) and the staging stack hidden; the autosave loop is stopped as a
        /// far watch stops it. Watch mode on the root is entered by the per-frame retry once the
        /// root's ghost exists and the drone stands at it.
        /// </summary>
        internal bool AdoptRewatchDrone(Vessel droneVessel, int rootIndex, out string refusal)
        {
            refusal = null;
            if (state != FarWatchState.Idle)
            {
                refusal = "far-watch-not-idle";
                return false;
            }
            if (droneVessel == null)
            {
                refusal = "no-drone";
                return false;
            }
            var committed = RecordingStore.CommittedRecordings;
            if (rootIndex < 0 || rootIndex >= committed.Count || committed[rootIndex] == null)
            {
                refusal = "root-unknown";
                return false;
            }
            if (!FarWatchTransitions.TryTransition(state, FarWatchTrigger.RewatchAdopt, out FarWatchState _))
            {
                refusal = "transition-refused";
                return false;
            }
            ResetPerWatchState();
            drone = droneVessel;
            ship = null;
            shipName = null;
            ghostIndex = rootIndex;
            ghostRecordingId = committed[rootIndex].RecordingId;
            followGhost = true;
            endReason = FarWatchEndReason.None;
            rewatch = true;
            rewatchRootIndex = rootIndex;
            switchedOut = true;
            surfaceHeld = false;
            holdBody = droneVessel.mainBody;
            pendingWatchEntryIndex = rootIndex;
            pendingWatchEntryReady = false;
            Transition(FarWatchTrigger.RewatchAdopt, FarWatchEndReason.None);
            StopAutosave();
            SetInputLock();
            try
            {
                droneVessel.DetachPatchedConicsSolver();
            }
            catch (System.Exception ex)
            {
                ParsekLog.Warn(DroneTag, "DetachPatchedConicsSolver threw " + ex.GetType().Name);
            }
            CameraDrone.MakeInert(droneVessel, "rewatch-adopt");
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "rewatch drone adopted pid={0} rec=#{1} id={2}", droneVessel.persistentId, rootIndex,
                ghostRecordingId ?? "(null)"));
            return true;
        }

        /// <summary>
        /// The rewatch's watch-mode entry (5.4): retried every frame until the root's ghost
        /// exists and the drone's first follow write stood it at the ghost, never the direct far
        /// start's one-shot end. True when this frame belonged to the rewatch entry.
        /// </summary>
        private bool UpdateRewatchFollowingEntry()
        {
            if (!rewatch || pendingWatchEntryIndex < 0)
                return false;
            int idx = pendingWatchEntryIndex;
            if (!pendingWatchEntryReady || !host.HasActiveGhost(idx))
                return true;
            host.EnterWatchModeForFarWatch(idx);
            bool ok = host.IsWatchingGhost && host.WatchedRecordingIndex == idx;
            if (!ok)
            {
                ParsekLog.VerboseRateLimited(Tag, "rewatch-entry-retry",
                    "rewatch watch-mode entry not taken yet rec=#" + idx.ToString(CultureInfo.InvariantCulture)
                    + "; retrying next frame", 2.0);
                return true;
            }
            pendingWatchEntryIndex = -1;
            pendingWatchEntryReady = false;
            ParsekLog.Info(Tag, string.Format(CultureInfo.InvariantCulture,
                "rewatch entered watch mode rec=#{0} id={1}", idx, ghostRecordingId ?? "(null)"));
            host.RequestWatchMapFocusForFarWatch();
            RestoreSwitchCamera();
            return true;
        }

        /// <summary>
        /// The playback UT the drone reads in a rewatch: before the root's start it is held at
        /// the root's first point (the countdown on the pad, owner ruling 2026-12-01).
        /// </summary>
        private double ClampRewatchPlaybackUT(int index, double playbackUT, IPlaybackTrajectory traj)
        {
            if (!rewatch || index != rewatchRootIndex || traj == null)
                return playbackUT;
            return RewatchDecisions.ClampToMemberStart(true, playbackUT,
                GhostPlaybackEngine.ResolveGhostActivationStartUT(traj));
        }

        /// <summary>
        /// Every end request of a rewatch's far watch (5.4): there is no ship to hand back to,
        /// so the request goes to the rewatch session, which starts its Ending countdown (the
        /// mission's end, [ or ]) or leaves from its own next Update; the far watch stays in
        /// Following and keeps the camera where it holds it. A switch request is refused instead
        /// (no vessel switch in a rewatch, design 2).
        /// </summary>
        private void HandleRewatchEnd(FarWatchEndReason reason)
        {
            bool repeat = endReason == reason;
            endReason = reason;
            RewatchLeaveReason leave = RewatchDecisions.LeaveReasonForFarWatchEnd(reason);
            string line = string.Format(CultureInfo.InvariantCulture,
                "rewatch far watch end reason={0} rec={1}: ending the rewatch ({2})",
                reason, ghostRecordingId ?? "(null)", leave);
            // A lost watch target asks again every frame while the countdown runs.
            if (repeat && reason != FarWatchEndReason.PlayerStop)
                ParsekLog.VerboseRateLimited(Tag, "rewatch-end-repeat-" + reason, line, 2.0);
            else
                ParsekLog.Info(Tag, line);
            RewatchHooks.CallLeave(leave);
        }

        /// <summary>The scene exit and the controller's teardown end the rewatch role with the watch.</summary>
        private void ClearRewatch()
        {
            rewatch = false;
            rewatchRootIndex = -1;
        }
    }
}
