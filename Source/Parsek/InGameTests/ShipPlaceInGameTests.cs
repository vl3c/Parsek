using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Owner ruling 2026-12-29, live: a ship comes back exactly where it stood, also with another one
    /// 6 m away; when something stands in that very place it comes back on the nearest level spot
    /// beside it, and it is never left out. Lanes H85 to H88. The ships are set up by hand; their ends
    /// are taken and they are put back by the production code.
    /// </summary>
    public sealed class ShipPlaceInGameTests
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        /// <summary>A 2.5 m wide flat tank with a probe core on it: low, and hard to tip over.</summary>
        internal static readonly string[] ModuleParts = { "Rockomax8BW", "probeCoreOcto2.v2" };

        /// <summary>The two rows of the <c>base-modules</c> preset, 6 m apart (H86).</summary>
        internal const string BaseModulePrefix = "Base Module ";
        private const double ModuleGapMeters = 6.0;
        // Inside the 200 m at which stock lets a landed ship off rails.
        private const double NorthMeters = 100.0;
        private const float LoadWaitSeconds = 30f;
        private const float SettleSeconds = 6f;
        private const float WatchSeconds = 10f;
        private const double StandsToleranceMeters = 0.3;
        /// <summary>A ship beside its taken place stands on its own ground, not at a recorded point.</summary>
        private const double StaysPutToleranceMeters = 1.5;
        private const double MinAsideMeters = 5.0;
        private const float UprightToleranceDegrees = 12f;

        [InGameTest(Category = "ShipPlaceBase", Scene = GameScenes.FLIGHT,
            Description = "Two base modules 6 m apart come back near the player exactly where they stood, whole and without a jump")]
        public IEnumerator TwoModulesSixMetresApartComeBackWhereTheyStood()
        {
            Vessel host = LandedHost();
            CelestialBody body = host.mainBody;
            Vessel[] live = new Vessel[2];
            var recs = new Recording[2];
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    int slot = i;
                    IEnumerator step = ShipOnShipInGameTests.Spawn(host, NorthMeters + i * ModuleGapMeters,
                        "ParsekTestModule-" + (char)('A' + i), v => live[slot] = v, ModuleParts);
                    while (step.MoveNext()) yield return step.Current;
                }
                yield return new WaitForSeconds(SettleSeconds);
                for (int i = 0; i < 2; i++) recs[i] = EndHere(live[i], "base-" + (char)('a' + i), 0.0);

                // ----- The rewind: neither stands there any more -----
                for (int i = 0; i < 2; i++) { ShipOnShipInGameTests.Remove(live[i]); live[i] = null; }
                yield return new WaitForSeconds(2f);
                foreach (Recording rec in recs) Commit(rec);
                for (int i = 0; i < 2; i++) live[i] = PutBack(recs[i]);

                var peak = new double[2];
                float deadline = Time.time + LoadWaitSeconds, watched = 0f;
                while (watched < WatchSeconds && Time.time < deadline + WatchSeconds)
                {
                    for (int i = 0; i < 2; i++)
                    {
                        InGameAssert.IsTrue(live[i] != null, recs[i].VesselName + " should still be there");
                        peak[i] = Math.Max(peak[i], FromEnd(body, recs[i], live[i]));
                    }
                    if (live.All(v => v.loaded && !v.packed)) watched += Time.deltaTime;
                    yield return null;
                }
                InGameAssert.IsTrue(watched >= WatchSeconds, "both modules should load and come off rails");
                for (int i = 0; i < 2; i++)
                    CheckStandsWhereItStood("loaded", body, recs[i], live[i], ModuleParts.Length, peak[i]);
                ParsekLog.Info("TestRunner", string.Format(IC, "ShipPlace base: apart={0:F2}m recordedApart={1:F2}m",
                    Apart(live[0], live[1]), Apart(recs[0], recs[1], body.Radius)));
                InGameAssert.IsLessThan(Apart(live[0], live[1]), ModuleGapMeters + 1.0, "the modules stand 6 m apart");
            }
            finally
            {
                CleanUp(recs, live);
            }
        }

        [InGameTest(Category = "ShipPlaceBaseVisit", Scene = GameScenes.FLIGHT,
            Description = "Two base modules 6 m apart that came back while the player was in the Tracking Station stand where they stood when the player flies there")]
        public IEnumerator ModulesPutBackFarAwayStandWhereTheyStood()
        {
            Recording[] recs = RecordingStore.CommittedRecordings // [ERS-exempt] the preset's own rows, by name
                .Where(r => r.VesselName != null && r.VesselName.StartsWith(BaseModulePrefix, StringComparison.Ordinal))
                .OrderBy(r => r.VesselName, StringComparer.Ordinal).ToArray();
            if (recs.Length != 2) InGameAssert.Skip("needs the two rows of the base-modules preset");
            Vessel host = LandedHost();
            var live = new Vessel[2];
            for (int i = 0; i < 2; i++)
            {
                InGameAssert.IsTrue(recs[i].VesselSpawned && recs[i].SpawnedVesselPersistentId != 0,
                    recs[i].VesselName + " should have come back before this flight");
                live[i] = FlightRecorder.FindVesselByPid(recs[i].SpawnedVesselPersistentId);
                InGameAssert.IsTrue(live[i] != null, recs[i].VesselName + " should be in this flight");
            }
            float deadline = Time.time + LoadWaitSeconds;
            while (live.Any(v => v != null && (!v.loaded || v.packed)) && Time.time < deadline) yield return null;
            InGameAssert.IsTrue(live.All(v => v != null && v.loaded && !v.packed), "both modules should come off rails");
            var peak = new double[2];
            float end = Time.time + WatchSeconds;
            while (Time.time < end)
            {
                for (int i = 0; i < 2; i++)
                {
                    InGameAssert.IsTrue(live[i] != null, recs[i].VesselName + " should still be there");
                    peak[i] = Math.Max(peak[i], FromEnd(host.mainBody, recs[i], live[i]));
                }
                yield return null;
            }
            for (int i = 0; i < 2; i++)
                CheckStandsWhereItStood("unloaded", host.mainBody, recs[i], live[i],
                    recs[i].VesselSnapshot.GetNodes("PART").Length, peak[i]);
        }

        [InGameTest(Category = "ShipPlaceTakenFlat", Scene = GameScenes.FLIGHT,
            Description = "A lander whose place on flat ground is taken comes back upright on the nearest level spot beside it")]
        public IEnumerator ATakenPlaceOnFlatGround() => TakenPlace("flat", 0.0, 3.0);

        [InGameTest(Category = "ShipPlaceTakenSlope", Scene = GameScenes.FLIGHT,
            Description = "A lander whose place on a slope is taken comes back standing square on the ground beside it")]
        public IEnumerator ATakenPlaceOnASlope() => TakenPlace("slope", 5.5, 16.0);

        private static IEnumerator TakenPlace(string label, double minTilt, double maxTilt)
        {
            Vessel host = LandedHost();
            CelestialBody body = host.mainBody;
            FindGround(host, minTilt, maxTilt, out double lat, out double lon, out GroundLie ground);
            Vessel lander = null, taker = null;
            Recording rec = null;
            try
            {
                IEnumerator step = StandOn(host, lat, lon, ground, "ParsekTestLander-" + label, v => lander = v);
                while (step.MoveNext()) yield return step.Current;
                yield return new WaitForSeconds(SettleSeconds);
                rec = EndHere(lander, "taken-" + label, 200.0);
                SurfacePosition place = rec.TerminalPosition.Value;
                float leaned = FromGroundNormal(body, lander);
                ShipOnShipInGameTests.Remove(lander);
                lander = null;
                yield return new WaitForSeconds(2f);

                // ----- Someone else has parked in the very place -----
                step = StandOn(host, place.latitude, place.longitude, ground, "ParsekTestParked-" + label, v => taker = v);
                while (step.MoveNext()) yield return step.Current;
                yield return new WaitForSeconds(SettleSeconds);
                double takerLat = taker.latitude, takerLon = taker.longitude, takerAlt = taker.altitude;
                Commit(rec);
                lander = PutBack(rec);
                double putLat = lander.latitude, putLon = lander.longitude;
                double aside = SpawnCollisionDetector.SurfaceDistance(
                    place.latitude, place.longitude, putLat, putLon, body.Radius);
                double tilt = Lie(body, putLat, putLon).TiltDegrees;

                float deadline = Time.time + LoadWaitSeconds;
                while (lander != null && (!lander.loaded || lander.packed) && Time.time < deadline) yield return null;
                InGameAssert.IsTrue(lander != null && lander.loaded && !lander.packed, "the lander should come off rails");
                yield return new WaitForSeconds(WatchSeconds);
                InGameAssert.IsTrue(lander != null && taker != null, "both ships should still be there");

                double slid = SpawnCollisionDetector.SurfaceDistance(
                    putLat, putLon, lander.latitude, lander.longitude, body.Radius);
                double takerMoved = ShipOnShipInGameTests.Distance(body, takerLat, takerLon, takerAlt, taker);
                float leans = FromGroundNormal(body, lander);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ShipPlace taken: ground={0} recordedTilt={1:F1} aside={2:F1}m tilt={3:F1} slid={4:F2}m leans={5:F1} (recorded {6:F1}) parts={7} situation={8} parkedMoved={9:F2}m",
                    label, ground.TiltDegrees, aside, tilt, slid, leans, leaned, lander.parts.Count, lander.situation, takerMoved));
                InGameAssert.IsGreaterThan(aside, MinAsideMeters, "the lander comes back beside the ship in its place");
                InGameAssert.IsTrue(tilt <= SpawnCollisionDetector.LevelGroundMaxTiltDegrees || tilt < ground.TiltDegrees + 0.5,
                    "the spot is level, or no steeper than the place itself");
                InGameAssert.AreEqual(ModuleParts.Length, lander.parts.Count, "the lander stays whole");
                InGameAssert.IsTrue(lander.LandedOrSplashed, "the lander stands on the ground");
                InGameAssert.IsLessThan(slid, StaysPutToleranceMeters, "the lander stays where it was put");
                InGameAssert.IsLessThan(leans, UprightToleranceDegrees, "the lander stands square on its ground");
                InGameAssert.IsLessThan(takerMoved, StandsToleranceMeters, "the parked ship was not touched");

                // ----- Another rewind, and nobody stands there any more: its own place again -----
                ShipOnShipInGameTests.Remove(lander);
                ShipOnShipInGameTests.Remove(taker);
                lander = taker = null;
                rec.ClearTransientSpawnState();
                yield return new WaitForSeconds(2f);
                lander = PutBack(rec);
                double off = SpawnCollisionDetector.SurfaceDistance(
                    place.latitude, place.longitude, lander.latitude, lander.longitude, body.Radius);
                float turned = Quaternion.Angle(rec.Points[rec.Points.Count - 1].rotation, lander.srfRelRotation);
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ShipPlace again: ground={0} awayFromRecorded={1:F3}m turned={2:F2}", label, off, turned));
                InGameAssert.IsLessThan(off, StandsToleranceMeters, "with its place free the lander is back in it");
                InGameAssert.IsLessThan(turned, 1.0, "and lies as it was recorded");
            }
            finally
            {
                CleanUp(new[] { rec }, new[] { lander, taker });
            }
        }

        [InGameTest(Category = "ShipPlaceTakenFlat", Scene = GameScenes.FLIGHT,
            Description = "Two ships that drove up one track to a taken place and come back in the same frame do not end up inside each other")]
        public IEnumerator TwoShipsOfOneTrackComeBackApart()
        {
            const double trackMeters = 60.0;
            Vessel host = LandedHost();
            CelestialBody body = host.mainBody;
            FindGround(host, 0.0, 3.0, out double lat, out double lon, out GroundLie ground);
            // The track leads in from the far side of the place, away from the player's own ship.
            double fromHost = SpawnCollisionDetector.SurfaceDistance(host.latitude, host.longitude, lat, lon, body.Radius);
            double trackLat = (lat - host.latitude) / fromHost * trackMeters;
            double trackLon = (lon - host.longitude) / fromHost * trackMeters;
            Vessel first = null, second = null, parked = null;
            var recs = new Recording[2];
            try
            {
                IEnumerator step = StandOn(host, lat, lon, ground, "ParsekTestTrack", v => first = v);
                while (step.MoveNext()) yield return step.Current;
                yield return new WaitForSeconds(SettleSeconds);
                for (int i = 0; i < 2; i++) recs[i] = EndHere(first, "track-" + i.ToString(IC), 0.0, trackLat, trackLon);
                // The second is another launch of the same craft.
                Guid launch = Guid.NewGuid();
                recs[1].VesselPersistentId++;
                recs[1].RecordedVesselGuid = launch.ToString("N", IC);
                recs[1].VesselSnapshot.SetValue("pid", launch.ToString("N", IC), true);
                recs[1].VesselSnapshot.SetValue("persistentId", recs[1].VesselPersistentId.ToString(IC), true);
                SurfacePosition place = recs[0].TerminalPosition.Value;
                ShipOnShipInGameTests.Remove(first);
                first = null;
                yield return new WaitForSeconds(2f);
                step = StandOn(host, place.latitude, place.longitude, ground, "ParsekTestTrackParked", v => parked = v);
                while (step.MoveNext()) yield return step.Current;
                yield return new WaitForSeconds(SettleSeconds);

                foreach (Recording rec in recs) Commit(rec);
                first = PutBack(recs[0]);
                second = PutBack(recs[1]);
                double apart = Apart(first, second), firstOff = Apart(first, parked), secondOff = Apart(second, parked);
                float deadline = Time.time + LoadWaitSeconds;
                while (new[] { first, second }.Any(v => v != null && (!v.loaded || v.packed)) && Time.time < deadline)
                    yield return null;
                yield return new WaitForSeconds(SettleSeconds);
                InGameAssert.IsTrue(first != null && second != null && parked != null, "all three should still be there");
                ParsekLog.Info("TestRunner", string.Format(IC,
                    "ShipPlace track: apart={0:F1}m firstFromParked={1:F1}m secondFromParked={2:F1}m parts={3}/{4}/{5}",
                    apart, firstOff, secondOff, first.parts.Count, second.parts.Count, parked.parts.Count));
                foreach (double metres in new[] { apart, firstOff, secondOff })
                    InGameAssert.IsGreaterThan(metres, MinAsideMeters, "no two of the three stand in each other");
                foreach (Vessel ship in new[] { first, second, parked })
                    InGameAssert.AreEqual(ModuleParts.Length, ship.parts.Count, ship.vesselName + " stays whole");
            }
            finally
            {
                CleanUp(recs, new[] { first, second, parked });
            }
        }

        private static Vessel LandedHost()
        {
            Vessel host = FlightGlobals.ActiveVessel;
            if (host == null || host.mainBody == null || !host.Landed) InGameAssert.Skip("needs a landed active vessel");
            foreach (string name in ModuleParts)
                if (PartLoader.getPartInfoByName(name) == null) InGameAssert.Skip(name + " is not loaded");
            return host;
        }

        internal static GroundLie Lie(CelestialBody body, double lat, double lon) => VesselSpawner.ReadGroundLie(
            (la, lo) => LiveGround.ReadAltitude(body, la, lo), lat, lon, 2.0, body.Radius);

        // The nearest ground of the wanted steepness, clear of the player's own ship. A level spot is
        // looked for up to about 105 m farther, which is still near enough to come off rails.
        private static void FindGround(
            Vessel host, double minTilt, double maxTilt, out double lat, out double lon, out GroundLie lie)
        {
            CelestialBody body = host.mainBody;
            double perMeter = 180.0 / (Math.PI * body.Radius);
            double shrink = Math.Max(1e-6, Math.Cos(host.latitude * Math.PI / 180.0));
            double steepest = 0.0;
            for (double away = 40.0; away <= 90.0; away += 10.0)
                for (int way = 0; way < 16; way++)
                {
                    double angle = way * Math.PI / 8.0;
                    lat = host.latitude + away * Math.Cos(angle) * perMeter;
                    lon = host.longitude + away * Math.Sin(angle) * perMeter / shrink;
                    lie = Lie(body, lat, lon);
                    steepest = Math.Max(steepest, lie.TiltDegrees);
                    if (lie.TiltDegrees < minTilt || lie.TiltDegrees > maxTilt) continue;
                    ParsekLog.Info("TestRunner", string.Format(IC,
                        "ShipPlace ground: {0:F0}m from the player, tilt={1:F1} (wanted {2:F1} to {3:F1})",
                        away, lie.TiltDegrees, minTilt, maxTilt));
                    return;
                }
            lat = lon = 0.0;
            lie = default;
            InGameAssert.Skip(string.Format(IC, "no ground of {0:F1} to {1:F1} degrees near the player (steepest {2:F1})",
                minTilt, maxTilt, steepest));
        }

        // Square on the ground, a little above it, and off rails.
        internal static IEnumerator StandOn(
            Vessel host, double lat, double lon, GroundLie ground, string name, Action<Vessel> onLive, string[] parts = null)
        {
            CelestialBody body = host.mainBody;
            Quaternion square = Quaternion.FromToRotation(Vector3.up, VesselSpawner.GroundNormal(lat, lon, ground));
            uint pid = VesselSpawner.SpawnAtPosition(ShipOnShipInGameTests.Author(host, name, parts ?? ModuleParts), body,
                lat, lon, LiveGround.ReadAltitude(body, lat, lon) + 1.0, Vector3d.zero, Planetarium.GetUniversalTime(),
                terminalState: TerminalState.Landed, surfaceRelativeRotation: square);
            InGameAssert.IsTrue(pid != 0, name + " could not be spawned");
            Vessel ship = FlightRecorder.FindVesselByPid(pid);
            onLive(ship);
            float deadline = Time.time + LoadWaitSeconds;
            while (ship != null && (!ship.loaded || ship.packed) && Time.time < deadline) yield return null;
            InGameAssert.IsTrue(ship != null && ship.loaded && !ship.packed, name + " should load and come off rails");
        }

        // The flight ends as the ship stands now; ten seconds before it was cameFrom metres above it, or
        // on the ground as many degrees beside it as given (0: it stood).
        private static Recording EndHere(
            Vessel ship, string label, double cameFrom, double fromLat = 0.0, double fromLon = 0.0)
        {
            InGameAssert.IsTrue(ship != null && ship.parts.Count == ModuleParts.Length && ship.LandedOrSplashed,
                "the ship should stand whole on the ground when its flight ends");
            double ut = Planetarium.GetUniversalTime();
            string stamp = DateTime.UtcNow.Ticks.ToString(IC);
            var rec = new Recording
            {
                RecordingId = "ship-place-" + label + "-" + stamp,
                TreeId = "ship-place-tree-" + label + "-" + stamp,
                VesselName = ship.vesselName,
                VesselPersistentId = ship.persistentId,
                RecordedVesselGuid = ship.id.ToString("N", IC),
                VesselSnapshot = FlightRecorder.TryBackupSnapshot(ship),
                TerminalStateValue = TerminalState.Landed,
                ExplicitStartUT = ut - 10.0,
                ExplicitEndUT = ut,
                MergeState = MergeState.Immutable,
            };
            InGameAssert.IsNotNull(rec.VesselSnapshot, "no snapshot of " + ship.vesselName);
            ParsekFlight.CaptureTerminalPosition(rec, ship);
            InGameAssert.IsTrue(rec.TerminalPosition.HasValue, "no end position of " + ship.vesselName);
            for (int i = 0; i <= 10; i++)
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut - 10.0 + i, latitude = ship.latitude + fromLat * (10 - i) / 10.0,
                    longitude = ship.longitude + fromLon * (10 - i) / 10.0,
                    altitude = ship.altitude + cameFrom * (10 - i) / 10.0,
                    rotation = ship.srfRelRotation, bodyName = ship.mainBody.name,
                });
            return rec;
        }

        internal static void Commit(Recording rec)
        {
            var tree = new RecordingTree { Id = rec.TreeId, TreeName = rec.VesselName, RootRecordingId = rec.RecordingId };
            tree.Recordings[rec.RecordingId] = rec;
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddCommittedInternal(rec);
        }

        private static Vessel PutBack(Recording rec)
        {
            VesselSpawner.SpawnOrRecoverIfTooClose(rec, RecordingStore.IndexOfRecordingId(
                RecordingStore.CommittedRecordings, rec.RecordingId));
            InGameAssert.IsTrue(rec.VesselSpawned && !rec.SpawnAbandoned && rec.SpawnedVesselPersistentId != 0,
                rec.VesselName + " should be put back");
            Vessel ship = FlightRecorder.FindVesselByPid(rec.SpawnedVesselPersistentId);
            InGameAssert.IsTrue(ship != null, rec.VesselName + " should be found");
            return ship;
        }

        private static void CheckStandsWhereItStood(
            string how, CelestialBody body, Recording rec, Vessel ship, int parts, double peak)
        {
            SurfacePosition end = rec.TerminalPosition.Value;
            double along = SpawnCollisionDetector.SurfaceDistance(
                end.latitude, end.longitude, ship.latitude, ship.longitude, body.Radius);
            ParsekLog.Info("TestRunner", string.Format(IC,
                "ShipPlace base {0}: '{1}' awayFromRecorded={2:F3}m up={3:F3}m peak={4:F3}m parts={5}/{6} situation={7}",
                how, rec.VesselName, along, ship.altitude - end.altitude, peak, ship.parts.Count, parts, ship.situation));
            InGameAssert.AreEqual(parts, ship.parts.Count, rec.VesselName + " stays whole");
            InGameAssert.IsLessThan(along, StandsToleranceMeters, rec.VesselName + " stands where it stood");
            InGameAssert.IsLessThan(Math.Abs(ship.altitude - end.altitude), StandsToleranceMeters,
                rec.VesselName + " stands as high as it stood");
            InGameAssert.IsLessThan(peak, 1.0, rec.VesselName + " does not jump when it loads");
        }

        private static double FromEnd(CelestialBody body, Recording rec, Vessel ship)
        {
            SurfacePosition end = rec.TerminalPosition.Value;
            return ShipOnShipInGameTests.Distance(body, end.latitude, end.longitude, end.altitude, ship);
        }

        private static double Apart(Vessel a, Vessel b) => SpawnCollisionDetector.SurfaceDistance(
            a.latitude, a.longitude, b.latitude, b.longitude, a.mainBody.Radius);

        private static double Apart(Recording a, Recording b, double radius) => SpawnCollisionDetector.SurfaceDistance(
            a.TerminalPosition.Value.latitude, a.TerminalPosition.Value.longitude,
            b.TerminalPosition.Value.latitude, b.TerminalPosition.Value.longitude, radius);

        // How far the ship's own up leans from the normal of the ground under it.
        private static float FromGroundNormal(CelestialBody body, Vessel ship) => Vector3.Angle(
            ship.srfRelRotation * Vector3.up,
            VesselSpawner.GroundNormal(ship.latitude, ship.longitude, Lie(body, ship.latitude, ship.longitude)));

        internal static void CleanUp(IEnumerable<Recording> recs, IEnumerable<Vessel> ships)
        {
            foreach (Recording rec in recs)
                if (rec != null) RecordingStore.RemoveCommittedTreeById(rec.TreeId, "ShipPlace cleanup");
            foreach (Vessel ship in ships) ShipOnShipInGameTests.Remove(ship);
        }
    }
}
