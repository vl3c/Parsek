using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The live half of the holds that come over a load (RewindVesselHold.Carry.cs): the rescan
    // against the saved flights, and the ship nothing uses any more put back as the player's.
    public partial class ParsekScenario
    {
        /// <summary>
        /// Checks the ships brought over from an earlier hold against the saved flights as they are
        /// now, by the scan the ships of the landed world go through
        /// (<see cref="ScanLiveCommittedFutureUses"/>), and returns the holds that stay, each with its
        /// first claim read again and the end spawns of its flights released. A ship no saved flight
        /// uses after <paramref name="cutoffUT"/> any more is put back into the world as a real ship;
        /// one that cannot be put back keeps its hold, so its only copy is not lost. That one, and one whose
        /// place is taken, waits for the release pass to try again (<see cref="RewindVesselHold.WaitForItsPlace"/>):
        /// the ground beside a ship is not read during a load.
        /// </summary>
        private static List<RewindVesselHold.Hold> RescanCarriedHolds(
            List<RewindVesselHold.Hold> carried, List<ProtoVessel> protoVessels, double cutoffUT, bool liveWorld,
            string source)
        {
            var held = new List<RewindVesselHold.Hold>();
            if (carried.Count == 0)
                return held;
            var unused = new List<RewindVesselHold.Hold>();
            List<List<RewindVesselHold.Hold>> groups = RewindVesselHold.SplitByPid(carried);
            for (int g = 0; g < groups.Count; g++)
            {
                var world = RewindVesselHold.BuildCarriedWorld(groups[g],
                    out Dictionary<uint, string> spaceObjects,
                    out Dictionary<uint, ReFlyInvokeHold.RootPartWitness> rootParts);
                CommittedFutureUseScan scan = ScanLiveCommittedFutureUses(
                    world, spaceObjects, rootParts, cutoffUT, includeChains: true, changeClaims: out _);
                held.AddRange(RewindVesselHold.ResolveCarriedHolds(
                    groups[g], scan.ChainEntries, scan.FutureEntries,
                    h => UnrecordedDepartureAhead(h, cutoffUT), unused));
            }
            int claimsReleased = 0;
            for (int i = 0; i < held.Count; i++)
            {
                // Held for later damage now: its own recording brings it back (HoldWorldVessels does the same).
                Recording damagedShip = DamagedShipOf(held[i]);
                if (damagedShip != null && VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(
                        damagedShip, held[i].Entry.Pid, "carried-hold " + source))
                    claimsReleased++;
                for (int r = 0; r < held[i].Entry.FlyingRecordingIds.Count; r++)
                    if (VesselGhoster.ReleaseTipSpawnClaimOnGhostedVessel(
                            FindEffectiveRecordingById(held[i].Entry.FlyingRecordingIds[r]), held[i].Entry.Pid,
                            "carried-hold " + source))
                        claimsReleased++;
            }
            int kept = held.Count, returned = 0, waiting = 0;
            for (int i = 0; i < unused.Count; i++)
            {
                HeldShipPlace place = AskPlaceOfHeldShip(unused[i], "held-ship-returned " + source, lookBeside: false);
                if (!place.Waits
                    && ReturnHeldShipToTheWorld(unused[i], place, protoVessels, cutoffUT, liveWorld, source))
                {
                    returned++;
                    continue;
                }
                if (place.Waits) waiting++;
                RewindVesselHold.WaitForItsPlace(unused[i], cutoffUT);
                unused[i].Carried = false;
                held.Add(unused[i]);
            }
            ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                "Carried holds checked ({0}): carried={1} kept={2} returnedToWorld={3} returnFailed={4} " +
                "spawnClaimsReleased={5} cutoffUT={6:F1} waitForPlace={7}",
                source, carried.Count, kept, returned, unused.Count - returned - waiting, claimsReleased, cutoffUT, waiting));
            return held;
        }

        /// <summary>The player recovered or terminated the held ship by hand after <paramref name="cutoffUT"/>;
        /// no recording says so, only <see cref="UnrecordedDepartures"/>.</summary>
        private static bool UnrecordedDepartureAhead(RewindVesselHold.Hold hold, double cutoffUT)
        {
            IReadOnlyList<UnrecordedDepartures.Entry> entries = UnrecordedDepartures.Entries;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i] != null && entries[i].UT > cutoffUT && RewindVesselHold.IsSameHeldVessel(
                        entries[i].Pid, entries[i].Guid, hold.Entry.Pid, hold.Entry.LaunchGuid))
                    return true;
            return false;
        }

        /// <summary>
        /// Puts a held ship back into the world from its copy, its identity and crew kept; a kerbal who
        /// is elsewhere, dead or reserved stays out of it (<see cref="CopyUnrecordedVessel"/>, the same
        /// copy the unrecorded ships of the pre-rewind world get). Never throws.
        /// </summary>
        private static bool ReturnHeldShipToTheWorld(
            RewindVesselHold.Hold hold, HeldShipPlace place, List<ProtoVessel> protoVessels, double nowUT,
            bool liveWorld, string source)
        {
            string reason = null;
            try
            {
                FlightState flightState = HighLogic.CurrentGame?.flightState;
                if (flightState == null)
                    reason = "no flight state";
                else if (RewindInvoker.PartLoaderPrecondition.TryFindMissingParts(hold.Snapshot, out List<string> _))
                    reason = "missing parts";
                else
                {
                    var aboard = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var ship in ReadVesselCrews(protoVessels))
                        aboard.UnionWith(ship.crew);
                    KerbalRoster roster = HighLogic.CurrentGame.CrewRoster;
                    IReadOnlyList<GameAction> crewRows = EffectiveState.ComputeELS();
                    IReadOnlyList<Recording> flights = EffectiveState.ComputeERS();
                    UnrecordedWorldVessels.CopyDecision copy = UnrecordedWorldVessels.DecideReturn(
                        CapturedWorldVessel.FromVesselNode(place.PutInto(hold.Snapshot), isGhost: false),
                        name => ReadCrewFact(roster, name, aboard.Contains(name), nowUT),
                        name => PreRewindWorldCapture.TryGetVesselKerbal(name, out ConfigNode _),
                        name => RewindVesselHold.FliesOnAnotherShipLater(name, hold, nowUT, crewRows, flights));
                    if (copy.Vessel.TypeName == nameof(VesselType.EVA) && copy.StrippedCrew.Count > 0)
                    {
                        // A kerbal on foot is the ship: an empty suit is none, and he is not in two places.
                        ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                            "Held kerbal is not put back, he is elsewhere: pid={0} name='{1}' ({2}) source={3}",
                            hold.Entry.Pid, hold.VesselName ?? "(unnamed)", copy.StrippedCrew[0].Value, source));
                        return true;
                    }
                    if (liveWorld)
                        ParsekFlight.Instance?.ReleaseRescuePodHold(hold.Entry.Pid, nowUT);
                    if (!CopyUnrecordedVessel(copy, roster, flightState, liveWorld, "held-ship-returned " + source))
                        reason = "copy failed";
                }
            }
            catch (Exception ex)
            {
                reason = ex.GetType().Name + ": " + ex.Message;
            }
            if (reason == null)
                NoteUnusedShipStands(hold, hold.Entry.Pid, nowUT);
            if (reason == null)
                ParsekLog.Info(RewindVesselHold.Tag, string.Format(CultureInfo.InvariantCulture,
                    "Held ship returned to the world, no saved flight uses it any more: pid={0} name='{1}' guid={2} source={3}",
                    hold.Entry.Pid, hold.VesselName ?? "(unnamed)", hold.Entry.LaunchGuid ?? "(none)", source));
            else
                ParsekLog.WarnRateLimited(RewindVesselHold.Tag,
                    "held-ship-not-returned|" + hold.Entry.Pid.ToString(CultureInfo.InvariantCulture) + "|" + reason,
                    string.Format(CultureInfo.InvariantCulture,
                        "Held ship not returned to the world, its hold stays: pid={0} name='{1}' reason={2} source={3}",
                        hold.Entry.Pid, hold.VesselName ?? "(unnamed)", reason, source), 60.0);
            return reason == null;
        }

        internal const string RewindHoldSourceReFlyStart = "refly-start";

        /// <summary>
        /// A Re-Fly start's check of the ships it brought over (<see cref="LoadRewindVesselHolds"/>
        /// could not: the session, whose replaced flight claims nothing, is known only now). Runs in the
        /// loaded flight, so a changed first claim also reaches the ghost it already draws.
        /// </summary>
        internal static void RescanCarriedHoldsAtReFlyStart(List<ProtoVessel> protoVessels, double rewindUT)
        {
            var carried = new List<RewindVesselHold.Hold>();
            var rest = new List<RewindVesselHold.Hold>();
            for (int i = 0; i < RewindVesselHold.Holds.Count; i++)
                (RewindVesselHold.Holds[i].Carried ? carried : rest).Add(RewindVesselHold.Holds[i]);
            if (carried.Count == 0)
                return;
            List<RewindVesselHold.Hold> held = RescanCarriedHolds(
                carried, protoVessels, rewindUT, liveWorld: true, source: RewindHoldSourceReFlyStart);
            ParsekFlight flight = ParsekFlight.Instance;
            if (!object.ReferenceEquals(null, flight))
                for (int i = 0; i < held.Count; i++)
                    flight.PlaybackHost.RefreshHoldClaim(held[i].Entry);
            rest.AddRange(held);
            RewindVesselHold.Replace(rest, RewindHoldSourceReFlyStart);
        }
    }
}
