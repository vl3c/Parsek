using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of the loop lanes V49M, V49K and V50M (plan-reaim-moon-launch.md section
    /// 11): every stop in the spec is recomputed from the loop unit the real builder makes of the
    /// lane's fixture, the ghost is on the body the lane expects there, and every log pattern is run
    /// over the line the code itself writes.
    /// </summary>
    [Collection("Sequential")]
    public class MoonLaunchLaneSpecTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public MoonLaunchLaneSpecTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            ReaimPlaybackResolver.Shared.ResetForTesting();
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        // The spec without its comment lines, so a value quoted in a comment never stands in for one.
        private static string Spec(string id)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", id + ".toml"));
            return string.Join("\n", File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith("#", StringComparison.Ordinal)));
        }

        private static List<string> Patterns(string spec, string key)
        {
            Match block = Regex.Match(spec, @"(?ms)^" + key + @"\s*=\s*\[\s*$(.*?)^\]");
            Assert.True(block.Success, key + " block not found");
            return Regex.Matches(block.Groups[1].Value, "(?m)^\\s*\"((?:[^\"\\\\]|\\\\.)*)\"").Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToList();
        }

        private static List<long> Stops(string spec, string cmd) =>
            Regex.Matches(spec, "cmd = \"" + cmd + "\", args = \\{ ut = \"\\$\\{mc\\.phaseAnchorUt\\+(\\d+)\\}\"")
                .Cast<Match>().Select(m => long.Parse(m.Groups[1].Value, IC)).ToList();

        private static string Crossing(string rec, string cycle, string from, string to, string verdict) =>
            "[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(new SeamCrossingTracker.Crossing
            {
                Pid = 100000, RecId = rec, Cycle = cycle, FromBody = from, ToBody = to, Verdict = verdict,
                Ratio = verdict == "clean" ? 0.0012 : 1.01, Tolerance = 0.05, GapMeters = 2700, SoiMeters = 2247428,
                SoiBody = from, RecordedUT = 5290971.1, Shift = 19391588.9, Reaimed = true,
            });

        [Theory]
        [InlineData("V49M-minmus-duna-player-loop", "minmus-duna-recorded", "Minmus",
            5290911.090, 5556622.859, 11556136.875, "7ae45eb766c840029ca328a7c8e71238", "7ae45eb766c840029ca328a7c8e71238")]
        [InlineData("V49K-minmus-kerbin-park-duna-player-loop", "minmus-kpark-duna-recorded", "Minmus",
            5287995.890, 5652514.032, 11671599.243, "49f4edd3d185452aaf942f60f03e133e", "3d61fdbdb78140ce80763c38041cc229")]
        [InlineData("V50M-mun-duna-player-loop", "mun-duna-recorded", "Mun",
            5298726.890, 5402608.624, 11090516.681, "8b69e55795574189baf7b11636cbf412", "8b69e55795574189baf7b11636cbf412")]
        public void TheLaneStopsWhereTheUnitSays_AndItsPatternsReadTheCodesOwnLines(
            string id, string fixture, string moon, double moonExitUT, double planetExitUT, double targetEntryUT,
            string moonRec, string targetRec)
        {
            using (new StockReaimBodies())
            {
                ParsekLog.VerboseOverrideForTesting = true;
                ReaimPlaybackResolver.Shared.ResetForTesting();
                OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                Assert.NotNull(unit.MoonLaunch);
                Assert.True(u.Plan.MoonTurnEligible);
                double Off(double recordedUT) => GhostPlaybackLogic.CompressSpanUT(recordedUT, unit.LoiterCuts) - unit.SpanStartUT;
                double launch1 = unit.CadenceSeconds + unit.MoonLaunch.LaunchOffsetSeconds(1);
                var want = new[]
                {
                    (Off: 60.0, Body: moon, Cycle: 0L),
                    (Off: Off(moonExitUT) - 60.0, Body: moon, Cycle: 0L),
                    (Off: Off(moonExitUT) + 60.0, Body: "Kerbin", Cycle: 0L),
                    (Off: Off(planetExitUT) - 60.0, Body: "Kerbin", Cycle: 0L),
                    (Off: Off(planetExitUT) + 180.0, Body: "Sun", Cycle: 0L),
                    (Off: Off(targetEntryUT) - 60.0, Body: "Sun", Cycle: 0L),
                    (Off: Off(targetEntryUT) + 180.0, Body: "Duna", Cycle: 0L),
                    (Off: launch1 + Off(moonExitUT) - 60.0, Body: moon, Cycle: 1L),
                    (Off: launch1 + Off(moonExitUT) + 60.0, Body: "Kerbin", Cycle: 1L),
                    (Off: launch1 + Off(planetExitUT) - 60.0, Body: "Kerbin", Cycle: 1L),
                    (Off: launch1 + Off(planetExitUT) + 180.0, Body: "Sun", Cycle: 1L),
                }.ToList();
                // V49M also watches the ship into its capture burn, where the ghost stood still.
                if (id.StartsWith("V49M", StringComparison.Ordinal))
                {
                    const double captureBurnUT = 11604675.489;
                    Assert.Contains(u.Committed.SelectMany(r => r.OrbitSegments), s => Math.Abs(s.endUT - captureBurnUT) < 0.01);
                    want.Insert(7, (Off: Off(captureBurnUT) - 20.0, Body: "Duna", Cycle: 0L));
                }
                output.WriteLine(id + ": " + string.Join(" ", want.Select(w => Math.Round(w.Off).ToString("F0", IC))));

                string spec = Spec(id);
                Assert.Contains("saveTemplate       = \"fixtures/saves/" + fixture + "\"", spec);
                List<long> jumps = Stops(spec, "TimeJump"), dwells = Stops(spec, "WarpToUT");
                Assert.Equal(want.Select(w => (long)Math.Round(w.Off)), jumps);
                Assert.Equal(jumps.Select((j, i) => j + (i == 7 && id.StartsWith("V49M", StringComparison.Ordinal) ? 60 : 12)), dwells);
                // A crossing is measured only between two drawn frames this close (V49M / V49K / V50M of
                // 2026-12-23 stopped 20,600 s apart at Kerbin's edge and read `reaimed-seam-instant-unknown`).
                for (int i = 1; i < want.Count; i++)
                    if (want[i].Body != want[i - 1].Body && want[i].Cycle == want[i - 1].Cycle)
                        Assert.True(jumps[i] - dwells[i - 1] < Parsek.MapRender.SeamCrossingTracker.MaxReadPastLegSeconds, id + " stop " + jumps[i].ToString(IC));
                List<OrbitSegment> legs = u.Committed.SelectMany(r => r.OrbitSegments).ToList();
                for (int i = 0; i < want.Count; i++)
                {
                    foreach (long at in new[] { jumps[i], dwells[i] })
                    {
                        Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, unit.PhaseAnchorUT + at, out double loopUT, out long cycle));
                        Assert.Equal(want[i].Cycle, cycle);
                        // The recorded orbits have small gaps where a burn was sampled in physics.
                        OrbitSegment leg = legs.Where(s => s.startUT <= loopUT + 0.5).OrderByDescending(s => s.startUT).First();
                        Assert.True(leg.bodyName == want[i].Body, id + " stop " + at.ToString(IC) + " is at " + leg.bodyName);
                    }
                }

                // The windows the lane draws, built by the resolver itself.
                Recording transfer = u.Committed[u.TransferMemberIndex];
                for (long w = 0; w <= 1; w++)
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments), transfer.OrbitSegments,
                        u.Plan, u.Schedule, w, out _, out _));

                // The builder's own lines, then the crossings as the census would write them.
                var good = new List<string>(logLines)
                {
                    Crossing(moonRec, "u0", moon, "Kerbin", "clean"),
                    Crossing(targetRec, "u0", "Kerbin", "Sun", "clean"),
                    Crossing(targetRec, "u1", "Kerbin", "Sun", "clean"),
                    Crossing(targetRec, "u0", "Sun", "Duna", "clean"),
                    Crossing(moonRec, "u1", moon, "Kerbin", "clean"),
                };
                string[] flightOnly = { "missionconfig applied:", "re-aimed transfer ready:", "Orbit-turned re-aim ghost placed", "\\[FarWatch\\]" }; // written by the seam, the resolver, the positioner and the watch
                List<string> required = Patterns(spec, "required"), forbidden = Patterns(spec, "forbidden");
                Assert.True(required.Count >= 7);
                foreach (string p in required.Where(p => !flightOnly.Any(p.StartsWith)))
                    Assert.True(good.Any(l => Regex.IsMatch(l, p)), "no line for " + p);
                foreach (string p in forbidden)
                    Assert.False(good.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p);

                // A row split on load gets a fresh id: none is pinned, and both ways of writing one are read.
                Assert.DoesNotMatch("rec(Id|ordingId)?=[0-9a-f]{32}", spec);
                foreach (string p in required.Where(p => p.Contains("recId=")))
                    Assert.True(new[] { Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("D") }.All(rec =>
                        new[] { (moon, "Kerbin", "u0"), ("Sun", "Duna", "u0"), (moon, "Kerbin", "u1"),
                                ("Kerbin", "Sun", "u0"), ("Kerbin", "Sun", "u1") }
                            .Any(c => Regex.IsMatch(Crossing(rec, c.Item3, c.Item1, c.Item2, "clean"), p))), p);

                // A moon or a target out of place is caught.
                Assert.Contains(forbidden, p => Regex.IsMatch(Crossing(moonRec, "u1", moon, "Kerbin", "jump"), p));
                Assert.Contains(forbidden, p => Regex.IsMatch(Crossing(targetRec, "u0", "Sun", "Duna", "jump"), p));
                Assert.Contains(forbidden, p => Regex.IsMatch(MoonLaunchPlanner.FormatDecision(
                    "m", moon, "Kerbin", "Duna", moonExitUT, MoonLaunchPlanner.DeclineStation, null), p));
                // So is a launch that does not turn, and the jump it leaves at Kerbin's edge.
                foreach (string cycle in new[] { "u0", "u1" })
                {
                    Assert.Contains(required, p => Regex.IsMatch(Crossing(targetRec, cycle, "Kerbin", "Sun", "clean"), p));
                    Assert.Contains(forbidden, p => Regex.IsMatch(Crossing(targetRec, cycle, "Kerbin", "Sun", "jump"), p));
                }
                Assert.Equal(2, required.Count(p => p.StartsWith("departure turn engaged", StringComparison.Ordinal)));
                Assert.Contains(required, p => p.Contains("moon turn ELIGIBLE"));
                Assert.Contains(forbidden, p => Regex.IsMatch("departure turn declined: member=x window=0 reason=y", p));
                Assert.Contains(forbidden, p => Regex.IsMatch("moon turn not eligible reason=bodies-not-loaded at=" + moon + ": leaves " + moon, p));
            }
        }

        /// <summary>The cold load runs the organizing pass before anything is read: the row count the
        /// lane pins is the count after it.</summary>
        [Theory]
        [InlineData("V49M-minmus-duna-player-loop", "minmus-duna-recorded")]
        [InlineData("V49K-minmus-kerbin-park-duna-player-loop", "minmus-kpark-duna-recorded")]
        [InlineData("V50M-mun-duna-player-loop", "mun-duna-recorded")]
        public void TheRowCountHolds_AfterTheColdLoadPass(string id, string fixture)
        {
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.RunOptimizationPass();
            int rows = RecordingStore.CommittedRecordings.Count;
            Assert.Contains("count = { min = " + rows.ToString(IC) + ", max = " + rows.ToString(IC) + " }", Spec(id));
        }
    }
}
