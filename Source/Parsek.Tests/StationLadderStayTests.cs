using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The docked wait at the destination of a round trip between two orbiting stations
    /// and the coast back (docs/dev/plans/plan-one-wait-schedule.md, commit 3): every launch takes
    /// the laps that bring the ship to the start station soonest. Pure, no fixture; nothing in the
    /// product hands them in yet.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderStayTests : IDisposable
    {
        private const double TS = 2000.0;
        internal const double Span = 20000.0;
        internal const double DockB = 5000.0, StayStart = 5010.0, StayEnd = 15900.0; // 5.4 laps of 2000
        internal const double DockA = 19000.0;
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

        internal static List<PhaseConstraint> RoundTrip(
            double tB = TS, double biasB = 0.0, double tolB = 1.0, double biasBack = 0.0, double tolBack = 1.0, double tA = TS)
        {
            return new List<PhaseConstraint>
            {
                Station(StationRole.Destination, tB, DockB, biasB, tolB, 200u),
                Station(StationRole.Origin, tA, 100.0, 0.0, 5.0, 100u),
                Station(StationRole.Return, tA, DockA, biasBack, tolBack, 100u),
            };
        }

        internal static StationLadderStay Stay(double lap = TS, double start = StayStart, double end = StayEnd)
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

        internal static MissionRelaunchSchedule Build(
            List<PhaseConstraint> constraints, StationLadderStay stay, StationLadderCoast coast = null,
            double minSpacing = 2 * Span, StationLadderBase ladderBase = default,
            IReadOnlyList<StationCommittedLaunch> committed = null, double now = double.NaN, StationLadderCoast back = null)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, 30000.0, null, out MissionRelaunchSchedule s,
                minSpacing, committedLaunches: committed, ladderBase: ladderBase, ladderTag: "m-stay",
                ladderCoast: coast, ladderBuildUT: now, ladderStay: stay, ladderCoastBack: back));
            Assert.True(s.IsStationLadder);
            return s;
        }

        internal static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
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
            double span = docked + 8000.0;
            var s = Build(constraints, new StationLadderStay
            {
                StationPid = 200u, StartUT = 3000.0, EndUT = 3000.0 + docked, LapSeconds = tB, SpanSeconds = span,
            }, minSpacing: span);
            for (long c = 0; c < 3; c++)
            {
                LadderLaunch l = Get(s, c);
                Assert.Equal(1, l.Rung);
                Assert.Equal(-left, Docked(l));
                Assert.InRange(Math.Abs(l.ReturnErrorSeconds), 0.0, tA / 120.0);
                Assert.Equal(-left * tB, s.LadderExtraSeconds(c), 6);
            }
            Assert.Contains(logLines, x => x.Contains("recorded=" + recorded + " used]"));
        }

        // The laps docked beyond the recording (negative = left out); 0 for a wait as recorded.
        private static long Docked(in LadderLaunch l)
            => l.Later?.Where(w => w.Kind == WaitKind.DockedLaps).Sum(w => w.Steps) ?? 0;

        private static long Back(in LadderLaunch l)
            => l.Later?.Where(w => w.Kind == WaitKind.CoastLaps).Sum(w => w.Steps) ?? 0;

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
                && x.Contains("stay=[5010.00..15900.00 lap=1950.00s recorded=5 used]")
                && x.Contains("firstWaits=[DockedLaps@5010.00 -2x1950.00s]"));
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
                Assert.Empty(input.Later);
                Assert.All(input.Strict, x => Assert.Equal(0, x.LaterPlaces));
                var s = Build(constraints, stay, coast);
                Assert.Equal(0, Get(s, 0).Laps);
                Assert.False(s.TryGetLaunchTiming(0, out _));
                Assert.False(s.LaunchRetimesCoast(0));
                Assert.Contains(logLines, x => x.Contains(" " + reason + "]"));
            }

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
            Refused(StationLadder.StayNoWholeLap, RoundTrip(), Stay(end: StayStart + 1999.0));
            Refused(StationLadder.StayUnusable, RoundTrip(), Stay(start: double.NaN));
            Refused(StationLadder.StayUnusable, RoundTrip(), Stay(end: StayStart + Span + 1.0));
        }

        // Whether the start station still sits on its recorded orbit is a live reading. When it stops
        // matching after the ship left the destination, the run under way and the announced launch
        // keep the waits they have (the ghost must not be docked again), and later launches fly as
        // recorded. catches: the places read from the timed return dock.
        [Fact]
        public void AReturnNoLongerTimed_KeepsTheWaitsOfTheRunUnderWay()
        {
            StationLadderCoast back = CoastBack();
            List<PhaseConstraint> trip = RoundTrip(biasBack: 300.0);
            var a = Build(trip, Stay(), minSpacing: Span, back: back);
            LadderLaunch first = Get(a, 0), second = Get(a, 1);
            Assert.Equal(new[] { WaitKind.DockedLaps, WaitKind.CoastLaps }, first.Later.Select(w => w.Kind));
            var ladderBase = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = first.LaunchUT, Rung = first.Rung, Later = first.Later };
            List<PhaseConstraint> untimed = trip.Take(2).ToList();
            StationLadderInput input = Input(untimed, Stay());
            Assert.Equal(StationLadder.StayReturnNotTimed, input.StayReason);
            Assert.Single(input.Later);
            Assert.False(input.SearchesLater);

            double now = first.LaunchUT + 7000.0;
            var b = Build(untimed, Stay(), minSpacing: Span, ladderBase: ladderBase,
                committed: a.ResolvedStationLaunches, now: now, back: back);
            Assert.Equal(Drawn(a, now, out _), Drawn(b, now, out _), 6);
            Assert.Equal(Timing(a, 0).EffectiveSpanSeconds, Timing(b, 0).EffectiveSpanSeconds, 6);
            Assert.Equal(second.LaunchUT, Get(b, 1).LaunchUT, 6);
            Assert.True(StationLadder.SameWaits(second.Later, Get(b, 1).Later));
            Assert.DoesNotContain(logLines, x => x.Contains("cannot fly"));
            LadderLaunch fresh = Get(b, b.ResolvedStationLaunches.Count);
            Assert.Null(fresh.Later);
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
            var s = Build(RoundTrip(biasB: biasB), Stay(), minSpacing: Span);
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
                Assert.Equal(-5 * TS, s.LadderExtraSeconds(c), 6);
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

        // Ten more laps of the way out bring in the destination and, by the same 100 s, the start
        // station; every docked lap of 2010 s left out then costs 10 s of the 10 s allowed, so one
        // is. catches: the docked laps read without the laps of the way out.
        [Fact]
        public void ExtraLapsOnTheWayOut_AndTheDockedWait_AreChosenTogether()
        {
            StationLadderCoast coast = Coast();
            var s = Build(RoundTrip(biasB: 100.0, biasBack: 100.0, tolBack: 10.0), Stay(lap: 2010.0), coast, Span);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(2, l.Rung);
            Assert.Equal(10, l.Laps);
            Assert.InRange(Math.Abs(l.ReturnErrorSeconds), 0.0, 10.0);
            double extra = 10 * 1990.0, docked = Docked(l) * 2010.0;
            Assert.Equal(-1, Docked(l));
            Assert.Equal(Span + extra + docked, Timing(s, 0).EffectiveSpanSeconds, 6);
            Assert.Equal(extra + docked, s.LadderExtraSeconds(0), 6);
            Assert.Equal(l.LaunchUT + Span + extra + docked, Get(s, 1).DueUT, 6);

            Assert.Equal(0.0, s.LadderEventShiftSeconds(l, coast.StartUT));
            Assert.Equal(extra, s.LadderEventShiftSeconds(l, DockB), 6);
            Assert.Equal(extra + docked, s.LadderEventShiftSeconds(l, DockA), 6);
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

        // ---------------- the coast back ----------------

        // The way back's coast: 16500 to 18900, one whole lap of 1700 s.
        private static StationLadderCoast CoastBack(double lap = 1700.0, long laps = 1) => StationLadderCoast.From(new PhasingKnobInput
        {
            RunStartUT = 16500.0, RunEndUT = 18900.0, PeriodSeconds = lap, RecordedRevs = laps, SpanSeconds = Span,
        }, undockUT: 16000.0);

        // An odd lap on the way out leaves the return 300 s off, which docked laps of the start
        // station's own length never close: one lap back does (plan case 2). catches: the search
        // stopping at the docked wait.
        [Fact]
        public void ALapOfTheCoastBack_ClosesWhatNoDockedLapCan()
        {
            Assert.Equal(4, Get(Build(RoundTrip(biasBack: 300.0), Stay()), 0).Rung);
            var s = Build(RoundTrip(biasBack: 300.0), Stay(), back: CoastBack());
            LadderLaunch l = Get(s, 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(-5, Docked(l));
            Assert.Equal(1, Back(l));
            Assert.Equal(0.0, l.ReturnErrorSeconds, 6);
            LaunchTimingEntry t = Timing(s, 0);
            Assert.Equal(StayStart, Assert.Single(t.Cuts).StartUT);
            LoopInsert wait = Assert.Single(t.Inserts);
            Assert.Equal(new[] { 18900.0 - 1700.0, 1700.0 }, new[] { wait.AtUT, wait.Seconds });
            Assert.Equal(Span - 5 * TS + 1700.0, t.EffectiveSpanSeconds, 6);
            Assert.Equal(DockA, Drawn(s, l.LaunchUT + DockA - 5 * TS + 1700.0, out bool tail), 5);
            Assert.False(tail);
            Assert.Equal(l.LaunchUT + DockA - 5 * TS + 1700.0,
                l.LaunchUT + DockA + s.LadderEventShiftSeconds(l, DockA), 6);
        }

        // With no docked wait to change the coast back still works alone.
        [Fact]
        public void TheCoastBackAlone_IsAPlaceToWaitAt()
        {
            LadderLaunch l = Get(Build(RoundTrip(biasBack: 300.0), default, back: CoastBack()), 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(1, Back(l));
            Assert.Equal(0, Docked(l));
        }

        // A coast that starts before the docked wait ends, or that the return dock lies in, is not
        // the coast back.
        [Theory]
        [InlineData(15000.0, 18900.0)]
        [InlineData(16500.0, 19500.0)]
        [InlineData(3000.0, 4900.0)]
        public void ACoastOutsideTheWayBack_IsFlownAsRecorded(double from, double to)
        {
            StationLadderCoast coast = StationLadderCoast.From(new PhasingKnobInput
            {
                RunStartUT = from, RunEndUT = to, PeriodSeconds = 1700.0, RecordedRevs = 1, SpanSeconds = Span,
            }, undockUT: 100.0);
            var s = Build(RoundTrip(biasBack: 300.0), Stay(), back: coast);
            Assert.Equal(4, Get(s, 0).Rung);
            Assert.Equal(0, Back(Get(s, 0)));
        }

        // The run timed to the destination only comes back to a start station that is not there: it
        // does not stay docked for it either.
        [Fact]
        public void AReturnNothingCanMeet_IsNotWaitedFor()
        {
            LadderLaunch l = Get(Build(RoundTrip(biasB: 300.0), Stay()), 0);
            Assert.Equal(4, l.Rung);
            Assert.Equal(-5, Docked(l));
            Assert.Equal(-300.0, l.ReturnErrorSeconds, 6);
        }

        // Every number is whole and the start station half a second off with a tenth allowed, so no
        // lap anywhere closes it: the search ends at its budget and the run still flies, timed to
        // the destination, with one line.
        [Fact]
        public void ASearchThatSpendsItsBudget_FliesOnTheDestinationsGrid_WithOneLine()
        {
            var s = Build(RoundTrip(biasBack: 300.5, tolB: 900.0, tolBack: 0.1), Stay(lap: 1999.0), LongCoast(),
                back: StationLadderCoast.From(new PhasingKnobInput
                {
                    RunStartUT = 16500.0, RunEndUT = 18900.0, PeriodSeconds = 1701.0, RecordedRevs = 1, SpanSeconds = Span,
                }, undockUT: 16000.0));
            LadderLaunch l = Get(s, 0);
            Assert.Equal(4, l.Rung);
            Assert.Null(l.Later);
            Assert.Contains("mission=m-stay due=30000.00 no launch: " + WaitPlanSolver.BudgetSpent + " after 200000 tries",
                Assert.Single(logLines, x => x.Contains("wait plan:")));
        }

        // ---------------- rebuilds and loads ----------------

        // The start station moved a little: the announced launch and its first dock stay, only the
        // docked wait is chosen again. It moved by more than any wait closes: the launch is let go.
        // A run under way keeps every wait whatever the stations do.
        [Fact]
        public void AnAnnouncedLaunch_KeepsItsDeparture_AndChoosesTheWayBackAgain()
        {
            const double lap = 2010.0;
            var a = Build(RoundTrip(tolBack: 5.0), Stay(lap: lap), minSpacing: Span);
            LadderLaunch first = Get(a, 0), second = Get(a, 1);
            Assert.Null(second.Later); // every docked lap costs 10 s of the 5 s allowed
            var ladderBase = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = first.LaunchUT, Rung = first.Rung, Later = first.Later };

            var b = Build(RoundTrip(biasBack: 30.0, tolBack: 5.0), Stay(lap: lap), minSpacing: Span, ladderBase: ladderBase,
                committed: a.ResolvedStationLaunches);
            Assert.Null(Get(b, 0).Later);
            Assert.Equal(30.0, Get(b, 0).ReturnErrorSeconds, 6);
            Assert.Equal(LadderLaunchSource.Commitment, Get(b, 1).Source);
            Assert.Equal(second.LaunchUT, Get(b, 1).LaunchUT, 6);
            Assert.Equal(-3, Docked(Get(b, 1)));
            Assert.Equal(0.0, Get(b, 1).ReturnErrorSeconds, 6);

            var c = Build(RoundTrip(biasBack: 300.0, tolBack: 5.0), Stay(), minSpacing: Span, ladderBase: ladderBase,
                committed: a.ResolvedStationLaunches);
            Assert.Equal(LadderLaunchSource.Scan, Get(c, 1).Source);
            Assert.Equal(4, Get(c, 1).Rung);
        }

        // A base saved with waits the recording no longer holds flies those places as recorded, with
        // one Warn; the ones it holds are kept.
        [Fact]
        public void ABaseWithAWaitWhosePlaceIsGone_IsFlownAsRecordedThere_WithAWarn()
        {
            LadderWait Wait(WaitKind kind, double at, long steps, double step)
                => new LadderWait { Kind = kind, AtUT = at, Steps = steps, StepSeconds = step };
            LadderLaunch Under(params LadderWait[] waits) => Get(Build(RoundTrip(), Stay(), ladderBase: new StationLadderBase
            {
                Set = true, Cycle = 7, LaunchUT = 40000.0, Rung = 1, Later = waits,
            }), 7);

            Assert.Equal(-4, Docked(Under(Wait(WaitKind.DockedLaps, StayStart, -4, TS))));
            Assert.DoesNotContain(logLines, x => x.Contains("a wait it cannot fly"));
            LadderLaunch l = Under(Wait(WaitKind.DockedLaps, StayStart, -4, TS), Wait(WaitKind.CoastLaps, 17000.0, 1, 1700.0));
            Assert.Equal(-4, Docked(l));
            Assert.Equal(0, Back(l));
            Assert.Contains(logLines, x => x.Contains("cycle=7 has a wait it cannot fly")
                && x.Contains("CoastLaps@17000.00 +1x1700.00s: " + StationLadder.WaitPlaceGone));
            void Dropped(LadderWait wait, string why)
            {
                Assert.Equal(0, StationLadder.ReadWaits(Input(RoundTrip(), Stay()).Later, new[] { wait }, out string problem)[0]);
                Assert.EndsWith(why, problem);
            }
            Assert.Equal(-4, StationLadder.ReadWaits(Input(RoundTrip(), Stay()).Later, new[] { Wait(WaitKind.DockedLaps, StayStart, -4, TS + 1.0) }, out _)[0]); // its station was pushed
            Dropped(Wait(WaitKind.DockedLaps, StayStart, -4, 1.4 * TS), StationLadder.WaitLapChanged);
            Dropped(Wait(WaitKind.DockedLaps, StayStart, -6, TS), StationLadder.WaitOutOfLimits);
            Dropped(Wait(WaitKind.CoastLaps, StayStart, -4, TS), StationLadder.WaitPlaceGone);
        }

        // Saved while the ship is docked at B and loaded with the start station 30 s on: the run
        // under way keeps its docked laps and its laps back, the announced one its departure. An
        // older save has no waits: the run under way is flown as recorded, once. catches: a wait
        // not recorded, not written or not read.
        [Fact]
        public void ASaveWhileDocked_KeepsTheRunsWaits()
        {
            const double lap = 2010.0;
            MissionRelaunchSchedule At(double biasBack, Route from) => Build(
                RoundTrip(biasBack: biasBack, tolBack: 5.0), Stay(lap: lap), minSpacing: Span, back: CoastBack(),
                ladderBase: from != null ? RouteLadderChain.StoredBase(from) : default,
                committed: from == null || !from.HasLadderNext ? null : new[]
                {
                    new StationCommittedLaunch
                    {
                        LaunchUT = from.LadderNextUT, Cycle = from.LadderNextCycle, Rung = from.LadderNextRung,
                        GridOriginUT = double.NaN, Later = from.LadderNextWaits,
                    },
                });
            var a = At(290.0, null);
            LadderLaunch first = Get(a, 0);
            Assert.Equal(1, Back(first));
            Assert.NotEqual(0, Docked(first));

            var route = new Route { Id = "r-stay", Stops = new List<RouteStop> { new RouteStop() } };
            double docked = first.LaunchUT + StayStart + 100.0;
            Assert.True(RouteOrchestrator.RecordLadderBase(route, a, docked));
            Assert.False(RouteOrchestrator.RecordLadderBase(route, a, docked));
            Assert.True(StationLadder.SameWaits(first.Later, route.LadderBaseWaits));
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.Equal(2 * first.Later.Length, node.GetNodes(RouteCodec.LadderWaitNode).Length);
            Route loaded = RouteCodec.DeserializeFrom(node);
            Assert.True(StationLadder.SameWaits(first.Later, loaded.LadderBaseWaits));
            Assert.True(StationLadder.SameWaits(route.LadderNextWaits, loaded.LadderNextWaits));

            var b = At(260.0, loaded);
            Assert.True(StationLadder.SameWaits(first.Later, Get(b, 0).Later));
            Assert.Equal(Timing(a, 0).EffectiveSpanSeconds, Timing(b, 0).EffectiveSpanSeconds);
            Assert.Equal(Get(a, 1).LaunchUT, Get(b, 1).LaunchUT, 6);
            Assert.Equal(LadderLaunchSource.Commitment, Get(b, 1).Source);
            Assert.InRange(Math.Abs(Get(b, 1).ReturnErrorSeconds), 0.0, 5.0);
            Assert.False(StationLadder.SameWaits(Get(b, 1).Later, loaded.LadderNextWaits));

            node.RemoveNodes(RouteCodec.LadderWaitNode);
            Route old = RouteCodec.DeserializeFrom(node);
            Assert.Null(old.LadderBaseWaits);
            Assert.Null(Get(At(290.0, old), 0).Later);

            var clone = new Route();
            clone.CopyLadderBaseFrom(loaded);
            Assert.Same(loaded.LadderBaseWaits, clone.LadderBaseWaits);
            Assert.Same(loaded.LadderNextWaits, clone.LadderNextWaits);
            clone.ClearLadderBase();
            Assert.Null(clone.LadderBaseWaits);
            Assert.Null(clone.LadderNextWaits);
        }

        // A wait a newer build wrote, or a broken one, leaves its place as recorded.
        [Theory]
        [InlineData("GroundPauseLong", "5010", "-2", "2000")]
        [InlineData("99", "5010", "-2", "2000")]
        [InlineData("DockedLaps", "soon", "-2", "2000")]
        [InlineData("DockedLaps", "5010", "0", "2000")]
        [InlineData("DockedLaps", "5010", "-2", null)]
        public void AWaitThatDoesNotRead_IsLeftOut_WithAWarn(string kind, string at, string steps, string step)
        {
            var route = new Route
            {
                Id = "r-stay", Stops = new List<RouteStop> { new RouteStop() },
                LadderBaseCycle = 3, LadderBaseUT = 40000.0, LadderBaseRung = 1,
            };
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            ConfigNode wait = node.AddNode(RouteCodec.LadderWaitNode);
            wait.AddValue("of", "base");
            wait.AddValue("kind", kind);
            wait.AddValue("at", at);
            wait.AddValue("steps", steps);
            if (step != null)
                wait.AddValue("step", step);
            Route loaded = RouteCodec.DeserializeFrom(node);
            Assert.True(loaded.HasLadderBase);
            Assert.Null(loaded.LadderBaseWaits);
            Assert.Contains(logLines, x => x.Contains("Route ladder wait not read: of=base"));
        }

        // An interval of three runs stays three runs when the run is shorter.
        [Fact]
        public void TheInterval_ShrinksWithTheRun()
        {
            var s = Build(RoundTrip(), Stay(), minSpacing: 3 * Span);
            Assert.Equal(Get(s, 0).LaunchUT + 3 * (Span - 5 * TS), Get(s, 1).DueUT, 6);
        }

        // The launch under way and the announced next one are kept over a rebuild with their
        // shortened wait.
        [Fact]
        public void Rebuild_KeepsTheAnnouncedLaunch_AndTheRunUnderWayKeepsItsTiming()
        {
            const double played = Span - 5 * TS;
            var a = Build(RoundTrip(), Stay(), minSpacing: Span);
            LadderLaunch first = Get(a, 0), second = Get(a, 1);
            var ladderBase = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = first.LaunchUT, Rung = first.Rung, Later = first.Later };
            var b = Build(RoundTrip(biasB: 0.5, biasBack: 0.4), Stay(), minSpacing: Span, ladderBase: ladderBase,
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
            var a = Build(At(500.0), Stay(lap: tB), minSpacing: Span);
            Assert.Equal(new[] { 52000.0, 94000.0 }, new[] { Get(a, 0).LaunchUT, Get(a, 1).LaunchUT });
            var ladderBase = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = 52000.0, Rung = 1 };
            Assert.Equal(76000.0, Get(Build(At(1700.0), Stay(lap: tB), minSpacing: Span, ladderBase: ladderBase,
                committed: a.ResolvedStationLaunches), 1).LaunchUT);

            var b = Build(At(1700.0), Stay(lap: tB), minSpacing: Span, ladderBase: ladderBase,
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
