using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>One stretch of a flight a kerbal spends on one playback row, from <see cref="FromUT"/>
    /// up to but not at <see cref="ToUT"/> (recording time).</summary>
    internal struct KerbalStay
    {
        internal int Row;
        internal double FromUT;
        internal double ToUT;
        /// <summary>He is outside, on the row that is his own EVA.</summary>
        internal bool Outside;
        /// <summary>Known from the recorded seats or his own EVA, not only from the ship as it started.</summary>
        internal bool Certain;
        /// <summary>When the flight last said so: the row's start, a recorded seating, or for a later piece of a
        /// cut row what its first piece had to say.</summary>
        internal double SeenUT;

        internal bool Holds(double ut) => ut >= FromUT && ut < ToUT;
    }

    /// <summary>
    /// Where a kerbal is in a recorded flight, moment by moment: in a cabin, in an outside seat or on
    /// EVA (docs/dev/design-far-watch.md 7.12). Pure: read from the EVA rows, the recorded seats and the
    /// snapshots of the flight's rows. Kerbals go by their own names (<see cref="CrewOwnNames"/>): a kerbal
    /// and the stand-in who holds his place can both be on the flight.
    /// </summary>
    internal sealed class WatchKerbalItinerary
    {
        // Two pieces of one cut row meet within this.
        private const double CutSeamSeconds = 1.0;

        // How a row ended for him, for the piece that goes on from it.
        private struct RowEnd
        {
            internal double EndUT;
            internal string Guid;
            // The snapshot has him. A cut gives the later piece a copy of it.
            internal bool InSnapshot;
            // SeenUT of the stay that lasts to the row's end, NaN when he was not on it by then.
            internal double SeenUT;
        }

        private readonly Dictionary<string, RowEnd> rowEnds = new Dictionary<string, RowEnd>(StringComparer.Ordinal);
        private readonly List<KerbalStay> stays = new List<KerbalStay>();

        internal string Kerbal { get; private set; }
        internal IReadOnlyList<KerbalStay> Stays => stays;

        /// <summary>
        /// The kerbal's stays on the rows of <paramref name="treeId"/>'s flight. <paramref name="ship"/> is the
        /// number of the looped ship they are read for (<see cref="ShipRowId"/>), 0 for the flight's own rows.
        /// A row a Re-Fly replaced (<paramref name="replaced"/>) is left out: it does not play.
        /// </summary>
        internal static WatchKerbalItinerary Read(string kerbal, string treeId, int ship, IReadOnlyList<Recording> rows,
            Func<int, bool> replaced, Func<string, string> partNameOf)
        {
            var itinerary = new WatchKerbalItinerary { Kerbal = kerbal };
            if (string.IsNullOrEmpty(kerbal) || string.IsNullOrEmpty(treeId) || rows == null) return itinerary;
            var flight = new List<int>();
            for (int i = 0; i < rows.Count; i++)
            {
                Recording rec = rows[i];
                if (rec != null && !rec.IsDebris && string.Equals(rec.TreeId, treeId, StringComparison.Ordinal)
                    && ShipRowId.ShipOf(rec.RecordingId) == ship)
                    flight.Add(i);
            }
            // A piece of a cut row comes after the one it goes on from.
            flight.Sort((a, b) =>
            {
                int order = rows[a].Flown.StartUT.CompareTo(rows[b].Flown.StartUT);
                if (order == 0) order = rows[a].Flown.ChainIndex.CompareTo(rows[b].Flown.ChainIndex);
                return order != 0 ? order : a.CompareTo(b);
            });
            foreach (int i in flight)
            {
                int before = itinerary.stays.Count;
                itinerary.AddStaysOn(i, rows[i].Flown, partNameOf);
                if (itinerary.stays.Count > before && ship == 0 && replaced(i))
                    itinerary.stays.RemoveRange(before, itinerary.stays.Count - before);
            }
            itinerary.EndStaysHeLeft();
            return itinerary;
        }

        /// <summary>Where he is at <paramref name="ut"/>: where the flight saw him last. Of two rows that saw him
        /// at the same moment the certain one counts, then the one that started last.</summary>
        internal bool TryAt(double ut, out KerbalStay stay)
        {
            stay = default(KerbalStay);
            bool found = false;
            for (int i = 0; i < stays.Count; i++)
                if (stays[i].Holds(ut) && (!found || ComesBefore(stays[i], stay)))
                {
                    stay = stays[i];
                    found = true;
                }
            return found;
        }

        /// <summary>His first stay that starts after <paramref name="ut"/>, at most <paramref name="withinSeconds"/> later.</summary>
        internal bool TryNext(double ut, double withinSeconds, out KerbalStay stay)
        {
            stay = default(KerbalStay);
            bool found = false;
            for (int i = 0; i < stays.Count; i++)
            {
                if (!(stays[i].FromUT > ut) || stays[i].FromUT > ut + withinSeconds) continue;
                if (found && (stays[i].FromUT > stay.FromUT
                        || (stays[i].FromUT == stay.FromUT && !ComesBefore(stays[i], stay))))
                    continue;
                stay = stays[i];
                found = true;
            }
            return found;
        }

        private static bool ComesBefore(KerbalStay a, KerbalStay b)
            => a.SeenUT != b.SeenUT ? a.SeenUT > b.SeenUT
                : a.Certain != b.Certain ? a.Certain : a.FromUT > b.FromUT;

        // He is in one place at a time: a ship that flies on past the separation that took him away has nothing
        // of its own that says he left, so its stay ends where a later sighting puts him elsewhere.
        private void EndStaysHeLeft()
        {
            var seen = stays.ToArray();
            stays.Clear();
            foreach (KerbalStay stay in seen)
            {
                KerbalStay kept = stay;
                for (int i = 0; i < seen.Length; i++)
                    if (seen[i].SeenUT > stay.SeenUT && seen[i].FromUT < kept.ToUT)
                        kept.ToUT = seen[i].FromUT;
                if (kept.ToUT > kept.FromUT) stays.Add(kept);
            }
        }

        private void AddStaysOn(int row, Recording flown, Func<string, string> partNameOf)
        {
            double start = flown.StartUT, end = flown.EndUT;
            ConfigNode snapshot = flown.GhostVisualSnapshot ?? flown.VesselSnapshot;
            List<CrewSeating> seatings = CrewOwnNames.Seatings(flown.CrewSeatings, flown.GhostVisualSnapshot, flown.VesselSnapshot);
            int opening = CrewSeatingList.FirstReadable(seatings);
            ReadSnapshot(snapshot, opening >= 0 ? seatings[opening] : null, partNameOf, out bool aboard, out bool outsidePart, out string onlyKerbal);
            bool eva = !string.IsNullOrEmpty(flown.EvaCrewName);
            // A flight from before the snapshots kept the stand-ins can have his own name only here, where no
            // other row uses it.
            if (eva) aboard = string.Equals(onlyKerbal ?? flown.EvaCrewName, Kerbal, StringComparison.Ordinal);

            // The later piece of a cut row opens with copies, which are as old as what they were copied from.
            double openingSeen = start;
            bool openingIsCopy = TryGetRowEndBefore(flown, start, out RowEnd earlier) && (earlier.InSnapshot || !aboard);
            if (openingIsCopy) openingSeen = earlier.SeenUT;
            bool startsWithHim = aboard && !double.IsNaN(openingSeen);

            int before = stays.Count;
            // In an outside seat he is a part of the ship, which the recorded seats leave out.
            int first = eva || outsidePart ? -1 : opening;
            // Before the first entry the ship is as it started (GhostCabinRules.SeatingAt).
            if (startsWithHim)
                Add(row, start, first >= 0 ? Math.Min(end, seatings[first].UT) : end, outside: eva,
                    certain: eva || outsidePart, seenUT: openingSeen);
            for (int i = first; i >= 0;)
            {
                int next = NextReadable(seatings, i);
                if (Seats(seatings[i], Kerbal))
                    Add(row, Math.Max(start, seatings[i].UT), next >= 0 ? Math.Min(end, seatings[next].UT) : end,
                        outside: false, certain: true, seenUT: openingIsCopy && seatings[i].UT <= start && !double.IsNaN(openingSeen)
                            ? openingSeen : seatings[i].UT);
                i = next;
            }

            string key = PieceKey(flown, flown.ChainIndex);
            if (key == null) return;
            bool toTheEnd = stays.Count > before && stays[stays.Count - 1].ToUT >= end;
            rowEnds[key] = new RowEnd
            {
                EndUT = end, Guid = flown.RecordedVesselGuid, InSnapshot = aboard,
                SeenUT = toTheEnd ? stays[stays.Count - 1].SeenUT : double.NaN
            };
        }

        // The piece this row was cut from: the one before it in its chain, of the same ship, ending where it starts.
        // A row that a separation, a dock or a board started has its own snapshot of that moment.
        private bool TryGetRowEndBefore(Recording flown, double start, out RowEnd earlier)
        {
            earlier = default(RowEnd);
            string key = string.IsNullOrEmpty(flown.ParentBranchPointId) ? PieceKey(flown, flown.ChainIndex - 1) : null;
            return key != null && rowEnds.TryGetValue(key, out earlier)
                && string.Equals(earlier.Guid, flown.RecordedVesselGuid, StringComparison.OrdinalIgnoreCase)
                && Math.Abs(start - earlier.EndUT) <= CutSeamSeconds;
        }

        private static string PieceKey(Recording flown, int index)
            => string.IsNullOrEmpty(flown.ChainId) || index < 0 ? null
                : string.Concat(flown.ChainId, "|", flown.ChainBranch.ToString(CultureInfo.InvariantCulture), "|",
                    index.ToString(CultureInfo.InvariantCulture));

        private void Add(int row, double from, double to, bool outside, bool certain, double seenUT)
        {
            if (!(to > from)) return;
            stays.Add(new KerbalStay { Row = row, FromUT = from, ToUT = to, Outside = outside, Certain = certain, SeenUT = seenUT });
        }

        private static int NextReadable(List<CrewSeating> seatings, int after)
        {
            for (int i = after + 1; i < seatings.Count; i++)
                if (seatings[i] != null && !seatings[i].IsRaw)
                    return i;
            return -1;
        }

        private static bool Seats(CrewSeating seating, string kerbal)
        {
            for (int i = 0; i < seating.Seats.Count; i++)
                if (string.Equals(seating.Seats[i].Kerbal, kerbal, StringComparison.Ordinal))
                    return true;
            return false;
        }

        // Whether he is on the ship as it started, as a kerbal part of his own (an outside seat) or not;
        // and the kerbal of a snapshot that has a single one.
        private void ReadSnapshot(ConfigNode snapshot, CrewSeating opening, Func<string, string> partNameOf,
            out bool aboard, out bool outsidePart, out string onlyKerbal)
        {
            aboard = outsidePart = false;
            onlyKerbal = null;
            int kerbals = 0;
            ConfigNode[] parts = snapshot != null ? snapshot.GetNodes("PART") : new ConfigNode[0];
            Func<ConfigNode, string[]> crewOf = CrewOwnNames.OfSnapshot(snapshot, opening);
            for (int i = 0; i < parts.Length; i++)
                foreach (string kerbal in crewOf(parts[i]))
                {
                    if (string.IsNullOrEmpty(kerbal)) continue;
                    onlyKerbal = ++kerbals == 1 ? kerbal : null;
                    if (!string.Equals(kerbal, Kerbal, StringComparison.Ordinal)) continue;
                    aboard = true;
                    if (GhostKerbalHead.IsKerbalPart(partNameOf(parts[i].GetValue("name") ?? parts[i].GetValue("part"))))
                        outsidePart = true;
                }
        }
    }
}
