using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The recorded flight from Minmus's ground to Duna (B49G, `minmus-ground-duna-recorded`) looped by
    /// the real unit builder, clock and window resolver on stock orbit objects, windows 0 to 10
    /// (plan-reaim-moon-launch.md sections 11 and 12): pad and climb over the ground they were flown
    /// over, the wait on the recorded parking orbit, the burns on the orbits either side of them, and the
    /// gaps where the ship passes from one body to the next.
    /// </summary>
    [Collection("Sequential")]
    public class MoonGroundLoopFixtureTests : IDisposable
    {
        internal const string Fixture = "minmus-ground-duna-recorded";
        private const long Windows = 10;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();

        public MoonGroundLoopFixtureTests(ITestOutputHelper output) { this.output = output; Reset(); }

        public void Dispose()
        {
            Reset();
            MissionLoopUnitBuilder.SuppressLogging = false;
            RecordingStore.SuppressLogging = false;
        }

        private static void Reset()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            OptimizerRepeatPassSweepTests.Reset();
        }

        private static Vector3d OnOrbit(OrbitSegment s, CelestialBody body, double ut)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode,
                s.argumentOfPeriapsis, s.meanAnomalyAtEpoch, s.epoch, body).getRelativePositionAtUT(ut);

        [Theory]
        [InlineData(0.0)]
        [InlineData(137.0)]
        public void EveryWindow(double zup)
        {
            using (var stock = new StockReaimBodies(zup))
            {
                ParsekLog.VerboseOverrideForTesting = true;
                ParsekLog.TestSinkForTesting = l => lines.Add(l);
                MissionLoopUnitBuilder.SuppressLogging = false;
                OrbitArrivalTurnFixtureTests.LoadedUnit u;
                try
                {
                    u = OrbitArrivalTurnFixtureTests.BuildUnit(Fixture,
                        c => CommittedListOptimizer.PopulateLoopSyncParentIndices(c),
                        new OrbitArrivalTurnFixtureTests.RotatingStockBodies(true));
                }
                finally
                {
                    foreach (string l in lines.Where(x => x.Contains("[Reaim") || x.Contains("MissionLoopUnit")).Take(40))
                        output.WriteLine(l);
                }
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                MoonPadWait pad = unit.MoonLaunch.Pad;
                output.WriteLine(string.Format(IC, "span {0:R}..{1:R} pad day {2} rev {3:R} parkEnd {4:R} exit {5:R} cad {6:R} anchor {7:R} cuts {8} members {9}",
                    unit.SpanStartUT, unit.SpanEndUT, pad.PadDaySeconds, pad.ParkPeriodSeconds, pad.ParkEndUT, pad.MoonExitUT, unit.CadenceSeconds,
                    unit.PhaseAnchorUT, unit.LoiterCuts?.Count ?? 0, string.Join(",", unit.MemberIndices)));
                List<IPlaybackTrajectory> all = u.Committed.Cast<IPlaybackTrajectory>().ToList();
                var set = new GhostPlaybackLogic.LoopUnitSet(
                    new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                    unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
                Recording t = u.Committed[u.TransferMemberIndex];
                ReaimMemberKey key = unit.ResolveReaimMemberKey(t.RecordingId, t.OrbitSegments);
                CelestialBody minmus = stock["Minmus"], kerbin = stock["Kerbin"], duna = stock["Duna"], sun = stock["Sun"];
                double kerbinExit = u.Plan.RecordedSoiExitUT, dunaEntry = u.Plan.RecordedArrivalUT;
                for (long k = 0; k <= Windows; k++)
                {
                    MoonWindow w = unit.MoonLaunch.WindowAt(k);
                    double launch = unit.LaunchUTForCycle(k), days = (launch - unit.SpanStartUT) / pad.PadDaySeconds;
                    double Live(double rec)
                    {
                        Assert.True(GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, launch + 0.5, rec, out double live), rec.ToString("R", IC));
                        return live;
                    }
                    double exitLive = Live(pad.MoonExitUT);
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(key, t.OrbitSegments, u.Plan, u.Schedule, k,
                        out List<OrbitSegment> drawn, out _));
                    OrbitSegment last = drawn.Last(s => s.bodyName == "Minmus"), fall = drawn.First(s => s.bodyName == "Kerbin");
                    double Gap(OrbitSegment a, CelestialBody from, OrbitSegment b, double rec, double live, CelestialBody parent)
                        => (from.orbit.getRelativePositionAtUT(live) + OnOrbit(a, from, rec) - OnOrbit(b, parent, rec)).magnitude;
                    double edge0 = Gap(last, minmus, fall, pad.MoonExitUT, exitLive, kerbin);
                    double asRec = Gap(last, minmus, fall, pad.MoonExitUT, pad.MoonExitUT, kerbin);
                    OrbitSegment escape = drawn.Last(s => s.bodyName == "Kerbin");
                    List<OrbitSegment> legs = drawn.Where(s => s.bodyName == "Sun").ToList();
                    double shift = u.Plan.RecordedDepartureUT - u.Schedule.DepartureUTForWindow(k);
                    double edge1 = (kerbin.orbit.getRelativePositionAtUT(kerbinExit - shift) + OnOrbit(escape, kerbin, kerbinExit) - OnOrbit(legs[0], sun, kerbinExit)).magnitude;
                    OrbitSegment arrive = drawn.First(s => s.bodyName == "Duna");
                    double edge2 = (duna.orbit.getRelativePositionAtUT(dunaEntry - shift) + OnOrbit(arrive, duna, dunaEntry) - OnOrbit(legs[legs.Count - 1], sun, dunaEntry)).magnitude;

                    // Every sample before the exit, against the ground (climb) or the recorded place in space (after the wait).
                    var worst = new Dictionary<string, double>();
                    foreach (int m in unit.MemberIndices)
                        foreach (TrajectoryPoint p in u.Committed[m].Points.Where(x => x.ut < kerbinExit))
                        {
                            double live = Live(p.ut);
                            double back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(m, live, p.ut, all, set, new LoopTurnBackBodiesCache())
                                .BodyFixedShiftFor(p.bodyName).Seconds;
                            double turned = OrbitArrivalTurn.Wrap180((live - p.ut - back) / stock[p.bodyName].rotationPeriod * 360.0);
                            string what = p.bodyName + (p.ut < pad.ParkEndUT ? " climb" : "");
                            worst.TryGetValue(what, out double soFar);
                            worst[what] = Math.Max(soFar, Math.Abs(turned) * Math.PI / 180.0 * (stock[p.bodyName].Radius + p.altitude));
                            if (p.ut < pad.ParkEndUT) Assert.Equal(0.0, back);
                        }
                    output.WriteLine(string.Format(IC,
                        "w{0}: launch {1:R} days {2:F9} revs {3} exit {4:F0} (off place {5:F0} km = {6:F3} SOI, as recorded {7:F0} m) kerbin edge {8:F0} km duna edge {9:F0} m offBest {10:F2} d; samples {11}",
                        k, launch, days, w.WaitRevolutions, exitLive, edge0 / 1000, edge0 / minmus.sphereOfInfluence, asRec, edge1 / 1000, edge2,
                        unit.MoonLaunch.OffBestSeconds(k) / 21600.0, string.Join(" ", worst.Select(x => x.Key + "=" + x.Value.ToString("F2", IC) + "m"))));
                }
            }
        }
    }
}
