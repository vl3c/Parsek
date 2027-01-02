using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Todo SPAWN-BOX-IGNORES-ROTATION, live: a recorded plane comes to rest and a second plane
    /// is parked in line behind it, its nose inside the recorded one's rear fuselage. Both are
    /// uncrewed copies of the plane the player sits in, put into the world by the production
    /// end-of-recording spawn, afloat or on the ground as the host is. The recorded one must be
    /// blocked at its end point and appear whole at the first clear spot back along its track.
    ///
    /// <para>Why behind: a plane's root part is its cockpit and its nose is the root's local +Y.
    /// A plane therefore reaches about 24 m BEHIND the spot the spawn check starts from. Before the
    /// fix the check's box stood on the plane's tail and reached 8 m (its thin side) or 19 m (its
    /// wing side) around that spot. The heading is the one where that box missed the most.</para>
    /// </summary>
    public sealed class SpawnBehindPlaneInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>Recorded cockpit to parked cockpit. On the Mallard the parked nose part
        /// then sits 12.8 m behind the recorded cockpit, 11 m ahead of the recorded tail.</summary>
        private const double CockpitSpacingMeters = 16.0;
        private const double SideOffsetMeters = 150.0;
        private const float LoadWaitSeconds = 20f;
        private const float SettleSeconds = 12f;
        private const float WatchSeconds = 6f;
        private const float MinPenetrationMeters = 0.1f;

        [InGameTest(Category = "SpawnBehindPlane", Scene = GameScenes.FLIGHT,
            Description = "A recorded plane whose landing spot has a second plane parked in line behind its cockpit is not spawned inside that plane")]
        public IEnumerator RecordedPlaneIsNotSpawnedInsideThePlaneParkedBehindIt()
        {
            Vessel host = FlightGlobals.ActiveVessel;
            if (host == null || host.mainBody == null || !host.LandedOrSplashed)
            {
                InGameAssert.Skip("needs a landed or splashed active vessel");
                yield break;
            }
            CelestialBody body = host.mainBody;
            Vector3 hostUp = LocalUp(body, host.transform.position);
            if (Mathf.Abs(Vector3.Dot(host.transform.up, hostUp)) > 0.2f)
            {
                InGameAssert.Skip($"needs a plane (root local Y lying flat), got '{host.vesselName}'");
                yield break;
            }
            ConfigNode donor = FlightRecorder.TryBackupSnapshot(host);
            if (donor == null)
            {
                InGameAssert.Skip("TryBackupSnapshot of the active vessel returned null");
                yield break;
            }
            VesselSnapshotOps.StripAllCrewFromSnapshot(donor);

            Vessel parked = null;
            Vessel spawned = null;
            Recording parkedRec = null;
            Recording rec = null;
            int partsDied = 0;
            EventData<Part>.OnEvent onDie = p => partsDied++;
            bool dieHooked = false;
            try
            {
                // ----- The parked plane: beside the player's own, heading along the old box's thin side -----
                Quaternion box = Quaternion.FromToRotation(Vector3.up, hostUp);
                Vector3 heading = Vector3.ProjectOnPlane(box * Vector3.forward, hostUp).normalized;
                Vector3 side = Vector3.Cross(hostUp, heading).normalized;
                Vector3 hostNose = Vector3.ProjectOnPlane(host.transform.up, hostUp).normalized;
                Quaternion parkedWorldRot = Quaternion.AngleAxis(
                    Vector3.SignedAngle(hostNose, heading, hostUp), hostUp) * host.transform.rotation;
                Vector3d parkedPos = (Vector3d)host.transform.position + (Vector3d)side * SideOffsetMeters;

                parkedRec = BuildRecording("parked", donor, host, body, parkedPos,
                    (Vector3d)heading, parkedWorldRot, 912641011u);
                VesselSpawner.SpawnOrRecoverIfTooClose(parkedRec, -1);
                InGameAssert.IsTrue(parkedRec.VesselSpawned && parkedRec.SpawnedVesselPersistentId != 0,
                    "the parked plane should spawn on open ground or water");
                parked = FlightRecorder.FindVesselByPid(parkedRec.SpawnedVesselPersistentId);
                InGameAssert.IsNotNull(parked, "the parked plane should be findable");

                float deadline = Time.time + LoadWaitSeconds;
                while (parked != null && (!parked.loaded || parked.packed) && Time.time < deadline)
                    yield return null;
                InGameAssert.IsTrue(parked != null && parked.loaded && !parked.packed,
                    "the parked plane should load and unpack beside the player");
                yield return new WaitForSeconds(SettleSeconds);
                InGameAssert.IsTrue(parked != null && parked.LandedOrSplashed,
                    "the parked plane should still stand or float after settling");
                int parkedParts = parked.parts.Count;
                InGameAssert.AreEqual(CountParts(donor), parkedParts, "the parked plane settled whole");

                // ----- The recorded plane: same heading, its rear fuselage over the parked nose -----
                Vector3 up = LocalUp(body, parked.transform.position);
                Vector3 nose = Vector3.ProjectOnPlane(parked.transform.up, up).normalized;
                Vector3d endPos = (Vector3d)parked.transform.position + (Vector3d)nose * CockpitSpacingMeters;
                rec = BuildRecording("recorded", donor, parked, body, endPos,
                    (Vector3d)nose, parked.transform.rotation, 912641012u);

                SpawnBox spawnBox = VesselSpawner.ResolveSpawnBox(
                    rec, rec.VesselSnapshot, rec.Points[rec.Points.Count - 1], body, placedByOrbit: false);
                Bounds bounds = spawnBox.Local;
                var (blocked, blockedDist, blockerName, _) =
                    SpawnCollisionDetector.CheckRecordedPlace(
                        endPos, spawnBox, standing: true, exemptVesselPid: 0, spawningRecording: rec, site: "in-game-test",
                        body: body, ut: double.NaN);
                Vector3 thin = Quaternion.FromToRotation(Vector3.up, up) * Vector3.forward;
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "SpawnBehindPlane fixture: plane='{0}' parts={1} situation={2} cockpitSpacing={3:F1}m " +
                    "headingOffThinSide={4:F1}deg boundsSize=({5:F1},{6:F1},{7:F1}) endpointCheckBlocked={8} blocker='{9}' dist={10:F1}",
                    host.vesselName, parkedParts, parked.situation, CockpitSpacingMeters,
                    Mathf.Min(Vector3.Angle(thin, nose), 180f - Vector3.Angle(thin, nose)),
                    bounds.size.x, bounds.size.y, bounds.size.z, blocked, blockerName ?? "none",
                    blocked ? blockedDist : -1f));

                InGameAssert.IsTrue(blocked,
                    "the spawn check at the recorded end point should see the plane parked behind it");

                GameEvents.onPartDie.Add(onDie);
                dieHooked = true;
                VesselSpawner.SpawnOrRecoverIfTooClose(rec, -1);
                InGameAssert.IsTrue(rec.VesselSpawned && rec.SpawnedVesselPersistentId != 0,
                    "the recorded plane should spawn, at its spot or walked back to a clear one");
                spawned = FlightRecorder.FindVesselByPid(rec.SpawnedVesselPersistentId);
                deadline = Time.time + LoadWaitSeconds;
                while (spawned != null && !spawned.loaded && Time.time < deadline)
                    yield return null;
                InGameAssert.IsTrue(spawned != null && spawned.loaded, "the recorded plane should load");

                // Read before physics pushes the two apart.
                Physics.SyncTransforms();
                int pairs = CountPenetratingPairs(spawned, parked, out float deepest, out string deepestPair);
                double moved = Vector3d.Distance((Vector3d)spawned.transform.position, endPos);
                double spacing = Vector3.Distance(spawned.transform.position, parked.transform.position);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "SpawnBehindPlane placed: penetratingPairs={0} deepest={1:F2}m ({2}) movedFromEndpoint={3:F1}m cockpitSpacing={4:F1}m",
                    pairs, deepest, deepestPair ?? "none", moved, spacing));

                float end = Time.time + WatchSeconds;
                while (Time.time < end)
                    yield return null;
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "SpawnBehindPlane after {0:F0}s: partsDestroyed={1} parkedParts={2}/{3} spawnedParts={4}/{3}",
                    WatchSeconds, partsDied, parked != null ? parked.parts.Count : 0, parkedParts,
                    spawned != null ? spawned.parts.Count : 0));

                InGameAssert.AreEqual(0, pairs,
                    $"the recorded plane appeared inside the plane parked behind it: {pairs.ToString(IC)} part " +
                    $"pairs overlap, the deepest by {deepest.ToString("F2", IC)} m ({deepestPair}); " +
                    $"{partsDied.ToString(IC)} parts were destroyed in the next {WatchSeconds.ToString("F0", IC)} s");
                InGameAssert.AreEqual(0, partsDied, "no part of either plane may be destroyed by the spawn");
                InGameAssert.IsTrue(parked != null && parked.parts.Count == parkedParts
                    && spawned != null && spawned.parts.Count == parkedParts, "both planes stay whole");
                InGameAssert.IsGreaterThan(moved, CockpitSpacingMeters,
                    "the blocked plane should be put behind the parked one, back along its own track");
            }
            finally
            {
                if (dieHooked)
                    GameEvents.onPartDie.Remove(onDie);
                RecoverIfAlive(rec);
                RecoverIfAlive(parkedRec);
            }
        }

        // A landing roll along the heading: 160 m of points 5 m apart ending at endPos.
        private static Recording BuildRecording(string label, ConfigNode donor, Vessel altitudeFrom,
            CelestialBody body, Vector3d endPos, Vector3d heading, Quaternion worldRot, uint pid)
        {
            const int points = 33;
            const double step = 5.0;
            double altitude = body.GetAltitude((Vector3d)altitudeFrom.transform.position);
            Quaternion srfRel = Quaternion.Inverse(body.bodyTransform.rotation) * worldRot;
            bool splashed = altitudeFrom.Splashed;
            double ut = Planetarium.GetUniversalTime();
            ConfigNode snapshot = donor.CreateCopy();
            var rec = new Recording
            {
                RecordingId = "spawn-behind-plane-" + label + "-" + DateTime.UtcNow.Ticks.ToString(IC),
                VesselName = "ParsekTestPlane-" + label,
                VesselPersistentId = pid,
                VesselSnapshot = snapshot,
                TerminalStateValue = splashed ? TerminalState.Splashed : TerminalState.Landed,
            };
            for (int i = 0; i < points; i++)
            {
                Vector3d pos = endPos - heading * ((points - 1 - i) * step);
                double lat = body.GetLatitude(pos);
                double lon = body.GetLongitude(pos);
                double alt = splashed ? altitude
                    : altitude + body.TerrainAltitude(lat, lon)
                        - body.TerrainAltitude(altitudeFrom.latitude, altitudeFrom.longitude);
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut - (points - 1 - i),
                    latitude = lat,
                    longitude = lon,
                    altitude = alt,
                    bodyName = body.name,
                    rotation = srfRel,
                    velocity = Vector3.zero,
                });
            }
            TrajectoryPoint last = rec.Points[points - 1];
            snapshot.SetValue("lat", last.latitude.ToString("R", IC), true);
            snapshot.SetValue("lon", last.longitude.ToString("R", IC), true);
            snapshot.SetValue("alt", last.altitude.ToString("R", IC), true);
            snapshot.SetValue("rot", KSPUtil.WriteQuaternion(srfRel), true);
            return rec;
        }

        private static Vector3 LocalUp(CelestialBody body, Vector3 worldPos)
            => ((Vector3)FlightGlobals.getUpAxis(body, (Vector3d)worldPos)).normalized;

        private static int CountParts(ConfigNode snapshot) => snapshot.GetNodes("PART").Length;

        // Pairs of solid part colliders that share space. PhysX answers no pair of two concave
        // meshes, so those are left out: the count is a lower bound.
        private static int CountPenetratingPairs(Vessel a, Vessel b, out float deepest, out string deepestPair)
        {
            deepest = 0f;
            deepestPair = null;
            int pairs = 0;
            List<KeyValuePair<Part, Collider>> aCols = SolidColliders(a);
            List<KeyValuePair<Part, Collider>> bCols = SolidColliders(b);
            foreach (KeyValuePair<Part, Collider> x in aCols)
            {
                foreach (KeyValuePair<Part, Collider> y in bCols)
                {
                    if (!x.Value.bounds.Intersects(y.Value.bounds) || (IsConcave(x.Value) && IsConcave(y.Value)))
                        continue;
                    if (!Physics.ComputePenetration(
                            x.Value, x.Value.transform.position, x.Value.transform.rotation,
                            y.Value, y.Value.transform.position, y.Value.transform.rotation,
                            out _, out float depth)
                        || depth < MinPenetrationMeters)
                        continue;
                    pairs++;
                    if (depth > deepest)
                    {
                        deepest = depth;
                        deepestPair = x.Key.partInfo.name + " in " + y.Key.partInfo.name;
                    }
                }
            }
            return pairs;
        }

        private static bool IsConcave(Collider c) => c is MeshCollider mesh && !mesh.convex;

        private static List<KeyValuePair<Part, Collider>> SolidColliders(Vessel v)
        {
            var result = new List<KeyValuePair<Part, Collider>>();
            foreach (Part part in v.parts)
            {
                foreach (Collider c in part.GetComponentsInChildren<Collider>())
                {
                    if (c.enabled && !c.isTrigger && c.GetType().Name != "WheelCollider"
                        && ((1 << c.gameObject.layer) & LayerUtil.DefaultEquivalent) != 0
                        && FlightGlobals.GetPartUpwardsCached(c.gameObject) == part)
                        result.Add(new KeyValuePair<Part, Collider>(part, c));
                }
            }
            return result;
        }

        private static void RecoverIfAlive(Recording rec)
        {
            if (rec == null || rec.SpawnedVesselPersistentId == 0)
                return;
            Vessel v = FlightRecorder.FindVesselByPid(rec.SpawnedVesselPersistentId);
            if (v == null || v == FlightGlobals.ActiveVessel || v.protoVessel == null)
                return;
            try
            {
                ShipConstruction.RecoverVesselFromFlight(v.protoVessel, HighLogic.CurrentGame.flightState, true);
            }
            catch (Exception ex)
            {
                ParsekLog.Warn("TestRunner", $"SpawnBehindPlane cleanup failed: {ex.Message}");
            }
        }
    }
}
