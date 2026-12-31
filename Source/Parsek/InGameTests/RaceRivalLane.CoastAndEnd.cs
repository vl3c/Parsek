using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Parsek.InGameTests
{
    public partial class RaceRivalLane
    {
        private const double CoastPlaceToleranceMeters = 1000.0;
        private const double StageNorthMeters = 500.0;
        private const float EndWaitSeconds = 20f;

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "A rival's flight with a coast that was not recorded, two fifths of a round long: in the middle of it, 10 km ahead of the active vessel in orbit, the rival's ghost and its map icon are on the orbit between the two recorded ends, where the straight line between them runs through the planet")]
        public IEnumerator RivalCoastIsBridged()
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
            double half = 0.2 * orbit.period;
            var sections = new List<TrackSection> { FlownOn(orbit, body, now, now - half), FlownOn(orbit, body, now, now + half + 10.0) };
            List<TrajectoryPoint> points = sections.SelectMany(s => s.frames).ToList();
            Vector3d a = orbit.getPositionAtUT(sections[0].endUT) - body.position, b = orbit.getPositionAtUT(sections[1].startUT) - body.position;
            double line = (0.5 * (a + b)).magnitude - body.Radius;
            if (line > -10.0 * CoastPlaceToleranceMeters)
            {
                InGameAssert.Skip("Needs an orbit so low that the straight line runs through the planet, got "
                    + line.ToString("F0", CultureInfo.InvariantCulture) + " m");
                yield break;
            }
            RivalFlightHeader header = LeftoverHeader("coast", TerminalState.Orbiting, now);
            header.StartUT = sections[0].startUT;
            header.EndUT = sections[1].endUT;
            var flight = new RivalFlight(header);
            InGameAssert.IsTrue(flight.AttachPayload(new RivalFlightPayload
            {
                Points = points, OrbitSegments = new List<OrbitSegment>(), TrackSections = sections, PartEvents = new List<PartEvent>(),
                GhostVisualSnapshot = FlightRecorder.TryBackupSnapshot(active),
            }, CoastBridgePlayback.LiveBodies, out string refused), "The payload, got " + refused);
            InGameAssert.AreEqual(1, flight.OrbitSegments.Count, "The coast has its orbit");
            InGameAssert.IsFalse(flight.IsNotDrawnAt(now), "It is drawn there");

            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-coast-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            try
            {
                ParsekFlight host = ParsekFlight.Instance;
                RaceRuntime race = FlagRace(scratch);
                lane = LaneWith(host, race, flight);
                GhostPlaybackState state = null;
                for (float giveUp = Time.realtimeSinceStartup + EndWaitSeconds; Time.realtimeSinceStartup < giveUp
                    && (state?.ghost == null || !state.ghost.activeInHierarchy || lane.Map.PidOf(flight) == 0u);)
                {
                    ParsekFlightRivalLane.Drive(ref lane, host, race, Planetarium.GetUniversalTime(), null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    lane.Engine.TryGetGhostState(0, out state);
                    yield return null;
                }
                InGameAssert.IsTrue(state?.ghost != null && state.ghost.activeInHierarchy, "Its ghost is shown, verdict " + lane.VerdictOf(0));
                double worst = 0.0, ut = 0.0;
                for (float stop = Time.realtimeSinceStartup + LeftoverWatchSeconds; Time.realtimeSinceStartup < stop;)
                {
                    ut = Planetarium.GetUniversalTime();
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsTrue(state.ghost != null && state.ghost.activeInHierarchy, "Its ghost stays");
                    worst = Math.Max(worst, ((Vector3d)state.ghost.transform.position - orbit.getPositionAtUT(ut)).magnitude);
                    yield return null;
                }
                InGameAssert.IsTrue(worst < CoastPlaceToleranceMeters, "Its ghost is on the orbit, off by "
                    + worst.ToString("F1", CultureInfo.InvariantCulture));
                InGameAssert.IsTrue(GhostMapVessels.TryGetForeignPose(lane.Map.PidOf(flight), ut, out ForeignGhostPose pose), "Its icon has a place");
                double offMap = (pose.BodyRelative + body.position - orbit.getPositionAtUT(ut)).magnitude;
                InGameAssert.IsTrue(offMap < CoastPlaceToleranceMeters, "Its icon is on the orbit, off by "
                    + offMap.ToString("F1", CultureInfo.InvariantCulture) + " " + pose.Kind);
                ParsekLog.Info(LandedTag, string.Format(CultureInfo.InvariantCulture,
                    "RaceRivalLane coast OK: hole={0:F0}s worst={1:F1} offMap={2:F1} line={3:F0}", 2.0 * half, worst, offMap, line));
            }
            finally
            {
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        [InGameTest(Category = "RaceRivalLane", Scene = GameScenes.FLIGHT,
            Description = "Three stages of a rival's flight come down 500 m north of the active vessel: one that another ship takes along two seconds before its crash is gone from then on without an explosion, one under its parachutes ends without one, the last one explodes")]
        public IEnumerator RivalStageEndsQuietly()
        {
            Vessel active = FlightGlobals.ActiveVessel;
            if (active == null || !active.LandedOrSplashed)
            {
                InGameAssert.Skip("Needs a landed or splashed active vessel");
                yield break;
            }
            CelestialBody body = active.mainBody;
            double end = Planetarium.GetUniversalTime() + 6.0;
            double lat = active.latitude + StageNorthMeters / body.Radius * (180.0 / Math.PI);
            double alt = Math.Max(0.0, body.TerrainAltitude(lat, active.longitude)) + active.heightFromTerrain;
            double caught = end - 2.0;
            var flights = new RivalFlight[3];
            for (int i = 0; i < flights.Length; i++)
            {
                RivalFlightHeader header = LeftoverHeader(new[] { "quiet", "loud", "caught" }[i], TerminalState.Destroyed, end + 10.0);
                header.QuietDestroyedEnd = i == 0;
                if (i == 2)
                    header.CaughtUT = caught;
                TrajectoryPoint first = PointOver(active, lat, active.longitude + i * 0.005, alt + 50.0), last = first;
                first.ut = header.StartUT;
                last.ut = header.EndUT;
                last.altitude = alt;
                flights[i] = new RivalFlight(header);
                InGameAssert.IsTrue(flights[i].AttachPayload(new RivalFlightPayload
                {
                    Points = new List<TrajectoryPoint> { first, last }, OrbitSegments = new List<OrbitSegment>(),
                    TrackSections = new List<TrackSection>(), PartEvents = new List<PartEvent>(),
                    GhostVisualSnapshot = FlightRecorder.TryBackupSnapshot(active),
                }, CoastBridgePlayback.LiveBodies, out string refused), "The payload, got " + refused);
            }

            string scratch = Path.Combine(Path.GetTempPath(), "parsek-rival-ends-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(scratch);
            ParsekFlightRivalLane lane = null;
            Action<string> observer = ParsekLog.TestObserverForTesting;
            bool? verbose = ParsekLog.VerboseOverrideForTesting;
            var ends = new List<string>();
            try
            {
                ParsekLog.VerboseOverrideForTesting = true;
                ParsekLog.TestObserverForTesting = line =>
                {
                    observer?.Invoke(line);
                    if ((line.Contains("\"Left quiet\"") || line.Contains("\"Left loud\"") || line.Contains("\"Left caught\""))
                        && (line.Contains("Quiet end for") || line.Contains("End explosion for") || line.Contains("Stock FXMonger.Explode for")
                            || line.Contains("Explosion skipped for")))
                        ends.Add(line);
                };
                ParsekFlight host = ParsekFlight.Instance;
                RaceRuntime race = FlagRace(scratch);
                lane = LaneWith(host, race, flights);
                var shown = new bool[3];
                bool isCaughtShown = false;
                for (float giveUp = Time.realtimeSinceStartup + EndWaitSeconds; Time.realtimeSinceStartup < giveUp
                    && Planetarium.GetUniversalTime() < end + 2.0;)
                {
                    double ut = Planetarium.GetUniversalTime();
                    ParsekFlightRivalLane.Drive(ref lane, host, race, ut, null);
                    InGameAssert.IsFalse(lane.IsStopped, "The lane must not stop");
                    isCaughtShown |= ut >= caught && lane.Engine.TryGetGhostState(2, out GhostPlaybackState late) && late.ghost != null && late.ghost.activeInHierarchy;
                    for (int i = 0; i < shown.Length; i++)
                        shown[i] |= lane.Engine.TryGetGhostState(i, out GhostPlaybackState state) && state.ghost != null && state.ghost.activeInHierarchy;
                    yield return null;
                }
                InGameAssert.IsTrue(shown[0] && shown[1] && shown[2], "All were shown before their end, got " + shown[0] + " " + shown[1] + " " + shown[2]);
                InGameAssert.IsFalse(isCaughtShown, "The one that was taken along is gone from that date on");
                string said = string.Join(" | ", ends.ToArray());
                InGameAssert.IsTrue(ends.Any(l => l.Contains("Left quiet") && l.Contains("Quiet end for"))
                    && !ends.Any(l => l.Contains("Left quiet") && !l.Contains("Quiet end for")), "The one under parachutes ends quietly, got " + said);
                InGameAssert.IsTrue(ends.Any(l => l.Contains("Left loud") && (l.Contains("End explosion for") || l.Contains("Stock FXMonger.Explode for"))),
                    "The other one explodes, got " + said);
                InGameAssert.IsFalse(ends.Any(l => l.Contains("Left caught")), "The one that was taken along has no ending, got " + said);
                ParsekLog.Info(LandedTag, "RaceRivalLane ends OK: lines=" + ends.Count + " caught=gone");
            }
            finally
            {
                ParsekLog.TestObserverForTesting = observer;
                ParsekLog.VerboseOverrideForTesting = verbose;
                lane?.Dispose();
                Directory.Delete(scratch, true);
            }
        }

        private static ParsekFlightRivalLane LaneWith(ParsekFlight host, RaceRuntime race, params RivalFlight[] flights)
        {
            return ParsekFlightRivalLane.ForTesting(host, race,
                RivalStore.ForTesting(flights[0].Header.PlayerId, new StandingLook { DisplayName = "Rival", Look = 2 }, flights));
        }

        /// <summary>The vessel's own orbit, 10 km ahead of it.</summary>
        private static Orbit OrbitAhead(Vessel vessel)
        {
            Orbit own = vessel.orbit;
            return new Orbit(own.inclination, own.eccentricity, own.semiMajorAxis, own.LAN, own.argumentOfPeriapsis,
                own.meanAnomalyAtEpoch + LeftoverAheadMeters / own.semiMajorAxis, own.epoch, vessel.mainBody);
        }

        // Stock turns a place into a longitude with the planet as it stands now.
        private static TrajectoryPoint PointOn(Orbit orbit, CelestialBody body, double now, double ut)
        {
            Vector3d at = orbit.getPositionAtUT(ut);
            return new TrajectoryPoint
            {
                ut = ut, bodyName = body.bodyName, latitude = body.GetLatitude(at),
                longitude = body.GetLongitude(at) + (now - ut) * 360.0 / body.rotationPeriod, altitude = body.GetAltitude(at),
                rotation = Quaternion.identity, velocity = orbit.getOrbitalVelocityAtUT(ut).xzy, recordedGroundClearance = double.NaN,
            };
        }

        private static TrackSection FlownOn(Orbit orbit, CelestialBody body, double now, double endUT)
        {
            return new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute, startUT = endUT - 10.0, endUT = endUT,
                frames = new[] { 10.0, 5.0, 0.0 }.Select(before => PointOn(orbit, body, now, endUT - before)).ToList(),
                bodyFixedFrames = new List<TrajectoryPoint>(), checkpoints = new List<OrbitSegment>(),
                minAltitude = float.NaN, maxAltitude = float.NaN,
            };
        }
    }
}
