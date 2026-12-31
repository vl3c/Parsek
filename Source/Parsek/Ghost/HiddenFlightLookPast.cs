using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// A ship that waits for its next flight, when the player hides that flight's replay (flight recorder design
    /// 14.1). The hidden flight is not drawn, and neither is a wait after it (a hidden recording draws nothing), so
    /// the ship would be gone from that flight's start until its next drawn one. The last drawn flight's ghost waits
    /// for that one instead. The flight scene's wait (<c>ParsekPlaybackPolicy.TryResolveCoastTakeover</c>), the flight
    /// map, the Tracking Station and the Space Center view all ask this, so they end the wait at the same moment.
    /// CommNet does not: a hidden flight relays where it really flew, and its own hold goes on after it.
    /// </summary>
    internal static class HiddenFlightLookPast
    {
        /// <summary>
        /// The takeover by the next drawn flight of <paramref name="rec"/>'s ship. False, and the wait ends where the
        /// hidden flight takes the ship, when no drawn flight follows, or when a hidden one ends inside another
        /// ship or is itself the flight of another ship that took this one in: that ship may be drawn with this one
        /// in it. <paramref name="skipped"/>: the hidden flights looked past. Pure over its lists.
        /// </summary>
        internal static bool TryResolve(Recording rec, IReadOnlyList<Recording> candidates, GhostChain chain,
            IReadOnlyDictionary<string, TimelineInactiveReason> inactive,
            out ContinuationTakeover drawn, out Recording next, out List<Recording> skipped)
        {
            drawn = ContinuationTakeover.NoTakeover;
            next = null;
            skipped = new List<Recording>();
            if (rec == null || candidates == null)
                return false;
            var shown = new List<Recording>(candidates.Count);
            for (int i = 0; i < candidates.Count; i++)
            {
                Recording other = candidates[i];
                if (other != null && (ReferenceEquals(other, rec) || other.GhostVisible))
                    shown.Add(other);
            }
            drawn = GhostCommNetMath.ResolveContinuationTakeover(rec, shown, chain, inactive, out next);
            if (drawn.Kind != ContinuationTakeoverKind.HoldUntil || next == null)
                return false;
            for (int i = 0; i < candidates.Count; i++)
            {
                Recording h = candidates[i];
                if (h == null || ReferenceEquals(h, rec) || h.GhostVisible
                    || !(h.EndUT > rec.EndUT && h.StartUT < drawn.TakeoverUT)
                    || !GhostCommNetMath.IsContinuationCarrierCandidate(h, inactive)
                    || !(GhostCommNetMath.CarriesTheVesselOn(rec, h) || GhostCommNetMath.IsJoinedShipOfAClaim(chain, rec, h)))
                    continue;
                bool sameShip = VesselLaunchIdentity.RecordingsShareLaunch(rec, h) || RecordingTree.ChildFliesVesselOn(rec, h);
                if (!sameShip || h.TerminalStateValue == TerminalState.Docked || h.TerminalStateValue == TerminalState.Boarded)
                    return false;
                skipped.Add(h);
            }
            return true;
        }

        /// <summary>
        /// The map's form of <see cref="TryResolve"/>, asked once the takeover's recording
        /// <paramref name="hidden"/> is known. Only a ship the flight scene keeps waiting as a ghost
        /// (<see cref="GhostCommNetMath.ContinuationOwnsTerminalSpawn"/>) looks past: hiding a middle piece of one
        /// flight leaves its gap on the map as it does in flight.
        /// </summary>
        internal static bool TryResolveForMap(Recording rec, Recording hidden, IReadOnlyList<Recording> committed,
            GhostChain chain, out ContinuationTakeover drawn, out Recording next, out List<Recording> skipped)
        {
            drawn = ContinuationTakeover.NoTakeover;
            next = null;
            skipped = null;
            if (rec == null || hidden == null || hidden.GhostVisible || committed == null)
                return false;
            if (!GhostCommNetMath.ContinuationOwnsTerminalSpawn(chain != null, GhostPlaybackLogic.WaitsPastItsEnd(rec),
                    GhostPlaybackLogic.HasSpawnableTerminal(rec), GhostPlaybackLogic.IsContinuationOwnershipLeaf(rec),
                    isDebris: false, rec.ChainBranch > 0,
                    rec.VesselSpawned || rec.SpawnedVesselPersistentId != 0 || rec.VesselDestroyed))
                return false;
            if (!TryResolve(rec, committed, chain,
                    EffectiveState.ComputeLiveTimelineInactiveRecordingIds(committed), out drawn, out next, out skipped))
                return false;
            ParsekLog.VerboseRateLimited("GhostMap", "waiting-ship-looks-past-" + rec.RecordingId,
                string.Format(CultureInfo.InvariantCulture,
                    "Waiting ship on the map looks past a hidden flight: \"{0}\" id={1} endUT={2:F1} hidden id={3} " +
                    "startUT={4:F1} next drawn id={5} startUT={6:F1}",
                    rec.VesselName, rec.RecordingId, rec.EndUT, hidden.RecordingId, hidden.StartUT,
                    next.RecordingId, drawn.TakeoverUT), 30.0);
            return true;
        }
    }
}
