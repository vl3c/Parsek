using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.Generators;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Looped flights that leave when their moon is back in place (track S step S5, owner ruling
    /// 2026-12-22; docs/dev/plans/plan-reaim-moon-launch.md steps 2 to 4): the three recorded flights
    /// (B49, B49K, B50) built by the real builder and read over windows 0 to 20, then the planner's own
    /// rules on plain numbers.
    /// </summary>
    [Collection("Sequential")]
    public class ReaimMoonLaunchLoopTests : IDisposable
    {
        private const int LastWindow = 20;
        private const double KerbinDay = 21600.0;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly List<string> logLines = new List<string>();

        public ReaimMoonLaunchLoopTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
        }

        // What each window owes: one launch, the moon at its recorded place at the exit, a planet
        // departure within half a moon orbit of the window's best, and an arrival the orbit turn meets.
        // catches: any drift between the launch clock, the moon and the departure the transfer is
        // solved for.
        [Theory]
        [InlineData("minmus-duna-recorded", "Minmus", 5290911.090, 25.0)]
        [InlineData("minmus-kpark-duna-recorded", "Minmus", 5287995.890, 25.0)]
        [InlineData("mun-duna-recorded", "Mun", 5298726.890, 3.3)]
        public void EveryWindow_LeavesWhenTheMoonIsBack(string fixture, string moon, double moonExitUT, double maxOffDays)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            GhostPlaybackLogic.LoopUnit unit = u.Unit;
            Assert.NotNull(unit.MoonLaunch);
            Assert.Same(u.Schedule.MoonLaunch, unit.MoonLaunch);
            Assert.Equal("Kerbin", u.Plan.LaunchBody);
            Assert.Equal("Duna", u.Plan.TargetBody);
            Assert.False(unit.LaunchHoldEngaged);
            Assert.Null(unit.RelaunchSchedule);
            Assert.False(unit.HasDescentTrigger);
            Assert.Equal(0.0, unit.ArrivalHoldSeconds);
            Assert.True(u.Plan.OrbitArrivalTurnEligible, u.Plan.OrbitArrivalTurnDecline);
            double period = new OrbitArrivalTurnFixtureTests.RotatingStockBodies().OrbitPeriod(moon);
            Assert.Contains(logLines, l => l.Contains("[Reaim]")
                && l.Contains("moon launch " + moon + "->Kerbin->Duna TIMED to the moon (moonExit="));
            Assert.Contains(logLines, l => l.Contains("ENGAGED re-aim Kerbin->Duna via Sun") && l.Contains("moon launch: moon=" + moon));
            Assert.DoesNotContain(logLines, l => l.Contains("PAD-ALIGN") || l.Contains("LAUNCH HOLD engaged"));

            double cutToExit = moonExitUT - GhostPlaybackLogic.CompressSpanUT(moonExitUT, unit.LoiterCuts);
            double compressedSpan = GhostPlaybackLogic.CompressSpanUT(unit.SpanEndUT, unit.LoiterCuts) - unit.SpanStartUT;
            OrbitArrivalTurnFixtureTests.Planet kerbin = OrbitArrivalTurnFixtureTests.Body("Kerbin"),
                duna = OrbitArrivalTurnFixtureTests.Body("Duna");
            double worstPhase = 0.0, worstOff = 0.0, worstGap = 0.0, prevLaunch = double.NaN;
            int turned = 0;
            var reasons = new List<string>();
            for (long k = 0; k <= LastWindow; k++)
            {
                double launchUT = unit.PhaseAnchorForCycle(k) + k * unit.CadenceSeconds;
                Assert.Equal(unit.PhaseAnchorUT + unit.WindowAnchorOffsetSeconds(k), unit.PhaseAnchorForCycle(k));
                double exitUT = launchUT + (moonExitUT - unit.SpanStartUT) - cutToExit;
                double orbits = (exitUT - moonExitUT) / period;
                worstPhase = Math.Max(worstPhase, Math.Abs(orbits - Math.Round(orbits)) * period);

                // The clock launches there, leaves the moon there, and leaves Kerbin on the instant the
                // window's transfer is solved for.
                AssertClock(unit, launchUT + 1e-3, unit.SpanStartUT, k);
                AssertClock(unit, exitUT, moonExitUT, k);
                double departureUT = u.Schedule.DepartureUTForWindow(k);
                Assert.Equal(departureUT, u.Schedule.RelaunchUTForWindow(k));
                AssertClock(unit, departureUT, u.Plan.RecordedDepartureUT, k);
                AssertClock(unit, launchUT + compressedSpan - 1.0, unit.SpanEndUT - 1.0, k);
                // And the transfer drawn all the way is this window's.
                foreach (double ut in new[] { launchUT + 1e-3, exitUT, departureUT, launchUT + compressedSpan - 1.0 })
                    Assert.Equal(k, GhostPlaybackLogic.ResolveReaimWindow(unit, ut));

                // One launch per window: parked at the end from the arrival until the next launch.
                double nextUT = unit.PhaseAnchorForCycle(k + 1) + (k + 1) * unit.CadenceSeconds;
                Assert.True(nextUT - launchUT > unit.SpanEndUT - unit.SpanStartUT);
                foreach (double ut in new[] { launchUT + compressedSpan + 1.0, nextUT - 1.0 })
                {
                    Assert.True(Clock(unit, ut, out double parkedUT, out long parkedCycle, out bool tail));
                    Assert.Equal(k, parkedCycle);
                    Assert.True(tail);
                    Assert.Equal(unit.SpanEndUT, parkedUT, 3);
                }
                Assert.Equal(nextUT, MissionsWindowUI.ComputeNextRelaunchUT(unit, launchUT + 1.0), 3);
                Assert.Equal(launchUT, MissionsWindowUI.ComputeNextRelaunchUT(unit, launchUT - 1.0), 3);
                Assert.True(double.IsNaN(prevLaunch) || launchUT > prevLaunch);
                prevLaunch = launchUT;

                double best = u.Plan.RecordedDepartureUT
                    + Math.Round((departureUT - u.Plan.RecordedDepartureUT) / u.Schedule.SynodicPeriodSeconds) * u.Schedule.SynodicPeriodSeconds;
                Assert.Equal(departureUT - best, unit.MoonLaunch.OffBestSeconds(k), 3);
                worstOff = Math.Max(worstOff, Math.Abs(departureUT - best));

                OrbitArrivalTurnFixtureTests.WindowOutcome o = OrbitArrivalTurnFixtureTests.SolveWindow(
                    u.Plan, kerbin, duna, k, departureUT, u.Plan.RecordedTransferTofSeconds);
                if (o.Reason == null) { turned++; worstGap = Math.Max(worstGap, o.ArrivalGapMeters); }
                else reasons.Add(k + ":" + o.Reason);
            }
            output.WriteLine(string.Format(IC,
                "{0}: cadence {1:F0} s, first launch {2:F0}, moon off its place at the exit by {3:F4} s at worst, off the best day by {4:F1} d at worst, arrival met in {5} of {6} windows (gap {7:F3} m) {8}",
                fixture, unit.CadenceSeconds, unit.PhaseAnchorUT, worstPhase, worstOff / KerbinDay, turned, LastWindow + 1, worstGap,
                string.Join(" ", reasons)));
            Assert.True(worstPhase < 1e-3, "moon off its place by " + worstPhase.ToString("R", IC) + " s");
            Assert.True(worstOff / KerbinDay < maxOffDays, "off the best day by " + (worstOff / KerbinDay).ToString("F2", IC));
            Assert.Equal(LastWindow + 1, turned);
            Assert.True(worstGap < 1.0);

            // Before the first launch nothing flies.
            Assert.False(Clock(unit, unit.PhaseAnchorUT - 1.0, out _, out _, out _));
        }

        // The pieces drawn from recorded ground-fixed samples (the moon-side burn of the cut flight)
        // turn back with the clock: no body of these flights is touched, so the loop turn-back covers
        // each of them and the moon launch needs no turn of its own.
        [Theory]
        [InlineData("minmus-duna-recorded")]
        [InlineData("minmus-kpark-duna-recorded")]
        [InlineData("mun-duna-recorded")]
        public void EveryBodyOfTheFlight_IsDrawnTurnedBack(string fixture)
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit(fixture);
            var set = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [u.Unit.OwnerIndex] = u.Unit },
                u.Unit.MemberIndices.ToDictionary(i => i, i => u.Unit.OwnerIndex));
            foreach (int i in u.Unit.MemberIndices)
            {
                LoopTurnBackBodies bodies = GhostPlaybackLogic.ResolveLoopTurnBackBodies(
                    new LoopTurnBackBodiesCache(), i, u.Committed.Cast<IPlaybackTrajectory>().ToList(), set);
                Assert.NotNull(bodies);
                foreach (string body in new[] { "Mun", "Minmus", "Kerbin", "Duna" })
                    Assert.True(bodies.IsOrbitOnly(body), u.Committed[i].RecordingId + " " + body);
            }
        }

        // catches: a supply route from a moon kept off the loop's launches, or a player who forces the recorded
        // flight not getting it.
        [Theory]
        [InlineData("minmus-duna-recorded")]
        [InlineData("minmus-kpark-duna-recorded")]
        [InlineData("mun-duna-recorded")]
        public void ARouteMission_LaunchesAsTheLoopDoes_AndAForcedFaithfulOneKeepsTheRecordedFlight(string fixture)
        {
            OptimizerRepeatPassSweepTests.LoadFixture(
                System.IO.Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            List<Recording> committed = RecordingStore.CommittedRecordings.ToList();
            GhostPlaybackLogic.LoopUnit Build(string id, bool faithful)
            {
                logLines.Clear();
                var mission = new Mission(id, trees[0].Id, fixture)
                { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto, LoopIntervalSeconds = 0.0 };
                Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(mission, trees, committed, 30.0,
                    new OrbitArrivalTurnFixtureTests.RotatingStockBodies(), TransitedBodyRotationMode.Loose,
                    faithful, out GhostPlaybackLogic.LoopUnit unit));
                return unit;
            }
            Assert.True(StationLoopCancel.IsRouteBackingMissionId("3f6e-backing"));
            GhostPlaybackLogic.LoopUnit route = Build("3f6e-backing", false), loop = Build("m-1", false);
            Assert.NotNull(route.MoonLaunch);
            for (long k = 0; k < 8; k++)
                Assert.Equal(loop.LaunchUTForCycle(k), route.LaunchUTForCycle(k), 6);

            GhostPlaybackLogic.LoopUnit forced = Build("m-1", true);
            Assert.False(forced.IsReaim);
            Assert.Null(forced.MoonLaunch);
            Assert.DoesNotContain(logLines, l => l.Contains("moon launch"));
        }

        // ------------------------------------------------------------------ the planner's rules

        private const double MinmusOrbit = 1077310.5, Synodic = 19645699.0;

        private static MoonLaunchTiming Timing(double firstResidual)
            => new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, firstResidual);

        [Theory]
        [InlineData(0.0)]
        [InlineData(500000.0)]
        [InlineData(-538000.0)]
        public void LaunchOffsets_AreWholeOrbits_NearestTheWindow_AndTheClockFindsEach(double firstResidual)
        {
            MoonLaunchTiming t = Timing(firstResidual);
            Assert.Equal(0.0, t.LaunchOffsetSeconds(0));
            for (long k = 0; k <= 400; k++)
            {
                double launch = k * Synodic + t.LaunchOffsetSeconds(k);
                double orbits = launch / MinmusOrbit;
                Assert.Equal(Math.Round(orbits), orbits, 6);
                Assert.True(Math.Abs(t.OffBestSeconds(k)) <= MinmusOrbit / 2 + 1e-3);
                Assert.True(t.TryResolveWindow(launch + 1e-3, out long at) && at == k);
                if (k > 0)
                    Assert.True(t.TryResolveWindow(launch - 1.0, out long before) && before == k - 1);
            }
            Assert.False(t.TryResolveWindow(-1.0, out _));
            Assert.False(t.TryResolveWindow(double.NaN, out _));
        }

        // The same promises with a pad that turns under the ship: launches on whole days, waits of whole
        // revolutions, and the clock finds each window by its own launch.
        [Theory]
        [InlineData(0.0, 40400.0, 3000.0)]
        [InlineData(500000.0, 40400.0, 2500.0)]
        [InlineData(-538000.0, 210900.0, 90000.0)] // a slow moon and a high parking orbit
        public void PadLaunches_AreWholeDays_AndTheWaitMakesUpTheRest(double firstResidual, double day, double park)
        {
            const double firstExitShift = 37.0 * MinmusOrbit;
            var t = new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, firstResidual,
                new MoonPadWait(day, park, 5000.0, 9000.0), firstExitShift);
            MoonLaunchTiming plain = Timing(firstResidual);
            double firstLaunch = MoonLaunchTiming.PadLaunchShiftSeconds(t.Pad, firstExitShift, out long revs0, out double wait0);
            Assert.Equal(revs0, t.WindowAt(0).WaitRevolutions);
            Assert.Equal(0.0, t.LaunchOffsetSeconds(0));
            Assert.Equal(0.0, t.DepartureOffsetSeconds(0));
            for (long k = 0; k <= 400; k++)
            {
                MoonWindow w = t.WindowAt(k);
                double days = (firstLaunch + k * Synodic + w.LaunchOffsetSeconds) / day;
                Assert.Equal(Math.Round(days), days, 5);
                double exit = firstLaunch + k * Synodic + w.LaunchOffsetSeconds + w.WaitSeconds;
                double wantExit = firstExitShift + k * Synodic + plain.LaunchOffsetSeconds(k);
                Assert.True(Math.Abs(exit - wantExit) <= park / 2.0 + 1e-3);
                Assert.True(wantExit - (exit - w.WaitSeconds) > -1e-3 && wantExit - (exit - w.WaitSeconds) < day + 1e-3);
                Assert.Equal(firstLaunch + wait0 + k * Synodic + w.DepartureOffsetSeconds, exit, 3);
                Assert.Equal(exit - wantExit + plain.OffBestSeconds(k), t.OffBestSeconds(k), 3);
                double launch = k * Synodic + w.LaunchOffsetSeconds;
                Assert.True(t.TryResolveWindow(launch + 1e-3, out long at) && at == k);
                if (k > 0)
                    Assert.True(t.TryResolveWindow(launch - 1.0, out long before) && before == k - 1);
            }
        }

        // The recorded parking orbit of B49G is long (4,587 s), so half a revolution is 0.28 of Minmus's SOI.
        // A launch one or two days earlier ends its whole revolutions elsewhere.
        // catches: the exit off by up to half a revolution, whatever the orbit; an earlier day taken when the
        // last one is good enough.
        [Fact]
        public void APadLaunch_GoesADayEarlier_OnlyWhenTheExitWouldBeTooFarOff()
        {
            const double day = 40400.0, park = 4587.2148854280031, most = 1476.0;
            var bounded = new MoonPadWait(day, park, 5000.0, 9000.0, most);
            var free = new MoonPadWait(day, park, 5000.0, 9000.0);
            double Miss(MoonPadWait pad, double exit, out double shift)
            {
                shift = MoonLaunchTiming.PadLaunchShiftSeconds(pad, exit, out long revs, out double wait);
                Assert.Equal(revs * park, wait);
                Assert.True(revs >= 0);
                Assert.Equal(Math.Round(shift / day), shift / day, 9);
                return Math.Abs(exit - shift - wait);
            }
            int earlier = 0;
            var back = new HashSet<long>();
            for (int i = 0; i < 4040; i++)
            {
                double exit = 1000 * day + 10.0 * i;
                double before = Miss(free, exit, out double lastDay), now = Miss(bounded, exit, out double taken);
                Assert.True(now <= most, exit + ": " + now);
                Assert.Equal(before <= most, taken == lastDay);
                if (taken != lastDay) earlier++;
                back.Add((long)Math.Round((lastDay - taken) / day));
            }
            Assert.InRange(earlier, 1000, 2000);
            Assert.Equal(new long[] { 0, 1, 2 }, back.OrderBy(x => x));
            // An orbit that fits a whole number of times into the day ends at the same place on every day.
            var locked = new MoonPadWait(day, day / 8.0, 5000.0, 9000.0, most);
            MoonLaunchTiming.PadLaunchShiftSeconds(locked, 1000 * day + day / 16.0, out long turns, out _);
            Assert.InRange(turns, 0, 1);
        }

        // Nothing to circle in: a window that does not turn launches on the day nearest its whole moon orbit and leaves
        // when the climb says, never late by a wait the flight has no orbit for.
        [Fact]
        public void WithoutAParkingOrbit_AnUnturnedWindowTakesTheNearestDay_AndNeverWaits()
        {
            const double day = 40400.0;
            MoonPadWait pad = MoonPadWait.WithoutParking(day, 9000.0, MoonLaunchPlanner.DeclineNoParkingOrbit);
            var t = new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 100000.0, pad, 37.0 * MinmusOrbit);
            double first = MoonLaunchTiming.PadLaunchShiftSeconds(pad, 37.0 * MinmusOrbit, out _, out _);
            for (long k = 0; k <= 100; k++)
            {
                MoonWindow w = t.WindowAt(k);
                double shift = first + k * Synodic + w.LaunchOffsetSeconds;
                Assert.Equal(Math.Round(shift / day), shift / day, 6);
                Assert.Equal(0.0, w.WaitSeconds);
                Assert.Equal(w.LaunchOffsetSeconds, w.DepartureOffsetSeconds);
                double wanted = 37.0 * MinmusOrbit + k * Synodic + Timing(100000.0).LaunchOffsetSeconds(k);
                Assert.True(Math.Abs(shift - wanted) <= day / 2.0 + 1e-3);
                Assert.True(t.TryResolveWindow(k * Synodic + w.LaunchOffsetSeconds + 1e-3, out long at) && at == k);
            }
            Assert.Contains(" padDay=40400.0s parkOrbit=none", t.Describe());
            ReaimWindowPlanner.ReaimWindowSchedule P(MoonPadWait p) => MoonLaunchPlanner.Plan(
                "Minmus", MinmusOrbit, 9203544.6, 17315400.1, 900000.0, 5900000.0, 0.0, 0.0, 1000.0, 7000000.0, 7000000.0, p);
            Assert.True(P(MoonPadWait.WithoutParking(day, 20000.0, "none")).Valid);
            Assert.False(P(MoonPadWait.WithoutParking(0.0, 20000.0, "none")).Valid);
        }

        [Fact]
        public void Plan_WithAPad_KeepsRoomForTheWait_AndRefusesADegenerateOne()
        {
            const double spanStart = 1000.0, dep = 900000.0, tof = 5900000.0, end = 7000000.0, day = 40400.0, park = 3000.0;
            const double kerbinYear = 9203544.6, dunaYear = 17315400.1, exit = 20000.0;
            ReaimWindowPlanner.ReaimWindowSchedule P(double endUT, MoonPadWait pad, double before = 0.0, double after = 0.0)
                => MoonLaunchPlanner.Plan("Minmus", MinmusOrbit, kerbinYear, dunaYear, dep, tof, before, after, spanStart, endUT, endUT, pad);
            var good = new MoonPadWait(day, park, 15000.0, exit);
            ReaimWindowPlanner.ReaimWindowSchedule s = P(end, good, 700.0, 700.0);
            Assert.True(s.Valid);
            Assert.True(s.FirstDepartureUT >= end);
            for (long k = 0; k <= 20; k++)
            {
                double days = (s.PhaseAnchorUT + k * s.CadenceSeconds + s.MoonLaunch.LaunchOffsetSeconds(k) - spanStart) / day;
                Assert.Equal(Math.Round(days), days, 6);
                Assert.Equal(s.PhaseAnchorUT + k * s.CadenceSeconds + s.MoonLaunch.LaunchOffsetSeconds(k) + s.MoonLaunch.WindowAt(k).WaitSeconds
                    + (dep - spanStart) - 700.0, s.DepartureUTForWindow(k), 3);
            }
            // A span that leaves the moon's orbit of room but not the wait's skips a window.
            double tight = spanStart + s.SynodicPeriodSeconds - MinmusOrbit - (1 + 2 * MoonPadWait.MaxExtraDays) * day;
            Assert.Equal(s.SynodicPeriodSeconds, P(tight, null).CadenceSeconds, 3);
            Assert.Equal(2.0 * s.SynodicPeriodSeconds, P(tight, good).CadenceSeconds, 3);
            foreach (MoonPadWait bad in new[]
            {
                new MoonPadWait(0.0, park, 15000.0, exit), new MoonPadWait(double.NaN, park, 15000.0, exit),
                new MoonPadWait(day, 0.0, 15000.0, exit), new MoonPadWait(day, park, 3500.0, exit), new MoonPadWait(day, park, 25000.0, exit),
            })
                Assert.False(P(end, bad).Valid);
            Assert.False(P(end, good, 800.0, 700.0).Valid); // something cut before the exit
        }

        // The revolution the wait repeats: one recorded piece that closes on itself, the last there is;
        // else pieces of the same orbit; never an open arc, another body, or a stretch after the exit.
        [Fact]
        public void FindParkingRevolution_TakesTheLastWholeOne()
        {
            var bodies = new MoonLaunchBodies();
            const double a = 100000.0;
            double t = ReaimLoiterCompressor.OrbitalPeriod(a, bodies.GravParameter("Minmus"));
            OrbitSegment P(double from, double to, double sma = a, string body = "Minmus")
                => new OrbitSegment { bodyName = body, startUT = from * t, endUT = to * t, semiMajorAxis = sma, eccentricity = 0.001 };
            bool Find(out double end, out double period, params OrbitSegment[] segs)
                => MissionLoopUnitBuilder.FindParkingRevolution(segs, "Minmus", 10.0 * t, bodies.GravParameter, null, out period, out end);
            Assert.True(Find(out double e, out double p, P(0, 3.2), P(3.2, 4.4), P(4.4, 10, -a), P(10, 20, 1e7, "Kerbin")));
            Assert.Equal(4.4 * t, e, 6);
            Assert.Equal(t, p, 6);
            Assert.True(Find(out e, out _, P(0, 3.2), P(3.2, 3.9), P(4.4, 10, -a)));
            Assert.Equal(3.2 * t, e, 6);
            Assert.True(Find(out e, out _, P(0, 0.7), P(0.75, 1.6, a * 1.0005), P(4.4, 10, -a)));
            Assert.Equal(1.6 * t, e, 6);
            Assert.False(Find(out _, out _, P(0, 0.7), P(0.7, 1.6, a * 1.02), P(4.4, 10, -a))); // two orbits, half of each
            Assert.False(Find(out _, out _, P(0, 0.9), P(4.4, 10, -a)));
            Assert.False(Find(out _, out _, P(0, 0.9), P(11, 14)));
        }

        // Step 6 of the plan, closed on these numbers: what waiting at Kerbin for the best day would give
        // the one recorded flight that has an orbit there. The transfer drawn gets a little closer to the
        // recorded one; the turn between the recorded escape and the new leg, the bend the player sees at
        // Kerbin's edge, does not get smaller, because it comes from where the window falls round the Sun.
        [Fact]
        public void WaitingAtKerbinForTheBestDay_WouldNotRemoveTheBend()
        {
            OrbitArrivalTurnFixtureTests.LoadedUnit u = OrbitArrivalTurnFixtureTests.BuildUnit("minmus-kpark-duna-recorded");
            double tof = u.Plan.RecordedTransferTofSeconds, rec = u.Plan.RecordedDepartureUT;
            Assert.True(MoonLaunchFixture.Transfer("Kerbin", "Duna", rec, tof, out Vector3d recDep, out Vector3d recArr));
            double Angle(Vector3d a, Vector3d b) => Math.Acos(Math.Max(-1.0, Math.Min(1.0,
                Vector3d.Dot(MoonLaunchFixture.Unit(a), MoonLaunchFixture.Unit(b))))) * 180.0 / Math.PI;
            double worstDep = 0.0, worstArr = 0.0, sumDep = 0.0, now = 0.0, best = 0.0, worstNow = 0.0, worstBest = 0.0;
            for (long k = 0; k <= LastWindow; k++)
            {
                double flown = u.Schedule.DepartureUTForWindow(k), ideal = flown - u.Unit.MoonLaunch.OffBestSeconds(k);
                Assert.True(MoonLaunchFixture.Transfer("Kerbin", "Duna", flown, tof, out Vector3d fd, out Vector3d fa));
                Assert.True(MoonLaunchFixture.Transfer("Kerbin", "Duna", ideal, tof, out Vector3d id, out Vector3d ia));
                double extra = MoonLaunchFixture.Len(fd) - MoonLaunchFixture.Len(id);
                worstDep = Math.Max(worstDep, Math.Abs(extra)); sumDep += Math.Abs(extra);
                worstArr = Math.Max(worstArr, Math.Abs(MoonLaunchFixture.Len(fa) - MoonLaunchFixture.Len(ia)));
                double bf = Angle(recDep, fd), bi = Angle(recDep, id);
                now += bf / (LastWindow + 1); best += bi / (LastWindow + 1);
                worstNow = Math.Max(worstNow, bf); worstBest = Math.Max(worstBest, bi);
                output.WriteLine(string.Format(IC, "  {0}: off {1:F1} d, speed {2:F0} against {3:F0} m/s, bend {4:F0} against {5:F0} deg", k,
                    u.Unit.MoonLaunch.OffBestSeconds(k) / KerbinDay, MoonLaunchFixture.Len(fd), MoonLaunchFixture.Len(id), bf, bi));
            }
            List<ReaimLoiterCompressor.LoiterRun> runs = u.Committed.SelectMany(r => ReaimLoiterCompressor.DetectRuns(
                r.OrbitSegments, new MoonLaunchBodies().GravParameter)).Where(r => r.BodyName == "Kerbin").ToList();
            foreach (ReaimLoiterCompressor.LoiterRun r in runs)
                output.WriteLine(string.Format(IC, "Kerbin orbit: {0} revs of {1:F0} s, up to {2:F0} more to wait a Minmus orbit out", r.WholeRevs, r.PeriodSeconds, MinmusOrbit / r.PeriodSeconds));
            output.WriteLine(string.Format(IC, "speed off by {0:F0} m/s at worst ({1:F0} mean) leaving, {2:F0} arriving; bend {3:F0} deg mean {4:F0} worst now, {5:F0} mean {6:F0} worst on the best day",
                worstDep, sumDep / (LastWindow + 1), worstArr, now, worstNow, best, worstBest));
            Assert.True(best > now - 5.0);
        }

        [Fact]
        public void Plan_CutsAtThePlanet_KeepTheMoonExact_AndTheLongSpanTakesTheNextMultiple()
        {
            const double spanStart = 1000.0, dep = 900000.0, end = 7000000.0, tof = 5900000.0;
            const double kerbinYear = 9203544.6, dunaYear = 17315400.1, cutAfterMoon = 200000.0;
            ReaimWindowPlanner.ReaimWindowSchedule s = MoonLaunchPlanner.Plan(
                "Minmus", MinmusOrbit, kerbinYear, dunaYear, dep, tof, cutAfterMoon, cutAfterMoon, spanStart, end, end);
            Assert.True(s.Valid);
            Assert.Equal(s.SynodicPeriodSeconds, s.CadenceSeconds);
            Assert.True(s.FirstDepartureUT >= end);
            for (long k = 0; k <= 20; k++)
            {
                // The launch itself is whole orbits from the recorded one: nothing is cut before the exit.
                double launch = s.PhaseAnchorUT + k * s.CadenceSeconds + s.MoonLaunch.LaunchOffsetSeconds(k);
                double orbits = (launch - spanStart) / MinmusOrbit;
                Assert.Equal(Math.Round(orbits), orbits, 6);
                Assert.Equal(launch + (dep - spanStart) - cutAfterMoon, s.DepartureUTForWindow(k), 3);
            }
            // One moon orbit of room is part of the cadence: a span that only just fits the window skips one.
            double longEnd = spanStart + s.SynodicPeriodSeconds - MinmusOrbit / 2;
            ReaimWindowPlanner.ReaimWindowSchedule two = MoonLaunchPlanner.Plan(
                "Minmus", MinmusOrbit, kerbinYear, dunaYear, dep, tof, 0.0, 0.0, spanStart, longEnd, longEnd);
            Assert.Equal(2.0 * two.SynodicPeriodSeconds, two.CadenceSeconds, 3);
            Assert.False(MoonLaunchPlanner.Plan("Minmus", double.NaN, kerbinYear, dunaYear, dep, tof, 0, 0, spanStart, end, end).Valid);
        }

        private static PhaseConstraint C(ConstraintKind kind, string body)
            => new PhaseConstraint { Kind = kind, BodyName = body };

        [Fact]
        public void DecideDecline_NamesTheFirstPartThatNeedsItsOwnTime()
        {
            bool padDay;
            string D(double span, double line, string moon, double rot, out bool ground, params PhaseConstraint[] cs)
                => MoonLaunchPlanner.DecideDecline(span, line, moon, "Kerbin", "Duna", 138984.377, rot, cs,
                    body => body == "Ike" ? "Duna" : body == "Mun" || body == "Minmus" ? "Kerbin" : "Sun", out ground, out padDay);
            Assert.Null(D(10, 10, "Mun", 138984.377, out bool g, C(ConstraintKind.Orbital, "Duna"), C(ConstraintKind.Orbital, "Kerbin")));
            Assert.False(g);
            Assert.Null(D(10, 10, "Mun", 138984.377, out g, C(ConstraintKind.Rotation, "Mun")));
            Assert.True(g);
            Assert.False(padDay);
            Assert.Null(D(10, 10, "Minmus", 40400, out g, C(ConstraintKind.Rotation, "Minmus")));
            Assert.True(g && padDay);
            Assert.Equal(MoonLaunchPlanner.DeclineEarlierFlight, D(0, 10, "Mun", 1, out _));
            // What waits at the target is timed by the arrival, the ground, a station and a moon there alike.
            Assert.Null(D(10, 10, "Mun", 1, out g, C(ConstraintKind.VesselOrbital, "Duna"), C(ConstraintKind.Rotation, "Duna"),
                C(ConstraintKind.Orbital, "Ike"), C(ConstraintKind.Rotation, "Ike")));
            Assert.False(g);
            // A station or the planet's ground on the way is timed by nothing, so it is no reason either.
            Assert.Null(D(10, 10, "Mun", 1, out g, C(ConstraintKind.VesselOrbital, "Kerbin"), C(ConstraintKind.VesselOrbital, "Mun"),
                C(ConstraintKind.VesselOrbital, "Ike"), C(ConstraintKind.Rotation, "Kerbin")));
            Assert.False(g);
            Assert.Equal("timed-to-Minmus", D(10, 10, "Mun", 1, out _, C(ConstraintKind.Orbital, "Minmus")));
        }

        // catches: a landing or an aerocapture the constraints do not name, looped by whole moon orbits
        // over ground that has turned away.
        [Theory]
        [InlineData(SegmentEnvironment.Atmospheric, 200.0, true)]
        [InlineData(SegmentEnvironment.Approach, 200.0, true)]
        [InlineData(SegmentEnvironment.SurfaceMobile, 200.0, true)]
        [InlineData(SegmentEnvironment.SurfaceStationary, 200.0, true)]
        [InlineData(SegmentEnvironment.Approach, 100.0, false)]
        [InlineData(SegmentEnvironment.ExoPropulsive, 200.0, false)]
        [InlineData(SegmentEnvironment.ExoBallistic, 200.0, false)]
        public void HasAirOrGroundPartAfter_LooksPastTheMoonExitOnly(SegmentEnvironment env, double endUT, bool found)
        {
            var rec = new Recording();
            rec.TrackSections.Add(new TrackSection { environment = env, startUT = 50.0, endUT = endUT });
            var list = new List<Recording> { null, rec };
            Assert.Equal(found, MissionLoopUnitBuilder.HasAirOrGroundPartAfter(list, new[] { 0, 1, 7 }, 100.0, body => false));
            Assert.False(MissionLoopUnitBuilder.HasAirOrGroundPartAfter(list, new[] { 0, 1, 7 }, 100.0, body => true));
        }

        private static OrbitSegment Seg(string body, double from, double to)
            => new OrbitSegment { bodyName = body, startUT = from, endUT = to, semiMajorAxis = 1.5e10, eccentricity = 0.2 };

        [Theory]
        [InlineData("Mun Kerbin Sun Duna", true, null)]
        [InlineData("Kerbin Sun Duna", false, null)]
        [InlineData("Kerbin Mun Kerbin Sun Duna", false, null)]
        [InlineData("Mun Kerbin", false, ReaimClassifier.MissingHeliocentricLegReason)]
        [InlineData("Mun Kerbin Mun Kerbin Sun Duna", false, "comes back to the launch moon")]
        [InlineData("Minmus Kerbin Mun Kerbin Sun Duna", false, "passes Mun before leaving the planet")]
        [InlineData("Mun", false, "never leaves the moon for its planet")]
        public void Classify_ReadsAMoonThenItsPlanetThenTheSun(string bodies, bool found, string reason)
        {
            string[] names = bodies.Split(' ');
            var segs = names.Select((b, i) => Seg(b, i * 1000.0, (i + 1) * 1000.0)).ToList();
            MoonLaunchShape s = ReaimClassifier.ClassifyMoonLaunch(segs, new MoonLaunchBodies());
            Assert.Equal(found, s.Found);
            Assert.Equal(reason, s.Reason);
            if (!found) return;
            Assert.Equal("Mun", s.LaunchMoon);
            Assert.Equal("Kerbin", s.Plan.LaunchBody);
            Assert.Equal(1000.0, s.MoonExitUT);
        }

        [Fact]
        public void Digest_MovesWithTheMoonTiming_AndOnlyThen()
        {
            var plan = new ReaimMissionPlan { Supported = true, LaunchBody = "Kerbin", TargetBody = "Duna" };
            var sched = new ReaimWindowPlanner.ReaimWindowSchedule { Valid = true, CadenceSeconds = Synodic };
            var segs = new List<OrbitSegment> { Seg("Sun", 0, 1) };
            ulong plain = ReaimWindowDigest.Compute(segs, plan, sched);
            sched.MoonLaunch = Timing(5.0);
            ulong moon = ReaimWindowDigest.Compute(segs, plan, sched);
            sched.MoonLaunch = Timing(6.0);
            Assert.NotEqual(plain, moon);
            Assert.NotEqual(moon, ReaimWindowDigest.Compute(segs, plan, sched));
            // Every number of a pad wait moves it too.
            var seen = new HashSet<ulong> { moon };
            foreach (MoonLaunchTiming t in new[]
            {
                new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 5.0, new MoonPadWait(40400, 3000, 5000, 9000), MinmusOrbit),
                new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 5.0, new MoonPadWait(40400, 3000, 5000, 9000), 2 * MinmusOrbit),
                new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 5.0, new MoonPadWait(40401, 3000, 5000, 9000), MinmusOrbit),
                new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 5.0, new MoonPadWait(40400, 3001, 5000, 9000), MinmusOrbit),
                new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 5.0, new MoonPadWait(40400, 3000, 5001, 9000), MinmusOrbit),
                new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 5.0, new MoonPadWait(40400, 3000, 5000, 9001), MinmusOrbit),
                new MoonLaunchTiming("Minmus", MinmusOrbit, Synodic, 5.0, new MoonPadWait(40400, 3000, 5000, 9000, 1000), MinmusOrbit),
            })
            {
                sched.MoonLaunch = t;
                Assert.True(seen.Add(ReaimWindowDigest.Compute(segs, plan, sched)));
            }
        }

        private static bool Clock(GhostPlaybackLogic.LoopUnit unit, double ut, out double loopUT, out long cycle, out bool tail)
        {
            GhostPlaybackLogic.SpanLoopFrame f = GhostPlaybackLogic.ComputeSpanLoopFrame(
                ut, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT, unit.CadenceSeconds,
                unit.RelaunchSchedule, unit.LoiterCuts, moonLaunch: unit.MoonLaunch);
            loopUT = f.LoopUT; cycle = f.CycleIndex; tail = f.IsInInterCycleTail;
            Assert.Equal(f.Resolved, GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double same, out long sameCycle));
            Assert.Equal(loopUT, same);
            Assert.Equal(cycle, sameCycle);
            return f.Resolved;
        }

        private static void AssertClock(GhostPlaybackLogic.LoopUnit unit, double liveUT, double recordedUT, long window)
        {
            Assert.True(Clock(unit, liveUT, out double loopUT, out long cycle, out bool tail));
            Assert.Equal(window, cycle);
            Assert.False(tail);
            Assert.Equal(recordedUT, loopUT, 2);
        }
    }
}
