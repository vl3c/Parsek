using System;
using System.Collections.Generic;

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

        internal bool Holds(double ut) => ut >= FromUT && ut < ToUT;
    }

    /// <summary>
    /// Where a kerbal is in a recorded flight, moment by moment: in a cabin, in an outside seat or on
    /// EVA (docs/dev/design-far-watch.md 7.12). Pure: read from the EVA rows, the recorded seats and the
    /// snapshots of the flight's rows. Kerbals go by the name the snapshots and the seats use, in which
    /// a stand-in carries the name of the kerbal whose place it holds.
    /// </summary>
    internal sealed class WatchKerbalItinerary
    {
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
            for (int i = 0; i < rows.Count; i++)
            {
                Recording rec = rows[i];
                if (rec == null || rec.IsDebris || !string.Equals(rec.TreeId, treeId, StringComparison.Ordinal)
                    || ShipRowId.ShipOf(rec.RecordingId) != ship)
                    continue;
                int before = itinerary.stays.Count;
                itinerary.AddStaysOn(i, rec, partNameOf);
                if (itinerary.stays.Count > before && ship == 0 && replaced(i))
                    itinerary.stays.RemoveRange(before, itinerary.stays.Count - before);
            }
            return itinerary;
        }

        /// <summary>Where he is at <paramref name="ut"/>. What is certain comes before a ship that only
        /// started with him aboard, then the row that started last.</summary>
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
            => a.Certain != b.Certain ? a.Certain : a.FromUT > b.FromUT;

        private void AddStaysOn(int row, Recording rec, Func<string, string> partNameOf)
        {
            Recording flown = rec.Flown;
            double start = flown.StartUT, end = flown.EndUT;
            ConfigNode snapshot = flown.GhostVisualSnapshot ?? flown.VesselSnapshot;
            ReadSnapshot(snapshot, partNameOf, out bool aboard, out bool outsidePart, out string onlyKerbal);
            if (!string.IsNullOrEmpty(flown.EvaCrewName))
            {
                // The snapshot names a stand-in's kerbal as the seats do; the EVA name can be the stand-in's own.
                if (string.Equals(onlyKerbal ?? flown.EvaCrewName, Kerbal, StringComparison.Ordinal))
                    Add(row, start, end, outside: true, certain: true);
                return;
            }
            // In an outside seat he is a part of the ship, which the recorded seats leave out.
            if (outsidePart)
            {
                Add(row, start, end, outside: false, certain: true);
                return;
            }
            List<CrewSeating> seatings = flown.CrewSeatings;
            int first = CrewSeatingList.FirstReadable(seatings);
            if (first < 0)
            {
                if (aboard) Add(row, start, end, outside: false, certain: false);
                return;
            }
            // Before the first entry the ship is as it started (GhostCabinRules.SeatingAt).
            if (aboard) Add(row, start, seatings[first].UT, outside: false, certain: false);
            for (int i = first; i >= 0;)
            {
                int next = NextReadable(seatings, i);
                if (Seats(seatings[i], Kerbal))
                    Add(row, Math.Max(start, seatings[i].UT), next >= 0 ? Math.Min(end, seatings[next].UT) : end,
                        outside: false, certain: true);
                i = next;
            }
        }

        private void Add(int row, double from, double to, bool outside, bool certain)
        {
            if (!(to > from)) return;
            stays.Add(new KerbalStay { Row = row, FromUT = from, ToUT = to, Outside = outside, Certain = certain });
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
        private void ReadSnapshot(ConfigNode snapshot, Func<string, string> partNameOf,
            out bool aboard, out bool outsidePart, out string onlyKerbal)
        {
            aboard = outsidePart = false;
            onlyKerbal = null;
            int kerbals = 0;
            ConfigNode[] parts = snapshot != null ? snapshot.GetNodes("PART") : new ConfigNode[0];
            for (int i = 0; i < parts.Length; i++)
                foreach (string kerbal in parts[i].GetValues("crew"))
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
