using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    [Collection("Sequential")]
    public class PushedStationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private LoopWorld world;

        public PushedStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        // Every station the flight meets is pushed once its recordings are over.
        private LoopFlight Pushed(string name, bool route, double metersPerSecond, bool across)
        {
            LoopFlight f = ForgedFlights.Play(world, name, route);
            Assert.True(f.Refusal == null, f.Refusal);
            foreach (uint pid in world.StationPids.ToList())
            {
                if (world.StationOnSurface(pid))
                    continue;
                OrbitSegment o = world.StationOrbit(pid);
                double most = Math.Min(metersPerSecond, metersPerSecond / 5.0 * 0.05 * Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis));
                world.BurnStation(pid, f.NowUT, across ? 0.0 : most, 0.0, across ? most : 0.0);
            }
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            return f;
        }

        // The whole rule for the player: it goes on, docks with the real station and leaves from it, and nothing jumps.
        [Theory]
        [InlineData("kerbin-station-ground-station", false)]
        [InlineData("kerbin-three-stations", true)]
        [InlineData("mun-station-ground-station", false)]
        [InlineData("mun-station-ground-station", true)]
        [InlineData("kerbin-ground-ike-station", false)]
        [InlineData("kerbin-ground-ike-station", true)]
        [InlineData("kerbin-ground-duna-station-base", true)]
        [InlineData("kerbin-duna-station-and-back", false)]
        public void APushOf5MetersPerSecond_StopsNothingAndIsFollowed(string name, bool route)
        {
            LoopFlight f = Pushed(name, route, 5.0, across: false);
            Assert.False(route && RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _), name);
            AuditResult a = RuleAudit.Run(f, 2);
            output.WriteLine(a.Table());
            Assert.Equal(2, a.Launches.Count);
            Assert.InRange(a.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(a.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APushSideways_IsFollowedToo(bool route)
        {
            LoopFlight f = Pushed("mun-station-ground-station", route, 5.0, across: true);
            AuditResult a = RuleAudit.Run(f, 2);
            Assert.Equal(2, a.Launches.Count);
            Assert.InRange(a.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(a.WorstJump, 0.0, 5.0);
        }

        [Fact]
        public void APushOfTwiceThat_HoldsARoute()
        {
            LoopFlight f = Pushed("mun-station-ground-station", true, 10.0, across: false);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
        }

        [Fact]
        public void Scan()
        {
            string of = Environment.GetEnvironmentVariable("PUSH_SCAN");
            if (string.IsNullOrEmpty(of))
                return;
            double size = double.Parse(Environment.GetEnvironmentVariable("PUSH_MS") ?? "5", IC);
            using (var w = new StreamWriter(Environment.GetEnvironmentVariable("PUSH_OUT")) { AutoFlush = true })
                foreach (string name in of.Split(','))
                    foreach (bool route in new[] { false, true })
                        foreach (string kind in (Environment.GetEnvironmentVariable("PUSH_KINDS") ?? "none,ahead,back,out,across").Split(','))
                        {
                            LoopFlight.ResetProduct();
                            world.Dispose();
                            world = LoopWorld.Stock();
                            try
                            {
                                LoopFlight f = ForgedFlights.Play(world, name, route);
                                if (f.Refusal != null) { w.WriteLine(name + " route=" + route + " REFUSED " + f.Refusal); break; }
                                foreach (uint pid in world.StationPids.ToList())
                                {
                                    if (world.StationOnSurface(pid)) continue;
                                    OrbitSegment o = world.StationOrbit(pid);
                                    double v = Math.Sqrt(world[o.bodyName].gravParameter / o.semiMajorAxis), dv = size * Math.Min(1.0, 0.01 * v);
                                    if (kind != "none")
                                        world.BurnStation(pid, f.NowUT, kind == "ahead" ? dv : kind == "back" ? -dv : 0.0, kind == "out" ? dv : 0.0, kind == "across" ? dv : 0.0);
                                }
                                LoopFlight.ForgetBuilds();
                                f.Rebuild();
                                string held = route && RouteStationOrbitGate.TryGetHold(f.Route, out string why, out _, out _) ? "HELD " + why : "";
                                if (Environment.GetEnvironmentVariable("PUSH_LOG") != null)
                                    ParsekLog.TestSinkForTesting = l => w.WriteLine("    # " + l);
                                if (Environment.GetEnvironmentVariable("PUSH_LOG") != null) { ParsekLog.VerboseOverrideForTesting = true; LoopFlight.ForgetBuilds(); f.Rebuild(); }
                                AuditResult a = f.Refusal != null ? null : RuleAudit.Run(f, 4);
                                w.WriteLine(string.Format(IC, "{0} {1} {2}: {3}{4} n={5} dock={6:F1} undock={7:F1} jump={8:F1} spacing={9:F0} lad={10}" + (Environment.GetEnvironmentVariable("PUSH_LOG") != null ? "\n" + a?.Table() : ""), name, route ? "route" : "loop", kind, held, f.Refusal,
                                    a?.Launches.Count, a?.Worst(LoopEventKind.Dock), a?.Worst(LoopEventKind.Undock), a?.WorstJump, a?.LongestSpacing, f.Unit.RelaunchSchedule?.LadderGrid?.GetType().Name));
                            }
                            catch (Exception e) { w.WriteLine(name + " " + route + " " + kind + " THROWS " + e.Message.Split('\n')[0]); }
                        }
        }
    }
}
