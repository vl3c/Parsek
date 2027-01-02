using System;
using System.Collections.Generic;

namespace Parsek
{
    internal static partial class RecordingOptimizer
    {
        /// <summary>
        /// Who is recorded beside whom, for the boring-tail trim. A kerbal on a ship's hull or ladder,
        /// or a ship that has just left a station, is recorded as an offset from that ship (a Relative
        /// track section naming its recording). Cutting the ship's quiet end before the last such moment
        /// would take the ship away from under them on every replay, so the trim reads this first.
        /// Only recordings of one flight count, never debris, and never a superseded recording
        /// (it is not played). A landed ship is nobody's anchor (recorder design 10): the real one stands
        /// where the replayed one stood.
        /// </summary>
        internal sealed class RecordedBeside
        {
            private readonly IReadOnlyList<Recording> recordings;
            private readonly Dictionary<string, Recording> byId =
                new Dictionary<string, Recording>(StringComparer.Ordinal);
            // The ship (its chain of recordings) -> the rows recorded as an offset from it.
            private readonly Dictionary<string, List<int>> beside =
                new Dictionary<string, List<int>>(StringComparer.Ordinal);

            internal RecordedBeside(
                IReadOnlyList<Recording> recordings, IReadOnlyList<RecordingSupersedeRelation> supersedes)
            {
                this.recordings = recordings;
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec != null && !string.IsNullOrEmpty(rec.RecordingId))
                        byId[rec.RecordingId] = rec;
                }
                for (int i = 0; i < recordings.Count; i++)
                {
                    Recording rec = recordings[i];
                    if (rec == null || rec.IsDebris || rec.TrackSections == null
                        || IsSupersededForOptimizer(rec, supersedes))
                        continue;
                    for (int s = 0; s < rec.TrackSections.Count; s++)
                    {
                        string ship = AnchorLine(rec, rec.TrackSections[s]);
                        if (ship == null)
                            continue;
                        if (!beside.TryGetValue(ship, out List<int> rows))
                            beside[ship] = rows = new List<int>();
                        if (rows.Count == 0 || rows[rows.Count - 1] != i)
                            rows.Add(i);
                    }
                }
            }

            /// <summary>
            /// The list positions in the order the trim takes them: whoever is recorded beside a ship
            /// before the ship, so that their own quiet end, cut first, holds nothing.
            /// </summary>
            internal List<int> TrimOrder()
            {
                var order = new List<int>(recordings.Count);
                var seen = new bool[recordings.Count];
                for (int i = 0; i < recordings.Count; i++)
                    AddAfterCompanions(i, seen, order);
                return order;
            }

            private void AddAfterCompanions(int index, bool[] seen, List<int> order)
            {
                if (seen[index])
                    return;
                seen[index] = true;
                Recording rec = recordings[index];
                if (rec != null && beside.TryGetValue(Line(rec), out List<int> rows))
                {
                    for (int i = 0; i < rows.Count; i++)
                        AddAfterCompanions(rows[i], seen, order);
                }
                order.Add(index);
            }

            /// <summary>
            /// The last moment another recording of the flight is kept against this ship, and that
            /// recording; NaN and null when none is. Read from the recordings as they are now, after
            /// the trims made so far.
            /// </summary>
            internal double LastUT(Recording ship, out Recording companion)
            {
                companion = null;
                double lastUT = double.NaN;
                if (ship == null || !beside.TryGetValue(Line(ship), out List<int> rows))
                    return lastUT;
                string line = Line(ship);
                for (int i = 0; i < rows.Count; i++)
                {
                    Recording rec = recordings[rows[i]];
                    for (int s = rec.TrackSections.Count - 1; s >= 0; s--)
                    {
                        if (!string.Equals(AnchorLine(rec, rec.TrackSections[s]), line, StringComparison.Ordinal))
                            continue;
                        double endUT = Math.Min(rec.TrackSections[s].endUT, rec.EndUT);
                        if (double.IsNaN(lastUT) || endUT > lastUT)
                        {
                            lastUT = endUT;
                            companion = rec;
                        }
                    }
                }
                return lastUT;
            }

            private string AnchorLine(Recording rec, TrackSection section)
            {
                if (section.referenceFrame != ReferenceFrame.Relative
                    || string.IsNullOrEmpty(section.anchorRecordingId)
                    || !byId.TryGetValue(section.anchorRecordingId, out Recording anchor)
                    || !string.Equals(anchor.TreeId, rec.TreeId, StringComparison.Ordinal))
                    return null;
                string line = Line(anchor);
                return string.Equals(line, Line(rec), StringComparison.Ordinal) ? null : line;
            }

            // A split gives the later half of a ship's recording another id, and a section goes on naming
            // the first half: the resolver follows the chain (RelativeAnchorResolver,
            // TryFindSameChainContinuationRecording), and so does this.
            private static string Line(Recording rec)
            {
                return string.IsNullOrEmpty(rec.ChainId) || rec.ChainIndex < 0
                    ? "recording|" + rec.RecordingId
                    : "chain|" + rec.TreeId + "|" + rec.ChainId + "|"
                        + rec.ChainBranch.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        /// <summary>The first sample at or after <paramref name="ut"/>, so that a ship ends no sample
        /// before whoever is beside it; the recording's end when there is none.</summary>
        internal static double FirstPointUTAtOrAfter(Recording rec, double ut)
        {
            for (int i = 0; i < rec.Points.Count; i++)
            {
                if (rec.Points[i].ut >= ut)
                    return rec.Points[i].ut;
            }
            return rec.EndUT;
        }
    }
}
