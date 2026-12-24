using System;
using System.Globalization;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // One recording whose playback throws stays alone (todo GPE2-5): UpdatePlayback catches the
    // throw of one entry, cleans up what the entry left half done, pauses that recording and gives
    // the later entries their frame; the frame tail (deferred events, the spawn completions) still
    // runs.
    //
    // A retry never repeats a step the failed turn already took. The completion mark
    // (completedEventFired), the loop first-run latch (loopFirstRunSpawnFired), the explosion latch
    // (GhostPlaybackState.explosionFired) and the per-part splash latch are left as the throw found
    // them, and a completion already queued is delivered in the same frame's tail. The containment
    // never destroys the slot's ghost through DestroyGhost, because DestroyGhost clears the
    // completion mark and the retry would then send the completion again.
    internal partial class GhostPlaybackEngine
    {
        // Recordings whose entry threw, keyed by recording id (never by committed index, so a
        // removal or insertion earlier in the list cannot move a pause to another recording).
        private readonly PlaybackEntryFailurePause entryFailurePause = PlaybackEntryFailurePause.ForSceneLoop();

        // This frame's contained entries, for the one summary line after the loop.
        private int frameEntriesFailed;
        private int frameEntriesFailurePaused;

        /// <summary>Recordings currently remembered as failed (tests and diagnostics).</summary>
        internal int FailedPlaybackEntryCountForTesting => entryFailurePause.Count;

        /// <summary>Whether the recording is paused after a failure at this moment (tests).</summary>
        internal bool IsPlaybackEntryPausedForTesting(string recordingId, int committedStateVersion)
            => entryFailurePause.IsPaused(recordingId, ReadRealtimeSinceStartup(), committedStateVersion);

        private static string ResolveEntryFailureKey(IPlaybackTrajectory traj, TrajectoryPlaybackFlags f)
            => PlaybackEntryFailurePause.ResolveKey(f.recordingId, traj?.RecordingId);

        private bool IsPlaybackEntryPausedAfterFailure(
            IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, FrameContext ctx)
        {
            string key = ResolveEntryFailureKey(traj, f);
            if (!entryFailurePause.IsPaused(key, ReadRealtimeSinceStartup(), ctx.committedStateVersion))
                return false;
            frameEntriesFailurePaused++;
            return true;
        }

        private void NotePlaybackEntryWorked(int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f)
        {
            string key = ResolveEntryFailureKey(traj, f);
            if (!entryFailurePause.RecordSuccess(key, out int failures))
                return;
            ParsekLog.Info("Engine",
                "Playback of a recording works again after it threw: #" + i.ToString(CultureInfo.InvariantCulture)
                + " id=" + (key ?? "(none)") + " vessel='" + (traj?.VesselName ?? "?") + "' failures="
                + failures.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The catch of one entry: closes its loop turn-back scope, pauses the recording, cleans up
        /// what the entry left half done and logs it. Never throws: the frame must go on.
        /// </summary>
        private void ContainFailedPlaybackEntry(
            int i, IPlaybackTrajectory traj, TrajectoryPlaybackFlags f, FrameContext ctx, Exception ex)
        {
            frameEntriesFailed++;
            string key = null;
            string vesselName = null;
            try
            {
                EndLoopTurnBackScope();
                key = ResolveEntryFailureKey(traj, f);
                vesselName = traj?.VesselName;
                if (vesselName == null && ghostStates.TryGetValue(i, out GhostPlaybackState named) && named != null)
                    vesselName = named.vesselName;
                int failures = entryFailurePause.RecordFailure(
                    key, ReadRealtimeSinceStartup(), ctx.committedStateVersion);
                string cleanup = DiscardFailedEntryLeftovers(i);
                PlaybackEntryFailurePause.LogFailure("Engine", "flight", i, key, vesselName, ex,
                    failures, cleanup, PlaybackEntryFailurePause.PauseSeconds);
            }
            catch (Exception inner)
            {
                ParsekLog.Error("Engine",
                    "Containing a failed playback entry threw too: #" + i.ToString(CultureInfo.InvariantCulture)
                    + " id=" + (key ?? "(none)") + " vessel='" + (vesselName ?? "?") + "' first="
                    + (ex != null ? ex.GetType().Name + ": " + ex.Message : "(null)")
                    + " then=" + inner.GetType().Name + ": " + inner.Message);
            }
        }

        /// <summary>
        /// Cleans up what a thrown entry left half done in slot <paramref name="i"/>: a time-sliced
        /// build that was never completed is destroyed (else the next try would complete the same
        /// broken build forever), and a built ghost is hidden while its recording is paused. The
        /// slot's state, its completion mark and its latches are kept. Returns what it did, for the
        /// log.
        /// </summary>
        private string DiscardFailedEntryLeftovers(int i)
        {
            if (!ghostStates.TryGetValue(i, out GhostPlaybackState state) || state == null)
                return "none";
            string done = "none";
            if (state.pendingVisualBuild != null)
            {
                PendingGhostVisualBuild pending = state.pendingVisualBuild;
                state.pendingVisualBuild = null;
                DestroyPendingBuildOfFailedEntry(pending);
                done = "pending-build-discarded";
            }
            if (HasLoadedGhostVisuals(state) || overlapGhosts.ContainsKey(i))
            {
                HideGhostOfFailedEntry(i, state);
                done = done == "none" ? "ghost-hidden" : done + "+ghost-hidden";
            }
            return done;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DestroyPendingBuildOfFailedEntry(PendingGhostVisualBuild pending)
        {
            GhostVisualBuilder.DestroyPendingTimelineGhostBuild(pending);
        }

        // Not inlined: it holds the Unity calls (activeSelf, SetActive) the containment must compile
        // without on a headless host.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private void HideGhostOfFailedEntry(int i, GhostPlaybackState state)
        {
            if (HasLoadedGhostVisuals(state) && IsGhostMeshActive(state))
            {
                DeactivateGhostMesh(state);
                ResetGhostAppearanceTracking(state);
            }
            if (overlapGhosts.ContainsKey(i))
                SetOverlapGhostsActive(i, false);
        }

        /// <summary>One line per frame (rate-limited) when the loop contained or skipped a failed entry.</summary>
        private void LogContainedPlaybackEntries(FrameContext ctx)
        {
            if (frameEntriesFailed == 0 && frameEntriesFailurePaused == 0)
                return;
            ParsekLog.VerboseRateLimited("Engine", "playback-entries-contained",
                "Playback frame with failed recordings: failedThisFrame="
                + frameEntriesFailed.ToString(CultureInfo.InvariantCulture)
                + " paused=" + frameEntriesFailurePaused.ToString(CultureInfo.InvariantCulture)
                + " remembered=" + entryFailurePause.Count.ToString(CultureInfo.InvariantCulture)
                + " ut=" + ctx.currentUT.ToString("F1", CultureInfo.InvariantCulture), 5.0);
        }

        /// <summary>
        /// A subscriber threw while one deferred event was delivered; the events after it are still
        /// delivered and this delivery is not repeated.
        /// </summary>
        private static void LogDeferredEventHandlerFailure(string kind, GhostLifecycleEvent evt, Exception ex)
        {
            string id = evt?.Flags.recordingId ?? evt?.Trajectory?.RecordingId ?? evt?.State?.recordingId;
            string vessel = evt?.Trajectory?.VesselName ?? evt?.State?.vesselName;
            string line = "Deferred " + kind + " event handler threw, the other events are still delivered: #"
                + (evt != null ? evt.Index.ToString(CultureInfo.InvariantCulture) : "?")
                + " id=" + (id ?? "(none)") + " vessel='" + (vessel ?? "?") + "' "
                + (ex != null ? ex.GetType().Name + ": " + ex.Message : "(null exception)")
                + " - this delivery is not repeated";
            string key = "deferred-" + kind + "-threw-" + (id ?? "none");
            if (ParsekLog.TryClaimRateLimitSlot("W|Engine|" + key + "|first", double.PositiveInfinity, out _))
                ParsekLog.Warn("Engine", line + (ex != null && !string.IsNullOrEmpty(ex.StackTrace) ? "\n" + ex.StackTrace : string.Empty));
            else
                ParsekLog.WarnRateLimited("Engine", key, line, PlaybackEntryFailurePause.RepeatLogSeconds);
        }
    }
}
