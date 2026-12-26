using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A flight round the Sun that docks with a real station round its target and flies on to a moon there
    /// (<see cref="OrbitWaitArrivalAim.TryReadDocked"/>): the arrival is timed to the station, and the ship stays docked
    /// until the moon is where the way on leads.
    /// </summary>
    [Collection("Sequential")]
    public class StationThenItsMoonTests : IDisposable
    {
        private const int Launches = 12;
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public StationThenItsMoonTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static readonly Stop Pad = Stop.Ground("Kerbin", -0.0972, -74.5577);

        private LoopFlight Played(bool route, params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.Name = "waits docked";
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = ForgedFlights.Play(world, f, route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static OrbitWaitArrivalAim AimOf(LoopFlight l) => l.Unit.ReaimPlan.Value.MoonAim as OrbitWaitArrivalAim;

        private static readonly Dictionary<string, Stop[]> Flights = new Dictionary<string, Stop[]>
        {
            ["Ike's orbit"] = new[] { Pad, Station("Duna", 60e3), Stop.Orbit("Ike", 50e3, 2) },
            ["Ike's ground"] = new[] { Pad, Station("Duna", 60e3), Stop.Ground("Ike") },
            ["Ike's ground after a long stay"] = new[] { Pad, Station("Duna", 200e3, 30000.0), Stop.Ground("Ike") },
            ["Ike's orbit from a station"] = new[] { Stop.Station("K", "Kerbin", 200e3), Station("Duna", 60e3), Stop.Orbit("Ike", 50e3, 2) },
            ["Ike's orbit after an orbit round Duna"] = new[] { Pad, Stop.Orbit("Duna", 80e3, 3), Station("Duna", 300e3), Stop.Orbit("Ike", 50e3, 2) },
            ["Laythe's orbit"] = new[] { Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("D", "Jool", 1500e3, 0.0), Stop.Orbit("Laythe", 80e3, 2) },
            ["Tylo's ground"] = new[] { Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("D", "Jool", 1500e3, 0.0), Stop.Ground("Tylo") },
            ["a base on Ike"] = new[] { Pad, Station("Duna", 60e3), Stop.AtBase("Ike Base", "Ike") },
            ["a base on Ike from a station"] = new[] { Stop.Station("K", "Kerbin", 200e3), Station("Duna", 60e3), Stop.AtBase("Ike Base", "Ike") },
        };

        private static Stop Station(string planet, double height, double stays = 600.0) => Stop.Station("D", planet, height, waitSeconds: stays);

        [Theory]
        [InlineData("Ike's orbit", false)]
        [InlineData("Ike's ground", false)]
        [InlineData("Ike's ground after a long stay", false)]
        [InlineData("Ike's orbit from a station", false)]
        [InlineData("Ike's orbit after an orbit round Duna", false)]
        [InlineData("Laythe's orbit", false)]
        [InlineData("Tylo's ground", false)]
        [InlineData("a base on Ike", false)]
        [InlineData("a base on Ike", true)]
        [InlineData("a base on Ike from a station", true)]
        public void EveryLaunchDocksWithTheStation_AndThenMeetsItsMoon(string flight, bool route)
        {
            LoopFlight l = Played(route, Flights[flight]);
            AuditResult audit = Audit(l, Launches);
            Assert.True(AimOf(l)?.IsDocked);
            Assert.Equal(Launches, audit.Launches.Count);
            Fits(audit, l);
            for (int i = 1; i < Launches; i++)
                Assert.True(l.Unit.Launches.EndUT(i - 1) < audit.Launches[i].LaunchUT, "launch " + i + " goes before the one before is over");
        }

        // A high station comes by the moon's path once in a lap of the moon, and a tilted one cannot be left about half a lap
        // round from where it was.
        // catches: a launch that finds no moment to leave at, and flies on at once to a moon that is elsewhere.
        [Theory]
        [InlineData(1500e3, 0.0)]
        [InlineData(1500e3, 0.5)]
        [InlineData(1500e3, 1.4)]
        [InlineData(1000e3, 1.4)]
        public void FromAHighTiltedStation_EveryLaunchFindsAMomentToLeave(double height, double tilt)
        {
            LoopFlight l = Played(false, Pad, Stop.Station("D", "Duna", height, tilt), Stop.Orbit("Ike", 50e3, 2));
            OrbitWaitArrivalAim aim = AimOf(l);
            Assert.True(aim?.IsDocked);
            double lap = world.Bodies.OrbitPeriod("Ike"), longest = 0.0;
            for (double shift = 0.0; shift < lap; shift += lap / 23.0)
                for (double psi = 3.0; psi < 360.0; psi += 9.0)
                {
                    Assert.True(aim.InWindow(shift).Reaches(psi), "turned by " + psi.ToString("F0", IC) + " deg, " + shift.ToString("F0", IC) + " s later: no wait");
                    longest = Math.Max(longest, aim.WaitSeconds(shift, psi));
                }
            output.WriteLine("longest wait " + (longest / lap).ToString("F2", IC) + " of at most " + (aim.LongestWaitSeconds / lap).ToString("F2", IC) + " laps of the moon");
        }

        // catches: a ship that comes back to the station it left for the moon, its two docks there read as one long stay;
        // and one that docks some kilometres off the second time, where the station's orbit is tilted or a little oval.
        [Theory]
        [InlineData(false, 300e3, 0.0, 0.0, "Ike's orbit")]
        [InlineData(false, 300e3, 1.4, 0.0, "Ike's orbit")]
        [InlineData(true, 300e3, 1.4, 0.0, "a base on Ike")]
        [InlineData(false, 200e3, 0.0, 0.01, "a base on Ike")]
        [InlineData(false, 60e3, 1.0, 0.0, "Ike's ground")]
        public void AFlightThatComesBackToTheSameStation_MeetsItTwice(
            bool route, double height, double tilt, double stretch, string between)
        {
            LoopFlight l = Played(route, Pad, Stop.Station("D", "Duna", height, tilt, stretch), Flights[between].Last(), Stop.Again("D"));
            AuditResult audit = Audit(l, 6);
            Assert.True(AimOf(l)?.IsDocked);
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            List<AuditRow> docks = audit.Of(LoopEventKind.Dock).Where(r => r.Event.StationPid == D).ToList();
            Assert.Equal(2 * audit.Launches.Count, docks.Count);
            Assert.All(docks, r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            LoopStationApproachPlan back = l.Unit.StationApproach?.Next;
            Assert.Equal(D, back?.StationPid);
            Assert.True(back.DockUT > l.Unit.StationApproach.DockUT);
        }

        // catches: a loop whose station was moved that flies its second dock at the real one, elsewhere.
        [Fact]
        public void AFlightThatComesBackToAMovedStation_DocksWithTheRecordedOneTwice()
        {
            LoopFlight l = Played(false, Pad, Station("Duna", 300e3), Stop.Orbit("Ike", 50e3, 2), Stop.Again("D"));
            string there = LaunchesOf(l);
            Change(D, true);
            l = Again(l);
            Assert.Equal(there, LaunchesOf(l));
            for (LoopStationApproachPlan at = l.Unit.StationApproach; at != null; at = at.Next)
                Assert.True(at.AsRecorded, at.Describe());
            AuditResult audit = Audit(l, 3);
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            Assert.All(audit.Launches, a => Assert.Empty(a.Unplaced));
        }

        [Fact]
        public void DocksBack_AreEveryLaterDockWithThatStation_AlsoWithinOneStop()
        {
            var station = new MissionTripStation(7u, null);
            var other = new MissionTripStation(8u, null);
            var trip = new MissionTrip();
            var stop = new MissionTripStop { Station = station, StationPid = 7u, DockUT = 100.0, Docks = 2 };
            stop.Away.Add(new KeyValuePair<double, double>(150.0, 200.0));
            trip.Stops.Add(stop);
            trip.Stops.Add(new MissionTripStop { Station = other, StationPid = 8u, DockUT = 300.0 });
            trip.Stops.Add(new MissionTripStop { Station = station, StationPid = 7u, DockUT = 400.0 });
            StationLockResult first = default(StationLockResult);
            first.Candidate = new StationMeetingCandidate { StationPid = 7u };
            Assert.Equal(new[] { 200.0, 400.0 }, MissionLoopUnitBuilder.DocksBackAt(trip, first, 100.0).Select(d => d.DockUT));
            Assert.Empty(MissionLoopUnitBuilder.DocksBackAt(null, first, 100.0));
        }

        [Theory]
        [InlineData(50.0, false)]
        [InlineData(120.0, true)]
        [InlineData(350.0, false)]
        public void LapsLeftOutBetweenTwoDocks_AreNoticed(double cutAt, bool between)
        {
            var cuts = new List<GhostPlaybackLogic.LoopCut> { new GhostPlaybackLogic.LoopCut { StartUT = cutAt, LengthSeconds = 40.0 } };
            Assert.Equal(between, MissionLoopUnitBuilder.LeavesOutTimeBetween(100.0, 300.0, cuts));
            Assert.False(MissionLoopUnitBuilder.LeavesOutTimeBetween(100.0, 300.0, null));
        }

        private AuditResult Audit(LoopFlight l, int launches)
        {
            AuditResult audit = RuleAudit.Run(l, launches);
            foreach (string s in log.Where(s => s.Contains("goes on from") || s.Contains("docks with")).Distinct())
                output.WriteLine(s);
            output.WriteLine(audit.Table());
            return audit;
        }

        private void Fits(AuditResult audit, LoopFlight l, uint notThere = 0u)
        {
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            foreach (LoopEventKind kind in new[] { LoopEventKind.Dock, LoopEventKind.Undock, LoopEventKind.Landing })
                foreach (AuditRow r in audit.Of(kind).Where(r => notThere == 0u || r.Event.StationPid != notThere))
                    Assert.True(r.MissMeters < 5.0, r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason);
            Assert.InRange(audit.WorstJump, 0.0, 100.0);
            Assert.All(audit.Launches, a => Assert.Empty(a.Unplaced));
            Assert.All(audit.Launches, a => Assert.Empty(a.Missing));
            // Nothing else waits longer for the moon: neither the edge, nor the clock after the undock.
            double lap = world.Bodies.OrbitPeriod(l.Unit.ReaimPlan.Value.ArrivalMoon);
            Assert.All(audit.Launches, a =>
            {
                Assert.DoesNotContain(a.Waits, w => w.Where == WaitWhere.Edge && !w.Leaving && w.Seconds > 1.0);
                AuditRow dock = audit.Rows.First(r => r.Launch == a.Cycle && r.Event.Kind == LoopEventKind.Dock && r.Event.StationPid == D),
                    undock = audit.Rows.First(r => r.Launch == a.Cycle && r.Event.Kind == LoopEventKind.Undock && r.Event.StationPid == D);
                Assert.InRange(undock.LiveUT - dock.LiveUT - (undock.Event.UT - dock.Event.UT), -0.01, lap);
            });
        }

        private uint D => world.StationPids.Single(p => world.StationBody(p) != "Kerbin" && world.StationBody(p) != "Ike");

        // catches: a docked pair that stands still over the ground or jumps as its wait starts or ends, whether its stay was
        // recorded as an orbit or in samples; and an icon left on the line of the samples meanwhile.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void TheDockedShipGoesOnRound_WhileTheClockWaits(int sampled)
        {
            LoopFlight l;
            ForgeWriter.SampledStays = sampled;
            try
            {
                l = Played(false, Pad, Stop.Station("D", "Duna", 60e3, 0.0), Stop.Orbit("Ike", 50e3, 2));
            }
            finally { ForgeWriter.SampledStays = 0; }
            OrbitWaitArrivalAim aim = AimOf(l);
            Assert.True(aim?.IsDocked);
            Assert.Equal(sampled > 0, aim.StayOrbit.HasValue);
            // Gone, so nothing is drawn beside the real one: the flight's own orbits alone.
            world.RemoveStation(D);
            l = Again(l);
            Assert.True(AimOf(l)?.IsDocked);
            var probe = new ReplayProbe(l);
            double radius = world["Duna"].Radius + 60e3, speed = Math.Sqrt(world["Duna"].gravParameter / radius);
            GhostPlaybackLogic.SecondWaitAtTarget wait = l.Unit.ArrivalTurnSource.SecondWait;
            int waits = 0;
            for (long k = 0; k < 6; k++)
            {
                double seconds = wait.Seconds(k);
                double from = GhostPlaybackLogic.LiveUTAfterArrivalHold(l.Unit, k,
                    GhostPlaybackLogic.CompressSpanUT(wait.StandUT, l.Unit.LoiterCuts) - l.Unit.SpanStartUT);
                waits += seconds > 60.0 ? 1 : 0;
                Vector3d? before = null;
                const double Step = 7.0;
                for (double live = from - 40.0; live < from + seconds + 60.0; live += Step)
                {
                    ProbeGhost g = probe.Flight(live).Where(x => x.Placed).OrderBy(x => l.Committed[x.Member].StartUT).Last();
                    Assert.Equal("Duna", g.Body);
                    Vector3d place = g.Pos - world.BodyPos("Duna", live);
                    Assert.InRange(place.magnitude, 0.999 * radius, 1.001 * radius);
                    if (before.HasValue)
                        Assert.InRange((place - before.Value).magnitude, 0.99 * speed * Step, 1.01 * speed * Step);
                    before = place;
                    if (probe.Map(g.Member, live, out ProbeGhost onMap) && onMap.Placed)
                        Assert.InRange((onMap.Pos - g.Pos).magnitude, 0.0, 100.0);
                    bool offTheLine = GhostPlaybackLogic.FliesOffItsSamples(g.Member, l.Committed[g.Member], live, g.ReplayUT, l.Units);
                    if (live > from && live < from + seconds)
                        Assert.Equal(sampled > 0, offTheLine);
                }
            }
            Assert.True(waits >= 3, waits + " waits");
        }

        // catches: a ship that is taken round for the wait at another speed than its station, and leaves from where that one
        // is not: far off after many laps, however round the orbit is, or when the station is now a little higher.
        [Theory]
        [InlineData("Duna", 200e3, 0.0, 0.0, 0.1)]
        [InlineData("Duna", 200e3, 0.015, 0.0, 60.0)]
        [InlineData("Jool", 3000e3, 0.001, 0.0, 60.0)]
        [InlineData("Jool", 3000e3, 0.0, 200.0, 10.0)]
        public void TheShipLeavesWhereItsStationIs_HoweverLongItWaited(
            string planet, double height, double stretch, double higherNow, double mostKm)
        {
            LoopFlight l = Played(false, planet == "Duna"
                ? new[] { Pad, Stop.Orbit("Duna", 60e3), Stop.Station("D", "Duna", height, 0.0, stretch), Stop.Ground("Ike") }
                : new[] { Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("D", "Jool", height, 0.0, stretch), Stop.Ground("Pol") });
            uint pid = D;
            if (higherNow != 0.0)
            {
                OrbitSegment orbit = world.StationOrbit(pid);
                world.RemoveStation(pid);
                orbit.semiMajorAxis += higherNow;
                world.AddStation(pid, null, "D", orbit);
                l = Again(l);
            }
            GhostPlaybackLogic.SecondWaitAtTarget wait = l.Unit.ArrivalTurnSource.SecondWait;
            var probe = new ReplayProbe(l);
            double most = 0.0;
            for (long k = 0; k < 12; k++)
            {
                // A little after the undock the ship is on its own path.
                double live = GhostPlaybackLogic.LiveUTAfterArrivalHold(l.Unit, k,
                    GhostPlaybackLogic.CompressSpanUT(wait.StandUT, l.Unit.LoiterCuts) - l.Unit.SpanStartUT) + wait.Seconds(k) + 21.0;
                ProbeGhost ship = probe.Flight(live).Where(x => x.Placed && x.Cycle == k).OrderBy(x => l.Committed[x.Member].StartUT).Last();
                double gap = (ship.Pos - world.StationPos(pid, live)).magnitude / 1000.0;
                output.WriteLine("launch " + k + " waited " + wait.Seconds(k).ToString("F0", IC) + " s, " + gap.ToString("F2", IC) + " km from the station");
                most = Math.Max(most, gap);
            }
            Assert.InRange(most, 0.0, mostKm);
        }

        // catches: a launch that comes in without a turn, as its station stands as recorded, and flies on at once to where the
        // moon was in the recording.
        [Fact]
        public void ALaunchThatIsNotTurned_WaitsForTheMoonToo()
        {
            ForgedFlight f = FlightForge.Forge(world, 1e9, Flights["Ike's ground"]);
            f.Name = "not turned";
            // On paths of their own the launches of this flight are all turned, and on even steps too since steep arcs are.
            MissionLoopUnitBuilder.FliesEvenStepsForTesting = OrbitArrivalTurn.LeavesSteepArcsForTesting = true;
            try { WaitsForTheMoonUnturned(f); }
            finally { MissionLoopUnitBuilder.FliesEvenStepsForTesting = OrbitArrivalTurn.LeavesSteepArcsForTesting = false; }
        }

        private void WaitsForTheMoonUnturned(ForgedFlight f)
        {
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            GhostPlaybackLogic.ArrivalTurnSource turn = l.Unit.ArrivalTurnSource;
            output.WriteLine(string.Join(" ", Enumerable.Range(0, 40).Select(n => turn.TurnDegrees(n).ToString("F3", IC) + "/" + turn.SecondWait.Seconds(n).ToString("F0", IC))));
            long k = Enumerable.Range(0, 40).First(n => Math.Abs(turn.TurnDegrees(n)) < 0.011);
            output.WriteLine("launch " + k + " waits " + turn.SecondWait.Seconds(k).ToString("F0", IC) + " s");
            Assert.True(turn.SecondWait.Seconds(k) > 0.0);
            AuditResult audit = RuleAudit.Run(l, 1, l.Unit.Launches.LaunchUT(k) - 1000.0);
            output.WriteLine(audit.Table());
            Assert.All(audit.Of(LoopEventKind.Edge).Where(r => r.Event.Body == "Ike"), r => Assert.InRange(r.SphereFraction, 0.0, 0.001));
            Assert.All(audit.Of(LoopEventKind.Landing), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
        }

        // catches: a flight that is not timed to its station because a probe it left at Kerbin was still recorded then; and one
        // whose wait takes no notice of a ship left round the station's own planet.
        [Theory]
        [InlineData("Kerbin", true)]
        [InlineData("Duna", false)]
        public void AShipLeftBehind_KeepsTheTimingAwayFromTheStation_OnlyWhereItWouldBeSeen(string leftAt, bool waits)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT,
                Pad, Stop.Orbit("Kerbin", 100e3, 3), Stop.Orbit("Duna", 80e3, 3), Station("Duna", 300e3), Stop.Orbit("Ike", 50e3, 2));
            f.Name = "leaves a probe";
            FlightForge.Piece park = f.Pieces.First(p => p.Body == leftAt && p.Kind == FlightForge.PieceKind.Coast
                && p.Conic.Period > 0.0 && p.EndUT - p.StartUT > 2.0 * p.Conic.Period);
            double ut = 0.5 * (park.StartUT + park.EndUT);
            List<Recording> probe = LandingCompanionTests.LetGo(f, ut);
            LandingCompanionTests.StayInOrbit(f, probe, ut + 10.0);
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            foreach (string s in log.Where(s => s.Contains("goes on from")).Distinct())
                output.WriteLine(s);
            Assert.Equal(waits, AimOf(l)?.IsDocked == true);
            if (!waits)
                return;
            // The way out of Kerbin is another matter: it is not turned where the flight undocks from something there.
            AuditResult audit = Audit(l, 6);
            foreach (AuditRow r in audit.Rows.Where(r => r.Event.Body == "Ike" || r.Event.Body == "Duna" || r.Event.StationPid == D))
                Assert.True(r.MissMeters < 5.0, r.Event.Name + " of launch " + r.Launch + " misses by " + r.MissMeters.ToString("F1", IC) + " m " + r.Reason);
            Assert.InRange(audit.WorstJump, 0.0, 100.0);
        }

        // catches: a loop that stops, or launches at other times, because its station is not where it was; and one that then
        // leaves the ghost of it for a moon that is elsewhere.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStationThatWasMovedOrLost_ALoopGoesOnWithAGhostOfIt(bool moved)
        {
            LoopFlight l = Played(false, Flights["a base on Ike from a station"]);
            string there = LaunchesOf(l);
            uint pid = D;
            Change(pid, moved);
            LoopFlight again = Again(l);
            Assert.Equal(there, LaunchesOf(again));
            Assert.True(AimOf(again)?.IsDocked);
            Assert.True(again.Unit.ReaimPlan.Value.ArrivalStationAsRecorded);
            AuditResult audit = Audit(again, 4);
            Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            Assert.InRange(audit.WorstJump, 0.0, 100.0);
            Assert.All(audit.Launches, a => Assert.Empty(a.Unplaced));
            Assert.InRange(audit.Of(LoopEventKind.Landing).Max(r => r.MissMeters), 0.0, 5.0);
        }

        // catches: a supply route that flies to a station that is not there, or never flies again when it is back.
        [Fact]
        public void ARoute_HoldsWhileTheStationIsAway_AndGoesOnWhenItIsBack()
        {
            LoopFlight l = Played(true, Flights["a base on Ike"]);
            string there = LaunchesOf(l), signature = Signature(l);
            uint pid = D;
            OrbitSegment orbit = world.StationOrbit(pid);
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
            Change(pid, true);
            Assert.NotEqual(signature, Signature(l));
            Again(l);
            Assert.True(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out int stop, out _));
            Assert.Equal(0, stop);
            world.AddStation(pid, null, "back", orbit);
            Assert.Equal(there, LaunchesOf(Again(l)));
            Assert.False(RouteStationOrbitGate.TryGetHold(l.Route, l.Mission.Id, out _, out _, out _));
        }

        // A flight longer than the time between two windows, with a ship on its way in each.
        // catches: ships of one route that wait by each other's clock, or not at all.
        [Fact]
        public void WithAShipAtEveryWindow_EachShipWaitsForTheMoon()
        {
            LoopFlight l = Played(true, Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("D", "Jool", 1500e3, 0.0), Stop.AtBase("Tylo Base", "Tylo"));
            Assert.True(l.Ships > 1);
            for (int ship = 1; ship < l.Ships; ship++)
            {
                LoopFlight further = l.FurtherShip(ship);
                Assert.NotNull(further.Unit.ArrivalTurnSource?.SecondWait);
                AuditResult audit = Audit(further, 3);
                Assert.InRange(audit.Of(LoopEventKind.Dock).Max(r => r.MissMeters), 0.0, 5.0);
                Assert.InRange(audit.WorstEdgeFraction, 0.0, 0.001);
            }
        }

        // catches: the next run's length told without its wait at the station.
        [Fact]
        public void TheLengthOfTheNextRun_HoldsItsWaitAtTheStation()
        {
            LoopFlight l = Played(true, Flights["a base on Ike"]);
            AuditResult audit = Audit(l, 4);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => l.Unit;
            try
            {
                for (long k = 1; k < 4; k++)
                {
                    double launchUT = audit.Launches[(int)k].LaunchUT;
                    double dockUT = audit.Rows.Where(r => r.Launch == k && r.Event.Kind == LoopEventKind.Dock).Max(r => r.LiveUT);
                    Assert.InRange(launchUT + RouteOrchestrator.NextRunTransitSeconds(l.Route, launchUT - 100.0) - dockUT, -30.0, 30.0);
                }
            }
            finally { RouteOrchestrator.LoopUnitResolverForTesting = null; }
        }

        // What the way in cannot be turned for, or the ship cannot leave anywhere from.
        // catches: a flight aimed at a moon from a place it does not stand in, and one that says nothing about it.
        [Theory]
        [InlineData("tilted", "off")]
        [InlineData("stretched", "stretched or tilted")]
        [InlineData("as slow as the moon", "goes round too slowly")]
        [InlineData("a moon that turns by itself", "")]
        [InlineData("two moons", "several moons")]
        [InlineData("the moon passed on the way in too", "at that moon before it left the station")]
        public void WhereThatDoesNotFit_TheFlightKeepsItsTiming_AndSaysWhy(string which, string why)
        {
            Stop[] stops =
                which == "tilted" ? new[] { Pad, Stop.Orbit("Duna", 60e3), Stop.Station("D", "Duna", 60e3, 15.0), Stop.Orbit("Ike", 50e3, 2) }
                : which == "stretched" ? new[] { Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("D", "Jool", 1500e3, 0.0, 0.022), Stop.Orbit("Laythe", 80e3, 2) }
                : which == "as slow as the moon" ? new[] { Pad, Stop.Station("D", "Duna", 1800e3), Stop.Orbit("Ike", 50e3, 2) }
                : which == "the moon passed on the way in too" ? new[] { Pad, Stop.FlyBy("Tylo", 50e3), Stop.Station("D", "Jool", 3000e3), Stop.Orbit("Tylo", 50e3, 2) }
                : which == "two moons" ? new[] { Pad, Stop.Orbit("Jool", 1000e3), Stop.Station("D", "Jool", 1500e3, 0.0), Stop.Orbit("Laythe", 80e3), Stop.Orbit("Tylo", 50e3) }
                : new[] { Pad, Stop.Orbit("Eve", 150e3), Stop.Station("D", "Eve", 200e3, 0.0), Stop.Ground("Gilly") };
            LoopFlight l = Played(false, stops);
            foreach (string s in log.Where(s => s.Contains("goes on from") || s.Contains("landing turn")).Distinct())
                output.WriteLine(s);
            Assert.Null(AimOf(l));
            Assert.Equal(0u, l.Unit.ReaimPlan?.ArrivalStationPid ?? 0u);
            Assert.Null(l.Unit.ArrivalTurnSource?.SecondWait);
            if (why.Length > 0)
                Assert.Contains(log, s => s.Contains("goes on from") && s.Contains(why));
        }

        // catches: a run launched by 1.0.5 that starts to wait at the station halfway.
        [Fact]
        public void ARunLaunchedByAnEarlierVersion_KeepsItsClock()
        {
            LoopFlight l = Played(false, Flights["Ike's orbit"]);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit earlier));
            Assert.Null(earlier.ArrivalTurnSource?.SecondWait);
            Assert.Equal(0u, earlier.ReaimPlan?.ArrivalStationPid ?? 0u);
        }

        private static string LaunchesOf(LoopFlight f) => string.Join(" ", LaunchTable.First(f.Unit, 5).Select(l => l.UT.ToString("F1", IC)));

        private string Signature(LoopFlight f) => MissionLoopUnitBuilder.BuildSignature(
            new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);

        private void Change(uint pid, bool moved)
        {
            OrbitSegment orbit = world.StationOrbit(pid);
            world.RemoveStation(pid);
            orbit.semiMajorAxis *= 1.5;
            if (moved)
                world.AddStation(pid, null, "moved", orbit);
        }

        // The same flight, built again in the same session.
        private LoopFlight Again(LoopFlight f) => new LoopFlight
        {
            World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission,
            Route = f.Route, NowUT = f.NowUT,
        }.Build();
    }
}
