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
    /// little under half a lap, as a direct flight records it. The switch is off, so the loop
    /// builder flies that route as before; the coast it would take is read through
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
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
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
            List<PhaseConstraint> pair = null, IBodyInfo bodies = null, double? ut0 = null)
        {
            pair = pair ?? Pair();
            return MissionLoopUnitBuilder.ChooseLadderCoast(on, wholeLap, f.Committed, unit.MemberIndices,
                F.IndexOf(f, C.TugToB), f.Tree, new ConstraintExtraction
                {
                    Constraints = new List<PhaseConstraint> { pair[0] }, Support = Support.Supported,
                    UT0 = ut0 ?? unit.SpanStartUT, LaunchBodyName = "Kerbin",
                }, pair, C.UndockAUT, unit.SpanStartUT, unit.SpanEndUT, bodies ?? f.Source, "m1");
        }

        // The switch is off: a direct hop keeps rungs 1 and 4, launch for launch what a ladder
        // with no coast flies, with no lead, no line about a direct coast and no timing entry.
        [Fact]
        public void SwitchOff_TheDirectHopFliesAsBefore()
        {
            Assert.False(StationLadder.DirectHopLapsEnabled);
            F.Loaded f = LoadDirect();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(f);
            MissionRelaunchSchedule s = unit.RelaunchSchedule;
            Assert.True(s.IsStationLadder);
            Assert.Contains(lines, l => l.Contains("station ladder: base=[none]") && l.Contains("coast=[none]"));
            Assert.DoesNotContain(lines, l => l.Contains("direct coast"));
            var rungs = new HashSet<byte>();
            for (long c = 0; c < 40; c++)
            {
                Assert.True(s.TryGetLadderLaunch(c, out LadderLaunch l));
                rungs.Add(l.Rung);
                Assert.Equal(0, l.Laps);
                Assert.False(s.TryGetLaunchTiming(c, out _));
                Assert.False(s.LaunchRetimesCoast(c));
                for (double phase = 0.0; phase < unit.SpanEndUT - unit.SpanStartUT; phase += 911.0)
                {
                    GhostPlaybackLogic.SpanLoopFrame frame = GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(
                        l.LaunchUT + phase, unit.PhaseAnchorUT, unit.SpanStartUT, unit.SpanEndUT - unit.SpanStartUT, s, null, 0.0);
                    Assert.Equal(unit.SpanStartUT + phase, frame.LoopUT, 6);
                    Assert.Equal(0.0, frame.CoastLeadSeconds);
                }
            }
            Assert.Contains((byte)4, rungs);
            Assert.DoesNotContain((byte)2, rungs);

            var whole = new StationLadderCoast { PeriodSeconds = 1925.0, RecordedLaps = 2 };
            Assert.Null(Choose(false, f, unit, null));
            Assert.Same(whole, Choose(false, f, unit, whole));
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
