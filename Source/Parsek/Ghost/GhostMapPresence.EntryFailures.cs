using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // One committed recording that throws while the Tracking Station creates, refreshes, removes or
    // hands over its map ghost stays alone (todo PAT-3): the startup create and every per-recording
    // loop of the lifecycle tick (end spawns, refresh, overlap copies, create) catch the throw of
    // that recording, log it, and pause it with the same rule the flight engine and the Space
    // Center use (PlaybackEntryFailurePause), so the other recordings still get their turn. The
    // overlap sweep is shared with the flight map, so its guard and pause hold there too.
    //
    // A recording is forgotten only by the last loop that has a turn for it (the create loop, or
    // the overlap sweep for a recording it drives): an earlier pass that works would otherwise
    // drop the failure count of a later one that throws on every retry.
    internal static partial class GhostMapPresence
    {
        // Keyed by recording id, so a committed-list shift cannot move a pause.
        private static readonly PlaybackEntryFailurePause trackingStationFailurePause =
            new PlaybackEntryFailurePause();

        /// <summary>Test seam for the real-time clock the Tracking Station failure pause reads.</summary>
        internal static Func<double> RealtimeNowForTesting;

        /// <summary>Recordings the Tracking Station remembers as failed (tests).</summary>
        internal static int TrackingStationFailedRecordingCountForTesting => trackingStationFailurePause.Count;

        /// <summary>The recording at <paramref name="index"/>, or null when there is none.</summary>
        private static Recording CommittedRecordingAt(IReadOnlyList<Recording> committed, int index)
        {
            return committed != null && index >= 0 && index < committed.Count ? committed[index] : null;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadFailurePauseRealtime()
        {
            Func<double> clock = RealtimeNowForTesting;
            return clock != null ? clock() : ReadUnityRealtimeCore();
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static double ReadUnityRealtimeCore()
        {
            return UnityEngine.Time.realtimeSinceStartup;
        }

        private static bool IsTrackingStationRecordingPaused(Recording rec)
        {
            if (trackingStationFailurePause.Count == 0)
                return false;
            return trackingStationFailurePause.IsPaused(
                PlaybackEntryFailurePause.ResolveKey(rec?.RecordingId, null),
                ReadFailurePauseRealtime(), RecordingStore.StateVersion);
        }

        private static void NoteTrackingStationRecordingWorked(int index, Recording rec)
        {
            if (trackingStationFailurePause.Count == 0)
                return;
            string key = PlaybackEntryFailurePause.ResolveKey(rec?.RecordingId, null);
            if (trackingStationFailurePause.RecordSuccess(key, out int failures))
                ParsekLog.Info(Tag, string.Format(ic,
                    "Map ghost of a recording works again after it threw: #{0} id={1} vessel='{2}' failures={3}",
                    index, key ?? "(none)", rec?.VesselName ?? "?", failures));
        }

        /// <summary>The catch of one recording's turn in a map ghost pass. Never throws.</summary>
        private static void ContainTrackingStationRecordingFailure(string pass, int index, Recording rec, Exception ex)
        {
            string key = null;
            try
            {
                key = PlaybackEntryFailurePause.ResolveKey(rec?.RecordingId, null);
                int failures = trackingStationFailurePause.RecordFailure(
                    key, ReadFailurePauseRealtime(), RecordingStore.StateVersion);
                PlaybackEntryFailurePause.LogFailure(Tag, pass, index, key, rec?.VesselName, ex, failures,
                    null, PlaybackEntryFailurePause.PauseSeconds);
            }
            catch (Exception inner)
            {
                ParsekLog.Error(Tag,
                    "Containing a failed map ghost recording threw too: pass=" + pass + " #" + index
                    + " id=" + (key ?? "(none)") + " first="
                    + (ex != null ? ex.GetType().Name + ": " + ex.Message : "(null)")
                    + " then=" + inner.GetType().Name + ": " + inner.Message);
            }
        }

        /// <summary>The one summary line of a pass that contained or skipped failed recordings.</summary>
        private static void LogTrackingStationPassFailures(string pass, int failed, int paused)
        {
            if (failed == 0 && paused == 0)
                return;
            string line = string.Format(ic,
                "{0}: recordings that threw this pass={1} paused={2} remembered={3}; the others were processed",
                pass, failed, paused, trackingStationFailurePause.Count);
            if (failed > 0)
                ParsekLog.WarnRateLimited(Tag, "ts-pass-failures-" + pass, line, 30.0);
            else
                ParsekLog.VerboseRateLimited(Tag, "ts-pass-failures-" + pass, line, 30.0);
        }

        private static void ResetTrackingStationFailurePauseForTesting()
        {
            trackingStationFailurePause.Clear();
            RealtimeNowForTesting = null;
        }
    }
}
