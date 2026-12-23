using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using D = Parsek.Tests.CirclingDepartureTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Rung 3 of the station ladder (docs/dev/plans/plan-route-catch-up-hop.md step G2): a run
    /// circles whole laps between its two burns until the destination is in place. The first run of
    /// each orbit pair is the reference calculation's; then what the rest of the ladder does with it.
    /// Pure, on departures burned in one instant.
    /// </summary>
    [Collection("Sequential")]
    public class StationLadderCirclingTests : IDisposable
    {
        private const double BurnUT = 5000.0;
        private readonly List<string> logLines = new List<string>();

        public StationLadderCirclingTests()
        {
            Reset();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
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
            MissionPeriodicity.SuppressLogging = false;
        }

        // Two stations and the recorded hop between them: Station A's orbit, the burn there, B's lap.
        private sealed class Hop
        {
            public double Radius, StationSpeed, TransferSpeed, TA, TB, Flight;
            public bool Jool;

            public double Tolerance => TB * 3.0 / 360.0;
            // The run ends an hour after the dock.
            public double Span => BurnUT + Flight + 3600.0;

            public CirclingDeparture Table(double shiftUT = 0.0)
            {
                CirclingDeparture table = D.FromInstants(
                    D.Burn(Jool ? D.Jool : StationMeetingPointTests.Kerbin, Radius, StationSpeed, TransferSpeed, BurnUT + shiftUT),
                    Jool ? D.Jool : StationMeetingPointTests.Kerbin, Jool ? D.JoolLimits : StationLadderDirectCoastTests.Kerbin(),
                    TA, Span, out CirclingRefusal why);
                Assert.True(table != null, why.ToString());
                return table;
            }
        }

        // Altitudes in km: A's low and high point (the burn is at the low one), B's.
        private static Hop Orbits(double aLow, double aHigh, double bLow, double bHigh, bool jool = false)
        {
            double mu = jool ? D.JoolMu : D.KerbinMu, body = jool ? 6e6 : 6e5;
            double r = body + aLow * 1e3, meet = body + bHigh * 1e3;
            double aA = body + (aLow + aHigh) * 500.0, aB = body + (bLow + bHigh) * 500.0, aT = 0.5 * (r + meet);
            return new Hop
            {
                Radius = r, Jool = jool, TA = D.Lap(aA, mu), TB = D.Lap(aB, mu), Flight = 0.5 * D.Lap(aT, mu),
                StationSpeed = Math.Sqrt(mu * (2.0 / r - 1.0 / aA)), TransferSpeed = Math.Sqrt(mu * (2.0 / r - 1.0 / aT)),
            };
        }

        private static Hop Named(string name)
        {
            switch (name)
            {
                case "k1": return Orbits(100, 100, 101, 101);
                case "k2": return Orbits(100, 100, 120, 120);
                case "k3": case "k10": return Orbits(100, 100, 250, 250);
                case "k4": return Orbits(250, 250, 100, 100);
                case "k5": return Orbits(100, 100, 1000, 1000);
                case "k9": return Orbits(100, 100, 150, 3000);
                case "s1": return Orbits(100, 300, 250, 250);
                default: return Orbits(250, 250, 260, 260, jool: true);
            }
        }

        private static PhaseConstraint Station(StationRole role, double period, double at, double bias, double tolerance, uint pid)
            => new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = period, PhaseOffsetSeconds = at,
                AnchorVesselPid = pid, StationLocked = true, LivePhaseBiasSeconds = bias, StationToleranceSeconds = tolerance, Role = role,
            };

        private static List<PhaseConstraint> Pair(Hop h, double biasB, double biasA = 0.0) => new List<PhaseConstraint>
        {
            Station(StationRole.Destination, h.TB, BurnUT + h.Flight, biasB, h.Tolerance, 200u),
            Station(StationRole.Origin, h.TA, 100.0, biasA, h.TA * 3.0 / 360.0, 100u),
        };

        private static MissionRelaunchSchedule Build(
            List<PhaseConstraint> stations, CirclingDeparture table, double spacing, double floor = 0.0,
            StationLadderBase chainBase = default, IReadOnlyList<StationCommittedLaunch> pins = null, double now = double.NaN,
            StationLadderCoast coast = null, StationLadderStay stay = default, StationLadderCoast back = null,
            CirclingDeparture tableBack = null)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                stations, Support.Supported, 0.0, floor, null, out MissionRelaunchSchedule s, spacing,
                committedLaunches: pins, ladderBase: chainBase, ladderTag: "m-circle", ladderCoast: coast, ladderBuildUT: now,
                ladderStay: stay, ladderCoastBack: back, ladderCircling: table, ladderCirclingBack: tableBack));
            return s;
        }

        private static LadderLaunch Get(MissionRelaunchSchedule s, long cycle)
        {
            Assert.True(s.TryGetLadderLaunch(cycle, out LadderLaunch l), "cycle " + cycle + " resolves");
            return l;
        }

        private static double Wrap(double x, double p)
        {
            double m = (x % p + p) % p;
            return m > 0.5 * p ? m - p : m;
        }

        // Rows of the reference calculation (general(), 2% of A's circular speed, tolerance 3 degrees
        // of B): B passes the meeting place `phase` of its lap after the first launch time; the launch,
        // the laps, their length and the fuel of the first run. k10 is k3 with B's plane tilted: the
        // tilt is flown at the meeting and changes nothing here.
        [Theory]
        [InlineData("k3", 0.10, 0, 2, 2180.8563, 0.00)]
        [InlineData("k3", 0.35, 0, 4, 1909.2181, 38.36)]
        [InlineData("k3", 0.60, 2, 2, 2187.8238, 0.00)]
        [InlineData("k3", 0.85, 1, 2, 2184.3401, 0.00)]
        [InlineData("k3", 0.97, 1, 1, 2062.9675, 0.00)]
        [InlineData("k4", 0.10, 1, 1, 2309.5140, 0.00)]
        [InlineData("k4", 0.35, 1, 2, 2378.5873, 0.00)]
        [InlineData("k4", 0.60, 3, 0, 0.0000, 0.00)]
        [InlineData("k4", 0.85, 0, 1, 2481.9815, 0.00)]
        [InlineData("k4", 0.97, 0, 2, 2337.5427, 0.00)]
        [InlineData("k5", 0.10, 1, 1, 3423.5623, 0.00)]
        [InlineData("k5", 0.35, 2, 1, 3157.0978, 0.00)]
        [InlineData("k5", 0.60, 1, 0, 0.0000, 0.00)]
        [InlineData("k5", 0.85, 0, 1, 3690.0267, 0.00)]
        [InlineData("k5", 0.97, 1, 1, 2543.8970, 0.00)]
        [InlineData("k1", 0.10, 0, 13, 1902.0274, 44.17)]
        [InlineData("k1", 0.35, 0, 5, 1903.6661, 42.84)]
        [InlineData("k1", 0.60, 0, 4, 2011.6465, 38.24)]
        [InlineData("k1", 0.85, 0, 12, 2019.6479, 44.01)]
        [InlineData("k1", 0.97, 0, 16, 2020.0348, 44.29)]
        [InlineData("k2", 0.10, 0, 6, 1910.0024, 37.73)]
        [InlineData("k2", 0.35, 0, 3, 1947.5804, 8.11)]
        [InlineData("k2", 0.60, 0, 11, 2063.1419, 44.71)]
        [InlineData("k2", 0.85, 0, 10, 1911.9933, 36.13)]
        [InlineData("k2", 0.97, 0, 8, 1909.9700, 37.76)]
        [InlineData("k9", 0.10, 2, 1, 2610.7190, 0.00)]
        [InlineData("k9", 0.35, 3, 1, 3333.7523, 0.00)]
        [InlineData("k9", 0.60, 5, 1, 2098.6572, 0.00)]
        [InlineData("k9", 0.85, 2, 0, 0.0000, 0.00)]
        [InlineData("k9", 0.97, 1, 1, 3174.6433, 0.00)]
        [InlineData("k10", 0.10, 0, 2, 2180.8563, 0.00)]
        [InlineData("k10", 0.35, 0, 4, 1909.2181, 38.36)]
        [InlineData("k10", 0.60, 2, 2, 2187.8238, 0.00)]
        [InlineData("k10", 0.85, 1, 2, 2184.3401, 0.00)]
        [InlineData("k10", 0.97, 1, 1, 2062.9675, 0.00)]
        [InlineData("s1", 0.10, 1, 2, 2294.7332, 0.00)]
        [InlineData("s1", 0.35, 1, 0, 0.0000, 0.00)]
        [InlineData("s1", 0.60, 0, 6, 2255.3601, 14.74)]
        [InlineData("s1", 0.85, 0, 4, 2236.7341, 25.61)]
        [InlineData("s1", 0.97, 0, 3, 2213.7413, 39.27)]
        [InlineData("j1", 0.10, 0, 21, 6022.2270, 129.70)]
        [InlineData("j1", 0.35, 0, 18, 5806.1855, 26.69)]
        [InlineData("j1", 0.60, 0, 4, 6002.0267, 115.07)]
        [InlineData("j1", 0.85, 0, 12, 6025.8372, 132.31)]
        [InlineData("j1", 0.97, 0, 16, 6026.9839, 133.13)]
        public void TheFirstRun_IsTheReferenceCalculations(
            string name, double phase, long launch, long laps, double lap, double fuel)
        {
            Hop h = Named(name);
            // B reaches the meeting at phase * TB + m * TB, the ship at k * TA + Flight.
            double biasB = h.Flight - phase * h.TB;
            MissionRelaunchSchedule s = Build(Pair(h, biasB), h.Table(), h.Span);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(launch, l.GridK);
            Assert.Equal(laps, l.Circling?.Laps ?? 0);
            Assert.Equal(laps == 0 ? 1 : 3, l.Rung);
            if (laps == 0)
            {
                Assert.InRange(Math.Abs(l.DestinationErrorSeconds), 0.0, h.Tolerance);
                Assert.False(s.TryGetLaunchTiming(0, out _));
                return;
            }
            Assert.InRange(l.Circling.LapSeconds - lap, -1e-3, 1e-3);
            Assert.InRange(l.Circling.DeltaV - fuel, -0.011, 0.011);
            Assert.InRange(Math.Abs(l.DestinationErrorSeconds), 0.0, 1e-5);
            // B stands at the meeting when the ship is there, from the drawn clock alone.
            double at = l.LaunchUT + BurnUT + h.Flight + s.LadderExtraSeconds(0);
            Assert.InRange(Wrap(at - (BurnUT + phase * h.TB), h.TB), -1e-5, 1e-5);
            Assert.InRange(Drawn(s, h, at - 1e-3).LoopUT - (BurnUT + h.Flight), -0.01, 0.01);
        }

        private static GhostPlaybackLogic.SpanLoopFrame Drawn(MissionRelaunchSchedule s, Hop h, double ut)
            => GhostPlaybackLogic.ComputeScheduledSpanLoopFrame(ut, s.FirstLaunchUT, 0.0, h.Span, s, null, 0.0);

        [Fact]
        public void ACirclingLaunch_CarriesItsLapsThroughEveryNumberOfTheRun()
        {
            Hop h = Named("k3");
            MissionRelaunchSchedule s = Build(Pair(h, h.Flight - 0.35 * h.TB), h.Table(), h.Span);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(3, l.Rung);
            Assert.Equal(0, l.Laps);
            LadderCircling c = l.Circling;
            Assert.InRange(c.AtUT, BurnUT, BurnUT + 0.01);
            Assert.Equal(c.Seconds, s.LadderExtraSeconds(0));
            Assert.Equal(0.0, s.LadderEventShiftSeconds(l, BurnUT - 1.0));
            Assert.Equal(c.Seconds, s.LadderEventShiftSeconds(l, c.AtUT));
            Assert.Equal(c.Seconds, s.LadderEventShiftSeconds(l, BurnUT + h.Flight));
            Assert.True(s.LaunchRetimesCoast(0));

            Assert.True(s.TryGetLaunchTiming(0, out LaunchTimingEntry t));
            Assert.Null(t.Cuts);
            LoopInsert insert = Assert.Single(t.Inserts);
            Assert.True(insert.Circling && insert.Holds);
            Assert.Equal(c.AtUT, insert.AtUT);
            Assert.Equal(c.Seconds, insert.Seconds);
            Assert.Equal(c.LapSeconds, insert.LapSeconds);
            Assert.Equal(c.AtUT, insert.Orbit.startUT);
            Assert.Equal(c.AtUT + c.Seconds, insert.Orbit.endUT, 6);
            Assert.InRange(D.Lap(insert.Orbit.semiMajorAxis, D.KerbinMu) - c.LapSeconds, -1e-5, 1e-5);
            Assert.Equal(h.Span + c.Seconds, t.EffectiveSpanSeconds, 6);

            // The clock waits at P for all the laps, and the next run starts after this one's end.
            Assert.InRange(Drawn(s, h, l.LaunchUT + c.AtUT + 0.5 * c.Seconds).LoopUT - c.AtUT, -1e-6, 1e-6);
            Assert.InRange(Drawn(s, h, l.LaunchUT + c.AtUT + c.Seconds + 100.0).LoopUT - (c.AtUT + 100.0), -1e-6, 1e-6);
            Assert.True(Get(s, 1).LaunchUT >= l.LaunchUT + h.Span + c.Seconds - 1e-6);
            Assert.Equal(l.LaunchUT + h.Span + c.Seconds, Get(s, 1).DueUT, 6);

            StationCommittedLaunch published = s.ResolvedStationLaunches[0];
            Assert.Equal(3, published.Rung);
            Assert.Same(c, published.Circling);
            Assert.Contains(logLines, x => x.Contains("rung=3 extraLaps=0") && x.Contains("circling=[at=5000.0") && x.Contains(" 4x1909.22s dv=38.36 "));
            Assert.Contains(logLines, x => x.Contains("station ladder schedule:") && x.Contains("circling=[5000.00..5000.01 instants=41 laps=1901.10..2363.22s maxDv=44.92]"));
        }

        // A coast's laps cost nothing either: a launch that only leaves recorded laps out may dock on
        // an earlier pass, and is taken for it.
        [Fact]
        public void AnEarlierPass_WithRecordedLapsLeftOut_IsTakenBeforeCircling()
        {
            Hop h = Named("k3");
            const double lap = 2100.0;
            StationLadderCoast coast = StationLadderCoast.From(new PhasingKnobInput
            {
                RunStartUT = 5100.0, RunEndUT = 5100.0 + 3.2 * lap, PeriodSeconds = lap, RecordedRevs = 3, SpanSeconds = 20000.0,
            }, undockUT: 100.0);
            // Two laps left out put B in place on the first pass there is.
            MissionRelaunchSchedule s = Build(Pair(h, 2 * lap), h.Table(), 20000.0, coast: coast);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(2, l.Rung);
            Assert.Equal(-2, l.Laps);
            Assert.Null(l.Circling);
            Assert.InRange(Math.Abs(l.DestinationErrorSeconds), 0.0, h.Tolerance);
        }

        [Fact]
        public void WithoutADeparture_TheLadderIsAsItWas()
        {
            Assert.True(StationLadder.CirclingEnabled);
            Hop h = Named("k3");
            MissionRelaunchSchedule s = Build(Pair(h, h.Flight - 0.35 * h.TB), null, h.Span);
            for (long c = 0; c < 20; c++)
            {
                Assert.True(Get(s, c).Rung == 1 || Get(s, c).Rung == 4);
                Assert.Null(Get(s, c).Circling);
            }
            Assert.DoesNotContain(logLines, x => x.Contains("ircling"));
        }

        // ---------------- rebuilds ----------------

        private static StationLadderBase At(in LadderLaunch l) => new StationLadderBase
        {
            Set = true, Cycle = l.Cycle, LaunchUT = l.LaunchUT, Rung = l.Rung, Laps = l.Laps, CoastLapSeconds = l.CoastLapSeconds,
            Later = l.Later, Circling = l.Circling,
        };

        private static void AssertSame(in LadderLaunch was, in LadderLaunch now, string where)
        {
            Assert.True(was.Cycle == now.Cycle && was.LaunchUT == now.LaunchUT && was.Rung == now.Rung
                && LadderCircling.Same(was.Circling, now.Circling) && StationLadder.SameWaits(was.Later, now.Later),
                $"{where}: cycle {was.Cycle} at {was.LaunchUT:R} rung {was.Rung} [{was.Circling}] became {now.Cycle} at {now.LaunchUT:R} rung {now.Rung} [{now.Circling}]");
        }

        // The route is ticked every 1700 s, saved, loaded and rebuilt at each tick, against one chain
        // read far ahead at once. catches: a pick that depends on when it is made, a saved number that
        // does not come back.
        [Theory]
        [InlineData("k3")]
        [InlineData("k1")]
        [InlineData("k5")]
        [InlineData("j1")]
        public void ManyShortTicksWithALoadEach_FlyTheRunsOfOneLongTick(string name)
        {
            Hop h = Named(name);
            CirclingDeparture table = h.Table();
            for (double phase = 0.05; phase < 1.0; phase += 0.3)
            {
                List<PhaseConstraint> stations = Pair(h, h.Flight - phase * h.TB);
                MissionRelaunchSchedule whole = Build(stations, table, h.Span);
                var route = new Route { Id = "r-circle", Stops = new List<RouteStop> { new RouteStop() } };
                int circled = 0;
                double end = Get(whole, 8).LaunchUT;
                for (double now = 1.0; now < end; now += 1700.0)
                {
                    MissionRelaunchSchedule s = Build(stations, table, h.Span,
                        chainBase: RouteLadderChain.StoredBase(route), pins: NextOf(route), now: now);
                    RouteOrchestrator.RecordLadderBase(route, s, now);
                    var node = new ConfigNode("ROUTE");
                    RouteCodec.SerializeInto(route, node);
                    route = RouteCodec.DeserializeFrom(node);
                    route.LastObservedLoopCycleIndex = route.HasLadderBase ? route.LadderBaseCycle : -1;
                    Assert.True(whole.TryGetLadderLaunchAfter(now, out LadderLaunch next));
                    Assert.True(s.TryGetLadderLaunchAfter(now, out LadderLaunch again));
                    AssertSame(next, again, name + " " + phase + " at " + now);
                    if (whole.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch flown))
                    {
                        Assert.Equal(flown.Cycle, route.LadderBaseCycle);
                        AssertSame(flown, Get(s, flown.Cycle), name + " under way " + phase + " at " + now);
                        circled += flown.Circling != null ? 1 : 0;
                    }
                }
                Assert.True(circled > 0, name + " " + phase);
            }
        }

        private static StationCommittedLaunch[] NextOf(Route route)
        {
            var mission = new Mission();
            RouteBackingMission.CopyLadderChain(route, mission, 1e9);
            return mission.RouteLadderNextSet ? new[] { mission.RouteLadderNext } : null;
        }

        // An announced run keeps its launch and laps while B's reading moves a little; only the lap
        // and with it the place follow. Past the tolerance the run is let go; one under way never is.
        [Fact]
        public void AnAnnouncedRun_FollowsASmallMoveOfB_AndIsLetGoPastTheTolerance()
        {
            Hop h = Named("k3");
            CirclingDeparture table = h.Table();
            double bias = h.Flight - 0.10 * h.TB;
            LadderLaunch was = Get(Build(Pair(h, bias), table, h.Span), 0);
            Assert.Equal(2, was.Circling.Laps);
            IReadOnlyList<StationCommittedLaunch> pins = Build(Pair(h, bias), table, h.Span).ResolvedStationLaunches;

            LadderLaunch same = Get(Build(Pair(h, bias + 5e-4), table, h.Span, pins: pins), 0);
            AssertSame(was, same, "within a millisecond");

            foreach (double moved in new[] { -0.9 * h.Tolerance, -1.0, 1.0, 0.9 * h.Tolerance })
            {
                LadderLaunch l = Get(Build(Pair(h, bias + moved), table, h.Span, pins: pins), 0);
                Assert.Equal(LadderLaunchSource.Commitment, l.Source);
                Assert.Equal(was.LaunchUT, l.LaunchUT);
                Assert.Equal(was.Circling.Laps, l.Circling.Laps);
                Assert.InRange(l.Circling.LapSeconds - (was.Circling.LapSeconds - moved / 2.0), -1e-6, 1e-6);
                Assert.InRange(Math.Abs(l.DestinationErrorSeconds), 0.0, 1e-6);
                Assert.NotEqual(was.Circling.AtUT, l.Circling.AtUT);
            }

            logLines.Clear();
            LadderLaunch letGo = Get(Build(Pair(h, bias + 1.5 * h.Tolerance), table, h.Span, pins: pins), 0);
            Assert.Equal(LadderLaunchSource.Scan, letGo.Source);
            Assert.InRange(Math.Abs(letGo.DestinationErrorSeconds), 0.0, 1e-6);
            Assert.Contains(logLines, x => x.Contains("commitment released") && x.Contains("rung=3: a strict station is out of tolerance"));

            // Under way: whatever B does.
            LadderLaunch flying = Get(Build(Pair(h, bias + 300.0), table, h.Span, pins: pins, now: was.LaunchUT + 10.0), 0);
            AssertSame(was, flying, "under way");
            AssertSame(was, Get(Build(Pair(h, bias + 300.0), table, h.Span, chainBase: At(was), now: was.LaunchUT + 10.0), 0), "under way, from the save");
            Assert.InRange(flying.DestinationErrorSeconds, 299.0, 301.0);
        }

        // The place P is trimmed away: a run under way is flown as recorded with one Warn and keeps
        // its numbers in the save; an announced one finds another place.
        [Fact]
        public void AfterATrim_TheRunUnderWayIsFlownAsRecorded_TheAnnouncedOneFindsAnotherPlace()
        {
            Hop h = Named("k3");
            double bias = h.Flight - 0.35 * h.TB;
            MissionRelaunchSchedule before = Build(Pair(h, bias), h.Table(), h.Span);
            LadderLaunch was = Get(before, 0);
            CirclingDeparture trimmed = h.Table(shiftUT: 7.0);
            double now = was.LaunchUT + 10.0;

            logLines.Clear();
            MissionRelaunchSchedule s = Build(Pair(h, bias), trimmed, h.Span, chainBase: At(was), now: now);
            LadderLaunch l = Get(s, 0);
            Assert.Equal(was.LaunchUT, l.LaunchUT);
            Assert.Equal(1, l.Rung);
            Assert.Null(l.Circling);
            Assert.False(s.TryGetLaunchTiming(0, out _));
            Build(Pair(h, bias), trimmed, h.Span, chainBase: At(was), now: now);
            Assert.Single(logLines, x => x.Contains("[WARN]") && x.Contains("cannot fly its circling orbit [at=5000.00 4x1909.22s dv=38.36") && x.Contains("(NoInstants); flown as recorded"));

            var route = new Route { Id = "r-trim", Stops = new List<RouteStop> { new RouteStop() } };
            RouteOrchestrator.RecordLadderBase(route, s, now);
            Assert.Equal(3, route.LadderBaseRung);
            Assert.True(LadderCircling.Same(was.Circling, route.LadderBaseCircling));

            LadderLaunch announced = Get(Build(Pair(h, bias), trimmed, h.Span, pins: before.ResolvedStationLaunches), 0);
            Assert.Equal(LadderLaunchSource.Commitment, announced.Source);
            Assert.Equal(was.LaunchUT, announced.LaunchUT);
            Assert.Equal(4, announced.Circling.Laps);
            Assert.Equal(was.Circling.LapSeconds, announced.Circling.LapSeconds, 6);
            Assert.InRange(announced.Circling.AtUT, 5007.0, 5007.01);

            // With no departure left at all the announced run is let go.
            LadderLaunch none = Get(Build(Pair(h, bias), null, h.Span, pins: before.ResolvedStationLaunches), 0);
            Assert.Equal(LadderLaunchSource.Scan, none.Source);
        }

        // ---------------- the save ----------------

        [Fact]
        public void TheSave_KeepsBothLaunchesCircling_AndAnOlderOneHasNone()
        {
            var route = new Route { Id = "r-codec", Stops = new List<RouteStop> { new RouteStop() } };
            route.LadderBaseCycle = 4; route.LadderBaseUT = 1000.5; route.LadderBaseRung = 3;
            route.LadderBaseCircling = new LadderCircling(5000.123456789, 7, 1943.987654321, 12.25);
            route.LadderNextCycle = 5; route.LadderNextUT = 30000.0; route.LadderNextRung = 3;
            route.LadderNextCircling = new LadderCircling(5001.5, 1, 2100.0, 0.0);
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            Assert.Equal(new[] { "base", "next" }, node.GetNodes("CIRCLE").Select(n => n.GetValue("of")));
            ConfigNode saved = node.GetNodes("CIRCLE")[0];
            Assert.Equal("5000.123456789", saved.GetValue("at"));
            Assert.Equal("7", saved.GetValue("laps"));
            Assert.Equal("1943.987654321", saved.GetValue("lap"));
            Assert.Equal("12.25", saved.GetValue("dv"));

            Route back = RouteCodec.DeserializeFrom(node);
            Assert.True(back.HasLadderBase && back.HasLadderNext);
            Assert.True(LadderCircling.Same(route.LadderBaseCircling, back.LadderBaseCircling));
            Assert.True(LadderCircling.Same(route.LadderNextCircling, back.LadderNextCircling));
            Assert.Equal(12.25, back.LadderBaseCircling.DeltaV);

            var clone = new Route();
            clone.CopyLadderBaseFrom(back);
            Assert.Same(back.LadderBaseCircling, clone.LadderBaseCircling);
            Assert.Same(back.LadderNextCircling, clone.LadderNextCircling);
            clone.ClearLadderBase();
            Assert.Null(clone.LadderBaseCircling);
            Assert.Null(clone.LadderNextCircling);

            // Half-written: the announced launch alone is dropped, with a Warn.
            node.GetNodes("CIRCLE")[1].SetValue("laps", "0");
            back = RouteCodec.DeserializeFrom(node);
            Assert.True(back.HasLadderBase);
            Assert.False(back.HasLadderNext);
            Assert.Contains(logLines, x => x.Contains("[WARN]") && x.Contains("Route ladder circling not read: of=next"));
            // A route on the other rungs writes and reads none.
            back.LadderBaseRung = 1;
            back.LadderBaseCircling = null;
            var plain = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(back, plain);
            Assert.Empty(plain.GetNodes("CIRCLE"));
            Assert.Null(RouteCodec.DeserializeFrom(plain).LadderBaseCircling);
        }

        // ---------------- waits after the first dock ----------------

        // A to B and back, or on to C: the waits at B are solved for the dock circling gives, and every
        // station of the run is met.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ARunThatFliesOn_WaitsAtBForItsNextStation(bool onToC)
        {
            Hop h = Named("k3");
            double dockB = BurnUT + h.Flight, stayEnd = dockB + 10.0 + 6.4 * h.TB, dockNext = stayEnd + 3000.0;
            double span = dockNext + 100.0, tNext = onToC ? 3700.0 : h.TA, tolerance = tNext * 3.0 / 360.0;
            var stay = new StationLadderStay
            {
                StationPid = 200u, StartUT = dockB + 10.0, EndUT = stayEnd, LapSeconds = h.TB, SpanSeconds = span,
            };
            int circled = 0, waited = 0;
            for (double phase = 0.0; phase < 1.0; phase += 0.17)
            for (double biasNext = -0.4 * tNext; biasNext < 0.5 * tNext; biasNext += 0.23 * tNext)
            {
                List<PhaseConstraint> stations = Pair(h, h.Flight - phase * h.TB);
                stations.Add(Station(onToC ? StationRole.Next : StationRole.Return, tNext, dockNext, biasNext, tolerance, onToC ? 300u : 100u));
                MissionRelaunchSchedule s = Build(stations, h.Table(), span, stay: stay);
                for (long c = 0; c < 4; c++)
                {
                    LadderLaunch l = Get(s, c);
                    string where = $"phase {phase} next {biasNext} cycle {c}: rung {l.Rung} [{l.Circling}] [{StationLadder.FormatWaits(l.Later)}]";
                    Assert.True(l.Rung == 1 || l.Rung == 3, where);
                    circled += l.Circling != null ? 1 : 0;
                    waited += l.Later != null ? 1 : 0;
                    double atB = l.LaunchUT + s.LadderEventShiftSeconds(l, dockB);
                    Assert.True(Math.Abs(Wrap(atB + h.Flight - phase * h.TB, h.TB)) <= (l.Rung == 3 ? 1e-4 : h.Tolerance), where);
                    double atNext = l.LaunchUT + s.LadderExtraSeconds(c) + biasNext;
                    Assert.True(Math.Abs(Wrap(atNext, tNext)) <= tolerance + 1e-6, where);
                    Assert.Equal(Wrap(atNext, tNext), onToC ? l.NextErrorSeconds : l.ReturnErrorSeconds, 4);
                    if (c > 0)
                        Assert.True(l.LaunchUT >= Get(s, c - 1).LaunchUT + span + s.LadderExtraSeconds(c - 1) - 1e-6, where);
                }
            }
            Assert.True(circled > 20 && waited > 20, circled + " circled, " + waited + " waited");
        }

        // ---------------- circling on the way on ----------------

        // k3 there, the same hop back: the leg after the docked wait has a departure burn of its own.
        private sealed class RoundTrip
        {
            public readonly Hop Out = Named("k3"), Home = Named("k4");
            public readonly double DockB, StayEnd, BurnBack, DockA, Span;
            public readonly StationLadderStay Stay;
            public readonly CirclingDeparture TableBack;

            public RoundTrip()
            {
                DockB = BurnUT + Out.Flight;
                StayEnd = DockB + 10.0 + 6.4 * Out.TB;
                BurnBack = StayEnd + 500.0;
                DockA = BurnBack + Home.Flight;
                Span = DockA + 100.0;
                Stay = new StationLadderStay
                {
                    StationPid = 200u, StartUT = DockB + 10.0, EndUT = StayEnd, LapSeconds = Out.TB, SpanSeconds = Span,
                };
                TableBack = D.FromInstants(
                    D.Burn(StationMeetingPointTests.Kerbin, Home.Radius, Home.StationSpeed, Home.TransferSpeed, BurnBack),
                    StationMeetingPointTests.Kerbin, StationLadderDirectCoastTests.Kerbin(), Home.TA, Span, out CirclingRefusal why);
                Assert.True(TableBack != null, why.ToString());
            }

            // Phase: how far B is on at the start, in laps; biasA: how late the ship is at A as recorded.
            public MissionRelaunchSchedule At(double phase, double biasA, bool circlesBack = true, StationLadderBase chain = default,
                IReadOnlyList<StationCommittedLaunch> pins = null, double now = double.NaN, bool circlesOut = true, bool timesHome = true, bool stays = true)
            {
                List<PhaseConstraint> stations = Pair(Out, Out.Flight - phase * Out.TB);
                if (timesHome)
                    stations.Add(Station(StationRole.Return, Out.TA, DockA, biasA, Out.TA * 3.0 / 360.0, 100u));
                return Build(stations, circlesOut ? Out.Table() : null, Span, chainBase: chain, pins: pins, now: now, stay: stays ? Stay : default,
                    tableBack: circlesBack ? TableBack : null);
            }
        }

        // The leg home fills what whole docked laps leave: every run meets both stations, home exactly
        // where it circled, never later than by docked laps alone, and mostly many laps sooner.
        [Fact]
        public void TheWayBack_Circles_WhereDockedLapsAloneTakeLonger()
        {
            var trip = new RoundTrip();
            int back = 0;
            double with = 0.0, without = 0.0;
            for (double phase = 0.0; phase < 1.0; phase += 0.17)
            for (double biasA = -0.4 * trip.Out.TA; biasA < 0.5 * trip.Out.TA; biasA += 0.23 * trip.Out.TA)
            {
                MissionRelaunchSchedule s = trip.At(phase, biasA), plain = trip.At(phase, biasA, circlesBack: false);
                LadderLaunch first = Get(s, 0), alone = Get(plain, 0);
                Assert.True(first.LaunchUT + s.LadderExtraSeconds(0) <= alone.LaunchUT + plain.LadderExtraSeconds(0) + 1e-6, "later at " + phase + " " + biasA);
                with += s.LadderExtraSeconds(0);
                without += plain.LadderExtraSeconds(0);
                for (long c = 0; c < 4; c++)
                {
                    LadderLaunch l = Get(s, c);
                    string where = $"phase {phase} home {biasA} cycle {c}: rung {l.Rung} [{l.Circling}] [{StationLadder.FormatWaits(l.Later)}] back [{l.CirclingBack}]";
                    double atHome = l.LaunchUT + s.LadderExtraSeconds(c) + biasA;
                    Assert.True(Math.Abs(Wrap(atHome, trip.Out.TA)) <= (l.CirclingBack != null ? 1e-3 : trip.Out.TA * 3.0 / 360.0 + 1e-6), where);
                    Assert.Equal(Wrap(atHome, trip.Out.TA), l.ReturnErrorSeconds, 4);
                    if (c > 0)
                        Assert.True(l.LaunchUT >= Get(s, c - 1).LaunchUT + trip.Span + s.LadderExtraSeconds(c - 1) - 1e-6, where);
                    if (l.CirclingBack == null)
                        continue;
                    back++;
                    Assert.InRange(l.CirclingBack.AtUT, trip.StayEnd, trip.DockA);
                    Assert.InRange(l.CirclingBack.DeltaV, 0.0, 0.02 * trip.Home.StationSpeed);
                    Assert.True(s.LaunchRetimesCoast(c) && s.TryGetLaunchTiming(c, out var timing) && timing.Inserts.Last().Circling
                        && timing.Inserts.Last().Seconds == l.CirclingBack.Seconds, where);
                    // The seconds count for what lies past P, not before it.
                    Assert.Equal(l.CirclingBack.Seconds,
                        s.LadderEventShiftSeconds(l, trip.DockA) - s.LadderEventShiftSeconds(l, trip.StayEnd), 6);
                }
            }
            Assert.True(back > 20, back + " circled back");
            Assert.True(with < 0.5 * without, with + " against " + without);
        }

        // Docked for less than a lap and with no coast home, the ship can still circle on the way
        // home: every run meets both stations and leaves within a few laps, never days later.
        [Fact]
        public void AShortStop_CirclesHome_AndNeverWaitsForTheRecordedLineUp()
        {
            var trip = new RoundTrip();
            for (double phase = 0.05; phase < 1.0; phase += 0.3)
            for (double biasA = -0.4 * trip.Out.TA; biasA < 0.5 * trip.Out.TA; biasA += 0.23 * trip.Out.TA)
            {
                MissionRelaunchSchedule s = trip.At(phase, biasA, stays: false);
                for (long c = 0; c < 4; c++)
                {
                    LadderLaunch l = Get(s, c);
                    string where = $"phase {phase} home {biasA} cycle {c}: rung {l.Rung} [{l.Circling}] back [{l.CirclingBack}] due {l.DueUT} launch {l.LaunchUT}";
                    Assert.True(l.LaunchUT - l.DueUT <= 4.0 * trip.Out.TA, where);
                    Assert.True(Math.Abs(l.ReturnErrorSeconds) <= trip.Out.TA * 3.0 / 360.0 + 1e-6, where);
                    Assert.True(Math.Abs(l.DestinationErrorSeconds) <= trip.Out.Tolerance + 1e-6, where);
                }
            }
        }

        // With nowhere at all to wait on the way home the ship still circles to meet the destination,
        // and the way home is flown as recorded.
        [Fact]
        public void NowhereToWaitOnTheWayHome_TheWayOutStillCircles()
        {
            var trip = new RoundTrip();
            int circled = 0;
            for (double phase = 0.05; phase < 1.0; phase += 0.3)
            for (long c = 0; c < 4; c++)
            {
                MissionRelaunchSchedule s = trip.At(phase, 0.3 * trip.Out.TA, circlesBack: false, stays: false);
                LadderLaunch l = Get(s, c);
                Assert.True(l.LaunchUT - l.DueUT <= 4.0 * trip.Out.TA, $"phase {phase} cycle {c}: due {l.DueUT} launch {l.LaunchUT}");
                Assert.True(Math.Abs(l.DestinationErrorSeconds) <= trip.Out.Tolerance + 1e-6);
                Assert.True(double.IsNaN(l.ReturnErrorSeconds) && l.CirclingBack == null);
                circled += l.Circling != null ? 1 : 0;
            }
            Assert.True(circled > 8, circled + " circled");
        }

        // Also after a launch the rungs without circling pick.
        [Fact]
        public void TheWayBack_Circles_AfterALaunchThatDoesNot()
        {
            var trip = new RoundTrip();
            LadderLaunch l = Get(trip.At(0.0, 0.3 * trip.Out.TA, circlesOut: false), 0);
            Assert.True(l.Circling == null && l.CirclingBack != null, l.Rung + " [" + l.CirclingBack + "]");
            Assert.InRange(Math.Abs(l.ReturnErrorSeconds), 0.0, 1e-3);
        }

        // Ticked, saved, loaded and rebuilt every 1700 s: the runs are those of one long tick, and one
        // under way keeps its way home whatever A does.
        [Fact]
        public void TheWayBack_ComesBackFromTheSave_AndAnAnnouncedRunFollowsA()
        {
            var trip = new RoundTrip();
            double biasA = 0.3 * trip.Out.TA;
            MissionRelaunchSchedule whole = trip.At(0.35, biasA);
            var route = new Route { Id = "r-circle", Stops = new List<RouteStop> { new RouteStop() } };
            int circled = 0;
            for (double now = 1.0; now < Get(whole, 4).LaunchUT; now += 1700.0)
            {
                MissionRelaunchSchedule s = trip.At(0.35, biasA, chain: RouteLadderChain.StoredBase(route), pins: NextOf(route), now: now);
                RouteOrchestrator.RecordLadderBase(route, s, now);
                var node = new ConfigNode("ROUTE");
                RouteCodec.SerializeInto(route, node);
                route = RouteCodec.DeserializeFrom(node);
                route.LastObservedLoopCycleIndex = route.HasLadderBase ? route.LadderBaseCycle : -1;
                if (!whole.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch flown))
                    continue;
                LadderLaunch again = Get(s, flown.Cycle);
                AssertSame(flown, again, "under way at " + now);
                Assert.True(LadderCircling.Same(flown.CirclingBack, again.CirclingBack) && again.CirclingBack?.Orbit.bodyName == flown.CirclingBack?.Orbit.bodyName);
                circled += flown.CirclingBack != null ? 1 : 0;
            }
            Assert.True(circled > 0);

            LadderLaunch was = Get(whole, 0);
            Assert.NotNull(was.CirclingBack);
            IReadOnlyList<StationCommittedLaunch> pins = whole.ResolvedStationLaunches;
            LadderLaunch followed = Get(trip.At(0.35, biasA + 5.0, pins: pins), 0);
            Assert.Equal(LadderLaunchSource.Commitment, followed.Source);
            Assert.Equal(was.CirclingBack.Laps, followed.CirclingBack.Laps);
            Assert.InRange(followed.CirclingBack.LapSeconds - (was.CirclingBack.LapSeconds - 5.0 / was.CirclingBack.Laps), -1e-6, 1e-6);
            Assert.InRange(Math.Abs(followed.ReturnErrorSeconds), 0.0, 1e-6);
            LadderLaunch flying = Get(trip.At(0.35, biasA + 300.0, pins: pins, now: was.LaunchUT + 10.0), 0);
            Assert.True(LadderCircling.Same(was.CirclingBack, flying.CirclingBack));

            // The dock at A is not timed at one build: a run under way and an announced one keep their laps.
            foreach (MissionRelaunchSchedule untimed in new[]
            {
                trip.At(0.35, biasA, chain: At(was), now: was.LaunchUT + 10.0, timesHome: false),
                trip.At(0.35, biasA, pins: pins, now: was.LaunchUT - 10.0, timesHome: false),
            })
            {
                Assert.True(LadderCircling.Same(was.CirclingBack, Get(untimed, 0).CirclingBack));
                Assert.Equal(whole.LadderExtraSeconds(0), untimed.LadderExtraSeconds(0), 6);
            }

            // No departure left on the way home: a run under way is flown as recorded there, one Warn,
            // and the route keeps its numbers.
            logLines.Clear();
            MissionRelaunchSchedule without = trip.At(0.35, biasA, circlesBack: false, chain: At(was), now: was.LaunchUT + 10.0);
            LadderLaunch gone = Get(without, 0);
            Assert.Null(gone.CirclingBack);
            Assert.Equal(was.LaunchUT, gone.LaunchUT);
            Assert.Contains(logLines, x => x.Contains("[WARN]") && x.Contains("cannot fly the circling orbit of its way on"));
            route = new Route { Id = "r-gone", Stops = new List<RouteStop> { new RouteStop() } };
            RouteOrchestrator.RecordLadderBase(route, without, was.LaunchUT + 10.0);
            Assert.True(StationLadder.SameWaits(was.Later, route.LadderBaseWaits));
        }

        // No wait at B meets the way back (one lap of B is one of A, and the way back is off): the
        // ladder decides as it does without circling.
        [Fact]
        public void WhenNoLaterWaitFits_TheRungsWithoutCirclingDecide()
        {
            Hop h = Named("k3");
            h.TB = h.TA;
            double dockB = BurnUT + h.Flight, stayEnd = dockB + 10.0 + 6.4 * h.TB, dockNext = stayEnd + 3000.0, span = dockNext + 100.0;
            var stay = new StationLadderStay
            {
                StationPid = 200u, StartUT = dockB + 10.0, EndUT = stayEnd, LapSeconds = h.TB, SpanSeconds = span,
            };
            List<PhaseConstraint> stations = Pair(h, -400.0);
            stations.Add(Station(StationRole.Return, h.TA, dockNext, 700.0, h.TA * 3.0 / 360.0, 100u));
            LadderLaunch with = Get(Build(stations, h.Table(), span, stay: stay), 0);
            LadderLaunch without = Get(Build(stations, null, span, stay: stay), 0);
            AssertSame(without, with, "fallback");
            Assert.Equal(4, with.Rung);
            Assert.Contains(logLines, x => x.Contains("no circling launch (later waits missed on 4 passes") && x.Contains("the rungs without circling decide"));
        }

        // ---------------- the cost of a pick ----------------

        [Fact]
        public void APick_TriesAFewOrbits()
        {
            long worst = 0;
            foreach (string name in new[] { "k1", "k2", "k3", "k4", "k5", "k9", "s1", "j1" })
            {
                Hop h = Named(name);
                CirclingDeparture table = h.Table();
                for (double phase = 0.0; phase < 1.0; phase += 0.09)
                {
                    MissionRelaunchSchedule s = Build(Pair(h, h.Flight - phase * h.TB), table, h.Span);
                    Get(s, 30);
                    worst = Math.Max(worst, s.LadderProbeCount / s.LadderResolvedCount);
                }
            }
            Assert.InRange(worst, 1, 200);
        }
    }
}
