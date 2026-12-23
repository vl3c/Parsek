using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// What a rebuild of a station ladder chain may do to its launches, told apart by the game UT of
    /// the build (docs/dev/plans/plan-route-destination-lock.md 4.6 items 3 and 4): a launch that has
    /// flown keeps its cycle, UT, rung and laps; an announced one that no longer lines up is derived
    /// again at or after the build, never in the past. Lane LSD-12's two orbits and transfer. Pure.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderRebuildClockTests : IDisposable
    {
        private const double UT0 = 1044.95, TS = 1957.265, TD = 1894.24, Tol = TD * 3.0 / 360.0;
        private const double Span = 2674.77 - UT0, Lap = 1925.44, BaseUT = UT0 + 4 * TS;
        private readonly List<string> logLines = new List<string>();

        public StationLadderRebuildClockTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionPeriodicity.SuppressLogging = false;
        }

        private static PhaseConstraint Station(StationRole role, double period, double bias, double tolerance, uint pid)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = period,
                PhaseOffsetSeconds = 1133.18, AnchorVesselPid = pid, StationLocked = true,
                LivePhaseBiasSeconds = bias, StationToleranceSeconds = tolerance, Role = role,
            };
        }

        private static readonly StationLadderCoast Coast = new StationLadderCoast
        {
            StartUT = 1152.47, EndUT = 2022.99, PeriodSeconds = Lap, RecordedLaps = 0, SpanSeconds = Span, HoldUT = 1587.73,
        };

        private static MissionRelaunchSchedule Build(double biasD, double now = double.NaN,
            StationLadderBase chainBase = default, IReadOnlyList<StationCommittedLaunch> pins = null,
            double floor = 7360.0, double biasS = 0.0, bool laps = true)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                new List<PhaseConstraint>
                {
                    Station(StationRole.Destination, TD, biasD, Tol, 200u),
                    Station(StationRole.Origin, TS, biasS, TS * 3.0 / 360.0, 100u),
                },
                Support.Supported, UT0, floor, null, out MissionRelaunchSchedule s, Span,
                committedLaunches: pins, ladderBase: chainBase, ladderTag: "m-clock", ladderCoast: laps ? Coast : null,
                ladderBuildUT: now));
            return s;
        }

        private static StationLadderBase At(LadderLaunch l) => new StationLadderBase
        {
            Set = true, Cycle = l.Cycle, LaunchUT = l.LaunchUT, Rung = l.Rung, Laps = l.Laps, CoastLapSeconds = l.CoastLapSeconds,
        };

        private static readonly StationLadderBase FirstRun = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = BaseUT, Rung = 1 };

        private static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "cycle " + cycle + " resolves");
            return l;
        }

        private static void AssertSameLaunch(LadderLaunch was, LadderLaunch now, string where)
        {
            Assert.True(was.Cycle == now.Cycle && was.LaunchUT == now.LaunchUT && was.Rung == now.Rung && was.Laps == now.Laps,
                $"{where}: cycle {was.Cycle} at {was.LaunchUT:F2} rung {was.Rung} laps {was.Laps} became " +
                $"cycle {now.Cycle} at {now.LaunchUT:F2} rung {now.Rung} laps {now.Laps}");
        }

        // catches: the scan of a let-go launch starting at the run before it. Both cases showed a
        // ship in mid-flight and owed its cargo at once: 59763 became 57805, 67592 became 10831.
        [Theory]
        [InlineData(19.0, 1.0, 59763.0, 57805.0)]
        [InlineData(1599.5, -5.0, 67592.0, 10831.0)]
        public void ALetGoLaunch_IsDerivedAgainAfterTheBuild(double biasD, double delta, double announced, double fromThePast)
        {
            MissionRelaunchSchedule a = Build(biasD, chainBase: FirstRun);
            Assert.InRange(Get(a, 1).LaunchUT, announced - 5.0, announced + 5.0);
            // Without the build's clock the chain starts over from the run before.
            Assert.InRange(Get(Build(biasD + delta, chainBase: FirstRun, pins: a.ResolvedStationLaunches), 1).LaunchUT,
                fromThePast - 5.0, fromThePast + 5.0);
            foreach (double now in new[] { BaseUT + 1.0, BaseUT + 0.4 * (announced - BaseUT), announced - 60.0 })
            {
                MissionRelaunchSchedule b = Build(biasD + delta, now, FirstRun, a.ResolvedStationLaunches);
                Assert.Equal(BaseUT, Get(b, 0).LaunchUT);
                Assert.True(Get(b, 1).LaunchUT >= now - 1e-6, $"now {now:F2}: cycle 1 at {Get(b, 1).LaunchUT:F2}");
                Assert.Equal(LadderLaunchSource.Scan, Get(b, 1).Source);
            }
            Assert.Contains(logLines, l => l.Contains("commitment released") && l.Contains("cycle=1"));
        }

        // Every bias of the destination in 12 s steps, six changes of the reading, the build at four
        // instants of the chain and the route's record up to two runs behind (runs still owed).
        // Launches that flew are the same ones under the same cycles, every other one is after the
        // build, and an unchanged reading gives the same chain back with or without its
        // announced launches.
        [Fact]
        public void Sweep_FlownLaunchesStay_AndNoOtherIsBeforeTheBuild()
        {
            ParsekLog.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            int cases = 0, letGo = 0, gone = 0, owed = 0;
            for (double bias = -940.0; bias < 940.0; bias += 12.0)
            {
                MissionRelaunchSchedule a = Build(bias, chainBase: FirstRun);
                var was = Enumerable.Range(0, 8).Select(c => Get(a, c)).ToArray();
                foreach (double delta in new[] { -300.0, -5.0, -1.0, 0.0, 1.0, 40.0 })
                foreach (int newest in new[] { 0, 2 })
                foreach (double part in new[] { 0.05, 0.97 })
                {
                    double now = was[newest].LaunchUT + part * (was[newest + 1].LaunchUT - was[newest].LaunchUT);
                    MissionRelaunchSchedule b = Build(bias + delta, now, FirstRun, a.ResolvedStationLaunches);
                    string where = $"bias {bias} delta {delta} now {now:F2}";
                    cases++;
                    for (int c = 0; c <= newest; c++)
                        AssertSameLaunch(was[c], Get(b, c), where);
                    owed += newest;
                    double before = was[newest].LaunchUT;
                    for (int c = newest + 1; c < 8; c++)
                    {
                        LadderLaunch l = Get(b, c);
                        Assert.True(l.LaunchUT >= now - 1e-6 && l.LaunchUT > before, $"{where}: cycle {c} at {l.LaunchUT:F2}");
                        before = l.LaunchUT;
                        if (delta == 0.0)
                            AssertSameLaunch(was[c], l, where);
                    }
                    if (Get(b, newest + 1).Source == LadderLaunchSource.Scan)
                    {
                        letGo++;
                        if (Get(Build(bias + delta, double.NaN, At(was[newest])), newest + 1).LaunchUT < now)
                            gone++;
                    }
                    // The route's own base with no announced launch at all.
                    MissionRelaunchSchedule bare = Build(bias + delta, now, At(was[newest]));
                    Assert.True(Get(bare, newest + 1).LaunchUT >= now - 1e-6, where);
                    if (delta == 0.0)
                        AssertSameLaunch(was[newest + 1], Get(bare, newest + 1), where + " no pins");
                }
            }
            // The sweep holds the defect: launches let go whose old scan lands in the past.
            Assert.True(cases > 3000 && letGo > 500 && gone > 200 && owed > 1000, $"{cases} {letGo} {gone} {owed}");
        }

        // catches: the clock floor swallowing the runs a jump over the whole announced list
        // owes. The list has flown, so the chain goes on from its last launch at its own times.
        [Fact]
        public void AJumpPastEveryAnnouncedLaunch_OwesTheRunsAfterThem()
        {
            MissionRelaunchSchedule a = Build(19.0, chainBase: FirstRun);
            int announced = a.ResolvedStationLaunches.Count;
            LadderLaunch last = Get(a, announced - 1);
            List<StationCommittedLaunch> pins = a.ResolvedStationLaunches.ToList();
            double now = last.LaunchUT + 500000.0;
            MissionRelaunchSchedule b = Build(24.0, now, FirstRun, pins);
            for (int c = 0; c < announced; c++)
                AssertSameLaunch(Get(a, c), Get(b, c), "announced");
            Assert.True(b.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch newest));
            Assert.True(newest.Cycle > announced + 5, "newest cycle " + newest.Cycle);
            Assert.True(now - newest.LaunchUT < 100000.0);
            Assert.Equal(Get(Build(24.0, double.NaN, At(last)), announced).LaunchUT, Get(b, announced).LaunchUT);
        }

        // A jump over the first two announced launches: they flew, the third did not and is let go.
        [Fact]
        public void AJumpPastSomeAnnouncedLaunches_KeepsThoseAndDerivesTheRestAhead()
        {
            MissionRelaunchSchedule a = Build(19.0, chainBase: FirstRun);
            double now = Get(a, 2).LaunchUT + 10.0;
            MissionRelaunchSchedule b = Build(400.0, now, FirstRun, a.ResolvedStationLaunches);
            AssertSameLaunch(Get(a, 1), Get(b, 1), "flown");
            AssertSameLaunch(Get(a, 2), Get(b, 2), "flown");
            Assert.True(Get(b, 3).LaunchUT >= now);
            Assert.Equal(LadderLaunchSource.Scan, Get(b, 3).Source);
        }

        // catches: the 2 Kerbin days counted from the build. A run that found nothing in them flies
        // at once for the destination; a build a moment before it leaves would see a line-up
        // further on and wait half a day instead.
        [Fact]
        public void TheWaitIsCountedFromTheDueTime_NotFromTheBuild()
        {
            ParsekLog.SuppressLogging = true;
            MissionPeriodicity.SuppressLogging = true;
            int slid = 0;
            for (double bias = -940.0; bias < 940.0; bias += 4.0)
            {
                LadderLaunch was = Get(Build(bias, chainBase: FirstRun, laps: false), 1);
                double now = was.LaunchUT - 5.0;
                if (was.Rung != 4 || now < was.DueUT)
                    continue;
                AssertSameLaunch(was, Get(Build(bias, now, FirstRun, laps: false), 1), "bias " + bias);
                if (Get(Build(bias, chainBase: FirstRun, floor: now, laps: false), 1).Rung == 1)
                    slid++;
            }
            Assert.True(slid > 0);
        }

        // Going back in time (F9, revert, rewind): the save's base and announced launch, and the
        // earlier clock. Nothing of the later build is left in the result.
        [Fact]
        public void AnEarlierClock_DerivesFromThatClock()
        {
            MissionRelaunchSchedule a = Build(19.0, chainBase: FirstRun);
            StationCommittedLaunch next = a.ResolvedStationLaunches[1];
            next.GridOriginKnown = false;
            double early = BaseUT + 9000.0, late = BaseUT + 49900.0;
            double fromLate = Get(Build(20.0, late, FirstRun, new[] { next }), 1).LaunchUT;
            double fromEarly = Get(Build(20.0, early, FirstRun, new[] { next }), 1).LaunchUT;
            Assert.True(fromLate >= late);
            Assert.InRange(fromEarly, early, late);
        }

        // The route was stopped through a launch and started again: the floor is the restart, and the
        // old chain's launches (this session still has them) are not runs of the new one.
        [Fact]
        public void ARestartedRoute_DoesNotTakeTheOldChainsLaunches()
        {
            MissionRelaunchSchedule a = Build(19.0);
            double restart = Get(a, 2).LaunchUT + 100.0;
            MissionRelaunchSchedule b = Build(24.0, restart + 1.0, pins: a.ResolvedStationLaunches, floor: restart);
            Assert.Equal(0, b.LadderFirstCycle);
            for (int c = 0; c < 6; c++)
                Assert.True(Get(b, c).LaunchUT >= restart + 1.0);
        }

        // The route waits for its first run: let go, it is still ahead of the build.
        [Fact]
        public void TheFirstRun_LetGo_IsStillAhead()
        {
            MissionRelaunchSchedule a = Build(1599.5, floor: BaseUT + Span);
            LadderLaunch first = Get(a, 0);
            double now = first.LaunchUT - 300.0;
            Assert.True(Get(Build(1594.5, floor: BaseUT + Span), 0).LaunchUT < now);
            MissionRelaunchSchedule b = Build(1594.5, now, pins: a.ResolvedStationLaunches, floor: BaseUT + Span);
            Assert.Equal(0, Get(b, 0).Cycle);
            Assert.True(Get(b, 0).LaunchUT >= now);
        }

        // A save with two runs still owed knows its base (cycle 0) and the next launch (cycle 3): the
        // two between have flown, and the announced one keeps its cycle.
        [Fact]
        public void ALoadWithRunsStillOwed_KeepsTheAnnouncedCycle()
        {
            MissionRelaunchSchedule a = Build(19.0, chainBase: FirstRun);
            double now = Get(a, 2).LaunchUT + 10.0;
            MissionRelaunchSchedule b = Build(19.0, now, FirstRun, new[] { a.ResolvedStationLaunches[3] });
            for (int c = 0; c < 5; c++)
                AssertSameLaunch(Get(a, c), Get(b, c), "owed");
            Assert.Equal(LadderLaunchSource.Commitment, Get(b, 3).Source);
        }

        // A base derived from cursors that counted another clock (a station was away): at most that one
        // run is owed, whatever an earlier ladder build announced under the same cycles.
        [Fact]
        public void ADerivedBase_TakesNoFlownLaunchOfAnEarlierChain()
        {
            MissionRelaunchSchedule a = Build(19.0, chainBase: FirstRun);
            double now = Get(a, 2).LaunchUT + 10.0;
            StationLadderBase derived = FirstRun;
            derived.Derived = true;
            Assert.True(Get(Build(19.0, now, derived, a.ResolvedStationLaunches), 1).LaunchUT >= now);
            Assert.True(Get(Build(19.0, now, derived), 1).LaunchUT >= now);
        }

        // An announced launch a grid shift would put just before the build is not started late.
        [Fact]
        public void AnAnnouncedLaunchShiftedBehindTheBuild_IsLetGo()
        {
            MissionRelaunchSchedule a = Build(0.0, chainBase: FirstRun);
            double now = Get(a, 1).LaunchUT - 0.5;
            MissionRelaunchSchedule b = Build(2.0, now, FirstRun, a.ResolvedStationLaunches, biasS: 2.0);
            Assert.True(Get(b, 1).LaunchUT >= now);
            Assert.Contains(logLines, l => l.Contains("commitment released") && l.Contains("before the build at"));
        }
    }
}
