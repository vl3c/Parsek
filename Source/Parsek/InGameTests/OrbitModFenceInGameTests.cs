using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using HarmonyLib;
using Parsek.Patches;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Replays on the map beside a mod that lowers or removes vessels (todo
    /// ORBIT-DECAY-MODS-MOVE-REPLAYS): only Parsek removes a ghost map vessel, and Space Weather
    /// and Atmospheric Orbital Decay leaves its orbit alone.
    /// </summary>
    public class OrbitModFenceInGameTests
    {
        private const string KerbinBodyName = "Kerbin";
        private const double AltitudeMeters = 100000.0;
        private const int RepeatedCalls = 200;
        private const double DecaySeconds = 3600.0;

        [InGameTest(Category = "OrbitMods", Scene = GameScenes.FLIGHT,
            Description = "Vessel.Die called by anyone but Parsek leaves a ghost map vessel in the world, and Parsek's own removal still takes it out")]
        public void OutsideDie_IsRefused_AndParseksRemovalWorks()
        {
            WithGhost(ghost =>
            {
                uint pid = ghost.persistentId;
                var watch = System.Diagnostics.Stopwatch.StartNew();
                for (int i = 0; i < RepeatedCalls; i++)
                    ghost.Die();
                watch.Stop();
                InGameAssert.IsTrue(ghost != null && ghost.state != Vessel.State.DEAD, "the ghost must not be dead");
                InGameAssert.IsTrue(FlightGlobals.Vessels.Contains(ghost), "the ghost must still be in the vessel list");
                InGameAssert.IsTrue(GhostMapPresence.IsGhostMapVessel(pid), "the ghost must still be registered");

                GhostMapPresence.RemoveAllGhostVessels("orbit-mods-test-own-removal");
                InGameAssert.IsFalse(FlightGlobals.Vessels.Contains(ghost), "Parsek's own removal must take the ghost out");
                InGameAssert.IsFalse(GhostMapPresence.IsGhostMapVessel(pid), "the removed ghost must be forgotten");
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "OrbitMods: refusedCalls={0} totalMs={1:F2} ownRemoval=ok", RepeatedCalls,
                    watch.Elapsed.TotalMilliseconds));
            });
        }

        [InGameTest(Category = "OrbitMods", Scene = GameScenes.FLIGHT,
            Description = "One hour of Space Weather and Atmospheric Orbital Decay leaves a ghost's orbit as it was; the same call lowers it once Parsek stops naming it a ghost")]
        public void SpaceWeatherDecay_LeavesTheGhostsOrbitAlone()
        {
            Type type = AccessTools.TypeByName(OrbitModFence.SpaceWeatherType);
            if (type == null)
            {
                InGameAssert.Skip(OrbitModFence.SpaceWeather + " is not installed");
                return;
            }
            UnityEngine.Object mod = UnityEngine.Object.FindObjectOfType(type);
            MethodInfo decay = AccessTools.Method(type, "UpdateVesselDecay",
                new[] { typeof(Vessel), typeof(double), typeof(double), typeof(bool) });
            InGameAssert.IsTrue(mod != null && decay != null, "the mod's addon and its UpdateVesselDecay must be found");

            WithGhost(ghost =>
            {
                Orbit orbit = ghost.orbitDriver.orbit;
                double before = orbit.semiMajorAxis;
                double eccBefore = orbit.eccentricity;
                var args = new object[] { ghost, DecaySeconds, Planetarium.GetUniversalTime(), false };
                decay.Invoke(mod, args);
                double fenced = ghost.orbitDriver.orbit.semiMajorAxis;
                bool fencedEcc = ghost.orbitDriver.orbit.eccentricity == eccBefore;

                // The control: the same call on the same vessel, not named a ghost.
                GhostMapPresence.ghostMapVesselPids.Remove(ghost.persistentId);
                double open;
                try
                {
                    decay.Invoke(mod, args);
                    open = ghost.orbitDriver.orbit.semiMajorAxis;
                }
                finally
                {
                    GhostMapPresence.ghostMapVesselPids.Add(ghost.persistentId);
                }
                ParsekLog.Info("TestRunner", string.Format(CultureInfo.InvariantCulture,
                    "OrbitMods: decay seconds={0:F0} smaBefore={1:F3} smaAsGhost={2:F3} smaAsShip={3:F3}",
                    DecaySeconds, before, fenced, open));
                InGameAssert.IsTrue(fenced == before && fencedEcc, "the mod changed the orbit of a ghost");
                InGameAssert.IsTrue(open < before,
                    "the control did not lower the orbit, so the check above proves nothing");
            });
        }

        private static void WithGhost(Action<Vessel> body)
        {
            CelestialBody kerbin = FlightGlobals.Bodies?.Find(b => b.bodyName == KerbinBodyName);
            if (kerbin == null)
            {
                InGameAssert.Skip("Kerbin not found in FlightGlobals.Bodies (non-stock pack)");
                return;
            }
            double ut = Planetarium.GetUniversalTime();
            var seg = new OrbitSegment
            {
                startUT = ut - 100.0,
                endUT = ut + 100.0,
                semiMajorAxis = kerbin.Radius + AltitudeMeters,
                eccentricity = 0.001,
                epoch = ut,
                bodyName = KerbinBodyName,
                orbitalFrameRotation = Quaternion.identity,
            };
            var rec = new Recording
            {
                RecordingId = "orbit-mods-" + Guid.NewGuid().ToString("N"),
                VesselName = "Parsek Orbit Mods Test",
                EndpointPhase = RecordingEndpointPhase.OrbitSegment,
                EndpointBodyName = KerbinBodyName,
                ExplicitStartUT = seg.startUT,
                ExplicitEndUT = seg.endUT,
                PlaybackEnabled = true,
            };
            rec.Points.Add(Point(seg.startUT, 0.0));
            rec.Points.Add(Point(seg.endUT, 5.0));
            rec.OrbitSegments.Add(seg);

            var prevRecordings = new List<Recording>(RecordingStore.CommittedRecordings);
            var prevTrees = new List<RecordingTree>(RecordingStore.CommittedTrees);
            RecordingStore.ClearCommittedInternal();
            RecordingStore.ClearCommittedTreesInternal();
            GhostMapPresence.RemoveAllGhostVessels("orbit-mods-test-start");
            try
            {
                RecordingStore.AddCommittedInternal(rec);
                Vessel ghost = GhostMapPresence.CreateGhostVesselFromSource(
                    RecordingStore.CommittedRecordings.Count - 1, rec,
                    GhostMapPresence.TrackingStationGhostSource.Segment,
                    seg, default(TrajectoryPoint), ut, loopEpochShiftSeconds: 0.0);
                InGameAssert.IsTrue(ghost != null && ghost.orbitDriver != null && ghost.orbitDriver.orbit != null,
                    "the ghost map vessel must be built");
                body(ghost);
            }
            finally
            {
                GhostMapPresence.RemoveAllGhostVessels("orbit-mods-test-cleanup");
                RecordingStore.ClearCommittedInternal();
                RecordingStore.ClearCommittedTreesInternal();
                for (int i = 0; i < prevRecordings.Count; i++)
                    RecordingStore.AddCommittedInternal(prevRecordings[i]);
                for (int i = 0; i < prevTrees.Count; i++)
                    RecordingStore.AddCommittedTreeInternal(prevTrees[i]);
            }
        }

        private static TrajectoryPoint Point(double ut, double longitude)
        {
            return new TrajectoryPoint
            {
                ut = ut,
                longitude = longitude,
                altitude = AltitudeMeters,
                rotation = Quaternion.identity,
                velocity = new Vector3(0f, 2200f, 0f),
                bodyName = KerbinBodyName,
            };
        }
    }
}
