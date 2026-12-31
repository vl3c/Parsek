using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        private const double LeftoverAheadMeters = 10000.0;
        private const double LeftoverNorthMeters = 2000.0;
        private const double LeftoverPlaceToleranceMeters = 50.0;
        private const float LeftoverWatchSeconds = 3f;
        private const double LeftoverHitAfterSeconds = 120.0;

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "The ship a rival's flight left in orbit, 10 km ahead of the active vessel on the active vessel's own orbit: the flight ended ten seconds ago; its ghost and its map vessel, with the icon of the type its owner gave it, move along that orbit as stock's own orbit math has it, and both are still there one and two rounds later, when all but its root part was broken off it")]
        public IEnumerator LeftoverStaysInOrbit()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || active.situation != Vessel.Situations.ORBITING)
            {
                InGameAssert.Skip("Needs an active vessel in orbit: a ghost has a mesh only within 50 km");
                yield break;
            }
            CelestialBody body = active.mainBody;
            double now = Planetarium.GetUniversalTime();
            Orbit orbit = OrbitAhead(active);

            RivalFlightHeader header = LeftoverHeader("orbit", TerminalState.Orbiting, now);
            header.TerminalOrbitBody = body.bodyName;
            header.TerminalOrbitSemiMajorAxis = orbit.semiMajorAxis;
            header.TerminalOrbitEccentricity = orbit.eccentricity;
            header.TerminalOrbitInclination = orbit.inclination;
            header.TerminalOrbitLAN = orbit.LAN;
            header.TerminalOrbitArgumentOfPeriapsis = orbit.argumentOfPeriapsis;
            header.TerminalOrbitMeanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch;
            header.TerminalOrbitEpoch = orbit.epoch;
            yield return CheckLeftover(header, PointOn(orbit, body, now, header.EndUT), VesselType.Station, null, new[] { orbit.period, 2.0 * orbit.period },
                ut => orbit.getPositionAtUT(ut), body);
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "The lander a rival's flight left on the ground 2 km north of the active vessel: the flight ended ten seconds ago; its ghost and its map vessel, with the icon of the type its owner gave it, stand at the place where it landed; a ship of several parts has only its root left once another ship broke off the rest, and both are gone at the date the rival's own game gives")]
        public IEnumerator LeftoverStandsOnSurface()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !active.LandedOrSplashed)
            {
                InGameAssert.Skip("Needs a landed or splashed active vessel");
                yield break;
            }
            CelestialBody body = active.mainBody;
            double now = Planetarium.GetUniversalTime();
            double lat = active.latitude + LeftoverNorthMeters / body.Radius * (180.0 / Math.PI);
            double lon = active.longitude;
            double alt = Math.Max(0.0, body.TerrainAltitude(lat, lon)) + active.heightFromTerrain;
            if (SiteTable.IsInLaunchArea(body.bodyName, lat, lon))
            {
                InGameAssert.Skip("2 km north of the active vessel is a launch area");
                yield break;
            }
            RivalFlightHeader header = LeftoverHeader("ground", TerminalState.Landed, now);
            header.TerminalPosition = new SurfacePosition
            {
                body = body.bodyName, latitude = lat, longitude = lon, altitude = alt, rotation = active.srfRelRotation,
                rotationRecorded = true, situation = SurfaceSituation.Landed,
            };
            yield return CheckLeftover(header, PointOver(active, lat, lon, alt), VesselType.Lander, now + 600.0, new[] { 500.0, 700.0 },
                ut => body.GetWorldSurfacePosition(lat, lon, alt), body);
        }

        private static RivalFlightHeader LeftoverHeader(string id, TerminalState end, double now)
        {
            return new RivalFlightHeader
            {
                PlayerId = "rival-lane-test", RecordingId = "leftover-" + id, TreeId = "leftover-" + id, VesselName = "Left " + id,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion, StartUT = now - 20.0, EndUT = now - 10.0,
                Playable = true, TerminalStateValue = end,
            };
        }

        private static TrajectoryPoint PointOver(Vessel vessel, double lat, double lon, double alt)
        {
            return new TrajectoryPoint
            {
                bodyName = vessel.mainBody.bodyName, latitude = lat, longitude = lon, altitude = alt, rotation = vessel.srfRelRotation,
                recordedGroundClearance = double.NaN,
            };
        }

        private static List<uint> AllButTheRoot(ConfigNode craft)
        {
            var ids = new List<uint>();
            ConfigNode[] parts = craft.GetNodes("PART");
            for (int i = 0; i < parts.Length; i++)
                if (i.ToString(CultureInfo.InvariantCulture) != craft.GetValue("root") && uint.TryParse(parts[i].GetValue("persistentId"), out uint id))
                    ids.Add(id);
            return ids;
        }

        private static int DrawnOf(GameObject ghost, List<uint> parts)
        {
            return parts.FindAll(id => GhostVisualBuilder.FindGhostPartTransform(ghost, id)?.gameObject.activeSelf == true).Count;
        }

        private static IEnumerator CheckLeftover(RivalFlightHeader header, TrajectoryPoint last, VesselType type, double? until,
            double[] laterBy, Func<double, Vector3d> place, CelestialBody body)
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-left-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            try
            {
                ConfigNode craft = FlightRecorder.TryBackupSnapshot(FlightGlobals.ActiveVessel);
                List<uint> broken = AllButTheRoot(craft);
                var row = new StandingLeftover
                {
                    RecordingId = header.RecordingId, FromUT = header.EndUT, UntilUT = until, TypeName = type.ToString(),
                    Lost = new List<StandingLoss> { new StandingLoss { UT = Planetarium.GetUniversalTime() + LeftoverHitAfterSeconds, Parts = broken } },
                };
                InGameAssert.IsTrue(RivalLeftover.TryAdd(ref header, row, CoastBridgePlayback.LiveBodies, out string dropped),
                    "The flight leaves something, got " + dropped);
                var flight = new RivalFlight(header);
                TrajectoryPoint first = last;
                first.ut = header.StartUT;
                last.ut = header.EndUT;
                var payload = new RivalFlightPayload
                {
                    Points = new List<TrajectoryPoint> { first, last }, OrbitSegments = new List<OrbitSegment>(),
                    TrackSections = new List<TrackSection>(), PartEvents = new List<PartEvent>(),
                    GhostVisualSnapshot = craft,
                };

                // The map and the range know the place before a file is open.
                double ut = Planetarium.GetUniversalTime();
                Vector3d player = FlightGlobals.ActiveVessel.GetWorldPos3D();
                double away = RivalMapPresence.LeftoverDistance(flight, ut, player);
                InGameAssert.IsTrue(Math.Abs(away - (place(ut) - player).magnitude) < LeftoverPlaceToleranceMeters,
                    "Its distance with no file open, got " + away.ToString("F0", CultureInfo.InvariantCulture));
                InGameAssert.IsTrue(flight.AttachPayload(payload, CoastBridgePlayback.LiveBodies, out string refused), "The payload, got " + refused);

                var link = new RaceLink(1, RaceIds.NewRaceId(), RaceIds.NewPlayerId(), 0, "", "", "", "", false, "SANDBOX", "", new string[0]);
                RaceRuntime race = RaceSession.Open(link, new RaceFolder(scratch)).Runtime;
                ParsekFlight host = ParsekFlight.Instance;
                var look = new StandingLook { DisplayName = "Rival", Look = 2 };
                lane = ParsekFlightRivalLane.ForTesting(host, race, RivalStore.ForTesting(header.PlayerId, look, new[] { flight }));

                GhostPlaybackState state = null;
                double giveUp = Time.realtimeSinceStartup + 20.0;
                // The engine hides a new ghost for its first frames.
                while ((state?.ghost == null || !state.ghost.activeInHierarchy || lane.Map.PidOf(flight) == 0u) && Time.realtimeSinceStartup < giveUp)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, Planetarium.GetUniversalTime(), null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    lane.Engine.TryGetGhostState(0, out state);
                    yield return null;
                }
                InGameAssert.IsTrue(state?.ghost != null, "It has a ghost, verdict " + lane.VerdictOf(0));
                InGameAssert.IsTrue(state.ghost.activeInHierarchy, "Its ghost is shown");
                int whole = DrawnOf(state.ghost, broken);
                if (broken.Count == 0)
                    ParsekLog.Info(LandedTag, "RaceRivalLane leftover: the active vessel has one part, so none can break off");
                else
                    InGameAssert.IsTrue(whole > 0, "Before the hit its parts are drawn");
                uint pid = lane.Map.PidOf(flight);
                InGameAssert.IsTrue(FlightGlobals.FindVessel(pid, out Vessel icon), "It is on the map");
                InGameAssert.AreEqual(type, icon.vesselType, "Its icon");

                double begin = Planetarium.GetUniversalTime();
                Vector3d begun = place(begin) - body.position;
                double worst = 0.0;
                float stop = Time.realtimeSinceStartup + LeftoverWatchSeconds;
                while (Time.realtimeSinceStartup < stop)
                {
                    ut = Planetarium.GetUniversalTime();
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsTrue(state.ghost != null && state.ghost.activeInHierarchy, "Its ghost stays");
                    worst = Math.Max(worst, ((Vector3d)state.ghost.transform.position - place(ut)).magnitude);
                    yield return null;
                }
                double went = (place(ut) - body.position - begun).magnitude;
                InGameAssert.IsTrue(worst < LeftoverPlaceToleranceMeters, "Its ghost is at its place, off by "
                    + worst.ToString("F1", CultureInfo.InvariantCulture));
                InGameAssert.IsTrue(GhostMapVessels.TryGetForeignPose(pid, ut, out ForeignGhostPose pose)
                    && (pose.Kind == GhostIconPoseKind.Recorded || pose.Kind == GhostIconPoseKind.Tail), "Its icon has a place, got " + pose.Kind);
                double offMap = (pose.BodyRelative + body.position - place(ut)).magnitude;
                InGameAssert.IsTrue(offMap < LeftoverPlaceToleranceMeters, "Its icon is at its place, off by "
                    + offMap.ToString("F1", CultureInfo.InvariantCulture));

                foreach (double after in laterBy)
                {
                    double later = begin + after;
                    bool stands = !until.HasValue || later <= until.Value;
                    // The map looks every quarter of a second.
                    for (float end = Time.realtimeSinceStartup + 0.6f; Time.realtimeSinceStartup < end;)
                    {
                        ParsekFlightRivalLane.Drive(ref lane, host, race, later, null);
                        yield return null;
                    }
                    InGameAssert.AreEqual(stands, lane.Map.PidOf(flight) != 0u, "On the map at +" + after);
                    InGameAssert.AreEqual(stands, lane.Engine.TryGetGhostState(0, out state), "As a ghost at +" + after);
                    if (!stands)
                        continue;
                    InGameAssert.IsTrue(state.ghost != null && state.ghost.activeInHierarchy, "Its ghost is shown at +" + after);
                    InGameAssert.AreEqual(0, DrawnOf(state.ghost, broken), "Parts still drawn after they broke off, at +" + after);
                }

                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane leftover OK: rec={0} type={1} worst={2:F1} offMap={3:F1} went={4:F0} away={5:F0} brokenOff={6}",
                    header.RecordingId, icon != null ? icon.vesselType : type, worst, offMap, went, away, whole));
            }
            finally
            {
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }
    }
}
