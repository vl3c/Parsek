using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Step 2b of the route destination lock (docs/dev/plans/plan-route-destination-lock.md
    /// section 4, gaps 1 to 4, 6, 10 and 11, 4.6): the station ladder of a supply route between
    /// two orbiting stations. Rung 1 (start station exact, destination inside its tolerance) is
    /// taken at the earliest start-station window inside [due, due + 2 Kd]; with none, rung 4
    /// flies at once on the destination's grid (owner rulings R-1, R-2). The chain counts
    /// absolute cycles from a base, keeps announced launches while they stay admissible, and
    /// never parks a route. Pure, no fixture; an independent oracle re-derives the chains.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderScheduleTests : IDisposable
    {
        private const double TS = 2000.0;
        private const double Cap = StationLadder.WaitCapSeconds;
        private readonly List<string> logLines = new List<string>();

        public StationLadderScheduleTests()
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

        private static PhaseConstraint Station(StationRole role, double period, double bias,
            double tolerance = 1.0, uint pid = 100u)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                PeriodSeconds = period, PhaseOffsetSeconds = 100.0, AnchorVesselPid = pid,
                StationLocked = true, LivePhaseBiasSeconds = bias, StationToleranceSeconds = tolerance,
                Role = role,
            };
        }

        private static List<PhaseConstraint> Pair(double tD, double biasD, double biasS = 0.0,
            double tolD = 1.0, double tSOrigin = TS)
        {
            return new List<PhaseConstraint>
            {
                Station(StationRole.Destination, tD, biasD, tolD, 200u),
                Station(StationRole.Origin, tSOrigin, biasS, 5.0, 100u),
            };
        }

        private static MissionRelaunchSchedule Build(
            List<PhaseConstraint> constraints, double floor, double minSpacing = 0.0,
            StationLadderBase ladderBase = default, IReadOnlyList<StationCommittedLaunch> committed = null,
            double ut0 = 0.0)
        {
            bool ok = MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, ut0, floor, null, out MissionRelaunchSchedule s,
                minSpacing, committedLaunches: committed, ladderBase: ladderBase, ladderTag: "m-test");
            Assert.True(ok, "the ladder schedule builds");
            Assert.NotNull(s);
            Assert.True(s.IsStationLadder);
            return s;
        }

        private static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "cycle " + cycle + " resolves");
            return l;
        }

        // The oracle: the rule of plan 4.3 written out on its own, for every run of a chain.
        private struct OracleLaunch { public double UT; public byte Rung; }

        private static List<OracleLaunch> Oracle(
            double ut0, double tS, double biasS, double tD, double biasD, double tolD,
            double floor, double spacing, int count, double tR = double.NaN, double biasR = 0.0,
            double tolR = 1.0)
        {
            var list = new List<OracleLaunch>();
            double due = floor;
            for (int n = 0; n < count; n++)
            {
                double ut0S = ut0 - biasS;
                double ut0D = ut0 - biasD;
                OracleLaunch pick = default;
                bool found = false;
                for (long k = (long)Math.Ceiling((due - ut0S) / tS - 1e-9); ; k++)
                {
                    double l = ut0S + k * tS;
                    if (l > due + Cap + 1e-6) break;
                    double eD = MissionPeriodicity.SignedPhaseWrap(k * tS + (biasD - biasS), tD);
                    bool ok = Math.Abs(eD) <= tolD;
                    if (ok && !double.IsNaN(tR))
                        ok = Math.Abs(MissionPeriodicity.SignedPhaseWrap(k * tS + (biasR - biasS), tR)) <= tolR;
                    if (ok) { pick = new OracleLaunch { UT = l, Rung = 1 }; found = true; break; }
                }
                if (!found)
                {
                    long kD = (long)Math.Ceiling((due - ut0D) / tD - 1e-9);
                    pick = new OracleLaunch { UT = ut0D + kD * tD, Rung = 4 };
                }
                list.Add(pick);
                due = Math.Max(pick.UT + spacing, floor);
            }
            return list;
        }

        // ---------------- the rungs ----------------

        [Fact]
        public void InStep_EveryRunTakesRungOne_OnTheStartStationsGrid()
        {
            // One orbit, D 0.4 s off its recorded phase relative to S (inside 1 s): every S lap
            // lines up, so every run flies as recorded.
            var s = Build(Pair(TS, biasD: 0.4, biasS: 0.0), floor: 10000.0, minSpacing: 3000.0);
            for (long c = 0; c < 10; c++)
            {
                LadderLaunch l = Get(s, c);
                Assert.Equal(1, l.Rung);
                Assert.Equal(StationLadderGrid.Origin, l.Grid);
                Assert.Equal(0.0, MissionPeriodicity.SignedPhaseWrap(l.LaunchUT - 0.0, TS), 6);
                Assert.Equal(0.4, l.DestinationErrorSeconds, 6);
                Assert.True(s.TryGetStationLeftoverSeconds(c, out double lo));
                Assert.Equal(0.4, lo, 6);
            }
            Assert.Equal(10000.0, Get(s, 0).LaunchUT, 6);   // due on an S grid point: taken there
            Assert.Equal(14000.0, Get(s, 1).LaunchUT, 6);   // 10000 + 3000 -> next S window
            Assert.True(s.IsStationLocked);
            Assert.False(s.IsPendingNoLaunch);
        }

        [Fact]
        public void OutOfStep_ThirtyDegreesApart_EveryRunTakesRungFour_DestinationExact()
        {
            double biasD = TS * 30.0 / 360.0; // 166.7 s ahead
            var s = Build(Pair(TS, biasD), floor: 10000.0, minSpacing: 3000.0);
            for (long c = 0; c < 10; c++)
            {
                LadderLaunch l = Get(s, c);
                Assert.Equal(4, l.Rung);
                Assert.Equal(StationLadderGrid.Destination, l.Grid);
                Assert.Equal(0.0, l.DestinationErrorSeconds);
                Assert.True(l.LaunchUT >= l.DueUT - 1e-6 && l.LaunchUT < l.DueUT + TS, "within one D lap of due");
                Assert.Equal(0.0, MissionPeriodicity.SignedPhaseWrap(l.LaunchUT - (0.0 - biasD), TS), 6);
                Assert.True(s.TryGetStationLeftoverSeconds(c, out double lo));
                Assert.Equal(0.0, lo);
            }
            Assert.Contains(logLines, x => x.Contains("[MissionPeriodicity]")
                && x.Contains("Route station ladder: mission=m-test cycle=0 due=10000.00 rung=4 extraLaps=0 destErr=0.00 tol=1.00 wait=")
                && x.Contains(" cap=43200 ") && x.Contains("from=scan"));
        }

        // T_D = 2300 against T_S = 2000: D's error steps 300 s per S lap and is 0 every 23 laps
        // (46000 s, longer than the cap), here at k = 30 (UT 60000).
        private static List<PhaseConstraint> CapPair() => Pair(2300.0, biasD: -200.0);

        [Fact]
        public void Cap_ARungOneWindowExactlyAtDuePlusCap_IsTaken()
        {
            var s = Build(CapPair(), floor: 60000.0 - Cap);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(60000.0, l.LaunchUT, 6);
            Assert.Equal(Cap, l.LaunchUT - l.DueUT, 6);
        }

        [Fact]
        public void Cap_ARungOneWindowOneSecondPastTheCap_FliesRungFourAtOnce()
        {
            var s = Build(CapPair(), floor: 60000.0 - Cap - 1.0);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(4, l.Rung);
            Assert.True(l.LaunchUT < l.DueUT + 2300.0, "rung 4 at the destination's first window, not after the cap");
            Assert.Equal(0.0, MissionPeriodicity.SignedPhaseWrap(l.LaunchUT - 200.0, 2300.0), 6);
        }

        [Fact]
        public void Due_ExactlyOnADestinationGridPoint_TakesThatWindow()
        {
            double biasD = 500.0; // out of step; D grid at -500 + k * 2000
            var s = Build(Pair(TS, biasD), floor: 9500.0);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(4, l.Rung);
            Assert.Equal(9500.0, l.LaunchUT, 6);
            Assert.Equal(0.0, l.LaunchUT - l.DueUT, 6);
        }

        [Fact]
        public void EqualPeriods_DriftingOneInTenMillionPerLap_LeavesRungOneOnceTheDriftPassesTheTolerance()
        {
            // 1e-7 relative is under the 1e-6 equal-period rule the other schedules collapse on:
            // the ladder scores the pair at every launch, so the drift shows (gap 4).
            double tD = TS * (1.0 + 1e-7); // 0.2 ms per lap; leaves a 1 s tolerance after ~5000 laps
            var s = Build(Pair(tD, biasD: 0.0), floor: 2000.0, minSpacing: TS);
            Assert.Equal(1, Get(s, 0).Rung);
            Assert.Equal(1, Get(s, 4000).Rung);
            LadderLaunch late = Get(s, 6000);
            Assert.Equal(4, late.Rung);
            var oracle = Oracle(0.0, TS, 0.0, tD, 0.0, 1.0, 2000.0, TS, 6001);
            Assert.Equal(oracle[6000].UT, late.LaunchUT, 6);
        }

        [Fact]
        public void TrulyEqualPeriods_ConstantError_InAndOutOfTolerance()
        {
            var inStep = Build(Pair(TS, biasD: 0.9), floor: 2000.0, minSpacing: TS);
            var outOfStep = Build(Pair(TS, biasD: 1.1), floor: 2000.0, minSpacing: TS);
            for (long c = 0; c < 50; c++)
            {
                Assert.Equal(1, Get(inStep, c).Rung);
                Assert.Equal(4, Get(outOfStep, c).Rung);
            }
        }

        [Fact]
        public void Anchor_TheOriginIsForcedEvenWhenTheDestinationIsTighter()
        {
            // D's 0.1 s tolerance is the tighter duty cycle; the origin role still wins (gap 2).
            var withRoles = new List<PhaseConstraint>
            {
                Station(StationRole.Destination, 2100.0, 0.0, 0.1, 200u),
                Station(StationRole.Origin, TS, 0.0, 50.0, 100u),
            };
            Assert.Equal(1, MissionPeriodicity.SelectAnchorConstraintIndex(withRoles, null));
            var noRoles = new List<PhaseConstraint>
            {
                Station(StationRole.None, 2100.0, 0.0, 0.1, 200u),
                Station(StationRole.None, TS, 0.0, 50.0, 100u),
            };
            Assert.Equal(0, MissionPeriodicity.SelectAnchorConstraintIndex(noRoles, null));
        }

        [Fact]
        public void MixedChain_RungOneRungFourRungOne_MatchesTheOracle_AndCrossesGrids()
        {
            // D's error steps 50 s per S lap (zero every 41 S laps, 82000 s, about twice the
            // cap); a 20000 s spacing makes every other run find a window inside the cap.
            const double tD = 2050.0, biasD = 0.0, spacing = 20000.0, floor = 10000.0;
            var s = Build(Pair(tD, biasD), floor, spacing);
            var oracle = Oracle(0.0, TS, 0.0, tD, biasD, 1.0, floor, spacing, 60);
            bool sawOneFourOne = false;
            for (int c = 0; c < 60; c++)
            {
                LadderLaunch l = Get(s, c);
                Assert.Equal(oracle[c].Rung, l.Rung);
                Assert.Equal(oracle[c].UT, l.LaunchUT, 6);
                Assert.Equal(l.Rung == 4 ? StationLadderGrid.Destination : StationLadderGrid.Origin, l.Grid);
                if (c >= 2 && Get(s, c - 2).Rung == 1 && Get(s, c - 1).Rung == 4 && l.Rung == 1)
                {
                    sawOneFourOne = true;
                    // the run after a rung-4 launch comes due from that launch and lands on S's grid again
                    Assert.Equal(Get(s, c - 1).LaunchUT + spacing, l.DueUT, 6);
                }
            }
            Assert.True(sawOneFourOne, "the chain mixes rung 1, rung 4, rung 1");
        }

        [Fact]
        public void FarQuery_EqualsSteppedQueries_UtRungAndLaps()
        {
            const double tD = 2300.0, biasD = -200.0, spacing = 20000.0;
            var far = Build(Pair(tD, biasD), 10000.0, spacing);
            var stepped = Build(Pair(tD, biasD), 10000.0, spacing);
            Assert.True(far.TryGetLaunchUT(500, out double farUT));
            double ut = 0.0;
            for (int i = 0; i <= 500; i++)
                ut = stepped.NextLaunchAfter(ut);
            Assert.Equal(farUT, ut);
            LadderLaunch a = Get(far, 500), b = Get(stepped, 500);
            Assert.Equal(a.Rung, b.Rung);
            Assert.Equal(a.Laps, b.Laps);
            Assert.True(far.TryResolveActiveLaunch(farUT + 1.0, out double active, out long cycle));
            Assert.Equal(farUT, active);
            Assert.Equal(500, cycle);
        }

        [Fact]
        public void RoundTrip_ReturnMissesTheStartStation_RungOneNotTaken_RungFourTaken()
        {
            var constraints = Pair(TS, biasD: 0.3);
            constraints.Add(Station(StationRole.Return, TS, bias: 3.0, tolerance: 1.0, pid: 100u));
            var missed = Build(constraints, 10000.0, 3000.0);
            Assert.Equal(4, Get(missed, 0).Rung);
            Assert.Equal(2.7, Get(missed, 0).ReturnErrorSeconds, 6);

            var both = Pair(TS, biasD: 0.3);
            both.Add(Station(StationRole.Return, TS, bias: 0.5, tolerance: 1.0, pid: 100u));
            var taken = Build(both, 10000.0, 3000.0);
            LadderLaunch l = Get(taken, 0);
            Assert.Equal(1, l.Rung);
            Assert.Equal(0.5, l.ReturnErrorSeconds, 6);
        }

        // ---------------- the base, the commitment, the cap ----------------

        [Fact]
        public void Base_IsInstalledVerbatim_AndCyclesCountFromIt()
        {
            var b = new StationLadderBase { Set = true, Cycle = 41, LaunchUT = 123456.0, Rung = 4, Laps = 0 };
            var s = Build(Pair(TS, biasD: 0.2), floor: 10000.0, minSpacing: 3000.0, ladderBase: b);
            Assert.Equal(41, s.LadderFirstCycle);
            LadderLaunch l = Get(s, 41);
            Assert.Equal(123456.0, l.LaunchUT);
            Assert.Equal(4, l.Rung);
            Assert.Equal(LadderLaunchSource.Base, l.Source);
            Assert.False(s.TryGetLaunchUT(40, out _));
            Assert.True(s.TryResolveActiveLaunch(123456.0 + 5.0, out _, out long cycle));
            Assert.Equal(41, cycle);
            LadderLaunch next = Get(s, 42);
            Assert.Equal(123456.0 + 3000.0, next.DueUT, 6);
            Assert.Equal(1, next.Rung);
            Assert.False(s.TryResolveActiveLaunch(123000.0, out _, out _));
        }

        [Fact]
        public void VirtualBase_TheFirstLaunchIsTheNextCycle_AtOrAfterTheBaseUT()
        {
            var b = new StationLadderBase { Set = true, Cycle = 7, LaunchUT = 50000.5, Rung = 0 };
            var s = Build(Pair(TS, biasD: 0.2), floor: 10000.0, minSpacing: 3000.0, ladderBase: b);
            Assert.Equal(8, s.LadderFirstCycle);
            LadderLaunch l = Get(s, 8);
            Assert.Equal(52000.0, l.LaunchUT, 6);
            Assert.Equal(50000.5, l.DueUT, 6);
            Assert.False(s.TryGetLaunchUT(7, out _));
        }

        [Theory]
        [InlineData(0.2, 1)]   // in step: the running launch is rung 1
        [InlineData(400.0, 4)] // out of step: rung 4
        public void Rebuild_StartBiasMovedMidRun_TheRunningLaunchKeepsItsUtRungAndLaps(double biasD, int rung)
        {
            var a = Build(Pair(TS, biasD), 10000.0, 3000.0);
            LadderLaunch running = Get(a, 5);
            Assert.Equal(rung, running.Rung);
            var b = new StationLadderBase { Set = true, Cycle = 5, LaunchUT = running.LaunchUT, Rung = running.Rung, Laps = running.Laps };
            var rebuilt = Build(Pair(TS, biasD + 0.2, biasS: 0.2), 10000.0, 3000.0, b);
            LadderLaunch same = Get(rebuilt, 5);
            Assert.Equal(running.LaunchUT, same.LaunchUT);
            Assert.Equal(running.Rung, same.Rung);
            Assert.Equal(running.Laps, same.Laps);
            Assert.True(rebuilt.TryResolveActiveLaunch(running.LaunchUT + 100.0, out _, out long cycle));
            Assert.Equal(5, cycle);
        }

        [Theory]
        [InlineData(0.2, 1)]
        [InlineData(400.0, 4)]
        public void Rebuild_BiasMovedMidWait_TheNextLaunchMovesByAtMostTheBiasChange(double biasD, int rung)
        {
            var a = Build(Pair(TS, biasD), 10000.0, 3000.0);
            LadderLaunch passed = Get(a, 5);
            LadderLaunch next = Get(a, 6);
            Assert.Equal(rung, next.Rung);
            var b = new StationLadderBase { Set = true, Cycle = 5, LaunchUT = passed.LaunchUT, Rung = passed.Rung };
            // both stations' biases move 0.2 s: the grids move 0.2 s, the relative phase does not
            var rebuilt = Build(Pair(TS, biasD + 0.2, biasS: 0.2), 10000.0, 3000.0, b, a.ResolvedStationLaunches);
            LadderLaunch kept = Get(rebuilt, 6);
            Assert.Equal(next.Rung, kept.Rung);
            Assert.Equal(LadderLaunchSource.Commitment, kept.Source);
            Assert.True(Math.Abs(kept.LaunchUT - next.LaunchUT) <= 0.2 + 1e-3);
        }

        [Fact]
        public void Commitment_ARungFourLaunchSurvivesAnEarlierRungOneWindow()
        {
            // D 10 s out of a 5 s tolerance: rung 4, the D window 10 s after the S window... then
            // a re-read puts D 2 s off (inside): the scan would now take the earlier S window,
            // but the announced rung-4 launch is kept.
            const double tol = 5.0;
            var a = Build(Pair(TS, biasD: -10.0, tolD: tol), 10000.0, 3000.0);
            LadderLaunch announced = Get(a, 1);
            Assert.Equal(4, announced.Rung);
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = Get(a, 0).LaunchUT, Rung = Get(a, 0).Rung };
            var fresh = Build(Pair(TS, biasD: -2.0, tolD: tol), 10000.0, 3000.0, b);
            Assert.Equal(1, Get(fresh, 1).Rung);
            Assert.True(Get(fresh, 1).LaunchUT < announced.LaunchUT, "a rung-1 window now comes first");
            var kept = Build(Pair(TS, biasD: -2.0, tolD: tol), 10000.0, 3000.0, b, a.ResolvedStationLaunches);
            LadderLaunch l = Get(kept, 1);
            Assert.Equal(4, l.Rung);
            Assert.Equal(LadderLaunchSource.Commitment, l.Source);
            Assert.Equal(announced.LaunchUT - 8.0, l.LaunchUT, 3); // moved with D's grid only
        }

        [Fact]
        public void Commitment_APinWithNoKnownGridOrigin_MayNotMoveWithTheGrid()
        {
            // The same rung-4 pin as above, but seeded with no grid origin (the default of a
            // launch read from a save): the 8 s grid move is no longer allowed, so the pin is
            // released and the scan takes the earlier rung-1 window.
            const double tol = 5.0;
            var a = Build(Pair(TS, biasD: -10.0, tolD: tol), 10000.0, 3000.0);
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = Get(a, 0).LaunchUT, Rung = Get(a, 0).Rung };
            Get(a, 1);
            var pins = new List<StationCommittedLaunch>();
            foreach (StationCommittedLaunch p in a.ResolvedStationLaunches)
            {
                StationCommittedLaunch q = p;
                q.GridOriginKnown = false;
                pins.Add(q);
            }
            var rebuilt = Build(Pair(TS, biasD: -2.0, tolD: tol), 10000.0, 3000.0, b, pins);
            LadderLaunch l = Get(rebuilt, 1);
            Assert.Equal(1, l.Rung);
            Assert.Equal(LadderLaunchSource.Scan, l.Source);
            Assert.Contains(logLines, x => x.Contains("station ladder commitment released: mission=m-test cycle=1")
                && x.Contains("allowed 0.001s"));
        }

        [Fact]
        public void Commitment_ARungOneLaunchTheDestinationNoLongerAdmits_IsReleasedWithTheRest()
        {
            // The announcement holds the old reading's rung-1 launch for cycle 1 (D 0.5 s off,
            // inside 1 s) and, from cycle 2 on, exactly what the new reading (D 1.5 s off) would
            // announce itself, so every later pin is admissible on its own: the control, whose
            // cycle 1 is the new reading's too, keeps them all. Releasing cycle 1 still releases
            // every later pin, and each is re-derived.
            const int last = 5;
            var a = Build(Pair(TS, biasD: 0.5), 10000.0, 3000.0);
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = Get(a, 0).LaunchUT, Rung = 1 };
            Get(a, last);
            var reread = Build(Pair(TS, biasD: 1.5), 10000.0, 3000.0, b);
            Get(reread, last);
            Assert.Equal(1, Get(a, 1).Rung);
            Assert.Equal(4, Get(reread, 1).Rung);
            var spliced = new List<StationCommittedLaunch>();
            var control = new List<StationCommittedLaunch>();
            for (int c = 0; c <= last; c++)
            {
                spliced.Add(c <= 1 ? a.ResolvedStationLaunches[c] : reread.ResolvedStationLaunches[c]);
                control.Add(reread.ResolvedStationLaunches[c]);
            }

            var kept = Build(Pair(TS, biasD: 1.5), 10000.0, 3000.0, b, control);
            for (int c = 1; c <= last; c++)
                Assert.Equal(LadderLaunchSource.Commitment, Get(kept, c).Source);
            Assert.DoesNotContain(logLines, x => x.Contains("station ladder commitment released"));

            var rebuilt = Build(Pair(TS, biasD: 1.5), 10000.0, 3000.0, b, spliced);
            for (int c = 1; c <= last; c++)
            {
                LadderLaunch l = Get(rebuilt, c);
                Assert.Equal(LadderLaunchSource.Scan, l.Source);
                Assert.Equal(Get(reread, c).LaunchUT, l.LaunchUT, 6);
                Assert.Equal(4, l.Rung);
            }
            Assert.Single(logLines, x => x.Contains("station ladder commitment released"));
            Assert.Contains(logLines, x => x.Contains("station ladder commitment released: mission=m-test cycle=1")
                && x.Contains("a strict station is out of tolerance under the new reading"));
        }

        [Fact]
        public void Commitment_APinIsKeptOnlyWhileItIsAtOrAfterTheDueTime()
        {
            // D 400 s ahead of S: rung 4 every run on D's grid (-400 + k * 2000), cycle 0 at
            // 11600 and cycle 1 announced at 15600. A rebuild whose floor is exactly the
            // announced launch keeps it; one whose floor is half a second later releases it and
            // takes the next D window.
            var a = Build(Pair(TS, biasD: 400.0), 10000.0, 3000.0);
            LadderLaunch announced = Get(a, 1);
            Assert.Equal(4, announced.Rung);
            Assert.Equal(15600.0, announced.LaunchUT, 6);
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = Get(a, 0).LaunchUT, Rung = Get(a, 0).Rung };

            var atDue = Build(Pair(TS, biasD: 400.0), 15600.0, 3000.0, b, a.ResolvedStationLaunches);
            LadderLaunch k = Get(atDue, 1);
            Assert.Equal(LadderLaunchSource.Commitment, k.Source);
            Assert.Equal(15600.0, k.DueUT, 6);
            Assert.Equal(15600.0, k.LaunchUT, 6);

            var pastDue = Build(Pair(TS, biasD: 400.0), 15600.5, 3000.0, b, a.ResolvedStationLaunches);
            LadderLaunch l = Get(pastDue, 1);
            Assert.Equal(LadderLaunchSource.Scan, l.Source);
            Assert.Equal(4, l.Rung);
            Assert.Equal(15600.5, l.DueUT, 6);
            Assert.Equal(17600.0, l.LaunchUT, 6);
            Assert.Contains(logLines, x => x.Contains("station ladder commitment released: mission=m-test cycle=1")
                && x.Contains("before the due time 15600.50"));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(-5.0)]
        [InlineData(double.NaN)]
        public void ZeroSpacing_EveryLaunchIsStrictlyAfterThePreviousOne(double spacing)
        {
            // A spacing of 0 (NaN and negative clamp to it) makes each run due at the previous
            // launch: the next one is the first grid step strictly after it, never the same UT.
            var inStep = Build(Pair(TS, biasD: 0.4), 10000.0, spacing);     // rung 1, S's grid
            var outOfStep = Build(Pair(TS, biasD: 400.0), 10000.0, spacing); // rung 4, D's grid
            for (long c = 0; c < 20; c++)
            {
                Assert.Equal(1, Get(inStep, c).Rung);
                Assert.Equal(10000.0 + c * TS, Get(inStep, c).LaunchUT, 6);
                Assert.Equal(4, Get(outOfStep, c).Rung);
                Assert.Equal(11600.0 + c * TS, Get(outOfStep, c).LaunchUT, 6);
            }
            Assert.Equal(TS, inStep.MinIntervalSeconds, 6);
            Assert.Equal(TS, outOfStep.MinIntervalSeconds, 6);

            // A mixed chain crosses grids and still steps forward at every launch.
            var mixed = Build(Pair(2050.0, biasD: 0.0), 10000.0, spacing);
            bool sawRungOne = false, sawRungFour = false;
            for (long c = 1; c < 200; c++)
            {
                LadderLaunch prev = Get(mixed, c - 1), l = Get(mixed, c);
                Assert.True(l.LaunchUT > prev.LaunchUT, "cycle " + c + " is after cycle " + (c - 1));
                double bound = l.Rung == 4 ? 2050.0 : Cap; // rung 4: D's next lap; rung 1: inside the cap
                Assert.True(l.LaunchUT - prev.LaunchUT <= bound + 1e-6, "cycle " + c + " is inside its rung's reach");
                sawRungOne |= l.Rung == 1;
                sawRungFour |= l.Rung == 4;
            }
            Assert.True(sawRungOne && sawRungFour, "the chain mixes the rungs");

            Assert.True(inStep.TryResolveActiveLaunch(10000.0 + 100.0 * TS + 1.0, out double active, out long cycle));
            Assert.Equal(100, cycle);
            Assert.Equal(10000.0 + 100.0 * TS, active, 6);
            Assert.DoesNotContain(logLines, x => x.Contains("launches from its base in one build"));
        }

        [Fact]
        public void ZeroSpacing_APinAtThePreviousLaunch_IsReleased()
        {
            // With a zero spacing cycle 1 comes due at cycle 0's launch, so a pin announcing that
            // same UT passes every other check; it is released and the next S lap is taken.
            var b = new StationLadderBase { Set = true, Cycle = 0, LaunchUT = 10000.0, Rung = 1 };
            var pins = new List<StationCommittedLaunch>
            {
                new StationCommittedLaunch { Cycle = 0, LaunchUT = 10000.0, Rung = 1, GridOriginUT = 0.0, GridOriginKnown = true },
                new StationCommittedLaunch { Cycle = 1, LaunchUT = 10000.0, Rung = 1, GridOriginUT = 0.0, GridOriginKnown = true },
            };
            var s = Build(Pair(TS, biasD: 0.4), 10000.0, 0.0, b, pins);
            LadderLaunch l = Get(s, 1);
            Assert.Equal(LadderLaunchSource.Scan, l.Source);
            Assert.Equal(12000.0, l.LaunchUT, 6);
            Assert.Contains(logLines, x => x.Contains("station ladder commitment released: mission=m-test cycle=1")
                && x.Contains("not after the previous launch 10000.00"));
        }

        [Fact]
        public void SaveAtCycleN_ColdLoad_LaunchNPlusOneHasTheSameUtRungAndLaps()
        {
            const double tD = 2300.0, biasD = -200.0, spacing = 20000.0;
            var a = Build(Pair(tD, biasD), 10000.0, spacing);
            for (long n = 3; n < 40; n += 7)
            {
                LadderLaunch at = Get(a, n);
                var b = new StationLadderBase { Set = true, Cycle = n, LaunchUT = at.LaunchUT, Rung = at.Rung, Laps = at.Laps };
                var loaded = Build(Pair(tD, biasD), 10000.0, spacing, b);
                LadderLaunch x = Get(a, n + 1), y = Get(loaded, n + 1);
                Assert.Equal(x.LaunchUT, y.LaunchUT);
                Assert.Equal(x.Rung, y.Rung);
                Assert.Equal(x.Laps, y.Laps);
            }
        }

        [Fact]
        public void LongRoutes_NeverPark_AndARebuildFarAlongCostsWhatOneAtTheStartDoes()
        {
            var s = Build(Pair(TS, biasD: 400.0), 2000.0, TS); // rung 4 every lap
            Assert.True(s.TryGetLaunchUT(8193, out double ut8193));
            Assert.False(double.IsNaN(s.NextLaunchAfter(ut8193)));

            var fromStart = Build(Pair(2300.0, -200.0), 10000.0, 20000.0);
            Get(fromStart, 100);
            long startProbes = fromStart.LadderProbeCount;
            LadderLaunch at8000;
            var walk = Build(Pair(2300.0, -200.0), 10000.0, 20000.0);
            at8000 = Get(walk, 8000);
            var b = new StationLadderBase { Set = true, Cycle = 8000, LaunchUT = at8000.LaunchUT, Rung = at8000.Rung };
            var rebased = Build(Pair(2300.0, -200.0), 10000.0, 20000.0, b);
            Get(rebased, 8100);
            Assert.True(rebased.LadderProbeCount <= 2 * startProbes + 100,
                "a rebuild from a far base costs what one from the start does: " + rebased.LadderProbeCount + " vs " + startProbes);
            Assert.Equal(Get(walk, 8100).LaunchUT, Get(rebased, 8100).LaunchUT);
        }

        [Fact]
        public void BaseToken_ChangesEvery4096Cycles()
        {
            Assert.Equal("-", StationLadder.BaseToken(-1));
            Assert.Equal("0", StationLadder.BaseToken(0));
            Assert.Equal("0", StationLadder.BaseToken(4095));
            Assert.Equal("1", StationLadder.BaseToken(4096));
            Assert.Equal("2", StationLadder.BaseToken(8192));
        }

        // ---------------- the set, the origin constraint, every other shape ----------------

        [Fact]
        public void LadderSet_NeedsRolesOnEveryStation()
        {
            Assert.True(StationLadder.IsLadderConstraintSet(Pair(TS, 0.0)));
            var noOrigin = Pair(TS, 0.0);
            noOrigin[1] = Station(StationRole.None, TS, 0.0);
            Assert.False(StationLadder.IsLadderConstraintSet(noOrigin));
            var pad = Pair(TS, 0.0);
            pad.Add(new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = "Kerbin", PeriodSeconds = 21600.0 });
            Assert.False(StationLadder.IsLadderConstraintSet(pad));
            var twoOrigins = Pair(TS, 0.0);
            twoOrigins.Add(Station(StationRole.Origin, TS, 0.0));
            Assert.False(StationLadder.IsLadderConstraintSet(twoOrigins));
            var unlocked = Pair(TS, 0.0);
            PhaseConstraint u = unlocked[0]; u.StationLocked = false; unlocked[0] = u;
            Assert.False(StationLadder.IsLadderConstraintSet(unlocked));
        }

        [Fact]
        public void TwoStationsWithoutRoles_BuildExactlyAsBefore()
        {
            // A non-route mission meeting two stations, and the same pair with roles stripped,
            // takes the existing path (no ladder; equal periods collapse to no schedule as today).
            var plain = new List<PhaseConstraint>
            {
                Station(StationRole.None, TS, 0.4, 1.0, 200u),
                Station(StationRole.None, TS, 0.0, 5.0, 100u),
            };
            Assert.False(MissionPeriodicity.TryBuildRelaunchSchedule(
                plain, Support.Supported, 0.0, 10000.0, null, out MissionRelaunchSchedule none, 3000.0));
            Assert.Null(none);
            var distinct = new List<PhaseConstraint>
            {
                Station(StationRole.None, 2300.0, -200.0, 1.0, 200u),
                Station(StationRole.None, TS, 0.0, 5.0, 100u),
            };
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                distinct, Support.Supported, 0.0, 10000.0, null, out MissionRelaunchSchedule old, 20000.0));
            Assert.False(old.IsStationLadder);
            Assert.Equal(0, old.LadderFirstCycle);
        }

        private static StationLockResult MatchedOrigin(double period = TS, double bias = 0.7)
        {
            return new StationLockResult
            {
                State = StationLockState.NoConstraint,
                HaveCandidate = true,
                Candidate = new StationMeetingCandidate { StationPid = 100u, UT = 640.41 },
                HaveMeeting = true,
                Meeting = new StationMeetingPoint { BodyName = "Kerbin", UT = 640.41 },
                LiveRead = true,
                Match = new StationOrbitMatchResult { Class = StationOrbitClass.Match, PeriodSeconds = period, BiasSeconds = bias },
            };
        }

        [Fact]
        public void OriginConstraint_FromAMatchedReading_IsTheExactAnchorWithTheLivePeriodAndBias()
        {
            Assert.True(StationLadder.TryBuildOriginConstraint(MatchedOrigin(), 600.0, out PhaseConstraint c));
            Assert.Equal(ConstraintKind.VesselOrbital, c.Kind);
            Assert.Equal(StationRole.Origin, c.Role);
            Assert.True(c.StationLocked);
            Assert.Equal(TS, c.PeriodSeconds);
            Assert.Equal(0.7, c.LivePhaseBiasSeconds);
            Assert.Equal(40.41, c.PhaseOffsetSeconds, 6);
            Assert.Equal(100u, c.AnchorVesselPid);
            Assert.Equal("Kerbin", c.BodyName);

            StationLockResult moved = MatchedOrigin();
            moved.Match.Class = StationOrbitClass.Moved;
            Assert.False(StationLadder.TryBuildOriginConstraint(moved, 600.0, out _));
            StationLockResult unread = MatchedOrigin();
            unread.LiveRead = false;
            Assert.False(StationLadder.TryBuildOriginConstraint(unread, 600.0, out _));
        }

        private static ConstraintExtraction FocusedExtraction(int extra = 0)
        {
            var list = new List<PhaseConstraint> { Station(StationRole.None, 2300.0, -200.0, 1.0, 200u) };
            for (int i = 0; i < extra; i++)
                list.Add(new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = "Mun", PeriodSeconds = 138984.0 });
            return new ConstraintExtraction
            {
                Constraints = list, Support = Support.Supported, LaunchBodyName = "Kerbin", UT0 = 600.0,
                RendezvousFocusApplied = true,
            };
        }

        [Fact]
        public void ApplyLadderRoles_AFocusedLoneDestination_BecomesALadder()
        {
            ConstraintExtraction e = FocusedExtraction();
            Assert.True(StationLadder.TryApplyLadderRoles(ref e, MatchedOrigin(), out string reason), reason);
            Assert.Equal(2, e.Constraints.Count);
            Assert.Equal(StationRole.Destination, e.Constraints[0].Role);
            Assert.Equal(StationRole.Origin, e.Constraints[1].Role);
            Assert.True(StationLadder.IsLadderConstraintSet(e.Constraints));
            Assert.Equal(1, MissionPeriodicity.SelectAnchorConstraintIndex(e.Constraints, null));
        }

        [Fact]
        public void ApplyLadderRoles_EveryOtherShape_IsLeftAlone()
        {
            ConstraintExtraction moon = FocusedExtraction(extra: 1);
            Assert.False(StationLadder.TryApplyLadderRoles(ref moon, MatchedOrigin(), out string r1));
            Assert.Contains("destination station alone", r1);
            Assert.Equal(2, moon.Constraints.Count);
            Assert.Equal(StationRole.None, moon.Constraints[0].Role);

            ConstraintExtraction unfocused = FocusedExtraction();
            unfocused.RendezvousFocusApplied = false;
            Assert.False(StationLadder.TryApplyLadderRoles(ref unfocused, MatchedOrigin(), out _));

            ConstraintExtraction crossParent = FocusedExtraction();
            crossParent.Support = Support.UnsupportedCrossParent;
            Assert.False(StationLadder.TryApplyLadderRoles(ref crossParent, MatchedOrigin(), out _));

            ConstraintExtraction movedStart = FocusedExtraction();
            StationLockResult moved = MatchedOrigin();
            moved.Match.Class = StationOrbitClass.Moved;
            Assert.False(StationLadder.TryApplyLadderRoles(ref movedStart, moved, out string r2));
            Assert.Contains("start station gives no timing", r2);
            Assert.Single(movedStart.Constraints);
        }

        [Fact]
        public void ConstraintToString_ShowsTheRoleOnlyOnALadderStation()
        {
            Assert.DoesNotContain("role=", Station(StationRole.None, TS, 0.0).ToString());
            Assert.EndsWith(" role=Origin", Station(StationRole.Origin, TS, 0.0).ToString());
        }

        [Fact]
        public void BuildLine_NamesBothStationsAndTheFirstLaunch()
        {
            Build(Pair(TS, biasD: 0.4), floor: 10000.0, minSpacing: 3000.0);
            Assert.Contains(logLines, x => x.Contains("[MissionPeriodicity]")
                && x.Contains("station ladder schedule: mission=m-test origin=100 T_S=2000.00s biasS=0.00s dest=200 T_D=2000.00s biasD=0.40s tolD=1.00s strict=1 coast=[none] cap=43200s floor=10000.00")
                && x.Contains("firstCycle=0 firstLaunch=10000.00 firstRung=1 firstLaps=0 kept=0"));
        }
    }
}
