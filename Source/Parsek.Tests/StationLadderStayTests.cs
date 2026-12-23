using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The docked wait at the destination of a round trip between two orbiting stations
    /// (docs/dev/plans/plan-route-instant-docks.md step 3): every run leaves out the most whole
    /// laps that still meet the start station at the return dock. Pure, no fixture; nothing in the
    /// product hands a stay in yet.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderStayTests : IDisposable
    {
        private const double TS = 2000.0;
        private const double Span = 20000.0;
        private const double DockB = 5000.0, StayStart = 5010.0, StayEnd = 15900.0; // 5.4 laps of 2000
        private const double DockA = 19000.0;
        private readonly List<string> logLines = new List<string>();

        public StationLadderStayTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = false;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            MissionPeriodicity.SuppressLogging = false;
        }

        private static PhaseConstraint Station(StationRole role, double period, double meetUT, double bias, double tolerance, uint pid)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                PeriodSeconds = period, PhaseOffsetSeconds = meetUT, AnchorVesselPid = pid,
                StationLocked = true, LivePhaseBiasSeconds = bias, StationToleranceSeconds = tolerance,
                Role = role,
            };
        }

        private static List<PhaseConstraint> RoundTrip(
            double tB = TS, double biasB = 0.0, double tolB = 1.0, double biasBack = 0.0, double tolBack = 1.0, double tA = TS)
        {
            return new List<PhaseConstraint>
            {
                Station(StationRole.Destination, tB, DockB, biasB, tolB, 200u),
                Station(StationRole.Origin, tA, 100.0, 0.0, 5.0, 100u),
                Station(StationRole.Return, tA, DockA, biasBack, tolBack, 100u),
            };
        }

        private static StationLadderStay Stay(double lap = TS, double start = StayStart, double end = StayEnd)
            => new StationLadderStay { StationPid = 200u, StartUT = start, EndUT = end, LapSeconds = lap, SpanSeconds = Span };

        private static StationLadderCoast Coast(double lap = 1990.0)
        {
            return StationLadderCoast.From(new PhasingKnobInput
            {
                RunStartUT = 1000.0, RunEndUT = 1000.0 + 1.5 * lap, PeriodSeconds = lap, RecordedRevs = 1, SpanSeconds = Span,
            }, undockUT: 100.0);
        }

        // A coast of three whole laps that ends before the dock.
        private static StationLadderCoast LongCoast() => StationLadderCoast.From(new PhasingKnobInput
        {
            RunStartUT = 1000.0, RunEndUT = 4900.0, PeriodSeconds = 1290.0, RecordedRevs = 3, SpanSeconds = Span,
        }, undockUT: 100.0);

        private static MissionRelaunchSchedule Build(
            List<PhaseConstraint> constraints, StationLadderStay stay, StationLadderCoast coast = null,
            double minSpacing = 2 * Span, StationLadderBase ladderBase = default,
            IReadOnlyList<StationCommittedLaunch> committed = null, double now = double.NaN)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 30000.0, null, out MissionRelaunchSchedule s,
                minSpacing, committedLaunches: committed, ladderBase: ladderBase, ladderTag: "m-stay",
                ladderCoast: coast, ladderBuildUT: now, ladderStay: stay));
            Assert.True(s.IsStationLadder);
            return s;
        }

        private static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "cycle " + cycle + " resolves");
            return l;
        }

        private static StationLadderInput Input(List<PhaseConstraint> constraints, StationLadderStay stay, StationLadderCoast coast = null)
        {
            Assert.True(StationLadder.TryBuildInput(constraints, 0.0, "t", out StationLadderInput input, coast, stay));
            return input;
        }

        private static double Drawn(MissionRelaunchSchedule s, double ut, out bool tail)
        {
            GhostPlaybackLogic.SpanLoopFrame f =
                GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(ut, s.FirstLaunchUT, 0.0, Span, s, null, 0.0);
            tail = f.IsInInterCycleTail;
            return f.LoopUT;
        }

        private static double Wrap(double x, double p)
        {
            double m = (x % p + p) % p;
            return m > 0.5 * p ? m - p : m;
        }

        // ---------------- how many laps ----------------

        // The plan's table (section 4): docked 1, 2 and 10 Kerbin days, return tolerance 3 degrees
        // of the start station's lap.
        [Theory]
        [InlineData(1957.1, 1894.8, 1, 11, 0)]
        [InlineData(1957.1, 1894.8, 2, 22, 0)]
        [InlineData(1957.1, 1894.8, 10, 113, 94)]
        [InlineData(1958.0, 2349.0, 1, 9, 5)]
        [InlineData(1958.0, 2349.0, 2, 18, 15)]
        [InlineData(1958.0, 2349.0, 10, 91, 25)]
        [InlineData(1958.0, 1957.5, 1, 11, 11)]
        [InlineData(1958.0, 1957.5, 2, 22, 22)]
        [InlineData(1958.0, 1957.5, 10, 110, 32)]
        public void TheMostLapsThatStillMeetTheStartStation(double tA, double tB, int days, long recorded, long left)
        {
            double docked = days * 21600.0;
            var constraints = new List<PhaseConstraint>
            {
                Station(StationRole.Destination, tB, 3000.0, 0.0, tB, 200u),
                Station(StationRole.Origin, tA, 100.0, 40.0, 5.0, 100u),
                Station(StationRole.Return, tA, 3000.0 + docked + 4000.0, 40.0,
                    MissionPeriodicity.ComputeStationToleranceSeconds(tA, double.NaN), 100u),
            };
            StationLadderInput input = Input(constraints, new StationLadderStay
            {
                StationPid = 200u, StartUT = 3000.0, EndUT = 3000.0 + docked, LapSeconds = tB, SpanSeconds = docked + 8000.0,
            });
            Assert.Equal(recorded, input.Stay.RecordedLaps);
            Assert.Equal(left, input.StayLaps);
            Assert.Equal(left * tB, input.StayCutSeconds, 6);
            Assert.Equal(left > 0 ? null : StationLadder.StayNoLapFits, input.StayReason);
        }

        // As recorded the way back misses the start station by 100 s, so the run is never taken on
        // rung 1; each lap of 1950 s left out closes 50 s.
        [Fact]
        public void LapsLeftOut_CanCloseAReturnThatMissedAsRecorded()
        {
            var constraints = RoundTrip(biasBack: -100.0);
            Assert.Equal(4, Get(Build(constraints, default), 0).Rung);
            var s = Build(constraints, Stay(lap: 1950.0));
            LadderLaunch l = Get(s, 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(0.0, l.ReturnErrorSeconds, 6);
            Assert.Equal(0.0, l.DestinationErrorSeconds, 6);
            Assert.Equal(Span - 2 * 1950.0, Timing(s, 0).EffectiveSpanSeconds, 6);
            Assert.Contains(logLines, x => x.Contains("station ladder schedule: mission=m-stay")
                && x.Contains("stay=[5010.00..15900.00 lap=1950.00s recorded=5 skipped=2 why=fits]"));
        }

        private static LaunchTimingEntry Timing(MissionRelaunchSchedule s, long cycle)
        {
            Get(s, cycle);
            Assert.True(s.TryGetLaunchTiming(cycle, out LaunchTimingEntry t), "cycle " + cycle + " has a timing");
            return t;
        }

        [Fact]
        public void AStayThatCannotBeJudged_IsFlownAsRecorded_WithItsReason()
        {
            void Refused(string reason, List<PhaseConstraint> constraints, StationLadderStay stay, StationLadderCoast coast = null)
            {
                StationLadderInput input = Input(constraints, stay, coast);
                Assert.Equal(reason, input.StayReason);
                Assert.Equal(0, input.StayLaps);
                Assert.All(input.Strict, x => Assert.Equal(0.0, x.StayCutSeconds));
                var s = Build(constraints, stay, coast);
                Assert.Equal(0, Get(s, 0).Laps);
                Assert.False(s.TryGetLaunchTiming(0, out _));
                Assert.False(s.LaunchRetimesCoast(0));
                Assert.Contains(logLines, x => x.Contains("skipped=0 why=" + reason + "]"));
            }

            var oneWay = RoundTrip().Take(2).ToList();
            Refused(StationLadder.StayReturnNotTimed, oneWay, Stay());
            var onwards = RoundTrip();
            onwards.Add(Station(StationRole.Destination, TS, 18000.0, 0.0, 1.0, 300u));
            Refused(StationLadder.StayOtherStationAfter, onwards, Stay());
            var again = RoundTrip();
            again.Add(Station(StationRole.Return, TS, 12000.0, 0.0, 1.0, 100u));
            Refused(StationLadder.StayDockInside, again, Stay());
            StationLadderStay elsewhere = Stay();
            elsewhere.StationPid = 300u;
            Refused(StationLadder.StayNotAtDestination, RoundTrip(), elsewhere);
            Refused(StationLadder.StayOverlapsCoast, RoundTrip(), Stay(start: 5010.0), LongerCoast());
            Refused(StationLadder.StayNoLapFits, RoundTrip(), Stay(lap: 1900.0));
            Refused(StationLadder.StayNoLapFits, RoundTrip(), Stay(end: StayStart + 1999.0)); // under one lap
            Refused(StationLadder.StayUnusable, RoundTrip(), Stay(start: double.NaN));
            Refused(StationLadder.StayUnusable, RoundTrip(), Stay(end: StayStart + Span + 1.0));
        }

        private static StationLadderCoast LongerCoast() => StationLadderCoast.From(new PhasingKnobInput
        {
            RunStartUT = 1000.0, RunEndUT = 5100.0, PeriodSeconds = 2000.0, RecordedRevs = 2, SpanSeconds = Span,
        }, undockUT: 100.0);

        // ---------------- the run's clock ----------------

        // Every launch leaves the laps out, the one timed to the destination only (rung 4)
        // included, and the clock, the run length and the dock instants say the same.
        [Theory]
        [InlineData(0.0, 1)]
        [InlineData(300.0, 4)]
        public void EveryLaunch_IsShorter_AndDocksWhenTheClockSaysSo(double biasB, int rung)
        {
            var s = Build(RoundTrip(biasB: biasB), Stay(), minSpacing: Span - 5 * TS);
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, 0.0, Span, Span - 5 * TS, s.FirstLaunchUT,
                Span - 5 * TS, null, s);
            for (long c = 0; c < 5; c++)
            {
                LadderLaunch l = Get(s, c);
                Assert.Equal(rung, l.Rung);
                LaunchTimingEntry t = Timing(s, c);
                Assert.Equal(StayStart, Assert.Single(t.Cuts).StartUT);
                Assert.Equal(0.0, GhostPlaybackLogic.TotalInsertLength(t.Inserts));
                Assert.Equal(Span - 5 * TS, t.EffectiveSpanSeconds, 6);
                Assert.True(s.LaunchRetimesCoast(c));
                Assert.Equal(0.0, s.LadderExtraSeconds(c));
                if (c > 0)
                    Assert.InRange(l.LaunchUT, Get(s, c - 1).LaunchUT + Span - 5 * TS, Get(s, c - 1).LaunchUT + Span - 4 * TS);

                foreach (double dock in new[] { DockB, DockA })
                {
                    double at = dock == DockB ? dock : dock - 5 * TS;
                    Assert.True(RouteLoopClock.TryGetDockInstant(unit, dock, c, l.LaunchUT, l.LaunchUT + Span,
                        out double instant, out DockInstantMethod method, out _));
                    Assert.Equal(DockInstantMethod.Ladder, method);
                    Assert.Equal(l.LaunchUT + at, instant, 6);
                    Assert.Equal(dock, Drawn(s, instant, out bool tail), 5);
                    Assert.False(tail);
                }
                Drawn(s, l.LaunchUT + Span - 5 * TS - 1e-3, out bool before);
                Drawn(s, l.LaunchUT + Span - 5 * TS, out bool after);
                Assert.False(before);
                Assert.True(after || Get(s, c + 1).LaunchUT <= l.LaunchUT + Span - 5 * TS);
            }
        }

        // The ship and the station it is docked to stand still over the cut, and the station the
        // way back meets stands where the recording had it.
        [Fact]
        public void NothingJumpsAtTheCut_AndTheStartStationIsInPlaceAtTheReturn()
        {
            const double tA = 1958.0, tB = 2349.0;
            double end = 4000.0 + 21600.0, back = end + 3000.0, span = back + 1000.0;
            var constraints = new List<PhaseConstraint>
            {
                Station(StationRole.Destination, tB, 3900.0, 0.0, tB, 200u),
                Station(StationRole.Origin, tA, 100.0, 0.0, 5.0, 100u),
                Station(StationRole.Return, tA, back, 0.0, 16.3, 100u),
            };
            var stay = new StationLadderStay { StationPid = 200u, StartUT = 4000.0, EndUT = end, LapSeconds = tB, SpanSeconds = span };
            var s = Build(constraints, stay);
            LadderLaunch l = Get(s, 0);
            LaunchTimingEntry t = Timing(s, 0);
            double cut = Assert.Single(t.Cuts).LengthSeconds;
            Assert.Equal(5 * tB, cut, 6);

            double LoopUT(double phase) => GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
                l.LaunchUT + phase, s.FirstLaunchUT, 0.0, span, s, null, 0.0).LoopUT;
            double last = LoopUT(3999.0), jumps = 0.0;
            for (double phase = 4000.0; phase < span - cut; phase += 1.0)
            {
                double now = LoopUT(phase);
                Assert.True(now > last);
                Assert.Equal(1.0, Math.Abs(Wrap(now - last, tB)), 5);
                jumps += now - last - 1.0;
                last = now;
            }
            Assert.Equal(cut, jumps, 5);
            // The error the ladder reports is the start station's: live phase less recorded phase.
            Assert.Equal(Wrap(l.LaunchUT + (back - cut) - back, tA), l.ReturnErrorSeconds, 5);
            Assert.InRange(Math.Abs(l.ReturnErrorSeconds), 0.0, 16.3);
        }

        // ---------------- with extra laps of the coast ----------------

        // Ten more laps of the way out bring the destination in; the return moves by the same
        // 100 s and stays inside its 150 s.
        [Fact]
        public void ExtraLapsAndTheShortenedWait_AreIndependentPartsOfOneRun()
        {
            const double played = Span - 5 * TS;
            StationLadderCoast coast = Coast();
            var s = Build(RoundTrip(biasB: 100.0, biasBack: 100.0, tolBack: 150.0), Stay(), coast, played);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(2, l.Rung);
            Assert.Equal(10, l.Laps);
            Assert.Equal(0.0, l.ReturnErrorSeconds, 6);
            double extra = 10 * 1990.0;
            Assert.Equal(played + extra, Timing(s, 0).EffectiveSpanSeconds, 6);
            Assert.Equal(extra, s.LadderExtraSeconds(0), 6);
            Assert.Equal(l.LaunchUT + played + extra, Get(s, 1).DueUT, 6);

            Assert.Equal(0.0, s.LadderEventShiftSeconds(l, coast.StartUT));
            Assert.Equal(extra, s.LadderEventShiftSeconds(l, DockB), 6);
            Assert.Equal(extra - 5 * TS, s.LadderEventShiftSeconds(l, DockA), 6);
            foreach (double ut in new[] { DockB, StayEnd, DockA })
                Assert.Equal(ut, Drawn(s, l.LaunchUT + ut + s.LadderEventShiftSeconds(l, ut), out _), 5);
        }

        // One lap fewer on the way out: its cut lies before the wait's, and the clock walks the
        // cuts in recorded order.
        [Fact]
        public void FewerLaps_CutBeforeTheWait_AndTheClockSkipsBoth()
        {
            StationLadderCoast coast = LongCoast();
            // A coast lap is 710 s short of the stations': one fewer closes 710 s.
            var s = Build(RoundTrip(biasB: -710.0, biasBack: -710.0, tolBack: 720.0), Stay(), coast);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(-1, l.Laps);
            IReadOnlyList<GhostPlaybackLogic.LoopCut> cuts = Timing(s, 0).Cuts;
            Assert.Equal(new[] { 1000.0, StayStart }, cuts.Select(c => c.StartUT));
            Assert.Equal(1290.0, cuts[0].LengthSeconds, 6);
            Assert.Equal(Span - 1290.0 - 5 * TS, Timing(s, 0).EffectiveSpanSeconds, 6);
            Assert.Equal(999.0, Drawn(s, l.LaunchUT + 999.0, out _), 6);
            Assert.Equal(1010.0 + 1290.0, Drawn(s, l.LaunchUT + 1010.0, out _), 6);
            Assert.Equal(DockB, Drawn(s, l.LaunchUT + DockB - 1290.0, out _), 6);
            Assert.Equal(StayStart + 1.0 + 5 * TS, Drawn(s, l.LaunchUT + StayStart + 1.0 - 1290.0, out _), 6);
            Assert.Equal(DockA, Drawn(s, l.LaunchUT + DockA - 1290.0 - 5 * TS, out _), 6);
        }

        // ---------------- rebuilds and loads ----------------

        // The launch under way and the announced next one are kept over a rebuild with their
        // shortened wait.
        [Fact]
        public void Rebuild_KeepsTheAnnouncedLaunch_AndTheRunUnderWayKeepsItsTiming()
        {
            const double played = Span - 5 * TS;
            var a = Build(RoundTrip(), Stay(), minSpacing: played);
            LadderLaunch first = Get(a, 0), second = Get(a, 1);
            var ladderBase = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = first.LaunchUT, Rung = first.Rung };
            var b = Build(RoundTrip(biasB: 0.5, biasBack: 0.4), Stay(), minSpacing: played, ladderBase: ladderBase,
                committed: a.ResolvedStationLaunches);
            Assert.Equal(LadderLaunchSource.Base, Get(b, 0).Source);
            Assert.Equal(0.4, Get(b, 0).ReturnErrorSeconds, 6);
            Assert.Equal(played, Timing(b, 0).EffectiveSpanSeconds, 6);
            Assert.Equal(LadderLaunchSource.Commitment, Get(b, 1).Source);
            Assert.Equal(second.LaunchUT, Get(b, 1).LaunchUT, 6);
            Assert.Equal(played, Timing(b, 1).EffectiveSpanSeconds, 6);
        }

        // The destination drifted and the announced launch lines up no more. The new one is
        // searched from the build's clock on, the wait still shortened; a launch that has flown
        // keeps its instant and its shortened wait. catches: a launch in the past (76000 lines up
        // again), or the search from the clock meeting the start station as if the wait were whole.
        [Theory]
        [InlineData(90000.0, 118000.0, false)]
        [InlineData(94001.0, 94000.0, true)]
        public void ALetGoLaunch_IsSearchedFromTheBuildsClock_WithTheShortenedWait(double now, double expected, bool flown)
        {
            const double tB = 2100.0, played = Span - tB;
            List<PhaseConstraint> At(double biasB) => RoundTrip(tB: tB, biasB: biasB, tolB: 10.0, tolBack: 150.0);
            var a = Build(At(500.0), Stay(lap: tB), minSpacing: played);
            Assert.Equal(new[] { 52000.0, 94000.0 }, new[] { Get(a, 0).LaunchUT, Get(a, 1).LaunchUT });
            var ladderBase = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = 52000.0, Rung = 1 };
            Assert.Equal(76000.0, Get(Build(At(1700.0), Stay(lap: tB), minSpacing: played, ladderBase: ladderBase,
                committed: a.ResolvedStationLaunches), 1).LaunchUT);

            var b = Build(At(1700.0), Stay(lap: tB), minSpacing: played, ladderBase: ladderBase,
                committed: a.ResolvedStationLaunches, now: now);
            LadderLaunch l = Get(b, 1);
            Assert.Equal(expected, l.LaunchUT);
            Assert.Equal(flown ? LadderLaunchSource.Commitment : LadderLaunchSource.Scan, l.Source);
            Assert.Equal(1, l.Rung);
            Assert.Equal(-100.0, l.ReturnErrorSeconds, 6);
            Assert.Equal(played, Timing(b, 1).EffectiveSpanSeconds, 6);
            Assert.Equal(DockA, Drawn(b, l.LaunchUT + DockA - tB, out _), 5);
            LadderLaunch next = Get(b, 2);
            Assert.True(next.LaunchUT >= Math.Max(now, l.LaunchUT + played));
            Assert.Equal(0.0, next.DestinationErrorSeconds, 6);
        }
    }
}
