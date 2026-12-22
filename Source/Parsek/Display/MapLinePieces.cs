using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One recording of a Mission Profile line, as the map walks the line: its id and
    /// its own UT span.</summary>
    internal struct MapLinePiece
    {
        public string RecordingId;
        public double StartUT;
        public double EndUT;
    }

    /// <summary>What a forward run is on its line at the head (design-map-lines-by-section.md 2.6).</summary>
    internal enum MapLineRunRole
    {
        /// <summary>No piece of the line holds the head, or the run's own pieces are behind it or
        /// overlap it: the run draws its own recordings only.</summary>
        OwnPiecesOnly = 0,
        /// <summary>One of the run's recordings is the piece the ghost is on: the run draws the
        /// line ahead, across branch points, to the group's end.</summary>
        HoldsHead,
        /// <summary>None of the run's recordings holds the head and some start after it, while
        /// another run's piece holds it: that run draws them, so this one draws nothing.</summary>
        NotReached,
    }

    /// <summary>
    /// The pieces of one line in flight order (2.6): a vessel's line runs over every recording it
    /// is cut into, chain pieces and branch points alike (an EVA out and back in, an undock, a
    /// staging). Pure and allocation-free. It names no recording type: the walks over the run's
    /// recordings are the polyline renderer's (<c>ResolveLineRunRole</c>, <c>AddLinePiecesAhead</c>).
    /// </summary>
    internal static class MapLinePieces
    {
        /// <summary>The largest hole (s) between two pieces of one line: a branch point leaves
        /// one or two physics frames. A longer hole is flown time this line does not hold (a
        /// docked leg shown on the partner's line), so nothing is drawn across it.</summary>
        internal const double MaxPieceGapSeconds = 1.0;

        /// <summary>
        /// The piece the head is on: the last one started at or before <paramref name="headUT"/>
        /// that has not ended, else (the frames between a branch point's two sides) the next one
        /// when it starts within <see cref="MaxPieceGapSeconds"/>. -1 for none.
        /// </summary>
        internal static int FindHeadPiece(IReadOnlyList<MapLinePiece> pieces, double headUT)
        {
            if (pieces == null || double.IsNaN(headUT)) return -1;
            int at = -1;
            for (int i = 0; i < pieces.Count; i++)
                if (pieces[i].StartUT <= headUT) at = i;
            if (at >= 0 && headUT <= pieces[at].EndUT) return at;
            int next = at + 1;
            return next < pieces.Count && pieces[next].StartUT - headUT <= MaxPieceGapSeconds ? next : -1;
        }

        /// <summary>
        /// The next piece after <paramref name="piece"/> the line is drawn over, or -1 where the
        /// drawing ends: the next one starts at or after <paramref name="stopUT"/> (the group's
        /// end) or after a hole of more than <see cref="MaxPieceGapSeconds"/>.
        /// </summary>
        internal static int NextDrawnPiece(IReadOnlyList<MapLinePiece> pieces, int piece, double stopUT)
        {
            int next = piece + 1;
            if (pieces == null || piece < 0 || next >= pieces.Count) return -1;
            return pieces[next].StartUT < stopUT
                && pieces[next].StartUT <= pieces[piece].EndUT + MaxPieceGapSeconds ? next : -1;
        }

        /// <summary>Flight order: by start, a piece of no length before the one it opens, then by
        /// id so the order never depends on the source's.</summary>
        internal static int Compare(MapLinePiece a, MapLinePiece b)
        {
            int c = a.StartUT.CompareTo(b.StartUT);
            if (c == 0) c = a.EndUT.CompareTo(b.EndUT);
            return c != 0 ? c : string.CompareOrdinal(a.RecordingId, b.RecordingId);
        }
    }
}
