using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using UnityEngine;

namespace Parsek
{
    // End-of-recording spawn: SpawnOrRecoverIfTooClose, collision checks and blocker recovery, walkback, spawn position / coordinate / velocity resolution and the landed-altitude clamps.
    public static partial class VesselSpawner
    {
        /// <summary>
        /// Gathers (lat, lon) for every existing same-body landed/splashed vessel — loaded
        /// AND on-rails proto — that could be a stacking blocker for a new surface spawn.
        /// At KSC / Tracking Station nothing is loaded, so the loaded-only collision check
        /// (<see cref="SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels"/>) sees no
        /// blockers and lets duplicate deliveries of the same craft stack on top of each
        /// other (then explode when the player loads them into physics). This proto-aware
        /// gather feeds <see cref="SpawnCollisionDetector.ComputeDeOverlappedLandedSpawn"/>
        /// so the new spawn is nudged clear before materialization.
        ///
        /// Excludes: the recording's own already-adopted source vessel (<paramref name="excludePid"/>),
        /// ghost-map vessels, Debris/EVA/Flag/SpaceObject types, and (when
        /// <paramref name="spawningRecording"/> is given) vessels of other members of the same
        /// committed tree that stood beside it in the recording, and, for an EVA kerbal or placed
        /// ground part, a vessel of an earlier committed tree already standing there when it was
        /// recorded, and the ships a ship stood on or beside when it ended on another ship's deck
        /// (<see cref="CoexistingTreeSiblingSpawn"/>). Only same-body surface
        /// vessels are returned — orbital/flying vessels do not constrain a ground footprint.
        ///
        /// <paramref name="includeLoadedVessels"/> false leaves out vessels loaded into
        /// physics: the end-of-recording spawn keeps those with its bounding-box check and
        /// trajectory walkback, and de-overlaps only against the unloaded rest (the Tracking
        /// Station, and flight spawns far from the player).
        ///
        /// <paramref name="spawnFootprint"/> known: each vessel near the spawn is sized too
        /// (<see cref="ReadStandingFootprint"/>), and an exemption is resolved out to where the two
        /// ships could meet, so a wide ship recorded beside its tree sibling stays there.
        ///
        /// <paramref name="spawnShape"/> known: each vessel near the spawn is tested part against
        /// part for standing in this very place (<see cref="LandedSpot.TakesPlace"/>).
        ///
        /// <paramref name="exempt"/> takes the ships left out because this one was recorded with them
        /// there: that holds at the recorded place only (<paramref name="spawnAlt"/> is its height),
        /// so a search for another place needs them back (<see cref="ResolveLandedDeOverlap"/>).
        /// </summary>
        internal static List<LandedSpot> GatherExistingLandedVesselPositions(
            CelestialBody body, uint excludePid, Recording spawningRecording = null,
            double spawnLat = double.NaN, double spawnLon = double.NaN,
            double exemptionRangeMeters = double.NaN,
            bool includeLoadedVessels = true,
            LandedFootprint spawnFootprint = default,
            double spawnAlt = double.NaN,
            List<LandedSpot> exempt = null,
            PlacedShape spawnShape = default)
        {
            if (body == null)
                return new List<LandedSpot>();
            var gather = new StandingVesselGather
            {
                BodyName = body.name, BodyRadius = body.Radius, SpawningRecording = spawningRecording,
                SpawnLat = spawnLat, SpawnLon = spawnLon, SpawnAlt = spawnAlt,
                ExemptionRangeMeters = exemptionRangeMeters, SpawnFootprint = spawnFootprint,
                SpawnShape = spawnShape, Exempt = exempt,
            };

            int loadedCount = 0;
            int protoCount = 0;
            int skippedLoadedCount = 0;
            try
            {
                var vessels = FlightGlobals.Vessels;
                if (vessels != null)
                {
                    for (int i = 0; i < vessels.Count; i++)
                    {
                        Vessel v = vessels[i];
                        if (v == null) continue;
                        if (v.persistentId == excludePid) continue;
                        if (!includeLoadedVessels && v.loaded) { skippedLoadedCount++; continue; }
                        if (v.mainBody != body) continue;
                        if (!(v.Landed || v.Splashed)) continue;
                        if (GhostMapPresence.IsGhostOrDroneVessel(v.persistentId)) continue;
                        if (gather.Consider(v.vesselType, v.persistentId, v.id.ToString("N", CultureInfo.InvariantCulture),
                                v.vesselName, v.protoVessel, v.latitude, v.longitude, v.altitude))
                            loadedCount++;
                    }
                }

                var protoVessels = HighLogic.CurrentGame?.flightState?.protoVessels;
                if (protoVessels != null && !LiveVesselsAreAll(HighLogic.LoadedSceneIsFlight, vessels?.Count ?? 0))
                {
                    for (int i = 0; i < protoVessels.Count; i++)
                    {
                        ProtoVessel pv = protoVessels[i];
                        if (pv == null) continue;
                        if (pv.persistentId == excludePid) continue;
                        // Skip protos already represented by a loaded Vessel (counted above).
                        if (pv.vesselRef != null && pv.vesselRef.loaded) continue;
                        if (GhostMapPresence.IsGhostOrDroneVessel(pv.persistentId)) continue;
                        if (!ProtoVesselIsOnSameBodySurface(pv, body)) continue;
                        if (gather.Consider(pv.vesselType, pv.persistentId, VesselLaunchIdentity.ReadLaunchGuid(pv),
                                pv.vesselName, pv, pv.latitude, pv.longitude, pv.altitude))
                            protoCount++;
                    }
                }
            }
            catch (Exception ex)
            {
                if (!IsHeadlessKspAccessFailure(ex))
                    throw;
                ParsekLog.Verbose("Spawner",
                    $"GatherExistingLandedVesselPositions: KSP unavailable for body={body?.name} — returning {gather.Result.Count} so far");
            }

            ParsekLog.Verbose("Spawner",
                $"GatherExistingLandedVesselPositions: body={body.name} excludePid={excludePid} " +
                $"loaded={loadedCount} proto={protoCount} {gather.DescribeCounts()} " +
                (includeLoadedVessels ? "" : $"skippedLoaded={skippedLoadedCount} ") +
                $"total={gather.Result.Count}");
            return gather.Result;
        }

        /// <summary>
        /// One gather of <see cref="GatherExistingLandedVesselPositions"/>: which of the vessels standing
        /// on the body are an obstacle for the ship about to come back, the live and the saved ones alike.
        /// </summary>
        internal sealed class StandingVesselGather
        {
            internal string BodyName;
            internal double BodyRadius, SpawnLat = double.NaN, SpawnLon = double.NaN, SpawnAlt = double.NaN;
            internal double ExemptionRangeMeters = double.NaN;
            internal Recording SpawningRecording;
            internal LandedFootprint SpawnFootprint;
            internal PlacedShape SpawnShape;
            internal List<LandedSpot> Exempt;
            internal readonly List<LandedSpot> Result = new List<LandedSpot>();
            private int siblings, otherTree, stoodOnShip, ownShip, unresolvedFar, wreckageAndKerbals;

            internal string DescribeCounts() => string.Format(CultureInfo.InvariantCulture,
                "coexistingTreeSiblings={0} otherTreeStanding={1} stoodOnShip={2} ownShip={3} " +
                "wreckageAndKerbals={4} beyondExemptionRange={5}",
                siblings, otherTree, stoodOnShip, ownShip, wreckageAndKerbals, unresolvedFar);

            /// <summary>Takes one vessel that stands on the body; true when it is an obstacle.</summary>
            internal bool Consider(VesselType type, uint pid, string launchGuid, string rawName,
                ProtoVessel layout, double lat, double lon, double alt)
            {
                if (SpawnCollisionDetector.ShouldSkipVesselType(type, surfaceReturn: true))
                    return false;
                string name = Recording.ResolveLocalizedName(rawName);
                LandedFootprint footprint = ReadStandingFootprint(
                    layout, lat, lon, SpawnLat, SpawnLon, BodyRadius, SpawnFootprint);
                var spot = new LandedSpot(lat, lon, footprint,
                    TakesPlace(SpawnShape, layout, lat, lon, alt, BodyRadius))
                {
                    BySizeOnly = KeepsOnlyItsOwnGround(type, SpawnFootprint, footprint),
                    Who = string.Format(CultureInfo.InvariantCulture, "'{0}' (pid={1})", name, pid),
                };
                if (SpawningRecording != null
                    && WithinExemptionRange(SpawnLat, SpawnLon, lat, lon, BodyRadius,
                        ExemptionRange(ExemptionRangeMeters, SpawnFootprint, footprint), ref unresolvedFar)
                    && IsExempt(pid, launchGuid, name, lat, lon))
                {
                    Exempt?.Add(spot);
                    return false;
                }
                if (type == VesselType.Debris || type == VesselType.EVA) wreckageAndKerbals++;
                Result.Add(spot);
                return true;
            }

            private bool IsExempt(uint pid, string launchGuid, string name, double lat, double lon)
            {
                if (IsKerbalsOwnShip(SpawningRecording, pid, launchGuid))
                {
                    ownShip++;
                    return true;
                }
                SurfacePosition? spawnPlace = double.IsNaN(SpawnLat + SpawnLon + SpawnAlt)
                    ? (SurfacePosition?)null
                    : new SurfacePosition
                        { body = BodyName, latitude = SpawnLat, longitude = SpawnLon, altitude = SpawnAlt };
                return CountExemption(
                    CoexistingTreeSiblingSpawn.ResolveExemption(SpawningRecording, pid, launchGuid, name,
                        BodyName, lat, lon, BodyRadius, "landed-de-overlap", spawnPlace: spawnPlace),
                    ref siblings, ref otherTree, ref stoodOnShip);
            }
        }

        /// <summary>
        /// Whether the live vessels alone say what stands in the world. In flight they do: every vessel
        /// is there, loaded or not (<c>ProtoVessel.Load</c> adds it at once), while the flight state's
        /// list is from the last save (stock <c>Game.Updated</c> rebuilds it, <c>Vessel.Die</c> takes
        /// nothing out), so it still has the kerbal who has boarded and the ship that has driven off. Pure.
        /// </summary>
        internal static bool LiveVesselsAreAll(bool inFlight, int liveVessels) => inFlight && liveVessels > 0;

        /// <summary>
        /// Wreckage and standing kerbals keep a ship off the ground they cover, not off the wide ring
        /// that keeps the root parts of two ships apart; only when both sizes are known. Pure.
        /// </summary>
        internal static bool KeepsOnlyItsOwnGround(
            VesselType type, LandedFootprint spawnFootprint, LandedFootprint footprint)
            => (type == VesselType.Debris || type == VesselType.EVA) && spawnFootprint.Known && footprint.Known;

        /// <summary>
        /// The ground a landed or splashed spawn of <paramref name="rec"/> covers at (<paramref
        /// name="lat"/>, <paramref name="lon"/>), in the attitude the spawn writes. Unknown without
        /// a snapshot or an attitude. Pure.
        /// </summary>
        internal static LandedFootprint ResolveSpawnFootprint(
            Recording rec, ConfigNode vesselSnapshot, TrajectoryPoint? rotationPoint, double lat, double lon)
        {
            if (vesselSnapshot == null)
                return default;
            return SpawnCollisionDetector.BuildLandedFootprint(
                vesselSnapshot,
                ResolveSurfaceRelativeSpawnRotation(rec, vesselSnapshot, rotationPoint),
                lat, lon);
        }

        /// <summary>
        /// The ground an existing landed vessel covers, on the axes of the spawn spot; unknown when
        /// the spawn's own is, or when the vessel stands too far away for the two to meet.
        /// </summary>
        internal static LandedFootprint ReadStandingFootprint(
            ProtoVessel pv, double lat, double lon, double spawnLat, double spawnLon,
            double bodyRadius, LandedFootprint spawnFootprint)
        {
            if (pv == null || !spawnFootprint.Known
                || SpawnCollisionDetector.SurfaceDistance(lat, lon, spawnLat, spawnLon, bodyRadius)
                    > spawnFootprint.Reach + SpawnCollisionDetector.LandedFootprintSearchMeters)
                return default;
            return SpawnCollisionDetector.BuildLandedFootprint(
                BuildPartLayoutNode(pv),
                TrajectoryMath.SanitizeQuaternion(pv.rotation), spawnLat, spawnLon);
        }

        /// <summary>
        /// Whether an existing vessel stands in the very place of the ship of
        /// <paramref name="spawnShape"/>: any part of the one within
        /// <see cref="SpawnCollisionDetector.OwnShapeMarginMeters"/> of a part of the other. Null when a
        /// shape or a place is not known.
        /// </summary>
        internal static bool? TakesPlace(
            PlacedShape spawnShape, ProtoVessel pv, double lat, double lon, double alt, double bodyRadius)
        {
            if (pv == null || !spawnShape.Known)
                return null;
            if (SpawnCollisionDetector.SurfaceDistance(lat, lon, spawnShape.Lat, spawnShape.Lon, bodyRadius)
                > spawnShape.Shape.Reach + SpawnCollisionDetector.LandedFootprintSearchMeters)
                return false;
            return SpawnCollisionDetector.StandingShapesMeet(spawnShape, new PlacedShape
            {
                Shape = SpawnCollisionDetector.ReadStandingShape(BuildPartLayoutNode(pv)),
                Rotation = TrajectoryMath.SanitizeQuaternion(pv.rotation),
                Lat = lat, Lon = lon, Alt = alt,
            }, bodyRadius, SpawnCollisionDetector.OwnShapeMarginMeters);
        }

