using System;
using System.Globalization;
using System.Runtime.CompilerServices;
using UnityEngine;

namespace Parsek
{
    // One committed recording that throws at the Space Center stays alone (todo PAT-6): Update's
    // loop catches the throw of that recording's turn (UpdateKscRecordingPlayback), hides its ghost,
    // logs it and pauses it with the rule the flight engine and the Tracking Station use
    // (PlaybackEntryFailurePause); the later recordings still get their frame and their
    // end-of-flight spawn. A build that makes no ghost at all (todo PAT-4) is remembered by
    // recording id until the committed list changes or the scene reloads.
    //
    // A retry never repeats a step the failed turn took: the end spawn latch (kscSpawnAttempted)
    // is set before the spawn, the loop first-run latch before its spawn, and the explosion latch
    // (GhostPlaybackState.explosionFired) before the explosion plays.
    public partial class ParsekKSC
    {
        // Recordings whose turn threw, keyed by recording id (a committed-list shift cannot move it).
        private readonly PlaybackEntryFailurePause kscFailurePause = PlaybackEntryFailurePause.ForSceneLoop();

        // Recordings whose ghost build made no ghost, keyed by recording id, until the committed
        // list changes; a new scene builds a new ParsekKSC and forgets them.
        private readonly PlaybackEntryFailurePause kscGhostBuildFailures = new PlaybackEntryFailurePause();

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadKscFailureRealtime()
        {
            return Time.realtimeSinceStartup;
        }

        private bool IsKscRecordingPaused(Recording rec)
        {
            return kscFailurePause.IsPaused(
                PlaybackEntryFailurePause.ResolveKey(rec?.RecordingId, null),
                ReadKscFailureRealtime(), RecordingStore.StateVersion);
        }

        private void NoteKscRecordingWorked(int index, Recording rec)
        {
            string key = PlaybackEntryFailurePause.ResolveKey(rec?.RecordingId, null);
            if (kscFailurePause.RecordSuccess(key, out int failures))
                ParsekLog.Info("KSCGhost",
                    "Space Center playback of a recording works again after it threw: #"
                    + index.ToString(CultureInfo.InvariantCulture) + " id=" + (key ?? "(none)")
                    + " vessel='" + (rec?.VesselName ?? "?") + "' failures="
                    + failures.ToString(CultureInfo.InvariantCulture));
        }

        /// <summary>The catch of one recording's turn: pause, hide its ghosts, log. Never throws.</summary>
        private void ContainKscRecordingFailure(int index, Recording rec, Exception ex)
        {
            string key = null;
            try
            {
                key = PlaybackEntryFailurePause.ResolveKey(rec?.RecordingId, null);
                int failures = kscFailurePause.RecordFailure(
                    key, ReadKscFailureRealtime(), RecordingStore.StateVersion);
                string cleanup = HideKscGhostsOfFailedRecording(index);
                PlaybackEntryFailurePause.LogFailure("KSCGhost", "space-center", index, key, rec?.VesselName, ex,
                    failures, cleanup, PlaybackEntryFailurePause.PauseSeconds);
            }
            catch (Exception inner)
            {
                ParsekLog.Error("KSCGhost",
                    "Containing a failed Space Center recording threw too: #" + index.ToString(CultureInfo.InvariantCulture)
                    + " id=" + (key ?? "(none)") + " first="
                    + (ex != null ? ex.GetType().Name + ": " + ex.Message : "(null)")
                    + " then=" + inner.GetType().Name + ": " + inner.Message);
            }
        }

        /// <summary>
        /// Hides the primary and overlap ghosts of a recording whose turn threw, so nothing hangs
        /// frozen while it is paused; its states are kept (the next working turn shows them again).
        /// </summary>
        private string HideKscGhostsOfFailedRecording(int index)
        {
            int hidden = 0;
            if (kscGhosts.TryGetValue(index, out GhostPlaybackState state)
                && state != null && state.ghost != null && state.ghost.activeSelf)
            {
                state.ghost.SetActive(false);
                hidden++;
            }
            if (kscOverlapGhosts.TryGetValue(index, out var overlaps) && overlaps != null)
            {
                for (int k = 0; k < overlaps.Count; k++)
                {
                    GhostPlaybackState copy = overlaps[k];
                    if (copy != null && copy.ghost != null && copy.ghost.activeSelf)
                    {
                        copy.ghost.SetActive(false);
                        hidden++;
                    }
                }
            }
            return hidden > 0 ? "ghosts-hidden=" + hidden.ToString(CultureInfo.InvariantCulture) : "none";
        }

        /// <summary>The one summary line of a pass that contained or skipped failed recordings.</summary>
        private void LogKscPassFailures(int failed, int paused, double currentUT)
        {
            if (failed == 0 && paused == 0)
                return;
            ParsekLog.VerboseRateLimited("KSCGhost", "ksc-pass-failures",
                "Space Center playback pass with failed recordings: failedThisFrame="
                + failed.ToString(CultureInfo.InvariantCulture)
                + " paused=" + paused.ToString(CultureInfo.InvariantCulture)
                + " remembered=" + kscFailurePause.Count.ToString(CultureInfo.InvariantCulture)
                + " ut=" + currentUT.ToString("F1", CultureInfo.InvariantCulture), 5.0);
        }

        /// <summary>
        /// Pure: the recording's ghost build made no ghost under this committed-list version, so the
        /// Space Center does not build it again (todo PAT-4).
        /// </summary>
        internal static bool ShouldSkipKscGhostBuild(
            PlaybackEntryFailurePause buildFailures, string recordingId, int stateVersion)
        {
            if (buildFailures == null || buildFailures.Count == 0)
                return false;
            return buildFailures.IsPaused(
                PlaybackEntryFailurePause.ResolveKey(recordingId, null), 0.0, stateVersion);
        }

        /// <summary>
        /// Remembers a build that made no ghost (every part missing, e.g. a removed part mod) until
        /// the committed list changes, and logs it once. A recording with no id is not remembered.
        /// </summary>
        internal static void RememberFailedKscGhostBuild(
            PlaybackEntryFailurePause buildFailures, int index, Recording rec, int stateVersion)
        {
            string key = PlaybackEntryFailurePause.ResolveKey(rec?.RecordingId, null);
            int failures = buildFailures != null
                ? buildFailures.RecordFailure(key, 0.0, stateVersion, double.PositiveInfinity)
                : 0;
            ParsekLog.Info("KSCGhost",
                "Ghost #" + index.ToString(CultureInfo.InvariantCulture) + " \"" + (rec?.VesselName ?? "?")
                + "\" id=" + (key ?? "(none)") + ": its build made no ghost (no part of it could be built, "
                + "a removed part mod?); "
                + (key != null
                    ? "not built again until the committed list changes or the scene reloads"
                    : "no recording id, so it is tried again next frame")
                + "; its end-of-flight vessel spawn is not affected (builds="
                + failures.ToString(CultureInfo.InvariantCulture) + ")");
        }

        /// <summary>A root built by SpawnKscGhost whose state was never made: destroyed with the throw.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void DestroyOrphanedKscGhostRoot(GameObject ghost, int index, Recording rec)
        {
            if (ghost == null)
                return;
            UnityEngine.Object.Destroy(ghost);
            ParsekLog.Warn("KSCGhost",
                "Ghost #" + index.ToString(CultureInfo.InvariantCulture) + " \"" + (rec?.VesselName ?? "?")
                + "\" id=" + (rec?.RecordingId ?? "(none)")
                + ": setting up its built ghost threw, the built root was destroyed so it is not left in the scene");
        }
    }
}
