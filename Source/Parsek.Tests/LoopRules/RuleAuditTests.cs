using System;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    [Collection("Sequential")]
    public class RuleAuditTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private LoopWorld world;

        public RuleAuditTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        [Theory]
        [InlineData("mun-landing-recorded", false)]
        [InlineData("station-direct-recorded", false)]
        [InlineData("station-direct-recorded", true)]
        [InlineData("depot-route-recorded", true)]
        [InlineData("duna-direct-landing-recorded", false)]
        [InlineData("minmus-duna-recorded", false)]
        public void Look(string fixture, bool route)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            if (route) f.AsRoute(); else f.Loop();
            Assert.True(f.Refusal == null, f.Refusal);
            output.WriteLine(f.Trip()?.ToString());
            output.WriteLine("line " + string.Join(" ", RuleAudit.ShipLine(f).Select(l => l.ToString())));
            output.WriteLine(RuleAudit.Run(f, 3).Table());
        }

        [Theory]
        [InlineData("depot-route-recorded", true, "50400,50401,66860,66863,66863.9,66864,66866,66868")]
        [InlineData("duna-direct-landing-recorded", false, "28834850,28834855,28834860,28834976")]
        public void Dbg(string fixture, bool route, string lives)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            if (route) f.AsRoute(); else f.Loop();
            foreach (int i in f.Unit.MemberIndices)
            {
                Recording r = f.Committed[i];
                output.WriteLine(i + " " + r.VesselName + " " + r.VesselPersistentId + " " + r.StartUT + ".." + r.EndUT + " win " + f.Unit.MemberStartUT(i, r.StartUT) + ".." + f.Unit.MemberEndUT(i, r.EndUT) + " " + string.Join(" ", r.TrackSections.Select(s => s.referenceFrame + "/" + s.environment + "[" + s.startUT.ToString("F1") + ".." + s.endUT.ToString("F1") + "]" + s.anchorRecordingId)));
            }
            if (!route) { double L0 = 28781317.9, L2 = 68072712.3; foreach (double q in new[] { L0, L2 }) { var pb = new ReplayProbe(f); Vector3d prev = Vector3d.zero;
                foreach (double d in new[] { -100000, -1000, -10, -2, -1, -0.1, 0.1, 1, 10, 1000, 12000, 12251, 12254, 13000, 51000, 51201, 51203, 52000.0 }) foreach (ProbeGhost g in pb.Flight(q + d))
                { Vector3d rel = g.Pos - world.BodyPos("Duna", q + d); output.WriteLine(d + " m" + g.Member + " " + g.Body + " at " + g.ReplayUT.ToString("F2") + " dist " + (rel.magnitude / 47921949).ToString("F4") + " moved " + ((rel - prev).magnitude/1000).ToString("F1") + " km ang " + Vector3d.Angle(rel, prev).ToString("F2") + " " + g.Reason); prev = rel; } } }
            output.WriteLine("hold at " + f.Unit.ArrivalHoldAtUT.ToString("R") + " s " + f.Unit.ArrivalHoldSeconds + " soi exit " + f.Unit.RecordedSoiExitUT.ToString("R"));
            if (!route) foreach (double q in new[] { 28781317.9, 48427015.1, 68072712.3 }) foreach (OrbitSegment o in new ReplayProbe(f).Trajectory(3, q).OrbitSegments.Where(o => Math.Abs(o.startUT - 9128242.1) < 5e4 || Math.Abs(o.endUT - 9128242.1) < 5e4))
                output.WriteLine(q + " seg " + o.bodyName + " " + o.startUT.ToString("R") + ".." + o.endUT.ToString("R") + " a=" + o.semiMajorAxis);
            if (!route) foreach (double q in new[] { 28781317.9, 48427015.1, 68072712.3 }) foreach (double d in new[] { 1.0, 100, 1000, 3000, 6000, 10000, 12000 }) foreach (ProbeGhost g in new ReplayProbe(f).Flight(q + d))
                output.WriteLine((q + d) + " held " + g.ReplayUT.ToString("R") + " below edge by " + (f.Unit.ArrivalHoldAtUT - g.ReplayUT).ToString("R") + " dist " + ((g.Pos - world.BodyPos("Duna", q + d)).magnitude / 47921949).ToString("F4"));
            output.WriteLine("span " + f.Unit.SpanStartUT + ".." + f.Unit.SpanEndUT + " cadence " + f.Unit.CadenceSeconds + " anchor " + f.Unit.PhaseAnchorUT);
            var probe = new ReplayProbe(f);
            foreach (double live in lives.Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)))
                foreach (ProbeGhost g in probe.Flight(live))
                    output.WriteLine(live + " m" + g.Member + " c" + g.Cycle + " at " + g.ReplayUT.ToString("F2") + " " + g.Approach + " " + g.Reason + (g.NextCopy ? " NEXT" : ""));
        }
    }
}
