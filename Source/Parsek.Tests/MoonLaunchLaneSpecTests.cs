using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Display;
using Parsek.MapRender;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// The pre-flight model of the loop lanes V49M, V49K, V50M and V49G (plan-reaim-moon-launch.md section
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

        internal const string V49M = "V49M-minmus-duna-player-loop";
        /// <summary>V49M's flight: the end of its coast of 183,781 s from Minmus, in a burn low over Kerbin.</summary>
        internal const double V49MKerbinBurnUT = 5474692.4234880293;

        // The spec without its comment lines, so a value quoted in a comment never stands in for one.
        internal static string Spec(string id)
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "harness", "scenarios", id + ".toml"));
            return string.Join("\n", File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith("#", StringComparison.Ordinal)));
        }

        internal static List<string> Patterns(string spec, string key)
        {
            Match block = Regex.Match(spec, @"(?ms)^" + key + @"\s*=\s*\[\s*$(.*?)^\]");
            Assert.True(block.Success, key + " block not found");
            return Regex.Matches(block.Groups[1].Value, "(?m)^\\s*\"((?:[^\"\\\\]|\\\\.)*)\"").Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\\")).ToList();
        }

        private static List<long> Stops(string spec, string cmd) =>
            Regex.Matches(spec, "cmd = \"" + cmd + "\", args = \\{ ut = \"\\$\\{mc\\.phaseAnchorUt\\+(\\d+)\\}\"")
                .Cast<Match>().Select(m => long.Parse(m.Groups[1].Value, IC)).ToList();

        private static string Crossing(string rec, string cycle, string from, string to, string verdict, double ratio = double.NaN) =>
            "[Parsek][VERBOSE][MapRender] " + SeamCrossingTracker.FormatCrossing(new SeamCrossingTracker.Crossing
            {
                Pid = 100000, RecId = rec, Cycle = cycle, FromBody = from, ToBody = to, Verdict = verdict,
                Ratio = !double.IsNaN(ratio) ? ratio : verdict == "clean" ? 0.0012 : 1.01, Tolerance = 0.05, GapMeters = 2700, SoiMeters = 2247428,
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
                // V49M also stops on its coast of two days before the burn that ends it, and watches the ship
                // into its capture burn, where the ghost stood still.
                int watched = id == V49M ? 8 : -1;
                if (id == V49M)
                {
                    Assert.Contains(u.Committed.SelectMany(r => r.OrbitSegments), s => s.bodyName == "Kerbin"
                        && Math.Abs(s.endUT - V49MKerbinBurnUT) < 0.01 && Math.Abs(s.endUT - s.startUT - 183781.0) < 1.0);
                    want.Insert(3, (Off: Off(V49MKerbinBurnUT) - 300.0, Body: "Kerbin", Cycle: 0L));
                    const double captureBurnUT = 11604675.489;
                    Assert.Contains(u.Committed.SelectMany(r => r.OrbitSegments), s => Math.Abs(s.endUT - captureBurnUT) < 0.01);
                    want.Insert(watched, (Off: Off(captureBurnUT) - 20.0, Body: "Duna", Cycle: 0L));
                }
                output.WriteLine(id + ": " + string.Join(" ", want.Select(w => Math.Round(w.Off).ToString("F0", IC))));

                string spec = Spec(id);
                Assert.Contains("saveTemplate       = \"fixtures/saves/" + fixture + "\"", spec);
                List<long> jumps = Stops(spec, "TimeJump"), dwells = Stops(spec, "WarpToUT");
                Assert.Equal(want.Select(w => (long)Math.Round(w.Off)), jumps);
                Assert.Equal(jumps.Select((j, i) => j + (i == watched ? 60 : 12)), dwells);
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
                if (id == V49M)
                    TheBridgePatternsReadTheCodesOwnLines(spec, moonRec, good);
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
                    "m", moon, "Kerbin", "Duna", moonExitUT, MoonLaunchPlanner.DeclineAirOrGround, null), p));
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

        // The map's bridge over the end of the coast of two days: the lane asks for one that took its samples
        // again, at the burn's start, and refuses a seam with no near join. What the numbers are at the stop:
        // ReaimTurnedArrivalBurnTests.V49MsStopBeforeTheKerbinBurn_BridgesACoastOfDays.
        private static void TheBridgePatternsReadTheCodesOwnLines(string spec, string rec, List<string> good)
        {
            string Line(string side, string body, int halvings) => "[Parsek][VERBOSE][GhostMap] "
                + GhostTrajectoryPolylineRenderer.FormatSeamBridgeDrawn(rec, 1, side, "sampled-conic", 0.37, body, 30,
                    4.5, 18.0, 1.5, 22.5, 0.1, true, 64.3, 18.3, halvings);
            string wanted = Patterns(spec, "required").Single(p => p.Contains("Seam bridge drawn"));
            Assert.Matches(wanted, Line("start", "Kerbin", 7));
            Assert.Matches(wanted, Line("start", "Kerbin", 11));
            Assert.DoesNotMatch(wanted, Line("start", "Kerbin", 0));
            Assert.DoesNotMatch(wanted, Line("end", "Kerbin", 7));
            Assert.DoesNotMatch(wanted, Line("start", "Duna", 7));
            Assert.Contains(Patterns(spec, "forbidden"), p => Regex.IsMatch(
                GhostTrajectoryPolylineRenderer.FormatSeamBridgeNoNearJoin(rec, 1, "start", 2249.0, 18.0, 0, true), p));
            good.Add(Line("start", "Kerbin", 7));

            // The bridge lines are Verbose ones, and the map is open at the stop.
            int verbose = spec.IndexOf("name = \"verboseLogging\",     value = \"true\"", StringComparison.Ordinal);
            int map = spec.IndexOf("cmd = \"EnterMapView\"", StringComparison.Ordinal);
            int picture = spec.IndexOf("cmd = \"MapCamera\", args = { focus = \"Kerbin\"", StringComparison.Ordinal);
            int closed = spec.IndexOf("cmd = \"ExitMapView\"", StringComparison.Ordinal);
            Assert.True(0 <= verbose && verbose < map && map < picture && picture < closed);
        }

        /// <summary>
        /// The loop from Minmus's ground: its stops lie on the pad, on the burn out of Minmus orbit, each side
        /// of every edge, on launch 0 and 1. No launch waits, so every stop is the
        /// recorded time after its own launch; a change of a launch time reds here and not in flight.
        /// </summary>
        [Fact]
        public void TheGroundLaneStopsWhereTheUnitSays_AndItsPatternsReadTheCodesOwnLines()
        {
            const string id = "V49G-minmus-ground-duna-player-loop", fixture = MoonGroundLoopFixtureTests.Fixture;
            using (var stock = new StockReaimBodies())
            {
                ParsekLog.VerboseOverrideForTesting = true;
                ReaimPlaybackResolver.Shared.ResetForTesting();
                OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture,
                    bodies: stock.AsInTheGame(), optimized: true);
                GhostPlaybackLogic.LoopUnit unit = u.Unit;
                MoonPadWait pad = unit.MoonLaunch.Pad;
                Assert.NotNull(pad);
                const double liftoffUT = 5280025.7599994242, burnUT = 5291957.0540451286, burnEndUT = 5291978.0940446584;
                List<OrbitSegment> legs = u.Committed.SelectMany(r => r.OrbitSegments).ToList();
                Assert.Contains(legs, s => Math.Abs(s.endUT - burnUT) < 0.01);
                Assert.Contains(legs, s => Math.Abs(s.startUT - burnEndUT) < 0.01);
                Assert.Equal(new[] { 0, 1, 2 }, u.Committed.Select((r, i) => i).OrderBy(i => u.Committed[i].StartUT));
                Assert.Equal(2, u.TransferMemberIndex); // the watches name rows 0 and 2 by index
                Assert.Equal(liftoffUT, u.Committed[1].StartUT, 3);
                double moonExitUT = pad.MoonExitUT, planetExitUT = u.Plan.RecordedSoiExitUT, targetEntryUT = u.Plan.RecordedArrivalUT;

                double Launch(long k) => k * unit.CadenceSeconds + unit.MoonLaunch.LaunchOffsetSeconds(k);
                double Off(long k, double recordedUT) => Launch(k) + (recordedUT - unit.SpanStartUT);
                Assert.All(new long[] { 0, 1 }, k => Assert.True(
                    unit.MoonLaunch.WindowAt(k).WaitSeconds == 0.0 && unit.MoonLaunch.WindowAt(k).TurnDegrees != 0.0));
                var want = new[]
                {
                    (Off: 2.0, Dwell: 68, Body: "Minmus", Cycle: 0L),
                    (Off: Off(0, burnUT) - 20.0, Dwell: 60, Body: "Minmus", Cycle: 0L),
                    (Off: Off(0, moonExitUT) - 60.0, Dwell: 12, Body: "Minmus", Cycle: 0L),
                    (Off: Off(0, moonExitUT) + 60.0, Dwell: 12, Body: "Kerbin", Cycle: 0L),
                    (Off: Off(0, planetExitUT) - 60.0, Dwell: 12, Body: "Kerbin", Cycle: 0L),
                    (Off: Off(0, planetExitUT) + 180.0, Dwell: 12, Body: "Sun", Cycle: 0L),
                    (Off: Off(0, targetEntryUT) - 60.0, Dwell: 12, Body: "Sun", Cycle: 0L),
                    (Off: Off(0, targetEntryUT) + 180.0, Dwell: 12, Body: "Duna", Cycle: 0L),
                    (Off: Off(1, liftoffUT) - 6.0, Dwell: 12, Body: "Minmus", Cycle: 1L),
                    (Off: Off(1, burnUT) + 6.0, Dwell: 12, Body: "Minmus", Cycle: 1L),
                    (Off: Off(1, moonExitUT) - 60.0, Dwell: 12, Body: "Minmus", Cycle: 1L),
                    (Off: Off(1, moonExitUT) + 60.0, Dwell: 12, Body: "Kerbin", Cycle: 1L),
                    (Off: Off(1, planetExitUT) - 60.0, Dwell: 12, Body: "Kerbin", Cycle: 1L),
                    (Off: Off(1, planetExitUT) + 180.0, Dwell: 12, Body: "Sun", Cycle: 1L),
                };
                output.WriteLine(id + ": " + string.Join(" ", want.Select(w => Math.Round(w.Off).ToString("F0", IC))));

                string spec = Spec(id);
                Assert.Contains("saveTemplate       = \"fixtures/saves/" + fixture + "\"", spec);
                List<long> jumps = Stops(spec, "TimeJump"), dwells = Stops(spec, "WarpToUT");
                Assert.Equal(want.Select(w => (long)Math.Round(w.Off)), jumps);
                Assert.Equal(jumps.Select((j, i) => j + want[i].Dwell), dwells);
                for (int i = 0; i < want.Length; i++)
                {
                    if (i > 0 && want[i].Body != want[i - 1].Body && want[i].Cycle == want[i - 1].Cycle)
                        Assert.True(jumps[i] - dwells[i - 1] < SeamCrossingTracker.MaxReadPastLegSeconds, id + " stop " + jumps[i].ToString(IC));
                    foreach (long at in new[] { jumps[i], dwells[i] })
                    {
                        Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, unit.PhaseAnchorUT + at, out double loopUT, out long cycle));
                        Assert.Equal(want[i].Cycle, cycle);
                        OrbitSegment? leg = legs.Where(s => s.startUT <= loopUT + 0.5).OrderByDescending(s => s.startUT).Cast<OrbitSegment?>().FirstOrDefault();
                        Assert.Equal(want[i].Body, leg?.bodyName ?? "Minmus"); // before any orbit it is on the ground or climbing
                    }
                }

                // Both windows build, and the burn out of Minmus orbit is drawn from the recorded launch.
                Recording transfer = u.Committed[u.TransferMemberIndex];
                ReaimMemberKey key = unit.ResolveReaimMemberKey(transfer.RecordingId, transfer.OrbitSegments);
                var good = new List<string>(logLines);
                for (long w = 0; w <= 1; w++)
                {
                    Assert.True(ReaimPlaybackResolver.Shared.TryResolveWindowSegments(
                        key, transfer.OrbitSegments, u.Plan, u.Schedule, w, out _, out _));
                    var drawn = Assert.IsType<ReaimedTrajectory>(ReaimPlaybackResolver.Shared.ResolveForFrame(
                        key, transfer, u.Plan, u.Schedule, w, out long _));
                    IPlaybackTrajectory source = ReaimedTrajectory.DrawnSourceAt(drawn, burnUT + 10.0);
                    Assert.NotNull(source);
                    good.AddRange(logLines); // the window's own turn
                    logLines.Clear();
                    GhostPlaybackLogic.LogRecordedLaunchDraw(source, new GhostPlaybackState
                        { loopCycleIndex = w, lastInterpolatedBodyName = "Minmus", lastInterpolatedAltitude = 40450.0 }, burnUT + 10.0);
                    good.AddRange(logLines);
                    Assert.Equal(0.0, GhostPlaybackLogic.ResolveLaunchCutShiftSeconds(unit, burnUT + 10.0, w));
                }
                string rec = transfer.RecordingId;
                foreach (string cycle in new[] { "u0", "u1" })
                {
                    good.Add(Crossing(rec, cycle, "Minmus", "Kerbin", "clean", 0.0046));
                    good.Add(Crossing(rec, cycle, "Kerbin", "Sun", "clean"));
                }
                good.Add(Crossing(rec, "u0", "Sun", "Duna", "clean"));
                string[] flightOnly = { "missionconfig applied:", "re-aimed transfer ready:", "\\[FarWatch\\]" };
                List<string> required = Patterns(spec, "required"), forbidden = Patterns(spec, "forbidden");
                foreach (string p in required.Where(p => !flightOnly.Any(p.StartsWith)))
                    Assert.True(good.Any(l => Regex.IsMatch(l, p)), "no line for " + p);
                foreach (string p in forbidden)
                    Assert.False(good.Any(l => Regex.IsMatch(l, p)), "a good run writes " + p);
                Assert.DoesNotMatch("rec(Id|ordingId)?=[0-9a-f]{32}", spec);

                // A step at any edge (what the flight of 2026-12-23 showed), an edge nobody measured, a launch
                // that waits or does not turn, a watch on a row that is over, and today's look are all caught.
                foreach (string cycle in new[] { "u0", "u1" })
                    foreach ((string from, string to, double ratio) in new[] { ("Minmus", "Kerbin", 0.136), ("Kerbin", "Sun", 1.0) })
                    {
                        Assert.Contains(forbidden, p => Regex.IsMatch(Crossing(rec, cycle, from, to, "jump", ratio), p));
                        string line = Crossing(rec, cycle, from, to, "clean");
                        Assert.Contains(required, p => Regex.IsMatch(line, p));
                        Assert.DoesNotContain(required, p => Regex.IsMatch(line.Replace("verdict=clean", "verdict=unmeasured"), p));
                    }
                // A hair over the census's own limit is no step to see.
                string small = Crossing(rec, "u0", "Minmus", "Kerbin", "jump", 0.0058);
                Assert.True(required.Any(p => Regex.IsMatch(small, p)) && !forbidden.Any(p => Regex.IsMatch(small, p)));
                Assert.Contains(forbidden, p => Regex.IsMatch("launch side after a wait at the moon: #2 rec=a cycle=0 bodyFixedShift=41284.9s", p));
                Assert.Contains(forbidden, p => Regex.IsMatch("moon turn not eligible reason=switch-off", p));
                Assert.Contains(forbidden, p => Regex.IsMatch("[FarWatch] ghost deviation over the watch samples=0 skips=2400 maxGhostDevM=n/a", p));
                Assert.Contains(forbidden, p => Regex.IsMatch(Crossing(rec, "u0", "Sun", "Duna", "jump"), p));
                Assert.Contains(forbidden, p => Regex.IsMatch(MoonLaunchPlanner.FormatDecision(
                    "m", "Minmus", "Kerbin", "Duna", moonExitUT, MoonLaunchPlanner.DeclineSampledParking, null), p));
                Assert.Equal(new[] { "#0", "#2" }, required.Select(p => Regex.Match(p, "match=True rec=(#[0-9])"))
                    .Where(m => m.Success).Select(m => m.Groups[1].Value));
            }
        }

        /// <summary>The cold load runs the organizing pass before anything is read: the row count the
        /// lane pins is the count after it.</summary>
        [Theory]
        [InlineData("V49M-minmus-duna-player-loop", "minmus-duna-recorded")]
        [InlineData("V49K-minmus-kerbin-park-duna-player-loop", "minmus-kpark-duna-recorded")]
        [InlineData("V50M-mun-duna-player-loop", "mun-duna-recorded")]
        [InlineData("V49G-minmus-ground-duna-player-loop", "minmus-ground-duna-recorded")]
        public void TheRowCountHolds_AfterTheColdLoadPass(string id, string fixture)
        {
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            CommittedListOptimizer.RunOptimizationPass();
            int rows = RecordingStore.CommittedRecordings.Count;
            Assert.Contains("count = { min = " + rows.ToString(IC) + ", max = " + rows.ToString(IC) + " }", Spec(id));
        }
    }
}
