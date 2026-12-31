using System;
using System.Globalization;
using System.Runtime.CompilerServices;

// [ERS-exempt] The counted-down recording is found by id in the raw committed list, the
// space of the engine's index-keyed ghost slots (as ParsekPlaybackPolicy.cs).
namespace Parsek
{
    /// <summary>
    /// The watched ghost's end spawn under time warp (owner ruling 2026-12-01 16:44Z, V: "we
    /// should not defer the spawn of the ghost we're watching, we should exit time warp at the
    /// spawn moment and hand-off the camera.. otherwise i could be stuck years just warping";
    /// todo WATCH-END-SPAWN-WAITS-FOR-WARP). When the ghost a near or far watch follows reaches
    /// its end and needs an end spawn while time warp runs (rails or physics), time warp goes to
    /// 1x at that moment and the completion takes the 1x path: the spawn runs at once and the
    /// end-spawn hand-off follows (design-far-watch.md item 17). An unwatched ghost keeps the
    /// warp-deferred spawn.
    /// </summary>
    internal partial class ParsekPlaybackPolicy
    {
        /// <summary>
        /// Test seam for the warp drop: returns the warp the watch ran at (as read before the
        /// drop) and performs the drop in the test's world. Null in production.
        /// </summary>
        internal Func<FarWatchWarpSnapshot> DropWarpForWatchedEndSpawnOverrideForTesting;

        /// <summary>
        /// Pure: does a completion that spawns its vessel (past its effective end) drop time warp
        /// to 1x so the spawn runs now? Only under warp, and only for the ghost the player is
        /// watching (a loop's first run is never a watched completion,
        /// <see cref="IsWatchedCompletion"/>).
        /// </summary>
        internal static bool ShouldExitWarpForWatchedEndSpawn(bool warpActive, bool isWatched)
        {
            return warpActive && isWatched;
        }

        /// <summary>The watched ghost's spawn notice at 1x (<see cref="ParsekFlight.OnWatchedGhostSpawnedFromPolicy"/>).</summary>
        private void NotifyWatchedGhostSpawned(uint spawnedPid)
        {
            if (DeferredActivateVesselOverrideForTesting != null)
                DeferredActivateVesselOverrideForTesting(spawnedPid);
            else
                host.OnWatchedGhostSpawnedFromPolicy(spawnedPid);
        }

        /// <summary>
        /// The one Info line per drop: <c>Watched ghost end spawn: time warp dropped to 1x for the
        /// spawn: #&lt;i&gt; "&lt;name&gt;" id=&lt;id&gt; watch=&lt;near|far&gt; fromRate=&lt;x&gt;
        /// fromIndex=&lt;n&gt; &lt;rails|physics&gt; - the spawn runs now and the watch ends</c>.
        /// </summary>
        internal static string FormatWatchedEndSpawnWarpDropLine(int index, string vesselName, string recordingId,
            bool farWatch, FarWatchWarpSnapshot from)
        {
            CultureInfo ic = CultureInfo.InvariantCulture;
            return string.Format(ic,
                "Watched ghost end spawn: time warp dropped to 1x for the spawn: #{0} \"{1}\" id={2} watch={3} " +
                "fromRate={4} fromIndex={5} {6} - the spawn runs now and the watch ends",
                index.ToString(ic), vesselName, recordingId, farWatch ? "far" : "near",
                from.Rate.ToString("0.##", ic), from.RateIndex.ToString(ic), FarWatchWarpCarry.ModeToken(from.Physics));
        }

