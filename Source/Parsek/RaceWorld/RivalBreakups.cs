using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Which parts of a rival's ship that broke up fly on in other flights of his, so that only the rest explode where the
    /// ship's recording ends: <see cref="BreakupCarriedParts"/> for the slots of the rivals' lane. The pieces are looked for
    /// in the places of the same ship, so a looped flight has those of its own launch.
    /// </summary>
    internal sealed class RivalBreakups
    {
        private readonly IReadOnlyList<RivalFlight> flights;
        private readonly Func<int, int> shipOf;
        private readonly Dictionary<(string, string, int, string), List<int>> piecesOf = new Dictionary<(string, string, int, string), List<int>>();

        /// <param name="flights">By slot (<see cref="RivalPlaces.Flights"/>): what a slot holds may change, the recording it is of not.</param>
        /// <param name="shipOf">Which of the ships that fly the same recordings a slot is (<see cref="RivalPlaces.ShipOf"/>).</param>
        internal RivalBreakups(IReadOnlyList<RivalFlight> flights, Func<int, int> shipOf)
        {
            this.flights = flights;
            this.shipOf = shipOf;
            var asked = new HashSet<(string, string, int, string)>();
            for (int i = 0; i < flights.Count; i++)
                foreach (string split in flights[i].Header.EndSplitIds ?? new string[0])
                    asked.Add((flights[i].Header.PlayerId, flights[i].Header.TreeId, shipOf(i), split));
            for (int i = 0; i < flights.Count; i++)
            {
                RivalFlightHeader header = flights[i].Header;
                var key = (header.PlayerId, header.TreeId, shipOf(i), header.ParentBranchPointId);
                if (string.IsNullOrEmpty(header.ParentBranchPointId) || !asked.Contains(key))
                    continue;
                if (!piecesOf.TryGetValue(key, out List<int> pieces))
                    piecesOf[key] = pieces = new List<int>();
                pieces.Add(i);
            }
        }

        /// <summary>
        /// The recorded part ids of a flight that is about to explode which its pieces carry on; null for none: it
        /// explodes whole. A piece whose files are not here yet carries nothing. Asked once an ending.
        /// </summary>
        internal HashSet<uint> PartsCarriedOn(IPlaybackTrajectory ending)
        {
            HashSet<uint> carried = Find(ending, false, out int pieces);
            if (carried != null)
                ParsekLog.VerboseRateLimited(RivalFlight.LogTag, "breakup-carried-" + ending.RecordingId, string.Format(CultureInfo.InvariantCulture,
                    "Breakup ending: rec={0} endUT={1:F2} goes on in pieces={2} carriedParts={3}; only the other parts explode",
                    ending.RecordingId, ending.EndUT, pieces, carried.Count), 10.0);
            return carried;
        }

        /// <summary>
        /// The same of the ships it broke into alone, not of debris: what the ended ghost shows until theirs are drawn
        /// (<see cref="RivalSeams"/>). Null when no ship goes on.
        /// </summary>
        internal HashSet<uint> PartsOfNextShips(IPlaybackTrajectory ending) => Find(ending, true, out int _);

        private HashSet<uint> Find(IPlaybackTrajectory ending, bool shipsOnly, out int pieces)
        {
            pieces = 0;
            var ended = ending as RivalFlight;
            string[] splits = ended?.Header.EndSplitIds;
            if (splits == null || ended.TerminalStateValue != TerminalState.Destroyed)
                return null;
            int slot = 0;
            while (slot < flights.Count && !ReferenceEquals(flights[slot], ended))
                slot++;
            if (slot == flights.Count)
                return null;

            HashSet<uint> carried = null;
            foreach (string split in splits)
            {
                if (!piecesOf.TryGetValue((ended.Header.PlayerId, ended.Header.TreeId, shipOf(slot), split), out List<int> found))
                    continue;
                foreach (int i in found)
                {
                    RivalFlight piece = flights[i];
                    if (i == slot || !piece.HasPayload || !IsSeenAfter(ended, piece) || (shipsOnly && !RivalSeams.IsShipPiece(piece)))
                        continue;
                    List<uint> parts = VesselSnapshotOps.CollectPartPersistentIds(piece.GhostVisualSnapshot);
                    if (parts.Count == 0)
                        continue;
                    pieces++;
                    (carried ?? (carried = new HashSet<uint>())).UnionWith(parts);
                }
            }
            return carried;
        }

        // The place of a loop may hold another launch than that of the ship that ends.
        private static bool IsSeenAfter(RivalFlight ended, RivalFlight piece)
        {
            double startUT = GhostPlaybackEngine.ResolveGhostActivationStartUT(piece);
            return Math.Abs(startUT - ended.EndUT) <= BreakupCarriedParts.MinWindowSeconds + BreakupCarriedParts.SlackSeconds
                && SeamCarry.IsDrawnPiece(piece)
                && !piece.IsNotDrawnAt(Math.Max(startUT, ended.EndUT) + 0.5 * SeamCarry.MinPieceSeconds);
        }
    }
}
