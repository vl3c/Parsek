using System;
using System.Collections.Generic;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>What a loop draws, as <see cref="MoonTrip"/> and the aims at a moon read it.</summary>
    internal static class MoonTripPieces
    {
        /// <summary>What a loop of <paramref name="memberWindows"/> (committed index to the drawn part of it)
        /// and <paramref name="riders"/> draws from <paramref name="fromUT"/> on. Pure.</summary>
        internal static List<MoonTrip.Piece> DrawnPieces(
            IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, double fromUT = double.NegativeInfinity)
        {
            var pieces = new List<MoonTrip.Piece>();
            foreach (KeyValuePair<int, GhostPlaybackLogic.LoopUnit.MemberWindow> member in memberWindows)
                pieces.Add(DrawnPiece(committed[member.Key], Math.Max(fromUT, member.Value.StartUT), member.Value.EndUT));
            for (int i = 0; riders != null && i < riders.Count; i++)
                pieces.Add(DrawnPiece(riders[i], fromUT, double.PositiveInfinity));
            return pieces;
        }

        private static MoonTrip.Piece DrawnPiece(Recording rec, double fromUT, double toUT)
            => new MoonTrip.Piece { Recording = rec, FromUT = fromUT, ToUT = toUT, Bridges = CoastBridgePlayback.Bridges(rec) };

        /// <summary>The same from the arrival on, of the riders only those that go with the unit's clock. Pure.</summary>
        internal static List<MoonTrip.Piece> DrawnFrom(
            double fromUT, IReadOnlyDictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow> memberWindows,
            IReadOnlyList<Recording> committed, IReadOnlyList<Recording> riders, IReadOnlyCollection<int> memberIndices)
        {
            var pieces = new List<MoonTrip.Piece>();
            foreach (MoonTrip.Piece whole in DrawnPieces(memberWindows, committed, new List<Recording>()))
                Add(whole);
            foreach (Recording rider in riders)
                if (OrbitArrivalTurn.RidesUnitClock(rider, memberIndices))
                    Add(DrawnPiece(rider, double.NegativeInfinity, double.PositiveInfinity));
            return pieces;

            void Add(MoonTrip.Piece piece)
            {
                piece.FromUT = Math.Max(piece.FromUT, fromUT);
                if (piece.Recording != null && Math.Min(piece.ToUT, piece.Recording.EndUT) > piece.FromUT)
                    pieces.Add(piece);
            }
        }
    }
}
