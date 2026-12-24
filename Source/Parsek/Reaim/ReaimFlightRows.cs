using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    /// <summary>
    /// The recordings that share one flight round the common ancestor (todo LOOP-CUT-TRANSFER-NEVER-AIMED): a ship that
    /// stopped in an orbit round the Sun on its way is recorded in a row per stay. A window is built from the whole
    /// flight for every one of them, so all of them read one answer, and each draws the part of it that it holds.
    /// Null on a plan whose flight is in one recording. Immutable.
    /// </summary>
    internal sealed class ReaimFlightRows
    {
        private struct Row
        {
            public string Id;
            public double StartUT, EndUT;
        }

        private readonly List<Row> rows = new List<Row>();

        /// <summary>The flight's orbits across the cuts, in recorded order.</summary>
        internal IReadOnlyList<OrbitSegment> Segments { get; }

        /// <summary><paramref name="recordings"/>, in flight order, share the flight <paramref name="segments"/>.
        /// </summary>
        internal ReaimFlightRows(IReadOnlyList<OrbitSegment> segments, IReadOnlyList<Recording> recordings)
        {
            Segments = segments;
            double flightEnd = segments[segments.Count - 1].startUT;
            foreach (Recording r in recordings)
                rows.Add(new Row
                {
                    Id = r.RecordingId, StartUT = r.StartUT,
                    // A window may arrive later than the recording did, so the row that ends the flight has no last instant.
                    EndUT = r.EndUT > flightEnd ? double.PositiveInfinity : r.EndUT,
                });
        }

        internal bool Holds(string recordingId) => IndexOf(recordingId) >= 0;

        // Asked for every member of a unit on every frame, so nothing is allocated here.
        private int IndexOf(string recordingId)
        {
            for (int i = 0; i < rows.Count; i++)
                if (string.Equals(rows[i].Id, recordingId, StringComparison.Ordinal))
                    return i;
            return -1;
        }

        /// <summary>What a window of <paramref name="memberId"/> is built from: the whole flight for a row of it,
        /// <paramref name="own"/> for every other member, and with no shared flight. Pure.</summary>
        internal static IReadOnlyList<OrbitSegment> BuiltFrom(
            ReaimFlightRows flight, string memberId, IReadOnlyList<OrbitSegment> own)
            => flight != null && flight.Holds(memberId) ? flight.Segments : own;

        /// <summary>The part of a window's <paramref name="built"/> orbits that <paramref name="memberId"/> draws; the
        /// list itself for a member that is no row of a shared flight. Pure.</summary>
        internal static List<OrbitSegment> PartOf(ReaimFlightRows flight, string memberId, List<OrbitSegment> built)
        {
            if (built == null || flight == null || !flight.Holds(memberId))
                return built;
            Row row = flight.rows[flight.IndexOf(memberId)];
            var part = new List<OrbitSegment>();
            foreach (OrbitSegment s in built)
            {
                OrbitSegment cut = s;
                cut.startUT = Math.Max(s.startUT, row.StartUT);
                cut.endUT = Math.Min(s.endUT, row.EndUT);
                if (cut.endUT > cut.startUT)
                    part.Add(cut);
            }
            return part.Count > 0 ? part : null;
        }

        /// <summary>Calls back once per row with its id and its bounds, for the window digest: which part of the flight each draws. Pure.</summary>
        internal void ForEachBound(Action<string, double, double> visit)
        {
            foreach (Row r in rows)
                visit(r.Id, r.StartUT, r.EndUT);
        }
    }
}
