using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.LoopRules;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    // The wait before a landing at the end of an orbit, and the recording that goes on a moment later.
    public partial class LandingAfterLapsTests
    {
        // The last orbit flown on over the ground, as the recorder writes it.
        private static TrajectoryPoint OnTheLastOrbit(LoopWorld world, OrbitSegment orbit, double ut)
        {
            world.StandAt(ut, "Kerbin");
            CelestialBody body = world["Kerbin"];
            Vector3d at = world.OrbitPos(orbit, ut).xzy + body.position;
            return new TrajectoryPoint
            {
                ut = ut, bodyName = "Kerbin", rotation = Quaternion.identity,
                latitude = body.GetLatitude(at), longitude = body.GetLongitude(at), altitude = (at - body.position).magnitude - body.Radius,
            };
        }

        private static TrackSection OnRails(OrbitSegment orbit) => new TrackSection
        {
            startUT = orbit.startUT, endUT = orbit.endUT, environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.OrbitalCheckpoint,
            source = TrackSectionSource.Checkpoint, checkpoints = new List<OrbitSegment> { orbit }, frames = new List<TrajectoryPoint>(),
        };

        private static List<ShortHoleAfterAWaitTests.Seen> Landings(double hole, out int waited)
        {
            var seen = new List<ShortHoleAfterAWaitTests.Seen>();
            waited = 0;
            LoopFlight.ResetProduct();
            using (LoopWorld world = LoopWorld.Stock())
            {
                Recording ship = Ship();
                OrbitSegment last = ship.OrbitSegments[1];
                List<TrajectoryPoint> down = new[] { hole, 2.0, 4.0, 6.0, 8.0, 10.0 }.Select(s => OnTheLastOrbit(world, last, LastEnd + s)).ToList();
                TrackSection samples = Section(SegmentEnvironment.ExoPropulsive, LastEnd + hole, LastEnd + 10.0);
                samples.frames = down;
                ship.TrackSections.InsertRange(1, new[] { OnRails(ship.OrbitSegments[0]), OnRails(last), samples });
                ship.Points = ship.TrackSections.SelectMany(s => s.frames).ToList();
                var committed = new List<Recording> { ship };
                ConstraintExtraction x = Extraction();
                MissionRelaunchSchedule schedule = Schedule(x, Keep(committed, Run(), x));
                Assert.NotNull(schedule.Landing);
                Assert.Null(schedule.PathTurn);
                var probe = new ReplayProbe(world, Set(schedule, 1, schedule.FirstLaunchUT), committed);
                for (long k = 0; k < 8; k++)
                {
                    schedule.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                    double wait = schedule.Landing.WaitSeconds(t.KeptRevs - 4);
                    if (!(wait > 10.0))
                        continue;
                    waited++;
                    ShortHoleAfterAWaitTests.Look(world, probe, 0, LiveAtEnd(schedule, k, LastEnd), wait, false, seen);
                }
            }
            LoopFlight.ResetProduct();
            return seen;
        }

        // catches: the ghost thrown back for the moment after the wait onto the orbit as it was before it, not turned with the
        // ground the way down is flown over.
        [Fact]
        public void AMomentLeftOutAfterTheWait_IsFlownOverTheGroundOfTheWayDown()
        {
            List<ShortHoleAfterAWaitTests.Seen> whole = Landings(0.0, out int waited), cut = Landings(ShortHoleAfterAWaitTests.Hole, out _);
            Assert.True(waited > 0, "no launch waits before its landing");
            ShortHoleAfterAWaitTests.AssertSame(output, "landing wait", whole, cut, 4.0);
        }
    }
}