        /// <summary>
        /// Drops time warp to 1x for the watched ghost's end spawn and returns whether warp still
        /// runs afterwards (stock refused or threw): then the completion keeps the warp-deferred
        /// spawn, as before.
        /// </summary>
        private bool ExitWarpForWatchedEndSpawn(PlaybackCompletedEvent evt)
        {
            bool farWatch = !object.ReferenceEquals(host, null) && host.IsFarWatchRunningForWatch;
            // A running Mission Rewatch jump stops here: it plans around a rate change no player
            // made and would warp again past the spawn (design-mission-rewatch.md 13).
            RewatchHooks.RequestCancelJump?.Invoke("end-spawn");
            FarWatchWarpSnapshot from = DropWarpForWatchedEndSpawnOverrideForTesting != null
                ? DropWarpForWatchedEndSpawnOverrideForTesting()
                : DropWarpTo1xCore();
            ParsekLog.Info("Policy", FormatWatchedEndSpawnWarpDropLine(
                evt.Index, evt.Trajectory?.VesselName, evt.Flags.recordingId, farWatch, from));
            bool stillWarp = IsWarpActiveOverrideForTesting != null
                ? IsWarpActiveOverrideForTesting()
                : IsAnyWarpActiveFromGlobalsCore();
            if (stillWarp)
            {
                ParsekLog.Warn("Policy",
                    $"Watched ghost end spawn: time warp still above 1x after the drop: #{evt.Index} " +
                    $"\"{evt.Trajectory?.VesselName}\" id={evt.Flags.recordingId} - the spawn waits for the warp end");
            }
            return stillWarp;
        }

        /// <summary>Test seam for the countdown start (reason, index, recording id, spawned pid).</summary>
        internal Action<string, int, string, uint> StartEndCountdownOverrideForTesting;

        /// <summary>Test seam: is the watch a Mission Rewatch's far watch (null = the host's far watch).</summary>
        internal Func<bool> IsRewatchOverrideForTesting;

        /// <summary>
        /// The regular watch-end countdown runs for this watch (<see cref="WatchEndCountdown.RunsForWatch"/>):
        /// never in a Mission Rewatch, whose own Ending countdown takes the end. Logs the skip.
        /// </summary>
        private bool RegularEndCountdownRuns(string reason, int index, string recordingId)
        {
            bool rewatch = IsRewatchOverrideForTesting != null
                ? IsRewatchOverrideForTesting()
                : !object.ReferenceEquals(host, null) && host.IsRewatchForWatch;
            if (WatchEndCountdown.RunsForWatch(rewatch))
                return true;
            ParsekLog.Info(WatchEndCountdown.Tag, WatchEndCountdown.FormatSkippedInRewatchLine(reason, index, recordingId));
            return false;
        }

        /// <summary>
        /// The watch-end countdown of a watched ghost that ended with no spawn and no
        /// continuation (todo WATCH-END-COUNTDOWN): warp to 1x first, then the countdown rides
        /// the hold the caller just started.
        /// </summary>
        private void StartEndHoldCountdown(PlaybackCompletedEvent evt)
        {
            DropWarpForEndCountdown(evt.Index, evt.Trajectory?.VesselName, evt.Flags.recordingId);
            StartEndCountdown(WatchEndCountdown.ReasonGhostEnded, evt.Index, evt.Flags.recordingId, 0u);
        }

        /// <summary>
        /// A watched completion whose vessel spawned: the camera holds and the countdown runs
        /// (warp is already 1x: the drop above runs before any spawn under warp), the ghost stays
        /// until the real vessel is drawn, and the hand-off waits for the countdown's end
        /// (<see cref="CompleteEndSpawnCountdown"/>). False when nothing spawned or no ghost was
        /// there to hold.
        /// </summary>
        private bool TryStartEndSpawnCountdown(PlaybackCompletedEvent evt, Recording rec, bool spawned)
        {
            uint pid = rec != null ? rec.SpawnedVesselPersistentId : 0u;
            // No ghost to hold the camera on: the hand-off runs at once, as before.
            if (!spawned || pid == 0 || !evt.GhostWasActive)
                return false;
            // A rewatch hands the spawn over at once, as before the countdown existed.
            if (!RegularEndCountdownRuns(WatchEndCountdown.ReasonGhostSpawned, evt.Index, rec.RecordingId))
                return false;
            float now = CurrentHoldRealTime();
            StartEndWatchHold(now + WatchEndCountdown.Seconds, double.NaN, now + WatchEndCountdown.Seconds);
            StartEndCountdown(WatchEndCountdown.ReasonGhostSpawned, evt.Index, rec.RecordingId, pid);
            ParsekLog.Info("Policy",
                $"End spawn countdown: #{evt.Index} \"{rec.VesselName}\" id={rec.RecordingId} pid={pid} " +
                "- the vessel is real now, the watch hands it over when the countdown ends");
            return true;
        }

