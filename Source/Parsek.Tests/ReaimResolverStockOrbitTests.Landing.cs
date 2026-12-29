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
        /// Windows 0 to 20 of each direct landing. The path round the Sun arrives when the landing place has
        /// come round: the loop time stands for the hold on the Sun leg's last second while the ship flies that
        /// leg on, and it is on the edge, where its way in begins, as the hold ends. Moho's every window and any
        /// window dearer than the limit turns its way in so that the touchdown meets its recorded ground with
        /// no hold, and the path ends where the way in begins or, where it would have to pass through the
        /// planet for that, on the edge. It never comes closer to the planet than the edge.
        /// </summary>
        [Theory]
        [InlineData("moho-orbit-recorded", 9, 12, 0, 0)]
        [InlineData("dres-orbit-recorded", 0, 0, 21, 0)]
        [InlineData("eve-orbit-recorded", 0, 0, 21, 0)]
        [InlineData("eeloo-orbit-recorded", 0, 0, 21, 0)]
        [InlineData("duna-direct-recorded", 0, 0, 21, 0)]
        // The path that would arrive later is refused as too steep: the way in is turned, it does not wait.
        [InlineData("eve-orbit-recorded", 0, 1, 0, 0, 45, 45)]
        // With its laps round Eve left out (a level orbit) this one needs no jump at the edge.
        [InlineData("eve-orbit-recorded", 1, 0, 0, 0, 272, 272)]
        public void DirectLanding_MeetsItsGroundWithoutAWait(string fixture, int aimed, int jumps, int later, int waits, long from = 0, long to = 20)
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
            for (long w = from; w <= to; w++)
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
                double stood = after - before - 2.0;
                double flown = unit.ArrivalTurnSource.ArrivesLaterSeconds(w);
                Assert.Equal(way == "arrives-later", flown > 0.0);
                double wait = stood - flown;
                Assert.Equal(double.Parse(Token(lines, "landing place:", "wait"), IC), wait, 1);
                double landed = DescentTriggerDirectPathHazardTests.ClockLiveAt(unit, w, shape.TouchdownUT, at) - shape.TouchdownUT;
                double off = DescentTriggerDirectPathHazardTests.WrapHalf(landed - psi / 360.0 * day, day);
                Assert.True(Math.Abs(off) < 1e-3, at + ": the ground stands " + off.ToString("R", IC) + " s off the way in");

                // The path: on the edge, and never inside it before.
                OrbitSegment last = segs.Last(x => x.bodyName == "Sun");
                OrbitSegment arrival = segs.First(x => x.bodyName == p.TargetBody && x.startUT >= p.RecordedArrivalUT - 1.0);
                double toLive = s.Unit.Schedule.DepartureUTForWindow(w) - p.RecordedDepartureUT;
                Vector3d AtTarget(double ut) => Read(last, sun, ut, out _) - s.Target.orbit.getRelativePositionAtUT(ut + toLive).xzy;
                Vector3d end = AtTarget(p.RecordedArrivalUT + flown);
                Vector3d start = Read(arrival, s.Target, p.RecordedArrivalUT, out _);
                Assert.InRange(end.magnitude / entryRadius, 1.0 - 1e-4, 1.0 + 1e-4);
                for (double ut = p.RecordedArrivalUT - 400000.0; ut < p.RecordedArrivalUT + flown; ut += 2000.0)
                    Assert.True(AtTarget(ut).magnitude > entryRadius * (1.0 - 1e-4), at + ": inside the edge at " + (ut - p.RecordedArrivalUT));
                // What every drawing reads: the ship goes on round the Sun while the loop time stands.
                double entry = before + 1.0;
                for (double live = entry - 100.0; live < entry + flown - 1e-3; live += Math.Max(50.0, flown / 40.0))
                {
                    GhostPlaybackLogic.SpanLoopFrame f = GhostPlaybackLogic.ComputeUnitLoopFrame(unit, live);
                    double lead = GhostPlaybackLogic.ComputeUnitCoastLeadSeconds(unit, live, f.LoopUT);
                    Assert.True(f.LoopUT < p.RecordedArrivalUT, at);
                    Assert.InRange(f.LoopUT + lead - (p.RecordedArrivalUT + live - entry), -0.01, 0.01);
                }
                if (way != "turned-way-in-edge-jump" && way != "turned-way-in-centre-leg")
                    Assert.True((end - start).magnitude < 100.0, at + ": gap " + (end - start).magnitude.ToString("R", IC));
                Assert.True(Math.Abs(wait) < 1e-3, at + ": waits " + wait.ToString("R", IC));
            }
            string tally = string.Join(" ", ways.OrderBy(x => x.Key).Select(x => x.Key + "=" + x.Value));
            output.WriteLine(tally);
            int Of(string k) => ways.TryGetValue(k, out int n) ? n : 0;
            Assert.True(aimed == Of("turned-way-in") && jumps == Of("turned-way-in-edge-jump") && later == Of("arrives-later") && waits == Of("edge-wait"), tally);
        }
    }
}
