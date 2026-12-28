using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    // A looped flight whose station its owner has moved or lost: his game goes on with the recorded ghosts
    // (docs/dev/route-and-loop-rules.md, "Station moved or gone"), and so does a friend's.
    public partial class LaunchListTests
    {
        [Theory]
        [InlineData("bdock-recorded", true)]
        [InlineData("bdock-second-dock-recorded", true)]
        [InlineData("bdock-relative-recorded", true)]
        [InlineData("depot-route-recorded", true)]
        [InlineData("minmus-station-recorded", true)]
        [InlineData("station-direct-recorded", true)]
        [InlineData("station-phasing-recorded", true)]
        [InlineData("bdock-origin-redock-recorded", true)]
        [InlineData("bdock-redock-transfer-recorded", true)]
        [InlineData("bdock-station-flown-recorded", true)]
        [InlineData("station-stay-recorded", true)]
        [InlineData("station-trio-recorded", true)]
        [InlineData("duna-station-ike-recorded", true)]
        [InlineData("duna-station-landing-recorded", true)]
        [InlineData("duna-two-stations-recorded", true)]
        [InlineData("ike-station-recorded", true)]
        [InlineData("bdock-recorded", false)]
        [InlineData("station-direct-recorded", false)]
        [InlineData("station-trio-recorded", false)]
        [InlineData("duna-two-stations-recorded", false)]
        public void WithItsStationMovedOrGone_AFriendSeesTheLoopGoOn_AsItsOwnerDoes(string fixture, bool gone)
        {
            Drawn drawn = FlyBeside(fixture, null, () =>
            {
                withoutStations = true;
                foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                {
                    if (gone)
                        world.RemoveStation(pid);
                    else
                        world.DriftStation(pid, 60.0);
                }
            });
            foreach (string line in log.Where(l => l.Contains("reason=")).Distinct().Take(5))
                output.WriteLine(line);
            Assert.True(rows[0].LoopWays.Count > 0 || rows[0].Ships.Count > 0, "not told");
            Assert.True(drawn.Worst <= Within(fixture) && drawn.WorstOnMap <= WithinOnMap(fixture), drawn.Worst + " m: " + drawn.Where);
            output.WriteLine("the own game off its own samples by " + drawn.WorstSlip + " m");
            Assert.True(drawn.Places >= DrawnLaunches * DrawnDates / 2, "only " + drawn.Places + " places compared");
        }

        private bool withoutStations;

        // Over to a station that is 60 degrees away the own ship slides a whole radius in 20 s, at up to 45 km/s. A friend
        // draws it on straight lines between places half a second or more apart, which leave that curve by 0.03% of the way.
        private double WhileItSlides(GhostPlaybackLogic.LoopUnit unit, int i, in ProbeGhost own, double ut)
        {
            LoopStationApproachPlan plan = unit.StationApproachOf(i);
            return plan != null && own.ReplayUT >= plan.MeetingUT && own.ReplayUT <= plan.HandOverEndUT + 1.0
                ? 0.0005 * (own.Pos - world.BodyPos(own.Body, ut)).magnitude : 0.0;
        }

        // Beside a station that is drawn from its recording the own game places a ship by its offset to that recording, and
        // where this one holds no attitude or ends too early the ship is off its own samples over the ground (todo
        // GHOST-LANDER-OFF-ITS-PLACE-BESIDE-A-COASTING-MOTHERSHIP). The friend draws those samples. Between two that
        // are far apart a path can differ by what a ship falls in that time.
        private double OwnSlip(ReplayProbe probe, int i, Recording rec, double recordedUT, double ut, string body, Drawn drawn)
        {
            int s = TrajectoryMath.FindTrackSectionForUT(rec.TrackSections, recordedUT);
            if (s < 0 || rec.TrackSections[s].referenceFrame != ReferenceFrame.Relative)
                return 0.0;
            List<TrajectoryPoint> samples = rec.TrackSections.Where(x => x.referenceFrame == ReferenceFrame.Relative && x.bodyFixedFrames != null)
                .SelectMany(x => x.bodyFixedFrames).OrderBy(p => p.ut).ToList();
            int next = samples.FindIndex(p => p.ut > recordedUT);
            if (next < 0)
                next = samples.Count - 1;
            if (next < 1 || !probe.Recorded(i, recordedUT, out ProbeGhost was) || !was.Placed)
                return 0.0;
            TrajectoryPoint a = samples[next - 1], b = samples[next];
            Vector3d from = world[body].GetWorldSurfacePosition(a.latitude, a.longitude, a.altitude), to = world[body].GetWorldSurfacePosition(b.latitude, b.longitude, b.altitude);
            double seconds = b.ut - a.ut, slip = ((from + (to - from) * ((recordedUT - a.ut) / seconds)).xzy + world.BodyPos(body, recordedUT) - was.Pos).magnitude;
            world.StandAt(ut, body);
            if (seconds > 1.0)
                slip += 9.81 * seconds * seconds / 8.0;
            drawn.WorstSlip = Math.Max(drawn.WorstSlip, slip);
            return slip;
        }
    }
}
