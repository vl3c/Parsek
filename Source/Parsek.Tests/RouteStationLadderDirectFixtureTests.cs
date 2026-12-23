using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using C = Parsek.Tests.RouteStationLadderCoastFixtureTests;
using F = Parsek.Tests.RouteDestinationLockTests;

namespace Parsek.Tests
{
    /// <summary>
    /// The direct hop of the station ladder (docs/dev/plans/plan-route-destination-lock.md step 5)
    /// over the flown fixture `station-phasing-recorded` with its coast cut to the last 870 s, a
    /// little under half a lap, as a direct flight records it. The loop builder flies that route
    /// with extra laps; the coast it takes is read through
    /// <see cref="MissionLoopUnitBuilder.ChooseLadderCoast"/>.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStationLadderDirectFixtureTests : IDisposable
    {
        private const double TA = 1957.13, TB = 1894.12, MeetingUT = 7916.0;
        private readonly List<string> lines = new List<string>();

        public RouteStationLadderDirectFixtureTests()
        {
            VesselNameStore.EnsureLaunchIdentityLinkRuleInstalled();
            Reset();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            // The extra laps of a direct hop alone, as a flight with no circling orbit flies them.
            StationLadder.CirclingEnabledForTesting = false;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            StationLadder.CirclingEnabledForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.ResetRateLimitsForTesting();
            MissionLoopUnitBuilder.SuppressLogging = false;
            MissionPeriodicity.SuppressLogging = false;
            StationLockMemo.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
        }

        private static F.Loaded LoadDirect()
        {
            F.Loaded f = F.Load(C.Fixture, C.TreeId);
            List<OrbitSegment> segs = f.Committed[F.IndexOf(f, C.TugToB)].OrbitSegments;
            int i = segs.FindIndex(s => Math.Abs(s.startUT - 3067.13) < 0.01);
            Assert.True(i >= 0, "the fixture's coast moved");
            OrbitSegment coast = segs[i];
            coast.startUT = coast.endUT - 870.0;
            segs[i] = coast;
            return f;
        }

        private static GhostPlaybackLogic.LoopUnit BuildUnit(F.Loaded f)
        {
            GhostPlaybackLogic.LoopUnitSet set = MissionLoopUnitBuilder.Build(
                new List<Mission> { RouteBackingMission.BuildMission(C.PhasingRoute(f), 13100.0) },
                new[] { f.Tree }, f.Committed, 30.0, f.Source);
            return Assert.Single(set.UnitsByOwner.Values);
        }

        private static PhaseConstraint Station(StationRole role, double period, uint pid, string body = "Kerbin")
            => new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = body, PeriodSeconds = period,
                PhaseOffsetSeconds = MeetingUT - C.UndockAUT, AnchorVesselPid = pid, StationLocked = true,
                LivePhaseBiasSeconds = 0.0, StationToleranceSeconds = period * 3.0 / 360.0, Role = role,
            };

        private static List<PhaseConstraint> Pair(string originBody = "Kerbin", double tB = TB) => new List<PhaseConstraint>
        {
            Station(StationRole.Destination, tB, C.StationBPid), Station(StationRole.Origin, TA, C.StationAPid, originBody),
        };

        private static StationLadderCoast Choose(
            bool on, F.Loaded f, GhostPlaybackLogic.LoopUnit unit, StationLadderCoast wholeLap,
            List<PhaseConstraint> pair = null, IBodyInfo bodies = null, double? ut0 = null, double running = 0.0)
        {
            pair = pair ?? Pair();
            return MissionLoopUnitBuilder.ChooseLadderCoast(on, wholeLap, f.Committed, unit.MemberIndices,
                F.IndexOf(f, C.TugToB), f.Tree, new ConstraintExtraction
                {
                    Constraints = new List<PhaseConstraint> { pair[0] }, Support = Support.Supported,
                    UT0 = ut0 ?? unit.SpanStartUT, LaunchBodyName = "Kerbin",
                }, pair, C.UndockAUT, unit.SpanStartUT, unit.SpanEndUT, bodies ?? f.Source, "m1", running);
        }

