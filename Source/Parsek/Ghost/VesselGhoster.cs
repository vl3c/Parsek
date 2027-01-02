using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Manages the real→ghost vessel lifecycle: snapshot, despawn, create ghost GO,
    /// and spawn final-form vessels at chain tips.
    /// </summary>
    internal class VesselGhoster
    {
        private const string Tag = "Ghoster";
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;

        /// <summary>Padding in meters added to each side of spawn AABB for collision check.</summary>
        internal const float SpawnCollisionPadding = 5f;

        private Dictionary<uint, GhostedVesselInfo> ghostedVessels =
            new Dictionary<uint, GhostedVesselInfo>();

        /// <summary>
        /// Tracks the state of a single ghosted vessel: its captured snapshot,
        /// the ghost visual GO (may be null), and identifying info.
        /// </summary>
        internal class GhostedVesselInfo
        {
            public uint vesselPid;
            public string vesselName;
            public ConfigNode snapshot;   // captured via TryBackupSnapshot before despawn
            public GameObject ghostGO;    // ghost visual (may be null if build failed/deferred)
        }

        // --- Core lifecycle ---

        /// <summary>
        /// A claimed vessel as <see cref="GhostVessel"/> sees it: its name, the snapshot taken
        /// before the despawn, and the removal surface. Lets the despawn run headless in tests.
        /// </summary>
        internal sealed class ClaimedVesselForGhosting
        {
            internal string Name;
            internal ConfigNode Snapshot;
            internal IClaimedVesselRemovalTarget Target;
            // The seamed vessel's launch guid ("N" form; null = unknown), read by the chain
            // feed's launch-identity check.
            internal string LaunchGuid;
        }

        /// <summary>Test seam replacing the live vessel lookup and snapshot (null = not found).</summary>
        internal static Func<uint, ClaimedVesselForGhosting> ResolveClaimedVesselForTesting;

        /// <summary>
        /// Snapshot the real vessel, despawn it, create ghost GO.
        /// Returns true on success. On failure, vessel is left untouched.
        /// <para><paramref name="reFlyVesselPid"/> is the live Re-Fly session's vessel (0 when no
        /// session is live): it is never despawned (<see cref="ResolveChainGhostExemption"/>).</para>
        /// </summary>
        internal bool GhostVessel(uint vesselPid, uint reFlyVesselPid = 0u)
        {
            if (!ShouldAttemptGhosting(vesselPid, true))
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic, "GhostVessel guard: pid={0} — ShouldAttemptGhosting=false", vesselPid));
                return false;
            }

            if (ResolveChainGhostExemption(vesselPid, reFlyVesselPid) != null)
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "GhostVessel refused: pid={0} is the live Re-Fly session's vessel - left live",
                        vesselPid));
                return false;
            }

            if (ResolveClaimedVesselForTesting != null)
            {
                ClaimedVesselForGhosting seamed = ResolveClaimedVesselForTesting(vesselPid);
                if (seamed == null)
                    return false;
                return GhostResolvedVessel(vesselPid, seamed.Name ?? "(unnamed)", seamed.Snapshot, seamed.Target);
            }

            return GhostLiveVessel(vesselPid);
        }

        private bool GhostLiveVessel(uint vesselPid)
        {
            // Find vessel via PID
            Vessel vessel = FlightRecorder.FindVesselByPid(vesselPid);
            if (vessel == null)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(ic, "GhostVessel: pid={0} — vessel not found via FindVesselByPid", vesselPid));
                return false;
            }

            string vesselName = vessel.vesselName ?? "(unnamed)";

            // Capture snapshot before despawn
            ConfigNode snapshot = FlightRecorder.TryBackupSnapshot(vessel);
            if (snapshot == null)
            {
                ParsekLog.Error(Tag,
                    string.Format(ic, "GhostVessel: pid={0} name={1} — snapshot capture failed", vesselPid, vesselName));
                return false;
            }

            // Take the ProtoVessel out of the flight state too. In FLIGHT that list is the
            // scene's load-time copy and Die() leaves it alone, so the despawned vessel would
            // still read as present to the chain-tip source adoption (ProtoVesselExists),
            // which then adopts a dead vessel instead of spawning the tip.
            var flightState = HighLogic.CurrentGame != null ? HighLogic.CurrentGame.flightState : null;
            return GhostResolvedVessel(
                vesselPid, vesselName, snapshot,
                new LiveClaimedVesselRemovalTarget(
                    vessel, vessel.protoVessel, flightState != null ? flightState.protoVessels : null));
        }

        private bool GhostResolvedVessel(
            uint vesselPid, string vesselName, ConfigNode snapshot, IClaimedVesselRemovalTarget target)
        {
            ParsekLog.Info(Tag,
                string.Format(ic, "Ghosting vessel: pid={0} name={1} — snapshot captured, despawning",
                    vesselPid, vesselName));

            // Despawn the real vessel with its crew taken off first: Die() on an unloaded
            // vessel kills everyone aboard (stock MurderCrew), and a claimed vessel is held
            // back, not destroyed.
            try
            {
                ClaimedVesselRemoval.Remove(target, "ghost-chain");
            }
            catch (Exception ex)
            {
                ParsekLog.Error(Tag,
                    string.Format(ic,
                        "Ghost conversion FAILED: pid={0} name={1} — despawn exception: {2}. Attempting restore from snapshot.",
                        vesselPid, vesselName, ex.Message));
                try
                {
                    if (VesselSpawner.MaterializedSourceVesselExists(vesselPid))
                    {
                        ParsekLog.Info(Tag,
                            string.Format(ic,
                                "Restore from snapshot skipped after despawn failure: source vessel pid={0} still exists",
                                vesselPid));
                    }
                    else
                    {
                        // The snapshot names the owner in a seat his stand-in sat in.
                        VesselSpawner.SeatRecordedCrew(snapshot, Tag,
                            string.Format(ic, "put-back ship pid={0} ({1})", vesselPid, vesselName));
                        VesselSpawner.RespawnVessel(snapshot, preserveIdentity: true, stayedInWorld: true);
                        ParsekLog.Info(Tag,
                            string.Format(ic, "Vessel restored from snapshot after despawn failure: pid={0}", vesselPid));
                    }
                }
                catch (Exception restoreEx)
                {
                    ParsekLog.Error(Tag,
                        string.Format(ic,
                            "Vessel restore ALSO FAILED: pid={0} — {1}. Player should reload quicksave.",
                            vesselPid, restoreEx.Message));
                }
                return false;
            }

            // Create tracking entry
            var info = new GhostedVesselInfo
            {
                vesselPid = vesselPid,
                vesselName = vesselName,
                snapshot = snapshot,
                ghostGO = null // Ghost GO creation deferred to 6b-4
            };
            ghostedVessels[vesselPid] = info;

            // Ghost GO creation placeholder — actual visual from non-Recording snapshot
            // is complex and requires ParsekFlight integration. Deferred to Task 6b-4.
            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "Ghost GO creation deferred to 6b-4 for pid={0} name={1}", vesselPid, vesselName));

            ParsekLog.Info(Tag,
                string.Format(ic, "Vessel ghosted: pid={0} name={1}", vesselPid, vesselName));

            return true;
        }

        /// <summary>
        /// Tracks a held-back vessel that is already gone from the world (a Re-Fly invoke hold
        /// after a reload: the hold despawned it before the save was written), with
        /// <paramref name="snapshot"/> as the shape its hold ghost draws. Nothing is despawned.
        /// Returns false when the pid is zero, the snapshot is missing or the pid is already tracked.
        /// </summary>
        internal bool TrackHeldVesselWithoutLiveVessel(uint vesselPid, string vesselName, ConfigNode snapshot)
        {
            if (vesselPid == 0u || snapshot == null || ghostedVessels.ContainsKey(vesselPid))
                return false;
            ghostedVessels[vesselPid] = new GhostedVesselInfo
            {
                vesselPid = vesselPid,
                vesselName = vesselName ?? "(unnamed)",
                snapshot = snapshot,
                ghostGO = null
            };
            ParsekLog.Info(Tag,
                string.Format(ic, "Held vessel tracked without a live vessel: pid={0} name={1}",
                    vesselPid, vesselName ?? "(unnamed)"));
            return true;
        }

        /// <summary>
        /// Is this vessel currently ghosted?
        /// </summary>
        internal bool IsGhosted(uint vesselPid)
        {
            return ghostedVessels.ContainsKey(vesselPid);
        }

        /// <summary>
        /// The launch guid ("N" form) of a ghosted vessel, read from the snapshot taken before
        /// its despawn; null when it is not ghosted or the snapshot carries none.
        /// </summary>
        internal string GhostedLaunchGuidOrNull(uint vesselPid)
        {
            GhostedVesselInfo info = GetGhostedInfo(vesselPid);
            return info != null ? VesselLaunchIdentity.TryReadVesselGuid(info.snapshot) : null;
        }

        /// <summary>
        /// Get the info for a ghosted vessel (null if not ghosted).
        /// </summary>
        internal GhostedVesselInfo GetGhostedInfo(uint vesselPid)
        {
            GhostedVesselInfo info;
            if (ghostedVessels.TryGetValue(vesselPid, out info))
                return info;
            return null;
        }

        /// <summary>
        /// Spawn the final-form vessel at chain tip, destroy ghost GO.
        /// Returns the spawned vessel's PID (0 on failure).
        /// If spawn is blocked by collision, sets chain.SpawnBlocked and returns 0.
        /// </summary>
        internal uint SpawnAtChainTip(GhostChain chain, bool allowExistingSourceDuplicate = false)
        {
            if (!CanSpawnAtChainTip(chain))
            {
                ParsekLog.Warn(Tag, "SpawnAtChainTip guard: CanSpawnAtChainTip=false");
                return 0;
            }

            // Find the tip recording from committed recordings
            string tipId = chain.TipRecordingId;
            Recording tipRecording = FindTipRecording(tipId);
            ConfigNode vesselSnapshot = tipRecording?.VesselSnapshot;
            string vesselName = tipRecording?.VesselName;
            allowExistingSourceDuplicate = allowExistingSourceDuplicate
                || VesselSpawner.ShouldAllowExistingSourceDuplicateForCurrentFlight(tipRecording);

            uint adoptedPid = TryAdoptExistingSourceForChainTip(
                chain,
                tipRecording,
                string.Format(ic, "chain tip '{0}'", tipId),
                allowExistingSourceDuplicate);
            if (adoptedPid != 0)
                return adoptedPid;

            if (RetireChainTipAtKscIfEnded(chain, tipRecording))
                return 0;

            if (vesselSnapshot == null)
            {
                ParsekLog.Error(Tag,
                    string.Format(ic,
                        "SpawnAtChainTip: tip recording '{0}' has no VesselSnapshot — cannot spawn",
                        tipId));
                return 0;
            }

            TrajectoryPoint? tipPoint = tipRecording != null && tipRecording.Points != null && tipRecording.Points.Count > 0
                ? (TrajectoryPoint?)tipRecording.Points[tipRecording.Points.Count - 1]
                : null;
            double spawnUT = Planetarium.GetUniversalTime();
            if (StopChainTipSpawnForTerminalOrbitVerdict(chain, tipRecording, spawnUT, "chain-tip"))
                return 0;

            // An orbiting tip spawns at its recorded terminal orbit propagated to spawnUT,
            // not at the snapshot position: resolve that state first so the collision check
            // tests the place the vessel will appear (the end-of-recording spawn does the same).
            CelestialBody spawnBody = tipPoint.HasValue
                ? VesselSpawner.ResolveSpawnBody(tipRecording, tipPoint, spawnUT)
                : null;
            bool haveOrbitalSpawnState = false;
            double orbitLat = 0.0, orbitLon = 0.0, orbitAlt = 0.0;
            Vector3d orbitalSpawnVelocity = Vector3d.zero;
            Orbit orbitalSpawnOrbit = null;
            if (tipPoint.HasValue
                && spawnBody != null
                && VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(tipRecording)
                && VesselSpawner.TryResolveRecordedTerminalOrbitSpawnState(
                    tipRecording,
                    spawnBody,
                    spawnUT,
                    out orbitLat,
                    out orbitLon,
                    out orbitAlt,
                    out orbitalSpawnVelocity,
                    out orbitalSpawnOrbit))
            {
                haveOrbitalSpawnState = true;
            }

            // A tip that spawns on its recorded terminal orbit never falls back to a trajectory
            // point when that orbit cannot be resolved (the end-of-recording spawn refuses the
            // same way): an escape path refused before the spawn UT would otherwise
            // materialize mid-coast at the recording's end point (#45).
            if (StopChainTipForUnresolvedTerminalOrbit(
                    chain,
                    tipRecording,
                    spawnBody,
                    tipPoint.HasValue
                        && spawnBody != null
                        && VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(tipRecording),
                    haveOrbitalSpawnState,
                    spawnUT,
                    "chain-tip"))
                return 0;

            // Collision check: an orbital tip at its propagated position; otherwise the
            // snapshot lat/lon/alt (where RespawnVessel actually places the vessel), falling
            // back to trajectory/terminal position (#127).
            CelestialBody placeBody = tipPoint.HasValue
                ? spawnBody
                : VesselSpawner.ResolveSpawnBody(tipRecording, tipPoint, spawnUT);
            SpawnBox spawnBox = VesselSpawner.ResolveSpawnBox(
                tipRecording, vesselSnapshot, tipPoint, placeBody, haveOrbitalSpawnState);
            Vector3d spawnPos = haveOrbitalSpawnState
                ? spawnBody.GetWorldSurfacePosition(orbitLat, orbitLon, orbitAlt)
                : ResolveSpawnPosition(tipRecording, vesselSnapshot);
            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "SpawnAtChainTip: collision check for tip '{0}' at {1} position (ut={2})",
                    tipId,
                    haveOrbitalSpawnState ? "propagated-orbit" : "snapshot",
                    spawnUT.ToString("F2", ic)));
            var (overlap, distance, blockerName, _) = ResolveChainTipSpawnOverlap(
                tipRecording, placeBody, spawnUT, spawnBox, spawnPos, haveOrbitalSpawnState,
                ref orbitalSpawnOrbit, ref orbitalSpawnVelocity, ref orbitLat, ref orbitLon, ref orbitAlt);

            if (overlap)
            {
                double currentUT = Planetarium.GetUniversalTime();
                MarkSpawnBlocked(chain, currentUT, distance);
                ParsekLog.Info("SpawnCollision",
                    string.Format(ic,
                        "Spawn blocked: vessel={0} overlaps with {1} at {2}m",
                        vesselName ?? "(unknown)", blockerName ?? "(unknown)",
                        distance.ToString("F1", ic)));
                return 0;
            }

            uint spawnedPid;
            if (tipPoint.HasValue)
            {
                double spawnLat, spawnLon, spawnAlt;
                VesselSpawner.ResolveSpawnPosition(
                    tipRecording,
                    -1,
                    tipPoint.Value,
                    out spawnLat,
                    out spawnLon,
                    out spawnAlt);

                Vector3d spawnVelocity;
                Orbit orbitOverride = null;
                if (haveOrbitalSpawnState)
                {
                    spawnLat = orbitLat;
                    spawnLon = orbitLon;
                    spawnAlt = orbitAlt;
                    spawnVelocity = orbitalSpawnVelocity;
                    orbitOverride = orbitalSpawnOrbit;
                }
                else
                {
                    spawnVelocity = VesselSpawner.ResolveNoOverrideSpawnVelocity(
                        tipRecording,
                        tipPoint,
                        new Vector3d(
                            tipPoint.Value.velocity.x,
                            tipPoint.Value.velocity.y,
                            tipPoint.Value.velocity.z),
                        spawnBody,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        orbitOverride: null,
                        site: "chain-tip",
                        logContext: tipId);
                }

                if (!PassChainTipTerminalOrbitSafety(
                        chain, tipRecording, spawnBody, orbitOverride, spawnUT, spawnAlt, "chain-tip"))
                    return 0;

                spawnedPid = SpawnChainTipWithResolvedState(
                    tipRecording,
                    vesselSnapshot,
                    string.Format(ic, "chain tip '{0}'", tipId),
                    spawnUT,
                    spawnLat,
                    spawnLon,
                    spawnAlt,
                    spawnVelocity,
                    tipPoint,
                    spawnBody,
                    orbitOverride);
            }
            else if (VesselSpawner.TryAbandonChainTipForDeadCrew(
                tipRecording, ShipDamage.SnapshotAfterDamage(vesselSnapshot, tipRecording), string.Format(ic, "chain tip '{0}'", tipId)))
            {
                spawnedPid = 0;
            }
            else
            {
                spawnedPid = VesselSpawner.RespawnValidatedRecording(
                    tipRecording,
                    string.Format(ic, "chain tip '{0}'", tipId),
                    preserveIdentity: true,
                    allowExistingSourceDuplicate: allowExistingSourceDuplicate);
            }

            if (spawnedPid == 0)
            {
                if (IsChainTipSettledWithoutVessel(tipRecording))
                {
                    ParsekLog.Info(Tag,
                        string.Format(ic,
                            "SpawnAtChainTip: tip '{0}' settled as abandoned - no vessel created",
                            tipId));
                    return 0;
                }
                ParsekLog.Error(Tag,
                    string.Format(ic,
                        "SpawnAtChainTip: spawn path returned pid=0 for tip '{0}' — spawn failed",
                        tipId));
                return 0;
            }

            MarkChainTipRecordingSpawned(
                tipRecording,
                spawnedPid,
                string.Format(ic, "chain tip '{0}'", tipId));

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Chain tip spawn: pid={0} vessel={1} preserveIdentity=true — real vessel created parts={2}",
                    spawnedPid, vesselName ?? "(unknown)",
                    vesselSnapshot != null ? vesselSnapshot.GetNodes("PART").Length : -1));

            // Destroy ghost GO if it exists, and remove tracking entry
            ReleaseChainClaims(chain);

            return spawnedPid;
        }

        /// <summary>
        /// Called each frame for chains where SpawnBlocked == true.
        /// Propagates ghost position via GhostExtender, rechecks overlap.
        /// If clear: spawns at propagated position, clears SpawnBlocked, returns PID.
        /// If still blocked: returns 0.
        /// </summary>
        internal uint TrySpawnBlockedChain(
            GhostChain chain,
            double currentUT,
            bool allowExistingSourceDuplicate = false)
        {
            if (chain == null || !chain.SpawnBlocked)
            {
                ParsekLog.Verbose(Tag, "TrySpawnBlockedChain: chain is null or not blocked");
                return 0;
            }

            string tipId = chain.TipRecordingId;
            Recording tipRecording = FindTipRecording(tipId);
            if (tipRecording == null)
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic, "TrySpawnBlockedChain: tip recording '{0}' not found", tipId));
                EndCollisionBlockForNonCollisionFailure(chain, "tip-recording-not-found");
                return 0;
            }
            allowExistingSourceDuplicate = allowExistingSourceDuplicate
                || VesselSpawner.ShouldAllowExistingSourceDuplicateForCurrentFlight(tipRecording);

            uint adoptedPid = TryAdoptExistingSourceForChainTip(
                chain,
                tipRecording,
                string.Format(ic, "blocked chain tip '{0}'", tipId),
                allowExistingSourceDuplicate);
            if (adoptedPid != 0)
                return adoptedPid;

            if (RetireChainTipAtKscIfEnded(chain, tipRecording))
                return 0;

            if (StopChainTipSpawnForTerminalOrbitVerdict(chain, tipRecording, currentUT, "chain-tip-blocked"))
                return 0;

            ConfigNode vesselSnapshot = tipRecording.VesselSnapshot;
            if (vesselSnapshot == null)
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic, "TrySpawnBlockedChain: tip '{0}' has no VesselSnapshot", tipId));
                EndCollisionBlockForNonCollisionFailure(chain, "no-vessel-snapshot");
                return 0;
            }

            TrajectoryPoint? tipPoint = tipRecording.Points != null && tipRecording.Points.Count > 0
                ? (TrajectoryPoint?)tipRecording.Points[tipRecording.Points.Count - 1]
                : null;

            if (TrySpawnBlockedOrbitChainTip(chain, tipRecording, vesselSnapshot, tipPoint, currentUT,
                    out uint orbitTipPid))
                return orbitTipPid;

            // Propagate ghost position using GhostExtender
            Vector3d propagatedPos = ComputePropagatedPosition(tipRecording, currentUT);

            // Recheck overlap at propagated position
            CelestialBody placeBody = VesselSpawner.ResolveSpawnBody(tipRecording, tipPoint, currentUT);
            SpawnBox spawnBox = VesselSpawner.ResolveSpawnBox(
                tipRecording, vesselSnapshot, tipPoint, placeBody, placedByOrbit: false);
            var (overlap, distance, blockerName, _) = VesselSpawner.AskPlace(
                tipRecording, placeBody, vesselSnapshot, spawnBox, propagatedPos, "chain-tip-blocked");

            if (overlap)
            {
                double blockedDuration = currentUT - chain.BlockedSinceUT;

                // Trajectory walkback: if blocked for > 5s and blocker hasn't moved,
                // walk backward along the recorded trajectory to find a valid spawn position.
                // Skip walkback if already exhausted (entire trajectory was scanned with no valid spot).
                float distanceChange = Math.Abs(distance - chain.BlockedInitialDistance);
                if (ShouldRunWalkbackRescan(chain, CurrentRealTime())
                    && SpawnCollisionDetector.ShouldTriggerWalkback(
                        chain.BlockedSinceUT, currentUT, 5.0, distanceChange, 1.0f)
                    && tipRecording.Points != null && tipRecording.Points.Count > 1)
                {
                    uint walkbackResult = TryWalkbackSpawn(
                        chain,
                        tipRecording,
                        vesselSnapshot,
                        spawnBox,
                        blockerName,
                        allowExistingSourceDuplicate);
                    if (walkbackResult != 0)
                        return walkbackResult;
                }

                string exhaustedSuffix = chain.WalkbackExhausted ? " [walkback exhausted]" : "";
                ParsekLog.VerboseRateLimited("SpawnCollision", "blocked-recheck-" + chain.OriginalVesselPid,
                    string.Format(ic,
                        "Spawn still blocked: vessel={0} overlaps with {1} at {2}m (blocked {3}s){4}",
                        tipRecording.VesselName ?? "(unknown)", blockerName ?? "(unknown)",
                        distance.ToString("F1", ic), blockedDuration.ToString("F1", ic),
                        exhaustedSuffix));
                return 0;
            }

            // Overlap cleared — spawn at propagated position
            double clearDuration = currentUT - chain.BlockedSinceUT;
            ParsekLog.Info("SpawnCollision",
                string.Format(ic,
                    "Spawn cleared: vessel={0} — overlap resolved after {1}s",
                    tipRecording.VesselName ?? "(unknown)", clearDuration.ToString("F1", ic)));

            uint spawnedPid;
            CelestialBody spawnBody = VesselSpawner.ResolveSpawnBody(tipRecording, tipPoint, currentUT);
            if (spawnBody != null)
            {
                bool useRecordedTerminalOrbit = VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(tipRecording);
                double spawnLat = 0.0;
                double spawnLon = 0.0;
                double spawnAlt = 0.0;
                Vector3d spawnVelocity;
                Orbit orbitOverride = null;
                bool haveResolvedSpawnPosition = false;

                if (useRecordedTerminalOrbit
                    && VesselSpawner.TryResolveRecordedTerminalOrbitSpawnState(
                        tipRecording,
                        spawnBody,
                        currentUT,
                        out double orbitLat,
                        out double orbitLon,
                        out double orbitAlt,
                        out Vector3d orbitalSpawnVelocity,
                        out Orbit orbitalSpawnOrbit))
                {
                    spawnLat = orbitLat;
                    spawnLon = orbitLon;
                    spawnAlt = orbitAlt;
                    spawnVelocity = orbitalSpawnVelocity;
                    orbitOverride = orbitalSpawnOrbit;
                    haveResolvedSpawnPosition = true;
                }
                else
                {
                    if (StopChainTipForUnresolvedTerminalOrbit(
                            chain,
                            tipRecording,
                            spawnBody,
                            useRecordedTerminalOrbit,
                            orbitResolved: false,
                            currentUT,
                            "chain-tip-blocked"))
                        return 0;

                    if (propagatedPos.sqrMagnitude > 0.0 && !double.IsNaN(propagatedPos.x))
                    {
                        spawnBody.GetLatLonAlt(propagatedPos, out spawnLat, out spawnLon, out spawnAlt);
                        haveResolvedSpawnPosition = true;
                    }
                    else if (tipPoint.HasValue)
                    {
                        VesselSpawner.ResolveSpawnPosition(
                            tipRecording,
                            -1,
                            tipPoint.Value,
                            out spawnLat,
                            out spawnLon,
                            out spawnAlt);
                        haveResolvedSpawnPosition = true;
                        ParsekLog.Warn(Tag,
                            string.Format(ic,
                                "blocked chain tip '{0}': propagated position unavailable — using endpoint spawn state",
                                tipId));
                    }

                    spawnVelocity = tipPoint.HasValue
                        ? new Vector3d(
                            tipPoint.Value.velocity.x,
                            tipPoint.Value.velocity.y,
                            tipPoint.Value.velocity.z)
                        : Vector3d.zero;
                    if (haveResolvedSpawnPosition)
                    {
                        spawnVelocity = VesselSpawner.ResolveNoOverrideSpawnVelocity(
                            tipRecording,
                            tipPoint,
                            spawnVelocity,
                            spawnBody,
                            spawnLat,
                            spawnLon,
                            spawnAlt,
                            orbitOverride: null,
                            site: "chain-tip-blocked",
                            logContext: tipId);
                    }
                }

                if (haveResolvedSpawnPosition
                    && !PassChainTipTerminalOrbitSafety(
                        chain, tipRecording, spawnBody, orbitOverride, currentUT, spawnAlt,
                        "chain-tip-blocked"))
                    return 0;

                if (haveResolvedSpawnPosition)
                {
                    spawnedPid = SpawnChainTipWithResolvedState(
                        tipRecording,
                        vesselSnapshot,
                        string.Format(ic, "blocked chain tip '{0}'", tipId),
                        currentUT,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        spawnVelocity,
                        tipPoint,
                        spawnBody,
                        orbitOverride);
                }
                else
                {
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "blocked chain tip '{0}': propagated position and endpoint spawn state unavailable — falling back to validated snapshot respawn",
                            tipId));
                    spawnedPid = VesselSpawner.TryAbandonChainTipForDeadCrew(
                            tipRecording, ShipDamage.SnapshotAfterDamage(vesselSnapshot, tipRecording), string.Format(ic, "blocked chain tip '{0}'", tipId))
                        ? 0u
                        : VesselSpawner.RespawnValidatedRecording(
                            tipRecording,
                            string.Format(ic, "blocked chain tip '{0}'", tipId),
                            preserveIdentity: true,
                            currentUT: currentUT,
                            allowExistingSourceDuplicate: allowExistingSourceDuplicate);
                }
            }
            else
            {
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "blocked chain tip '{0}': could not resolve spawn body for propagated state — falling back to validated snapshot respawn",
                        tipId));
                spawnedPid = VesselSpawner.TryAbandonChainTipForDeadCrew(
                        tipRecording, ShipDamage.SnapshotAfterDamage(vesselSnapshot, tipRecording), string.Format(ic, "blocked chain tip '{0}'", tipId))
                    ? 0u
                    : VesselSpawner.RespawnValidatedRecording(
                        tipRecording,
                        string.Format(ic, "blocked chain tip '{0}'", tipId),
                        preserveIdentity: true,
                        currentUT: currentUT,
                        allowExistingSourceDuplicate: allowExistingSourceDuplicate);
            }

            return CompleteBlockedChainSpawn(chain, tipRecording, tipId, spawnedPid);
        }

        /// <summary>
        /// The tail of a blocked chain tip's spawn at a clear position: a pid 0 ends the
        /// collision block (logged as settled or failed); a vessel marks the tip spawned and
        /// releases the chain.
        /// </summary>
        private uint CompleteBlockedChainSpawn(GhostChain chain, Recording tipRecording, string tipId, uint spawnedPid)
        {
            if (spawnedPid == 0)
            {
                if (IsChainTipSettledWithoutVessel(tipRecording))
                {
                    ParsekLog.Info(Tag,
                        string.Format(ic,
                            "TrySpawnBlockedChain: tip '{0}' settled as abandoned - no vessel created",
                            tipId));
                }
                else
                {
                    ParsekLog.Error(Tag,
                        string.Format(ic,
                            "TrySpawnBlockedChain: spawn path returned pid=0 for tip '{0}' — spawn failed",
                            tipId));
                }
                EndCollisionBlockForNonCollisionFailure(chain, "spawn-failed-at-clear-position");
                return 0;
            }

            MarkChainTipRecordingSpawned(
                tipRecording,
                spawnedPid,
                string.Format(ic, "blocked chain tip '{0}'", tipId));

            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Blocked chain tip spawn: pid={0} vessel={1} preserveIdentity=true — spawned after collision cleared",
                    spawnedPid, tipRecording.VesselName ?? "(unknown)"));

            chain.SpawnBlocked = false;
            ReleaseChainClaims(chain);

            return spawnedPid;
        }

        /// <summary>
        /// The collision check of the first chain-tip attempt. A tip with no orbit override is
        /// checked at <paramref name="spawnPos"/>, a landed or splashed one by its own shape and against
        /// ships that are not loaded too (<see cref="VesselSpawner.AskPlace"/>); an orbital tip is placed by its orbit, so the
        /// orbit-route clearance moves it along that orbit or pushes it off a rock (owner ruling
        /// 2026-11-21), and only a tip with no clear spot within the bound reads as overlapping.
        /// </summary>
        private static (bool overlap, float distance, string blockerName, Vessel blocker) ResolveChainTipSpawnOverlap(
            Recording tip, CelestialBody body, double spawnUT, SpawnBox spawnBox, Vector3d spawnPos,
            bool orbital, ref Orbit orbit, ref Vector3d velocity, ref double lat, ref double lon, ref double alt)
        {
            if (!orbital)
                return VesselSpawner.AskPlace(tip, body, tip?.VesselSnapshot, spawnBox, spawnPos, "chain-tip");
            bool clear = ApplyChainTipOrbitClearance(tip, body, spawnUT, spawnBox, "chain-tip",
                ref orbit, ref velocity, ref lat, ref lon, ref alt, out string orbitBlocker);
            return clear
                ? (false, float.MaxValue, (string)null, (Vessel)null)
                : (true, 0f, orbitBlocker, (Vessel)null);
        }

        /// <summary>
        /// Orbit-route clearance of an orbital chain tip (owner ruling 2026-11-21, todo
        /// SPAWN-ORBITAL-WALKBACK-NOT-WHERE-IT-SPAWNS / SPAWN-RESTING-ON-ROCK): the tip is placed
        /// by its recorded terminal orbit, so a rock at the spawn point pushes it out with the
        /// rock's velocity and another loaded vessel moves it a little along its own orbit. A
        /// moved state replaces the orbit, velocity and coordinates (the caller's terminal-orbit
        /// safety check then reads the moved orbit). False, with the blocker's name, when no clear
        /// spot exists within the bound: the caller keeps the tip blocked and retries it.
        /// </summary>
        private static bool ApplyChainTipOrbitClearance(
            Recording tip, CelestialBody body, double spawnUT, SpawnBox spawnBox, string site,
            ref Orbit orbit, ref Vector3d velocity, ref double lat, ref double lon, ref double alt,
            out string blockerName)
        {
            string context = string.Format(ic, "tip '{0}' ({1})",
                tip?.RecordingId ?? "(null)", tip?.VesselName ?? "(unknown)");
            OrbitSpawnClearanceResult clearance = SpawnCollisionDetector.ResolveOrbitSpawnClearance(
                orbit, body, spawnUT, spawnBox, SpawnCollisionPadding, 0u, tip, site, context);
            blockerName = clearance.BlockerName;
            if (!clearance.CanSpawn)
                return false;
            if (!clearance.StateChanged)
                return true;

            orbit = clearance.Orbit;
            velocity = clearance.VelocityZup;
            body.GetLatLonAlt(clearance.WorldPos, out lat, out lon, out alt);
            ParsekLog.Info("SpawnCollision",
                string.Format(ic,
                    "Chain tip orbit spawn moved: site={0} {1} outcome={2} shift={3}m pushOut={4}m lat={5} lon={6} alt={7}",
                    site, context, clearance.Outcome,
                    clearance.ShiftMeters.ToString("F1", ic), clearance.PushOutMeters.ToString("F1", ic),
                    lat.ToString("F4", ic), lon.ToString("F4", ic), alt.ToString("F1", ic)));
            return true;
        }

        /// <summary>
        /// The blocked retry of an orbital chain tip: it re-runs the orbit-route clearance at
        /// the tip's recorded terminal orbit propagated to <paramref name="currentUT"/> (where it
        /// would spawn) instead of the ghost extender position and the trajectory walkback.
        /// Returns false, leaving the ordinary retry to run, for a tip that is not orbit-route or
        /// whose spawn body cannot be resolved; an unresolved orbit refuses the tip.
        /// </summary>
        private bool TrySpawnBlockedOrbitChainTip(
            GhostChain chain, Recording tipRecording, ConfigNode vesselSnapshot,
            TrajectoryPoint? tipPoint, double currentUT, out uint spawnedPid)
        {
            spawnedPid = 0;
            if (!VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(tipRecording))
                return false;
            CelestialBody spawnBody = VesselSpawner.ResolveSpawnBody(tipRecording, tipPoint, currentUT);
            if (spawnBody == null)
                return false;

            string tipId = chain.TipRecordingId;
            bool resolved = VesselSpawner.TryResolveRecordedTerminalOrbitSpawnState(
                tipRecording, spawnBody, currentUT,
                out double lat, out double lon, out double alt,
                out Vector3d velocity, out Orbit orbit);
            if (StopChainTipForUnresolvedTerminalOrbit(
                    chain, tipRecording, spawnBody, true, resolved, currentUT, "chain-tip-blocked"))
                return true;

            SpawnBox spawnBox = VesselSpawner.ResolveSpawnBox(
                tipRecording, vesselSnapshot, tipPoint, spawnBody, placedByOrbit: true);
            if (!ApplyChainTipOrbitClearance(
                    tipRecording, spawnBody, currentUT, spawnBox, "chain-tip-blocked",
                    ref orbit, ref velocity, ref lat, ref lon, ref alt, out string blockerName))
            {
                ParsekLog.VerboseRateLimited("SpawnCollision", "blocked-recheck-" + chain.OriginalVesselPid,
                    string.Format(ic,
                        "Spawn still blocked: vessel={0} overlaps with {1} (orbit spawn, no clear spot within {2}m along its orbit, blocked {3}s)",
                        tipRecording.VesselName ?? "(unknown)", blockerName ?? "(unknown)",
                        OrbitSpawnClearance.PhaseShiftMaxMeters.ToString("F0", ic),
                        (currentUT - chain.BlockedSinceUT).ToString("F1", ic)));
                return true;
            }

            ParsekLog.Info("SpawnCollision",
                string.Format(ic,
                    "Spawn cleared: vessel={0} - orbit spawn clear after {1}s",
                    tipRecording.VesselName ?? "(unknown)", (currentUT - chain.BlockedSinceUT).ToString("F1", ic)));
            if (!PassChainTipTerminalOrbitSafety(
                    chain, tipRecording, spawnBody, orbit, currentUT, alt, "chain-tip-blocked"))
                return true;

            uint pid = SpawnChainTipWithResolvedState(
                tipRecording,
                vesselSnapshot,
                string.Format(ic, "blocked chain tip '{0}'", tipId),
                currentUT,
                lat,
                lon,
                alt,
                velocity,
                tipPoint,
                spawnBody,
                orbit);
            spawnedPid = CompleteBlockedChainSpawn(chain, tipRecording, tipId, pid);
            return true;
        }

        // --- Private helpers ---

        /// <summary>
        /// KSC end-of-flight retirement for a chain tip (operator ruling 2026-09-23):
        /// when the tip's flight ended parked in the KSC exclusion zone the tip is settled
        /// with no vessel (<see cref="VesselSpawner.TryRetireEndedFlightAtKsc"/>) and the
        /// chain's ghosted original is released, exactly as a spawn would release it. The
        /// caller returns pid 0; <c>ParsekFlight.SpawnVesselOrChainTip</c> reads the settled
        /// state and retires the chain instead of keeping it active.
        /// </summary>
        /// <summary>
        /// Scene-side cleanup of a chain whose tip was retired at KSC: removes the chain's
        /// ghost map vessel (reason <c>chain-tip-ksc-retired</c>), the same removal a tip
        /// spawn performs minus the target transfer (there is no vessel to target), and logs
        /// one Info line. The caller (the flight chain-tip spawn) drops the chain from its
        /// active set.
        /// </summary>
        internal static void ReleaseChainRetiredAtKsc(GhostChain chain, string context)
        {
            if (chain == null)
                return;
            bool removedGhost = GhostMapPresence.RemoveGhostVessel(
                chain.OriginalVesselPid, "chain-tip-ksc-retired");
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Chain tip retired at KSC ({0}): originalPid={1} tip={2} mapGhostRemoved={3} - chain closed without a vessel",
                    string.IsNullOrEmpty(context) ? "(none)" : context,
                    chain.OriginalVesselPid,
                    chain.TipRecordingId ?? "(null)",
                    removedGhost));
        }

        private bool RetireChainTipAtKscIfEnded(GhostChain chain, Recording tipRecording)
        {
            if (!VesselSpawner.TryRetireEndedFlightAtKsc(tipRecording, -1))
                return false;
            if (chain != null)
            {
                chain.SpawnBlocked = false;
                ReleaseChainClaims(chain);
            }
            return true;
        }

        internal static bool MarkChainTipRecordingSpawned(
            Recording tipRecording,
            uint spawnedPid,
            string logContext)
        {
            if (tipRecording == null || spawnedPid == 0)
                return false;

            uint priorPid = tipRecording.SpawnedVesselPersistentId;
            bool priorSpawned = tipRecording.VesselSpawned;
            tipRecording.SpawnedVesselPersistentId = spawnedPid;
            tipRecording.VesselSpawned = true;

            string context = string.IsNullOrEmpty(logContext)
                ? tipRecording.RecordingId ?? tipRecording.VesselName ?? "(unknown)"
                : logContext;
            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "{0}: marked chain-tip recording spawned rec={1} vessel={2} pid={3} priorSpawned={4} priorPid={5}",
                    context,
                    tipRecording.RecordingId ?? "(unknown)",
                    tipRecording.VesselName ?? "(unknown)",
                    spawnedPid,
                    priorSpawned,
                    priorPid));
            return true;
        }

        /// <summary>
        /// Releases a chain tip's spawn claim when it names the vessel the chain just ghosted.
        /// A Re-Fly keeps a tip's stamp when the stamped vessel survives the strip as the same
        /// launch; once the chain ghosts that vessel, the stamp names a vessel Parsek removed and
        /// the "already spawned" gate would keep the tip from ever spawning. Only an exact pid
        /// match on the tip itself: an earlier recording that adopted the same vessel keeps its
        /// stamp, since releasing it would re-arm an end spawn that duplicates the tip. Called
        /// only after the vessel and its ProtoVessel are gone, so the tip spawn is the one copy.
        /// The reset matches <c>ParsekScenario.ReconcileSpawnStateAfterStrip</c>.
        /// </summary>
        internal static bool ReleaseTipSpawnClaimOnGhostedVessel(
            Recording tipRecording,
            uint ghostedPid,
            string logContext)
        {
            if (tipRecording == null || ghostedPid == 0)
                return false;
            if (tipRecording.SpawnedVesselPersistentId != ghostedPid)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(ic,
                        "Chain tip spawn claim kept: rec={0} spawnedPid={1} ghostedPid={2} ({3})",
                        tipRecording.RecordingId ?? "(unknown)",
                        tipRecording.SpawnedVesselPersistentId,
                        ghostedPid,
                        logContext ?? "(none)"));
                return false;
            }

            bool priorSpawned = tipRecording.VesselSpawned;
            tipRecording.SpawnedVesselPersistentId = 0;
            tipRecording.VesselSpawned = false;
            tipRecording.SpawnAttempts = 0;
            tipRecording.SpawnDeathCount = 0;
            TerminalOrbitSpawnSafety.Clear(tipRecording);
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Chain tip spawn claim released: rec={0} vessel={1} pid={2} priorSpawned={3} " +
                    "- the chain ghosted the vessel the claim named ({4})",
                    tipRecording.RecordingId ?? "(unknown)",
                    tipRecording.VesselName ?? "(unknown)",
                    ghostedPid,
                    priorSpawned,
                    logContext ?? "(none)"));
            return true;
        }

        /// <summary>
        /// <see cref="ReleaseTipSpawnClaimOnGhostedVessel"/> for the live session tree's own
        /// copies of the recording. During a session the tree holds another instance than the
        /// committed row, and the commit puts that instance in the row's place: a claim
        /// released on the row alone comes back with it and the vessel never spawns again
        /// (todo REFLY-MERGE-LOSES-A-SHIP). Same exact-pid rule. Returns the copies released.
        /// </summary>
        internal static int ReleaseSpawnClaimOnSessionTreeCopies(
            string recordingId,
            Recording committedRow,
            uint ghostedPid,
            string logContext,
            RecordingTree pendingTree,
            RecordingTree activeTree)
        {
            if (string.IsNullOrEmpty(recordingId) || ghostedPid == 0)
                return 0;
            string copyContext = (logContext ?? "(none)") + " session-tree-copy";
            int released = 0;
            Recording pendingCopy = null;
            if (pendingTree?.Recordings != null
                && pendingTree.Recordings.TryGetValue(recordingId, out pendingCopy)
                && !ReferenceEquals(pendingCopy, committedRow)
                && ReleaseTipSpawnClaimOnGhostedVessel(pendingCopy, ghostedPid, copyContext))
                released++;
            Recording activeCopy;
            if (activeTree?.Recordings != null
                && activeTree.Recordings.TryGetValue(recordingId, out activeCopy)
                && !ReferenceEquals(activeCopy, committedRow)
                && !ReferenceEquals(activeCopy, pendingCopy)
                && ReleaseTipSpawnClaimOnGhostedVessel(activeCopy, ghostedPid, copyContext))
                released++;
            return released;
        }

        private uint TryAdoptExistingSourceForChainTip(
            GhostChain chain,
            Recording tipRecording,
            string logContext,
            bool allowExistingSourceDuplicate)
        {
            if (!VesselSpawner.TryAdoptExistingSourceVesselForSpawn(
                tipRecording,
                Tag,
                logContext,
                allowExistingSourceDuplicate))
            {
                return 0;
            }

            if (chain != null)
            {
                chain.SpawnBlocked = false;
                ReleaseChainClaims(chain);
            }

            uint adoptedPid = tipRecording.SpawnedVesselPersistentId;
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Chain tip adoption: pid={0} vessel={1} — existing source vessel reused",
                    adoptedPid,
                    tipRecording.VesselName ?? "(unknown)"));
            return adoptedPid;
        }

        /// <summary>
        /// The Splashed spawn altitude rule (owner ruling 2026-11-17,
        /// <see cref="VesselSpawner.ResolveSplashedEndAltitude"/>) on every chain-tip spawn
        /// that is not placed by an orbit: a Splashed tip spawns at its recorded depth, never
        /// above sea level (unless on a ship it stood on) and never into the sea floor
        /// (<paramref name="seaFloorAltitude"/>, NaN when unknown), whether its altitude came from
        /// the endpoint, a propagated surface hold or a walkback sub-step.
        /// </summary>
        internal static double ResolveChainTipSurfaceSpawnAltitude(
            Recording tipRecording, bool placedByOrbit, string bodyName, double spawnLat, double spawnLon,
            double spawnAlt, double seaFloorAltitude, string logContext)
        {
            if (tipRecording == null || placedByOrbit
                || tipRecording.TerminalStateValue != TerminalState.Splashed)
                return spawnAlt;
            return VesselSpawner.ResolveSplashedEndAltitude(tipRecording, bodyName, spawnLat, spawnLon,
                spawnAlt, seaFloorAltitude, -1, logContext ?? "chain-tip");
        }

        /// <summary>
        /// True when the tip recording was settled with no vessel by a deliberate decision
        /// (dead crew, invalid snapshot, KSC retirement): VesselSpawned + SpawnAbandoned with
        /// no spawned pid. A pid-0 return in that state is not a spawn failure.
        /// </summary>
        internal static bool IsChainTipSettledWithoutVessel(Recording tipRecording)
        {
            return tipRecording != null
                && tipRecording.VesselSpawned
                && tipRecording.SpawnAbandoned
                && tipRecording.SpawnedVesselPersistentId == 0;
        }

        private uint SpawnChainTipWithResolvedState(
            Recording tipRecording,
            ConfigNode vesselSnapshot,
            string logContext,
            double spawnUT,
            double spawnLat,
            double spawnLon,
            double spawnAlt,
            Vector3d spawnVelocity,
            TrajectoryPoint? rotationPoint,
            CelestialBody body,
            Orbit orbitOverride = null,
            bool walkedBack = false)
        {
            if (tipRecording == null || vesselSnapshot == null)
                return 0;

            double seaFloor = body != null && orbitOverride == null
                && tipRecording.TerminalStateValue == TerminalState.Splashed
                ? body.TerrainAltitude(spawnLat, spawnLon, true)
                : double.NaN;
            spawnAlt = ResolveChainTipSurfaceSpawnAltitude(
                tipRecording, orbitOverride != null, body?.name, spawnLat, spawnLon, spawnAlt, seaFloor, logContext);
            // Every chain-tip spawn, the blocked tip's propagated hold included, seats a placed
            // ground part on the ground; the endpoint path already did, and seating twice gives
            // the same altitude.
            if (body != null && orbitOverride == null
                && tipRecording.TerminalStateValue == TerminalState.Landed
                && VesselSpawner.IsAnchoredGroundPartSnapshot(vesselSnapshot))
            {
                spawnAlt = VesselSpawner.SeatPlacedGroundPartSpawnAltitude(
                    tipRecording, body, spawnLat, spawnLon, spawnAlt, -1, logContext ?? "chain-tip");
            }

            ConfigNode spawnSnapshot = vesselSnapshot.CreateCopy();
            ChainTipRouteCargo.ApplyToSpawnCopy(spawnSnapshot, tipRecording, logContext);
            ShipDamage.ApplyToSpawnCopy(spawnSnapshot, tipRecording, spawnUT, logContext);
            VesselSpawner.SeatRecordedCrew(spawnSnapshot, "Spawner",
                VesselSpawner.DescribeSpawnValidationContext(tipRecording, logContext));
            VesselSpawner.ApplyResolvedSpawnStateToSnapshot(
                spawnSnapshot,
                tipRecording,
                rotationPoint,
                spawnLat,
                spawnLon,
                spawnAlt,
                -1,
                logContext);

            // The correction reads the ground under the recorded END. A tip that walked back is
            // not there, and the walkback already chose the height its spot was tested at.
            if (!walkedBack && TerrainCorrector.ShouldCorrectTerrain(
                    tipRecording.TerminalStateValue, tipRecording.TerrainHeightAtEnd))
            {
                ApplyTerrainCorrection(tipRecording, spawnSnapshot);
            }

            // Dead crew guard (#170), the same rule as the end-of-recording spawn: a tip whose
            // whole crew is dead is abandoned rather than spawned as an empty crewed pod.
            if (VesselSpawner.TryAbandonChainTipForDeadCrew(tipRecording, spawnSnapshot, logContext))
                return 0;

            if (VesselSpawner.ShouldRouteThroughSpawnAtPosition(tipRecording))
            {
                if (body != null)
                {
                    Quaternion? surfaceRelativeRotationArg = null;
                    if (VesselSpawner.TryGetPreferredSpawnRotationFrame(
                        tipRecording, rotationPoint,
                        out _,
                        out Quaternion preferredSurfaceRelativeRotation,
                        out _))
                    {
                        surfaceRelativeRotationArg = preferredSurfaceRelativeRotation;
                    }

                    uint spawnedPid = VesselSpawner.SpawnAtPosition(
                        spawnSnapshot,
                        body,
                        spawnLat,
                        spawnLon,
                        spawnAlt,
                        spawnVelocity,
                        spawnUT,
                        preserveIdentity: true,
                        terminalState: tipRecording.TerminalStateValue,
                        surfaceRelativeRotation: surfaceRelativeRotationArg,
                        orbitOverride: orbitOverride,
                        nameSource: tipRecording);
                    if (spawnedPid != 0)
                        return spawnedPid;
                    // Refused for good (an EVA with no kerbal left): nothing to fall back to.
                    if (IsChainTipSettledWithoutVessel(tipRecording))
                        return 0;

                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "{0}: SpawnAtPosition returned pid=0 — falling back to validated snapshot respawn",
                            logContext));
                }
                else
                {
                    ParsekLog.Warn(Tag,
                        string.Format(ic,
                            "{0}: spawn body unavailable — falling back to validated snapshot respawn",
                            logContext));
                }
            }

            ConfigNode validatedSpawnSnapshot = VesselSpawner.BuildValidatedRespawnSnapshot(
                spawnSnapshot,
                tipRecording,
                spawnUT,
                logContext,
                out string materializationRejectionReason);
            if (validatedSpawnSnapshot == null)
            {
                if (!string.IsNullOrEmpty(materializationRejectionReason))
                    VesselSpawner.AbandonSpawnForInvalidMaterialization(
                        tipRecording,
                        logContext,
                        materializationRejectionReason);
                return 0;
            }

            // The snapshot has already been route-specifically overridden and validated above,
            // so the fallback only needs raw materialization here rather than another wrapper.
            return VesselSpawner.RespawnVessel(validatedSpawnSnapshot, preserveIdentity: true,
                nameSource: tipRecording);
        }

        /// <summary>
        /// Resolves the world-space spawn position for a chain tip spawn.
        /// Prefers snapshot lat/lon/alt (where RespawnVessel actually places the vessel),
        /// falls back to trajectory endpoint or terminal position.
        /// </summary>
        private static Vector3d ResolveSpawnPosition(Recording tipRecording, ConfigNode vesselSnapshot)
        {
            double snapLat = 0, snapLon = 0, snapAlt = 0;
            bool hasSnapPos = VesselSnapshotOps.TryGetSnapshotDouble(vesselSnapshot, "lat", out snapLat)
                           && VesselSnapshotOps.TryGetSnapshotDouble(vesselSnapshot, "lon", out snapLon)
                           && VesselSnapshotOps.TryGetSnapshotDouble(vesselSnapshot, "alt", out snapAlt);
            bool hasEndpointCoords = RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                tipRecording,
                out string endpointBodyName,
                out double endpointLat,
                out double endpointLon,
                out double endpointAlt);

            if (hasSnapPos)
            {
                if (hasEndpointCoords
                    && LiveVesselSnapshot.TryGetSnapshotReferenceBodyName(vesselSnapshot, out string snapshotBodyName)
                    && string.Equals(snapshotBodyName, endpointBodyName, StringComparison.Ordinal))
                {
                    CelestialBody snapBody = FlightGlobals.GetBodyByName(endpointBodyName);
                    if (snapBody != null)
                    {
                        ParsekLog.Verbose(Tag,
                            string.Format(ic,
                                "ResolveSpawnPosition: using snapshot pos lat={0} lon={1} alt={2} body={3}",
                                snapLat.ToString("F4", ic), snapLon.ToString("F4", ic),
                                snapAlt.ToString("F1", ic), endpointBodyName));
                        return snapBody.GetWorldSurfacePosition(snapLat, snapLon, snapAlt);
                    }
                }

                if (!hasEndpointCoords)
                {
                    if (LiveVesselSnapshot.TryGetSnapshotReferenceBodyName(vesselSnapshot, out string snapshotFallbackBodyName))
                    {
                        CelestialBody snapBody = FlightGlobals.GetBodyByName(snapshotFallbackBodyName);
                        if (snapBody != null)
                        {
                            ParsekLog.Verbose(Tag,
                                string.Format(ic,
                                    "ResolveSpawnPosition: using snapshot pos lat={0} lon={1} alt={2} body={3}",
                                    snapLat.ToString("F4", ic), snapLon.ToString("F4", ic),
                                    snapAlt.ToString("F1", ic), snapshotFallbackBodyName));
                            return snapBody.GetWorldSurfacePosition(snapLat, snapLon, snapAlt);
                        }
                    }
                }

                ParsekLog.Verbose(Tag,
                    "ResolveSpawnPosition: snapshot coordinates lack authoritative body provenance — " +
                    "falling back to recording endpoint");
                return hasEndpointCoords
                    ? FlightGlobals.GetBodyByName(endpointBodyName)?.GetWorldSurfacePosition(endpointLat, endpointLon, endpointAlt)
                        ?? ComputeSpawnWorldPosition(tipRecording)
                    : ComputeSpawnWorldPosition(tipRecording);
            }
            else
            {
                ParsekLog.Verbose(Tag,
                    "ResolveSpawnPosition: no snapshot lat/lon/alt — falling back to ComputeSpawnWorldPosition");
                return ComputeSpawnWorldPosition(tipRecording);
            }
        }

        /// <summary>
        /// Attempts a trajectory walkback spawn: scans backward along the recorded trajectory
        /// to find a position free of collision. Returns the spawned vessel PID, or 0 if
        /// walkback found no valid position or spawn failed.
        /// </summary>
        private uint TryWalkbackSpawn(
            GhostChain chain, Recording tipRecording,
            ConfigNode vesselSnapshot,
            SpawnBox spawnBox,
            string blockerName,
            bool allowExistingSourceDuplicate)
        {
            TrajectoryPoint? lastPoint = tipRecording.Points != null && tipRecording.Points.Count > 0
                ? (TrajectoryPoint?)tipRecording.Points[tipRecording.Points.Count - 1]
                : null;
            CelestialBody walkbackBody = VesselSpawner.ResolveSpawnRotationBody(tipRecording, lastPoint);
            CelestialBody walkbackSpawnBody = walkbackBody;
            TrajectoryPoint walkPt;
            // Relative-section anchor offsets (and, with a resolved body, points on another
            // body) are never read as lat/lon: the walk covers only the run that places.
            List<TrajectoryPoint> walkPoints = SpawnCollisionDetector.ResolveWalkbackPointsOnBody(
                tipRecording.Points,
                tipRecording.TrackSections,
                walkbackBody != null ? walkbackBody.name : null,
                string.Format(ic, "chain tip '{0}'", tipRecording.RecordingId ?? "(unknown)"));

            if (walkbackBody != null)
            {
                // The tip spawns with the attitude recorded at the point it walked back to unless its
                // end pose names one, and at the altitude the shared rule gives there.
                Func<Quaternion, Quaternion?> attitudeAt = candidateRotation =>
                    VesselSpawner.ResolveSpawnWorldRotation(
                        tipRecording,
                        vesselSnapshot,
                        new TrajectoryPoint { bodyName = walkbackBody.name, rotation = candidateRotation },
                        walkbackBody);
                Func<double, double, double, Quaternion?, WalkbackSpot> spotAt =
                    VesselSpawner.BuildWalkbackAltitudeRule(
                        tipRecording, -1, walkbackBody, walkPoints, "chain-tip-walkback");
                // The walk stops at the first clear spot, so the last one asked for is the one it returns.
                WalkbackSpot spot = default(WalkbackSpot);
                // Ships that are not loaded have no colliders to meet.
                List<LandedSpot> notLoaded = VesselSpawner.ShipsNotLoadedAround(
                    tipRecording, walkbackBody, vesselSnapshot, walkPoints, out LandedFootprint footprint);
                double atLat = 0.0, atLon = 0.0;
                var walkResult = SpawnCollisionDetector.WalkbackAlongTrajectorySubdividedDetailed(
                    walkPoints,
                    walkbackBody.Radius,
                    SpawnCollisionDetector.DefaultWalkbackStepMeters,
                    (lat, lon, alt) =>
                    {
                        atLat = lat;
                        atLon = lon;
                        return walkbackBody.GetWorldSurfacePosition(lat, lon, alt);
                    },
                    (pos, candidateUT, candidateRotation) =>
                    {
                        if (SpawnCollisionDetector.IsRecordedPlaceTaken(atLat, atLon, notLoaded,
                                SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters, walkbackBody.Radius,
                                footprint, out _, out _))
                            return true;
                        var candidateBox = new SpawnBox(spawnBox.Local, attitudeAt(candidateRotation));
                        var (ov, _, _, _) = SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels(
                            pos, candidateBox, SpawnCollisionPadding,
                            spawningRecording: tipRecording, site: "chain-tip-walkback",
                            candidateUT: candidateUT,
                            surfaceReturn: VesselSpawner.IsSurfaceTerminal(tipRecording.TerminalStateValue));
                        return ov;
                    },
                    (lat, lon, alt, candidateRotation) =>
                        (spot = spotAt(lat, lon, alt, attitudeAt(candidateRotation))).Altitude);

                if (!walkResult.found)
                {
                    chain.WalkbackExhausted = true;
                    ParsekLog.Warn("SpawnCollision",
                        string.Format(ic,
                            "Trajectory walkback EXHAUSTED: vessel={0} — entire trajectory overlaps with {1}. " +
                            "Walkback will not re-scan; the ghost stays and the spawn retries until the spot clears.",
                            tipRecording.VesselName ?? "(unknown)", blockerName ?? "(unknown)"));
                    return 0;
                }

                walkPt = walkResult.point;
                spot.LogChosen(tipRecording, -1, "chain-tip-walkback",
                    walkPt.latitude, walkPt.longitude);
                ParsekLog.Info("SpawnCollision",
                    string.Format(ic,
                        "Trajectory walkback: vessel={0} — found clear sub-step at UT={1} lat={2} lon={3} alt={4}",
                        tipRecording.VesselName ?? "(unknown)",
                        walkPt.ut.ToString("F1", ic),
                        walkPt.latitude.ToString("F6", ic),
                        walkPt.longitude.ToString("F6", ic),
                        walkPt.altitude.ToString("F1", ic)));
            }
            else
            {
                int validIdx = SpawnCollisionDetector.WalkbackAlongTrajectory(
                    walkPoints,
                    spawnBox.Local,
                    SpawnCollisionPadding,
                    pt =>
                    {
                        string bodyName = pt.bodyName;
                        if (string.IsNullOrEmpty(bodyName)) bodyName = "Kerbin";
                        CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
                        return body != null
                            ? body.GetWorldSurfacePosition(pt.latitude, pt.longitude, pt.altitude)
                            : Vector3d.zero;
                    },
                    (pos, candidateUT) =>
                    {
                        var (ov, _, _, _) = SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels(
                            pos, spawnBox, SpawnCollisionPadding,
                            spawningRecording: tipRecording, site: "chain-tip-walkback",
                            candidateUT: candidateUT,
                            surfaceReturn: VesselSpawner.IsSurfaceTerminal(tipRecording.TerminalStateValue));
                        return ov;
                    });

                if (validIdx < 0)
                {
                    chain.WalkbackExhausted = true;
                    ParsekLog.Warn("SpawnCollision",
                        string.Format(ic,
                            "Trajectory walkback EXHAUSTED: vessel={0} — entire trajectory overlaps with {1}. " +
                            "Walkback will not re-scan; the ghost stays and the spawn retries until the spot clears.",
                            tipRecording.VesselName ?? "(unknown)", blockerName ?? "(unknown)"));
                    return 0;
                }

                walkPt = walkPoints[validIdx];
                ParsekLog.Warn("SpawnCollision",
                    string.Format(ic,
                        "Trajectory walkback: vessel={0} — body resolution unavailable, falling back to point walkback at UT={1}",
                        tipRecording.VesselName ?? "(unknown)",
                        walkPt.ut.ToString("F1", ic)));
            }

            Vector3d spawnVelocity = new Vector3d(
                walkPt.velocity.x,
                walkPt.velocity.y,
                walkPt.velocity.z);
            if (walkbackSpawnBody == null)
                walkbackSpawnBody = VesselSpawner.ResolveSpawnRotationBody(tipRecording, walkPt);
            spawnVelocity = VesselSpawner.ResolveNoOverrideSpawnVelocity(
                tipRecording,
                walkPt,
                spawnVelocity,
                walkbackSpawnBody,
                walkPt.latitude,
                walkPt.longitude,
                walkPt.altitude,
                orbitOverride: null,
                site: "walkback-chain-tip",
                logContext: tipRecording.RecordingId ?? tipRecording.VesselName);
            uint walkbackPid = SpawnChainTipWithResolvedState(
                tipRecording,
                vesselSnapshot,
                string.Format(ic, "walkback chain tip '{0}'", tipRecording.RecordingId ?? tipRecording.VesselName),
                Planetarium.GetUniversalTime(),
                walkPt.latitude,
                walkPt.longitude,
                walkPt.altitude,
                spawnVelocity,
                walkPt,
                walkbackSpawnBody,
                walkedBack: true);
            if (walkbackPid != 0)
            {
                MarkChainTipRecordingSpawned(
                    tipRecording,
                    walkbackPid,
                    string.Format(ic, "walkback chain tip '{0}'",
                        tipRecording.RecordingId ?? tipRecording.VesselName));
                chain.SpawnBlocked = false;
                ReleaseChainClaims(chain);
                return walkbackPid;
            }

            // The tip position is still blocked (the direct retry keeps running every 1 s), but
            // a rescan would find the same point and fail the same way: back it off.
            if (RecordWalkbackSpawnFailure(chain, CurrentRealTime()))
            {
                ParsekLog.Info("SpawnCollision",
                    string.Format(ic,
                        "Trajectory walkback spawn failed at the clear point: vessel={0} rec={1} - " +
                        "walkback rescans throttled to every {2}s, the retry at the tip position stays at 1s",
                        tipRecording.VesselName ?? "(unknown)",
                        tipRecording.RecordingId ?? "(none)",
                        WalkbackRescanBackoffSeconds.ToString("F0", ic)));
            }
            return 0;
        }

        /// <summary>
        /// Find the tip recording by ID from the Effective Recording Set.
        /// [Phase 3] ERS-routed: chain-tip lookups ignore NotCommitted /
        /// superseded / session-suppressed recordings, so a stale chain
        /// reference to a hidden tip returns null instead of resurrecting it.
        /// </summary>
        private static Recording FindTipRecording(string tipId)
        {
            var effective = EffectiveState.ComputeERS();
            for (int i = 0; i < effective.Count; i++)
            {
                if (effective[i].RecordingId == tipId)
                    return effective[i];
            }
            return null;
        }

        /// <summary>
        /// Compute world-space spawn position from a recording's endpoint.
        /// Uses terminal position, last trajectory point, or terminal orbit.
        /// </summary>
        private static Vector3d ComputeSpawnWorldPosition(Recording rec)
        {
            if (rec == null)
                return Vector3d.zero;

            if (RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                rec, out string bodyName, out double latitude, out double longitude, out double altitude))
            {
                CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
                if (body != null)
                {
                    Vector3d pos = body.GetWorldSurfacePosition(latitude, longitude, altitude);
                    ParsekLog.VerboseRateLimited(Tag, GhostExtender.StrategyLogKey(rec, "spawn-world-endpoint"),
                        string.Format(ic, "ComputeSpawnWorldPosition: from recording endpoint " +
                            "lat={0} lon={1} alt={2}",
                            latitude.ToString("F4", ic),
                            longitude.ToString("F4", ic),
                            altitude.ToString("F1", ic)));
                    return pos;
                }
            }

            ParsekLog.Verbose(Tag, "ComputeSpawnWorldPosition: no position data — returning zero");
            return Vector3d.zero;
        }

        /// <summary>
        /// Compute propagated world position using GhostExtender strategy.
        /// For orbital recordings, propagates using Keplerian elements.
        /// For surface recordings, returns terminal surface position.
        /// Falls back to last recorded position.
        /// </summary>
        private static Vector3d ComputePropagatedPosition(Recording rec, double currentUT)
        {
            if (rec == null)
                return Vector3d.zero;

            GhostExtensionStrategy strategy = GhostExtender.ChooseStrategy(rec);

            switch (strategy)
            {
                case GhostExtensionStrategy.Orbital:
                {
                    if (!TryResolvePropagatedOrbitSeed(
                        rec,
                        out double inclination,
                        out double eccentricity,
                        out double semiMajorAxis,
                        out double lan,
                        out double argumentOfPeriapsis,
                        out double meanAnomalyAtEpoch,
                        out double epoch,
                        out string orbitBodyName))
                    {
                        ParsekLog.Warn(Tag,
                            string.Format(ic,
                                "ComputePropagatedPosition: no endpoint-aligned orbit seed for '{0}'",
                                rec.VesselName ?? rec.RecordingId ?? "(unknown)"));
                        return ComputeSpawnWorldPosition(rec);
                    }

                    CelestialBody body = FlightGlobals.GetBodyByName(orbitBodyName);
                    if (body == null)
                    {
                        ParsekLog.Warn(Tag,
                            string.Format(ic, "ComputePropagatedPosition: body '{0}' not found",
                                orbitBodyName));
                        return ComputeSpawnWorldPosition(rec);
                    }

                    var (lat, lon, alt) = GhostExtender.PropagateOrbital(
                        inclination,
                        eccentricity,
                        semiMajorAxis,
                        lan,
                        argumentOfPeriapsis,
                        meanAnomalyAtEpoch,
                        epoch,
                        body.Radius, body.gravParameter,
                        currentUT);

                    Vector3d pos = body.GetWorldSurfacePosition(lat, lon, alt);
                    ParsekLog.VerboseRateLimited(Tag, GhostExtender.StrategyLogKey(rec, "propagated-orbit"),
                        string.Format(ic,
                            "ComputePropagatedPosition: orbital propagation lat={0} lon={1} alt={2}",
                            lat.ToString("F4", ic), lon.ToString("F4", ic), alt.ToString("F0", ic)));
                    return pos;
                }

                case GhostExtensionStrategy.Surface:
                {
                    var (lat, lon, alt) = GhostExtender.PropagateSurface(rec);
                    string bodyName = null;
                    if (!RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out bodyName)
                        && rec.TerminalPosition.HasValue)
                    {
                        bodyName = rec.TerminalPosition.Value.body;
                    }
                    CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
                    if (body == null)
                    {
                        ParsekLog.Warn(Tag,
                            string.Format(ic, "ComputePropagatedPosition: body '{0}' not found", bodyName));
                        return Vector3d.zero;
                    }
                    ParsekLog.VerboseRateLimited(Tag, GhostExtender.StrategyLogKey(rec, "propagated-surface"),
                        string.Format(ic,
                            "ComputePropagatedPosition: surface hold lat={0} lon={1} alt={2}",
                            lat, lon, alt));
                    return body.GetWorldSurfacePosition(lat, lon, alt);
                }

                case GhostExtensionStrategy.LastRecordedPosition:
                {
                    return ComputeSpawnWorldPosition(rec);
                }

                default:
                    return ComputeSpawnWorldPosition(rec);
            }
        }

        internal static bool TryResolvePropagatedOrbitSeed(
            Recording rec,
            out double inclination,
            out double eccentricity,
            out double semiMajorAxis,
            out double lan,
            out double argumentOfPeriapsis,
            out double meanAnomalyAtEpoch,
            out double epoch,
            out string bodyName)
        {
            return RecordingEndpointResolver.TryGetEndpointAlignedOrbitSeed(
                rec,
                out inclination,
                out eccentricity,
                out semiMajorAxis,
                out lan,
                out argumentOfPeriapsis,
                out meanAnomalyAtEpoch,
                out epoch,
                out bodyName);
        }

        /// <summary>
        /// Applies the landed spawn floor against current PQS terrain at the
        /// recording's terminal position. Only clamps UP — if the recorded
        /// altitude is below the height over the terrain the ship was recorded at rest with
        /// (<see cref="VesselSpawner.LandedSpawnFloorClearance"/>), push up to that height.
        /// Never down-clamps — the recorded altitude is the truth, including
        /// mesh-object offsets (Island Airfield, launchpad, KSC buildings) that
        /// PQS terrain alone cannot represent.
        /// </summary>
        private static void ApplyTerrainCorrection(Recording rec, ConfigNode vesselSnapshot)
        {
            if (VesselSpawner.IsAnchoredGroundPartSnapshot(vesselSnapshot))
            {
                // A placed ground part was already seated on the ground collider by
                // SpawnChainTipWithResolvedState; a floor here would lift it into the air.
                ParsekLog.Verbose("TerrainCorrect",
                    "ApplyTerrainCorrection: placed ground part '" + rec.VesselName
                    + "' keeps the seated spawn altitude (no safety floor)");
                return;
            }

            if (rec.TerminalPosition == null) return;
            var tp = rec.TerminalPosition.Value;

            CelestialBody body = FlightGlobals.GetBodyByName(tp.body);
            if (body == null)
            {
                ParsekLog.Verbose(Tag,
                    string.Format(ic, "ApplyTerrainCorrection: body '{0}' not found — skipping", tp.body));
                return;
            }

            double pqsTerrain = LiveGround.ReadAltitude(body, tp.latitude, tp.longitude);
            // The same floor as ClampAltitudeForLanded, so the two never disagree.
            double floorClearance = VesselSpawner.LandedSpawnFloorClearance(
                VesselSpawner.ResolveRecordedRestClearance(rec, tp.latitude, tp.longitude, tp.altitude));
            double safetyFloor = pqsTerrain + floorClearance;

            if (tp.altitude >= safetyFloor - VesselSpawner.LandedSpawnFloorTolerance(floorClearance))
                return; // trust recorded altitude

            string altStr = vesselSnapshot.GetValue("alt");
            if (!string.IsNullOrEmpty(altStr))
            {
                vesselSnapshot.SetValue("alt", safetyFloor.ToString("R", ic));
                ParsekLog.Info("TerrainCorrect",
                    string.Format(ic,
                        "Applied underground safety floor: recorded={0} pqsTerrain={1} -> {2} (delta=+{3})",
                        tp.altitude.ToString("F1", ic),
                        pqsTerrain.ToString("F1", ic),
                        safetyFloor.ToString("F1", ic),
                        (safetyFloor - tp.altitude).ToString("F1", ic)));
            }
        }

        /// <summary>
        /// The chain's tip settled (spawned, adopted, or retired at the KSC): every vessel the
        /// chain held back leaves the ghosted set, its key and each claim folded into it. A
        /// pid left behind would read as still ghosted by the chain once the tip spawns under
        /// it (the tip keeps a folded claim's pid when that vessel dominated the dock).
        /// </summary>
        internal void ReleaseChainClaims(GhostChain chain)
        {
            if (chain == null)
                return;
            int released = 0;
            if (CleanupGhostedVessel(chain.OriginalVesselPid))
                released++;
            if (chain.ClaimedVessels != null)
            {
                for (int i = 0; i < chain.ClaimedVessels.Count; i++)
                {
                    uint pid = chain.ClaimedVessels[i].Pid;
                    if (pid != chain.OriginalVesselPid && CleanupGhostedVessel(pid))
                        released++;
                }
            }
            ParsekLog.Verbose(Tag,
                string.Format(ic,
                    "Chain claims released: chain={0} claimedVessels={1} released={2}",
                    chain.OriginalVesselPid,
                    chain.ClaimedVessels != null ? chain.ClaimedVessels.Count : 0,
                    released));
        }

        /// <summary>
        /// Stops tracking a held vessel no chain owns (a rescue pod released as its derelict,
        /// <see cref="RewindVesselHold.ReleaseDueRescuePods"/>), so the real vessel that comes back under the same pid
        /// is not read as ghosted. Returns whether one was tracked.
        /// </summary>
        internal bool ReleaseHeldVessel(uint vesselPid)
        {
            return CleanupGhostedVessel(vesselPid);
        }

        /// <summary>
        /// Destroy ghost GO and remove tracking entry for a ghosted vessel.
        /// </summary>
        private bool CleanupGhostedVessel(uint originalPid)
        {
            GhostedVesselInfo info;
            if (ghostedVessels.TryGetValue(originalPid, out info))
            {
                if (info.ghostGO != null)
                {
                    UnityEngine.Object.Destroy(info.ghostGO);
                    ParsekLog.Verbose(Tag,
                        string.Format(ic, "Destroyed ghost GO for pid={0}", originalPid));
                }
                ghostedVessels.Remove(originalPid);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Destroy all ghost GOs and clear state. Called on scene exit.
        /// </summary>
        internal void CleanupAll()
        {
            int count = ghostedVessels.Count;
            foreach (var kvp in ghostedVessels)
            {
                if (kvp.Value.ghostGO != null)
                {
                    UnityEngine.Object.Destroy(kvp.Value.ghostGO);
                }
            }
            ghostedVessels.Clear();

            ParsekLog.Info(Tag,
                string.Format(ic, "CleanupAll: cleared {0} ghosted vessel(s)", count));
        }

        /// <summary>
        /// Number of currently ghosted vessels.
        /// </summary>
        internal int GhostedCount => ghostedVessels.Count;

        /// <summary>
        /// Reset for testing — clears all state without destroying GOs.
        /// </summary>
        internal void ResetForTesting()
        {
            ghostedVessels.Clear();
            ResolveClaimedVesselForTesting = null;
        }

        /// <summary>
        /// Add a ghosted vessel entry directly for test seeding.
        /// </summary>
        internal void AddGhostedForTesting(uint pid, string name, ConfigNode snapshot)
        {
            ghostedVessels[pid] = new GhostedVesselInfo
            {
                vesselPid = pid,
                vesselName = name,
                snapshot = snapshot
            };
        }

        // --- Pure decision methods (static, testable) ---

        /// <summary>
        /// Should we attempt to ghost this vessel?
        /// Guards: pid=0 → false, vessel missing → false.
        /// </summary>
        internal static bool ShouldAttemptGhosting(uint vesselPid, bool vesselExists)
        {
            return vesselPid != 0 && vesselExists;
        }

        internal const string ExemptReFlyVessel = "refly-vessel";

        /// <summary>
        /// Pure: why a chain-claimed vessel must stay live, or null when it may be ghosted.
        /// Only the vessel of a live Re-Fly session (<paramref name="reFlyVesselPid"/>) is kept:
        /// ghosting it leaves the re-fly with no vessel under the camera. Any other claimed
        /// vessel, the active one included (a Tracking Station Fly, an F9), is ghosted as the
        /// chain rule says, so it cannot be recovered in flight and paid for twice at the chain
        /// tip (todo CHAIN-GHOSTS-ACTIVE-VESSEL-OUTSIDE-REFLY). A zero pid matches nothing.
        /// </summary>
        internal static string ResolveChainGhostExemption(uint claimPid, uint reFlyVesselPid)
        {
            if (claimPid == 0 || reFlyVesselPid == 0)
                return null;
            return claimPid == reFlyVesselPid ? ExemptReFlyVessel : null;
        }

        /// <summary>
        /// Pure: <paramref name="claimPids"/> (the vessels a chain holds back) without the one
        /// <see cref="ResolveChainGhostExemption"/> keeps live. A backstop that should never
        /// fire: a slot whose vessel a later committed flight uses is sealed and cannot be
        /// re-flown (<see cref="SlotInteractionSeal"/>), so a Re-Fly vessel is never claimed.
        /// It stays so the camera never loses the vessel, and logs one Warn line per kept
        /// vessel (bounded by the chain's claims; the chain feed runs once per flight load or
        /// commit) and adds the count to <paramref name="exemptCount"/>. The chain itself stays
        /// active: only the despawn is withheld.
        /// </summary>
        internal static List<uint> RemoveChainGhostExemptions(
            List<uint> claimPids, uint chainKey, GhostChain chain,
            uint reFlyVesselPid, ref int exemptCount)
        {
            var kept = new List<uint>();
            if (claimPids == null)
                return kept;
            for (int i = 0; i < claimPids.Count; i++)
            {
                uint pid = claimPids[i];
                string reason = ResolveChainGhostExemption(pid, reFlyVesselPid);
                if (reason == null)
                {
                    kept.Add(pid);
                    continue;
                }
                exemptCount++;
                ParsekLog.Warn(Tag,
                    string.Format(ic,
                        "Chain vessel pid={0} kept live: {1} (chain={2} firstClaimUT={3} spawnUT={4}) " +
                        "- the vessel a live Re-Fly flies is never ghosted; its slot should have been sealed",
                        pid, reason, chainKey,
                        FirstClaimUTFor(chain, pid).ToString("F1", ic),
                        chain != null ? chain.SpawnUT.ToString("F1", ic) : "NaN"));
            }
            return kept;
        }

        /// <summary>
        /// Is the claimed vessel <paramref name="pid"/> in the scene? Reads the same test seam as
        /// <see cref="GhostVessel"/> (<see cref="ResolveClaimedVesselForTesting"/>), so the chain
        /// feed can be driven headless; the live vessel list otherwise.
        /// </summary>
        internal static bool ClaimedVesselInScene(uint pid)
        {
            if (ResolveClaimedVesselForTesting != null)
                return ResolveClaimedVesselForTesting(pid) != null;
            return FlightRecorder.FindVesselByPid(pid) != null;
        }

        private static double FirstClaimUTFor(GhostChain chain, uint pid)
        {
            if (chain == null)
                return double.NaN;
            if (chain.ClaimedVessels != null)
            {
                for (int i = 0; i < chain.ClaimedVessels.Count; i++)
                    if (chain.ClaimedVessels[i].Pid == pid)
                        return chain.ClaimedVessels[i].FirstClaimUT;
            }
            if (chain.Links != null && chain.Links.Count > 0)
                return chain.Links[0].ut;
            return double.NaN;
        }

        /// <summary>
        /// Stamps a chain whose tip spawn a collision just refused: the block flag, the UT
        /// the block began (the walkback timeout and the "blocked Ns" diagnostics measure
        /// from it) and the blocker distance at that moment (the walkback's
        /// stationary-blocker test compares the current distance against it).
        /// </summary>
        internal static void MarkSpawnBlocked(GhostChain chain, double currentUT, float distance)
        {
            chain.SpawnBlocked = true;
            chain.BlockedSinceUT = currentUT;
            chain.BlockedInitialDistance = distance;
        }

        /// <summary>
        /// Real seconds between two full-trajectory walkback rescans after a walkback found a
        /// clear point but the spawn there failed. The rescan is the expensive part of a blocked
        /// retry (an overlap check per sub-step of the whole trajectory) and its answer only
        /// changes when a loaded vessel moves, which the 1 s direct retry at the tip position
        /// already notices. A plain backoff is used instead of caching the scan result because
        /// that result depends on every loaded vessel's position, so a cache would need world
        /// invalidation to be correct; the backoff bounds the cost with no such coupling.
        /// </summary>
        internal const double WalkbackRescanBackoffSeconds = 10.0;

        /// <summary>Pure: may the full-trajectory walkback rescan run at <paramref name="nowRealTime"/>?</summary>
        internal static bool ShouldRunWalkbackRescan(GhostChain chain, double nowRealTime)
        {
            return chain != null
                && !chain.WalkbackExhausted
                && nowRealTime >= chain.WalkbackRescanNotBeforeRealTime;
        }

        /// <summary>
        /// Pure: a walkback found a clear point but the spawn there returned no vessel. Backs the
        /// rescan off by <see cref="WalkbackRescanBackoffSeconds"/>; returns true the first time
        /// for this chain, so the caller logs the throttle decision once.
        /// </summary>
        internal static bool RecordWalkbackSpawnFailure(GhostChain chain, double nowRealTime)
        {
            if (chain == null)
                return false;
            chain.WalkbackRescanNotBeforeRealTime = nowRealTime + WalkbackRescanBackoffSeconds;
            if (chain.WalkbackBackoffLogged)
                return false;
            chain.WalkbackBackoffLogged = true;
            return true;
        }

        /// <summary>
        /// The blocked-tip retry failed for a reason that is not the collision (tip recording
        /// gone, no snapshot, or the spawn itself failed at a clear position). The chain stops
        /// counting as collision-blocked, so its held ghost loses the timeout exemption and is
        /// released on the next held-ghost tick (the hold's start time is the original one, so
        /// its window has already passed) instead of retrying a failure no blocker can clear.
        /// </summary>
        internal static void EndCollisionBlockForNonCollisionFailure(GhostChain chain, string reason)
        {
            if (chain == null || !chain.SpawnBlocked)
                return;
            chain.SpawnBlocked = false;
            ParsekLog.Info(Tag,
                string.Format(ic,
                    "Blocked chain tip no longer collision-blocked: originalPid={0} tip={1} reason={2} - " +
                    "the held ghost takes the ordinary bounded hold",
                    chain.OriginalVesselPid, chain.TipRecordingId ?? "(null)", reason ?? "(none)"));
        }

        internal const string ChainTipTerminalOrbitRefusedReason = "terminal-orbit-cannot-spawn-safely";

        /// <summary>
        /// Pure: a tip that spawns on its recorded terminal orbit (an Orbiting terminal, or an
        /// escape trajectory) whose orbit could not be resolved at the spawn UT is refused,
        /// never placed at a trajectory point.
        /// </summary>
        internal static bool ShouldRefuseChainTipForUnresolvedTerminalOrbit(
            bool usesRecordedTerminalOrbit,
            bool orbitResolved)
        {
            return usesRecordedTerminalOrbit && !orbitResolved;
        }

        /// <summary>
        /// Refuses a chain-tip spawn whose recorded terminal orbit could not be resolved
        /// (<see cref="ShouldRefuseChainTipForUnresolvedTerminalOrbit"/>): stamps the same
        /// CannotSpawnSafely verdict the end-of-recording spawn stamps
        /// (<see cref="VesselSpawner.RejectUnresolvedTerminalOrbitSpawn"/>), so the next
        /// attempt's entry check stops it and the held ghost is released, and ends a
        /// collision block. Returns true when it refused.
        /// </summary>
        internal static bool StopChainTipForUnresolvedTerminalOrbit(
            GhostChain chain,
            Recording tip,
            CelestialBody body,
            bool usesRecordedTerminalOrbit,
            bool orbitResolved,
            double spawnUT,
            string site)
        {
            if (!ShouldRefuseChainTipForUnresolvedTerminalOrbit(usesRecordedTerminalOrbit, orbitResolved))
                return false;

            VesselSpawner.RejectUnresolvedTerminalOrbitSpawn(tip, -1, body, spawnUT, double.NaN);
            ParsekLog.Info(Tag, string.Format(ic,
                "Chain tip spawn refused: recorded terminal orbit unresolved at spawn UT: site={0} " +
                "tip={1} vessel={2} originalPid={3} terminal={4} escape={5} spawnUT={6:F2} reason={7}",
                site,
                tip?.RecordingId ?? "(null)",
                tip?.VesselName ?? "(unknown)",
                chain != null ? chain.OriginalVesselPid : 0u,
                tip?.TerminalStateValue?.ToString() ?? "(none)",
                Recording.IsEscapeTrajectoryTerminal(tip),
                spawnUT,
                tip?.TerminalSpawnSafetyReasonCode ?? "(none)"));
            EndCollisionBlockForNonCollisionFailure(chain, ChainTipTerminalOrbitRefusedReason);
            return true;
        }

        /// <summary>
        /// Pure: does the tip already carry a terminal-orbit safety verdict that stops this
        /// spawn attempt before any placement work? A refusal (CannotSpawnSafely) stops it for
        /// the scene, and a deferral stops it until its next safe UT; a deferral whose UT has
        /// passed is re-evaluated by the spawn. Same verdicts the ordinary spawn path and the
        /// playback policy read, so a chain tip and a plain recording wait and refuse alike.
        /// </summary>
        internal static bool ShouldStopChainTipSpawnForTerminalOrbitVerdict(
            Recording tip,
            double currentUT,
            out TerminalOrbitDeferredSpawnState state,
            out string reason)
        {
            state = TerminalOrbitSpawnSafety.GetDeferredSpawnState(tip, currentUT, out reason);
            return state == TerminalOrbitDeferredSpawnState.Hold
                || state == TerminalOrbitDeferredSpawnState.Refused;
        }

        /// <summary>
        /// Entry check shared by <see cref="SpawnAtChainTip"/> and
        /// <see cref="TrySpawnBlockedChain"/>: logs and returns true when a standing verdict
        /// stops the attempt. A refused tip is no longer collision-blocked (no blocker can
        /// clear it), so the policy releases its held ghost as cannot-spawn-safely.
        /// </summary>
        internal static bool StopChainTipSpawnForTerminalOrbitVerdict(
            GhostChain chain,
            Recording tip,
            double currentUT,
            string site)
        {
            if (!ShouldStopChainTipSpawnForTerminalOrbitVerdict(
                    tip, currentUT, out TerminalOrbitDeferredSpawnState state, out string reason))
                return false;

            string message = string.Format(ic,
                "Chain tip spawn skipped for terminal orbit safety: site={0} tip={1} vessel={2} " +
                "originalPid={3} verdict={4} reason={5}",
                site,
                tip?.RecordingId ?? "(null)",
                tip?.VesselName ?? "(unknown)",
                chain != null ? chain.OriginalVesselPid : 0u,
                state,
                reason ?? "(none)");
            if (state == TerminalOrbitDeferredSpawnState.Refused)
            {
                ParsekLog.InfoRateLimited(Tag,
                    "chain-tip-orbit-refused|" + (tip?.RecordingId ?? "(null)"), message);
                EndCollisionBlockForNonCollisionFailure(chain, ChainTipTerminalOrbitRefusedReason);
            }
            else
            {
                ParsekLog.VerboseRateLimited(Tag,
                    "chain-tip-orbit-hold|" + (tip?.RecordingId ?? "(null)"), message);
            }
            return true;
        }

        /// <summary>
        /// Test seam replacing the live <see cref="VesselSpawner.TryPassTerminalOrbitSpawnSafety"/>
        /// call (which needs a real <c>CelestialBody</c>). Receives the tip, the resolved orbit,
        /// the spawn UT and the propagated altitude; returns whether the spawn may proceed and
        /// must leave the tip's safety fields as the live call would.
        /// </summary>
        internal static Func<Recording, Orbit, double, double, bool> TerminalOrbitSafetyCheckOverrideForTesting;

        /// <summary>
        /// Runs the ordinary spawn path's terminal-orbit safety decision on a chain tip that is
        /// about to spawn on its recorded terminal orbit. No orbit means the
        /// tip spawns from a trajectory point, which the ordinary path does not gate either.
        /// A deferral or refusal is stamped on the tip recording, where the playback policy's
        /// hold and the next attempt's entry check read it.
        /// </summary>
        internal static bool PassChainTipTerminalOrbitSafety(
            GhostChain chain,
            Recording tip,
            CelestialBody body,
            Orbit orbit,
            double spawnUT,
            double spawnAltitude,
            string site)
        {
            if (orbit == null)
                return true;

            bool passed = TerminalOrbitSafetyCheckOverrideForTesting != null
                ? TerminalOrbitSafetyCheckOverrideForTesting(tip, orbit, spawnUT, spawnAltitude)
                : RunLiveTerminalOrbitSafety(tip, body, orbit, spawnUT, spawnAltitude);
            if (passed)
                return true;

            bool refused = tip != null && tip.TerminalSpawnCannotSpawnSafely;
            ParsekLog.Info(Tag, string.Format(ic,
                "Chain tip spawn stopped by terminal orbit safety: site={0} tip={1} vessel={2} " +
                "originalPid={3} outcome={4} reason={5} spawnUT={6:F2} alt={7:F1} nextAttemptUT={8}",
                site,
                tip?.RecordingId ?? "(null)",
                tip?.VesselName ?? "(unknown)",
                chain != null ? chain.OriginalVesselPid : 0u,
                refused ? "refused" : "deferred",
                tip?.TerminalSpawnSafetyReasonCode ?? "(none)",
                spawnUT,
                spawnAltitude,
                tip != null ? tip.TerminalSpawnNextAttemptUT.ToString("F2", ic) : "NaN"));
            if (refused)
                EndCollisionBlockForNonCollisionFailure(chain, ChainTipTerminalOrbitRefusedReason);
            return false;
        }

        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static bool RunLiveTerminalOrbitSafety(
            Recording tip, CelestialBody body, Orbit orbit, double spawnUT, double spawnAltitude)
        {
            return VesselSpawner.TryPassTerminalOrbitSpawnSafety(
                tip, -1, body, orbit, spawnUT, spawnAltitude, out _);
        }

        /// <summary>Real-time clock seam for the walkback backoff (headless tests).</summary>
        internal static Func<double> RealTimeOverrideForTesting;

        private static double CurrentRealTime()
        {
            return RealTimeOverrideForTesting != null
                ? RealTimeOverrideForTesting()
                : CurrentUnityRealTime();
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double CurrentUnityRealTime()
        {
            return Time.realtimeSinceStartup;
        }

        /// <summary>
        /// Can we spawn at this chain's tip?
        /// Guards: null chain, terminated chain, null/empty tip recording ID → false.
        /// </summary>
        internal static bool CanSpawnAtChainTip(GhostChain chain)
        {
            return chain != null
                && !chain.IsTerminated
                && !string.IsNullOrEmpty(chain.TipRecordingId);
        }
    }
}
