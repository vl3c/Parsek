using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The pause rule a playback loop applies to one recording whose turn threw (flight engine,
    /// Space Center, Tracking Station): the failing recording is skipped until a fixed real time
    /// has passed or the committed list changed (<c>RecordingStore.StateVersion</c>), then tried
    /// again; a turn that works again drops it. Keyed by recording id, never by committed index,
    /// so a removal or insertion earlier in the list cannot move a pause onto another recording.
    /// Pure: the caller passes the real-time clock and the state version. One instance per loop
    /// owner; it allocates only when a recording fails.
    /// </summary>
    internal sealed class PlaybackEntryFailurePause
    {
        /// <summary>Real seconds a failed recording waits before its next try.</summary>
        internal const double PauseSeconds = 10.0;

        /// <summary>Seconds between two logged repeats of one recording's failure.</summary>
        internal const double RepeatLogSeconds = 60.0;

        internal const string ArmedThrowMessage = "in-game test: this recording's playback throws";

        /// <summary>
        /// Fault injector: the playback turn of the recording with this id throws, in the flight
        /// engine and at the Space Center. Null always, except while the in-game category
        /// OneFailingRecording runs, which sets it and clears it in a finally. A cancelled run or
        /// a scene change abandons that finally, so the test runner's Cancel and
        /// <see cref="ForSceneLoop"/> clear it too.
        /// </summary>
        internal static string ThrowForRecordingIdForTesting;

        /// <summary>The pause of a loop that starts with its scene (flight engine, Space Center).</summary>
        internal static PlaybackEntryFailurePause ForSceneLoop()
        {
            ThrowForRecordingIdForTesting = null;
            return new PlaybackEntryFailurePause();
        }

        /// <summary>The first call of a recording's playback turn; a null check in normal play.</summary>
        internal static void ThrowIfArmedForTesting(string recordingId)
        {
            if (ThrowForRecordingIdForTesting != null
                && string.Equals(ThrowForRecordingIdForTesting, recordingId, StringComparison.Ordinal))
                throw new InvalidOperationException(ArmedThrowMessage);
        }

        private struct Entry
        {
            public double RetryAtRealtime;
            public int StateVersion;
            public int Failures;
        }

        private readonly Dictionary<string, Entry> entries =
            new Dictionary<string, Entry>(StringComparer.Ordinal);

        /// <summary>Recordings remembered as failed (paused or waiting for their retry to work).</summary>
        internal int Count => entries.Count;

        /// <summary>
        /// The key of a recording: its id, else the fallback id, else null (a recording with no id
        /// is never paused; its failure is still caught and logged).
        /// </summary>
        internal static string ResolveKey(string recordingId, string fallbackId)
        {
            if (!string.IsNullOrEmpty(recordingId))
                return recordingId;
            return string.IsNullOrEmpty(fallbackId) ? null : fallbackId;
        }

        /// <summary>
        /// True while <paramref name="recordingId"/> failed, its pause has not run out at
        /// <paramref name="nowRealtime"/> and the committed list is still at the version it failed
        /// under. No lookup when nothing failed.
        /// </summary>
        internal bool IsPaused(string recordingId, double nowRealtime, int stateVersion)
        {
            if (entries.Count == 0 || recordingId == null)
                return false;
            if (!entries.TryGetValue(recordingId, out Entry entry))
                return false;
            return entry.StateVersion == stateVersion && nowRealtime < entry.RetryAtRealtime;
        }

        /// <summary>
        /// Notes a failure at <paramref name="nowRealtime"/> under <paramref name="stateVersion"/>;
        /// the recording is paused for <paramref name="pauseSeconds"/> (positive infinity: until the
        /// committed list changes). Returns how many times it failed since it last worked (1 the
        /// first time), or 0 when it has no key.
        /// </summary>
        internal int RecordFailure(string recordingId, double nowRealtime, int stateVersion,
            double pauseSeconds = PauseSeconds)
        {
            if (recordingId == null)
                return 0;
            entries.TryGetValue(recordingId, out Entry entry);
            entry.Failures++;
            entry.StateVersion = stateVersion;
            entry.RetryAtRealtime = nowRealtime + pauseSeconds;
            entries[recordingId] = entry;
            return entry.Failures;
        }

        /// <summary>
        /// Notes a turn that worked: forgets the recording. Returns true (with its failure count)
        /// when it had failed before. No lookup when nothing failed.
        /// </summary>
        internal bool RecordSuccess(string recordingId, out int failures)
        {
            failures = 0;
            if (entries.Count == 0 || recordingId == null)
                return false;
            if (!entries.TryGetValue(recordingId, out Entry entry))
                return false;
            failures = entry.Failures;
            entries.Remove(recordingId);
            return true;
        }

        internal void Clear()
        {
            entries.Clear();
        }

        /// <summary>
        /// The Warn line of a caught failure: scene, index, recording id, vessel, the exception's
        /// type name and message, what was cleaned up and the retry rule. The first failure of a
        /// recording carries the whole stack trace. Pure.
        /// </summary>
        internal static string FormatFailure(string scene, int index, string recordingId, string vesselName,
            Exception ex, int failures, string cleanup, double pauseSeconds)
        {
            string type = ex != null ? ex.GetType().Name : "(null exception)";
            string message = ex == null || string.IsNullOrEmpty(ex.Message) ? "(no message)" : ex.Message;
            string retry = double.IsPositiveInfinity(pauseSeconds)
                ? "not tried again until the committed list changes or the scene reloads"
                : "paused " + pauseSeconds.ToString("F0", CultureInfo.InvariantCulture)
                    + "s real time or until the committed list changes, the other recordings go on";
            string line = "Playback of one recording threw, contained: scene=" + (scene ?? "?")
                + " #" + index.ToString(CultureInfo.InvariantCulture)
                + " id=" + (recordingId ?? "(none)")
                + " vessel='" + (vesselName ?? "?") + "' "
                + type + ": " + message
                + " failures=" + failures.ToString(CultureInfo.InvariantCulture)
                + (string.IsNullOrEmpty(cleanup) ? string.Empty : " cleanup=" + cleanup)
                + " - " + retry;
            if (failures <= 1 && ex != null && !string.IsNullOrEmpty(ex.StackTrace))
                line += "\n" + ex.StackTrace;
            return line;
        }

        /// <summary>
        /// Logs a caught failure: the first one of a recording at Warn with its stack trace, the
        /// repeats rate-limited per recording id (their type name and message kept). A recording
        /// with no id is never paused and has no count, so its lines are rate-limited per index.
        /// </summary>
        internal static void LogFailure(string subsystem, string scene, int index, string recordingId,
            string vesselName, Exception ex, int failures, string cleanup, double pauseSeconds)
        {
            string line = FormatFailure(scene, index, recordingId, vesselName, ex, failures, cleanup, pauseSeconds);
            if (failures == 1)
                ParsekLog.Warn(subsystem, line);
            else
                ParsekLog.WarnRateLimited(subsystem,
                    "entry-failed-" + (scene ?? "?") + "-" + (recordingId ?? index.ToString(CultureInfo.InvariantCulture)),
                    line, RepeatLogSeconds);
        }
    }
}
