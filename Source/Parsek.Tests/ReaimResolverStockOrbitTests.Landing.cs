using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    // A looped direct landing whose window turns its way in to the ground (LandingAim), on the real window
    // build, the unit's own clock and stock orbits.
    public partial class ReaimResolverStockOrbitTests
    {
        private const long LastLandingWindow = 20;

        // The recorded flight with a landing appended, its planets with their real sizes (the cost of a path
        // reads them).
        private Subject LoadLanding(string fixture, int parkRevs, out DescentTriggerDirectPathHazardTests.Shape shape)
        {
            shape = DescentTriggerDirectPathHazardTests.Build(fixture, parkRevs, DescentTriggerDirectPathHazardTests.Ending.Landing);
            Subject s = Load(shape.U);
            var info = new OrbitArrivalTurnFixtureTests.RotatingStockBodies();
            s.Launch.Radius = info.Radius(s.Plan.LaunchBody);
            s.Target.Radius = info.Radius(s.Plan.TargetBody);
            ReaimPlaybackResolver.Shared.ResetForTesting();
            return s;
        }

        /// <summary>
        /// Windows 0 to 20 of each direct landing. Moho's every window and any window dearer than the limit
        /// waits for nothing: the clock runs through the edge of the planet's sphere, the way in is turned so
        /// that the touchdown meets its recorded ground, and the path round the Sun ends where the way in
        /// begins or, where it would have to pass through the planet for that, on the edge. It never comes
        /// closer to the planet than the edge. Every other window waits at the edge as before.
        /// </summary>
        [Theory]
        [InlineData("moho-orbit-recorded", 9, 12, 0)]
        [InlineData("dres-orbit-recorded", 1, 1, 19)]
        [InlineData("eve-orbit-recorded", 0, 0, 21)]
        [InlineData("eeloo-orbit-recorded", 0, 0, 21)]
        [InlineData("duna-direct-recorded", 0, 0, 21)]
        public void DirectLanding_TurnsItsWayInToTheGround(string fixture, int aimed, int jumps, int waits)
        {
            Subject s = LoadLanding(fixture, 3, out DescentTriggerDirectPathHazardTests.Shape shape);
            ReaimMissionPlan p = s.Plan;
            GhostPlaybackLogic.LoopUnit unit = s.Unit.Unit;
            Assert.True(p.LandingTurnEligible, p.LandingTurnDecline);
            Assert.Equal(unit.ArrivalHoldSeconds, p.LandingHold.FirstHoldSeconds);
            Assert.Equal(unit.CadenceSeconds, p.LandingHold.CadenceSeconds);
            Assert.Equal(unit.ArrivalAlignPeriodSeconds, p.LandingHold.TargetDaySeconds);

            double day = shape.AlignPeriod;
            double entryRadius = Read(p.ArrivalLeg, s.Target, p.RecordedArrivalUT, out _).magnitude;
            var ways = new Dictionary<string, int>();
            var lines = new List<string>();
            for (long w = 0; w <= LastLandingWindow; w++)
            {
                string at = fixture + " w" + w;
                List<OrbitSegment> segs = Build(s, w, null, lines);
                string line = lines.Single(l => l.Contains("landing place:"));
                output.WriteLine(line + " | " + lines.Single(l => l.Contains("transfer plane:")).Split(new[] { "legs=" }, StringSplitOptions.None)[1]);
                string way = Token(lines, "landing place:", "way");
                ways[way] = ways.TryGetValue(way, out int n) ? n + 1 : 1;
                double psi = unit.ArrivalTurnSource.TurnDegrees(w);
                Assert.Equal(double.Parse(Token(lines, "landing place:", "psi"), IC), psi, 3);

                // The clock: what waits at the edge, and the planet under the touchdown.
                double before = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, w, p.RecordedArrivalUT - 1.0, at);
                double after = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, w, p.RecordedArrivalUT + 1.0, at);
                double wait = after - before - 2.0;
                Assert.Equal(double.Parse(Token(lines, "landing place:", "wait"), IC), wait, 1);
                double landed = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, w, shape.TouchdownUT, at) - shape.TouchdownUT;
                double off = DescentTriggerDirectPathHazardTests.WrapHalf(landed - psi / 360.0 * day, day);
                Assert.True(Math.Abs(off) < 1e-3, at + ": the ground stands " + off.ToString("R", IC) + " s off the way in");

                // The path: on the edge, and never inside it before.
                OrbitSegment last = segs.Last(x => x.bodyName == "Sun");
                OrbitSegment arrival = segs.First(x => x.bodyName == p.TargetBody && x.startUT >= p.RecordedArrivalUT - 1.0);
                double toLive = s.Unit.Schedule.DepartureUTForWindow(w) - p.RecordedDepartureUT;
                Vector3d AtTarget(double ut) => Read(last, sun, ut, out _) - s.Target.orbit.getRelativePositionAtUT(ut + toLive).xzy;
                Vector3d end = AtTarget(p.RecordedArrivalUT);
                Vector3d start = Read(arrival, s.Target, p.RecordedArrivalUT, out _);
                Assert.InRange(end.magnitude / entryRadius, 1.0 - 1e-4, 1.0 + 1e-4);
                for (double ut = p.RecordedArrivalUT - 400000.0; ut < p.RecordedArrivalUT; ut += 2000.0)
                    Assert.True(AtTarget(ut).magnitude > entryRadius * (1.0 - 1e-4), at + ": inside the edge at " + (ut - p.RecordedArrivalUT));
                if (way == "edge-wait" || way == "turned-way-in")
                    Assert.True((end - start).magnitude < 100.0, at + ": gap " + (end - start).magnitude.ToString("R", IC));
                if (way != "edge-wait")
                    Assert.True(Math.Abs(wait) < 1e-3, at + ": waits " + wait.ToString("R", IC));
            }
            string tally = string.Join(" ", ways.OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value));
            output.WriteLine(tally);
            int Of(string k) => ways.TryGetValue(k, out int n) ? n : 0;
            Assert.True(aimed == Of("turned-way-in") && jumps == Of("turned-way-in-edge-jump") && waits == Of("edge-wait"), tally);
        }
    }
}
