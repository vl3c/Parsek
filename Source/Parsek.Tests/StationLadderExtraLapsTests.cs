using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step 4 of the route destination lock (docs/dev/plans/plan-route-destination-lock.md 4.3
    /// rung 2, 5.4, section 8): a station ladder run may fly whole laps of its recorded coast more
    /// or fewer than the recording did. When the cap holds a launch of rungs 1 and 2, the one that
    /// docks soonest is taken, a lap left out counted like a lap added; a round trip's return dock
    /// is strict on both (R-3). Pure, no fixture; the oracle re-derives a mixed chain on its own.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderExtraLapsTests : IDisposable
    {
        private const double TS = 2000.0;
        private const double Lap = 1990.0;
        private const double CoastStart = 1000.0;
        private readonly List<string> logLines = new List<string>();

        public StationLadderExtraLapsTests()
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

        private static PhaseConstraint Station(StationRole role, double period, double bias, double tolerance, uint pid)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                PeriodSeconds = period, PhaseOffsetSeconds = 100.0, AnchorVesselPid = pid,
                StationLocked = true, LivePhaseBiasSeconds = bias, StationToleranceSeconds = tolerance,
                Role = role,
            };
        }

        private static List<PhaseConstraint> Pair(double tD, double biasD, double tolD = 1.0)
        {
            return new List<PhaseConstraint>
            {
                Station(StationRole.Destination, tD, biasD, tolD, 200u),
                Station(StationRole.Origin, TS, 0.0, 5.0, 100u),
            };
        }

        private static StationLadderCoast Coast(long recordedLaps, double lap = Lap, double span = 12000.0)
        {
            return StationLadderCoast.From(new PhasingKnobInput
            {
                RunStartUT = CoastStart, RunEndUT = CoastStart + (recordedLaps + 0.4) * lap,
                PeriodSeconds = lap, RecordedRevs = recordedLaps, SpanSeconds = span,
            }, undockUT: 100.0);
        }

        private static MissionRelaunchSchedule Build(
            List<PhaseConstraint> constraints, StationLadderCoast coast, double floor = 10000.0,
            double minSpacing = 12000.0, StationLadderBase ladderBase = default,
            IReadOnlyList<StationCommittedLaunch> committed = null)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, floor, null, out MissionRelaunchSchedule s,
                minSpacing, committedLaunches: committed, ladderBase: ladderBase, ladderTag: "m-laps",
                ladderCoast: coast));
            Assert.True(s.IsStationLadder);
            return s;
        }

        private static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "cycle " + cycle + " resolves");
            return l;
        }

        // The stations share one lap and stand biasD apart, and a coast lap is 10 s shorter than
        // it, so exactly biasD / 10 extra laps close the gap, at every launch alike.
        [Theory]
        [InlineData(0.0, 4, 1, 0)]      // rung 1 wins the launch: no lap changes
        [InlineData(100.0, 4, 2, 10)]
        [InlineData(300.0, 4, 2, 30)]   // the most extra laps
        [InlineData(310.0, 4, 4, 0)]    // one lap past the most
        [InlineData(-10.0, 4, 2, -1)]
        [InlineData(-30.0, 4, 2, -3)]   // one of four laps kept
        [InlineData(-40.0, 4, 4, 0)]    // none would be kept
        [InlineData(-10.0, 1, 4, 0)]    // a one-lap coast cannot fly fewer
        public void LapsWithinTheCoastsLimits_FewestFirst(double biasD, long recorded, int rung, long laps)
        {
            var s = Build(Pair(TS, biasD), Coast(recorded));
            LadderLaunch l = Get(s, 0);
            Assert.Equal(rung, l.Rung);
            Assert.Equal(laps, l.Laps);
            Assert.Equal(0.0, l.DestinationErrorSeconds, 6);
            if (rung != 4)
            {
                Assert.Equal(StationLadderGrid.Origin, l.Grid);
                Assert.Equal(10000.0, l.LaunchUT, 6); // the first start-station lap, at the due time
            }
            Assert.Equal(laps * Lap, s.LadderExtraSeconds(0), 6);
        }

        [Fact]
        public void NoCoast_RungTwoIsNeverTaken()
        {
            Assert.Equal(4, Get(Build(Pair(TS, 100.0), null), 0).Rung);
        }

        [Fact]
        public void RungOneWinsTheTie_WhenALapEqualsTheDestinationsPeriod()
        {
            // Every number of laps docks alike: the run stays as recorded.
            var s = Build(Pair(TS, 0.0), Coast(4, lap: TS));
            LadderLaunch l = Get(s, 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(0, l.Laps);
        }

        [Fact]
        public void AnEarlierRungTwoLaunch_IsTakenBeforeALaterRungOneLaunch()
        {
            // T_D 2100: the as-recorded error is 200 s at UT 8000, falls 100 s per start-station
            // lap and is 0 at UT 12000. One more coast lap (1900 s, 200 s short of T_D) closes it
            // at UT 8000 already.
            var constraints = Pair(2100.0, biasD: 600.0);
            LadderLaunch plain = Get(Build(constraints, null, floor: 8000.0), 0);
            Assert.Equal(1, plain.Rung);
            Assert.Equal(12000.0, plain.LaunchUT, 6);
            LadderLaunch laps = Get(Build(constraints, Coast(4, lap: 1900.0), floor: 8000.0), 0);
            Assert.Equal(2, laps.Rung);
            Assert.Equal(1, laps.Laps);
            Assert.Equal(8000.0, laps.LaunchUT, 6);
        }

        // Two or more laps never pay for leaving earlier: with a coast lap 50 s short of T_D the
        // launch at 8000 needs four (16200), the one at 10000 two (14100), and the recorded flight
        // from 12000 docks before both.
        [Fact]
        public void ALaterRungOneLaunch_IsTakenBeforeAnEarlierOneThatDocksLater()
        {
            LadderLaunch l = Get(Build(Pair(2100.0, biasD: 600.0), Coast(4, lap: 2050.0), floor: 8000.0), 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(12000.0, l.LaunchUT, 6);
        }

        // The cap says whether to wait, not which launch: 192 s of error at the due time, closed
        // 8 s per start-station lap and 4 s per coast lap. The cap (to 53200) holds good launches,
        // the best 52000 with 6 extra laps (63976); the recorded flight fits at 58000 and docks
        // before it. With no coast nothing fits in the cap and the run leaves at once.
        [Fact]
        public void TheBestLaunchAfterTheCap_IsWaitedFor_OnlyWhenTheCapHoldsAGoodOne()
        {
            var constraints = Pair(1992.0, biasD: -232.0, tolD: 1.5);
            LadderLaunch l = Get(Build(constraints, Coast(1, lap: 1996.0)), 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(58000.0, l.LaunchUT, 6);
            Assert.Equal(4, Get(Build(constraints, null), 0).Rung);
        }

        [Fact]
        public void RoundTrip_ExtraLapsThatMissTheStartStationAtTheReturn_AreNotTaken()
        {
            // Ten laps bring the destination in; the return dock moves by the same 100 s.
            var missed = Pair(TS, 100.0);
            missed.Add(Station(StationRole.Return, TS, bias: 50.0, tolerance: 1.0, pid: 100u));
            LadderLaunch m = Get(Build(missed, Coast(4)), 0);
            Assert.Equal(4, m.Rung);
            Assert.Equal(0, m.Laps);

            var met = Pair(TS, 100.0);
            met.Add(Station(StationRole.Return, TS, bias: 100.5, tolerance: 1.0, pid: 100u));
            LadderLaunch t = Get(Build(met, Coast(4)), 0);
            Assert.Equal(2, t.Rung);
            Assert.Equal(10, t.Laps);
            Assert.Equal(0.5, t.ReturnErrorSeconds, 6);
            Assert.Contains(logLines, x => x.Contains("Route station ladder: mission=m-laps cycle=0")
                && x.Contains("rung=2 extraLaps=10") && x.Contains("returnErr=0.50"));
        }

        [Fact]
        public void ALongerRunPushesTheNextOne_AShorterRunDoesNot()
        {
            var longer = Build(Pair(TS, 100.0), Coast(4));
            Assert.Equal(10000.0 + 12000.0 + 10 * Lap, Get(longer, 1).DueUT, 6);
            var shorter = Build(Pair(TS, -20.0), Coast(4));
            Assert.Equal(-2, Get(shorter, 0).Laps);
            Assert.Equal(10000.0 + 12000.0, Get(shorter, 1).DueUT, 6);
        }

        [Theory]
        [InlineData(2300.0, -200.0, 1900.0, 3, 5.0)]
        [InlineData(1870.0, 412.0, 1935.0, 2, 8.0)]
        [InlineData(2050.0, 333.0, 2026.0, 5, 4.0)]
        [InlineData(6123.0, 1000.0, 3111.0, 1, 3.0)]
        public void Chain_MatchesTheOracle(double tD, double biasD, double lap, long recorded, double tol)
        {
            const double span = 12000.0, floor = 9000.0;
            var s = Build(Pair(tD, biasD, tol), Coast(recorded, lap, span), floor, span);
            double due = floor;
            var rungs = new HashSet<int>();
            for (int c = 0; c < 80; c++)
            {
                double ut = double.NaN, bestScore = double.PositiveInfinity;
                long n = 0;
                int rung = 4;
                bool goodInCap = false;
                // Every launch and lap count that could dock before the last lap of the last launch
                // in the cap: the smallest launch + |laps| * lap, first found (the earliest launch,
                // fewer laps before more) on a tie.
                for (long k = (long)Math.Ceiling(due / TS - 1e-9);
                    k * TS <= due + StationLadder.WaitCapSeconds + 30 * lap; k++)
                    for (long d = 1 - recorded; d <= 30; d++)
                    {
                        double e = (k * TS + d * lap + biasD) % tD;
                        if (e < 0) e += tD;
                        if (Math.Min(e, tD - e) > tol)
                            continue;
                        goodInCap |= k * TS <= due + StationLadder.WaitCapSeconds + 1e-6;
                        double score = k * TS + Math.Abs(d) * lap;
                        if (score >= bestScore)
                            continue;
                        bestScore = score; ut = k * TS; n = d;
                    }
                if (goodInCap)
                    rung = n == 0 ? 1 : 2;
                else
                    n = 0;
                if (rung == 4)
                    ut = Math.Ceiling((due + biasD) / tD - 1e-9) * tD - biasD;
                LadderLaunch l = Get(s, c);
                Assert.True(rung == l.Rung && n == l.Laps && Math.Abs(ut - l.LaunchUT) < 1e-5,
                    $"cycle {c}: expected rung {rung} laps {n} ut {ut}, got rung {l.Rung} laps {l.Laps} ut {l.LaunchUT}");
                Assert.Equal(due, l.DueUT, 5);
                rungs.Add(rung);
                due = ut + Math.Max(span, span + n * lap);
            }
            Assert.Contains(2, rungs);
        }

        // ---------------- the run's clock ----------------

        [Fact]
        public void Timing_ExtraLapsRepeatTheLastRecordedLap_FewerLapsAreCut_OtherLaunchesHaveNone()
        {
            StationLadderCoast coast = Coast(4);
            var more = Build(Pair(TS, 100.0), coast);
            Assert.False(more.HasPhasingKnob);
            Assert.True(more.LaunchRetimesCoast(0));
            Assert.True(more.TryGetLaunchTiming(0, out LaunchTimingEntry t));
            Assert.Equal(14, t.KeptRevs);
            Assert.Equal(10 * Lap, GhostPlaybackLogic.TotalInsertLength(t.Inserts), 6);
            Assert.Equal(coast.EndUT - Lap, t.Inserts[0].AtUT, 6);
            Assert.Equal(Lap, t.Inserts[0].LapSeconds);
            Assert.Equal(12000.0 + 10 * Lap, t.EffectiveSpanSeconds, 6);
            Assert.True(t.WithinTolerance);

            var fewer = Build(Pair(TS, -20.0), coast);
            Assert.True(fewer.TryGetLaunchTiming(0, out LaunchTimingEntry f));
            GhostPlaybackLogic.LoopCut cut = Assert.Single(f.Cuts);
            Assert.Equal(CoastStart, cut.StartUT);
            Assert.Equal(2 * Lap, cut.LengthSeconds, 6);
            Assert.Equal(0.0, GhostPlaybackLogic.TotalInsertLength(f.Inserts));
            Assert.Equal(12000.0 - 2 * Lap, f.EffectiveSpanSeconds, 6);

            foreach (double biasD in new[] { 0.0, 310.0 }) // rungs 1 and 4
            {
                var plain = Build(Pair(TS, biasD), coast);
                Assert.Equal(0, Get(plain, 0).Laps);
                Assert.False(plain.TryGetLaunchTiming(0, out _));
                Assert.False(plain.LaunchRetimesCoast(0));
                Assert.Equal(0.0, plain.LadderExtraSeconds(0));
            }
        }

        [Fact]
        public void EventShift_OnlyAfterTheCoast()
        {
            StationLadderCoast coast = Coast(4);
            var s = Build(Pair(TS, 100.0), coast);
            Assert.True(s.TryGetLaunchEventShiftSeconds(0, coast.EndUT, out double after));
            Assert.Equal(10 * Lap, after, 6);
            Assert.True(s.TryGetLaunchEventShiftSeconds(0, coast.StartUT, out double before));
            Assert.Equal(0.0, before);
        }

        // ---------------- rebuilds and loads ----------------

        [Fact]
        public void Rebuild_KeepsTheAnnouncedLaps_AndReleasesThemWhenTheyNoLongerFit()
        {
            StationLadderCoast coast = Coast(4);
            var a = Build(Pair(TS, 100.0, tolD: 12.0), coast);
            // Nine laps leave 10 s, inside 12 s, so nine is the fewest.
            Assert.Equal(9, Get(a, 0).Laps);
            Assert.Equal(9, Get(a, 1).Laps);
            LadderLaunch first = Get(a, 0);
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = first.LaunchUT, Rung = first.Rung, Laps = first.Laps };

            // The destination drifts 9 s: a fresh scan would now take eight laps, the announced nine
            // still fit and are kept.
            Assert.Equal(8, Get(Build(Pair(TS, 91.0, tolD: 12.0), coast, ladderBase: b), 1).Laps);
            var kept = Build(Pair(TS, 91.0, tolD: 12.0), coast, ladderBase: b, committed: a.ResolvedStationLaunches);
            Assert.Equal(LadderLaunchSource.Base, Get(kept, 0).Source);
            Assert.Equal(9, Get(kept, 0).Laps);
            Assert.True(kept.TryGetLaunchTiming(0, out LaunchTimingEntry baseTiming));
            Assert.Equal(9 * Lap, GhostPlaybackLogic.TotalInsertLength(baseTiming.Inserts), 6);
            LadderLaunch k = Get(kept, 1);
            Assert.Equal(LadderLaunchSource.Commitment, k.Source);
            Assert.Equal(2, k.Rung);
            Assert.Equal(9, k.Laps);
            Assert.Equal(Get(a, 1).LaunchUT, k.LaunchUT, 6);

            var moved = Build(Pair(TS, 60.0, tolD: 12.0), coast, ladderBase: b, committed: a.ResolvedStationLaunches);
            LadderLaunch m = Get(moved, 1);
            Assert.Equal(LadderLaunchSource.Scan, m.Source);
            Assert.Equal(5, m.Laps);
            Assert.Contains(logLines, x => x.Contains("station ladder commitment released: mission=m-laps cycle=1")
                && x.Contains("a strict station is out of tolerance under the new reading"));
        }

        [Fact]
        public void Pins_WithLapsTheCoastCannotFlyOrOnAnotherRung_AreReleased()
        {
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = 10000.0, Rung = 1 };
            LadderLaunch With(byte rung, long laps, StationLadderCoast coast)
                => Get(Build(Pair(TS, 0.0), coast, ladderBase: b, committed: new List<StationCommittedLaunch>
                {
                    new StationCommittedLaunch { Cycle = 0, LaunchUT = 10000.0, Rung = 1, GridOriginUT = 0.0, GridOriginKnown = true },
                    new StationCommittedLaunch { Cycle = 1, LaunchUT = 24000.0, Rung = rung, ShiftRevs = laps, GridOriginUT = 0.0, GridOriginKnown = true },
                }), 1);
            Assert.Equal(LadderLaunchSource.Commitment, With(1, 0, Coast(4)).Source);
            Assert.Equal(LadderLaunchSource.Scan, With(1, 2, Coast(4)).Source);
            Assert.Equal(LadderLaunchSource.Scan, With(2, 0, Coast(4)).Source);
            Assert.Equal(LadderLaunchSource.Scan, With(2, 31, Coast(4)).Source);
            Assert.Equal(LadderLaunchSource.Scan, With(2, 3, null).Source);
            Assert.Contains(logLines, x => x.Contains("commitment released") && x.Contains("extraLaps=2 on rung 1"));
            Assert.Contains(logLines, x => x.Contains("commitment released") && x.Contains("the coast cannot fly extraLaps=31"));
        }

        [Fact]
        public void ABaseWithLapsItsCoastCannotFly_IsDrawnAsRecorded_WithAWarn()
        {
            var b = new StationLadderBase { Set = true, Cycle = 3, LaunchUT = 10000.0, Rung = 2, Laps = 6 };
            var s = Build(Pair(TS, 0.0), null, ladderBase: b);
            LadderLaunch l = Get(s, 3);
            Assert.Equal(10000.0, l.LaunchUT);
            Assert.Equal(0, l.Laps);
            Assert.False(s.TryGetLaunchTiming(3, out _));
            Assert.Equal(22000.0, Get(s, 4).DueUT, 6);
            Assert.Contains(logLines, x => x.Contains("[WARN]") && x.Contains("base cycle=3 has extraLaps=6 its coast cannot fly"));
        }

        [Fact]
        public void ColdLoad_FromAnyLaunch_ContinuesTheSameChain()
        {
            List<PhaseConstraint> C() => Pair(2300.0, -200.0, 5.0);
            var a = Build(C(), Coast(3, 1900.0));
            Assert.Contains(Enumerable.Range(0, 30), c => Get(a, c).Laps != 0);
            for (int n = 0; n < 30; n++)
            {
                LadderLaunch at = Get(a, n);
                var loaded = Build(C(), Coast(3, 1900.0), ladderBase:
                    new StationLadderBase { Set = true, Cycle = n, LaunchUT = at.LaunchUT, Rung = at.Rung, Laps = at.Laps });
                Assert.Equal(at.Laps, Get(loaded, n).Laps);
                Assert.Equal(Get(a, n + 1).LaunchUT, Get(loaded, n + 1).LaunchUT, 6);
                Assert.Equal(Get(a, n + 1).Laps, Get(loaded, n + 1).Laps);
            }
        }

        // ---------------- the coast ----------------

        [Fact]
        public void Coast_NeedsAWholeLapAfterTheUndock()
        {
            PhasingKnobInput Run() => new PhasingKnobInput
            {
                RunStartUT = 1000.0, RunEndUT = 6000.0, PeriodSeconds = 2000.0, RecordedRevs = 2, SpanSeconds = 9000.0,
            };
            StationLadderCoast c = StationLadderCoast.From(Run(), 900.0);
            Assert.Equal(-1, c.MinExtraLaps);
            Assert.Equal(30, c.MaxExtraLaps);
            Assert.Equal("1000.00..6000.00 lap=2000.00s recorded=2 extra=-1..30", c.ToString());
            Assert.Null(StationLadderCoast.From(null, 900.0));
            Assert.Null(StationLadderCoast.From(Run(), 1000.5)); // begins before the ship left its station
            Assert.NotNull(StationLadderCoast.From(Run(), double.NaN));
            PhasingKnobInput r = Run(); r.RecordedRevs = 0;
            Assert.Null(StationLadderCoast.From(r, 900.0));
            r = Run(); r.PeriodSeconds = double.NaN;
            Assert.Null(StationLadderCoast.From(r, 900.0));
            r = Run(); r.SpanSeconds = 0.0;
            Assert.Null(StationLadderCoast.From(r, 900.0));
            r = Run(); r.RunEndUT = 4900.0; // shorter than its two laps
            Assert.Null(StationLadderCoast.From(r, 900.0));
        }

        // ---------------- the return constraint ----------------

        [Fact]
        public void ReturnConstraint_AppendedOnlyForAMatchedReadingOnALadderSet()
        {
            StationLockResult Reading(StationOrbitClass cls) => new StationLockResult
            {
                State = StationLockState.NoConstraint, HaveCandidate = true, LiveRead = true, HaveMeeting = true,
                Candidate = new StationMeetingCandidate { StationPid = 100u, UT = 9000.0 },
                Meeting = new StationMeetingPoint { BodyName = "Kerbin", UT = 9000.0 },
                Match = new StationOrbitMatchResult { Class = cls, PeriodSeconds = TS, BiasSeconds = 0.7 },
            };
            var e = new ConstraintExtraction { Constraints = Pair(TS, 0.0), Support = Support.Supported, UT0 = 0.0 };
            Assert.False(StationLadder.TryAppendReturnConstraint(ref e, Reading(StationOrbitClass.Moved)));
            Assert.Equal(2, e.Constraints.Count);
            Assert.True(StationLadder.TryAppendReturnConstraint(ref e, Reading(StationOrbitClass.Match)));
            PhaseConstraint back = e.Constraints[2];
            Assert.Equal(StationRole.Return, back.Role);
            Assert.Equal(0.7, back.LivePhaseBiasSeconds);
            Assert.True(StationLadder.IsLadderConstraintSet(e.Constraints));

            var alone = new ConstraintExtraction
            {
                Constraints = new List<PhaseConstraint> { Pair(TS, 0.0)[0] }, Support = Support.Supported, UT0 = 0.0,
            };
            Assert.False(StationLadder.TryAppendReturnConstraint(ref alone, Reading(StationOrbitClass.Match)));
            Assert.Single(alone.Constraints);
        }
    }
}
