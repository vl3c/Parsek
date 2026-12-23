using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// The read side of a trajectory point older than the one before it (#419-class): a file
    /// that holds one loses it when it is read. The file is never rewritten for it, so the
    /// repair comes back on every load: each recording logs one Verbose line and the load one
    /// Info line. The recorder side is <c>FlightRecorder.AppendPointsInTimeOrder</c>.
    /// </summary>
    internal static class BackwardPointRepair
    {
        private const string Tag = "RecordingStore";

        /// <summary>More dropped points than this in one recording is no longer one stale sample
        /// at a seam, so that recording warns by itself.</summary>
        internal const int QuietDropsPerRecording = 3;

        // Recording id -> points dropped by the reads since the last load summary. A retried or
        // repeated read of one file counts once.
        private static readonly Dictionary<string, int> droppedByRecording = new Dictionary<string, int>();

        /// <summary>Notes and logs the points one read of one recording's file dropped
        /// (<c>TrajectoryTextSidecarCodec.DropBackwardPointsAfterRead</c>).</summary>
        internal static void Note(string recordingId, string reader, int dropped)
        {
            droppedByRecording[recordingId ?? "(none)"] = dropped;
            string message = $"{reader}: recording={recordingId} dropped {dropped.ToString(CultureInfo.InvariantCulture)} " +
                "non-monotonic flat trajectory point(s) on load (#419-class)";
            if (dropped > QuietDropsPerRecording)
                ParsekLog.Warn(Tag, message);
            else
                ParsekLog.Verbose(Tag, message);
        }

        /// <summary>One line for all the reads since the last call; silent when none dropped a point.</summary>
        internal static void LogLoadSummary()
        {
            if (droppedByRecording.Count == 0)
                return;
            int points = 0;
            foreach (int dropped in droppedByRecording.Values)
                points += dropped;
            ParsekLog.Info(Tag,
                $"Load repair: dropped {points.ToString(CultureInfo.InvariantCulture)} non-monotonic flat trajectory point(s) " +
                $"in {droppedByRecording.Count.ToString(CultureInfo.InvariantCulture)} recording(s); the files keep them (#419-class)");
            droppedByRecording.Clear();
        }

        internal static void ResetForTesting()
        {
            droppedByRecording.Clear();
        }
    }
}
