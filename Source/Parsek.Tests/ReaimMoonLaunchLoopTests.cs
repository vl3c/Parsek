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

        // A supply route counts its deliveries on the clock it was made with, and a player who forces the
        // recorded flight gets it: both keep the unit they had before moon launches were timed.
        // catches: a declined mission that is moved off its old clock, or that loses its log line.
        [Theory]
        [InlineData("minmus-duna-recorded", false)]
        [InlineData("minmus-kpark-duna-recorded", true)]
        [InlineData("mun-duna-recorded", false)]
        public void ARouteMission_AndAForcedFaithfulOne_KeepTheOldUnit(string fixture, bool aimedAsAKerbinLaunch)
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
            GhostPlaybackLogic.LoopUnit route = Build("3f6e-backing", false);
            Assert.True(StationLoopCancel.IsRouteBackingMissionId("3f6e-backing"));
            Assert.Null(route.MoonLaunch);
            Assert.Equal(aimedAsAKerbinLaunch, route.IsReaim);
            Assert.Contains(logLines, l => l.Contains("keeps today's look: reason=" + MoonLaunchPlanner.DeclineRoute));
            if (aimedAsAKerbinLaunch)
            {
                Assert.Contains(logLines, l => l.Contains("PAD-ALIGN launch to Kerbin rotation"));
                Assert.Equal(19653076.0, route.CadenceSeconds, 0);
            }
            else
            {
                Assert.Equal(route.SpanEndUT - route.SpanStartUT, route.CadenceSeconds, 3);
                Assert.Equal(route.SpanEndUT, route.PhaseAnchorUT, 3);
            }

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
            string D(bool route, double span, double line, string moon, double rot, out bool ground, params PhaseConstraint[] cs)
                => MoonLaunchPlanner.DecideDecline(route, span, line, moon, "Kerbin", "Duna", 138984.377, rot, cs, out ground, out padDay);
            Assert.Null(D(false, 10, 10, "Mun", 138984.377, out bool g, C(ConstraintKind.Orbital, "Duna"), C(ConstraintKind.Orbital, "Kerbin")));
            Assert.False(g);
            Assert.Null(D(false, 10, 10, "Mun", 138984.377, out g, C(ConstraintKind.Rotation, "Mun")));
            Assert.True(g);
            Assert.False(padDay);
            Assert.Null(D(false, 10, 10, "Minmus", 40400, out g, C(ConstraintKind.Rotation, "Minmus")));
            Assert.True(g && padDay);
            Assert.Equal(MoonLaunchPlanner.DeclineRoute, D(true, 10, 10, "Mun", 1, out _));
            Assert.Equal(MoonLaunchPlanner.DeclineEarlierFlight, D(false, 0, 10, "Mun", 1, out _));
            Assert.Equal(MoonLaunchPlanner.DeclineStation, D(false, 10, 10, "Mun", 1, out _, C(ConstraintKind.VesselOrbital, "Duna")));
            Assert.Equal("surface-part-at-Duna", D(false, 10, 10, "Mun", 1, out _, C(ConstraintKind.Rotation, "Duna")));
            Assert.Equal("timed-to-Ike", D(false, 10, 10, "Mun", 1, out _, C(ConstraintKind.Orbital, "Ike")));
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
            Assert.Equal(found, MissionLoopUnitBuilder.HasAirOrGroundPartAfter(list, new[] { 0, 1, 7 }, 100.0));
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
