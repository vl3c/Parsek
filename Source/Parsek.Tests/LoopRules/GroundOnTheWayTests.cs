using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Loops and supply routes that dock with stations of a planet and come down on it between two of those docks (rules
    /// file sections 3 to 5; todo LOOP-STATIONS-GROUND-STATION): the ship waits docked for the next station, in its last orbit for
    /// the landing place, and on the ground for the station it goes up to.</summary>
    [Collection("Sequential")]
    public class GroundOnTheWayTests : IDisposable
    {
        private const double Day = 21549.4;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public GroundOnTheWayTests()
        {
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static Stop Pad => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop K => Stop.Station("K", "Kerbin", 200e3);
        private static Stop L => Stop.Station("L", "Kerbin", 350e3);
        private static Stop C => Stop.Station("C", "Kerbin", 600e3);
        private static Stop G => Stop.Ground("Kerbin", 0.0, 60.0);

        private static readonly Dictionary<string, Func<Stop[]>> Flights = new Dictionary<string, Func<Stop[]>>
        {
            ["K, L, ground, C"] = () => new[] { K, L, G, C },
            ["K, L, ground, K"] = () => new[] { K, L, G, Stop.Again("K") },
            ["K, L, ground, L"] = () => new[] { K, L, G, Stop.Again("L") },
            ["K, L, base, L"] = () => new[] { K, L, Stop.AtBase("G", "Kerbin", 0.0, 60.0), Stop.Again("L") },
            ["K, L, base, C"] = () => new[] { K, L, Stop.AtBase("G", "Kerbin", 0.0, 60.0), C },
            ["K, ground, L, C"] = () => new[] { K, G, L, C },
            ["pad, K, ground, L"] = () => new[] { Pad, K, G, L },
            ["pad, K, L, ground, C"] = () => new[] { Pad, K, L, G, C },
            ["pad, K, L, ground, L"] = () => new[] { Pad, K, L, G, Stop.Again("L") },
            ["Mun, K, L, ground, L"] = () => new[]
                { Stop.Station("K", "Mun", 100e3), Stop.Station("L", "Mun", 170e3), Stop.Ground("Mun", 0.0, 60.0), Stop.Again("L") },
            ["pad, K, ground, L, ground"] = () => new[] { Pad, K, G, L, Pad },
            ["K, L, ground, C, ground"] = () => new[] { K, L, G, C, Pad },
            ["K, L, ground, C, orbit"] = () => new[] { K, L, G, C, Stop.Orbit("Kerbin", 100e3, 2) },
            ["tilted, K, L, ground, C"] = () => new[]
                { Stop.Station("K", "Kerbin", 200e3, 3.0), Stop.Station("L", "Kerbin", 350e3, 3.0), G, Stop.Station("C", "Kerbin", 600e3, 3.0) },
            ["pad, K, L"] = () => new[] { Pad, K, L },
            ["pad, K, L, C"] = () => new[] { Pad, K, L, C },
            ["pad, K, L, K"] = () => new[] { Pad, K, L, Stop.Again("K") },
            ["pad, K, L, K, ground"] = () => new[] { Pad, K, L, Stop.Again("K"), G },
            ["stretched, K, L, ground, C"] = () => new[]
                { Stop.Station("K", "Kerbin", 200e3, 0.0, 0.02), Stop.Station("L", "Kerbin", 350e3, 0.0, 0.02), G, Stop.Station("C", "Kerbin", 600e3, 0.0, 0.02) },
        };

        // A run ends at its last dock with a station it was at, so as a route those two never come down.
        public static IEnumerable<object[]> LoopsAndRoutes => Flights.Keys.SelectMany(k => new[] { new object[] { k, false }, new object[] { k, true } })
            .Where(x => !(x[1].Equals(true) && (((string)x[0]).EndsWith("K, L, ground, L", StringComparison.Ordinal) || ((string)x[0]).EndsWith("L, K, ground", StringComparison.Ordinal))))
            .Where(x => ((string)x[0]).Contains("ground") || ((string)x[0]).Contains("base"));

        private LoopFlight Play(string flight, bool asRoute) => PlayStops(Flights[flight](), asRoute);

        private LoopFlight PlayStops(Stop[] stops, bool asRoute)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "ground-on-the-way";
            MissionLoopUnitBuilder.SuppressLogging = false;
            LoopFlight l = ForgedFlights.Play(world, f, asRoute);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static AuditResult MeetsAll(LoopFlight l, double jumpMeters)
        {
            AuditResult audit = RuleAudit.Run(l, 4);
            Assert.Equal(4, audit.Launches.Count);
            Assert.NotEmpty(audit.Of(LoopEventKind.Landing));
            Assert.True(audit.Of(LoopEventKind.Dock).Select(d => d.Event.UT).Distinct().Count() >= 2);
            Assert.All(audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Landing)), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            Assert.InRange(audit.WorstJump, 0.0, jumpMeters);
            return audit;
        }

        // catches: a flight timed to its stations and its last landing alone, which docked up to 2,370 km beside the station it
        // goes up to, and one that finds that station and comes down beside its place on the ground.
        [Theory]
        [MemberData(nameof(LoopsAndRoutes))]
        public void EveryDockAndLandingAreMet_NothingJumps_AndItLeavesOften(string flight, bool asRoute)
        {
            // From a stretched orbit, or a low one of the Mun, no coast takes up some of the ways down (todo
            // LOOP-WAY-DOWN-STEPS-BEHIND-SEVERAL-STATIONS).
            double jump = flight.StartsWith("stretched", StringComparison.Ordinal) ? 20000.0 : flight.StartsWith("Mun", StringComparison.Ordinal) ? 5000.0 : 20.0;
            AuditResult audit = MeetsAll(Play(flight, asRoute), jump);
            Assert.InRange((audit.Launches[3].LaunchUT - audit.Launches[0].LaunchUT) / 3.0, 0.0, 10.0 * Day);
            Assert.Contains(log, x => x.Contains("Launch plan:") && x.Contains("method=ground-on-the-way"));
        }

        // catches: the wait on the ground read before the landing, or beside the stay the ship climbs from: it then stood in the air
        // or went up on its own recorded minute.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ItWaitsDocked_InItsLastOrbit_AndOnTheGround(bool asRoute)
        {
            AuditResult audit = MeetsAll(Play("tilted, K, L, ground, C", asRoute), 20.0);
            foreach (WaitWhere where in new[] { WaitWhere.Docked, WaitWhere.Orbit, WaitWhere.Ground })
                Assert.True(audit.LongestWait(where) > 60.0, where + ": " + audit.LongestWait(where));
        }

        // catches: the turn of a pushed station still counted by the lap it had in the recording.
        [Theory]
        [InlineData("K, L, ground, C", false)]
        [InlineData("K, L, ground, C", true)]
        [InlineData("pad, K, L, ground, C", false)]
        public void WithItsStationsPushed_ItMeetsThemToo(string flight, bool asRoute)
        {
            LoopFlight l = Play(flight, asRoute);
            foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                world.BurnStation(pid, l.NowUT, 5.0, 0.0, 0.0);
            LoopFlight.ForgetBuilds();
            l.Rebuild();
            MeetsAll(l, 20.0);
            Assert.Contains("method=ground-on-the-way", log.Last(x => x.Contains("Launch plan:")));
        }

        // catches: where a ship is read from the orbit a station was pushed to while it flies. On its last coast to that station it
        // is aimed at the new orbit at once, like every loop (todo PUSHED-STATION-LONG-STAYS).
        [Theory]
        [InlineData("tilted, K, L, ground, C", 0.3)]
        [InlineData("tilted, K, L, ground, C", 0.7)]
        [InlineData("stretched, K, L, ground, C", 0.6)]
        public void AShipOnItsWay_StaysWhereItIs_WhenItsStationsArePushed(string flight, double part)
        {
            LoopFlight l = Play(flight, false);
            LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
            Assert.True(l.Unit.RelaunchSchedule.TryGetLaunchTiming(second.Cycle, out LaunchTimingEntry timing));
            double now = world.ClockUT = second.UT + part * timing.EffectiveSpanSeconds;
            Vector3d ShipNow()
            {
                l.BuildAgain(now);
                GhostPlaybackLogic.LoopUnit built = l.Unit;
                l.SetUnit(built.At(now));
                ProbeGhost ship = new ReplayProbe(l).Flight(now).First(g => g.Placed);
                l.SetUnit(built);
                return ship.Pos;
            }
            Vector3d was = ShipNow();
            foreach (uint pid in world.StationPids.Where(p => !world.StationOnSurface(p)).ToList())
                world.BurnStation(pid, now, 5.0, 0.0, 0.0);
            Assert.InRange((ShipNow() - was).magnitude, 0.0, 5.0);
        }

        // catches: a save made while a run waits docked, in its orbit or on the ground that forgets a wait or announces another launch.
        [Theory]
        [InlineData("K, L, ground, C", 0.2)]
        [InlineData("K, L, ground, C", 0.6)]
        [InlineData("tilted, K, L, ground, C", 0.8)]
        [InlineData("pad, K, L, ground, C", 0.5)]
        [InlineData("K, L, base, C", 0.6)]
        [InlineData("pad, K, L, C", 0.4)]
        [InlineData("pad, K, L, K", 0.7)]
        public void ASaveOnTheWay_KeepsTheRunAndTheNextOnes(string flight, double part)
        {
            LoopFlight f = Play(flight, true);
            MissionRelaunchSchedule before = f.Unit.RelaunchSchedule;
            Assert.True(before.TryGetLadderLaunch(1, out LadderLaunch run) & before.TryGetLaunchTiming(1, out LaunchTimingEntry timing));
            double now = run.LaunchUT + part * timing.EffectiveSpanSeconds;
            Assert.True(RouteOrchestrator.RecordLadderBase(f.Route, before, now));
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(f.Route, node);
            Route loaded = RouteCodec.DeserializeFrom(node);
            StationLaunchCommitment.ResetForLoad();
            Mission mission;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            try { mission = RouteBackingMission.BuildMission(loaded, now); }
            finally { RouteOrchestrator.LoopUnitBodyInfoForTesting = null; }
            MissionRelaunchSchedule after = MissionLoopUnitBuilder.Build(
                new List<Mission> { mission }, f.Trees, f.Committed, 30.0, world.Bodies).UnitsByOwner.Values.Single().RelaunchSchedule;
            foreach (long cycle in new long[] { 1, 2, 3 })
            {
                Assert.True(before.TryGetLadderLaunch(cycle, out LadderLaunch was) & after.TryGetLadderLaunch(cycle, out LadderLaunch again));
                Assert.Equal(was.LaunchUT, again.LaunchUT, 1);
                Assert.True(before.TryGetLaunchTiming(cycle, out LaunchTimingEntry timed) & after.TryGetLaunchTiming(cycle, out LaunchTimingEntry timedAgain));
                Assert.Equal(timed.EffectiveSpanSeconds, timedAgain.EffectiveSpanSeconds, 1);
                Assert.Equal(was.Meeting.Changes.Length, again.Meeting.Changes.Length);
                for (int c = 0; c < was.Meeting.Changes.Length; c++)
                {
                    Assert.Equal(was.Meeting.Changes[c].AtUT, again.Meeting.Changes[c].AtUT, 1);
                    Assert.Equal(was.Meeting.Changes[c].Seconds, again.Meeting.Changes[c].Seconds, 1);
                }
            }
        }

        // catches: the ships of a loop that ran at the update moved, dropped or made to wait in the middle of their flight.
        [Theory]
        [InlineData("K, L, ground, C", 0.4)]
        [InlineData("K, L, ground, C", 0.7)]
        [InlineData("pad, K, L, ground, C", 0.7)]
        [InlineData("pad, K, L, ground, L", 0.5)]
        [InlineData("pad, K, L", 0.5)]
        [InlineData("pad, K, L, C", 0.5)]
        [InlineData("pad, K, L, K", 0.4)]
        [InlineData("pad, K, L, K", 0.8)]
        [InlineData("pad, K, L, K, ground", 0.9)]
        public void ShipsUnderWayAtTheUpdate_FinishAsTheyStarted_AndTheNextOnesMeetAll(string flight, double updatedAt)
        {
            LoopFlight l = Play(flight, false);
            double onUT = l.Mission.LoopAnchorUT, span = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * span, onUT);
            double leftUT = GhostPlaybackLogic.NextLoopLaunchUT(before.Unit, onUT), updatedUT = leftUT + updatedAt * span;
            LoopFlight after = At(updatedUT, updatedUT);
            SortedDictionary<long, double> underWay = FirstPassLandingTests.ShipsAt(before, updatedUT);
            Assert.NotEmpty(underWay);
            int seen = 0;
            for (double ut = updatedUT + 1.0; ut < updatedUT + span; ut += span / 41.0)
            {
                SortedDictionary<long, double> was = FirstPassLandingTests.ShipsAt(before, ut), now = FirstPassLandingTests.ShipsAt(after, ut);
                foreach (long ship in underWay.Keys.Where(was.ContainsKey))
                {
                    Assert.True(now.TryGetValue(ship, out double shown), "ship " + ship + " is gone " + (ut - updatedUT) + " s after the update");
                    Assert.Equal(was[ship], shown, 0);
                    seen++;
                }
            }
            Assert.True(seen > 5, "seen: " + seen);
            // Its earlier timing reads the flight without the bodies: a reader that throws there leaves it another timing than it had.
            Assert.DoesNotContain(log, x => x.Contains("Mission trip:") && !x.Contains("problem=none"));
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(after.Unit, updatedUT) >= after.Unit.EarlierRun.UntilUT);
        }

        private static Stop[] Again(double heightB, double tiltB) => new[] { Pad, K, Stop.Station("B", "Kerbin", heightB, tiltB), Stop.Again("K") };

        // catches: a flight from the ground that waits at K for the next station at its recorded place, up to 80 days between two
        // launches (todo ROUTE-BACK-AT-ITS-FIRST-STATION-LEAVES-RARELY), or steps to its own path where it leaves a station.
        [Theory]
        [InlineData(350e3, 0.0, false, 1.3)]
        [InlineData(350e3, 0.0, true, 1.3)]
        [InlineData(600e3, 0.0, false, 1.4)]
        [InlineData(600e3, 0.0, true, 1.4)]
        [InlineData(350e3, 3.0, true, 4.0)]
        public void FromTheGroundOverTwoStationsAndBack_ItLeavesOften(double heightB, double tiltB, bool asRoute, double days)
        {
            AuditResult audit = RuleAudit.Run(PlayStops(Again(heightB, tiltB), asRoute), 6);
            Assert.Equal(3 * audit.Launches.Count, audit.Of(LoopEventKind.Dock).Count());
            Assert.All(audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Undock)), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            Assert.InRange(audit.WorstJump, 0.0, 20.0);
            Assert.InRange((audit.Launches.Last().LaunchUT - audit.Launches[0].LaunchUT) / (audit.Launches.Count - 1), 0.0, days * Day);
            Assert.Contains("method=ground-on-the-way", log.Last(x => x.Contains("Launch plan:")));
        }

        // catches: the turn at each station taken where the next one lines up with it more rarely than with its recorded place.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WithTwoStationsOnNearlyTheSameLap_ItIsTimedAsBefore(bool asRoute)
        {
            LoopFlight l = PlayStops(Again(210e3, 0.0), asRoute);
            Assert.Contains("ground-on-the-way: " + LaunchRefusals.MoreOftenAsLaunched, log.Last(x => x.Contains("Launch plan:")));
            Assert.NotNull(l.Unit.RelaunchSchedule);
        }

        // catches: a choice between the two ways that hangs on when the unit is built: the ship under way would change its path.
        [Theory]
        [InlineData(350e3, true)]
        [InlineData(210e3, true)]
        [InlineData(350e3, false)]
        [InlineData(210e3, false)]
        public void TheWayItIsTimed_IsTheSameAtEveryBuild(double heightB, bool asRoute)
        {
            LoopFlight l = PlayStops(Again(heightB, 0.0), asRoute);
            string Method() => new[] { "ground-on-the-way", "turned-ground-launch" }.Single(m => log.Last(x => x.Contains("Launch plan:")).Contains("method=" + m));
            string was = Method();
            double fromUT = l.NowUT;
            foreach (double days in new[] { 0.4, 7.3, 91.0, 800.0 })
            {
                log.Clear();
                ParsekLog.ResetRateLimitsForTesting();
                l.BuildAgain(world.ClockUT = fromUT + days * Day);
                Assert.Equal(was, Method());
            }
        }

        // It knows the ship that is in the air.
        private void BuildAsTheRouteDoes(LoopFlight l, double ut)
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            try
            {
                l.Mission = RouteBackingMission.BuildMission(l.Route, ut);
            }
            finally
            {
                RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            }
            l.BuildAgain(ut);
        }

        // catches: a station that is moved away while a ship of the route is in the air, which had the route timed another way: the
        // run ended thousands of seconds early, and a stop was paid too soon or never.
        [Theory]
        [InlineData("pad, K, L", 0.35)]
        [InlineData("pad, K, L", 0.85)]
        [InlineData("pad, K, L, C", 0.35)]
        [InlineData("pad, K, L, C", 0.85)]
        [InlineData("pad, K, ground, L", 0.35)]
        [InlineData("pad, K, ground, L", 0.85)]
        [InlineData("K, L, ground, C", 0.35)]
        [InlineData("K, L, ground, C", 0.85)]
        [InlineData("K, ground, L, C", 0.35)]
        [InlineData("K, ground, L, C", 0.85)]
        [InlineData("pad, K, L, ground, C", 0.35)]
        [InlineData("pad, K, L, ground, C", 0.85)]
        [InlineData("pad, K, L, K", 0.35)]
        [InlineData("pad, K, L, K", 0.85)]
        public void ARunInTheAir_EndsWhenItWould_WhenAStationIsMovedAway(string flight, double part)
        {
            LoopFlight l = Play(flight, true);
            LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
            double endUT = l.Unit.Launches.EndUT(second.Cycle);
            RouteOrchestrator.RecordLadderBase(l.Route, l.Unit.RelaunchSchedule, second.UT + 1.0);
            List<uint> stations = world.StationPids.OrderBy(p => p).ToList();
            uint first = stations[flight.StartsWith("pad", StringComparison.Ordinal) ? 0 : 1];
            int held = 0;
            void EndsAsItLeft(double now)
            {
                BuildAsTheRouteDoes(l, now);
                var flown = l.Unit.At(now).Launches;
                Assert.True(flown.TryGetActive(now, out long launch));
                Assert.Equal(second.UT, flown.LaunchUT(launch), 3);
                Assert.Equal(endUT, flown.EndUT(launch), 1);
            }
            double now = world.ClockUT = second.UT + part * (endUT - second.UT);
            EndsAsItLeft(now);
            foreach (uint pid in stations)
                foreach (string how in new[] { "burn", "another orbit", "gone" })
                {
                    // A route whose first station is gone is timed to none (todo GROUND-ON-THE-WAY-LEFTOVERS).
                    if (how == "gone" && pid == first)
                        continue;
                    OrbitSegment was = world.StationOrbit(pid);
                    if (how == "burn")
                        world.BurnStation(pid, now, 30.0, 0.0, 0.0);
                    else if (how == "another orbit")
                        world.PushStation(pid, 1.2);
                    else
                        world.RemoveStation(pid);
                    BuildAsTheRouteDoes(l, now);
                    // A burn can leave it in reach of the place it is met at.
                    if (RouteStationOrbitGate.TryGetHold(l.Route, out _, out _, out _))
                    {
                        held++;
                        EndsAsItLeft(now);
                    }
                    else
                        Assert.Equal("burn", how);
                    world.AddStation(pid, null, "S", was);
                    EndsAsItLeft(now);
                }
            Assert.InRange(held, 2 * stations.Count - 1, int.MaxValue);
        }

        // catches: a real dock, which pushes a station by some cm/s, that has a route timed the other way: its run in the air ended
        // thousands of seconds early, and the cargo of its second stop was delivered at once.
        [Theory]
        [InlineData(262e3, 0.04)]
        [InlineData(310e3, 0.04)]
        [InlineData(310e3, 0.3)]
        [InlineData(350e3, 0.1)]
        public void ARunInTheAir_EndsWhenItWould_WhenItsStationIsNudged(double heightL, double metersPerSecond)
        {
            LoopFlight l = PlayStops(new[] { Pad, K, Stop.Station("L", "Kerbin", heightL) }, true);
            LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
            double endUT = l.Unit.Launches.EndUT(second.Cycle);
            RouteOrchestrator.RecordLadderBase(l.Route, l.Unit.RelaunchSchedule, second.UT + 1.0);
            foreach (double part in new[] { 0.35, 0.6, 0.85 })
            {
                double now = world.ClockUT = second.UT + part * (endUT - second.UT);
                BuildAsTheRouteDoes(l, now);
                world.BurnStation(world.StationPids.First(), now, metersPerSecond, 0.0, 0.0);
                BuildAsTheRouteDoes(l, now);
                Assert.True(l.Unit.Launches.TryGetActive(now, out long launch));
                Assert.Equal(second.UT, l.Unit.Launches.LaunchUT(launch), 3);
                Assert.InRange(l.Unit.Launches.EndUT(launch) - endUT, -30.0, 30.0);
            }
        }

        // catches: a later station of such a route that is not looked at: the route went on without it, and paid.
        [Theory]
        [InlineData("pad, K, L", 1)]
        [InlineData("pad, K, L, C", 2)]
        [InlineData("pad, K, ground, L", 1)]
        [InlineData("K, L, ground, C", 1)]
        [InlineData("K, ground, L, C", 1)]
        [InlineData("pad, K, L, ground, C", 2)]
        public void ARoute_WaitsForEachOfItsStations(string flight, int laterStations)
        {
            LoopFlight l = Play(flight, true);
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, out _, out _, out _));
            for (int n = 0; n <= laterStations; n++)
                Assert.Equal(n < laterStations, StationLoopCancel.TryGetRouteBackingNextReading(l.Mission.Id, out _, n));
            string Token() => StationLockMemo.SignatureToken(StationNextLock.MemoKey(l.Mission.Id, laterStations - 1), (IStationGeometrySource)world.Bodies);
            string was = Token();
            world.BurnStation(world.StationPids.Last(), l.NowUT, 60.0, 0.0, 0.0);
            Assert.NotEqual(was, Token());
            LoopFlight.ForgetBuilds();
            l.Rebuild();
            Assert.True(RouteStationOrbitGate.TryGetHold(l.Route, out _, out _, out _));
        }

        // catches: a flight with one station and no ground on the way taken by this timing.
        [Fact]
        public void WithOneStation_ItIsTimedAsBefore()
        {
            PlayStops(new[] { Pad, K, Pad }, false);
            Assert.Contains("ground-on-the-way: " + LaunchRefusals.NoGroundOnTheWay, log.Last(x => x.Contains("Launch plan:")));
        }
    }
}
