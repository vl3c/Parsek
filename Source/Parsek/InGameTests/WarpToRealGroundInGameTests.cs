using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek.InGameTests
{
    /// <summary>
    /// Warp to Real beside a base on the ground of a moon (lane RSC-18, <c>mun-landing-recorded</c>): a base of
    /// four parts that becomes real a day later where it stands, and a rover beside it that drives 2.6 km away
    /// first. Both are stood on the real ground, their places taken, and removed as a rewind does.
    /// </summary>
    public class WarpToRealGroundInGameTests
    {
        private const string Tag = "WarpToRealGround";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private static readonly string[] BaseParts = { "Rockomax8BW", "Rockomax8BW", "Rockomax8BW", "probeCoreOcto2.v2" };

        private const double BesideMeters = 60.0;
        /// <summary>Beyond the 2 km a player on the ground reaches, so the rover offers its departure only.</summary>
        private const double DriveMeters = 2600.0;
        private const double DriveStartSeconds = 90.0, DriveEndSeconds = 210.0, RoverRealSeconds = 300.0;
        /// <summary>The replay has driven this far: it has left its spot.</summary>
        private const double DrivenMeters = 60.0;
        private const double BaseRealSeconds = 21600.0;
        private const float SettleSeconds = 6f, WaitSeconds = 30f, WatchSeconds = 8f;

        [InGameTest(Category = "WarpToRealGround", Scene = GameScenes.FLIGHT,
            Description = "On the Mun beside a base and a rover that drives off: the rover's Warp ends 15 s before it leaves, the base's Warp a day later makes it real where its replay stood, whole, and the player's lander stays where it is")]
        public IEnumerator BaseOnTheMun_BecomesRealWhereItStands_TheRoverOffersItsDeparture()
        {
            ParsekFlight flight = ParsekFlight.Instance;
            Vessel host = FlightGlobals.ActiveVessel;
            if (flight == null || host == null || !host.Landed || host.mainBody.ocean)
                InGameAssert.Skip("needs a lander on dry ground");
            CelestialBody body = host.mainBody;
            FlattestSpot(host, double.NaN, out double baseAngle, out double baseLat, out double baseLon);
            FlattestSpot(host, baseAngle, out _, out double roverLat, out double roverLon);

            Vessel standing = null, realBase = null, realRover = null;
            var recs = new Recording[2];
            try
            {
                IEnumerator step = ShipPlaceInGameTests.StandOn(host, baseLat, baseLon,
                    ShipPlaceInGameTests.Lie(body, baseLat, baseLon), "ParsekTestBase", v => standing = v, BaseParts);
                while (step.MoveNext()) yield return step.Current;
                yield return new WaitForSeconds(SettleSeconds);
                recs[0] = Flight(standing, "base", BaseParts.Length);
                ShipOnShipInGameTests.Remove(standing);
                standing = null;
                step = ShipPlaceInGameTests.StandOn(host, roverLat, roverLon,
                    ShipPlaceInGameTests.Lie(body, roverLat, roverLon), "ParsekTestRover", v => standing = v);
                while (step.MoveNext()) yield return step.Current;
                yield return new WaitForSeconds(SettleSeconds);
                recs[1] = Flight(standing, "rover", ShipPlaceInGameTests.ModuleParts.Length);
                ShipOnShipInGameTests.Remove(standing);
                standing = null;
                yield return new WaitForSeconds(2f);

                double start = Planetarium.GetUniversalTime() + 1.0;
                Stands(recs[0], body, start, BaseRealSeconds);
                DrivesAway(recs[1], body, start, (roverLat - host.latitude) / BesideMeters, (roverLon - host.longitude) / BesideMeters);
                foreach (Recording rec in recs) ShipPlaceInGameTests.Commit(rec);
                string baseId = recs[0].RecordingId, roverId = recs[1].RecordingId;
                double hostLat = host.latitude, hostLon = host.longitude, hostAlt = host.altitude;

                // ----- Both beside the player: the base is Ready, the rover Leaves -----
                float deadline = Time.realtimeSinceStartup + WaitSeconds;
                while ((Word(flight, baseId) != SpawnControlPresentation.StatusReadyText
                        || Word(flight, roverId) != SpawnControlPresentation.StatusLeavesText)
                       && Time.realtimeSinceStartup < deadline)
                    yield return null;
                string words = Word(flight, baseId) + "/" + Word(flight, roverId);
                InGameAssert.IsTrue(words == SpawnControlPresentation.StatusReadyText + "/" + SpawnControlPresentation.StatusLeavesText,
                    "the base must read Ready and the rover Leaves, they read " + words);
                NearbySpawnCandidate row = flight.NearbySpawnCandidates.Find(c => c.drawnKey == roverId);
                double departure = row.departureUT;
                // It has left once it is 5 m from its place, some three seconds into so slow a start.
                InGameAssert.IsTrue(Math.Abs(departure - (start + DriveStartSeconds)) < 6.0, string.Format(IC,
                    "the rover leaves at {0:F1}, the row says {1:F1}", start + DriveStartSeconds, departure));

                flight.WarpToDeparture(row.recordingIndex, departure, roverId);
                double atDeparture = Planetarium.GetUniversalTime();
                InGameAssert.IsTrue(Math.Abs(atDeparture - (departure - JumpLead.Seconds)) < 0.5, string.Format(IC,
                    "the rover's Warp must end 15 s before it leaves: ut={0:F1} departure={1:F1}", atDeparture, departure));
                deadline = Time.realtimeSinceStartup + WaitSeconds;
                while (Word(flight, roverId) != SpawnControlPresentation.StatusLeavingText && Time.realtimeSinceStartup < deadline)
                    yield return null;
                string leaving = Word(flight, roverId);
                double driven = 0.0;
                deadline = Time.realtimeSinceStartup + 2f * WaitSeconds;
                while (driven < DrivenMeters && Time.realtimeSinceStartup < deadline)
                {
                    body.GetLatLonAlt(Drawn(flight, roverId), out double lat, out double lon, out _);
                    driven = SpawnCollisionDetector.SurfaceDistance(roverLat, roverLon, lat, lon, body.Radius);
                    yield return null;
                }
                double movedAtDeparture = ShipOnShipInGameTests.Distance(body, hostLat, hostLon, hostAlt, host);
                ParsekLog.Info(Tag, string.Format(IC,
                    "departure warpTo={0:F1} leaves={1:F1} row='{2}' driven={3:F0}m playerMoved={4:F2}m real={5}",
                    atDeparture, departure, leaving, driven, movedAtDeparture, recs[1].SpawnedVesselPersistentId != 0));
                InGameAssert.IsTrue(leaving == SpawnControlPresentation.StatusLeavingText, "after the Warp the rover must read Leaving, it reads " + leaving);
                InGameAssert.IsTrue(driven >= DrivenMeters, "the rover's replay must drive off");
                InGameAssert.IsLessThan(movedAtDeparture, 1.0, "the player's lander stays where it stands");

                // ----- The base, a day later -----
                InGameAssert.IsTrue(Word(flight, baseId) == SpawnControlPresentation.StatusReadyText, "the base must still read Ready");
                double apartBefore = Vector3d.Distance(Drawn(flight, baseId), host.GetWorldPos3D());
                NearbySpawnCandidate baseRow = flight.NearbySpawnCandidates.Find(c => c.drawnKey == baseId);
                flight.WarpToRecordingEnd(baseRow.recordingIndex, baseId);
                double landed = Planetarium.GetUniversalTime();
                deadline = Time.realtimeSinceStartup + WaitSeconds;
                while (Time.realtimeSinceStartup < deadline)
                {
                    realBase = FlightRecorder.FindVesselByPid(recs[0].SpawnedVesselPersistentId);
                    realRover = FlightRecorder.FindVesselByPid(recs[1].SpawnedVesselPersistentId);
                    if (realBase != null && realBase.loaded && !realBase.packed && realRover != null)
                        break;
                    yield return null;
                }
                InGameAssert.IsTrue(realBase != null && realBase.loaded && !realBase.packed, "the base must become real and come off rails");
                InGameAssert.IsTrue(realRover != null, "the rover must be real where it ended");
                yield return new WaitForSeconds(WatchSeconds);
                InGameAssert.IsTrue(realBase != null, "the base must still be there");

                double off = FromEnd(body, recs[0], realBase), roverOff = FromEnd(body, recs[1], realRover);
                double apart = Vector3d.Distance(realBase.GetWorldPos3D(), host.GetWorldPos3D());
                double moved = ShipOnShipInGameTests.Distance(body, hostLat, hostLon, hostAlt, host);
                int copies = FlightGlobals.Vessels.FindAll(v => v != null && v.vesselName == "ParsekTestBase").Count;
                ParsekLog.Info(Tag, string.Format(IC,
                    "base warpTo={0:F1} end={1:F1} fromItsPlace={2:F2}m apartBefore={3:F1}m apart={4:F1}m parts={5}/{6} situation={7} "
                    + "copies={8} playerMoved={9:F2}m roverFromItsEnd={10:F1}m",
                    landed, recs[0].EndUT, off, apartBefore, apart, realBase.parts.Count, BaseParts.Length, realBase.situation,
                    copies, moved, roverOff));
                InGameAssert.IsTrue(Math.Abs(landed - recs[0].EndUT) < 0.5, "the Warp must reach the base's end");
                InGameAssert.AreEqual(BaseParts.Length, realBase.parts.Count, "the base stays whole");
                InGameAssert.IsTrue(realBase.LandedOrSplashed && copies == 1, "one base stands on the ground");
                InGameAssert.IsLessThan(off, 0.5, "the base stands where it stood");
                InGameAssert.IsLessThan(Math.Abs(apart - apartBefore), 2.0, "the base is as far away as its replay was");
                InGameAssert.IsLessThan(moved, 1.0, "the player's lander stays where it stands");
                InGameAssert.IsLessThan(roverOff, 10.0, "the rover stands where its drive ended");
            }
            finally
            {
                ShipPlaceInGameTests.CleanUp(recs, new[] { standing, realBase, realRover });
            }
        }

        /// <summary>The flattest of 16 spots 60 m round the player, at least 90 degrees from the one taken.</summary>
        private static void FlattestSpot(Vessel host, double takenAngle, out double angle, out double lat, out double lon)
        {
            CelestialBody body = host.mainBody;
            double perMeter = 180.0 / (Math.PI * body.Radius);
            double shrink = Math.Max(1e-6, Math.Cos(host.latitude * Math.PI / 180.0));
            double least = double.PositiveInfinity;
            angle = lat = lon = double.NaN;
            for (int way = 0; way < 16; way++)
            {
                double a = way * Math.PI / 8.0;
                // Cosine of the angle between the two directions.
                if (Math.Cos(a - takenAngle) > 1e-6)
                    continue;
                double la = host.latitude + BesideMeters * Math.Cos(a) * perMeter;
                double lo = host.longitude + BesideMeters * Math.Sin(a) * perMeter / shrink;
                double tilt = ShipPlaceInGameTests.Lie(body, la, lo).TiltDegrees;
                if (tilt >= least)
                    continue;
                least = tilt;
                angle = a;
                lat = la;
                lon = lo;
            }
            ParsekLog.Info(Tag, string.Format(IC, "spot angle={0:F2} tilt={1:F1}", angle, least));
            InGameAssert.IsTrue(least < 15.0, string.Format(IC, "no ground flat enough round the player ({0:F1} degrees)", least));
        }

        /// <summary>A flight of this ship with its end here; the caller adds the samples.</summary>
        private static Recording Flight(Vessel ship, string label, int parts)
        {
            InGameAssert.IsTrue(ship != null && ship.parts.Count == parts && ship.LandedOrSplashed,
                "the " + label + " should stand whole on the ground");
            string stamp = label + "-" + DateTime.UtcNow.Ticks.ToString(IC);
            var rec = new Recording
            {
                RecordingId = "rsc18-" + stamp,
                TreeId = "rsc18-tree-" + stamp,
                VesselName = ship.vesselName,
                VesselPersistentId = ship.persistentId,
                RecordedVesselGuid = ship.id.ToString("N", IC),
                VesselSnapshot = FlightRecorder.TryBackupSnapshot(ship),
                TerminalStateValue = TerminalState.Landed,
                MergeState = MergeState.Immutable,
            };
            InGameAssert.IsNotNull(rec.VesselSnapshot, "no snapshot of " + ship.vesselName);
            rec.GhostVisualSnapshot = rec.VesselSnapshot.CreateCopy();
            ParsekFlight.CaptureTerminalPosition(rec, ship);
            InGameAssert.IsTrue(rec.TerminalPosition.HasValue, "no end position of " + ship.vesselName);
            return rec;
        }

        private static void Stands(Recording rec, CelestialBody body, double start, double realSeconds)
        {
            SurfacePosition place = rec.TerminalPosition.Value;
            double clearance = Clearance(body, place);
            AddStretch(rec, SegmentEnvironment.SurfaceStationary, start, start + realSeconds, 24,
                ut => At(body, place, place.latitude, place.longitude, clearance, ut));
            End(rec, start, start + realSeconds, place.altitude - clearance);
        }

        private static void DrivesAway(Recording rec, CelestialBody body, double start, double latPerMeter, double lonPerMeter)
        {
            SurfacePosition place = rec.TerminalPosition.Value;
            double clearance = Clearance(body, place);
            TrajectoryPoint Sample(double ut)
            {
                double way = Math.Min(1.0, Math.Max(0.0, (ut - start - DriveStartSeconds) / (DriveEndSeconds - DriveStartSeconds)));
                double meters = DriveMeters * way * way * (3.0 - 2.0 * way);
                return At(body, place, place.latitude + latPerMeter * meters, place.longitude + lonPerMeter * meters, clearance, ut);
            }
            AddStretch(rec, SegmentEnvironment.SurfaceStationary, start, start + DriveStartSeconds, 9, Sample);
            AddStretch(rec, SegmentEnvironment.SurfaceMobile, start + DriveStartSeconds, start + DriveEndSeconds, 120, Sample);
            AddStretch(rec, SegmentEnvironment.SurfaceStationary, start + DriveEndSeconds, start + RoverRealSeconds, 9, Sample);
            TrajectoryPoint last = rec.Points[rec.Points.Count - 1];
            place.latitude = last.latitude;
            place.longitude = last.longitude;
            place.altitude = last.altitude;
            rec.TerminalPosition = place;
            rec.VesselSnapshot.SetValue("lat", last.latitude.ToString("R", IC), true);
            rec.VesselSnapshot.SetValue("lon", last.longitude.ToString("R", IC), true);
            rec.VesselSnapshot.SetValue("alt", last.altitude.ToString("R", IC), true);
            End(rec, start, start + RoverRealSeconds, last.altitude - clearance);
        }

        private static double Clearance(CelestialBody body, SurfacePosition place)
            => place.altitude - LiveGround.ReadAltitude(body, place.latitude, place.longitude);

        private static TrajectoryPoint At(
            CelestialBody body, SurfacePosition place, double lat, double lon, double clearance, double ut)
            => new TrajectoryPoint
            {
                ut = ut, latitude = lat, longitude = lon, altitude = LiveGround.ReadAltitude(body, lat, lon) + clearance,
                rotation = place.rotation, bodyName = body.name, recordedGroundClearance = clearance,
            };

        private static void AddStretch(Recording rec, SegmentEnvironment environment, double from, double to, int steps,
            Func<double, TrajectoryPoint> sample)
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= steps; i++)
            {
                TrajectoryPoint p = sample(from + (to - from) * i / steps);
                frames.Add(p);
                if (i > 0 || rec.Points.Count == 0)
                    rec.Points.Add(p);
            }
            rec.TrackSections.Add(new TrackSection
            {
                environment = environment, referenceFrame = ReferenceFrame.Absolute, source = TrackSectionSource.Active,
                startUT = from, endUT = to, frames = frames, sampleRateHz = (float)(steps / (to - from)),
                minAltitude = float.NaN, maxAltitude = float.NaN,
            });
        }

        private static void End(Recording rec, double start, double end, double ground)
        {
            rec.ExplicitStartUT = start;
            rec.ExplicitEndUT = end;
            rec.TerrainHeightAtEnd = ground;
        }

        private static double FromEnd(CelestialBody body, Recording rec, Vessel ship)
        {
            SurfacePosition end = rec.TerminalPosition.Value;
            return ShipOnShipInGameTests.Distance(body, end.latitude, end.longitude, end.altitude, ship);
        }

        private static Vector3d Drawn(ParsekFlight flight, string id)
        {
            Vector3d? ghost = flight.SpawnHost.TryGetDrawnGhostWorldPosition(id);
            InGameAssert.IsTrue(ghost.HasValue, "the replay " + id + " is not drawn");
            return ghost.Value;
        }

        private static string Word(ParsekFlight flight, string id)
        {
            foreach (NearbySpawnCandidate c in flight.NearbySpawnCandidates)
                if (c.drawnKey == id)
                    return SpawnControlPresentation.BuildRowPresentation(c, Planetarium.GetUniversalTime(),
                        ParsekFlight.SpawnWarpRadius, ParsekFlight.MaxRelativeSpeed, null).StatusText;
            return "none";
        }
    }
}