        /// <summary>
        /// The end spawn's countdown ended (ran out, or [ / ]): the hand-off the 1x path made at
        /// once before the countdown existed, in its order: arm the far watch's end spawn, leave
        /// the watch, announce the vessel, then drop the held ghost.
        /// </summary>
        internal void CompleteEndSpawnCountdown(string recordingId, uint spawnedPid, bool skipCameraRestore = false)
        {
            var committed = RecordingStore.CommittedRecordings;
            int index = WatchEndCountdown.ResolveIndexByRecordingId(committed, recordingId);
            ParsekLog.Info("Policy",
                $"End spawn countdown complete: #{index} id={recordingId} pid={spawnedPid} - handing the vessel over");
            if (index >= 0)
                ArmFarWatchEndSpawnSwitch(index, committed[index]);
            if (skipCameraRestore && ExitWatchModeOverrideForTesting == null)
                host.ExitWatchModePreservingLineage(true, WatchEndWarp.ReasonGhostSpawned);
            else
                ExitWatchModeForHandoff(WatchEndWarp.ReasonGhostSpawned);
            NotifyWatchedGhostSpawned(spawnedPid);
            if (index < 0)
                return;
            if (DestroyGhostOverrideForTesting != null)
                DestroyGhostOverrideForTesting(index, "end spawn countdown");
            else
                engine.DestroyGhost(index, committed[index], default(TrajectoryPlaybackFlags), reason: "end spawn countdown");
        }

        private void StartEndCountdown(string reason, int index, string recordingId, uint spawnedPid)
        {
            if (StartEndCountdownOverrideForTesting != null)
                StartEndCountdownOverrideForTesting(reason, index, recordingId, spawnedPid);
            else
                host.StartEndCountdownFromPolicy(reason, index, recordingId, spawnedPid);
        }

        /// <summary>
        /// The countdown runs at 1x: a watched end with no spawn drops warp first (the end spawn
        /// dropped it before its spawn). One Info line when a drop was needed.
        /// </summary>
        internal void DropWarpForEndCountdown(int index, string vesselName, string recordingId)
        {
            bool warp = IsWarpActiveOverrideForTesting != null
                ? IsWarpActiveOverrideForTesting()
                : IsAnyWarpActiveFromGlobalsCore();
            if (!warp)
                return;
            FarWatchWarpSnapshot from = DropWarpForWatchedEndSpawnOverrideForTesting != null
                ? DropWarpForWatchedEndSpawnOverrideForTesting()
                : DropWarpTo1xCore();
            CultureInfo ic = CultureInfo.InvariantCulture;
            ParsekLog.Info("Policy", string.Format(ic,
                "Watch end countdown: time warp dropped to 1x: #{0} \"{1}\" id={2} fromRate={3} fromIndex={4} {5}",
                index.ToString(ic), vesselName, recordingId, from.Rate.ToString("0.##", ic),
                from.RateIndex.ToString(ic), FarWatchWarpCarry.ModeToken(from.Physics)));
        }

        /// <summary>
        /// Stock's own 1x, as the watch-end 1x writes it (<c>TimeWarp.SetRate(0, true, false)</c>,
        /// instant, so the warp reads over in this frame, as at the frame the warp-end flush runs).
        /// The watch-end 1x after the hand-off still sets stock's rails mode.
        /// </summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static FarWatchWarpSnapshot DropWarpTo1xCore()
        {
            TimeWarp tw = TimeWarp.fetch;
            if (tw == null)
                return new FarWatchWarpSnapshot();
            FarWatchWarpSnapshot from = FarWatchWarpCarry.Capture(tw.current_rate_index,
                tw.Mode == TimeWarp.Modes.LOW, tw.warpRates, tw.physicsWarpRates);
            try
            {
                TimeWarp.SetRate(0, true, false);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("Policy", "Watched ghost end spawn: time warp SetRate(0) threw " +
                    ex.GetType().Name + ": " + ex.Message);
            }
            return from;
        }
    }
}
