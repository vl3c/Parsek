// [ERS-exempt] The name of a held ship is looked up on any committed recording of its launch, superseded ones
// included: every one of them carries the ship's shown name (physical-identity correlation).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The ships held back for a later saved flight, as ghosts in the Tracking Station and on the flight
    // map (flight recorder design 14.1): those a plain rewind holds (RewindVesselHold), and in flight every
    // ship a stand-in ghost is drawn for (a ghost chain's and a Re-Fly's too, UpdateFlightMapHeldShips).
    // They have no recording of their own to play until that flight takes them, so their map vessel is
    // built from the copy the hold keeps: in orbit it
    // follows the copy's orbit as any ghost on a terminal orbit does, on the ground it is a Placed
    // vessel (a carrier orbit, never drawn) whose icon the placement pass puts where the copy stands.
    internal static partial class GhostMapPresence
    {
        /// <summary>Where the map vessel of a held ship stands on the ground.</summary>
        internal struct HeldShipPlace
        {
            public CelestialBody Body;
            public double Lat, Lon, Alt;
        }

        // The held ships shown now, or refused, by their key in vesselsByChainPid: the ship's own pid, or a free number
        // when another launch of the same craft has that (HeldShipKeyFor). And, by ghost pid,
        // the place of those on the ground. Lifetime: the map vessels' own (cleared beside them).
        private static readonly Dictionary<uint, ReFlyHoldEntry> heldShipPids = new Dictionary<uint, ReFlyHoldEntry>();
        private static readonly Dictionary<uint, HeldShipPlace> heldShipPlaces = new Dictionary<uint, HeldShipPlace>();
        // Ghost pid -> the hold of the listed ship (its own pid and launch). Lifetime: beside heldShipPlaces.
        private static readonly Dictionary<uint, ReFlyHoldEntry> heldShipByGhostPid = new Dictionary<uint, ReFlyHoldEntry>();
        private static readonly List<uint> heldShipScratch = new List<uint>();

        /// <summary>The surface place of the held ship drawn by ghost <paramref name="ghostPid"/>, when it stands on one.</summary>
        internal static bool TryGetHeldShipPlace(uint ghostPid, out HeldShipPlace place)
        {
            return heldShipPlaces.TryGetValue(ghostPid, out place);
        }

        private static void ForgetHeldShips()
        {
            heldShipPids.Clear();
            heldShipPlaces.Clear();
            heldShipByGhostPid.Clear();
        }

        /// <summary>
        /// Is the map vessel under chain key <paramref name="pid"/> a held ship's, not a ghost chain's stand-in?
        /// Both use the ship's own pid as their key, and only one of them is there at a time.
        /// </summary>
        internal static bool IsHeldShipListed(uint pid)
        {
            return heldShipPids.ContainsKey(pid)
                && vesselsByChainPid.TryGetValue(pid, out Vessel vessel) && !ReferenceEquals(vessel, null)
                && heldShipByGhostPid.ContainsKey(vessel.persistentId);
        }

        /// <summary>Was the held ship <paramref name="pid"/> refused a map vessel, so nothing of the hold shows it on the map?</summary>
        internal static bool IsHeldShipRefused(uint pid)
        {
            return heldShipPids.ContainsKey(pid) && !IsHeldShipListed(pid);
        }

        /// <summary>
        /// The key of a held ship's map vessel: the one it has, else its pid when that is free, else, when another launch
        /// of the same craft has the pid (they share the number of the craft file), a number no ship uses. Zero while
        /// the pid is taken by the ghost chain of this very ship, which shows it: the hold waits for that one.
        /// <paramref name="takenLaunch"/>: the launch behind a map vessel that is no held ship's, or null when unknown. Pure.
        /// </summary>
        internal static uint HeldShipKeyFor(ReFlyHoldEntry entry, IReadOnlyDictionary<uint, ReFlyHoldEntry> listed,
            Func<uint, bool> isTaken, Func<uint, string> takenLaunch)
        {
            uint own = ListedKeyOf(entry.Pid, entry.LaunchGuid, listed);
            if (own != 0u)
                return own;
            if (!listed.ContainsKey(entry.Pid))
            {
                if (!isTaken(entry.Pid))
                    return entry.Pid;
                if (!VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(takenLaunch(entry.Pid), entry.LaunchGuid))
                    return 0u;
            }
            return FreeHeldShipKey(listed, isTaken);
        }

        /// <summary>
        /// A ghost chain is about to get its own map vessel, and a held ship of another launch of the same craft is
        /// listed under the number they share: the held ship's goes under a free one, as it would have had the chain
        /// been there first (<see cref="HeldShipKeyFor"/>). Only the key changes, not the vessel. The chain's own
        /// held ship keeps it, and shows the chain. Returns whether it moved.
        /// </summary>
        internal static bool GiveChainItsNumber(GhostChain chain)
        {
            uint pid = chain.OriginalVesselPid;
            if (!IsHeldShipListed(pid))
                return false;
            ReFlyHoldEntry held = heldShipPids[pid];
            if (!VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(held.LaunchGuid, chain.LaunchGuid))
                return false;
            uint free = FreeHeldShipKey(heldShipPids, IsChainKeyTaken);
            heldShipPids.Remove(pid);
            heldShipPids[free] = held;
            vesselsByChainPid[free] = vesselsByChainPid[pid];
            vesselsByChainPid.Remove(pid);
            ParsekLog.Info(Tag, string.Format(ic,
                "Held ship makes room on the map for a ghost chain of another launch: pid={0} held launch={1} ghostPid={2} " +
                "chain launch={3}", pid, held.LaunchGuid, vesselsByChainPid[free].persistentId, chain.LaunchGuid));
            return true;
        }

        private static uint FreeHeldShipKey(IReadOnlyDictionary<uint, ReFlyHoldEntry> listed, Func<uint, bool> isTaken)
        {
            uint key = uint.MaxValue;
            while (listed.ContainsKey(key) || isTaken(key))
                key--;
            return key;
        }

        private static uint ListedKeyOf(uint pid, string launchGuid, IReadOnlyDictionary<uint, ReFlyHoldEntry> listed)
        {
            foreach (KeyValuePair<uint, ReFlyHoldEntry> kv in listed)
                if (kv.Value.Pid == pid
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(kv.Value.LaunchGuid, launchGuid))
                    return kv.Key;
            return 0u;
        }

        /// <summary>
        /// The key of the map vessel that shows the ship (<paramref name="pid"/>, <paramref name="launchGuid"/>) now,
        /// as a held ship's or a ghost chain's: zero when the number belongs to another launch of its craft. Every
        /// reader that goes from a drawn stand-in to its map vessel asks here, never by the number alone. Pure.
        /// </summary>
        internal static uint ShownKeyOf(uint pid, string launchGuid, IReadOnlyDictionary<uint, ReFlyHoldEntry> listed,
            Func<uint, string> takenLaunch)
        {
            uint own = ListedKeyOf(pid, launchGuid, listed);
            if (own != 0u)
                return own;
            return listed.ContainsKey(pid)
                || VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(takenLaunch(pid), launchGuid) ? 0u : pid;
        }

        /// <summary>The map vessel of the stand-in drawn for this launch, or null when the map shows none.</summary>
        internal static Vessel MapVesselOfStandIn(uint pid, string launchGuid)
        {
            uint key = ShownKeyOf(pid, launchGuid, heldShipPids, LaunchOfChainStandIn);
            return key == 0u ? null : GetGhostVessel(key);
        }

        private static readonly Func<uint, bool> IsChainKeyTaken = key => vesselsByChainPid.ContainsKey(key);
        private static readonly Func<uint, string> LaunchOfChainStandIn = key =>
            lastKnownByChainPid.TryGetValue(key, out LastKnownGhostFrame last) ? last.LaunchGuid : null;

        /// <summary>
        /// Why the map does not show the held ship of <paramref name="hold"/> now, or null when it
        /// does: the flight scene's own hold rule (<see cref="ClaimedVesselHoldGhost.DecideHideReason"/>), until
        /// <see cref="HiddenFlightLookPast.HeldShipStandsUntil"/>, and
        /// never beside the real ship. Its two questions are each asked with the ship's pid and launch guid.
        /// </summary>
        internal static string DecideHeldShipHideReason(
            RewindVesselHold.Hold hold, double currentUT,
            Func<uint, string, bool> isInTheWorld, Func<uint, string, bool> isDrawnByARecording)
        {
            ReFlyHoldEntry entry = hold?.Entry;
            if (entry == null || entry.Pid == 0u)
                return "no-hold";
            if (isInTheWorld != null && isInTheWorld(entry.Pid, entry.LaunchGuid))
                return "real-ship-there";
            return ClaimedVesselHoldGhost.DecideHideReason(
                hasSnapshot: hold.Snapshot != null, chainActive: true, currentUT: currentUT,
                firstClaimUT: HiddenFlightLookPast.HeldShipStandsUntil(entry, currentUT),
                coveredByRecording: isDrawnByARecording != null && isDrawnByARecording(entry.Pid, entry.LaunchGuid));
        }

        /// <summary>
        /// A recording of the held ship (<paramref name="pid"/>, <paramref name="launchGuid"/>), for its name only: it
        /// carries every rename, the rewind save's copy does not. Null for a ship with no recording of its own, and
        /// on any doubt about the launch, since a rename through it must never reach another ship. Pure.
        /// </summary>
        internal static Recording FindRecordingOfHeldShip(uint pid, string launchGuid, IReadOnlyList<Recording> rows)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                Recording rec = rows[i];
                if (rec != null && !rec.IsDebris && rec.VesselPersistentId == pid
                    && VesselLaunchIdentity.GuidsPositivelySameIdentity(rec.RecordedVesselGuid, launchGuid))
                    return rec;
            }
            return null;
        }

        /// <summary>The recording that names the held ship ghost <paramref name="ghostPid"/> stands for, or null.</summary>
        internal static Recording RecordingOfHeldShipGhost(uint ghostPid)
        {
            return heldShipByGhostPid.TryGetValue(ghostPid, out ReFlyHoldEntry entry)
                ? FindRecordingOfHeldShip(entry.Pid, entry.LaunchGuid, RecordingStore.CommittedRecordings)
                : null;
        }

        /// <summary>
        /// The stand-in a held ship's map vessel is built from: its name (<paramref name="shownName"/> when one of its
        /// recordings has it), and the rewind save's copy for its type icon. No recording id, because no recording
        /// draws it. Pure.
        /// </summary>
        internal static Recording BuildHeldShipStandIn(RewindVesselHold.Hold hold, string shownName = null)
        {
            string name = shownName ?? hold.VesselName ?? hold.Snapshot?.GetValue("name");
            return new Recording
            {
                RecordingId = null,
                VesselName = name,
                RecordedVesselName = name,
                VesselPersistentId = hold.Entry.Pid,
                VesselSnapshot = hold.Snapshot,
            };
        }

        /// <summary>
        /// Tracking Station: lists every held ship (<see cref="RewindVesselHold.Holds"/>) from the rewind until the
        /// flight that takes it, and takes it off the list then. Runs after the recordings' own ghosts of the tick.
        /// </summary>
        private static void UpdateTrackingStationHeldShips(double currentUT)
        {
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            if (holds.Count == 0 && heldShipPids.Count == 0)
                return;
            IReadOnlyList<Recording> ers = null;
            bool Drawn(uint pid, string guid)
            {
                if (ers == null) ers = EffectiveState.ComputeERS();
                return ClaimedVesselHoldGhost.CoveredByRecording(pid, guid, ers, currentUT)
                    || HasRecordingMapVesselOfShip(pid, guid);
            }

            UpdateHeldShips(holds, currentUT, Drawn, HeldInTrackingStation);
        }

        internal const string HeldInTrackingStation = "in the Tracking Station";
        internal const string HeldOnFlightMap = "on the flight map";

        /// <summary>
        /// Flight: gives every ship the scene draws a stand-in ghost for (<paramref name="shown"/>, the ones
        /// before their first claim that no recording draws) its map vessel too, and takes it away with the
        /// ghost, or once a recording's map ghost is the ship (<paramref name="drawnOnMap"/>). Without it such
        /// a ship was in the world in 3D and nowhere on the map (todo WAITING-SHIP-DARK-ON-THE-MAP).
        /// </summary>
        internal static void UpdateFlightMapHeldShips(
            IReadOnlyList<RewindVesselHold.Hold> shown, double currentUT, Func<uint, string, bool> drawnOnMap)
        {
            if (shown.Count == 0 && heldShipPids.Count == 0)
                return;
            UpdateHeldShips(shown, currentUT, drawnOnMap, HeldOnFlightMap);
        }

        /// <summary>Does the map vessel of a recording stand for this ship now (<see cref="IsShipDrawnByARecordingGhost"/>)?</summary>
        internal static bool HasRecordingMapVesselOfShip(uint pid, string launchGuid)
        {
            return IsShipDrawnByARecordingGhost(pid, launchGuid, vesselsByRecordingIndex.Keys, PlaybackRows.All, IsMapLoopMember);
        }

        private static readonly Func<int, bool> IsMapLoopMember = row => mapLoopUnits != null && mapLoopUnits.IsMember(row);

        private static void UpdateHeldShips(IReadOnlyList<RewindVesselHold.Hold> holds, double currentUT,
            Func<uint, string, bool> drawn, string where)
        {
            heldShipScratch.Clear();
            heldShipScratch.AddRange(heldShipPids.Keys);
            for (int i = 0; i < holds.Count; i++)
            {
                RewindVesselHold.Hold hold = holds[i];
                if (hold?.Entry == null || hold.Entry.Pid == 0u)
                    continue;
                uint key = HeldShipKeyFor(hold.Entry, heldShipPids, IsChainKeyTaken, LaunchOfChainStandIn);
                string hide = DecideHeldShipHideReason(
                    hold, currentUT, GhostPlaybackLogic.RealVesselOfLaunchExists, drawn);
                if (hide == null)
                {
                    heldShipScratch.Remove(key);
                    if (key != 0u && !vesselsByChainPid.ContainsKey(key))
                        CreateHeldShipVessel(hold, key, currentUT, where);
                }
                else if (heldShipPids.ContainsKey(key))
                {
                    heldShipScratch.Remove(key);
                    RemoveHeldShipVessel(key, hide);
                }
            }
            for (int i = 0; i < heldShipScratch.Count; i++)
                RemoveHeldShipVessel(heldShipScratch[i], "hold-dropped");
            heldShipScratch.Clear();
        }

        /// <summary>
        /// Does the map ghost of a recording stand for the ship (<paramref name="pid"/>, <paramref name="launchGuid"/>)
        /// already, inside its window or waiting past its end? A looped ghost shows an old flight, not the ship, and
        /// so does a member of a looped mission (<paramref name="isLoopMember"/>), whose map vessel stays while
        /// it is hidden between two runs. Pure.
        /// </summary>
        internal static bool IsShipDrawnByARecordingGhost(
            uint pid, string launchGuid, IEnumerable<int> shownRows, IReadOnlyList<Recording> rows,
            Func<int, bool> isLoopMember)
        {
            foreach (int row in shownRows)
            {
                Recording rec = row >= 0 && row < rows.Count ? rows[row] : null;
                if (rec != null && !rec.LoopPlayback && !isLoopMember(row)
                    && VesselLaunchIdentity.HeldShipIsRecordedShip(
                        rec.VesselPersistentId, rec.RecordedVesselGuid, pid, launchGuid))
                    return true;
            }
            return false;
        }

        private static void RemoveHeldShipVessel(uint key, string reason)
        {
            // A refused ship has none of its own: the map vessel under its key is then a ghost chain's.
            bool listed = IsHeldShipListed(key);
            heldShipPids.Remove(key);
            if (listed)
                RemoveGhostVessel(key, "held-ship " + reason);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CreateHeldShipVessel(RewindVesselHold.Hold hold, uint key, double currentUT, string where)
        {
            uint pid = hold.Entry.Pid;
            // A copy that cannot be drawn is refused once, not on every tick: a listed ship leaves this set with
            // its vessel (RemoveGhostVessel), a refused one stays in it until its hold goes.
            if (heldShipPids.ContainsKey(key))
                return;
            heldShipPids[key] = hold.Entry;
            string refusal = null;
            Vessel vessel = null;
            CelestialBody body = null;
            if (!ClaimedVesselHoldGhost.TryReadPose(hold.Snapshot, out ClaimedVesselHoldPose pose)
                || FlightGlobals.Bodies == null || pose.BodyIndex >= FlightGlobals.Bodies.Count)
            {
                refusal = "snapshot-pose-unreadable";
            }
            else
            {
                body = FlightGlobals.Bodies[pose.BodyIndex];
                try
                {
                    Orbit orbit = pose.Landed
                        ? HeldShipCarrierOrbit(body, pose, currentUT)
                        : new OrbitSnapshot(hold.Snapshot.GetNode("ORBIT")).Load();
                    if (OrbitReseed.HasNonFiniteOrbitElement(orbit, out string nonFinite))
                        refusal = "orbit-not-finite " + nonFinite;
                    else
                        vessel = BuildAndLoadGhostProtoVesselCore(
                            BuildHeldShipStandIn(hold, FindRecordingOfHeldShip(
                                pid, hold.Entry.LaunchGuid, RecordingStore.CommittedRecordings)?.VesselName), orbit, body,
                            string.Format(ic, "held ship pid={0}", pid),
                            pose.Landed ? "held-surface" : "held-orbit",
                            string.Format(ic, "firstClaimUT={0:F1} evidence={1}", hold.Entry.FirstClaimUT, hold.Entry.Evidence));
                }
                catch (Exception ex)
                {
                    refusal = "threw " + ParsekLog.DescribeException(ex);
                }
            }
            if (vessel == null)
            {
                ParsekLog.Warn(Tag, string.Format(ic,
                    "Held ship not listed {3}: pid={0} name='{1}' reason={2}",
                    pid, hold.VesselName ?? "(unnamed)", refusal ?? "ghost-build-failed", where));
                return;
            }

            vesselsByChainPid[key] = vessel;
            heldShipByGhostPid[vessel.persistentId] = hold.Entry;
            lifecycleCreatedThisTick++;
            if (pose.Landed)
            {
                placedCarrierGhostPids.Add(vessel.persistentId);
                heldShipPlaces[vessel.persistentId] = new HeldShipPlace
                    { Body = body, Lat = pose.Lat, Lon = pose.Lon, Alt = pose.Alt };
            }
            EnsureGhostOrbitRenderers();
            ParsekLog.Info(Tag, string.Format(ic,
                "Held ship listed {7}: pid={0} name='{1}' ghostPid={2} source={3} body={4} firstClaimUT={5:F1} UT={6:F1}" +
                (key != pid ? " (beside another launch of its craft)" : ""),
                pid, hold.VesselName ?? "(unnamed)", vessel.persistentId,
                pose.Landed ? "snapshot-surface" : "snapshot-orbit", body.name, hold.Entry.FirstClaimUT, currentUT, where));
        }

        // A ship on the ground has no orbit: its map vessel gets the finite carrier every Placed ghost gets.
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static Orbit HeldShipCarrierOrbit(CelestialBody body, ClaimedVesselHoldPose pose, double ut)
        {
            Vector3d worldPos = body.GetWorldSurfacePosition(pose.Lat, pose.Lon, pose.Alt);
            Vector3d seed = GhostIconPlacement.ComputeCarrierSeedVelocity(
                worldPos - body.position, Vector3d.zero, body.angularVelocity, out _);
            var orbit = new Orbit();
            OrbitReseed.FromWorldPosAndRecordedVelocity(orbit, body, worldPos, seed, ut);
            return orbit;
        }
    }
}
