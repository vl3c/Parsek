// [ERS-exempt] The name of a held ship is looked up on any committed recording of its launch, superseded ones
// included: every one of them carries the ship's shown name (physical-identity correlation).
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Parsek
{
    // The ships a plain rewind holds back for a later saved flight (RewindVesselHold), as Tracking
    // Station ghosts (flight recorder design 14.1). They have no recording of their own to play until
    // that flight takes them, so their map vessel is built from the rewind save's copy: in orbit it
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

        // The held ships shown now, or refused: their pid (the key of vesselsByChainPid), and, by ghost pid,
        // the place of those on the ground. Lifetime: the map vessels' own (cleared beside them).
        private static readonly HashSet<uint> heldShipPids = new HashSet<uint>();
        private static readonly Dictionary<uint, HeldShipPlace> heldShipPlaces = new Dictionary<uint, HeldShipPlace>();
        // Ghost pid -> the listed ship's own pid. Lifetime: beside heldShipPlaces.
        private static readonly Dictionary<uint, uint> heldShipPidByGhostPid = new Dictionary<uint, uint>();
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
            heldShipPidByGhostPid.Clear();
        }

        /// <summary>
        /// Why the Tracking Station does not list the held ship of <paramref name="hold"/> now, or null when it
        /// does: the flight scene's own hold rule (<see cref="ClaimedVesselHoldGhost.DecideHideReason"/>), and
        /// never beside the real ship. Pure over its two questions, each asked with the ship's pid and launch guid.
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
                firstClaimUT: entry.FirstClaimUT,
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
            if (!heldShipPidByGhostPid.TryGetValue(ghostPid, out uint shipPid))
                return null;
            IReadOnlyList<RewindVesselHold.Hold> holds = RewindVesselHold.Holds;
            for (int i = 0; i < holds.Count; i++)
            {
                ReFlyHoldEntry entry = holds[i]?.Entry;
                if (entry != null && entry.Pid == shipPid)
                    return FindRecordingOfHeldShip(entry.Pid, entry.LaunchGuid, RecordingStore.CommittedRecordings);
            }
            return null;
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
                    || IsShipDrawnByARecordingGhost(pid, guid, vesselsByRecordingIndex.Keys, PlaybackRows.All);
            }

            heldShipScratch.Clear();
            heldShipScratch.AddRange(heldShipPids);
            for (int i = 0; i < holds.Count; i++)
            {
                RewindVesselHold.Hold hold = holds[i];
                string hide = DecideHeldShipHideReason(
                    hold, currentUT, GhostPlaybackLogic.RealVesselOfLaunchExists, Drawn);
                if (hide == null)
                {
                    uint pid = hold.Entry.Pid;
                    heldShipScratch.Remove(pid);
                    if (!vesselsByChainPid.ContainsKey(pid))
                        CreateHeldShipVessel(hold, currentUT);
                }
                else if (hold?.Entry != null && heldShipPids.Contains(hold.Entry.Pid))
                {
                    heldShipScratch.Remove(hold.Entry.Pid);
                    RemoveHeldShipVessel(hold.Entry.Pid, hide);
                }
            }
            for (int i = 0; i < heldShipScratch.Count; i++)
                RemoveHeldShipVessel(heldShipScratch[i], "hold-dropped");
            heldShipScratch.Clear();
        }

        /// <summary>
        /// Does the map ghost of a recording stand for the ship (<paramref name="pid"/>, <paramref name="launchGuid"/>)
        /// already, inside its window or waiting past its end? Pure.
        /// </summary>
        internal static bool IsShipDrawnByARecordingGhost(
            uint pid, string launchGuid, IEnumerable<int> shownRows, IReadOnlyList<Recording> rows)
        {
            foreach (int row in shownRows)
            {
                Recording rec = row >= 0 && row < rows.Count ? rows[row] : null;
                if (rec != null && rec.VesselPersistentId == pid && !rec.LoopPlayback
                    && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(rec.RecordedVesselGuid, launchGuid))
                    return true;
            }
            return false;
        }

        private static void RemoveHeldShipVessel(uint pid, string reason)
        {
            heldShipPids.Remove(pid);
            if (vesselsByChainPid.ContainsKey(pid))
                RemoveGhostVessel(pid, "held-ship " + reason);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        private static void CreateHeldShipVessel(RewindVesselHold.Hold hold, double currentUT)
        {
            uint pid = hold.Entry.Pid;
            // A copy that cannot be drawn is refused once, not on every tick: a listed ship leaves this set with
            // its vessel (RemoveGhostVessel), a refused one stays in it until its hold goes.
            if (!heldShipPids.Add(pid))
                return;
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
                    "Held ship not listed in the Tracking Station: pid={0} name='{1}' reason={2}",
                    pid, hold.VesselName ?? "(unnamed)", refusal ?? "ghost-build-failed"));
                return;
            }

            vesselsByChainPid[pid] = vessel;
            heldShipPidByGhostPid[vessel.persistentId] = pid;
            lifecycleCreatedThisTick++;
            if (pose.Landed)
            {
                placedCarrierGhostPids.Add(vessel.persistentId);
                heldShipPlaces[vessel.persistentId] = new HeldShipPlace
                    { Body = body, Lat = pose.Lat, Lon = pose.Lon, Alt = pose.Alt };
            }
            EnsureGhostOrbitRenderers();
            ParsekLog.Info(Tag, string.Format(ic,
                "Held ship listed in the Tracking Station: pid={0} name='{1}' ghostPid={2} source={3} body={4} firstClaimUT={5:F1} UT={6:F1}",
                pid, hold.VesselName ?? "(unnamed)", vessel.persistentId,
                pose.Landed ? "snapshot-surface" : "snapshot-orbit", body.name, hold.Entry.FirstClaimUT, currentUT));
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
