using System;
using System.Collections;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Live placement of the orbit-route spawn clearance (owner ruling 2026-11-21, todo
    /// SPAWN-ORBITAL-WALKBACK-NOT-WHERE-IT-SPAWNS / SPAWN-RESTING-ON-ROCK), the half the xUnit
    /// suite cannot reach: real stock orbits, real part colliders and the Physics.OverlapBox the
    /// spawn check uses. One test puts a spawn on the active vessel's own orbit point and checks it
    /// moves along that orbit to a clear spot; the other parks a spawn inside a PotatoRoid and
    /// checks it is pushed out with the rock's velocity, then spawns a probe there and watches it
    /// co-move with the rock.
    /// </summary>
    public sealed class OrbitSpawnClearanceInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private const string AsteroidPartName = "PotatoRoid";
        private const string ProbePartName = "probeCoreSphere";
        private const double RockSpawnOffsetMeters = 60.0;
        private const float SettleSeconds = 3f;

        private const string IsolatedOnlyBatchSkipReason =
            "Isolated-run only - spawns a PotatoRoid and a probe beside the active vessel. Use Run All + " +
            "Isolated or the row play button in a disposable orbital FLIGHT session; the baseline quickload " +
            "removes both afterwards.";

        [InGameTest(Category = "OrbitSpawnClearance", Scene = GameScenes.FLIGHT,
            Description = "An orbit spawn placed on the active vessel's own orbit point overlaps it and is " +
                "moved a little ahead or behind along that same orbit (same elements, shifted mean anomaly) " +
                "to a spot the live OverlapBox reads clear, within the 1000 m bound")]
        public IEnumerator OrbitSpawnOnTheActiveVessel_MovesAlongItsOwnOrbitToAClearSpot()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            Vessel active = RequireOrbitingActiveVessel();
            CelestialBody body = active.mainBody;
            double ut = Planetarium.GetUniversalTime();
            Orbit src = active.orbit;
            var spawnOrbit = new Orbit(src.inclination, src.eccentricity, src.semiMajorAxis, src.LAN,
                src.argumentOfPeriapsis, src.meanAnomalyAtEpoch, src.epoch, src.referenceBody);
            var box = new SpawnBox(SpawnCollisionDetector.ComputeVesselBounds(null), Quaternion.identity);

            var (blockedBefore, _, blockerName, _) = SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels(
                spawnOrbit.getPositionAtUT(ut), box, VesselGhoster.SpawnCollisionPadding);
            if (!blockedBefore)
                InGameAssert.Skip("the active vessel's own orbit point did not read blocked by the live OverlapBox " +
                    "(no part collider there); the test needs a loaded, unpacked vessel with colliders");

            OrbitSpawnClearanceResult result = SpawnCollisionDetector.ResolveOrbitSpawnClearance(
                spawnOrbit, body, ut, box, VesselGhoster.SpawnCollisionPadding, 0u, null,
                "ingame-test", "active-vessel-orbit");

            InGameAssert.AreEqual(OrbitSpawnClearanceOutcome.PhaseShifted, result.Outcome,
                $"an orbit spawn on '{active.vesselName}' (blocker '{blockerName}') must move along its orbit");
            InGameAssert.IsTrue(Math.Abs(result.ShiftMeters) <= OrbitSpawnClearance.PhaseShiftMaxMeters,
                $"the shift {result.ShiftMeters.ToString("F1", IC)}m must stay inside the bound");
            InGameAssert.IsTrue(Math.Abs(result.Orbit.semiMajorAxis - src.semiMajorAxis) < 1e-6 * Math.Abs(src.semiMajorAxis)
                && Math.Abs(result.Orbit.eccentricity - src.eccentricity) < 1e-9
                && Math.Abs(result.Orbit.inclination - src.inclination) < 1e-9,
                "the shifted orbit keeps the vessel's own elements");
            double alongOrbit = (result.WorldPos - spawnOrbit.getPositionAtUT(ut + result.ShiftSeconds)).magnitude;
            InGameAssert.IsTrue(alongOrbit < 1.0,
                $"the moved spot is the base orbit's point {result.ShiftSeconds.ToString("F3", IC)}s away " +
                $"(off by {alongOrbit.ToString("F3", IC)}m)");
            var (blockedAfter, _, stillBlocker, _) = SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels(
                result.WorldPos, box, VesselGhoster.SpawnCollisionPadding);
            InGameAssert.IsFalse(blockedAfter, $"the moved spot must read clear (blocker '{stillBlocker}')");
            ParsekLog.Info("TestRunner", string.Format(IC,
                "OrbitSpawnClearance phase test: shift={0:F1}m shiftSeconds={1:F3} attempts={2}",
                result.ShiftMeters, result.ShiftSeconds, result.Attempts));
        }

        [InGameTest(Category = "OrbitSpawnClearance", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = IsolatedOnlyBatchSkipReason,
            Description = "An orbit spawn parked inside a live PotatoRoid is pushed straight out from the rock's " +
                "centre until its bounds clear the rock's colliders, takes the rock's orbital velocity, and a " +
                "probe spawned on that co-moving orbit stays beside the rock")]
        public IEnumerator OrbitSpawnInsideARock_IsPushedOutAndCoMovesWithTheRock()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            Vessel active = RequireOrbitingActiveVessel();
            if (PartLoader.getPartInfoByName(AsteroidPartName) == null)
                InGameAssert.Skip($"'{AsteroidPartName}' is not in PartLoader");
            if (PartLoader.getPartInfoByName(ProbePartName) == null)
                InGameAssert.Skip($"'{ProbePartName}' is not in PartLoader");

            string runId = "osc-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Vessel rock = null;
            Vessel probe = null;
            try
            {
                uint rockPid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                    AsteroidPartName, runId + "-rock", VesselType.SpaceObject, active, RockSpawnOffsetMeters);
                if (rockPid == 0)
                    InGameAssert.Skip("PotatoRoid spawn failed (SpawnAtPosition returned 0)");
                IEnumerator rockWait = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(rockPid, "rock", v => rock = v);
                while (rockWait.MoveNext())
                    yield return rockWait.Current;
                if (rock == null)
                    InGameAssert.Skip("the PotatoRoid never became loaded and unpacked");

                CelestialBody body = rock.mainBody;
                double ut = Planetarium.GetUniversalTime();
                Orbit src = rock.orbit;
                var insideRock = new Orbit(src.inclination, src.eccentricity, src.semiMajorAxis, src.LAN,
                    src.argumentOfPeriapsis, src.meanAnomalyAtEpoch, src.epoch, src.referenceBody);
                var box = new SpawnBox(SpawnCollisionDetector.ComputeVesselBounds(null), Quaternion.identity);
                Vector3d rockCentre = rock.rootPart.transform.position;

                InGameAssert.IsTrue(SpawnCollisionDetector.TryFindRockBlocker(
                        insideRock.getPositionAtUT(ut), box, VesselGhoster.SpawnCollisionPadding,
                        VesselGhoster.SpawnCollisionPadding, ut, body, out SpawnRockBlocker found),
                    "a spawn at the rock's own orbit point must find the rock as its blocker");
                InGameAssert.AreEqual(rock, found.Vessel, "the blocker must be the spawned PotatoRoid");

                OrbitSpawnClearanceResult result = SpawnCollisionDetector.ResolveOrbitSpawnClearance(
                    insideRock, body, ut, box, VesselGhoster.SpawnCollisionPadding, 0u, null,
                    "ingame-test", "inside-rock");

                InGameAssert.AreEqual(OrbitSpawnClearanceOutcome.RockPushedOut, result.Outcome,
                    "a spawn inside a rock must be pushed out, not moved along its orbit");
                InGameAssert.IsFalse(SpawnCollisionDetector.TryFindRockBlocker(
                        result.WorldPos, box, 0f, 0f, ut, body, out _),
                    "the pushed spot must clear the rock's colliders");
                Vector3d rockVelocity = rock.orbit.getOrbitalVelocityAtUT(ut);
                InGameAssert.IsTrue((result.VelocityZup - rockVelocity).magnitude < 1e-3,
                    "the pushed spawn takes the rock's orbital velocity");
                double pushedDistance = (result.WorldPos - rockCentre).magnitude;
                InGameAssert.IsTrue(pushedDistance <= found.Radius
                        + OrbitSpawnClearance.ResolveBoundsRadius(box.Local) + OrbitSpawnClearance.RockPushOutMarginMeters + 1.0,
                    $"the push-out stops near the rock (distance {pushedDistance.ToString("F1", IC)}m, rock radius " +
                    $"{found.Radius.ToString("F1", IC)}m)");

                // Spawn a probe on the co-moving orbit and watch it stay beside the rock.
                uint flightId = ShipConstruction.GetUniqueFlightID(HighLogic.CurrentGame.flightState);
                ConfigNode probeNode = ProtoVessel.CreateVesselNode(runId + "-probe", VesselType.Probe, result.Orbit, 0,
                    new[] { ProtoVessel.CreatePartNode(ProbePartName, flightId) });
                uint probePid = VesselSpawner.SpawnAtPosition(probeNode, body,
                    body.GetLatitude(result.WorldPos), body.GetLongitude(result.WorldPos), body.GetAltitude(result.WorldPos),
                    result.VelocityZup, ut, terminalState: TerminalState.Orbiting, orbitOverride: result.Orbit);
                InGameAssert.IsTrue(probePid != 0, "the probe must spawn on the co-moving orbit");
                IEnumerator probeWait = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(probePid, "probe", v => probe = v);
                while (probeWait.MoveNext())
                    yield return probeWait.Current;
                if (probe == null)
                    InGameAssert.Skip("the probe never became loaded and unpacked");

                double startSeparation = (probe.GetWorldPos3D() - rock.GetWorldPos3D()).magnitude;
                float deadline = Time.realtimeSinceStartup + SettleSeconds;
                while (Time.realtimeSinceStartup < deadline)
                    yield return null;
                double endSeparation = (probe.GetWorldPos3D() - rock.GetWorldPos3D()).magnitude;
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "OrbitSpawnClearance rock test: pushOut={0:F1}m distance={1:F1}m separation {2:F2}m -> {3:F2}m",
                    result.PushOutMeters, pushedDistance, startSeparation, endSeparation));
                InGameAssert.IsTrue(Math.Abs(endSeparation - startSeparation) < 2.0,
                    $"the probe co-moves with the rock (separation {startSeparation.ToString("F2", IC)}m -> " +
                    $"{endSeparation.ToString("F2", IC)}m over {SettleSeconds.ToString("F0", IC)}s)");
            }
            finally
            {
                if (probe != null && probe.state != Vessel.State.DEAD) probe.Die();
                if (rock != null && rock.state != Vessel.State.DEAD) rock.Die();
            }
        }

        [InGameTest(Category = "OrbitSpawnClearance", Scene = GameScenes.FLIGHT,
            Description = "The boundary of the orbit route: an Orbiting one-point recording with NO recorded " +
                "terminal orbit, ending under the active vessel, keeps the single-point collision retry (blocked, " +
                "VesselSpawned false so the playback policy holds its ghost, no walkback, no orbit search) - the " +
                "D18 single-point hold branch EX-2 no longer reaches since its preset spawns on its orbit")]
        public IEnumerator SinglePointSpawnWithNoTerminalOrbit_KeepsTheSinglePointRetry()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.mainBody == null)
                InGameAssert.Skip("no active vessel with a main body");
            if (!(active.loaded && !active.packed))
                InGameAssert.Skip($"'{active.vesselName}' is not loaded and unpacked");
            if (SpawnCollisionDetector.ShouldSkipVesselType(active.vesselType))
                InGameAssert.Skip($"'{active.vesselName}' is a {active.vesselType}, which the overlap check never sees");

            ConfigNode donor = FlightRecorder.TryBackupSnapshot(active);
            if (donor == null)
                InGameAssert.Skip("TryBackupSnapshot of the active vessel returned null");
            VesselSnapshotOps.StripAllCrewFromSnapshot(donor);

            CelestialBody body = active.mainBody;
            Vector3d target = active.CoMD;
            double lat = body.GetLatitude(target);
            double lon = body.GetLongitude(target);
            double alt = body.GetAltitude(target);
            donor.SetValue("lat", lat.ToString("R", IC), true);
            donor.SetValue("lon", lon.ToString("R", IC), true);
            donor.SetValue("alt", alt.ToString("R", IC), true);

            var rec = new Recording
            {
                RecordingId = "osc-single-point-" + Guid.NewGuid().ToString("N").Substring(0, 8),
                VesselName = "ParsekTestSinglePointHold",
                VesselPersistentId = 912641077u,
                VesselSnapshot = donor,
                TerminalStateValue = TerminalState.Orbiting,
            };
            rec.Points.Add(new TrajectoryPoint
            {
                ut = Planetarium.GetUniversalTime(),
                latitude = lat,
                longitude = lon,
                altitude = alt,
                bodyName = body.name,
                rotation = active.srfRelRotation,
                velocity = Vector3.zero,
            });
            InGameAssert.IsFalse(VesselSpawner.ShouldUseRecordedTerminalOrbitSpawnState(rec),
                "a recording with no terminal orbit must not take the orbit route");
            if (VesselSpawner.EvaluateKscEndOfFlightRetirement(rec).Retire)
                InGameAssert.Skip("the active vessel sits in a KSC exclusion zone, where an ended flight is retired");

            SpawnBox box = VesselSpawner.ResolveSpawnBox(rec, donor, rec.Points[0], body, placedByOrbit: false);
            var (blocked, _, blockerName, _) = SpawnCollisionDetector.CheckOverlapAgainstLoadedVessels(
                body.GetWorldSurfacePosition(lat, lon, alt), box, VesselGhoster.SpawnCollisionPadding);
            if (!blocked)
                InGameAssert.Skip($"the point under '{active.vesselName}' reads clear (no part collider there); " +
                    "spawning would place a copy inside it");

            var captured = new System.Collections.Generic.List<string>();
            Action<string> prior = ParsekLog.TestObserverForTesting;
            ParsekLog.TestObserverForTesting = line => { captured.Add(line); prior?.Invoke(line); };
            try
            {
                VesselSpawner.SpawnOrRecoverIfTooClose(rec, 0);
                yield return new WaitForFixedUpdate();

                InGameAssert.IsFalse(rec.VesselSpawned,
                    $"a blocked single-point spawn stays unsettled so its ghost is held (blocker '{blockerName}')");
                InGameAssert.IsFalse(rec.SpawnAbandoned, "one blocked attempt is not an abandon");
                InGameAssert.IsFalse(rec.WalkbackExhausted, "a single point cannot walk back");
                InGameAssert.AreEqual(1, rec.CollisionBlockCount, "the single-point retry counts one blocked attempt");
                InGameAssert.AreEqual(0u, rec.SpawnedVesselPersistentId, "nothing spawns inside the active vessel");
                InGameAssert.IsFalse(captured.Exists(l => l.Contains("Orbit spawn clearance:")
                        && l.Contains(rec.VesselName)),
                    "a spawn with no recorded terminal orbit never runs the orbit-route clearance");
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "OrbitSpawnClearance single-point test: blocked by '{0}', block={1}, spawned={2}",
                    blockerName, rec.CollisionBlockCount, rec.VesselSpawned));
            }
            finally
            {
                ParsekLog.TestObserverForTesting = prior;
                Vessel stray = rec.SpawnedVesselPersistentId != 0
                    ? FlightRecorder.FindVesselByPid(rec.SpawnedVesselPersistentId)
                    : null;
                if (stray != null && stray != FlightGlobals.ActiveVessel && stray.state != Vessel.State.DEAD)
                    stray.Die();
            }
        }

        [InGameTest(Category = "OrbitSpawnClearance", Scene = GameScenes.FLIGHT,
            AllowBatchExecution = false,
            RestoreBatchFlightBaselineAfterExecution = true,
            BatchSkipReason = "Isolated-run only - spawns a probe beside the active vessel and destroys it. Use " +
                "Run All + Isolated or the row play button in a disposable FLIGHT session.",
            Description = "The end-spawn gate's live vessel lookup answers gone right after Vessel.Die: in FLIGHT " +
                "it reads FlightGlobals.Vessels only, never flightState.protoVessels, which keeps a vessel stock " +
                "just destroyed until the next save")]
        public IEnumerator SpawnGateLiveLookup_AVesselJustDestroyedIsGone()
        {
            IEnumerator unpackWait = LogisticsOriginDebitRuntimeTests.WaitForActiveVesselUnpack();
            while (unpackWait.MoveNext())
                yield return unpackWait.Current;

            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null)
                InGameAssert.Skip("no active vessel");
            if (PartLoader.getPartInfoByName(ProbePartName) == null)
                InGameAssert.Skip($"'{ProbePartName}' is not in PartLoader");

            string runId = "osc-die-" + Guid.NewGuid().ToString("N").Substring(0, 8);
            Vessel probe = null;
            try
            {
                uint probePid = GrappleCaptureInGameTest.SpawnSinglePartVessel(
                    ProbePartName, runId, VesselType.Probe, active, RockSpawnOffsetMeters);
                if (probePid == 0)
                    InGameAssert.Skip("probe spawn failed (SpawnAtPosition returned 0)");
                IEnumerator probeWait = GrappleCaptureInGameTest.WaitForSpawnedVesselLive(probePid, "probe", v => probe = v);
                while (probeWait.MoveNext())
                    yield return probeWait.Current;
                if (probe == null)
                    InGameAssert.Skip("the probe never became loaded and unpacked");

                string guid = probe.id.ToString("N", IC);
                InGameAssert.AreEqual(true, PredictedTouchdownStockFate.IsVesselWithGuidLive(guid),
                    "a live probe must read live");
                probe.Die();
                bool storedAfter = false;
                var protos = HighLogic.CurrentGame?.flightState?.protoVessels;
                if (protos != null)
                    for (int i = 0; i < protos.Count; i++)
                        if (protos[i] != null && protos[i].vesselID == probe.id)
                            storedAfter = true;
                bool? liveAfter = PredictedTouchdownStockFate.IsVesselWithGuidLive(guid);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "SpawnGate live lookup after Vessel.Die: guid={0} live={1} stillInProtoVessels={2}",
                    guid, liveAfter.HasValue ? liveAfter.Value.ToString() : "unknown", storedAfter));
                InGameAssert.AreEqual(false, liveAfter,
                    "a vessel Vessel.Die just removed must read gone in FLIGHT (stillInProtoVessels=" + storedAfter + ")");
            }
            finally
            {
                if (probe != null && probe.state != Vessel.State.DEAD) probe.Die();
            }
        }

        [InGameTest(Category = "OrbitSpawnClearance", Scene = GameScenes.FLIGHT,
            Description = "Every solar panel, antenna and radiator of the install that opens takes more room in a " +
                "ship's shape when its saved state is open than when it is folded, so a spawn does not land in an open one")]
        public void OpenPanelsTakeMoreRoomThanFoldedOnes()
        {
            int parts = 0;
            float widest = 0f;
            string widestName = null;
            var notRead = new System.Collections.Generic.List<string>();
            var rigid = new System.Collections.Generic.List<string>();
            foreach (AvailablePart available in PartLoader.LoadedPartsList)
            {
                ModuleDeployablePart deployable = available?.partPrefab != null
                    ? available.partPrefab.FindModuleImplementing<ModuleDeployablePart>()
                    : null;
                if (deployable == null)
                    continue;
                // Stock's FindAnimations, which a prefab has not run: with no clip nothing folds, and the
                // part has one size.
                Animation animation = deployable.GetComponentInChildren<Animation>();
                if (!deployable.useAnimation || animation == null || animation[deployable.animationName] == null)
                {
                    float fixedReach = ReachOfOnePart(available.name, deployable.moduleName, "EXTENDED");
                    InGameAssert.IsTrue(fixedReach > 0f, available.name + " does not fold and has a size");
                    rigid.Add(available.name + "=" + fixedReach.ToString("F2", IC) + "m");
                    continue;
                }
                parts++;
                float folded = ReachOfOnePart(available.name, deployable.moduleName, "RETRACTED");
                float open = ReachOfOnePart(available.name, deployable.moduleName, "EXTENDED");
                if (!(open > folded))
                    notRead.Add(available.name + " " + folded.ToString("F2", IC) + "m");
                if (open > widest)
                {
                    widest = open;
                    widestName = available.name;
                }
            }
            ParsekLog.Info("TestRunner", string.Format(IC,
                "OrbitSpawnClearance open panels test: parts={0} notRead={1} widest={2} reach={3:F1}m largeSolarPanel={4:F1}m folded={5:F1}m rigid={6}",
                parts, notRead.Count, widestName ?? "none", widest,
                ReachOfOnePart("largeSolarPanel", "ModuleDeployableSolarPanel", "EXTENDED"),
                ReachOfOnePart("largeSolarPanel", "ModuleDeployableSolarPanel", "RETRACTED"),
                rigid.Count > 0 ? string.Join(",", rigid.ToArray()) : "none"));
            InGameAssert.IsTrue(parts > 0, "the install has parts that open");
            InGameAssert.AreEqual(0, notRead.Count,
                "parts that are no larger open than folded: " + string.Join(", ", notRead.ToArray()));
        }

        private static float ReachOfOnePart(string partName, string moduleName, string deployState)
        {
            var vessel = new ConfigNode("VESSEL");
            ConfigNode part = vessel.AddNode("PART");
            part.AddValue("name", partName);
            part.AddValue("position", "0,0,0");
            part.AddValue("rotation", "0,0,0,1");
            ConfigNode module = part.AddNode("MODULE");
            module.AddValue("name", moduleName);
            module.AddValue("deployState", deployState);
            return SpawnCollisionDetector.ReadOrbitShape(vessel)?.Reach ?? 0f;
        }

        private static Vessel RequireOrbitingActiveVessel()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null)
                InGameAssert.Skip("no active vessel");
            if (active.Landed || active.Splashed || active.situation == Vessel.Situations.PRELAUNCH
                || active.situation == Vessel.Situations.FLYING)
                InGameAssert.Skip($"'{active.vesselName}' is {active.situation}; the orbit-route clearance needs a vessel in space");
            if (!(active.loaded && !active.packed))
                InGameAssert.Skip($"'{active.vesselName}' is not loaded and unpacked");
            if (active.orbit == null || active.orbit.referenceBody == null)
                InGameAssert.Skip($"'{active.vesselName}' has no orbit");
            return active;
        }
    }
}
