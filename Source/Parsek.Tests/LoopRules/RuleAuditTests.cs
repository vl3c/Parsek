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
        [InlineData("mun-orbit-recorded", false)]
        [InlineData("minmus-orbit-recorded", false)]
        [InlineData("mun-minmus-recorded", false)]
        [InlineData("mun-duna-recorded", false)]
        [InlineData("minmus-ground-duna-recorded", false)]
        [InlineData("duna-long-park-landing-recorded", false)]
        [InlineData("moho2-landing-stock", false)]
        [InlineData("duna-ike-recorded", false)]
        [InlineData("jool-laythe-recorded", false)]
        [InlineData("jool-tour-recorded", false)]
        [InlineData("laythe-tylo-recorded", false)]
        [InlineData("vall-transfer-recorded", false)]
        [InlineData("kerbin-return-recorded", false)]
        [InlineData("station-phasing-recorded", true)]
        [InlineData("station-stay-recorded", true)]
        [InlineData("station-trio-recorded", true)]
        [InlineData("rover-route-recorded", true)]
        [InlineData("bdock-recorded", true)]
        [InlineData("bdock-redock-transfer-recorded", true)]
        [InlineData("interbody-route-recorded", true)]
        public void Look(string fixture, bool route)
        {
            LoopFlight f = LoopFlight.Fixture(world, fixture);
            if (route) f.AsRoute(); else f.Loop();
            Assert.True(f.Refusal == null, f.Refusal);
            output.WriteLine(f.Trip()?.ToString());
            output.WriteLine("line " + string.Join(" ", RuleAudit.ShipLine(f).Select(l => l.ToString())));
            output.WriteLine(RuleAudit.Run(f, 3).Table());
        }

        [Fact]
        public void Survey()
        {
            string only = Environment.GetEnvironmentVariable("SURVEY");
            foreach (string item in only.Split(','))
                foreach (bool route in new[] { false, true })
                {
                    LoopFlight.ResetProduct();
                    world.Dispose();
                    world = LoopWorld.Stock();
                    string[] at = item.Split('/');
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    try
                    {
                        LoopFlight f = LoopFlight.Fixture(world, at[0], at.Length > 1 && at[1] != "" ? at[1] : null);
                        if (route) f.AsRoute(); else f.Loop();
                        if (at.Length > 2 && route != (at[2] == "R")) continue;
                        if (f.Refusal != null) { output.WriteLine(item + (route ? " ROUTE " : " LOOP ") + "refused: " + f.Refusal); continue; }
                        AuditResult a = RuleAudit.Run(f, 5);
                        output.WriteLine(item + (route ? " ROUTE " : " LOOP ") + Situations.Of(f, a) + " in " + clock.ElapsedMilliseconds + " ms, spacing " + (a.LongestSpacing / Situations.YearSeconds).ToString("F3") + " y " + a.Launches.Count + " launches");
                        if (Environment.GetEnvironmentVariable("SURVEY_TABLE") != null) output.WriteLine(f.Trip() + "\n" + string.Join(" ", RuleAudit.ShipLine(f).Select(l => l.ToString())) + "\n" + a.Table());
                        foreach (RuleBreak b in Situations.Judge(f, a)) output.WriteLine("      " + b);
                    }
                    catch (Exception e) { output.WriteLine(item + (route ? " ROUTE " : " LOOP ") + "THREW " + e.ToString().Substring(0, Math.Min(600, e.ToString().Length))); }
                }
        }

        [Fact]
        public void Dbg()
        {
            LoopFlight f = LoopFlight.Fixture(world, "rover-relay-c-recorded").Loop();
            Recording r = f.Committed[7];
            output.WriteLine(string.Join(" ", r.TrackSections.Select(s => s.referenceFrame + "/" + s.environment + "[" + s.startUT.ToString("F2") + ".." + s.endUT.ToString("F2") + "]" + s.anchorRecordingId)));
            var probe = new ReplayProbe(f);
            foreach (double live in new[] { 599.5, 599.6, 600.6, 601.5, 602, 610.0 })
                foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Cycle == 0))
                {
                    TrajectoryPoint p = r.Points.OrderBy(x => Math.Abs(x.ut - g.ReplayUT)).First();
                    output.WriteLine(live + " m" + g.Member + " at " + g.ReplayUT + " miss " + (g.Pos - world.SurfacePos(g.Body, p.latitude, p.longitude, p.altitude, live)).magnitude + " " + g.Reason + " lat " + p.latitude + " " + p.longitude + " " + p.altitude);
                }
            foreach (Recording x in f.Tree.Recordings.Values) output.WriteLine(x.RecordingId + " " + x.VesselName + " " + x.VesselPersistentId + " " + x.StartUT + ".." + x.EndUT + " live " + world.TryFindStation(x.VesselPersistentId, x.RecordedVesselGuid, out _));
            LoopFlight.ResetProduct(); world.Dispose(); world = LoopWorld.Stock();
            var lines = new System.Collections.Generic.List<string>();
            LoopFlight j = LoopFlight.Fixture(world, "jool-laythe-bop-recorded");
            ParsekLog.TestSinkForTesting = lines.Add; ParsekLog.SuppressLogging = false; ParsekLog.VerboseOverrideForTesting = true;
            j.Loop();
            ParsekLog.TestSinkForTesting = null; ParsekLog.SuppressLogging = true;
            foreach (string l in lines.Where(l => l.Contains("eaim") || l.Contains("ission") || l.Contains("rrival")).Take(60)) output.WriteLine(l.Substring(0, Math.Min(600, l.Length)));
        }
    }
}
