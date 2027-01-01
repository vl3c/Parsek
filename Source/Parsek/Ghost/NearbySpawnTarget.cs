using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// Why a ghost beside the player never becomes a real vessel, for its row in Real Spawn Control
    /// (<c>SpawnControlPresentation.NeverRealReasonText</c>).
    /// </summary>
    internal enum NeverRealReason
    {
        /// <summary>It becomes real.</summary>
        None = 0,
        /// <summary>A looped mission's, supply route's or looped recording's replay.</summary>
        Replay,
        /// <summary>The ship is recovered at its end or later.</summary>
        Recovered,
        /// <summary>The ship is destroyed or terminated at its end or later.</summary>
        Lost,
        /// <summary>It docks to or boards a ship whose recording is not there to become real.</summary>
        JoinsAnotherShip,
        /// <summary>Another ship's flight still damages it or takes a kerbal out of it, and no date is known
        /// at which that is over and the ship stands. The row reads Later, not Never.</summary>
        AfterAnotherFlight,
        /// <summary>It is built from parts this install does not have.</summary>
        MissingParts,
        /// <summary>Its recorded flight ends with nothing the spawner can put back.</summary>
        NothingLeft,
    }

    /// <summary>What the ghost of one recording turns into (<see cref="NearbySpawnTargetResolver"/>).</summary>
    internal struct NearbySpawnTarget
    {
        /// <summary>The recording at whose end the ship becomes real; with a
        /// <see cref="NeverReal"/> reason, the last recording the search reached.</summary>
        public Recording Recording;
        public NeverRealReason NeverReal;
        /// <summary>Recordings stepped over from the drawn one; 0 when it spawns itself.</summary>
        public int Hops;
        /// <summary>A hold puts the ship back, not a recording's end: <see cref="Recording"/> is then the stand-in of
        /// <c>RewindVesselHold.BuildReleaseStandIn</c>, which no list holds.</summary>
        public HeldShipRelease Release;
    }

    /// <summary>
    /// Finds the moment the ship a ghost shows becomes a real vessel. A ship that later committed
    /// flights use stays a ghost until the last of them ends (flight recorder design 12.9.5), so the
    /// recording drawn beside the player is often not the one that spawns: the search goes from it to
    /// the tip of its ghost chain, or along the pieces of its own flight, until it finds the recording
    /// whose end puts the ship into the world (design 14.6). Pure over its delegates.
    /// </summary>
    internal static class NearbySpawnTargetResolver
    {
        internal const int MaxHops = 64;

        /// <summary>A successor that ends more than this before the recording it follows is not one.</summary>
        internal const double SuccessorEndToleranceSeconds = 0.5;

        /// <param name="drawn">The recording whose ghost (or whose ship's stand-in) is beside the player.</param>
        /// <param name="chainHoldingTheEnd">The ghost chain in which a recording is an intermediate link
        /// (<see cref="GhostChainWalker.FindIntermediateLinkChain"/>), or null.</param>
        /// <param name="findRecording">A committed recording by id, or null.</param>
        /// <param name="isEligible">Does the recording's own end spawn the ship, in the future
        /// (<see cref="GhostPlaybackLogic.IsNearbySpawnCandidateEligible"/>)?</param>
        /// <param name="findSuccessor">The recording that flies the ship on after this one, or null.</param>
        /// <param name="classifyEnd">Why this recording's end spawns nothing.</param>
        internal static NearbySpawnTarget Resolve(
            Recording drawn,
            Func<Recording, GhostChain> chainHoldingTheEnd,
            Func<string, Recording> findRecording,
            Func<Recording, bool> isEligible,
            Func<Recording, GhostChain, Recording> findSuccessor,
            Func<Recording, NeverRealReason> classifyEnd)
        {
            if (drawn == null)
                return new NearbySpawnTarget { NeverReal = NeverRealReason.NothingLeft };
            var visited = new HashSet<Recording>();
            Recording cur = drawn;
            int hops = 0;
            while (true)
            {
                visited.Add(cur);
                GhostChain chain = chainHoldingTheEnd(cur);
                Recording next;
                if (chain != null && findRecording(chain.TipRecordingId) is Recording tip && !visited.Contains(tip))
                {
                    next = tip;
                }
                else
                {
                    if (chain == null && isEligible(cur))
                        return new NearbySpawnTarget { Recording = cur, Hops = hops };
                    next = findSuccessor(cur, chain);
                }
                if (next == null || visited.Contains(next) || hops >= MaxHops
                    || next.EndUT < cur.EndUT - SuccessorEndToleranceSeconds)
                    return new NearbySpawnTarget { Recording = cur, NeverReal = classifyEnd(cur), Hops = hops };
                cur = next;
                hops++;
            }
        }

        /// <summary>
        /// The recording that says where the ship is at <paramref name="ut"/>, on the way from
        /// <paramref name="drawn"/> to its target: the one that covers it, else the last one that ended
        /// before it (<paramref name="pastItsEnd"/>: the ship waits on that one's end orbit).
        /// </summary>
        internal static Recording FindRecordingAt(
            Recording drawn, double ut,
            Func<Recording, GhostChain> chainHoldingTheEnd,
            Func<Recording, GhostChain, Recording> findSuccessor,
            out bool pastItsEnd)
        {
            pastItsEnd = false;
            var visited = new HashSet<Recording>();
            Recording cur = drawn;
            while (cur != null && ut > cur.EndUT && visited.Count < MaxHops)
            {
                visited.Add(cur);
                Recording next = findSuccessor(cur, chainHoldingTheEnd(cur));
                if (next == null || visited.Contains(next) || next.StartUT > ut
                    || next.EndUT < cur.EndUT - SuccessorEndToleranceSeconds)
                {
                    pastItsEnd = true;
                    return cur;
                }
                cur = next;
            }
            return cur;
        }

        /// <summary>
        /// The recordings on the way from <paramref name="drawn"/> to <paramref name="target"/>, in order;
        /// the target stands last also where the steps do not reach it.
        /// </summary>
        internal static List<Recording> ListFlights(
            Recording drawn, Recording target,
            Func<Recording, GhostChain> chainHoldingTheEnd,
            Func<Recording, GhostChain, Recording> findSuccessor)
        {
            var flights = new List<Recording>();
            Recording cur = drawn;
            while (cur != null && !ReferenceEquals(cur, target) && !flights.Contains(cur) && flights.Count < MaxHops)
            {
                flights.Add(cur);
                Recording next = findSuccessor(cur, chainHoldingTheEnd(cur));
                if (next == null || next.EndUT < cur.EndUT - SuccessorEndToleranceSeconds)
                    break;
                cur = next;
            }
            if (target != null)
                flights.Add(target);
            return flights;
        }

        /// <summary>
        /// The first committed flight still ahead of the clock that uses the ship of
        /// <paramref name="pid"/> and <paramref name="launchGuid"/> (null: unknown), or null: where the
        /// search starts for a ship that waits for it.
        /// </summary>
        internal static Recording FindFirstFlightOf(
            IReadOnlyList<Recording> committed, uint pid, string launchGuid, double currentUT, out int index)
        {
            index = -1;
            if (committed == null || pid == 0)
                return null;
            for (int i = 0; i < committed.Count; i++)
            {
                Recording rec = committed[i];
                if (rec == null || rec.VesselPersistentId != pid || rec.EndUT <= currentUT
                    || VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(rec.RecordedVesselGuid, launchGuid))
                    continue;
                if (index < 0 || rec.StartUT < committed[index].StartUT)
                    index = i;
            }
            return index >= 0 ? committed[index] : null;
        }

        /// <summary>
        /// Why the end of <paramref name="rec"/> puts no ship into the world. <paramref name="recovered"/>,
        /// <paramref name="terminated"/> and <paramref name="hitLater"/> (a hit still ahead) are the timeline's rows
        /// about the ship after its end, <paramref name="spawnableTerminal"/> is
        /// <c>GhostPlaybackLogic.HasSpawnableTerminal</c>. A recording that would spawn but whose end is behind the clock answers
        /// <see cref="NeverRealReason.None"/>: its row reads Passed.
        /// </summary>
        internal static NeverRealReason ClassifyEnd(
            Recording rec, double currentUT, bool recovered, bool terminated, bool hitLater, bool missingParts,
            bool spawnableTerminal)
        {
            if (rec == null)
                return NeverRealReason.NothingLeft;
            if (recovered)
                return NeverRealReason.Recovered;
            if (terminated)
                return NeverRealReason.Lost;
            switch (rec.TerminalStateValue)
            {
                case TerminalState.Recovered: return NeverRealReason.Recovered;
                case TerminalState.Destroyed: return NeverRealReason.Lost;
                case TerminalState.Docked:
                case TerminalState.Boarded: return NeverRealReason.JoinsAnotherShip;
            }
            if (missingParts)
                return NeverRealReason.MissingParts;
            if (hitLater)
                return NeverRealReason.AfterAnotherFlight;
            return rec.EndUT <= currentUT && spawnableTerminal
                ? NeverRealReason.None
                : NeverRealReason.NothingLeft;
        }
    }
}