        /// <summary>What <see cref="SpawnCollisionDetector.ComputeVesselBounds"/> reads of a VESSEL
        /// node, from a ProtoVessel: each part's name, position, attitude and module values.</summary>
        private static ConfigNode BuildPartLayoutNode(ProtoVessel pv)
        {
            var vessel = new ConfigNode("VESSEL");
            for (int i = 0; pv.protoPartSnapshots != null && i < pv.protoPartSnapshots.Count; i++)
            {
                ProtoPartSnapshot pps = pv.protoPartSnapshots[i];
                if (pps == null)
                    continue;
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("name", pps.partName ?? "");
                part.AddValue("position", string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R}",
                    pps.position.x, pps.position.y, pps.position.z));
                part.AddValue("rotation", string.Format(CultureInfo.InvariantCulture, "{0:R},{1:R},{2:R},{3:R}",
                    pps.rotation.x, pps.rotation.y, pps.rotation.z, pps.rotation.w));
                for (int m = 0; pps.modules != null && m < pps.modules.Count; m++)
                    if (pps.modules[m]?.moduleValues != null)
                        part.AddNode("MODULE", pps.modules[m].moduleValues);
            }
            return vessel;
        }

        /// <summary>How far out an exemption matters for this vessel: the caller's range, or the
        /// distance at which the two footprints could still meet. NaN stays NaN (no range).</summary>
        internal static double ExemptionRange(
            double rangeMeters, LandedFootprint spawnFootprint, LandedFootprint vesselFootprint)
        {
            return spawnFootprint.Known && vesselFootprint.Known
                ? Math.Max(rangeMeters, spawnFootprint.Reach + vesselFootprint.Reach
                    + SpawnCollisionDetector.LandedFootprintMarginMeters)
                : rangeMeters;
        }

        /// <summary>
        /// True when a landed vessel at (<paramref name="vesselLat"/>, <paramref name="vesselLon"/>)
        /// is close enough to the spawn spot for its exemption to matter: within
        /// <paramref name="rangeMeters"/> (<see cref="ExemptionRange"/>; a vessel farther away never
        /// triggers a nudge). A vessel beyond it is kept as a plain blocker without resolving (or
        /// logging) an exemption and counted in <paramref name="unresolvedFarCount"/>. NaN spawn
        /// coordinates or range resolve every vessel.
        /// </summary>
        internal static bool WithinExemptionRange(
            double spawnLat, double spawnLon, double vesselLat, double vesselLon,
            double bodyRadius, double rangeMeters, ref int unresolvedFarCount)
        {
            if (double.IsNaN(spawnLat) || double.IsNaN(spawnLon) || double.IsNaN(rangeMeters))
                return true;
            if (SpawnCollisionDetector.SurfaceDistance(spawnLat, spawnLon, vesselLat, vesselLon, bodyRadius)
                < rangeMeters)
                return true;
            unresolvedFarCount++;
            return false;
        }

        internal static bool CountExemption(
            OverlapExemptionScope scope, ref int sameTreeCount, ref int otherTreeCount, ref int stoodOnShipCount)
        {
            if (scope == OverlapExemptionScope.SameTree) sameTreeCount++;
            else if (scope == OverlapExemptionScope.OtherTree) otherTreeCount++;
            else if (scope == OverlapExemptionScope.StoodOnShip) stoodOnShipCount++;
            return scope != OverlapExemptionScope.None;
        }

        /// <summary>
        /// True when a proto vessel is landed/splashed (or its persisted situation is a
        /// surface situation) on the given body. Surface situation gates the de-overlap
        /// gather so an orbiting proto sharing the body does not constrain the footprint.
        /// </summary>
        private static bool ProtoVesselIsOnSameBodySurface(ProtoVessel pv, CelestialBody body)
        {
            if (pv == null || body == null)
                return false;

            int refBodyIndex = pv.orbitSnapShot != null
                ? pv.orbitSnapShot.ReferenceBodyIndex
                : -1;
            if (refBodyIndex >= 0 && refBodyIndex != body.flightGlobalsIndex)
                return false;

            return pv.landed
                || pv.splashed
                || pv.situation == Vessel.Situations.LANDED
                || pv.situation == Vessel.Situations.SPLASHED
                || pv.situation == Vessel.Situations.PRELAUNCH;
        }

        /// <summary>
        /// T57: the vessel an end-of-recording spawn's collision check exempts. An EVA kerbal
        /// exempts its parent vessel whichever spawn state it uses (endpoint or recorded
        /// terminal orbit): a kerbal floating beside his capsule overlaps it by construction.
        /// Every other recording exempts nothing.
        /// </summary>
        internal static uint ResolveEndOfRecordingCollisionExemptPid(Recording rec)
        {
            if (rec == null || string.IsNullOrEmpty(rec.EvaCrewName))
                return 0;
            return ResolveParentVesselPid(rec);
        }

        /// <summary>
        /// T57: Resolves the parent recording's VesselPersistentId for EVA collision
        /// exemption. Searches committed trees for the parent recording by ParentRecordingId.
        /// Returns 0 if no parent found. Pure lookup, no side effects.
        /// </summary>
        internal static uint ResolveParentVesselPid(Recording rec)
        {
            Recording parentRec = FindParentShipRecording(rec, out bool pending);
            if (parentRec != null)
            {
                ParsekLog.Verbose("Spawner",
                    $"ResolveParentVesselPid: EVA '{rec.VesselName}' parent='{parentRec.VesselName}' " +
                    $"pid={parentRec.VesselPersistentId} ({(pending ? "from pending tree, T57" : "T57 exemption")})");
                return parentRec.VesselPersistentId;
            }
            if (rec != null && !string.IsNullOrEmpty(rec.ParentRecordingId) && !string.IsNullOrEmpty(rec.TreeId))
                ParsekLog.Verbose("Spawner",
                    $"ResolveParentVesselPid: no parent found for EVA '{rec.VesselName}' " +
                    $"(parentId={rec.ParentRecordingId}, treeId={rec.TreeId})");
            return 0;
        }

        /// <summary>
        /// The recording of the ship a kerbal stepped out of, with a known pid: in his committed tree,
        /// else in the pending one (a flight still running). Null when there is none.
        /// </summary>
        private static Recording FindParentShipRecording(Recording rec, out bool pending)
        {
            pending = false;
            if (rec == null || string.IsNullOrEmpty(rec.ParentRecordingId) || string.IsNullOrEmpty(rec.TreeId))
                return null;
            var trees = RecordingStore.CommittedTrees;
            for (int i = 0; i < trees.Count; i++)
            {
                if (trees[i].Id != rec.TreeId) continue;
                if (trees[i].Recordings.TryGetValue(rec.ParentRecordingId, out Recording committed)
                    && committed.VesselPersistentId != 0)
                    return committed;
                break;
            }
            var pendingTree = PendingTreeSlot.PendingTree;
            pending = pendingTree != null && pendingTree.Id == rec.TreeId
                && pendingTree.Recordings.TryGetValue(rec.ParentRecordingId, out Recording inFlight)
                && inFlight.VesselPersistentId != 0;
            return pending ? pendingTree.Recordings[rec.ParentRecordingId] : null;
        }

        /// <summary>
        /// Whether a live vessel is the ship the kerbal of <paramref name="rec"/> stepped out of. He
        /// stands on or beside it by design, so it is no obstacle for him. The pid is craft-baked: a
        /// vessel whose launch guid conclusively differs is another launch of that craft.
        /// </summary>
        internal static bool IsKerbalsOwnShip(Recording rec, uint pid, string launchGuid)
        {
            return CarriesParentShipPid(rec, pid, out Recording parent)
                && !VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(parent.RecordedVesselGuid, launchGuid);
        }

        /// <summary>
        /// Whether a live vessel only shares the craft-baked pid of the kerbal's ship: the next launch of
        /// the same craft, standing where his ship stood. It is an obstacle like any other.
        /// </summary>
        internal static bool IsRelaunchOfParentShip(Recording rec, uint pid, string launchGuid)
        {
            return CarriesParentShipPid(rec, pid, out Recording parent)
                && VesselLaunchIdentity.GuidsConclusivelyDifferAllowingLinks(parent.RecordedVesselGuid, launchGuid);
        }

        private static bool CarriesParentShipPid(Recording rec, uint pid, out Recording parent)
        {
            parent = pid == 0 || rec == null || string.IsNullOrEmpty(rec.EvaCrewName)
                ? null
                : FindParentShipRecording(rec, out _);
            return parent != null && parent.VesselPersistentId == pid;
        }

        internal const double TerminalCannotSpawnSafelyLogIntervalSeconds = 60.0;

        /// <summary>
        /// Rate key for the standing "terminal orbit cannot spawn safely" refusal: per
        /// recording and reason, so a changed reason or another recording logs at once.
        /// </summary>
        internal static string TerminalCannotSpawnSafelyRateKey(Recording rec)
        {
            return "terminal-cannot-spawn-safely|"
                + (rec?.RecordingId ?? "(none)") + "|"
                + (rec?.TerminalSpawnSafetyReasonCode ?? "(none)");
        }

        public static void SpawnOrRecoverIfTooClose(Recording rec, int index)
        {
            SpawnOrRecoverIfTooClose(rec, index, preserveIdentity: false);
        }

        public static void SpawnOrRecoverIfTooClose(
            Recording rec,
            int index,
            bool preserveIdentity,
            bool allowExistingSourceDuplicate = false)
        {
            const int maxSpawnAttempts = MaxSpawnAttempts;
            string logContext = $"recording #{index} ({rec?.VesselName ?? "(unknown)"})";
            if (rec == null)
            {
                ParsekLog.Warn("Spawner",
                    $"Spawn skipped for {logContext}: recording is null");
                return;
            }
            if (RefusesShipRow(rec, logContext))
                return;

            if (TryAdoptExistingSourceVesselForSpawn(
                rec,
                "Spawner",
                logContext,
                allowExistingSourceDuplicate))
            {
                return;
            }

            // Operator ruling 2026-09-23: a flight that ended parked in the KSC exclusion
            // zone is retired, never spawned. Checked after adoption (a real counterpart
            // that still exists is adopted instead) and before every spawn route.
            if (TryRetireEndedFlightAtKsc(rec, index))
                return;

            if (rec.SpawnAttempts >= maxSpawnAttempts)
            {
                ParsekLog.Verbose("Spawner",
                    $"Spawn skipped for #{index} ({rec.VesselName}): max attempts ({maxSpawnAttempts}) already reached");
                return;
            }

            if (rec.TerminalSpawnCannotSpawnSafely)
            {
                // A standing refusal: the spawn path re-checks it every few frames until
                // the flag clears, so one line per recording and reason per minute.
                ParsekLog.WarnRateLimited("Spawner",
                    TerminalCannotSpawnSafelyRateKey(rec),
                    string.Format(CultureInfo.InvariantCulture,
                    "Spawn skipped for #{0} ({1}): terminal orbit cannot spawn safely " +
                    "reason={2} currentUT={3:R} propagatedAlt={4:R} safeAlt={5:R} periapsis={6:R}",
                    index,
                    rec.VesselName,
                    rec.TerminalSpawnSafetyReasonCode ?? "(none)",
                    rec.TerminalSpawnSafetyDecisionUT,
                    rec.TerminalSpawnSafetyAltitude,
                    rec.TerminalSpawnSafetySafeAltitude,
                    rec.TerminalSpawnSafetyPeriapsisAltitude),
                    TerminalCannotSpawnSafelyLogIntervalSeconds);
                return;
            }

            HashSet<string> excludeCrew = PrepareSnapshotForSpawn(rec, index);

            if (rec.Points.Count == 0 || FlightGlobals.Vessels == null)
            {
                if (TryAbandonEndOfRecordingSpawnForDeadCrew(rec, index))
                    return;
                LogSpawnContext(rec, double.MaxValue);
                rec.SpawnedVesselPersistentId = RespawnValidatedRecording(
                    rec,
                    logContext,
                    excludeCrew,
                    preserveIdentity: preserveIdentity,
                    allowExistingSourceDuplicate: allowExistingSourceDuplicate);
                rec.VesselSpawned = rec.SpawnAbandoned || rec.SpawnedVesselPersistentId != 0;
                if (!rec.VesselSpawned)
                    LogSpawnFailure(rec, index, maxSpawnAttempts);
                return;
            }

            bool isEva = !string.IsNullOrEmpty(rec.EvaCrewName);
            bool isBreakupContinuous = rec.ChildBranchPointId != null && rec.TerminalStateValue.HasValue;
            bool useRecordedTerminalOrbit = ShouldUseRecordedTerminalOrbitSpawnState(rec);
            bool terminalSpawnWasDeferred = TerminalOrbitSpawnSafety.HasActiveHold(rec);

            // Resolve spawn position from snapshot or trajectory endpoint.
            var lastPt = rec.Points[rec.Points.Count - 1];
            double spawnLat, spawnLon, spawnAlt;
            ResolveSpawnPosition(rec, index, lastPt, out spawnLat, out spawnLon, out spawnAlt);

            CelestialBody body = null;
            if (RecordingEndpointResolver.TryGetPreferredEndpointBodyName(rec, out string spawnBodyName))
                body = FlightGlobals.Bodies?.Find(b => b.name == spawnBodyName);

            if (body == null)
            {
                string reason = string.IsNullOrEmpty(spawnBodyName)
                    ? "no authoritative endpoint body"
                    : $"bodyName='{spawnBodyName}' not found";
                ParsekLog.Warn("Spawner", $"Spawn #{index} ({rec.VesselName}): {reason} — " +
                    $"falling back to validated snapshot respawn");
                if (TryAbandonEndOfRecordingSpawnForDeadCrew(rec, index))
                    return;
                LogSpawnContext(rec, double.MaxValue);
                rec.SpawnedVesselPersistentId = RespawnValidatedRecording(
                    rec,
                    logContext,
                    excludeCrew,
                    preserveIdentity: preserveIdentity,
                    allowExistingSourceDuplicate: allowExistingSourceDuplicate);
                rec.VesselSpawned = rec.SpawnAbandoned || rec.SpawnedVesselPersistentId != 0;
                if (!rec.VesselSpawned)
                    LogSpawnFailure(rec, index, maxSpawnAttempts);
                return;
            }

            double spawnUT = Planetarium.GetUniversalTime();
            Vector3d orbitalSpawnVelocity = Vector3d.zero;
            Orbit orbitalSpawnOrbit = null;
            if (useRecordedTerminalOrbit)
            {
                // An escape trajectory may have left the endpoint body's sphere of influence
                // by the spawn UT: it spawns in the body it is in then.
                body = ResolveEscapeSpawnBody(rec, body, spawnUT);
                if (TryResolveRecordedTerminalOrbitSpawnState(
                    rec, body, spawnUT, out double orbitLat, out double orbitLon,
                    out double orbitAlt, out orbitalSpawnVelocity, out orbitalSpawnOrbit))
                {
                    spawnLat = orbitLat;
                    spawnLon = orbitLon;
                    spawnAlt = orbitAlt;

                    ParsekLog.Verbose("Spawner", string.Format(CultureInfo.InvariantCulture,
                        "Spawn #{0} ({1}): using recorded terminal orbit propagated to current UT " +
                        "(ut={2:F2}, body={3}, lat={4:F4}, lon={5:F4}, alt={6:F1}, speed={7:F1})",
                        index, rec.VesselName, spawnUT, body.name, spawnLat, spawnLon,
                        spawnAlt, orbitalSpawnVelocity.magnitude));

                    if (!TryPassTerminalOrbitSpawnSafety(
                        rec,
                        index,
                        body,
                        orbitalSpawnOrbit,
                        spawnUT,
                        spawnAlt,
                        out _))
                    {
                        return;
                    }
                }
                else
                {
                    RejectUnresolvedTerminalOrbitSpawn(
                        rec,
                        index,
                        body,
                        spawnUT,
                        spawnAlt);
                    return;
                }
            }

            // Landed de-overlap against UNLOADED same-body landed vessels (todo
            // SPAWN-TS-STACK-NO-DE-OVERLAP): the bounding-box check below sees loaded vessels
            // only, so in the Tracking Station and far from the player in flight two
            // deliveries ending on one spot were placed inside each other. The Space Center
            // spawn's de-overlap, with loaded vessels left to the check and walkback below.
            Quaternion? groundTurn = null;
            double placeLat = spawnLat, placeLon = spawnLon;
            RecordedPlaceValues recordedPlace = RecordedPlaceValues.Read(rec.VesselSnapshot);
            if (ShouldDeOverlapEndOfRecordingSpawn(useRecordedTerminalOrbit, rec.TerminalStateValue))
                ApplyEndOfRecordingLandedDeOverlap(
                    rec, index, body, ref spawnLat, ref spawnLon, ref spawnAlt, ref groundTurn);

            Vector3d spawnPos = body.GetWorldSurfacePosition(spawnLat, spawnLon, spawnAlt);

            // T57: resolve parent vessel PID for EVA collision exemption.
            // EVA trajectories overlap the parent vessel for their entire length;
            // without exemption, walkback exhausts all points and abandons the spawn.
            uint exemptPid = ResolveEndOfRecordingCollisionExemptPid(rec);
            var collision = ResolveEndOfRecordingSpawnCollision(rec, index, isEva, body, spawnUT,
                spawnLat, spawnLon, spawnAlt, spawnPos, exemptPid,
                ref orbitalSpawnOrbit, ref orbitalSpawnVelocity, ref groundTurn);
            if (collision.blocked) return;
            // Walkback may have rewritten the spawn coordinates (#264)
            spawnLat = collision.lat;
            spawnLon = collision.lon;
            spawnAlt = collision.alt;
            spawnPos = collision.pos;

            try
            {
                ApplyResolvedSpawnStateOverrides(
                    rec,
                    index,
                    lastPt,
                    spawnLat,
                    spawnLon,
                    spawnAlt,
                    isEva,
                    isBreakupContinuous,
                    useRecordedTerminalOrbit,
                    groundTurn);

                // Dead crew guard: if ALL crew in the snapshot are dead, abandon spawn.
                // Spawning a crewless command pod is worse than not spawning at all. (#170)
                // Individual dead crew are already removed by RespawnVessel.RemoveDeadCrewFromSnapshot;
                // this catches the case where the entire crew complement is dead.
                if (TryAbandonEndOfRecordingSpawnForDeadCrew(rec, index))
                    return;

                // Find nearest vessel for spawn context logging
                double closestDist = FindNearestVesselDistance(spawnPos, body);

                LogSpawnContext(rec, closestDist);

                // SpawnAtPosition dispatch: EVA and breakup-continuous paths rebuild the ORBIT
                // subnode from the resolved spawn position + velocity. Orbiting paths now prefer
                // the recording's stored terminal orbit propagated to the current spawn UT, so
                // deferred high-warp spawns do not mix an old endpoint state vector with a later
                // planet rotation.
                //
                // - Orbital/Docked (#171): raw snapshot orbit was captured during ascent
                //   (suborbital), KSP's on-rails pressure check would destroy the vessel at
                //   periapsis. SpawnAtPosition constructs a new orbit + correct sit from a
                //   current-UT propagated orbital state when terminal orbit data is available.
                // - EVA (#264): the snapshot's stale ORBIT subnode (captured when the kerbal
                //   was on the parent ladder) causes OrbitDriver.updateFromParameters to
                //   overwrite the corrected transform with the parent position on the first
                //   physics frame after load. SpawnAtPosition rebuilds the ORBIT from the
                //   walked endpoint so the kerbal stays where recorded. An EVA that ended
                //   Orbiting with a recorded terminal orbit takes the orbital route instead,
                //   so a deferred spawn does not rotate his orbit with the planet.
                // - Breakup-continuous (#224 follow-up via #264): same stale-ORBIT mechanism.
                //   Rotation is preserved via the same surface-relative ProtoVessel.rot helper
                //   used by snapshot-prep fallbacks.
                //
                // The earlier OverrideSnapshotPosition calls on the EVA and breakup-continuous
                // paths remain as defense-in-depth for the RespawnVessel fallback below: if
                // SpawnAtPosition returns 0, RespawnVessel still sees the corrected snapshot
                // endpoint pose. For breakup-continuous surface/state-vector spawns that now
                // includes the surface-relative ProtoVessel.rot rewrite, so the degraded
                // fallback keeps the same KSP load-frame contract.
                bool routeThroughSpawnAtPosition = ShouldRouteThroughSpawnAtPosition(rec);
                if (routeThroughSpawnAtPosition)
                {
                    ConfigNode validatedSpawnSnapshot = BuildValidatedRespawnSnapshot(
                        rec,
                        spawnUT,
                        $"{logContext} SpawnAtPosition",
                        out string materializationRejectionReason);
                    if (validatedSpawnSnapshot == null)
                    {
                        if (!string.IsNullOrEmpty(materializationRejectionReason))
                        {
                            AbandonSpawnForInvalidMaterialization(
                                rec,
                                logContext,
                                materializationRejectionReason);
                            return;
                        }

                        LogSpawnFailure(rec, index, maxSpawnAttempts);
                        return;
                    }

                    Vector3d velocity = useRecordedTerminalOrbit
                        ? orbitalSpawnVelocity
                        : ResolveNoOverrideSpawnVelocity(
                            rec,
                            lastPt,
                            new Vector3d(lastPt.velocity.x, lastPt.velocity.y, lastPt.velocity.z),
                            body,
                            spawnLat,
                            spawnLon,
                            spawnAlt,
                            orbitalSpawnOrbit,
                            "spawn-at-position",
                            logContext);
                    Quaternion? surfaceRelativeRotationArg = null;
                    if (!useRecordedTerminalOrbit
                        && (isEva || isBreakupContinuous)
                        && TryGetPreferredSpawnRotationFrame(
                            rec, lastPt,
                            out _,
                            out Quaternion preferredSurfaceRelativeRotation,
                            out _))
                    {
                        surfaceRelativeRotationArg = TurnWithGround(groundTurn, preferredSurfaceRelativeRotation);
                    }

                    string pathLabel;
                    if (useRecordedTerminalOrbit) pathLabel = "Orbital";
                    else if (isEva) pathLabel = "EVA";
                    else if (isBreakupContinuous) pathLabel = "Breakup";
                    else pathLabel = "Orbital";

                    rec.SpawnedVesselPersistentId = SpawnAtPosition(
                        validatedSpawnSnapshot, body, spawnLat, spawnLon, spawnAlt, velocity, spawnUT, excludeCrew,
                        preserveIdentity: preserveIdentity,
                        terminalState: rec.TerminalStateValue,
                        surfaceRelativeRotation: surfaceRelativeRotationArg,
                        orbitOverride: orbitalSpawnOrbit,
                        nameSource: rec);
                    rec.VesselSpawned = rec.SpawnedVesselPersistentId != 0;
                    if (rec.VesselSpawned)
                    {
                        ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                            "{0} vessel spawn for #{1} ({2}) pid={3} lat={4:F4} lon={5:F4} alt={6:F1} terminal={7}",
                            pathLabel, index, rec.VesselName, rec.SpawnedVesselPersistentId,
                            spawnLat, spawnLon, spawnAlt, rec.TerminalStateValue));
                        if (terminalSpawnWasDeferred && useRecordedTerminalOrbit)
                        {
                            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                                "Terminal spawn succeeded after defer: rec={0} idx={1} vessel=\"{2}\" " +
                                "pid={3} currentUT={4:F2} alt={5:F1}",
                                rec.RecordingId ?? "(null)",
                                index,
                                rec.VesselName ?? "(null)",
                                rec.SpawnedVesselPersistentId,
                                spawnUT,
                                spawnAlt));
                        }
                        TerminalOrbitSpawnSafety.Clear(rec);
                        AnnounceEndOfRecordingSpawn(rec, index);
                        return;
                    }

                    // Refused for good (an EVA with no kerbal left): settled, nothing to fall back to.
                    if (rec.SpawnAbandoned)
                    {
                        rec.VesselSpawned = true;
                        return;
                    }

                    // SpawnAtPosition failed — fall through to RespawnVessel as last-resort.
                    // The earlier OverrideSnapshotPosition call on this path wrote the resolved
                    // spawn coordinates (endpoint, or the collision-walkback correction) into the
                    // snapshot AND stamped it with the deliberate-override marker, so the fallback's
                    // landed-like repair (TryRepairSnapshotBodyProvenance) preserves those
                    // coordinates instead of clobbering them back to the recorded endpoint. The
                    // fallback still produces a vessel at the resolved position on frame 0 (though
                    // the stale-orbit bug may re-appear on frame 1, acceptable for a degraded
                    // fallback).
                    ParsekLog.Warn("Spawner",
                        $"SpawnAtPosition returned 0 for #{index} ({rec.VesselName}) — " +
                        $"falling through to validated snapshot respawn (degraded fallback)");
                }

                rec.SpawnedVesselPersistentId = RespawnValidatedRecording(
                    rec,
                    logContext,
                    excludeCrew,
                    preserveIdentity: preserveIdentity,
                    allowExistingSourceDuplicate: allowExistingSourceDuplicate);
                rec.VesselSpawned = rec.SpawnAbandoned || rec.SpawnedVesselPersistentId != 0;
                if (rec.SpawnedVesselPersistentId != 0)
                {
                    string lat = rec.VesselSnapshot.GetValue("lat") ?? "?";
                    string lon = rec.VesselSnapshot.GetValue("lon") ?? "?";
                    string alt = rec.VesselSnapshot.GetValue("alt") ?? "?";
                    string sit = rec.VesselSnapshot.GetValue("sit") ?? "?";
                    ParsekLog.Info("Spawner",
                        $"Vessel spawn for #{index} ({rec.VesselName}) pid={rec.SpawnedVesselPersistentId} " +
                        $"sit={sit} lat={lat} lon={lon} alt={alt}");
                    if (terminalSpawnWasDeferred)
                    {
                        ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                            "Terminal spawn succeeded after defer: rec={0} idx={1} vessel=\"{2}\" " +
                            "pid={3} currentUT={4:F2} alt={5}",
                            rec.RecordingId ?? "(null)",
                            index,
                            rec.VesselName ?? "(null)",
                            rec.SpawnedVesselPersistentId,
                            spawnUT,
                            alt));
                    }
                    TerminalOrbitSpawnSafety.Clear(rec);
                    AnnounceEndOfRecordingSpawn(rec, index);
                }
                else if (rec.SpawnAbandoned)
                {
                    return;
                }
                else
                {
                    LogSpawnFailure(rec, index, maxSpawnAttempts);
                }
            }
            finally
            {
                // The deliberate-override stamp is a within-spawn-attempt marker:
                // ApplyResolvedSpawnStateOverrides (above) writes it onto the DURABLE
                // rec.VesselSnapshot so the same-call degraded fallback can honor the
                // walkback correction. Strip it on every resolution exit (success,
                // abandon, fallback failure) so a dirty-recording sidecar save
                // (<id>_vessel.craft) can never carry it into a later session, where
                // spawn paths that do not re-run the overrides first (KSC end spawn,
                // ghost tip respawn) would mistake stale snapshot coordinates for a
                // fresh deliberate override. persistent.sfs never sees the stamp; the
                // transient spawn copies are stripped separately before ProtoVessel load.
                StripDeliberatePositionOverrideStampFromRecording(rec, logContext);
                // A ship put beside its place keeps that place in its recording: the next spawn of it,
                // after another rewind, asks for it again (owner ruling 2026-12-29).
                if (IsSurfaceTerminal(rec.TerminalStateValue) && (spawnLat != placeLat || spawnLon != placeLon))
                    recordedPlace.RestoreTo(rec.VesselSnapshot, index, rec.VesselName);
            }
        }

        /// <summary>
        /// The screen message for a vessel that just appeared at the end of its recording, or
        /// null when the spawn appears silently: a debris recording
        /// (<see cref="Recording.IsDebris"/>) never posts one (V, 2026-12-04), because spent
        /// stages and loose parts landing in the world are not news to the player. Pure.
        /// </summary>
        internal static string FormatEndOfRecordingSpawnMessage(Recording rec)
        {
            if (rec == null || rec.IsDebris)
                return null;
            return $"Vessel '{rec.VesselName}' has appeared!";
        }

        /// <summary>
        /// Posts <see cref="FormatEndOfRecordingSpawnMessage"/> for a successful end spawn, or
        /// logs that a debris spawn stayed silent. The spawn's own Info line is written by
        /// the caller either way.
        /// </summary>
        internal static void AnnounceEndOfRecordingSpawn(Recording rec, int index)
        {
            string message = FormatEndOfRecordingSpawnMessage(rec);
            if (message == null)
            {
                ParsekLog.Verbose("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "End spawn screen message skipped for debris #{0} ({1}) pid={2}",
                    index,
                    rec != null ? rec.VesselName ?? "(null)" : "(null)",
                    rec != null ? rec.SpawnedVesselPersistentId : 0u));
                return;
            }
            ParsekLog.ScreenMessage(message, 4f);
        }

        /// <summary>
        /// Whether an end-of-recording spawn runs the landed de-overlap: one that ends Landed or
        /// Splashed at its recorded endpoint, a ship or a kerbal (his own ship is no obstacle for
        /// him, <see cref="IsKerbalsOwnShip"/>). A recorded-terminal-orbit spawn is not a ground
        /// footprint. The same rule as the Space Center end spawn.
        /// </summary>
        internal static bool ShouldDeOverlapEndOfRecordingSpawn(
            bool useRecordedTerminalOrbit, TerminalState? terminalState)
        {
            return !useRecordedTerminalOrbit && IsSurfaceTerminal(terminalState);
        }

        /// <summary>
        /// Puts a landed or splashed end-of-recording spawn beside its place when a ship that is not
        /// loaded stands in it (<see cref="ResolveSurfaceSpawnPlace"/>), the Space Center's rule with
        /// loaded vessels left out: those stay with <see cref="CheckSpawnCollisions"/>. Exemptions are
        /// the gather's: the recording's own tree siblings that stood beside it, the earlier-tree
        /// vessel an EVA kerbal or placed part was recorded next to, and, at the recorded place only,
        /// the ship this one stood on. A moved ship takes its height from the ground at the new spot
        /// (<see cref="ReFloorNudgedSurfaceSpawnAltitude"/>) and turns with it.
        /// </summary>
        private static void ApplyEndOfRecordingLandedDeOverlap(
            Recording rec, int index, CelestialBody body,
            ref double spawnLat, ref double spawnLon, ref double spawnAlt, ref Quaternion? groundTurn)
        {
            SurfaceSpawnPlace place = ResolveSurfaceSpawnPlace(rec, index, body, rec.VesselSnapshot,
                spawnLat, spawnLon, spawnAlt, includeLoadedVessels: false,
                site: "end-of-recording-de-overlap", existingCount: out int existingLanded);
            // Rate-limited per recording: a spawn the bounding-box check holds re-runs this
            // every frame until it clears or gives up.
            string rateKey = "eor-de-overlap|" + index.ToString(CultureInfo.InvariantCulture)
                + "|" + (rec.RecordingId ?? rec.VesselName);
            string line = FormatEndOfRecordingDeOverlapLine(index, rec.VesselName, place.Spot,
                existingLanded, spawnLat, spawnLon, spawnAlt, place.Altitude);
            if (!place.Spot.Nudged)
            {
                ParsekLog.VerboseRateLimited("Spawner", rateKey, line);
                return;
            }
            ParsekLog.InfoRateLimited("Spawner", rateKey, line);
            spawnLat = place.Spot.Latitude;
            spawnLon = place.Spot.Longitude;
            spawnAlt = place.Altitude;
            groundTurn = place.GroundTurn;
        }

        /// <summary>
        /// The altitude of a landed or splashed spawn after a de-overlap nudge moved it: a Landed
        /// one follows the ground from the old spot to the new one
        /// (<see cref="ShiftAltitudeWithGround"/>: a ship left in the air falls, stock does not
        /// put it down), then takes the walkback's rule there
        /// (<see cref="BuildWalkbackAltitudeRule"/>). Off a floating ship there is no ground to
        /// follow: it goes to the sea level (<see cref="StoodOnFloatingShip"/>). A Splashed one keeps its recorded depth
        /// unless the new spot's sea floor is above it (<see cref="ResolveSplashedSpawnAltitude"/>).
        /// Shared by the end-of-recording and the Space Center de-overlap.
        /// </summary>
        internal static double ReFloorNudgedSurfaceSpawnAltitude(
            Recording rec, int index, CelestialBody body, double fromLat, double fromLon,
            double lat, double lon, double alt, Quaternion? worldRotation, string site)
        {
            if (rec == null || body == null)
                return alt;
            if (rec.TerminalStateValue == TerminalState.Landed)
            {
                if (IsAnchoredGroundPartSnapshot(rec.VesselSnapshot))
                    return SeatPlacedGroundPartSpawnAltitude(rec, body, lat, lon, alt, index, site);
                double fromGround = LiveGround.ReadAltitude(body, fromLat, fromLon);
                double shifted = StoodOnFloatingShip(rec, body.ocean, fromGround)
                    ? Math.Min(alt, 0.0)
                    : ShiftAltitudeWithGround(alt, fromGround, LiveGround.ReadAltitude(body, lat, lon), body.ocean);
                return BuildWalkbackAltitudeRule(rec, index, body, rec.Points, site)(
                    lat, lon, shifted, worldRotation).Altitude;
            }
            if (rec.TerminalStateValue == TerminalState.Splashed)
                return ResolveSplashedSpawnAltitude(alt, body.TerrainAltitude(lat, lon, true),
                    index, rec.VesselName, site);
            return alt;
        }

        /// <summary>
        /// Whether a ship that ended Landed stood on a floating ship: it touched another ship
        /// (<see cref="SurfacePosition.standingShips"/>) where the ground lies under the sea. False
        /// for a recording from before the note. Pure.
        /// </summary>
        internal static bool StoodOnFloatingShip(Recording rec, bool ocean, double ground)
        {
            List<StandingShipNote> notes = rec?.TerminalPosition?.standingShips;
            return ocean && ground < 0.0 && notes != null && notes.Exists(n => n.touching);
        }

        /// <summary>
        /// The altitude that keeps a ship's height over the ground when it moves between two spots.
        /// The bare terrain is read at both, so a runway or pad under the ship cancels out. A ship
        /// on dry land moved over water goes to the sea level, not to the sea floor. Pure.
        /// </summary>
        internal static double ShiftAltitudeWithGround(double alt, double fromGround, double toGround, bool ocean)
        {
            if (ocean && fromGround >= 0.0)
                toGround = Math.Max(0.0, toGround);
            double shift = toGround - fromGround;
            return double.IsNaN(shift) || double.IsInfinity(shift) ? alt : alt + shift;
        }

        /// <summary>
        /// Why a recorded place is free: the nearest ship is far off, or it is near and the two
        /// ships' own shapes do not meet.
        /// </summary>
        internal static string FormatClearDistance(SpawnCollisionDetector.DeOverlapResult deOverlap)
        {
            const double min = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters;
            bool near = deOverlap.NearestBlockerMeters < min;
            return string.Format(CultureInfo.InvariantCulture, near
                    ? "nearest={0:F1}m, own shapes clear by more than {2:F2}m"
                    : "nearest={0:F1}m >= min={1:F0}m",
                deOverlap.NearestBlockerMeters, min, SpawnCollisionDetector.OwnShapeMarginMeters);
        }

        /// <summary>
        /// The end-of-recording de-overlap line, worded like the Space Center's
        /// (<c>De-overlap for #N "name": nudged ...</c>) so the lanes that forbid a nudge of a
        /// cluster member cover both spawn sites.
        /// </summary>
        internal static string FormatEndOfRecordingDeOverlapLine(
            int index, string vesselName, SpawnCollisionDetector.DeOverlapResult deOverlap,
            int existingCount, double fromLat, double fromLon, double fromAlt, double toAlt)
        {
            var ic = CultureInfo.InvariantCulture;
            string min = SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters.ToString("F0", ic);
            if (!deOverlap.Nudged)
            {
                return $"De-overlap for #{index} \"{vesselName}\": clear " +
                    $"(site=end-of-recording, existing unloaded landed={existingCount}, " +
                    FormatClearDistance(deOverlap) + ")";
            }
            return $"De-overlap for #{index} \"{vesselName}\": " +
                $"nudged {deOverlap.NudgeMeters.ToString("F1", ic)}m " +
                $"(site=end-of-recording, existing unloaded landed={existingCount}, " +
                $"nearest now={deOverlap.NearestBlockerMeters.ToString("F1", ic)}m, min={min}m" +
                (deOverlap.NudgedForSize ? ", ships' size" : "") +
                (deOverlap.Exhausted ? ", spiral-exhausted" : "") + ") " +
                $"lat {fromLat.ToString("F6", ic)}->{deOverlap.Latitude.ToString("F6", ic)} " +
                $"lon {fromLon.ToString("F6", ic)}->{deOverlap.Longitude.ToString("F6", ic)} " +
                $"alt {fromAlt.ToString("F1", ic)}->{toAlt.ToString("F1", ic)}";
        }

        private static void ApplyResolvedSpawnStateOverrides(
            Recording rec,
            int index,
            TrajectoryPoint lastPt,
            double spawnLat,
            double spawnLon,
            double spawnAlt,
            bool isEva,
            bool isBreakupContinuous,
            bool useRecordedTerminalOrbit,
            Quaternion? groundTurn)
        {
            // EVA spawn position fix: update the snapshot's lat/lon/alt to the recording
            // endpoint. The snapshot was captured at EVA start (kerbal on the pod's ladder),
            // but the kerbal walked to a different location during the recording. Without
            // this override, the kerbal spawns on top of the parent vessel and grabs its
            // ladder, triggering KSP's "Kerbals on a ladder — cannot save" error.
            // On the recorded-terminal-orbit path the position is the orbit propagated to the
            // spawn UT, so the endpoint's surface-relative rotation (valid only at the endpoint
            // and its UT) is not applied, the same rule as breakup-continuous below.
            if (isEva && rec.VesselSnapshot != null)
            {
                ApplyResolvedSpawnStateToSnapshot(
                    rec.VesselSnapshot,
                    rec,
                    lastPt,
                    spawnLat,
                    spawnLon,
                    spawnAlt,
                    index,
                    rec.VesselName,
                    allowPreferredRotation: !useRecordedTerminalOrbit);
            }

            // Breakup-continuous recordings: snapshot position is from breakup time (mid-air).
            // RespawnVessel uses raw snapshot position, so override it with the trajectory
            // endpoint. Same pattern as EVA fix above. (#224)
            if (!isEva && isBreakupContinuous && rec.VesselSnapshot != null)
            {
                ApplyResolvedSpawnStateToSnapshot(
                    rec.VesselSnapshot,
                    rec,
                    lastPt,
                    spawnLat,
                    spawnLon,
                    spawnAlt,
                    index,
                    rec.VesselName,
                    allowPreferredRotation: !useRecordedTerminalOrbit,
                    stripEvaLadder: false,
                    groundTurn: groundTurn);
            }

            // Surface terminal override: for any LANDED/SPLASHED recording, the snapshot
            // position may be from mid-flight (captured before the vessel reached its final
            // rest position). ResolveSpawnPosition clamped the altitude, but RespawnVessel
            // uses the raw snapshot. Override position and rotation so the vessel spawns
            // in its near-landing orientation, not the mid-flight descent pose. (#231)
            if (!isEva && !isBreakupContinuous && rec.VesselSnapshot != null
                && IsSurfaceTerminal(rec.TerminalStateValue))
            {
                ApplyResolvedSpawnStateToSnapshot(
                    rec.VesselSnapshot,
                    rec,
                    lastPt,
                    spawnLat,
                    spawnLon,
                    spawnAlt,
                    index,
                    rec.VesselName,
                    stripEvaLadder: false,
                    groundTurn: groundTurn);
            }
        }

        /// <summary>
        /// Prepares the vessel snapshot for spawning: corrects unsafe situation,
        /// strips crew from destroyed recordings, and builds the exclude crew set.
        /// </summary>
        private static HashSet<string> PrepareSnapshotForSpawn(Recording rec, int index)
        {
            // Correct unsafe snapshot situation before spawning (#169).
            // Vessels captured mid-flight have sit=FLYING but terminal state may be Landed/Orbiting.
            // Without correction, KSP's on-rails pressure check destroys the vessel immediately.
            VesselSnapshotOps.CorrectUnsafeSnapshotSituation(rec.VesselSnapshot, rec.TerminalStateValue);

            // Crew protection: strip crew from spawn snapshot when recording ended in
            // destruction to prevent killing crew during spawn-death cycles (#114).
            // Modifies the snapshot in-place — acceptable for Destroyed recordings
            // since they won't be re-spawned (blocked by FLYING/non-leaf checks).
            if (ShouldStripCrewForSpawn(rec))
            {
                if (rec.VesselSnapshot != null)
                {
                    int stripped = VesselSnapshotOps.StripAllCrewFromSnapshot(rec.VesselSnapshot)
                        + FrozenCrewSnapshot.Drop(rec.VesselSnapshot, name => true).Count;
                    ParsekLog.Info("Spawner",
                        $"Stripped {stripped} crew from spawn snapshot for destroyed recording " +
                        $"#{index} ({rec.VesselName}) — prevents crew death on spawn");
                }
            }

            // Build exclude set once for all spawn paths (EVA'd crew spawn via child recordings)
            return BuildExcludeCrewSet(rec);
        }

        private static TrajectoryPoint? LastPointOrNull(Recording rec)
        {
            return rec.Points != null && rec.Points.Count > 0
                ? (TrajectoryPoint?)rec.Points[rec.Points.Count - 1]
                : null;
        }

        /// <summary>
        /// Checks bounding box overlap collisions (the KSC exclusion zone is a retirement,
        /// settled before this runs by TryRetireEndedFlightAtKsc). On bounding-box
        /// overlap, runs the duplicate-blocker recovery path (#112) first; if that doesn't
        /// clear the overlap, runs the subdivided trajectory walkback (#264) to find an
        /// earlier collision-free sub-step. The walkback is now applied to EVA kerbals too
        /// (the previous `!isEva` guard was removed because the endpoint-spawn path now
        /// places EVAs accurately and can overlap with a parent vessel).
        ///
        /// Returns <c>blocked=true</c> to tell the caller to skip spawning this frame.
        /// On successful walkback, returns <c>blocked=false</c> with the rewritten
        /// <c>(lat, lon, alt, pos)</c>; the caller must honour these values when dispatching
        /// to <c>SpawnAtPosition</c>/<c>RespawnVessel</c>. Resets CollisionBlockCount on a
        /// clear or walkback-rewritten path.
        /// </summary>
        private static (bool blocked, double lat, double lon, double alt, Vector3d pos) CheckSpawnCollisions(
            Recording rec, int index, bool isEva, CelestialBody body,
            double spawnLat, double spawnLon, double spawnAlt, Vector3d spawnPos,
            uint exemptVesselPid, ref Quaternion? groundTurn,
            OrbitRouteSpawn orbitRoute = null)
        {
            // The KSC exclusion zone (#170) is no longer a block here: a flight that ends
            // parked in it is retired before any spawn route runs (TryRetireEndedFlightAtKsc,
            // operator ruling 2026-09-23), at the same resolved position. The only spawns
            // that could still land in the zone are non-parked terminals (an orbit whose
            // propagated sub-point crosses the pad; the old lat/lon-only check blocked it
            // at any altitude) and un-finalized recordings with no situation evidence,
            // neither of which is a vessel parked on KSC infrastructure.

            // Bounding box overlap check — block spawn if overlapping a loaded vessel.
            // Applies to EVA kerbals too (#264) — the previous skip was based on the
            // assumption that EVAs spawn exactly where recorded, which was broken before
            // the #264 fix landed.
            // The box is turned with the craft (todo SPAWN-BOX-IGNORES-ROTATION): the attitude it
            // is spawned with, at the end point and on every walkback step alike.
            SpawnBox spawnBox = ResolveSpawnBox(rec, rec.VesselSnapshot, LastPointOrNull(rec), body,
                placedByOrbit: orbitRoute != null);
            if (isEva)
            {
                ParsekLog.VerboseRateLimited("Spawner", "eva-bounds-" + index,
                    $"CheckSpawnCollisions: EVA bounds={spawnBox.Local.size} for #{index} ({rec.VesselName})");
            }
            // The active vessel blocks every spawn, EVA or not (todo
            // GC9-SPAWN-IGNORES-ACTIVE-VESSEL): a vessel the player parked on the spawn spot
            // is a real obstacle and the walkback finds a clear position behind it. A live
            // source vessel of the same launch is normally adopted before this runs; the #226
            // replay bypass skips that adoption on purpose, and its duplicate must not appear
            // inside the vessel the player flies either.
            // A ship on the surface comes back exactly where it stood unless something stands in that
            // very place, so there its own shape is tested (owner ruling 2026-12-29).
            bool standing = orbitRoute == null && IsSurfaceTerminal(rec.TerminalStateValue);
            if (groundTurn.HasValue)
                spawnBox.WorldRotation = ResolveTurnedWorldRotation(rec, rec.VesselSnapshot, body, groundTurn);
            var (overlap, overlapDist, blockerName, blockerVessel) =
                SpawnCollisionDetector.CheckRecordedPlace(
                    spawnPos, spawnBox, standing, exemptVesselPid, rec, "end-of-recording");
            if (overlap)
            {
                // Precedence: duplicate-blocker-recovery FIRST (#112), walkback SECOND (#264).
                // A quicksave-loaded duplicate takes one frame to recover via
                // ShipConstruction.RecoverVesselFromFlight; if that clears the overlap, the
                // original position is still valid and we must NOT walk back unnecessarily.
                if (ShouldEnterDuplicateBlockerRecovery(
                        rec,
                        blockerVessel != null && blockerVessel.loaded,
                        blockerVessel != null ? blockerVessel.persistentId : 0u,
                        blockerVessel != null ? AnchorDetector.TryReadLiveVesselGuid(blockerVessel) : null,
                        blockerVessel != null && blockerVessel == FarWatchPlayerVessel.Resolve()))
                {
                    ParsekLog.Warn("Spawner",
                        $"Duplicate blocker detected for #{index} ({rec.VesselName}): " +
                        $"recovering '{blockerName}' (pid={blockerVessel.persistentId}) at {overlapDist:F0}m — " +
                        $"likely quicksave-loaded duplicate (#112)");
                    // Parsek's OWN recovery — suppress the crew events stock fires from
                    // VesselRecovery so the P9a experience handler does not credit career
                    // XP for a recovery the player never performed.
                    using (SuppressionGuard.Crew())
                    {
                        ShipConstruction.RecoverVesselFromFlight(
                            blockerVessel.protoVessel, HighLogic.CurrentGame.flightState, true);
                    }
                    rec.DuplicateBlockerRecovered = true;
                    rec.CollisionBlockCount = 0;

                    // Re-check overlap after recovery — another vessel may still block
                    var (stillOverlap, recheckDist, recheckName, _) =
                        SpawnCollisionDetector.CheckRecordedPlace(
                            spawnPos, spawnBox, standing, exemptVesselPid, rec, "end-of-recording-post-recovery");
                    if (!stillOverlap)
                    {
                        // Blocker removed, no other overlap — fall through to spawn at original position
                        return (false, spawnLat, spawnLon, spawnAlt, spawnPos);
                    }

                    ParsekLog.Verbose("Spawner",
                        $"Post-recovery overlap persists for #{index}: '{recheckName}' at {recheckDist:F0}m — trying walkback");
                    // Fall through to the walkback branch
                }

                // An orbit-route spawn is placed by its orbit, not by a recorded point, so it
                // moves along its own orbit instead of walking back (owner ruling 2026-11-21).
                if (orbitRoute != null)
                    return ResolveOrbitRouteOverlap(rec, index, body, spawnBox, exemptVesselPid,
                        blockerName, overlapDist, spawnLat, spawnLon, spawnAlt, spawnPos, orbitRoute);

                // Walkback: if the recording has enough trajectory points that place on the
                // spawn body, step backward with 1.5 m linear sub-steps until we find a clear
                // position (#264). Relative-section anchor offsets and other-body points are
                // never read as lat/lon here.
                List<TrajectoryPoint> walkPoints = rec.Points != null && rec.Points.Count > 1
                    ? SpawnCollisionDetector.ResolveWalkbackPointsOnBody(
                        rec.Points, rec.TrackSections, body.name,
                        $"end-of-recording #{index} ({rec.VesselName})")
                    : null;
                if (standing)
                {
                    if (TryResolveSpotForTakenPlace(rec, index, body, spawnBox, walkPoints, exemptVesselPid,
                            blockerName, spawnLat, spawnLon, spawnAlt, out SurfaceSpawnPlace place))
                    {
                        rec.CollisionBlockCount = 0;
                        groundTurn = place.GroundTurn;
                        ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                            "CheckSpawnCollisions: #{0} ({1}) comes back {2:F1}m from its place - '{3}' stands in it",
                            index, rec.VesselName, place.Spot.NudgeMeters, blockerName ?? "(unknown)"));
                        return (false, place.Spot.Latitude, place.Spot.Longitude, place.Altitude,
                            body.GetWorldSurfacePosition(place.Spot.Latitude, place.Spot.Longitude, place.Altitude));
                    }
                    if (walkPoints != null && walkPoints.Count > 1)
                    {
                        AbandonWalkbackExhaustedSpawn(rec, index);
                        return (true, spawnLat, spawnLon, spawnAlt, spawnPos);
                    }
                }
                else if (walkPoints != null && walkPoints.Count > 1)
                {
                    double walkLat, walkLon, walkAlt;
                    bool walked = TryWalkbackForEndOfRecordingSpawn(
                        rec, index, spawnBox, body, out walkLat, out walkLon, out walkAlt,
                        exemptVesselPid, walkPoints);
                    if (walked)
                    {
                        Vector3d walkPos = body.GetWorldSurfacePosition(walkLat, walkLon, walkAlt);
                        rec.CollisionBlockCount = 0;
                        ParsekLog.Info("Spawner",
                            $"CheckSpawnCollisions: walkback rewrote spawn position for #{index} ({rec.VesselName}) — " +
                            $"original overlap with '{blockerName}' at {overlapDist:F0}m cleared");
                        return (false, walkLat, walkLon, walkAlt, walkPos);
                    }
                    // Walkback exhausted — TryWalkbackForEndOfRecordingSpawn already set
                    // SpawnAbandoned / WalkbackExhausted / VesselSpawned. Report blocked.
                    return (true, spawnLat, spawnLon, spawnAlt, spawnPos);
                }

                // Fallback for 1-point / empty trajectories (synthetic recordings), or a
                // trajectory whose walkable run on the spawn body is a single point:
                // use the existing CollisionBlockCount / MaxCollisionBlocks retry path.
                rec.CollisionBlockCount++;
                if (ShouldAbandonCollisionBlockedSpawn(rec.CollisionBlockCount, MaxCollisionBlocks))
                {
                    rec.VesselSpawned = true;   // prevent ShouldSpawnAtRecordingEnd from returning true
                    rec.SpawnAbandoned = true;  // prevent vessel-gone check from resetting VesselSpawned
                    ParsekLog.Warn("Spawner",
                        $"Spawn ABANDONED for #{index} ({rec.VesselName}): collision-blocked for " +
                        $"{rec.CollisionBlockCount} consecutive frames by '{blockerName}' at {overlapDist:F0}m " +
                        $"(single-point trajectory, no walkback possible) — giving up (max={MaxCollisionBlocks})");
                }
                else
                {
                    ParsekLog.VerboseRateLimited("Spawner",
                        "collision-block-" + index,
                        $"Spawn blocked for #{index} ({rec.VesselName}): overlaps '{blockerName}' at {overlapDist:F0}m " +
                        $"(single-point trajectory) — will retry next frame (block={rec.CollisionBlockCount}/{MaxCollisionBlocks})");
                }
                return (true, spawnLat, spawnLon, spawnAlt, spawnPos);
            }

            // Reset collision block counter on successful spawn path
            rec.CollisionBlockCount = 0;
            return (false, spawnLat, spawnLon, spawnAlt, spawnPos);
        }

        /// <summary>
        /// The orbit-route state an end-of-recording spawn carries through its collision check:
        /// the recorded terminal orbit propagated to <see cref="UT"/>, and what the clearance
        /// did with it (<see cref="OrbitSpawnClearanceOutcome.Clear"/> until something moves it).
        /// </summary>
        private sealed class OrbitRouteSpawn
        {
            internal Orbit Orbit;
            internal double UT;
            internal OrbitSpawnClearanceResult Clearance;
        }

        /// <summary>
        /// Collision handling of an end-of-recording spawn. A spawn with no orbit override
        /// (landed, splashed, EVA, breakup or point-placed) runs <see cref="CheckSpawnCollisions"/>
        /// and its walkback unchanged. A recorded-terminal-orbit spawn (Orbiting or an escape
        /// path, todo SPAWN-ORBITAL-WALKBACK-NOT-WHERE-IT-SPAWNS) is placed by its orbit: an
        /// asteroid or comet at the spawn point pushes it out and gives it the rock's velocity
        /// (todo SPAWN-RESTING-ON-ROCK); another loaded vessel moves it along its own orbit; no
        /// clear spot takes the blocked retry path. A moved orbit replaces
        /// <paramref name="orbit"/> / <paramref name="velocity"/> and re-runs the terminal-orbit
        /// spawn safety check on it.
        /// </summary>
        private static (bool blocked, double lat, double lon, double alt, Vector3d pos) ResolveEndOfRecordingSpawnCollision(
            Recording rec, int index, bool isEva, CelestialBody body, double spawnUT,
            double spawnLat, double spawnLon, double spawnAlt, Vector3d spawnPos, uint exemptVesselPid,
            ref Orbit orbit, ref Vector3d velocity, ref Quaternion? groundTurn)
        {
            if (orbit == null)
                return CheckSpawnCollisions(rec, index, isEva, body,
                    spawnLat, spawnLon, spawnAlt, spawnPos, exemptVesselPid, ref groundTurn);

            var route = new OrbitRouteSpawn
            {
                Orbit = orbit,
                UT = spawnUT,
                Clearance = new OrbitSpawnClearanceResult { Outcome = OrbitSpawnClearanceOutcome.Clear },
            };
            (bool blocked, double lat, double lon, double alt, Vector3d pos) collision;
            SpawnBox spawnBox = ResolveSpawnBox(rec, rec.VesselSnapshot, LastPointOrNull(rec), body,
                placedByOrbit: true);
            if (SpawnCollisionDetector.TryResolveRockAtOrbitSpawn(
                    orbit, body, spawnUT, spawnBox, OrbitRouteCollisionPadding, exemptVesselPid, rec,
                    "end-of-recording", OrbitRouteLogContext(rec, index), out route.Clearance))
            {
                collision = route.Clearance.CanSpawn
                    ? AcceptOrbitRouteClearance(rec, body, route.Clearance)
                    : BlockOrbitRouteSpawn(rec, index, route.Clearance.BlockerName,
                        spawnLat, spawnLon, spawnAlt, spawnPos);
            }
            else
            {
                collision = CheckSpawnCollisions(rec, index, isEva, body,
                    spawnLat, spawnLon, spawnAlt, spawnPos, exemptVesselPid, ref groundTurn, route);
            }
            if (collision.blocked || !route.Clearance.StateChanged)
                return collision;

            orbit = route.Clearance.Orbit;
            velocity = route.Clearance.VelocityZup;
            if (!TryPassTerminalOrbitSpawnSafety(rec, index, body, orbit, spawnUT, collision.alt, out _))
            {
                ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "Spawn #{0} ({1}): the {2} orbit did not pass the terminal orbit spawn safety check - not spawned now",
                    index, rec.VesselName, route.Clearance.Outcome));
                return (true, collision.lat, collision.lon, collision.alt, collision.pos);
            }
            return collision;
        }

        /// <summary>Padding the orbit-route clearance adds around the spawn bounds (the end-spawn check's).</summary>
        private const float OrbitRouteCollisionPadding = 5f;

        private static string OrbitRouteLogContext(Recording rec, int index)
        {
            return string.Format(CultureInfo.InvariantCulture, "#{0} ({1})", index, rec?.VesselName ?? "(unknown)");
        }

        /// <summary>
        /// The overlap branch of <see cref="CheckSpawnCollisions"/> for an orbit-route spawn: the
        /// phase search along its own orbit, then the spawn at the clear phase, or the blocked
        /// retry path when none is clear within the bound.
        /// </summary>
        private static (bool blocked, double lat, double lon, double alt, Vector3d pos) ResolveOrbitRouteOverlap(
            Recording rec, int index, CelestialBody body, SpawnBox spawnBox, uint exemptVesselPid,
            string blockerName, float overlapDist,
            double spawnLat, double spawnLon, double spawnAlt, Vector3d spawnPos, OrbitRouteSpawn route)
        {
            route.Clearance = SpawnCollisionDetector.SearchClearOrbitPhase(
                route.Orbit, body, route.UT, spawnBox, OrbitRouteCollisionPadding, exemptVesselPid, rec,
                "end-of-recording", OrbitRouteLogContext(rec, index), blockerName);
            if (!route.Clearance.CanSpawn)
                return BlockOrbitRouteSpawn(rec, index, route.Clearance.BlockerName ?? blockerName,
                    spawnLat, spawnLon, spawnAlt, spawnPos);

            ParsekLog.Info("Spawner", string.Format(CultureInfo.InvariantCulture,
                "CheckSpawnCollisions: orbit phase shift moved the spawn of #{0} ({1}) {2:F1}m ({3:F3}s) " +
                "along its own orbit - original overlap with '{4}' at {5:F0}m cleared",
                index, rec.VesselName, route.Clearance.ShiftMeters, route.Clearance.ShiftSeconds,
                blockerName ?? "(unknown)", overlapDist));
            return AcceptOrbitRouteClearance(rec, body, route.Clearance);
        }

        /// <summary>A clear orbit-route result as spawn coordinates; resets the block counter.</summary>
        private static (bool blocked, double lat, double lon, double alt, Vector3d pos) AcceptOrbitRouteClearance(
            Recording rec, CelestialBody body, OrbitSpawnClearanceResult clearance)
        {
            rec.CollisionBlockCount = 0;
            Vector3d pos = clearance.WorldPos;
            body.GetLatLonAlt(pos, out double lat, out double lon, out double alt);
            return (false, lat, lon, alt, pos);
        }

        /// <summary>
        /// An orbit-route spawn with no clear spot: today's blocked outcome for a spawn that
        /// cannot walk back. It retries next frame (the playback policy holds the ghost) and is
        /// abandoned after <see cref="MaxCollisionBlocks"/> consecutive blocked frames. Never
        /// spawned overlapping.
        /// </summary>
        internal static (bool blocked, double lat, double lon, double alt, Vector3d pos) BlockOrbitRouteSpawn(
            Recording rec, int index, string blockerName,
            double spawnLat, double spawnLon, double spawnAlt, Vector3d spawnPos)
        {
            rec.CollisionBlockCount++;
            if (ShouldAbandonCollisionBlockedSpawn(rec.CollisionBlockCount, MaxCollisionBlocks))
            {
                rec.VesselSpawned = true;
                rec.SpawnAbandoned = true;
                ParsekLog.Warn("Spawner", string.Format(CultureInfo.InvariantCulture,
                    "Spawn ABANDONED for #{0} ({1}): orbit spawn collision-blocked for {2} consecutive frames by '{3}' " +
                    "(no clear spot within {4:F0}m along its orbit) - giving up (max={5})",
                    index, rec.VesselName, rec.CollisionBlockCount, blockerName ?? "(unknown)",
                    OrbitSpawnClearance.PhaseShiftMaxMeters, MaxCollisionBlocks));
            }
            else
            {
                ParsekLog.VerboseRateLimited("Spawner", "collision-block-" + index, string.Format(CultureInfo.InvariantCulture,
                    "Spawn blocked for #{0} ({1}): overlaps '{2}' (orbit spawn, no clear spot within {3:F0}m along its orbit) " +
                    "- will retry next frame (block={4}/{5})",
                    index, rec.VesselName, blockerName ?? "(unknown)", OrbitSpawnClearance.PhaseShiftMaxMeters,
                    rec.CollisionBlockCount, MaxCollisionBlocks));
            }
            return (true, spawnLat, spawnLon, spawnAlt, spawnPos);
        }

        /// <summary>
        /// Walk backward along the recording's trajectory with 1.5 m linear sub-steps,
        /// looking for the first position whose bounding box does NOT overlap any loaded
        /// vessel. On success, writes the walkback position into the out parameters and
        /// returns true. On exhaustion (entire trajectory overlaps) returns false, and with
        /// <paramref name="abandonWhenExhausted"/> marks the recording with SpawnAbandoned +
        /// WalkbackExhausted + VesselSpawned.
        ///
        /// Used by CheckSpawnCollisions for end-of-recording spawns when the endpoint
        /// overlaps a loaded vessel (typically the parent vessel for an EVA recording).
        /// Unlike VesselGhoster's point-granularity walkback, this runs with metric-step
        /// subdivision so fast-moving trajectories don't skip 10-50 m per iteration. (#264)
        /// </summary>
        internal static bool TryWalkbackForEndOfRecordingSpawn(
            Recording rec, int index, SpawnBox spawnBox, CelestialBody body,
            out double walkLat, out double walkLon, out double walkAlt,
            uint exemptVesselPid = 0,
            List<TrajectoryPoint> walkPoints = null,
            bool abandonWhenExhausted = true,
            List<LandedSpot> shipsNotLoaded = null,
            LandedFootprint footprint = default)
        {
            walkLat = 0;
            walkLon = 0;
            walkAlt = 0;

            if (rec == null || rec.Points == null || rec.Points.Count == 0 || body == null)
            {
                ParsekLog.Verbose("Spawner",
                    $"TryWalkbackForEndOfRecordingSpawn: rec/body null or empty trajectory for #{index} — cannot walkback");
                return false;
            }

            if (walkPoints == null)
                walkPoints = SpawnCollisionDetector.ResolveWalkbackPointsOnBody(
                    rec.Points, rec.TrackSections, body.name,
                    $"end-of-recording #{index} ({rec.VesselName})");

            // Every candidate is checked against the active vessel too (todo
            // GC9-SPAWN-IGNORES-ACTIVE-VESSEL), the same rule as the endpoint check, and at the
            // altitude the ship is put at there, never at the recorded one.
            Func<double, double, double, Quaternion?, WalkbackSpot> spotAt =
                BuildWalkbackAltitudeRule(rec, index, body, walkPoints, "walkback");
            // The walk stops at the first clear spot, so the last one asked for is the one it returns.
            WalkbackSpot spot = default(WalkbackSpot);
            double atLat = 0.0, atLon = 0.0;
            var walkResult = SpawnCollisionDetector.WalkbackAlongTrajectorySubdividedDetailed(
                walkPoints,
                body.Radius,
                SpawnCollisionDetector.DefaultWalkbackStepMeters,
                (lat, lon, alt) =>
                {
                    atLat = lat;
                    atLon = lon;
                    return body.GetWorldSurfacePosition(lat, lon, alt);
                },
                (worldPos, candidateUT, candidateRotation) =>
                {
                    // A ship put back a moment ago in this same frame has no colliders yet.
                    if (shipsNotLoaded != null && SpawnCollisionDetector.IsRecordedPlaceTaken(atLat, atLon,
                            shipsNotLoaded, SpawnCollisionDetector.DefaultLandedSpawnSeparationMeters,
                            body.Radius, footprint, out _, out _))
                        return true;
                    var (ov, _, _, _) = SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels(
                        worldPos, spawnBox, 5f, exemptVesselPid,
                        spawningRecording: rec, site: "end-of-recording-walkback",
                        candidateUT: candidateUT, surfaceReturn: IsSurfaceTerminal(rec.TerminalStateValue));
                    return ov;
                },
                (lat, lon, alt, candidateRotation) =>
                    (spot = spotAt(lat, lon, alt, spawnBox.WorldRotation)).Altitude);

            if (walkResult.found)
            {
                walkLat = walkResult.point.latitude;
                walkLon = walkResult.point.longitude;
                walkAlt = walkResult.point.altitude;
                spot.LogChosen(rec, index, "walkback", walkLat, walkLon);

                ParsekLog.Info("Spawner",
                    $"TryWalkbackForEndOfRecordingSpawn: found clear position for #{index} ({rec.VesselName}) " +
                    $"lat={walkLat.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"lon={walkLon.ToString("F6", System.Globalization.CultureInfo.InvariantCulture)} " +
                    $"alt={walkAlt.ToString("F1", System.Globalization.CultureInfo.InvariantCulture)}");
                return true;
            }

            if (abandonWhenExhausted)
                AbandonWalkbackExhaustedSpawn(rec, index);
            else
                ParsekLog.Info("Spawner",
                    $"TryWalkbackForEndOfRecordingSpawn: no clear spot on the track of #{index} ({rec.VesselName})");
            return false;
        }

        /// <summary>
        /// Gives a spawn up for this scene because no clear spot was found. Marked so the UI and the
        /// diagnostics can tell it from the MaxCollisionBlocks path and a KSC retirement.
        /// </summary>
        private static void AbandonWalkbackExhaustedSpawn(Recording rec, int index)
        {
            rec.SpawnAbandoned = true;
            rec.WalkbackExhausted = true;
            rec.VesselSpawned = true; // prevent vessel-gone check from resetting VesselSpawned
            ParsekLog.Warn("Spawner",
                $"Spawn ABANDONED for #{index} ({rec.VesselName}): entire trajectory overlaps " +
                $"with loaded vessels — walkback exhausted");
        }

        /// <summary>
        /// The altitude rule of a surface spawn that walks back: (lat, lon, recorded altitude,
        /// world attitude) to the altitude the ship is put at there. The walkback asks it for
        /// every spot BEFORE it tests the spot, so what was tested is what is spawned: a ship that
        /// came down on a diagonal is 20 m up where its recording is clear of a craft parked at
        /// its landing spot, and on the ground there it may be inside it. Shared by the
        /// end-of-recording and the chain-tip walkback. A Splashed end takes
        /// <see cref="ResolveSplashedSpawnAltitude"/>, a placed ground part its seat, any other
        /// Landed end <see cref="ResolveLandedWalkbackSpot"/>.
        /// </summary>
        internal static Func<double, double, double, Quaternion?, WalkbackSpot> BuildWalkbackAltitudeRule(
            Recording rec, int index, CelestialBody body, List<TrajectoryPoint> walkPoints, string site)
        {
            if (rec == null || body == null || !IsSurfaceTerminal(rec.TerminalStateValue))
                return (lat, lon, alt, attitude) => new WalkbackSpot
                {
                    Altitude = alt, RecordedAltitude = alt, Ground = double.NaN, Terrain = double.NaN,
                    Placed = WalkbackSpot.PlacedRecorded,
                };
            if (rec.TerminalStateValue == TerminalState.Splashed)
                return (lat, lon, alt, attitude) =>
                {
                    double seaFloor = body.TerrainAltitude(lat, lon, true);
                    return new WalkbackSpot
                    {
                        Altitude = ResolveSplashedSpawnAltitude(alt, seaFloor, index, rec.VesselName, site),
                        RecordedAltitude = alt, Ground = seaFloor, GroundSource = "sea floor",
                        Terrain = seaFloor, Placed = WalkbackSpot.PlacedSplashed,
                    };
                };
            if (IsAnchoredGroundPartSnapshot(rec.VesselSnapshot))
                return (lat, lon, alt, attitude) =>
                {
                    double terrain = LiveGround.ReadAltitude(body, lat, lon);
                    return new WalkbackSpot
                    {
                        Altitude = SeatPlacedGroundPartSpawnAltitude(rec, body, lat, lon, alt, index, site),
                        RecordedAltitude = alt, Ground = terrain, GroundSource = "terrain",
                        Terrain = terrain, Placed = WalkbackSpot.PlacedSeated,
                    };
                };

            List<Vector3> parts = SpawnCollisionDetector.ReadPartPositions(rec.VesselSnapshot);
            double endAltitude = walkPoints != null && walkPoints.Count > 0
                ? walkPoints[walkPoints.Count - 1].altitude
                : double.NaN;
            double recordedClearance =
                PlacedGroundPartClearanceSourceAltitude(rec, endAltitude) - rec.TerrainHeightAtEnd;
            return (lat, lon, alt, attitude) =>
            {
                double terrain = LiveGround.ReadAltitude(body, lat, lon);
                ResolveWalkbackGroundRay(alt, terrain, out double startAlt, out double length);
                double collider = CastDownOntoScenery(body, lat, lon, startAlt, length, out string hit);
                WalkbackSpot spot = ResolveLandedWalkbackSpot(alt, collider, terrain, body.ocean, recordedClearance,
                    SpawnCollisionDetector.LowestPartBelowRoot(
                        parts, attitude, (Vector3)body.GetSurfaceNVector(lat, lon)));
                ParsekLog.VerboseRateLimited("Spawner",
                    "walkback-spot|" + site + "|" + index.ToString(CultureInfo.InvariantCulture) + "|" + rec.VesselName,
                    $"Walkback spot tested for #{index} ({rec.VesselName}) site={site}: {spot.Describe()} " +
                    (hit ?? "(no collider under it)"));
                return spot;
            };
        }

        /// <summary>
        /// The ray that looks for the ground of a walkback spot: from just above the higher of the
        /// recorded altitude and the terrain, so a roof or an arch over the spot is not taken for
        /// the ground, down past the terrain, so it reaches the ground from any height of a
        /// descent. Pure.
        /// </summary>
        internal static void ResolveWalkbackGroundRay(
            double recordedAlt, double terrainAlt, out double startAlt, out double length)
        {
            startAlt = Math.Max(recordedAlt, terrainAlt) + SceneryRayStartAboveMeters;
            length = startAlt - terrainAlt + WalkbackRayBelowTerrainMeters;
        }

        /// <summary>
        /// Where a Landed ship is put at one walkback spot. The ground is the collider the ray
        /// hit, <paramref name="colliderAlt"/>; the ray passes through water, so for a ship still
        /// above the sea (<paramref name="ocean"/>) it is the sea level. A ship under water, or
        /// wading, rests on the sea floor and is Landed there (stock <c>Vessel.updateSituation</c>
        /// tests Landed before Splashed), and stays on it. The recorded altitude stands
        /// from the height at which the ship's lowest part is out of the ground up to
        /// <see cref="WalkbackSurfaceSnapThresholdMeters"/> above that. Below it the ship is
        /// lifted to its standing height (<see cref="ResolveStandingRootHeight"/>); above it the
        /// ship was still coming down, and is put down to that height, since a ship left in the
        /// air falls. Without a hit (NaN: the ground is not loaded) the bare terrain can lie far
        /// under a runway, so the ship is only ever lifted, to at least
        /// <see cref="UndergroundSafetyFloorMeters"/> over it. Pure.
        /// </summary>
        internal static WalkbackSpot ResolveLandedWalkbackSpot(
            double recordedAlt, double colliderAlt, double terrainAlt, bool ocean,
            double recordedClearance, double lowestPartBelowRoot)
        {
            bool hit = !double.IsNaN(colliderAlt);
            double ground = hit ? colliderAlt : terrainAlt;
            string groundSource = hit ? "collider" : "terrain, no collider hit";
            double standing = ResolveStandingRootHeight(recordedClearance, lowestPartBelowRoot, out _);
            double needed = Math.Max(lowestPartBelowRoot, standing - WalkbackSurfaceClearanceMeters);
            if (!hit)
            {
                standing = Math.Max(standing, UndergroundSafetyFloorMeters);
                needed = Math.Max(needed, UndergroundSafetyFloorMeters);
            }

            bool standsOnSeaFloor = recordedAlt < 0.0
                || recordedAlt - ground <= needed + WalkbackSurfaceSnapThresholdMeters;
            if (ocean && ground < 0.0 && !standsOnSeaFloor)
            {
                ground = 0.0;
                groundSource = "sea level";
            }

            double height = recordedAlt - ground;
            bool inGround = height < needed;
            bool inTheAir = hit && height > needed + WalkbackSurfaceSnapThresholdMeters;
            return new WalkbackSpot
            {
                Altitude = inGround || inTheAir ? ground + standing : recordedAlt,
                RecordedAltitude = recordedAlt,
                Ground = ground,
                GroundSource = groundSource,
                Terrain = terrainAlt,
                LowestPartBelowRoot = lowestPartBelowRoot,
                Placed = inGround ? WalkbackSpot.PlacedLifted : inTheAir ? WalkbackSpot.PlacedDown : WalkbackSpot.PlacedRecorded,
            };
        }

        /// <summary>
        /// How high above the ground the root part of a landed ship stands, with a little air
        /// under the ship; never under <see cref="WalkbackSurfaceClearanceMeters"/>. The root of
        /// an upright rocket is its pod, so "1 m above the ground" would bury the rest (todo
        /// WALKBACK-SNAPS-TALL-SHIP-DOWN). The clearance recorded at the end of the flight is
        /// taken when the ship's own shape allows it: not less than
        /// <paramref name="lowestPartBelowRoot"/> and not far over it, since the stored ground
        /// height can be the bare terrain under a runway or the top of the ship itself (three
        /// rovers of the fixture saves). Otherwise the lowest part goes
        /// <see cref="WalkbackSurfaceClearanceMeters"/> above the ground. Pure.
        /// </summary>
        internal static double ResolveStandingRootHeight(
            double recordedClearance, double lowestPartBelowRoot, out string source)
        {
            // A NaN clearance fails both comparisons.
            bool recorded = recordedClearance >= lowestPartBelowRoot
                && recordedClearance <= lowestPartBelowRoot + WalkbackClearanceAboveShapeMeters;
            source = recorded ? "recorded clearance" : "lowest part";
            return Math.Max(WalkbackSurfaceClearanceMeters, recorded
                ? recordedClearance + WalkbackRecordedClearanceMarginMeters
                : lowestPartBelowRoot + WalkbackSurfaceClearanceMeters);
        }

        /// <summary>
        /// Resolve spawn position. EVA and breakup-continuous recordings use the trajectory
        /// endpoint (snapshot position is stale — from EVA start or breakup time).
        /// Other recordings use the snapshot lat/lon/alt, falling back to the trajectory
        /// endpoint if snapshot lacks position data (#127).
        /// All paths fall through to altitude clamping for surface terminal states (#231).
        /// </summary>
        internal static void ResolveSpawnPosition(Recording rec, int index,
            TrajectoryPoint lastPt, out double lat, out double lon, out double alt)
        {
            SpawnCoordinateSource source = SelectSpawnCoordinates(
                rec, lastPt, out string endpointBodyName, out lat, out lon, out alt);

            if (source == SpawnCoordinateSource.EvaEndpoint
                || source == SpawnCoordinateSource.BreakupEndpoint)
            {
                string reason = source == SpawnCoordinateSource.EvaEndpoint
                    ? "EVA endpoint (snapshot is from EVA start)"
                    : "breakup-continuous endpoint (snapshot is from breakup time)";
                ParsekLog.Verbose("Spawner",
                    $"Spawn #{index} ({rec.VesselName}): using trajectory endpoint — {reason}");
            }
            else if (source == SpawnCoordinateSource.EndpointNoSnapshotPosition)
            {
                ParsekLog.Verbose("Spawner",
                    $"No snapshot lat/lon/alt for #{index} ({rec.VesselName}) — using trajectory endpoint for collision check");
            }

            // Safety net: clamp altitude for surface terminal states.
            // SPLASHED: the recorded depth, never above sea level and never into the sea floor
            // (owner ruling 2026-11-17), unless it stood on a ship that is still there
            // (ResolveSplashedEndAltitude).
            // LANDED: trust the recorded altitude (it's where the vessel came to rest — the
            // terminal state proves it had settled). Only push UP if the recorded altitude is
            // below its recorded height over the current PQS terrain (the surface has shifted
            // UP since recording — rare, e.g. KSP version change or terrain-mod changes). Do NOT
            // clamp DOWN to PQS terrain — that would bury vessels recorded on mesh objects
            // (Island Airfield, launchpad, KSC buildings) since body.TerrainAltitude() is
            // PQS-only and ignores placed colliders. Stock does not repair a wrong height here:
            // a LANDED vessel of two or more parts whose saved PQSMin / PQSMax match the body's
            // skips Vessel.CheckGroundCollision (stock Vessel.GoOffRails), so it would fall.
            if (rec.TerminalStateValue == TerminalState.Splashed)
            {
                double seaFloor = TryReadSeaFloorAltitude(endpointBodyName, lat, lon);
                alt = ResolveSplashedEndAltitude(rec, endpointBodyName, lat, lon, alt, seaFloor, index, "endpoint");
            }
            else if (rec.TerminalStateValue == TerminalState.Landed)
            {
                string bodyName = endpointBodyName;
                CelestialBody body = FlightGlobals.Bodies?.Find(b => b.name == bodyName);
                if (body != null)
                {
                    if (IsAnchoredGroundPartSnapshot(rec.VesselSnapshot))
                    {
                        alt = SeatPlacedGroundPartSpawnAltitude(rec, body, lat, lon, alt, index,
                            "resolve-spawn-position");
                    }
                    else
                    {
                        double pqsTerrain = LiveGround.ReadAltitude(body, lat, lon);
                        alt = ClampAltitudeForLanded(alt, pqsTerrain, index, rec.VesselName,
                            ResolveRecordedRestClearance(rec, lat, lon, alt));
                    }
                }
            }
        }

        /// <summary>
        /// The end-of-recording dead-crew guard (#170): when every kerbal in the recording's
        /// snapshot is dead, the spawn is settled as abandoned (VesselSpawned + SpawnAbandoned,
        /// abandon reason no-living-crew) instead of creating an empty crewed pod. An EVA
        /// recording is exempt unless its kerbal died in an uninstall gap (owner ruling 8),
        /// and any snapshot kerbal who did refuses the whole spawn. Runs on the resolved-position path and on both snapshot
        /// respawn fallbacks (no trajectory, unresolved endpoint body). Returns true when the
        /// spawn was abandoned.
        /// </summary>
        internal static bool TryAbandonEndOfRecordingSpawnForDeadCrew(Recording rec, int index)
        {
            if (rec == null || rec.VesselSnapshot == null)
                return false;
            if (!string.IsNullOrEmpty(rec.EvaCrewName))
                return TryAbandonEvaSpawnForGapDeadKerbal(rec, "eva #" + index);
            // Those who died in a part another flight broke off later are not the ship's any more.
            if (!ShouldBlockSpawnForDeadCrewInSnapshot(
                    ShipDamage.SnapshotAfterDamage(rec.VesselSnapshot, rec), out List<string> snapshotCrew))
                return false;
            rec.VesselSpawned = true;
            rec.SpawnAbandoned = true;
            SpawnWarpOutcomeWatch.NoteAbandonReason(
                rec, SpawnWarpOutcomeWatch.ReasonNoLivingCrew);
            var classified = ClassifySnapshotCrew(snapshotCrew);
            ParsekLog.Warn("Spawner",
                $"Spawn ABANDONED for #{index} ({rec.VesselName}): no spawnable crew — " +
                FormatSpawnableClassificationSummary(classified));
            return true;
        }

        /// <summary>
        /// The sea floor (or terrain) under (lat, lon) on the named body,
        /// <c>TerrainAltitude(lat, lon, true)</c>; NaN when the body is unknown or KSP is not
        /// running (headless tests), so the Splashed rule then applies no floor.
        /// </summary>
        internal static double TryReadSeaFloorAltitude(string bodyName, double lat, double lon)
        {
            if (string.IsNullOrEmpty(bodyName))
                return double.NaN;
            try
            {
                return ReadSeaFloorAltitudeCore(bodyName, lat, lon);
            }
            catch (Exception ex)
            {
                if (!IsHeadlessKspAccessFailure(ex))
                    throw;
                return double.NaN;
            }
        }

        // FlightGlobals stays in its own non-inlined method: its static initializer throws
        // outside KSP, and the caller must be able to catch that.
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadSeaFloorAltitudeCore(string bodyName, double lat, double lon)
        {
            CelestialBody body = FlightGlobals.Bodies?.Find(b => b.name == bodyName);
            return body != null ? body.TerrainAltitude(lat, lon, true) : double.NaN;
        }

        /// <summary>
        /// The altitude of a Splashed ship about to be put at the end of its recording, for every
        /// spawn path: its recorded height when it stands there on a ship that is still there and has
        /// not moved (stock calls a ship on a floating ship Splashed too,
        /// <c>Part.LandedCollisionChecks</c>), else <see cref="ResolveSplashedSpawnAltitude"/>. The
        /// overlap exemption asks the same question of the same place
        /// (<see cref="CoexistingTreeSiblingSpawn.ClassifyPlaceOnShip"/>), so the two agree. A place the
        /// ship is moved aside or walked back to is not the end and takes the plain rule. Stock loads
        /// such a ship where it is saved: <c>Vessel.Load</c> and <c>GoOffRails</c> correct the height
        /// of a Landed ship only.
        /// </summary>
        internal static double ResolveSplashedEndAltitude(
            Recording rec, string bodyName, double lat, double lon, double alt, double seaFloorAltitude,
            int index, string site)
        {
            var place = new SurfacePosition { body = bodyName, latitude = lat, longitude = lon, altitude = alt };
            return CoexistingTreeSiblingSpawn.StandsOnShipStillThere(rec, place, site)
                ? alt
                : ResolveSplashedSpawnAltitude(alt, seaFloorAltitude, index, rec.VesselName, site);
        }

        /// <summary>
        /// The SPLASHED spawn altitude rule (owner ruling 2026-11-17, replacing #313's
        /// sea-level floor): a Splashed end spawns at its RECORDED depth, as its ghost replays
        /// it, so a submarine that ended 50 m down appears 50 m down and ghost and vessel agree.
        /// Two bounds: a positive altitude (a hull recorded above the waterline) goes to sea
        /// level 0, and a depth into the sea floor (<paramref name="seaFloorAltitude"/>,
        /// <c>TerrainAltitude(lat, lon, true)</c> at the spawn spot; NaN when unknown, no floor)
        /// is raised to the floor plus <see cref="UndergroundSafetyFloorMeters"/>, never above
        /// 0. #313 floored every Splashed spawn to 0 so an EVA kerbal recorded at -0.2 m did not
        /// appear under water; a kerbal there now swims up from where he was recorded, which is
        /// what the ghost showed, and the floor keeps the case that can hurt (a spot shallower
        /// than the recorded depth after a walkback, a de-overlap nudge or a terrain change).
        /// The rule of the collision walkback and the de-overlap; the endpoint and the chain tip ask
        /// <see cref="ResolveSplashedEndAltitude"/> first.
        /// </summary>
        internal static double ResolveSplashedSpawnAltitude(
            double alt, double seaFloorAltitude, int index, string vesselName, string site)
        {
            var ic = CultureInfo.InvariantCulture;
            if (double.IsNaN(alt) || double.IsInfinity(alt))
            {
                ParsekLog.Verbose("Spawner", string.Format(ic,
                    "Clamped altitude for SPLASHED spawn #{0} ({1}): {2} -> 0 (non-finite, site={3})",
                    index, vesselName, alt, site ?? "(none)"));
                return 0.0;
            }
            if (alt > 0.0)
            {
                // The walkback asks once per sub-step.
                ParsekLog.VerboseRateLimited("Spawner",
                    "splashed-above|" + (site ?? "(none)") + "|" + index.ToString(ic), string.Format(ic,
                    "Clamped altitude for SPLASHED spawn #{0} ({1}): {2:F1} -> 0 (above-sea-level, site={3})",
                    index, vesselName, alt, site ?? "(none)"));
                return 0.0;
            }
            bool floorKnown = !double.IsNaN(seaFloorAltitude) && !double.IsInfinity(seaFloorAltitude);
            if (floorKnown)
            {
                double floor = seaFloorAltitude + UndergroundSafetyFloorMeters;
                if (alt < floor)
                {
                    double raised = Math.Min(floor, 0.0);
                    ParsekLog.VerboseRateLimited("Spawner",
                        "splashed-floor|" + (site ?? "(none)") + "|" + index.ToString(ic), string.Format(ic,
                        "Clamped altitude for SPLASHED spawn #{0} ({1}): {2:F1} -> {3:F1} " +
                        "(below-sea-floor, seaFloor={4:F1}, site={5})",
                        index, vesselName, alt, raised, seaFloorAltitude, site ?? "(none)"));
                    return raised;
                }
            }
            if (alt < 0.0)
            {
                // Walkback calls this once per sub-step: one line per spawn and site.
                ParsekLog.VerboseRateLimited("Spawner",
                    "splashed-depth|" + (site ?? "(none)") + "|" + index.ToString(ic),
                    string.Format(ic,
                        "Splashed spawn #{0} ({1}) keeps its recorded depth alt={2:F1} " +
                        "(seaFloor={3}, site={4})",
                        index, vesselName, alt,
                        floorKnown ? seaFloorAltitude.ToString("F1", ic) : "unknown",
                        site ?? "(none)"));
            }
            return alt;
        }

        /// <summary>Which source <see cref="SelectSpawnCoordinates"/> took the spawn position from.</summary>
        internal enum SpawnCoordinateSource
        {
            None = 0,
            EvaEndpoint = 1,
            BreakupEndpoint = 2,
            Snapshot = 3,
            EndpointNoSnapshotPosition = 4,
        }

        /// <summary>
        /// The pre-clamp spawn coordinates every end-of-recording spawn path places a
        /// vessel at (the selection half of <see cref="ResolveSpawnPosition"/>, shared so
        /// the KSC retirement decision reads the SAME position the spawn would use). EVA
        /// (#175) and breakup-continuous (#224) recordings use the trajectory endpoint;
        /// everything else uses the snapshot lat/lon/alt, falling back to the endpoint
        /// when the snapshot lacks it (#127). The endpoint is the resolved recording
        /// endpoint, else <paramref name="lastPt"/>. <paramref name="endpointBodyName"/>
        /// is the endpoint's body whichever source won. Silent; returns
        /// <see cref="SpawnCoordinateSource.None"/> when no source is available.
        /// </summary>
        internal static SpawnCoordinateSource SelectSpawnCoordinates(
            Recording rec,
            TrajectoryPoint? lastPt,
            out string endpointBodyName,
            out double lat,
            out double lon,
            out double alt)
        {
            return SelectSpawnCoordinates(
                rec, lastPt, out endpointBodyName, out lat, out lon, out alt,
                out _, out _, out _);
        }

        /// <summary>
        /// <see cref="SelectSpawnCoordinates(Recording, TrajectoryPoint?, out string, out double, out double, out double)"/>
        /// that also returns the resolved trajectory endpoint (the recording endpoint,
        /// else <paramref name="lastPt"/>) whichever source won, so a caller can check the
        /// snapshot position against where the trajectory actually ended.
        /// </summary>
        internal static SpawnCoordinateSource SelectSpawnCoordinates(
            Recording rec,
            TrajectoryPoint? lastPt,
            out string endpointBodyName,
            out double lat,
            out double lon,
            out double alt,
            out bool haveEndpoint,
            out double endpointLat,
            out double endpointLon)
        {
            lat = 0; lon = 0; alt = 0;
            endpointBodyName = null;
            haveEndpoint = false;
            endpointLat = 0;
            endpointLon = 0;
            if (rec == null)
                return SpawnCoordinateSource.None;

            double endpointAlt = 0;
            if (lastPt.HasValue)
            {
                endpointBodyName = lastPt.Value.bodyName;
                endpointLat = lastPt.Value.latitude;
                endpointLon = lastPt.Value.longitude;
                endpointAlt = lastPt.Value.altitude;
                haveEndpoint = true;
            }
            if (RecordingEndpointResolver.TryGetRecordingEndpointCoordinates(
                rec, out string resolvedBodyName, out double resolvedLat, out double resolvedLon, out double resolvedAlt))
            {
                endpointBodyName = resolvedBodyName;
                endpointLat = resolvedLat;
                endpointLon = resolvedLon;
                endpointAlt = resolvedAlt;
                haveEndpoint = true;
            }

            bool isEva = !string.IsNullOrEmpty(rec.EvaCrewName);
            bool isBreakupContinuous = rec.ChildBranchPointId != null && rec.TerminalStateValue.HasValue;
            if (isEva || isBreakupContinuous)
            {
                if (!haveEndpoint)
                    return SpawnCoordinateSource.None;
                lat = endpointLat;
                lon = endpointLon;
                alt = endpointAlt;
                return isEva
                    ? SpawnCoordinateSource.EvaEndpoint
                    : SpawnCoordinateSource.BreakupEndpoint;
            }

            if (VesselSnapshotOps.TryGetSnapshotDouble(rec.VesselSnapshot, "lat", out double snapLat)
                && VesselSnapshotOps.TryGetSnapshotDouble(rec.VesselSnapshot, "lon", out double snapLon)
                && VesselSnapshotOps.TryGetSnapshotDouble(rec.VesselSnapshot, "alt", out double snapAlt))
            {
                lat = snapLat;
                lon = snapLon;
                alt = snapAlt;
                return SpawnCoordinateSource.Snapshot;
            }

            if (!haveEndpoint)
                return SpawnCoordinateSource.None;
            lat = endpointLat;
            lon = endpointLon;
            alt = endpointAlt;
            return SpawnCoordinateSource.EndpointNoSnapshotPosition;
        }

        /// <summary>
        /// Pure: sanity check landed spawn altitude against PQS terrain.
        ///
        /// <para>Philosophy: the recorded altitude is the TRUTH — the vessel was literally
        /// at that altitude when the recording terminal state was determined to be LANDED.
        /// For vessels on terrain, the recorded clearance above PQS is small (1-5m). For
        /// vessels on mesh objects (Island Airfield, launchpad, KSC buildings), the recorded
        /// clearance above PQS can be 10-30m because <c>body.TerrainAltitude()</c> only
        /// returns the raw planetary surface UNDER the mesh object. We must preserve both.</para>
        ///
        /// <para>The only case where clamping is needed: the PQS terrain has shifted UP
        /// since recording (KSP update, terrain mod change), so the ship is pushed up to
        /// <see cref="LandedSpawnFloorClearance"/> over it: the height above the PQS terrain it
        /// was recorded at rest with (<paramref name="recordedClearance"/>), so over unchanged
        /// ground it stays exactly where it stood and where its ghost was drawn; the old
        /// <see cref="UndergroundSafetyFloorMeters"/> only when that height is not known.
        /// Otherwise we return the recorded altitude unchanged: stock does not repair a wrong
        /// one for a landed ship (see the note in <see cref="ResolveSpawnPosition"/>), and a
        /// ship lifted while it stays packed (every spawn of a rewatch) hangs in the air.</para>
        /// </summary>
        internal static double ClampAltitudeForLanded(double alt, double pqsTerrainAlt,
            int index, string vesselName, double recordedClearance = double.NaN)
        {
            var ic = CultureInfo.InvariantCulture;
            double floorClearance = LandedSpawnFloorClearance(recordedClearance);
            double floor = pqsTerrainAlt + floorClearance;

            // Rate-limited by spawn index so each spawn logs once, but repeated
            // walkback substeps for the same spawn are deduped.
            if (alt < floor - LandedSpawnFloorTolerance(floorClearance))
            {
                double delta = floor - alt;
                ParsekLog.VerboseRateLimited("Spawner", $"clamp-pqs-floor-{index}",
                    $"Clamped altitude for LANDED spawn #{index} ({vesselName}): " +
                    $"{alt.ToString("F1", ic)} -> {floor.ToString("F1", ic)} " +
                    $"(below-pqs-floor, delta=+{delta.ToString("F1", ic)}m, pqsTerrain={pqsTerrainAlt.ToString("F1", ic)}" +
                    (floorClearance < UndergroundSafetyFloorMeters
                        ? $", recordedClearance={floorClearance.ToString("F2", ic)}m)" : ")"));
                return floor;
            }

            if (alt < pqsTerrainAlt + UndergroundSafetyFloorMeters)
            {
                ParsekLog.VerboseRateLimited("Spawner", $"landed-rest-{index}",
                    $"LANDED spawn #{index} ({vesselName}) keeps its recorded height: " +
                    $"alt={alt.ToString("F2", ic)} pqsTerrain={pqsTerrainAlt.ToString("F2", ic)} " +
                    $"recordedClearance={recordedClearance.ToString("F2", ic)}m");
            }
            return alt;
        }

        /// <summary>
        /// How far under its recorded clearance over the terrain read now a landed ship may lie
        /// and still be left where it was recorded: the terrain is the same, the difference is
        /// the settling between its last sample and its snapshot.
        /// </summary>
        internal const double LandedSpawnRestToleranceMeters = 0.05;

        /// <summary>
        /// The tolerance under a floor of <paramref name="floorClearance"/>: only a recorded rest
        /// height has one, the underground safety floor is exact.
        /// </summary>
        internal static double LandedSpawnFloorTolerance(double floorClearance)
        {
            return floorClearance < UndergroundSafetyFloorMeters ? LandedSpawnRestToleranceMeters : 0.0;
        }

        /// <summary>
        /// The least height above the PQS terrain a landed ship spawns at: its recorded
        /// clearance, never more than <see cref="UndergroundSafetyFloorMeters"/>, which is also
        /// the floor when the clearance is unknown or lower than ground can give (the ghosts'
        /// own limit, <c>GroundedGhostMinClearanceMeters</c>: the terrain mesh lies under the
        /// PQS height on convex ground, so a small negative clearance is a real rest). Pure.
        /// </summary>
        internal static double LandedSpawnFloorClearance(double recordedClearance)
        {
            if (double.IsNaN(recordedClearance)
                || recordedClearance < DistanceThresholds.GhostFlight.GroundedGhostMinClearanceMeters)
                return UndergroundSafetyFloorMeters;
            return Math.Min(UndergroundSafetyFloorMeters, recordedClearance);
        }

        /// <summary>How far the spawn position may lie from the last ground sample for that
        /// sample's clearance to be the ship's rest there: height (metres) and lat / lon
        /// (degrees, about 2 m on Kerbin).</summary>
        internal const double RecordedRestMaxHeightDifferenceMeters = 0.25;
        internal const double RecordedRestMaxAngleDifferenceDegrees = 2e-4;

        /// <summary>
        /// The height above the PQS terrain a landed ship was recorded at rest with, from the
        /// recording's last body-fixed sample that has one
        /// (<see cref="TrajectoryPoint.recordedGroundClearance"/>), or NaN when there is none or
        /// that sample was not taken at the spawn position (the ship moved after it). Then the
        /// recording's end itself answers (<see cref="ResolveEndRestClearance"/>). Pure.
        /// </summary>
        internal static double ResolveRecordedRestClearance(Recording rec, double lat, double lon, double alt)
        {
            if (rec == null)
                return double.NaN;
            if (TryGetLastGroundSample(rec, out TrajectoryPoint sample)
                && IsAtRecordedRest(sample.latitude, sample.longitude, sample.altitude, lat, lon, alt))
                return sample.recordedGroundClearance;
            return ResolveEndRestClearance(rec, lat, lon, alt);
        }

        /// <summary>
        /// The height over the ground at the recording's end, for a ship with no ground sample at
        /// the spot: a dropped piece that left physics range (or was lost to the debris limit)
        /// within the second or so after it touched down, before its section turned to the
        /// surface, has none. Second choice, because <see cref="Recording.TerrainHeightAtEnd"/> of
        /// a flown ship can be a ray hit some tenths of a metre off the PQS height; a dropped
        /// piece's is the PQS height. Pure.
        /// </summary>
        private static double ResolveEndRestClearance(Recording rec, double lat, double lon, double alt)
        {
            if (!rec.TerminalPosition.HasValue || double.IsInfinity(rec.TerrainHeightAtEnd))
                return double.NaN;
            SurfacePosition end = rec.TerminalPosition.Value;
            return IsAtRecordedRest(end.latitude, end.longitude, end.altitude, lat, lon, alt)
                ? end.altitude - rec.TerrainHeightAtEnd
                : double.NaN;
        }

        // Every comparison is false for a NaN coordinate, so that one is refused.
        private static bool IsAtRecordedRest(
            double restLat, double restLon, double restAlt, double lat, double lon, double alt)
        {
            return Math.Abs(restAlt - alt) <= RecordedRestMaxHeightDifferenceMeters
                && Math.Abs(restLat - lat) <= RecordedRestMaxAngleDifferenceDegrees
                && Math.Abs(restLon - lon) <= RecordedRestMaxAngleDifferenceDegrees;
        }

        /// <summary>The recording's last body-fixed sample with a finite ground clearance. A
        /// Relative section's <c>frames</c> are metre offsets, so its body-fixed shadow is
        /// read; the flat points only when there are no sections.</summary>
        private static bool TryGetLastGroundSample(Recording rec, out TrajectoryPoint sample)
        {
            List<TrackSection> sections = rec.TrackSections;
            if (sections == null || sections.Count == 0)
                return TryGetLastGroundSample(rec.Points, out sample);
            for (int i = sections.Count - 1; i >= 0; i--)
            {
                List<TrajectoryPoint> points = sections[i].referenceFrame == ReferenceFrame.Relative
                    ? sections[i].bodyFixedFrames
                    : sections[i].frames;
                if (TryGetLastGroundSample(points, out sample))
                    return true;
            }
            sample = default(TrajectoryPoint);
            return false;
        }

        private static bool TryGetLastGroundSample(List<TrajectoryPoint> points, out TrajectoryPoint sample)
        {
            for (int i = (points?.Count ?? 0) - 1; i >= 0; i--)
            {
                sample = points[i];
                if (!double.IsNaN(sample.recordedGroundClearance)
                    && !double.IsInfinity(sample.recordedGroundClearance))
                    return true;
            }
            sample = default(TrajectoryPoint);
            return false;
        }

        /// <summary>
        /// The clearance above the PQS height a placed ground part is put at when the seating
        /// ray found no collider and its recording gives no clearance or one that cannot be
        /// right: such parts were recorded 0.06 to 0.16 m above the PQS height (measured on
        /// the Mun, 2026-12-13). Only the no-hit fallback reads it.
        /// </summary>
        internal const double PlacedGroundPartDefaultClearanceMeters = 0.15;

        /// <summary>
        /// The largest recorded clearance above the PQS height a placed ground part keeps on
        /// the no-hit fallback. A larger one, like a negative one, means the stored terrain
        /// height was not the ground the part stood on, so the default is used.
        /// </summary>
        internal const double PlacedGroundPartMaxClearanceMeters = 0.5;

        /// <summary>
        /// The height above the collider hit a placed ground part's root is put at when its
        /// recorded resting altitude does not agree with the ground found now. Stock rests such
        /// a part with its lowest point on the raycast ground on every unpack, with no dead band
        /// for a <c>ModuleGroundPart</c> root (KSP 1.12.5 <c>Vessel.CheckGroundCollision</c>,
        /// decompiled), and a stock deployed part's root sits at its base: measured 0.005 to
        /// 0.034 m below the hit (Duna, 2026-12-19). The PQS-based recorded clearance is never
        /// added on top of the collider: the collider and the PQS height differ by up to a
        /// metre, so that sum hung the part up to 0.5 m in the air.
        /// </summary>
        internal const double PlacedGroundPartOnColliderClearanceMeters = 0.0;

        /// <summary>How far below the collider found now the recorded resting altitude may lie
        /// and still be kept (stock's own rest on the same ground).</summary>
        internal const double PlacedGroundPartRestBelowColliderMeters = 0.05;

        /// <summary>How far above the collider found now the recorded resting altitude may lie
        /// and still be kept (a part whose root is a little above its base).</summary>
        internal const double PlacedGroundPartRestAboveColliderMeters = 0.10;

        /// <summary>How far above the candidate altitude a ground ray starts. Small on
        /// purpose: a roof, an arch or a building edge over the spot must not be taken for the
        /// ground. Ground that rose more than this puts the start inside it, the ray misses and
        /// the PQS fallback raises the part.</summary>
        internal const double SceneryRayStartAboveMeters = 3.0;

        /// <summary>How far the seating ray reaches down from its start: ground up to about
        /// 20 m below the candidate (a dip at a nudged spot) is found; past that the ray misses
        /// and the PQS fallback keeps the altitude.</summary>
        private const double PlacedGroundPartRayMaxDistanceMeters = 23.0;

        /// <summary>
        /// Stock's Vessel.GetHeightFromSurface mask (LayerUtil.DefaultEquivalent | 0x8000 |
        /// 0x80000) without DefaultEquivalent, which is layers 0, 17 and 23: ship parts and
        /// kerbals. Left are layer 15, the terrain and the buildings on it (stock's own ground
        /// rays read that one alone: Vessel.GetHeightFromTerrain, LaunchClamp, FlagSite), and
        /// layer 19, loose objects such as a jettisoned fairing panel (physicalObject).
        /// </summary>
        private const int SceneryLayerMask = 0x8000 | 0x80000;

        /// <summary>How far past the bare terrain the ray of a walkback spot reaches: the ground
        /// collider and the PQS height differ by up to a metre or so.</summary>
        internal const double WalkbackRayBelowTerrainMeters = 20.0;

        /// <summary>
        /// Pure: the clearance a placed ground part is seated at, from its recorded resting
        /// altitude and the terrain height its recording stored at the end. A missing,
        /// non-finite, negative or larger than <see cref="PlacedGroundPartMaxClearanceMeters"/>
        /// difference gives <see cref="PlacedGroundPartDefaultClearanceMeters"/>.
        /// </summary>
        internal static double ResolvePlacedGroundPartClearance(double recordedAlt, double recordedTerrainHeight)
        {
            if (double.IsNaN(recordedAlt) || double.IsInfinity(recordedAlt)
                || double.IsNaN(recordedTerrainHeight) || double.IsInfinity(recordedTerrainHeight))
                return PlacedGroundPartDefaultClearanceMeters;
            double clearance = recordedAlt - recordedTerrainHeight;
            if (clearance < 0.0 || clearance > PlacedGroundPartMaxClearanceMeters)
                return PlacedGroundPartDefaultClearanceMeters;
            return clearance;
        }

        /// <summary>The seated line's <c>source=</c> when the recorded rest is kept.</summary>
        internal const string PlacedGroundPartSourceRecordedRest = "recorded-rest";

        /// <summary>The seated line's <c>source=</c> when the part is put on the hit.</summary>
        internal const string PlacedGroundPartSourceOnCollider = "on-collider";

        /// <summary>
        /// Pure: a placed ground part's root height above the ground collider found now. The
        /// recorded resting altitude is where stock itself rested the part on the ground of the
        /// recorded flight; when it lies within <see cref="PlacedGroundPartRestBelowColliderMeters"/>
        /// below to <see cref="PlacedGroundPartRestAboveColliderMeters"/> above the collider
        /// found now, it is the same rest on the same ground and its offset is kept. Otherwise
        /// (the ground differs on this load, no finite recorded rest, a nudged spot) the root
        /// goes on the hit (<see cref="PlacedGroundPartOnColliderClearanceMeters"/>).
        /// </summary>
        internal static double ResolvePlacedGroundPartColliderOffset(double recordedRestAlt,
            double colliderSurfaceAlt, out string source)
        {
            if (!double.IsNaN(recordedRestAlt) && !double.IsInfinity(recordedRestAlt)
                && !double.IsNaN(colliderSurfaceAlt) && !double.IsInfinity(colliderSurfaceAlt))
            {
                double offset = recordedRestAlt - colliderSurfaceAlt;
                if (offset >= -PlacedGroundPartRestBelowColliderMeters
                    && offset <= PlacedGroundPartRestAboveColliderMeters)
                {
                    source = PlacedGroundPartSourceRecordedRest;
                    return offset;
                }
            }
            source = PlacedGroundPartSourceOnCollider;
            return PlacedGroundPartOnColliderClearanceMeters;
        }

        /// <summary>
        /// Pure: the spawn altitude of a ground part a kerbal placed (deployed science, a
        /// deployed ground part). Stock never drops such a part once it loads, so it must spawn
        /// on the ground: not 2 m up (the landed safety floor of
        /// <see cref="ClampAltitudeForLanded"/>, which counts on a vessel falling onto its
        /// legs), and not inside it. The ground is the real collider under the spot when the
        /// seating ray hit one (<paramref name="colliderSurfaceAlt"/>): the surface detail
        /// differs from the PQS height and is not the same on every load, so the part is put
        /// where stock rests it on the hit (<see cref="ResolvePlacedGroundPartColliderOffset"/>,
        /// from <paramref name="recordedRestAlt"/>). The PQS-based <paramref name="clearance"/>
        /// is not used on a hit. With no hit (the ground under the spot not loaded, or out of
        /// the ray's short reach) the PQS height is the fallback: the candidate altitude is kept
        /// when at or above it, and one below it is put at the clearance above it.
        /// </summary>
        internal static double ResolvePlacedGroundPartAltitude(double candidateAlt, double clearance,
            double colliderSurfaceAlt, double pqsTerrainAlt, int index, string vesselName, string site,
            string colliderInfo = null, double recordedRestAlt = double.NaN)
        {
            var ic = CultureInfo.InvariantCulture;
            string rateKey = "ground-part-seat|" + index.ToString(ic) + "|" + (vesselName ?? "")
                + "|" + (site ?? "");
            if (!double.IsNaN(colliderSurfaceAlt) && !double.IsInfinity(colliderSurfaceAlt))
            {
                string source;
                double offset = ResolvePlacedGroundPartColliderOffset(recordedRestAlt, colliderSurfaceAlt,
                    out source);
                double seated = colliderSurfaceAlt + offset;
                ParsekLog.VerboseRateLimited("Spawner", rateKey,
                    $"Placed ground part spawn #{index} ({vesselName}) seated on the ground collider: " +
                    $"recorded={candidateAlt.ToString("F2", ic)} collider={colliderSurfaceAlt.ToString("F2", ic)} " +
                    $"clearance={offset.ToString("F2", ic)} source={source} -> {seated.ToString("F2", ic)} " +
                    $"pqsTerrain={pqsTerrainAlt.ToString("F2", ic)} " +
                    $"recordedRest={recordedRestAlt.ToString("F3", ic)} site={site}" +
                    (string.IsNullOrEmpty(colliderInfo) ? "" : " " + colliderInfo));
                return seated;
            }
            if (double.IsNaN(pqsTerrainAlt) || double.IsInfinity(pqsTerrainAlt) || candidateAlt >= pqsTerrainAlt)
            {
                ParsekLog.VerboseRateLimited("Spawner", rateKey,
                    $"Placed ground part spawn #{index} ({vesselName}) keeps its recorded altitude " +
                    $"alt={candidateAlt.ToString("F2", ic)} pqsTerrain={pqsTerrainAlt.ToString("F2", ic)} " +
                    $"(no ground collider under it; stock does not drop a placed part) site={site}");
                return candidateAlt;
            }
            double raised = pqsTerrainAlt + clearance;
            ParsekLog.VerboseRateLimited("Spawner", rateKey,
                $"Placed ground part spawn #{index} ({vesselName}) raised above the terrain: " +
                $"{candidateAlt.ToString("F2", ic)} -> {raised.ToString("F2", ic)} " +
                $"(below-pqs-terrain, no ground collider under it, pqsTerrain={pqsTerrainAlt.ToString("F2", ic)}) site={site}");
            return raised;
        }

        /// <summary>
        /// Pure: the altitude a placed ground part's clearance is measured from: the
        /// recording's own resting position when it has a finite one (so a second seating,
        /// after a de-overlap nudge or on the chain-tip path, measures the same clearance as
        /// the first), else the candidate altitude.
        /// </summary>
        internal static double PlacedGroundPartClearanceSourceAltitude(Recording rec, double candidateAlt)
        {
            if (rec != null && rec.TerminalPosition.HasValue)
            {
                double a = rec.TerminalPosition.Value.altitude;
                if (!double.IsNaN(a) && !double.IsInfinity(a))
                    return a;
            }
            return candidateAlt;
        }

        /// <summary>
        /// Seats a placed ground part's spawn on the ground at (<paramref name="lat"/>,
        /// <paramref name="lon"/>): casts a short ray down onto the terrain colliders, reads
        /// the PQS height as the fallback, and resolves through
        /// <see cref="ResolvePlacedGroundPartAltitude"/> with the recording's resting altitude
        /// (for the hit) and its clearance above the PQS height (for the no-hit fallback).
        /// Seating the same spot twice gives the same altitude.
        /// </summary>
        internal static double SeatPlacedGroundPartSpawnAltitude(Recording rec, CelestialBody body,
            double lat, double lon, double candidateAlt, int index, string site)
        {
            if (rec == null || body == null)
                return candidateAlt;
            double pqsTerrain = LiveGround.ReadAltitude(body, lat, lon);
            double recordedRest = PlacedGroundPartClearanceSourceAltitude(rec, candidateAlt);
            double clearance = ResolvePlacedGroundPartClearance(recordedRest, rec.TerrainHeightAtEnd);
            string colliderInfo;
            double collider = CastDownOntoScenery(body, lat, lon,
                candidateAlt + SceneryRayStartAboveMeters, PlacedGroundPartRayMaxDistanceMeters,
                out colliderInfo);
            return ResolvePlacedGroundPartAltitude(candidateAlt, clearance, collider, pqsTerrain,
                index, rec.VesselName, site, colliderInfo, recordedRest);
        }

        /// <summary>
        /// The altitude of the scenery <paramref name="length"/> m or less below
        /// <paramref name="startAlt"/>, never a ship or a kerbal
        /// (<see cref="SceneryLayerMask"/>); NaN when nothing is hit or the start is not finite.
        /// </summary>
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        internal static double CastDownOntoScenery(CelestialBody body,
            double lat, double lon, double startAlt, double length, out string colliderInfo)
        {
            colliderInfo = null;
            if (double.IsNaN(startAlt) || double.IsInfinity(startAlt))
                return double.NaN;
            Vector3d origin = body.GetWorldSurfacePosition(lat, lon, startAlt);
            Vector3d up = body.GetSurfaceNVector(lat, lon);
            RaycastHit hit;
            if (!Physics.Raycast((Vector3)origin, -(Vector3)up, out hit,
                    (float)length, SceneryLayerMask,
                    QueryTriggerInteraction.Ignore))
                return double.NaN;
            colliderInfo = "hit=" + (hit.collider != null ? hit.collider.name : "?")
                + " dist=" + hit.distance.ToString("F2", CultureInfo.InvariantCulture);
            return FlightGlobals.getAltitudeAtPos((Vector3d)hit.point, body);
        }

        /// <summary>
        /// True when the snapshot's vessel type is one stock places and anchors on the ground:
        /// deployed science (controller or part) or a deployed ground part. A dropped part
        /// falls like any vessel and is not one. Pure.
        /// </summary>
        internal static bool IsAnchoredGroundPartSnapshot(ConfigNode vesselSnapshot)
        {
            string type = vesselSnapshot != null ? vesselSnapshot.GetValue("type") : null;
            if (string.IsNullOrEmpty(type))
                return false;
            type = type.Trim();
            return string.Equals(type, "DeployedScienceController", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "DeployedSciencePart", StringComparison.OrdinalIgnoreCase)
                || string.Equals(type, "DeployedGroundPart", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Find the distance to the nearest loaded vessel on the same body.
        /// Used for spawn context logging.
        /// </summary>
        private static double FindNearestVesselDistance(Vector3d spawnPos, CelestialBody body)
        {
            double closestDist = double.MaxValue;
            for (int v = 0; v < FlightGlobals.Vessels.Count; v++)
            {
                Vessel other = FlightGlobals.Vessels[v];
                if (GhostMapPresence.IsGhostOrDroneVessel(other.persistentId)) continue;
                if (other.mainBody != body) continue;
                double dist = Vector3d.Distance(spawnPos, other.GetWorldPos3D());
                if (dist < closestDist)
                    closestDist = dist;
            }
            return closestDist;
        }

        /// <summary>
        /// Log spawn failure and increment attempt counter. Logs error on final
        /// attempt, warning on retryable failures.
        /// </summary>
        internal static void LogSpawnFailure(Recording rec, int index, int maxAttempts)
        {
            rec.SpawnAttempts++;
            if (rec.SpawnAttempts >= maxAttempts)
                ParsekLog.Error("Spawner", $"Vessel spawn failed permanently for recording #{index} ({rec.VesselName}) after {maxAttempts} attempts");
            else
                ParsekLog.Warn("Spawner", $"Vessel spawn failed for recording #{index} ({rec.VesselName}) — will retry (attempt {rec.SpawnAttempts}/{maxAttempts})");
        }

        /// <summary>
        /// Pure decision: should we abandon a collision-blocked spawn?
        /// Returns true when the collision block count has reached or exceeded the maximum.
        /// </summary>
        internal static bool ShouldAbandonCollisionBlockedSpawn(int collisionBlockCount, int maxBlocks)
        {
            return collisionBlockCount >= maxBlocks;
        }

        /// <summary>
        /// Pure decision: should the blocking vessel be recovered as a likely duplicate?
        ///
        /// <para>#112 original scenario: the player quicksaves a Parsek-spawned vessel and
        /// then loads. KSP restores the vessel from the quicksave with its original PID,
        /// and Parsek tries to spawn the same recording again. We end up with two copies
        /// of the same recording's vessel overlapping. The correct response is to destroy
        /// the quicksave-restored copy (same PID as before) and keep the fresh spawn.</para>
        ///
        /// <para>#312 regression: the original check matched by NAME only. When multiple
        /// recordings of the same vessel (e.g. four "Crater Crawler" showcases on the
        /// runway) spawn near each other, each new spawn's overlap-check found the
        /// PREVIOUS recording's vessel -- same name -- and destroyed it. Only 2 of 4
        /// recordings survived in a playtest because each new spawn killed the last.
        /// Siblings should walkback, not recover.</para>
        ///
        /// <para>Fix: the blocker must be this recording's OWN spawn, by identity
        /// (<see cref="VesselLaunchIdentity.LiveVesselIsRecordedSpawn"/>): its pid must equal
        /// the <see cref="Recording.SpawnedVesselPersistentId"/> we recorded the last time WE
        /// spawned, and for an adoption stamp (spawn pid == the craft-baked recorded pid) the
        /// launch guid must not conclusively differ, so a relaunch of the same craft that
        /// reuses the baked pid is never recovered. The vessel NAME is not consulted: a
        /// player can rename the spawned vessel, and a same-named vessel of another launch is
        /// not ours. A sibling recording's or a non-Parsek vessel fails the identity check and
        /// falls through to walkback.</para>
        /// </summary>
        internal static bool ShouldRecoverBlockerVessel(
            Recording rec, uint blockerPid, string blockerGuid)
        {
            if (rec == null || blockerPid == 0) return false;
            if (!rec.VesselSpawned) return false;
            return VesselLaunchIdentity.LiveVesselIsRecordedSpawn(rec, blockerPid, blockerGuid);
        }

        /// <summary>
        /// Pure decision half of the duplicate-blocker-recovery guard in
        /// <c>CheckSpawnCollisions</c>: the once-per-recording
        /// <see cref="Recording.DuplicateBlockerRecovered"/> latch, the live-blocker
        /// requirement, the rule that the active vessel is never recovered, and the
        /// same-spawn discriminator in
        /// <see cref="ShouldRecoverBlockerVessel"/>. Kept separate from the call site so
        /// the recovery-loop latch is testable without a live blocker Vessel; the call
        /// site passes <paramref name="blockerVesselLoaded"/> false for a null blocker, so
        /// no member of a missing blocker is read.
        /// </summary>
        internal static bool ShouldEnterDuplicateBlockerRecovery(
            Recording rec,
            bool blockerVesselLoaded,
            uint blockerPid,
            string blockerGuid,
            bool blockerIsActiveVessel)
        {
            if (rec == null) return false;
            // Recovery-loop latch: one recovery per recording, ever.
            if (rec.DuplicateBlockerRecovered) return false;
            if (!blockerVesselLoaded) return false;
            // The vessel the player flies is never recovered out from under them: it blocks
            // and the walkback moves the spawn instead.
            if (blockerIsActiveVessel) return false;
            return ShouldRecoverBlockerVessel(rec, blockerPid, blockerGuid);
        }

        /// <summary>
        /// Pure decision: should we abandon a spawn that keeps dying immediately?
        /// Returns true when the spawn-death count has reached or exceeded the maximum.
        /// </summary>
        internal static bool ShouldAbandonSpawnDeathLoop(int spawnDeathCount, int maxCycles)
        {
            return spawnDeathCount >= maxCycles;
        }

        internal static void LogSpawnContext(Recording rec, double closestDist)
        {
            string sit = rec.VesselSnapshot?.GetValue("sit") ?? "?";
            var allCrew = new List<string>();
            if (rec.VesselSnapshot != null)
            {
                foreach (ConfigNode partNode in rec.VesselSnapshot.GetNodes("PART"))
                {
                    var crewNames = partNode.GetValues("crew");
                    for (int c = 0; c < crewNames.Length; c++)
                        allCrew.Add(crewNames[c]);
                }
            }
            string crewStr = allCrew.Count > 0 ? $", crew=[{string.Join(", ", allCrew)}]" : "";
            ParsekLog.Info("Spawner", $"Spawning vessel: \"{rec.VesselName}\" sit={sit}{crewStr}, " +
                $"nearest vessel={closestDist:F0}m");
        }

        /// <summary>
        /// Removes the deliberate position-override stamp from the DURABLE
        /// <c>rec.VesselSnapshot</c> once a spawn attempt resolves. The stamp is a
        /// within-spawn-attempt marker only: ApplyResolvedSpawnStateOverrides writes it
        /// (via OverrideSnapshotPosition) onto the durable snapshot so the same-call
        /// degraded fallback can honor the walkback correction, and this strip runs on
        /// every resolution exit of SpawnOrRecoverIfTooClose so a dirty-recording
        /// sidecar save (&lt;id&gt;_vessel.craft) can never carry the stamp into a later
        /// session, where spawn paths that do not re-run the overrides first (KSC
        /// end-of-recording spawn, ghost tip respawn) would mistake stale snapshot
        /// coordinates for a fresh deliberate override. Delegates to the single
        /// RemoveValue implementation in <see cref="VesselSnapshotOps.StripDeliberatePositionOverrideStamp"/>;
        /// tolerant of a null recording/snapshot and an absent key.
        /// </summary>
        internal static bool StripDeliberatePositionOverrideStampFromRecording(Recording rec, string logContext)
        {
            return VesselSnapshotOps.StripDeliberatePositionOverrideStamp(
                rec?.VesselSnapshot,
                $"{logContext ?? "(unknown)"} durable snapshot (spawn resolved)");
        }

        internal static bool TryResolveEndpointStateVector(
            Recording rec,
            string endpointBodyName,
            out TrajectoryPoint point)
        {
            point = default(TrajectoryPoint);
            if (rec?.Points == null || rec.Points.Count == 0 || string.IsNullOrEmpty(endpointBodyName))
                return false;

            point = rec.Points[rec.Points.Count - 1];
            if (!string.Equals(point.bodyName, endpointBodyName, StringComparison.Ordinal))
                return false;

            return VesselSnapshotOps.IsFinite(new Vector3d(point.velocity.x, point.velocity.y, point.velocity.z));
        }

        /// <summary>
        /// Pure: does a no-override <see cref="SpawnAtPosition"/> spawn of this terminal
        /// state seed its orbit from the recorded velocity? Only an Orbiting endpoint is
        /// airborne among the spawnable terminals
        /// (<see cref="GhostPlaybackLogic.IsSpawnableTerminal"/>); a Landed or Splashed spawn
        /// is placed by its lat/lon/alt and keeps the recorded vector it always used.
        /// </summary>
        internal static bool ShouldResolveRecordedSpawnVelocity(TerminalState? terminalState)
        {
            return terminalState == TerminalState.Orbiting;
        }

        /// <summary>
        /// Pure: whether a no-override spawn resolves its recorded velocity. An orbit override
        /// (the velocity then sets only the situation speed), no sample, no body, no recording
        /// or a terminal that is not airborne keeps the recorded vector.
        /// </summary>
        internal static bool ShouldResolveNoOverrideSpawnVelocity(
            bool hasOrbitOverride,
            bool hasSample,
            bool hasBody,
            bool hasRecording,
            TerminalState? terminalState)
        {
            return !hasOrbitOverride
                && hasSample
                && hasBody
                && hasRecording
                && ShouldResolveRecordedSpawnVelocity(terminalState);
        }

        /// <summary>
        /// The velocity a no-override <see cref="SpawnAtPosition"/> call seeds with, for the
        /// callers that pass a recorded <c>TrajectoryPoint.velocity</c> (EVA, breakup and
        /// Orbiting spawns with no recorded terminal orbit). Returns
        /// <paramref name="recordedVelocity"/> unchanged when an orbit override is supplied
        /// (the velocity then sets only the situation speed), there is no sample, or the
        /// terminal is not airborne (<see cref="ShouldResolveRecordedSpawnVelocity"/>);
        /// otherwise resolves it as <see cref="ResolveRecordedSpawnVelocity"/>.
        /// </summary>
        internal static Vector3d ResolveNoOverrideSpawnVelocity(
            Recording rec,
            TrajectoryPoint? sample,
            Vector3d recordedVelocity,
            CelestialBody body,
            double spawnLat,
            double spawnLon,
            double spawnAlt,
            Orbit orbitOverride,
            string site,
            string logContext)
        {
            if (!ShouldResolveNoOverrideSpawnVelocity(
                    orbitOverride != null,
                    sample.HasValue,
                    body != null,
                    rec != null,
                    rec?.TerminalStateValue))
            {
                return recordedVelocity;
            }

            return ResolveRecordedSpawnVelocity(
                rec, sample.Value, body, spawnLat, spawnLon, spawnAlt, site, logContext);
        }

        /// <summary>
        /// The recorded <paramref name="sample"/>'s velocity in THIS session's world axes, as
        /// an inertial vector at the spawn position: frame and yaw resolved from the sample and
        /// its same-section neighbour in <c>rec.Points</c>
        /// (<see cref="OrbitReseed.ResolveRecordedSampleSeedVelocityInSession"/>). A single
        /// sample, an interpolated (walkback) point, a Relative section or an unresolved pair
        /// keeps the recorded vector, which is what these spawns seeded before; the Verbose
        /// line names the outcome.
        /// </summary>
        internal static Vector3d ResolveRecordedSpawnVelocity(
            Recording rec,
            TrajectoryPoint sample,
            CelestialBody body,
            double spawnLat,
            double spawnLon,
            double spawnAlt,
            string site,
            string logContext)
        {
            Vector3d seedWorldPos = body.GetWorldSurfacePosition(spawnLat, spawnLon, spawnAlt);
            OrbitReseed.RecordedSampleSeedVelocity v = OrbitReseed.ResolveRecordedSampleSeedVelocityInSession(
                body,
                rec?.Points,
                rec?.TrackSections,
                sample,
                seedWorldPos);
            ParsekLog.Verbose("Spawner",
                OrbitReseed.FormatRecordedSampleSeedVelocityLine(
                    "Recorded spawn velocity",
                    site,
                    rec?.RecordingId,
                    body.name,
                    sample,
                    v)
                + " context=" + (logContext ?? "(null)"));
            return v.VelocityYup;
        }
    }
}
