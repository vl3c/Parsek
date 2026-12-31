using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// Where one recording of a rival's ship ends and the next begins: a cut in one flight, a dock, an undock, a kerbal
    /// who leaves or boards. The rules are those of the player's own ghosts (<see cref="SeamCarry.BuildLinks"/>,
    /// <see cref="GhostSeamHandover"/>), read from the headers of the flights: the ending ghost becomes the next one's or
    /// is drawn on until the next ones are built, so the ship does not blink. A looped flight has its places
    /// apart from the flight itself, each further ship of it too, and which launch stands in them changes, so the
    /// dates are read in the frame they are asked for.
    /// </summary>
    internal sealed class RivalSeams
    {
        // Around its end a flight is looked at more closely.
        private const double NearSeconds = 2.0;
        private const double Epsilon = 1e-6;
        // The number RivalPlaces.ShipOf gives the flight itself.
        private const int TheFlightItself = -1;
        // Branch points looked through for one: a file made by hand may hold thousands.
        private const int MaxLookedThrough = 16;

        private sealed class ShipSeam
        {
            public int From;
            public int[] Next;
            /// <summary>The next piece of one flight that was cut, not the ships of a dock or an undock.</summary>
            public bool IsPiece;
            public bool BrokeUp;
            /// <summary>Those of <see cref="Next"/> that began where this one ended, as found last.</summary>
            public int[] Near;
        }

        private readonly IReadOnlyList<RivalFlight> flights;
        private readonly Func<ConfigNode, ConfigNode, bool> isSameCraft;
        private readonly List<ShipSeam> seams = new List<ShipSeam>();
        private readonly Dictionary<int, int> pieceBefore = new Dictionary<int, int>();
        private readonly GhostSeamSnapshotMemo snapshots = new GhostSeamSnapshotMemo();
        private readonly List<int> found = new List<int>();

        /// <param name="flights">By slot (<see cref="RivalPlaces.Flights"/>): what a slot holds may change, the recording it is of not.</param>
        /// <param name="shipOf">Which of the ships that fly the same recordings a slot is (<see cref="RivalPlaces.ShipOf"/>).</param>
        /// <param name="isSameCraft">Whether two ghost snapshots say the same.</param>
        internal RivalSeams(IReadOnlyList<RivalFlight> flights, Func<int, int> shipOf, Func<ConfigNode, ConfigNode, bool> isSameCraft)
        {
            this.flights = flights;
            this.isSameCraft = isSameCraft;
            var openedBy = new Dictionary<(string, string, int, string), List<int>>();
            var placed = new HashSet<(string, string, int)>();
            var goesOnIn = new Dictionary<(string, string, int, string), int[]>();
            var chains = new Dictionary<(string, string, int, string, int), List<int>>();
            for (int i = 0; i < flights.Count; i++)
            {
                RivalFlightHeader header = flights[i].Header;
                placed.Add((header.PlayerId, header.RecordingId, shipOf(i)));
                if (!string.IsNullOrEmpty(header.ChainId))
                    Add(chains, ChainKey(header, shipOf(i)), i);
                if (!header.IsDebris && !string.IsNullOrEmpty(header.ParentBranchPointId))
                    Add(openedBy, (header.PlayerId, header.TreeId, shipOf(i), header.ParentBranchPointId), i);
            }
            foreach (List<int> chain in chains.Values)
                chain.Sort((a, b) => flights[a].Header.ChainIndex != flights[b].Header.ChainIndex
                    ? flights[a].Header.ChainIndex.CompareTo(flights[b].Header.ChainIndex) : a.CompareTo(b));
            for (int i = 0; i < flights.Count; i++)
            {
                RivalFlightHeader header = flights[i].Header;
                // A ship that was lost goes on only in the ships it broke into.
                bool brokeUp = header.TerminalStateValue == TerminalState.Destroyed;
                int next = brokeUp || string.IsNullOrEmpty(header.ChainId) ? -1 : NextPiece(chains[ChainKey(header, shipOf(i))], header.ChainIndex);
                if (next >= 0)
                {
                    seams.Add(new ShipSeam { From = i, Next = new[] { next }, IsPiece = true });
                    pieceBefore[next] = i;
                }
                else if (!string.IsNullOrEmpty(header.ChildBranchPointId))
                {
                    var key = (header.PlayerId, header.TreeId, shipOf(i), header.ChildBranchPointId);
                    if (!goesOnIn.TryGetValue(key, out int[] children))
                        goesOnIn[key] = children = GoesOnIn(key, openedBy, chains, placed);
                    if (children.Length > 0)
                        seams.Add(new ShipSeam { From = i, Next = children, BrokeUp = brokeUp });
                }
            }
            ParsekLog.Verbose(RivalFlight.LogTag, string.Format(CultureInfo.InvariantCulture,
                "seams between flights: seams={0} pieces={1} flights={2}", seams.Count, pieceBefore.Count, flights.Count));
        }

        internal int Count => seams.Count;

        /// <summary>
        /// The slots of one ship that begin at a branch point. A loop leaves out the recording of the docked ships, and draws its
        /// ship through the stay instead (<see cref="RivalFlight"/>); the ship then goes on where that recording ends, so a
        /// recording that has no place of its own is looked through. The dates, asked for each frame, tell which of them it is.
        /// </summary>
        private int[] GoesOnIn((string PlayerId, string TreeId, int Number, string BranchPointId) from, Dictionary<(string, string, int, string), List<int>> openedBy,
            Dictionary<(string, string, int, string, int), List<int>> chains, HashSet<(string, string, int)> placed)
        {
            var slots = new List<int>();
            var points = new List<string> { from.BranchPointId };
            for (int k = 0; k < points.Count && k < MaxLookedThrough; k++)
            {
                if (openedBy.TryGetValue((from.PlayerId, from.TreeId, from.Number, points[k]), out List<int> own))
                    slots.AddRange(own);
                if (from.Number == TheFlightItself || !openedBy.TryGetValue((from.PlayerId, from.TreeId, TheFlightItself, points[k]), out List<int> flown))
                    continue;
                foreach (int slot in flown)
                {
                    RivalFlightHeader last = flights[slot].Header;
                    if (placed.Contains((last.PlayerId, last.RecordingId, from.Number)))
                        continue;
                    // The point after a stay that was cut is on its last piece.
                    if (!string.IsNullOrEmpty(last.ChainId))
                    {
                        List<int> pieces = chains[ChainKey(last, TheFlightItself)];
                        last = flights[pieces[pieces.Count - 1]].Header;
                    }
                    if (!string.IsNullOrEmpty(last.ChildBranchPointId) && points.Count < MaxLookedThrough && !points.Contains(last.ChildBranchPointId))
                        points.Add(last.ChildBranchPointId);
                }
            }
            return slots.ToArray();
        }

        private static (string, string, int, string, int) ChainKey(RivalFlightHeader header, int ship)
            => (header.PlayerId, header.TreeId, ship, header.ChainId, header.ChainBranch);

        private static void Add<TKey>(Dictionary<TKey, List<int>> to, TKey key, int slot)
        {
            if (!to.TryGetValue(key, out List<int> of))
                to[key] = of = new List<int>();
            of.Add(slot);
        }

        private int NextPiece(List<int> chain, int index)
        {
            int low = 0, high = chain.Count;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (flights[chain[middle]].Header.ChainIndex <= index)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low < chain.Count ? chain[low] : -1;
        }

        /// <summary>
        /// Once a frame, after <see cref="RivalLaneFrame.ComputeFlags"/>: what the engine has to know of the flights
        /// that end now. Allocates only where a flight ends.
        /// </summary>
        /// <param name="hasGhost">Whether a slot has a ghost, from the frame before.</param>
        internal void Stamp(double ut, TrajectoryPlaybackFlags[] flags, Func<int, bool> hasGhost)
        {
            for (int k = 0; k < seams.Count; k++)
            {
                ShipSeam seam = seams[k];
                RivalFlight ending = flights[seam.From];
                if (!(ut > ending.EndUT - NearSeconds) || flags[seam.From].skipGhost || !ending.HasPayload || !hasGhost(seam.From))
                    continue;
                if (seam.IsPiece)
                    StampPiece(seam, ending, ut, flags);
                else if (ut < ending.EndUT + NearSeconds)
                    StampShips(seam, ending, flags);
            }
        }

        private void StampPiece(ShipSeam seam, RivalFlight ending, double ut, TrajectoryPlaybackFlags[] flags)
        {
            int next = seam.Next[0];
            double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(flights[next]), pause = startUT - ending.EndUT;
            // Another launch stands in one of the two places, or nobody recorded what is between.
            if (!(Math.Abs(pause) <= SeamCarry.MaxGapSeconds))
                return;
            // Fast clocks pass the start by far; the frame before had the ghost of the ending piece all the same.
            if (ut + Epsilon >= startUT)
                flags[next].isChainSeamSuccessor = true;
            if (pause <= Epsilon)
                return;
            flags[seam.From].seamSuccessors = seam.Next;
            flags[seam.From].seamUntilUT = startUT;
            flags[seam.From].seamWaitsForBuild = false;
        }

        private void StampShips(ShipSeam seam, RivalFlight ending, TrajectoryPlaybackFlags[] flags)
        {
            found.Clear();
            double untilUT = double.NegativeInfinity;
            for (int n = 0; n < seam.Next.Length; n++)
            {
                double startUT = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(flights[seam.Next[n]]);
                if (seam.Next[n] == seam.From || !(Math.Abs(startUT - ending.EndUT) <= SeamCarry.MaxGapSeconds)
                    || (seam.BrokeUp && !IsShipPiece(flights[seam.Next[n]])))
                    continue;
                found.Add(seam.Next[n]);
                untilUT = Math.Max(untilUT, startUT);
            }
            if (found.Count == 0)
                return;
            if (!IsSame(seam.Near, found))
                seam.Near = found.ToArray();
            flags[seam.From].seamSuccessors = seam.Near;
            flags[seam.From].seamUntilUT = untilUT;
            flags[seam.From].seamWaitsForBuild = true;
        }

        /// <summary>Does the ship that broke up go on in this flight (<see cref="SeamCarry.IsShipPiece"/>)? Not in debris, not in a kerbal.</summary>
        internal static bool IsShipPiece(RivalFlight piece)
            => !piece.Header.IsDebris && SeamCarry.IsDrawnPiece(piece)
                && !RaceLookTable.IsKerbalEvaPartName(piece.GhostVisualSnapshot?.GetNode("PART")?.GetValue("name"));

        private static bool IsSame(int[] near, List<int> found)
        {
            if (near == null || near.Length != found.Count)
                return false;
            for (int i = 0; i < near.Length; i++)
                if (near[i] != found[i])
                    return false;
            return true;
        }

        /// <summary>
        /// The engine's question where a piece begins: may it take over the ghost of the piece before? Asked once at each seam.
        /// Two pieces of one chain that hold the same craft are one ship.
        /// </summary>
        internal GhostSeamPair PairOf(int slot)
        {
            if (!pieceBefore.TryGetValue(slot, out int before))
                return GhostSeamPair.Refused(GhostSeamRefusal.NoDirectPredecessor);
            RivalFlight ending = flights[before], next = flights[slot];
            ConfigNode was = ending.GhostVisualSnapshot, now = next.GhostVisualSnapshot;
            var facts = new GhostSeamPairFacts
            {
                hasDirectPredecessor = true,
                primaryBranch = next.Header.ChainBranch == 0,
                sameLaunch = true,
                evaKerbal = (now?.GetNode("PART")?.GetValue("name") ?? "").StartsWith("kerbalEVA", StringComparison.Ordinal),
                // A piece that ends at a branch point as well lost a part of the ship there.
                seatDismount = !string.IsNullOrEmpty(ending.Header.ChildBranchPointId),
                predecessorHasEnding = ending.Header.TerminalStateValue.HasValue,
                sameParentAnchor = ending.Header.ParentAnchored == next.Header.ParentAnchored,
                gapSeconds = PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(next) - ending.EndUT,
                bothHaveStartSnapshots = was != null && now != null,
                snapshotsEqual = true,
            };
            GhostSeamRefusal refusal = GhostSeamHandover.DecidePair(facts);
            if (refusal == GhostSeamRefusal.None)
            {
                facts.snapshotsEqual = snapshots.Resolve(next.RecordingId, was, now, isSameCraft, out bool _);
                refusal = GhostSeamHandover.DecidePair(facts);
            }
            return new GhostSeamPair { predecessorIndex = before, refusal = refusal, predecessorSnapshot = was };
        }
    }
}
