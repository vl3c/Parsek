using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights from a station down to a base on the ground of the same body, with no station after it
    /// (docs/dev/route-and-loop-rules.md sections 3 and 5; todo MUN-STATION-TO-GROUND-BASE-FEW-LAUNCHES): each launch leaves
    /// when the station passes over the recorded ground, about once a lap. On made-up flights, played through the product
    /// as a loop and as a route and measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class StationToGroundTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public StationToGroundTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Play(bool route, params Stop[] stops)
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private static SameStationLaunch GridOf(LoopFlight f) => f.Unit.RelaunchSchedule?.LadderGrid as SameStationLaunch;

        private string Why() => string.Join("\n", log.Where(l => l.Contains("Launch plan:") || l.Contains("is not timed from its station")));

        private static double Played(LoopFlight f)
            => f.Unit.RelaunchSchedule.TryGetLaunchTiming(LaunchTable.First(f.Unit, 1)[0].Cycle, out LaunchTimingEntry timing)
                ? timing.EffectiveSpanSeconds : f.Unit.SpanEndUT - f.Unit.SpanStartUT;

        private static void AssertInPlace(AuditResult audit, int launches)
        {
            Assert.Equal(launches, audit.Launches.Count);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Landing, LoopEventKind.Dock, LoopEventKind.Liftoff })
                Assert.True(audit.Worst(kind) < 1.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
            Assert.All(audit.Launches, l => Assert.True(l.Missing.Count == 0 && l.Unplaced.Count == 0 && !l.OutOfOrder, audit.Table()));
        }

        // catches: a loop or route that waits until the laps of the station fit whole turns of the ground (418 days at the
        // Mun); one that leaves the station or comes down on the base beside its place; one whose ship on the base jumps where
        // the docked time is left out; and one that plays all of that time.
        [Theory]
        [InlineData("Mun", 20.0, false)]
        [InlineData("Mun", 20.0, true)]
        [InlineData("Mun", 200.0, false)]
        [InlineData("Minmus", 20.0, false)]
        [InlineData("Minmus", 20.0, true)]
        [InlineData("Duna", 100.0, false)]
        [InlineData("Duna", 100.0, true)]
        [InlineData("Kerbin", 150.0, false)]
        [InlineData("Kerbin", 150.0, true)]
        [InlineData("Ike", 30.0, true)]
        public void ALaunchComes_WithinOneLapOfTheLastRunsEnd(string body, double km, bool route)
        {
            LoopFlight f = Play(route, Stop.Station("A", body, km * 1e3), Stop.AtBase("Base", body, 0.0, 20.0));
            Assert.True(GridOf(f) != null, Why());
            Assert.Contains(log, l => l.Contains("method=station-to-ground"));
            double lap = GridOf(f).PeriodSeconds, played = Played(f);
            AssertInPlace(RuleAudit.Run(f, 5), 5);
            // 600 s docked at the base: a loop plays ten of them, a route ends with that dock.
            Assert.InRange(f.Unit.SpanEndUT - f.Unit.SpanStartUT - played, route ? 0.0 : 580.0, route ? 0.0 : 600.0);
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 10);
            for (int i = 1; i < at.Count; i++)
                Assert.InRange(at[i].UT - at[i - 1].UT, played - 1.0, played + lap + 1.0);
        }

        // catches: a second stop on the ground, or the orbit on the way to it, off its place once the docked time of the
        // first one was left out.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoBasesOneAfterTheOther_AreBothMet(bool route)
        {
            LoopFlight f = Play(route, Stop.Station("A", "Mun", 20e3), Stop.Orbit("Mun", 60e3, 2.3), Stop.AtBase("Base", "Mun", 0.0, 20.0),
                Stop.Orbit("Mun", 60e3, 1.3), Stop.AtBase("Other", "Mun", 0.0, 120.0));
            Assert.True(GridOf(f) != null, Why());
            // Of the 600 s at each base a loop leaves out what the ship stands before its end; a route ends with that dock.
            Assert.InRange(f.Unit.SpanEndUT - f.Unit.SpanStartUT - Played(f), route ? 0.0 : 580.0, route ? 0.0 : 600.0);
            AssertInPlace(RuleAudit.Run(f, 5), 5);
        }

        // catches: a launch from a tilted or stretched station that leaves beside it, or one so rare that waiting for the
        // recorded places was better.
        [Theory]
        [InlineData(10.0, 0.0, false)]
        [InlineData(10.0, 0.0, true)]
        [InlineData(1.0, 0.0, false)]
        [InlineData(double.NaN, 0.004, true)]
        [InlineData(double.NaN, 0.2, false)]
        public void ATiltedOrStretchedStation_IsLeftWhereItIs(double inc, double ecc, bool route)
        {
            LoopFlight f = Play(route, Stop.Station("A", "Mun", 20e3 + ecc * 220e3, inc, ecc), Stop.AtBase("Base", "Mun"));
            Assert.True(GridOf(f) != null, Why());
            AuditResult audit = RuleAudit.Run(f, 4);
            Assert.True(audit.Launches.Count == 4 && audit.Worst(LoopEventKind.Undock) < 1500.0 && audit.Worst(LoopEventKind.Landing) < 1.0
                && audit.Worst(LoopEventKind.Dock) < 1.0 && audit.WorstJump < 1500.0, audit.Table());
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 8);
            double mean = (at[7].UT - at[0].UT) / 7.0;
            Assert.True(mean < 10.0 * world.Bodies.RotationPeriod("Mun"), "a launch every " + mean.ToString("F0", CultureInfo.InvariantCulture) + " s");
        }

        // catches: two or three ships at once, none of them with its docked time left out, from a stay at the base that makes the
        // recording longer than the time between two launches (V, 2026-12-25: one ship at a time near one planet).
        [Theory]
        [InlineData("Mun", 20.0, 3600.0, false)]
        [InlineData("Mun", 20.0, 21600.0, false)]
        [InlineData("Mun", 20.0, 21600.0, true)]
        [InlineData("Minmus", 20.0, 3600.0, false)]
        [InlineData("Duna", 100.0, 3600.0, false)]
        [InlineData("Kerbin", 150.0, 3600.0, false)]
        [InlineData("Moho", 40.0, 3600.0, false)]
        public void ALongStayAtTheBase_StillFliesOneShipAtATime(string body, double km, double stay, bool route)
        {
            LoopFlight f = Play(route, Stop.Station("A", body, km * 1e3), Stop.AtBase("Base", body, 0.0, 20.0, stay));
            Assert.True(GridOf(f) != null, Why());
            Assert.False(GhostPlaybackLogic.UnitMemberOverlaps(f.Unit));
            AssertInPlace(RuleAudit.Run(f, 4), 4);
            List<LaunchTable.Launch> at = LaunchTable.First(f.Unit, 6);
            var probe = new ReplayProbe(f);
            for (int i = 1; i < at.Count; i++)
            {
                Assert.InRange(at[i].UT - at[i - 1].UT, Played(f) - 1.0, Played(f) + GridOf(f).PeriodSeconds + 1.0);
                for (double part = 0.05; part < 1.0; part += 0.1)
                {
                    int ships = ShipsAt(probe, at[i - 1].UT + part * (at[i].UT - at[i - 1].UT));
                    Assert.True(ships <= 1, ships + " ships, " + part.ToString("F2", CultureInfo.InvariantCulture) + " of the way to launch " + i);
                }
            }
        }

        private static int ShipsAt(ReplayProbe probe, double ut)
            => probe.Flight(ut).Count(g => g.Placed);

        private static Vector3d PlaceAt(LoopFlight f, double now)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(now));
            List<ProbeGhost> shown = new ReplayProbe(f).Flight(now).Where(g => g.Placed).ToList();
            f.SetUnit(built);
            Assert.True(shown.Count == 1, shown.Count + " ships");
            return shown[0].Pos;
        }

        // catches: a ship under way that jumps or is gone when the player has pushed the station it left, so that the loop is
        // built again with other launches, or with another timing.
        [Theory]
        [InlineData("Mun", 20.0, 0.0, 10.0)]
        [InlineData("Mun", 20.0, 0.0, 1000.0)]
        [InlineData("Moho", 40.0, 0.0, 300.0)]
        [InlineData("Kerbin", 300.0, 0.1, 10.0)]
        [InlineData("Kerbin", 300.0, 0.1, 60.0)]
        [InlineData("Kerbin", 300.0, 0.1, 300.0)]
        [InlineData("Kerbin", 300.0, 0.1, 1000.0)]
        [InlineData("Kerbin", 300.0, 0.1, -300.0)]
        [InlineData("Kerbin", 300.0, 0.1, -1000.0)]
        public void AShipUnderWay_FliesOnWhenItsStationWasPushed(string body, double km, double ecc, double seconds)
        {
            LoopFlight f = Play(false, Stop.Station("A", body, km * 1e3, 0.0, ecc), Stop.AtBase("Base", body));
            // A station that passes about as seldom either way may take either timing, and change it.
            Assert.True(ecc > 0.05 || GridOf(f) != null, Why());
            LaunchTable.Launch third = LaunchTable.First(f.Unit, 3)[2];
            foreach (double part in new[] { 0.4, 0.9 })
            {
                double now = third.UT + part * Played(f);
                Vector3d was = PlaceAt(f, now);
                if (part < 0.5)
                    world.PushStationsAlong(seconds);
                world.ClockUT = now;
                f.BuildAgain(now);
                Assert.True(f.Refusal == null, f.Refusal);
                double moved = (PlaceAt(f, now) - was).magnitude;
                Assert.True(moved < 5.0, "moved by " + moved.ToString("F0", CultureInfo.InvariantCulture) + " m at " + part.ToString("F1", CultureInfo.InvariantCulture));
            }
        }

        // catches: a loop that stops, or changes its launches, when the player moves or loses the station it left.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALoopWhoseStationIsMovedOrGone_GoesOn(bool moved)
        {
            LoopFlight f = Play(false, Stop.Station("A", "Mun", 20e3), Stop.AtBase("Base", "Mun", 0.0, 20.0));
            uint pid = world.StationPids.Single(p => !world.StationOnSurface(p));
            List<double> was = LaunchTable.First(f.Unit, 6).Select(x => x.UT).ToList();
            Move(pid, moved);
            double now = was[1] + 100.0;
            world.ClockUT = now;
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            List<double> then = LaunchTable.First(f.Unit, 4, now).Select(x => x.UT).ToList();
            Assert.True(then.Zip(was.Skip(2), (a, b) => Math.Abs(a - b)).Max() < 0.1, string.Join(" ", was) + "\n" + string.Join(" ", then));
        }

        // catches: a route that goes on from a station that is not there.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARouteWhoseStationIsMovedOrGone_Holds(bool moved)
        {
            LoopFlight f = Play(true, Stop.Station("A", "Mun", 20e3), Stop.AtBase("Base", "Mun", 0.0, 20.0));
            uint pid = world.StationPids.Single(p => !world.StationOnSurface(p));
            Assert.False(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            OrbitSegment there = world.StationOrbit(pid);
            Move(pid, moved);
            Build(f);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            world.RemoveStation(pid);
            world.AddStation(pid, null, "back", there);
            Build(f);
            Assert.False(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
        }

        private void Build(LoopFlight f)
            => MissionLoopUnitBuilder.Build(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);

        private void Move(uint pid, bool moved)
        {
            OrbitSegment higher = world.StationOrbit(pid);
            world.RemoveStation(pid);
            higher.semiMajorAxis += 5e4;
            if (moved)
                world.AddStation(pid, null, "moved", higher);
        }

        // catches: a dock or an undock timed as if the docked time that is left out had been played.
        [Fact]
        public void TheDockAtTheBase_ComesAtItsRecordedTimeAfterTheLaunch_AndTheUndockSooner()
        {
            LoopFlight f = Play(false, Stop.Station("A", "Mun", 20e3), Stop.AtBase("Base", "Mun", 0.0, 20.0));
            MissionTripStop stop = Assert.Single(f.Trip().Stops);
            LaunchTable.Launch launch = LaunchTable.First(f.Unit, 3)[2];
            Assert.True(f.Unit.Launches.TryGetEventUT(launch.Cycle, stop.DockUT, out double dock));
            Assert.True(f.Unit.Launches.TryGetEventUT(launch.Cycle, stop.UndockUT, out double undock));
            Assert.Equal(launch.UT + stop.DockUT - f.Unit.SpanStartUT, dock, 3);
            Assert.InRange(undock - dock, 1.0, 20.0);
        }

        // catches: a start that keeps its place over the ground, or a flight that goes on to a station, taken all the same.
        [Theory]
        [InlineData("synchronous")]
        [InlineData("on-to-a-station")]
        [InlineData("back")]
        public void AFlightItIsNotFor_KeepsItsTiming(string shape)
        {
            Stop at = Stop.Station("A", "Kerbin", shape == "synchronous" ? 2863.334e3 : 150e3), ground = shape == "synchronous" ? Stop.AtBase("Base", "Kerbin") : Stop.AtBase("Base", "Kerbin", 0.0, 60.0);
            LoopFlight f = Play(false, shape == "synchronous" ? new[] { at, ground }
                : new[] { at, ground, shape == "back" ? Stop.Again("A") : Stop.Station("B", "Kerbin", 300e3) });
            Assert.DoesNotContain(log, l => l.Contains("method=station-to-ground"));
        }
    }
}