        // The switch is on: the loop builder flies a direct hop with extra whole laps where the two
        // stations need them, holding the clock inside the coast; its other launches are as recorded.
        [Fact]
        public void SwitchedOn_TheDirectHopFliesExtraLaps()
        {
            Assert.True(StationLadder.DirectHopLapsEnabled);
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.Contains(lines, l => l.Contains("station ladder: base=[none]")
                && l.Contains("coast=[6918.39..7788.39 lap=1925.43s recorded=0 extra=0..30 hold=7353.39]"));
            double span = unit.SpanEndUT - unit.SpanStartUT;
            int withLaps = 0;
            for (long c = 0; c < 40; c++)
            {
                Assert.True(s.TryGetLadderLaunch(c, out LadderLaunch l));
                Assert.InRange(l.Laps, 0, 30);
                Assert.Equal(l.Laps > 0, l.Rung == 2);
                Assert.Equal(l.Laps > 0, s.TryGetLaunchTiming(c, out LaunchTimingEntry timing));
                withLaps += l.Laps > 0 ? 1 : 0;
                double extra = s.LadderExtraSeconds(c), hold = 7353.39 - unit.SpanStartUT;
                Assert.InRange(extra - l.Laps * 1925.43, -1.0, 1.0);
                for (double phase = 0.0; phase < span + extra; phase += 911.0)
                {
                    GhostPlaybackLogic.SpanLoopFrame frame = GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
                        l.LaunchUT + phase, unit.PhaseAnchorUT, unit.SpanStartUT, span, s, null, 0.0);
                    double lead = Math.Min(Math.Max(phase - hold, 0.0), extra);
                    Assert.InRange(frame.LoopUT - unit.SpanStartUT - (phase - lead), -0.01, 0.01);
                    Assert.InRange(frame.CoastLeadSeconds - (phase < hold + extra ? lead : 0.0), -0.01, 0.01);
                    // The drawing's number is the clock's, for the tug on its coast.
                    Assert.Equal(frame.CoastLeadSeconds, GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(
                        unit, l.LaunchUT + phase, frame.LoopUT, f.Committed[F.IndexOf(f, C.TugToB)]), 6);
                }
            }
            Assert.True(withLaps > 0);
        }

        // With the coast finder switched off the builder is left with the whole-lap coast, or none.
        [Fact]
        public void SwitchOff_NoDirectCoastIsLookedFor()
        {
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            lines.Clear();
            var whole = new StationLadderCoast { PeriodSeconds = 1925.0, RecordedLaps = 2 };
            Assert.Null(Choose(false, f, unit, null));
            Assert.Same(whole, Choose(false, f, unit, whole));
            Assert.DoesNotContain(lines, l => l.Contains("direct coast"));
        }

        [Fact]
        public void SwitchOn_TheTugsShortCoastIsFound()
        {
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            StationLadderCoast coast = Choose(true, f, unit, null);
            Assert.NotNull(coast);
            Assert.Equal("6918.39..7788.39 lap=1925.43s recorded=0 extra=0..30 hold=7353.39", coast.ToString());
            Assert.Equal(unit.SpanEndUT - unit.SpanStartUT, coast.SpanSeconds, 6);
        }

        [Fact]
        public void SwitchOn_AUsefulWholeLapCoastWins_AUselessOneGivesWayToADirectCoastOnly()
        {
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            var useful = new StationLadderCoast { PeriodSeconds = 1925.43, RecordedLaps = 2 };
            Assert.Same(useful, Choose(true, f, unit, useful));
            var besideB = new StationLadderCoast { PeriodSeconds = TB, RecordedLaps = 2 };
            Assert.True(Choose(true, f, unit, besideB).HoldsClock);
            Assert.Same(besideB, Choose(true, f, unit, besideB, Pair(originBody: "Mun")));
        }

        // The limit "30 laps move the arrival by the tolerance" is read from the live stations at
        // every build. A launch that already flies extra laps keeps its coast on either side of it.
        [Fact]
        public void ARunningLaunchKeepsItsCoast_WhenAReadingCrossesTheLimit()
        {
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            double lap = Choose(true, f, unit, null).PeriodSeconds;
            // 30 laps against a tolerance of 3 degrees of the station's lap.
            double limit = lap / (1.0 - 3.0 / 360.0 / StationLadder.MaxExtraLaps);
            List<PhaseConstraint> helps = Pair(tB: limit + 0.01), noHelp = Pair(tB: limit - 0.01);
            Assert.NotNull(Choose(true, f, unit, null, helps));
            Assert.Null(Choose(true, f, unit, null, noHelp));
            Assert.Equal(lap, Choose(true, f, unit, null, noHelp, running: lap).PeriodSeconds);
            Assert.Null(Choose(true, f, unit, null, noHelp, running: lap + 1.0));
            // Read from the save: the laps are known, their length is not.
            Assert.Equal(lap, Choose(true, f, unit, null, noHelp, running: double.NaN).PeriodSeconds);

            // A recorded whole-lap coast on the limit neither takes over a direct run nor loses its own.
            var whole = new StationLadderCoast { PeriodSeconds = TB + 1.0, RecordedLaps = 2 };
            Assert.Same(whole, Choose(true, f, unit, whole));
            Assert.Equal(lap, Choose(true, f, unit, whole, running: lap).PeriodSeconds);
            Assert.Same(whole, Choose(true, f, unit, whole, running: 1000.0));
            var besideB = new StationLadderCoast { PeriodSeconds = TB, RecordedLaps = 2 };
            Assert.Same(besideB, Choose(true, f, unit, besideB, running: TB));
            // No launch with laps: the reading alone decides, as before.
            Assert.True(Choose(true, f, unit, besideB).HoldsClock);
        }

        [Fact]
        public void TheRunningCoastLap_IsTheBases_ElseTheAnnouncedLaunchs()
        {
            StationCommittedLaunch L(long cycle, long laps, double lap = 1925.43) => new StationCommittedLaunch
            {
                Cycle = cycle, Rung = (byte)(laps != 0 ? 2 : 1), ShiftRevs = laps, CoastLapSeconds = laps != 0 ? lap : 0.0,
            };
            StationLadderBase B(long cycle, long laps) => new StationLadderBase
            {
                Set = true, Cycle = cycle, LaunchUT = 100.0, Rung = (byte)(laps != 0 ? 2 : 1), Laps = laps,
            };
            double Lap(StationLadderBase b, params StationCommittedLaunch[] pins) => StationLadder.RunningCoastLapSeconds(b, pins);
            Assert.Equal(1900.0, Lap(B(5, 3), L(4, 1), L(5, 3, 1900.0), L(6, 2)));
            Assert.Equal(1925.43, Lap(B(5, 0), L(5, 0), L(6, 2)));
            Assert.Equal(0.0, Lap(B(5, 0), L(5, 0), L(6, 0), L(7, 4)));
            Assert.Equal(1925.43, Lap(default(StationLadderBase), L(0, 1)));
            Assert.Equal(0.0, Lap(default(StationLadderBase)));
            Assert.Equal(double.NaN, Lap(B(5, 3)));
            // The route keeps the lap with its base, so a load knows the running coast.
            StationLadderBase saved = B(5, 3);
            saved.CoastLapSeconds = 1900.0;
            Assert.Equal(1900.0, Lap(saved));
            Assert.Equal(1900.0, Lap(saved, L(6, 2)));
            Assert.Equal(double.NaN, Lap(B(5, 0), L(6, 2, 0.0)));
            Assert.Equal(0.0, StationLadder.RunningCoastLapSeconds(B(5, 0), null));
        }

        // Through the builder: a run with extra laps is under way when a reading puts the coast on
        // the wrong side of the limit; the rebuilt run is the same one, from the session's launches
        // and, after a load, from the base in the save.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARebuildMidRun_KeepsTheRunningLaunchsLaps(bool afterLoad)
        {
            // The coast's lap is put 2 ms past the limit from Station B's; a reading of Station B
            // 2.4 m higher (10 ms of its lap) then finds 30 laps too few.
            F.Loaded f = LoadDirect();
            double smaB = f.Source.Live[C.StationBPid].Elements.semiMajorAxis;
            double tB = 2.0 * Math.PI * Math.Sqrt(smaB * smaB * smaB / StationMeetingPointTests.KerbinMu);
            double lap = tB * (1.0 + 3.0 / 360.0 / StationLadder.MaxExtraLaps) + 0.002;
            List<OrbitSegment> segs = f.Committed[F.IndexOf(f, C.TugToB)].OrbitSegments;
            int i = segs.FindIndex(x => Math.Abs(x.endUT - 7788.39) < 0.01);
            OrbitSegment coast = segs[i];
            coast.semiMajorAxis = smaB * Math.Pow(lap / tB, 2.0 / 3.0);
            segs[i] = coast;
            Mission mission = RouteBackingMission.BuildMission(C.PhasingRoute(f), 13100.0);
            GhostPlaybackLogic.LoopUnit Build() => Assert.Single(MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, new[] { f.Tree }, f.Committed, 30.0, f.Source).UnitsByOwner.Values);
            MissionRelaunchSchedule s = Build().RelaunchSchedule;
            long c = 0;
            LadderLaunch run;
            while (s.TryGetLadderLaunch(c, out run) && run.Laps == 0 && c < 40)
                c++;
            Assert.True(run.Laps > 0);
            mission.RouteLadderBase = new StationLadderBase
            {
                Set = true, Cycle = run.Cycle, LaunchUT = run.LaunchUT, Rung = run.Rung, Laps = run.Laps,
            };
            if (afterLoad)
                StationLaunchCommitment.ResetForTesting();
            F.MoveStation(f, C.StationBPid, 2.4);
            StationLockMemo.ResetForTesting();
            ParsekLog.ResetRateLimitsForTesting();
            MissionRelaunchSchedule again = Build().RelaunchSchedule;
            Assert.True(again.IsStationLadder);
            Assert.True(again.TryGetLadderLaunch(run.Cycle, out LadderLaunch kept));
            Assert.Equal(run.Laps, kept.Laps);
            Assert.Equal(run.LaunchUT, kept.LaunchUT);
            Assert.Equal(s.LadderExtraSeconds(run.Cycle), again.LadderExtraSeconds(run.Cycle), 6);
        }

        [Fact]
        public void SwitchOn_ARefusalIsNamedInTheLog()
        {
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            void Refused(string reason, StationLadderCoast got)
            {
                Assert.Null(got);
                Assert.Contains(lines, l => l.Contains("[Mission]") && l.Contains("mission=m1 direct coast refused: " + reason));
            }
            Refused("OtherBody", Choose(true, f, unit, null, Pair(originBody: "Mun")));
            Refused("LapsDoNotHelp (6918.39..7788.39 LapsDoNotHelp)", Choose(true, f, unit, null, Pair(tB: 1925.43)));
            Refused("UnusableInput", Choose(true, f, unit, null, ut0: unit.SpanStartUT + 5.0));
            List<OrbitSegment> segs = f.Committed[F.IndexOf(f, C.TugToB)].OrbitSegments;
            segs.Clear();
            Refused("NoRailsCoast", Choose(true, f, unit, null));
        }

        // The drawn clock, the cargo's dock instant and the bisection agree on a run with extra
        // laps, whose dock is the span's last instant.
        [Fact]
        public void SwitchOn_TheClockAndTheDockInstantAgree()
        {
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit off = BuildUnit(f);
            StationLadderCoast coast = Choose(true, f, off, null);
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(Pair(), Support.Supported, off.SpanStartUT,
                13100.0, null, out MissionRelaunchSchedule s, coast.SpanSeconds, ladderTag: "m1", ladderCoast: coast));
            var unit = new GhostPlaybackLogic.LoopUnit(off.OwnerIndex, off.MemberIndices.ToArray(), off.SpanStartUT, off.SpanEndUT,
                coast.SpanSeconds, s.FirstLaunchUT, coast.SpanSeconds, null, s);
            int withLaps = 0;
            for (long c = 0; c < 12; c++)
            {
                Assert.True(s.TryGetLadderLaunch(c, out LadderLaunch l));
                Assert.InRange(l.Laps, 0, 30);
                withLaps += l.Laps > 0 ? 1 : 0;
                double extra = s.LadderExtraSeconds(c);
                double expected = l.LaunchUT + (C.DockBUT - unit.SpanStartUT) + extra;
                Assert.True(RouteLoopClock.TryGetDockInstant(unit, C.DockBUT, c, l.LaunchUT, expected + 500.0,
                    out double dock, out DockInstantMethod method, out DockInstantRefusal refusal), refusal.ToString());
                Assert.Equal(DockInstantMethod.Ladder, method);
                Assert.InRange(dock, expected - 1e-6, expected + RouteLoopClock.DockInstantToleranceSeconds);
                Assert.True(RouteLoopClock.TryBisectDockInstant(unit, C.DockBUT, c, l.LaunchUT, expected + 500.0,
                    out double bisected, out _));
                Assert.True(Math.Abs(dock - bisected) <= RouteLoopClock.DockInstantToleranceSeconds);
            }
            Assert.True(withLaps > 0);
        }
    }
}
