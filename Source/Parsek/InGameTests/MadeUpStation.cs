using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.InGameTests
{
    /// <summary>
    /// A committed recording of a long station close ahead of the active vessel on its orbit, for cells that need a
    /// replayed ship the flight scene itself draws: about 23 m long, its root part at one end, recorded in points, then
    /// more than one orbit on a coast that goes on after the cell, then in points again. The points are the root part's
    /// places and the orbit is the centre of mass's, as KSP hands them out; at both ends the ship stands on its root
    /// part, pointing away from the body.
    /// </summary>
    internal sealed class MadeUpStation : IDisposable
    {
        internal const double AheadMeters = 300.0, OrbitsFlown = 1.25, OrbitsToCome = 0.25;
        private const string RootPart = "probeCoreOcto2.v2", TankPart = "Rockomax64.BW";
        private const int Tanks = 3;
        private const double PointsSeconds = 10.0, SampleStep = 0.5;

        internal Recording Recording { get; private set; }
        /// <summary>The coast's orbit: where the centre of mass is.</summary>
        internal OrbitSegment Coast { get; private set; }
        /// <summary>From the root part to the middle of the hull, along its long axis (the root's up).</summary>
        internal float HalfLength { get; private set; }

        private readonly PlaybackScopeTracker.ScopeCopy scopeBefore = new PlaybackScopeTracker.ScopeCopy();

        /// <summary>Skips the cell without an active vessel on a closed orbit, or without the two stock parts.</summary>
        internal static MadeUpStation Commit(Vessel active, string label)
        {
            var ic = CultureInfo.InvariantCulture;
            Orbit o = active.orbit;
            if (active.situation != Vessel.Situations.ORBITING || o == null || !(o.eccentricity < 1.0))
                InGameAssert.Skip("needs an active vessel in orbit, not " + active.situation);
            foreach (string part in new[] { RootPart, TankPart })
                if (PartLoader.getPartInfoByName(part) == null)
                    InGameAssert.Skip(part + " is not loaded");

            double now = Planetarium.GetUniversalTime();
            var station = new MadeUpStation
            {
                Coast = new OrbitSegment
                {
                    startUT = now - OrbitsFlown * o.period, endUT = now + OrbitsToCome * o.period,
                    inclination = o.inclination, eccentricity = o.eccentricity, semiMajorAxis = o.semiMajorAxis,
                    longitudeOfAscendingNode = o.LAN, argumentOfPeriapsis = o.argumentOfPeriapsis,
                    // The active vessel's own orbit, flown this much earlier.
                    meanAnomalyAtEpoch = o.meanAnomalyAtEpoch, epoch = o.epoch - AheadMeters / o.getOrbitalSpeedAt(now),
                    bodyName = o.referenceBody.bodyName,
                },
            };
            var parts = new string[Tanks + 1];
            parts[0] = RootPart;
            for (int i = 1; i <= Tanks; i++)
                parts[i] = TankPart;
            ConfigNode vessel = ShipOnShipInGameTests.Author(active, "ParsekTestStation-" + label, parts);
            ConfigNode[] nodes = vessel.GetNodes("PART");
            float lastPart = KSPUtil.ParseVector3(nodes[nodes.Length - 1].GetValue("position")).y;
            station.HalfLength = 0.5f * (lastPart
                + PartLoader.getPartInfoByName(TankPart).partPrefab.FindAttachNode("top").position.y);
            string stamp = DateTime.UtcNow.Ticks.ToString(ic);
            station.Recording = station.Record("made-up-station-" + label + "-" + stamp, "made-up-tree-" + label + "-" + stamp,
                vessel, o.referenceBody);
            Recording rec = station.Recording;
            // A committed flight replays only once the clock has stood before its start, as after a rewind.
            PlaybackScopeTracker.NotePlayhead(rec.RecordingId, rec.StartUT, rec.StartUT);
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = rec.VesselName, RootRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddCommittedInternal(rec);
            ParsekLog.Info("TestRunner", string.Format(ic,
                "MadeUpStation committed: rec={0} body={1} aheadM={2:F0} halfLengthM={3:F1} coastS={4:F0} orbits={5:F2}",
                rec.RecordingId, station.Coast.bodyName, AheadMeters, station.HalfLength,
                station.Coast.endUT - station.Coast.startUT, OrbitsFlown + OrbitsToCome));
            return station;
        }

        /// <summary>The state of the station's ghost once the flight scene draws it, else null.</summary>
        internal GhostPlaybackState Drawn(ParsekFlight flight, out Vessel mapVessel)
        {
            mapVessel = null;
            IReadOnlyList<Recording> committed = RecordingStore.CommittedRecordings;
            for (int i = 0; i < committed.Count; i++)
            {
                if (!ReferenceEquals(committed[i], Recording)
                    || !flight.Engine.ghostStates.TryGetValue(i, out GhostPlaybackState state)
                    || state?.ghost == null || !state.ghost.activeInHierarchy)
                    continue;
                mapVessel = GhostMapPresence.MapVesselOfDrawnGhost(i, state.loopCycleIndex, primary: true);
                return state;
            }
            return null;
        }

        /// <summary>True when the point is inside the mesh box of one of the ghost's drawn parts.</summary>
        internal static bool IsInsideTheHull(GameObject ghost, Vector3 world)
        {
            foreach (MeshRenderer shown in ghost.GetComponentsInChildren<MeshRenderer>())
            {
                Mesh mesh = shown.enabled ? shown.GetComponent<MeshFilter>()?.sharedMesh : null;
                if (mesh != null && mesh.bounds.Contains(shown.transform.InverseTransformPoint(world)))
                    return true;
            }
            return false;
        }

        public void Dispose()
        {
            if (Recording != null)
                RecordingStore.RemoveCommittedTreeById(Recording.TreeId, "MadeUpStation cleanup");
            PlaybackScopeTracker.RestoreAfterAbandonedRewind(scopeBefore);
        }

        private Recording Record(string id, string treeId, ConfigNode vessel, CelestialBody body)
        {
            BodyRotation rotation = OrbitSeedResolver.ReadBodyRotationCore(body);
            InGameAssert.IsTrue(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(Coast, body.gravParameter, out TwoBodyOrbit orbit),
                "the station's orbit could not be built");
            var rec = new Recording
            {
                RecordingId = id, TreeId = treeId, VesselName = vessel.GetValue("name"),
                VesselPersistentId = FlightGlobals.GetUniquepersistentId(), RecordedVesselGuid = Guid.NewGuid().ToString("N"),
                PlaybackEnabled = true, MergeState = MergeState.Immutable, GhostVisualSnapshot = vessel,
                ExplicitStartUT = Coast.startUT - PointsSeconds, ExplicitEndUT = Coast.endUT + PointsSeconds,
                TerminalStateValue = TerminalState.Orbiting, TerminalOrbitBody = Coast.bodyName,
                TerminalOrbitInclination = Coast.inclination, TerminalOrbitEccentricity = Coast.eccentricity,
                TerminalOrbitSemiMajorAxis = Coast.semiMajorAxis, TerminalOrbitLAN = Coast.longitudeOfAscendingNode,
                TerminalOrbitArgumentOfPeriapsis = Coast.argumentOfPeriapsis,
                TerminalOrbitMeanAnomalyAtEpoch = Coast.meanAnomalyAtEpoch, TerminalOrbitEpoch = Coast.epoch,
            };
            AddPoints(rec, orbit, rotation, body, rec.ExplicitStartUT, Coast.startUT);
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.OrbitalCheckpoint, environment = SegmentEnvironment.ExoBallistic,
                source = TrackSectionSource.Checkpoint, startUT = Coast.startUT, endUT = Coast.endUT,
                checkpoints = new List<OrbitSegment> { Coast }, frames = new List<TrajectoryPoint>(),
            });
            rec.OrbitSegments.Add(Coast);
            AddPoints(rec, orbit, rotation, body, Coast.endUT, rec.ExplicitEndUT);
            return rec;
        }

        private void AddPoints(Recording rec, TwoBodyOrbit orbit, BodyRotation rotation, CelestialBody body, double from, double to)
        {
            var section = new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoBallistic,
                startUT = from, endUT = to, frames = new List<TrajectoryPoint>(),
            };
            int count = (int)Math.Round((to - from) / SampleStep);
            for (int i = 0; i <= count; i++)
            {
                double ut = i == count ? to : from + i * SampleStep;
                orbit.GetStateAtUT(ut, out Vector3d at, out Vector3d velocity);
                // The root part is half a hull below the centre of mass (radial, forward, normal).
                at += OrbitPointJoin.ToFrame(new Vector3d(-HalfLength, 0.0, 0.0), at, velocity);
                InGameAssert.IsTrue(TrajectoryMath.BoundaryFrame.TryStoredFrameToBodyFixed(at, rotation, ut,
                    out double lat, out double lon, out double alt), "a sample could not be written");
                section.frames.Add(new TrajectoryPoint
                {
                    ut = ut, latitude = lat, longitude = lon, altitude = alt, bodyName = body.bodyName,
                    rotation = Quaternion.FromToRotation(Vector3.up, (Vector3)body.GetRelSurfaceNVector(lat, lon)),
                    velocity = (Vector3)velocity.xzy, recordedGroundClearance = double.NaN,
                });
            }
            rec.TrackSections.Add(section);
            rec.Points.AddRange(section.frames);
        }
    }
}
