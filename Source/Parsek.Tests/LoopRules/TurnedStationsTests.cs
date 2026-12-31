using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A loop between stations round one body leaves once per beat of the two, its path turned with the station it leaves
    /// (<see cref="TurnedStationsLaunch"/>, <see cref="StationTurn"/>; docs/dev/route-and-loop-rules.md, sections 3 and 4).
    /// On made-up flights, played through the product and measured by <see cref="RuleAudit"/>, and on made-up orbits.
    /// </summary>
    [Collection("Sequential")]
    public class TurnedStationsTests : IDisposable
    {
        private const double KerbinDay = 21549.425, Tau = 2.0 * Math.PI;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public TurnedStationsTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = false;
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static string F(double x) => x.ToString("F1", CultureInfo.InvariantCulture);

        private LoopFlight Play(params Stop[] stops)
        {
            LoopFlight l = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), false);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static TurnedStationsLaunch GridOf(LoopFlight l) => l.Unit.RelaunchSchedule?.LadderGrid as TurnedStationsLaunch;

        // Station A at `a` km, then B at `b`, tilted by `inc`, and on to C at `c` or back to A for 0.
        private static Stop[] Stations(double a, double b, double c = double.NaN, double inc = double.NaN, string body = "Kerbin")
        {
            var s = new List<Stop> { Stop.Station("A", body, a * 1e3, inc), Stop.Station("B", body, b * 1e3, inc) };
            if (c == 0.0)
                s.Add(Stop.Again("A"));
            else if (!double.IsNaN(c))
                s.Add(Stop.Station("C", body, c * 1e3, inc));
            return s.ToArray();
        }

        private double Lap(uint pid)
        {
            OrbitSegment o = world.StationOrbit(pid);
            return Tau * Math.Sqrt(Math.Pow(o.semiMajorAxis, 3) / world.Row(o.bodyName).Mu);
        }

        private double Beat(uint one, uint other) => 1.0 / Math.Abs(1.0 / Lap(one) - 1.0 / Lap(other));

        // The mean time between the first 40 launches, in hours.
        private static double MeanGapHours(LoopFlight l)
        {
            List<LaunchTable.Launch> at = LaunchTable.First(l.Unit, 40);
            return (at[at.Count - 1].UT - at[0].UT) / (at.Count - 1) / 3600.0;
        }

        // The start station (0), or the one of stop `which`.
        private static uint PidOf(LoopFlight l, int which)
        {
            Assert.True(l.Unit.Launches.TryGetStartStation(out uint start, out _, out _));
            return which == 0 ? start : l.Trip().Stops[which - 1].StationPid;
        }

        // catches: a loop that waits until both stations are back at their recorded places, every 53 hours on the average
        // for the first pair instead of every 1.72; one that leaves the station it starts at, or meets the next, beside its place; and one that jumps.
        [Theory]
        [InlineData(150, 400, double.NaN, double.NaN, "Kerbin")]
        [InlineData(400, 120, double.NaN, double.NaN, "Kerbin")]
        [InlineData(150, 400, double.NaN, 180.0, "Kerbin")]
        [InlineData(40, 200, double.NaN, double.NaN, "Mun")]
        [InlineData(150, 400, 900, double.NaN, "Kerbin")]
        [InlineData(150, 400, 0, double.NaN, "Kerbin")]
        public void ALaunchComes_OncePerBeatOfTheTwoStations(double a, double b, double c, double inc, string body)
        {
            LoopFlight l = Play(Stations(a, b, c, inc, body));
            Assert.True(GridOf(l) != null, string.Join("\n", log.Where(x => x.Contains("recorded places"))));
            List<uint> pids = l.Trip().Stops.Select(s => s.StationPid).ToList();
            // Drawn beside the station as it stands, not where the recording had it.
            Assert.True(l.Unit.Launches.TryGetStartStation(out uint start, out double bias, out double lap));
            Assert.False(new StartStationPhase(start, bias, lap).IsSet);
            double beat = Beat(start, pids[0]);
            AuditResult audit = RuleAudit.Run(l, 6);
            Assert.Equal(6, audit.Launches.Count);
            Assert.True(audit.Worst(LoopEventKind.Undock) < 1.0 && audit.Worst(LoopEventKind.Dock) < 1.0, audit.Table());
            Assert.True(audit.WorstJump < 1.0, audit.Table());
            for (int i = 1; i < audit.Launches.Count; i++)
            {
                AuditLaunch was = audit.Launches[i - 1], now = audit.Launches[i];
                double beats = (now.LaunchUT - was.LaunchUT) / beat;
                Assert.True(Math.Abs(beats - Math.Round(beats)) < 0.001, F(beats) + " beats\n" + audit.Table());
                // One ship at a time, and no beat left out for another reason.
                Assert.True(now.LaunchUT >= was.EndUT - 1.0 && now.LaunchUT - beat < was.EndUT + 1.0, audit.Table());
            }
        }

        // catches: launches stepped as if the station the ship leaves were in step with the recording: with any of them 10
        // seconds or more ahead or behind, no turned path fitted and the loop went back to waiting for days.
        [Theory]
        [InlineData("Kerbin", 150, 400, double.NaN, 0, 10.0)]
        [InlineData("Kerbin", 150, 400, double.NaN, 0, -30.0)]
        [InlineData("Kerbin", 150, 400, double.NaN, 0, 1000.0)]
        [InlineData("Kerbin", 150, 400, double.NaN, 1, 300.0)]
        [InlineData("Mun", 40, 200, double.NaN, 0, 300.0)]
        [InlineData("Kerbin", 150, 400, 900, 0, 300.0)]
        [InlineData("Kerbin", 150, 400, 900, 1, 300.0)]
        [InlineData("Kerbin", 150, 400, 900, 1, -20.0)]
        [InlineData("Kerbin", 150, 400, 900, 2, 300.0)]
        public void WithAStationOutOfStepWithTheRecording_LaunchesComeAsOften(
            string body, double a, double b, double c, int which, double aheadSeconds)
        {
            LoopFlight l = Play(Stations(a, b, c, body: body));
            double often = MeanGapHours(l);
            world.PushStationsAlong(aheadSeconds, PidOf(l, which));
            l.Rebuild();
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.True(GridOf(l) != null, string.Join("\n", log.Where(x => x.Contains("recorded places"))));
            Assert.InRange(MeanGapHours(l), 0.9 * often, 1.1 * often);
            AuditResult audit = RuleAudit.Run(l, 4);
            Assert.True(audit.Worst(LoopEventKind.Undock) < 1.0 && audit.Worst(LoopEventKind.Dock) < 1.0 && audit.WorstJump < 1.0, audit.Table());
        }

        // catches: a ship that jumps after its last undock, by 67 to 79 km: what it flies then was still turned with the
        // station before, and a tilted or stretched last one stands beside that path.
        [Theory]
        [InlineData(2.0, 0.0, double.NaN)]
        [InlineData(3.0, 0.0, double.NaN)]
        [InlineData(double.NaN, 0.03, double.NaN)]
        [InlineData(2.0, 0.0, 900)]
        public void AfterTheLastUndock_TheShipLeavesTheStationAsItStands(double inc, double e, double c)
        {
            var stops = new List<Stop> { Stop.Station("A", "Kerbin", 150e3) };
            if (!double.IsNaN(c))
                stops.Add(Stop.Station("B", "Kerbin", 400e3));
            stops.Add(Stop.Station("Z", "Kerbin", double.IsNaN(c) ? 400e3 : c * 1e3, inc, e));
            LoopFlight l = Play(stops.ToArray());
            Assert.True(GridOf(l) != null, string.Join("\n", log.Where(x => x.Contains("recorded places"))));
            AuditResult audit = RuleAudit.Run(l, 12);
            Assert.True(audit.Worst(LoopEventKind.Undock) < 1.0 && audit.Worst(LoopEventKind.Dock) < 1.0 && audit.WorstJump < 2.0, audit.Table());
            // It waits docked for that, less than a lap of the station.
            MissionTripStop last = l.Trip().Stops.Last();
            double longest = 0.0;
            for (int k = 1; k <= 60; k++)
                if (GridOf(l).TryReadLaunch(k, out LowOrbitMeeting.Launch launch))
                    longest = Math.Max(longest, launch.Changes.Where(x => x.AtUT > last.DockUT).Sum(x => x.Seconds));
            Assert.InRange(longest, 10.0, Lap(last.StationPid));
        }

        // catches: a turned path taken where the old timing launches as often or more: the two are counted alike, with the
        // ship back before it leaves again.
        [Theory]
        [InlineData(0.5, 0.5, double.NaN)]
        [InlineData(1.0, 1.0, double.NaN)]
        [InlineData(0.5, 0.5, 0.5)]
        [InlineData(double.NaN, 2.0, double.NaN)]
        [InlineData(double.NaN, 4.0, double.NaN)]
        public void ALoop_NeverLaunchesLessOftenThanWithItsStationsBackInPlace(double incA, double incB, double incC)
        {
            var stops = new List<Stop> { Stop.Station("A", "Kerbin", 150e3, incA), Stop.Station("B", "Kerbin", 400e3, incB) };
            if (!double.IsNaN(incC))
                stops.Add(Stop.Station("C", "Kerbin", 900e3, incC));
            LoopFlight l = Play(stops.ToArray());
            double often = MeanGapHours(l);
            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = true;
            l.Rebuild();
            Assert.Null(GridOf(l));
            Assert.True(often <= 1.05 * MeanGapHours(l), F(often) + " h, waiting " + F(MeanGapHours(l)));
        }

        // Where the ship is at `now`, by the unit whose clock runs then.
        private static Vector3d PlaceAt(LoopFlight l, double now)
        {
            List<Vector3d> shown = PlacesAt(l, now);
            Assert.True(shown.Count == 1, shown.Count + " ships at " + F(now));
            return shown[0];
        }

        private static List<Vector3d> PlacesAt(LoopFlight l, double now)
        {
            GhostPlaybackLogic.LoopUnit built = l.Unit;
            l.SetUnit(built.At(now));
            List<Vector3d> shown = new ReplayProbe(l).Flight(now).Where(x => x.Placed).Select(x => x.Pos).ToList();
            l.SetUnit(built);
            return shown;
        }

        // catches: a ship on its way that jumps when a station is nudged, or when the loop goes over to the other timing: it is
        // seen on the path it left on until its run is over, and the launches after it are by the new reading.
        [Theory]
        [InlineData(double.NaN, 0, 200.0, 0.0, false)]
        [InlineData(double.NaN, 0, 0.0, 60.0, false)]
        [InlineData(double.NaN, 1, 200.0, 0.0, false)]
        [InlineData(double.NaN, 1, 0.0, 60.0, false)]
        [InlineData(double.NaN, 0, 0.0, 0.0, true)]
        [InlineData(double.NaN, 0, 200.0, 0.0, true)]
        [InlineData(900, 2, 0.0, 60.0, false)]
        public void AShipOnItsWay_FliesOnAsItLeft(double c, int which, double higherMeters, double aheadSeconds, bool otherTiming)
        {
            LoopFlight l = Play(Stations(150, 400, c));
            LaunchTable.Launch third = LaunchTable.First(l.Unit, 3)[2];
            double span = l.Unit.SpanEndUT - l.Unit.SpanStartUT, now = third.UT + 0.3 * span;
            double[] at = { now, now + 0.1 * span, now + 0.2 * span };
            Vector3d[] was = at.Select(t => PlaceAt(l, t)).ToArray();

            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = otherTiming;
            uint pid = PidOf(l, which);
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.semiMajorAxis += higherMeters;
            world.RemoveStation(pid);
            world.AddStation(pid, null, "nudged", orbit);
            world.PushStationsAlong(aheadSeconds, pid);
            for (int i = 0; i < at.Length; i++)
            {
                world.ClockUT = at[i];
                l.BuildAgain(at[i]);
                Assert.True(l.Refusal == null, l.Refusal);
                Assert.Equal(otherTiming, GridOf(l) == null);
                double moved = (PlaceAt(l, at[i]) - was[i]).magnitude;
                Assert.True(moved < 5.0, "moved by " + F(moved) + " m at build " + i);
            }
            // The next ship leaves when this one is back, not before.
            LaunchTable.Launch next = LaunchTable.First(l.Unit, 1, now)[0];
            Assert.True(next.UT >= third.UT + span - 1.0, F(next.UT - third.UT) + " s after it");
        }

        // catches: a ship that stays docked for the recorded 60 hours after all because the station's lap reads otherwise in its
        // last digits, as it does from frame to frame while the player is on it (lane FFL-109, 2026-12-27), or a little further.
        [Theory]
        [InlineData(700, double.NaN, 1e-7)]
        [InlineData(700, double.NaN, -1e-7)]
        [InlineData(700, double.NaN, 0.01)]
        [InlineData(700, double.NaN, 200.0)]
        [InlineData(700, double.NaN, -200.0)]
        [InlineData(double.NaN, 2.0, 1e-7)]
        [InlineData(double.NaN, 2.0, -200.0)]
        public void WhileThePlayerIsOnTheStation_TheShorterStayIsKept(double c, double inc, double higherMeters)
        {
            LoopFlight l = Play(LongStayAtB(c, inc));
            Assert.NotNull(GridOf(l));
            MissionTripStop b = l.Trip().Stops[0];
            LaunchTable.Launch third = LaunchTable.First(l.Unit, 3)[2];
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, third.UT + 100.0, out _, out double endUT));
            Assert.True(endUT - third.UT < 0.2 * LongStay, F(endUT - third.UT));
            double docked = third.UT + b.DockUT - l.Unit.SpanStartUT;
            double[] at = Enumerable.Range(0, 40).Select(i => docked + 10.0 + i * (endUT - 11.0 - docked) / 39.0).ToArray();
            Vector3d[] was = at.Select(t => PlaceAt(l, t)).ToArray();

            OrbitSegment orbit = world.StationOrbit(b.StationPid);
            log.Clear();
            for (int i = 0; i < at.Length; i++)
            {
                OrbitSegment now = orbit;
                now.semiMajorAxis += i % 2 == 0 ? higherMeters : 0.0;
                world.RemoveStation(b.StationPid);
                world.AddStation(b.StationPid, null, "B", now);
                Vector3d byTheLast = PlaceAt(l, at[i]);
                world.ClockUT = at[i];
                l.BuildAgain(at[i]);
                Assert.True(l.Refusal == null, l.Refusal);
                // Docked it goes with the station, wherever that is read to be. Then it flies on as it left, or goes over to its path by this reading from there.
                GhostPlaybackLogic.LoopUnit flown = l.Unit.At(at[i]);
                Assert.True(flown.Launches.TryGetActive(at[i], out long launch));
                bool hasLeft = flown.Launches.TryGetEventUT(launch, b.UndockUT, out double leavesUT) && at[i] > leavesUT;
                double pushed = (world.OrbitPos(now, at[i]) - world.OrbitPos(orbit, at[i])).magnitude;
                double moved = (PlaceAt(l, at[i]) - was[i]).magnitude;
                if (hasLeft)
                    moved = Math.Min(moved, (PlaceAt(l, at[i]) - byTheLast).magnitude);
                Assert.True(moved < pushed + 10.0, "moved by " + F(moved) + " m, the station by " + F(pushed) + " at " + F(at[i] - docked));
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit.At(at[i]), at[i], out double launchUT, out double overUT));
                Assert.Equal(third.UT, launchUT, 2);
                Assert.Equal(endUT, overUT, 2);
            }
            Assert.DoesNotContain(log, x => x.Contains("cannot fly its waits"));
        }

        // catches: a ship past its last station that is carried along when that one is pushed. The launch is the same by both
        // readings, only the path after that station is turned otherwise.
        [Fact]
        public void AShipPastItsLastStation_IsNotMovedWithIt()
        {
            LoopFlight l = Play(Stations(150, 400, 900).Concat(new[] { Stop.Orbit("Kerbin", 1300e3) }).ToArray());
            Assert.NotNull(GridOf(l));
            LaunchTable.Launch third = LaunchTable.First(l.Unit, 3)[2];
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, third.UT + 100.0, out _, out double endUT));
            double now = endUT - 2000.0;
            Vector3d was = PlaceAt(l, now);
            world.PushStationsAlong(60.0, PidOf(l, 2));
            world.ClockUT = now;
            l.BuildAgain(now);
            Assert.NotNull(GridOf(l));
            double moved = (PlaceAt(l, now) - was).magnitude;
            Assert.True(moved < 5.0, "moved by " + F(moved) + " m");
        }

        // catches: a run that ends docked and does not know that the station it ends at was pushed: the ship then meets nothing
        // and is gone from its dock on, hundreds of km from the real station. Or one that slides across to where the station is
        // now in its last minutes: it flies on to the recorded one, whose ghost is shown then.
        [Theory]
        [InlineData(double.NaN, 60.0)]
        [InlineData(double.NaN, 400.0)]
        [InlineData(900, 60.0)]
        public void AShipWhoseLastStationIsPushed_IsSeenToTheEnd(double c, double aheadSeconds)
        {
            LoopFlight l = Play(Stations(150, 400, c));
            LaunchTable.Launch third = LaunchTable.First(l.Unit, 3)[2];
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, third.UT + 100.0, out _, out double endUT));
            double now = third.UT + 0.3 * (endUT - third.UT);
            double[] at = Enumerable.Range(0, (int)((endUT - 1.0 - now) / 20.0) + 1).Select(i => now + 20.0 * i).ToArray();
            Vector3d[] was = at.Select(t => PlaceAt(l, t)).ToArray();
            world.PushStationsAlong(aheadSeconds, PidOf(l, double.IsNaN(c) ? 1 : 2));
            world.ClockUT = now;
            l.BuildAgain(now);
            Assert.NotNull(GridOf(l));
            for (int i = 0; i < at.Length; i++)
            {
                double moved = PlacesAt(l, at[i]).Select(p => (p - was[i]).magnitude).DefaultIfEmpty(double.PositiveInfinity).Min();
                // Before the push its last minutes closed the small gap to the real station, half a second of its way.
                Assert.True(moved < 1500.0, "moved by " + F(moved) + " m at " + F(at[i] - now) + " s of " + F(endUT - now));
            }
        }

        // catches: whole laps docked at B, or a wait of more than one beat of the two stations of the way on.
        [Fact]
        public void BeforeTheThirdStation_TheShipWaitsDocked_LessThanOneBeat()
        {
            LoopFlight l = Play(Stations(150, 400, 900));
            List<uint> pids = l.Trip().Stops.Select(s => s.StationPid).ToList();
            double beat = Beat(pids[0], pids[1]);
            TurnedStationsLaunch grid = GridOf(l);
            Assert.Single(grid.LaterStations);
            int waited = 0;
            for (int k = 1; k <= 20; k++)
            {
                Assert.True(grid.TryReadLaunch(k, out LowOrbitMeeting.Launch launch));
                Assert.InRange(launch.ExtraSeconds, 0.0, beat);
                Assert.InRange(Math.Abs(launch.LeftoverAtLaterDock(1)), 0.0, 0.01);
                waited += launch.Changes.Length;
            }
            Assert.True(waited >= 15, waited + " of 20 launches wait");
        }

        private const double LongStay = 216000.0;

        // A, B for 60 hours, and C or nothing after it.
        private static Stop[] LongStayAtB(double c = 700, double inc = double.NaN)
        {
            var s = new List<Stop> { Stop.Station("A", "Kerbin", 150e3, inc), Stop.Station("B", "Kerbin", 400e3, inc, waitSeconds: LongStay) };
            s.Add(double.IsNaN(c) ? Stop.Orbit("Kerbin", 1300e3) : Stop.Station("C", "Kerbin", c * 1e3, inc));
            return s.ToArray();
        }

        // How long launch `l` stands docked at the recorded stay `dock` to `undock`.
        private static double DockedSeconds(AuditResult audit, AuditLaunch l, double dockUT, double undockUT)
            => audit.Launches.Single(x => x.Cycle == l.Cycle).Waits.Where(w => w.Where == WaitWhere.Docked && w.ReplayUT >= dockUT - 1.0 && w.ReplayUT <= undockUT + 1.0)
                .Sum(w => w.Seconds);

        // catches: a ship that stays docked for 60 hours on every launch (todo LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT); one that is off
        // before a lap is over, or later than the first pass of the next station after it; one that leaves its station or
        // comes to the next beside its place, or jumps; and launches that still wait for the run as recorded to be over.
        [Theory]
        [InlineData(700, double.NaN)]
        [InlineData(700, 180.0)]
        [InlineData(double.NaN, 2.0)]
        public void ALongDockedStay_IsCutToALap_AndWhatTheNextStationNeeds(double c, double inc)
        {
            LoopFlight l = Play(LongStayAtB(c, inc: inc));
            Assert.True(GridOf(l) != null, string.Join("\n", log.Where(x => x.Contains("recorded places"))));
            MissionTripStop b = l.Trip().Stops[0];
            double lap = Lap(b.StationPid), most = lap + (double.IsNaN(c) ? lap : Beat(b.StationPid, l.Trip().Stops[1].StationPid));
            AuditResult audit = RuleAudit.Run(l, 6);
            Assert.Equal(6, audit.Launches.Count);
            Assert.True(audit.Worst(LoopEventKind.Undock) < 1.0 && audit.Worst(LoopEventKind.Dock) < 1.0 && audit.WorstJump < 1.0, audit.Table());
            foreach (AuditLaunch launch in audit.Launches)
                Assert.InRange(DockedSeconds(audit, launch, b.DockUT, b.UndockUT), lap - 1.0, most + 1.0);
            double between = Beat(PidOf(l, 0), b.StationPid);
            for (int i = 1; i < audit.Launches.Count; i++)
            {
                AuditLaunch was = audit.Launches[i - 1], now = audit.Launches[i];
                Assert.True(now.LaunchUT >= was.EndUT - 1.0, audit.Table());
                if (double.IsNaN(inc) || inc == 180.0)
                    Assert.True(now.LaunchUT - between < was.EndUT + 1.0, audit.Table());
            }
            Assert.True(l.Unit.CadenceSeconds < LongStay, F(l.Unit.CadenceSeconds));
        }

        // catches: a judge of the matrices with room for a ship that lets a pass of its next station go by: one that is still
        // docked a beat later, as after two laps in place of one, and one that starts a beat after it could.
        [Theory]
        [InlineData("kerbin-three-stations")]
        [InlineData("kerbin-station-and-back")]
        [InlineData("kerbin-station-long-stay")]
        public void TheJudge_FindsAShipThatLetsAPassGoBy(string flight)
        {
            LoopFlight l = ForgedFlights.Play(world, flight, false);
            Assert.NotNull(GridOf(l));
            AuditResult audit = RuleAudit.Run(l, 5);
            Assert.Empty(Situations.Judge(l, audit));
            MissionTripStop b = l.Trip().Stops[0];
            double beat = Beat(b.StationPid, l.Trip().Stops[1].StationPid);
            foreach (AuditLaunch launch in audit.Launches)
            {
                int i = launch.Waits.FindIndex(w => w.Where == WaitWhere.Docked && Math.Abs(w.ReplayUT - b.DockUT) < 1.0);
                AuditWait was = launch.Waits[i], late = was;
                late.Seconds += beat;
                launch.Waits[i] = late;
                Assert.Contains(Situations.Judge(l, audit), x => x.Rule == LoopRule.Wait);
                launch.Waits[i] = was;
            }
            Assert.Empty(Situations.Judge(l, audit));
            audit.Launches[2].LaunchUT += Beat(PidOf(l, 0), b.StationPid);
            Assert.Contains(Situations.Judge(l, audit), x => x.Rule == LoopRule.Wait && x.What.Contains("to the next one"));
        }

        // catches: launches closer together than the player set them, once the run takes less than that.
        [Fact]
        public void ThePlayersOwnInterval_HoldsWithDockedTimeLeftOut()
        {
            LoopFlight l = Play(LongStayAtB());
            l.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            l.Mission.LoopIntervalSeconds = 300000.0;
            l.Rebuild();
            Assert.True(GridOf(l) != null, string.Join("\n", log.Where(x => x.Contains("MissionLoopUnit"))));
            List<LaunchTable.Launch> at = LaunchTable.First(l.Unit, 5);
            double beat = Beat(PidOf(l, 0), PidOf(l, 1));
            for (int i = 1; i < at.Count; i++)
                Assert.InRange(at[i].UT - at[i - 1].UT, 300000.0, 300000.0 + beat + 1.0);
        }

        // The loop as it ran before the update: no launch leaves docked time out before a date far on.
        private static LoopFlight RanBefore(LoopFlight l)
        {
            l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT + 1e9;
            l.Rebuild();
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // The first launches of the same loop switched on at `ut` instead.
        private static List<double> FreshLaunches(LoopFlight l, double ut, int count)
        {
            var fresh = new LoopFlight
            {
                World = l.World, Name = l.Name, Trees = l.Trees, Tree = l.Tree, Committed = l.Committed, NowUT = ut,
                Mission = l.Mission.Clone("fresh"),
            };
            fresh.Mission.LoopPlayback = true;
            fresh.Mission.LoopAnchorUT = fresh.Mission.LoopTrueWindowsFromUT = fresh.Mission.LoopRules107FromUT = ut;
            fresh.Rebuild();
            Assert.Null(fresh.Unit.EarlierRun);
            List<double> at = LaunchTable.First(fresh.Unit, count).Select(x => x.UT).ToList();
            LoopFlight.ForgetBuilds();
            return at;
        }

        // The same loop from the update on: saved and loaded at `now`, where the date is set.
        private static LoopFlight UpdatedAt(LoopFlight l, double now)
        {
            l.Mission.LoopRules107FromUT = double.NaN;
            RestampAt(l.Mission, now);
            Assert.Equal(now, l.Mission.LoopRules107FromUT);
            return l.Reload(now, savedByThisBuild: false);
        }

        // catches: a loop whose ship is in the air when the player updates and jumps, or is back before its time: it finishes the
        // run it left on, docked for 60 hours. And one that goes on with the timing it had: between tilted stations it waited
        // for them at their recorded places, and stayed docked for 60 hours on every later launch, where the same loop switched
        // on again was off after a lap.
        [Theory]
        [InlineData(700, double.NaN, 0.01)]
        [InlineData(700, double.NaN, 0.4)]
        [InlineData(700, double.NaN, 0.98)]
        [InlineData(700, 180.0, 0.4)]
        [InlineData(double.NaN, 1.5, 0.4)]
        [InlineData(double.NaN, 2.0, 0.01)]
        [InlineData(double.NaN, 2.0, 0.98)]
        public void ALoopThatRanBefore_FinishesItsRun_AndThenFliesAsAFreshOne(double c, double inc, double share)
        {
            LoopFlight l = Play(LongStayAtB(c, inc));
            Assert.NotNull(GridOf(l));
            MissionTripStop b = l.Trip().Stops[0];
            AuditResult audit = RuleAudit.Run(l, 12);
            double longest = audit.Launches.Max(x => DockedSeconds(audit, x, b.DockUT, b.UndockUT));
            Assert.True(longest < 0.2 * LongStay, F(longest));

            GhostPlaybackLogic.LoopUnit then = RanBefore(l).Unit.At(0.0);
            // A level pair was turned before too, a tilted one was not.
            Assert.Equal(double.IsNaN(inc) || inc == 180.0, then.RelaunchSchedule.LadderGrid is TurnedStationsLaunch);
            List<LaunchTable.Launch> old = LaunchTable.First(then, 3);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(then, old[2].UT + 100.0, out _, out double endUT));
            Assert.True(endUT - old[2].UT > LongStay, F(endUT - old[2].UT));
            double now = old[2].UT + share * (endUT - old[2].UT);
            double[] at = Enumerable.Range(0, 40).Select(i => now + i * (endUT - 1.0 - now) / 39.0).ToArray();
            Vector3d[] was = at.Select(t => PlaceAt(l, t)).ToArray();

            l = UpdatedAt(l, now);
            Assert.NotNull(GridOf(l));
            for (int i = 0; i < at.Length; i++)
                Assert.True((PlaceAt(l, at[i]) - was[i]).magnitude < 1.0, "moved at " + F(at[i] - now));
            Assert.Equal(old[2].UT, GhostPlaybackLogic.LastLoopLaunchUT(l.Unit, now), 3);
            Assert.Equal(FreshLaunches(l, endUT, 1)[0], GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, now), 3);
            audit = RuleAudit.Run(l, 12);
            Assert.Equal(12, audit.Launches.Count);
            List<double> fresh = FreshLaunches(l, endUT, 12);
            for (int i = 0; i < 12; i++)
                Assert.Equal(fresh[i], audit.Launches[i].LaunchUT, 3);
            Assert.True(audit.Worst(LoopEventKind.Undock) < 1.0 && audit.Worst(LoopEventKind.Dock) < 1.0 && audit.WorstJump < 1.0, audit.Table());
            foreach (AuditLaunch launch in audit.Launches)
                Assert.InRange(DockedSeconds(audit, launch, b.DockUT, b.UndockUT), 0.0, 1.5 * longest);
        }

        // catches: a run under way that is lost, or flown again by the new times, after a rewind to before the update; a date that
        // stays ahead of the clock then, with 60 hours docked on every launch up to it; and one that moves with a later load.
        [Theory]
        [InlineData(700, double.NaN)]
        [InlineData(double.NaN, 2.0)]
        public void AfterARewindToBeforeTheUpdate_TheRunOfThatTimeIsFinished(double c, double inc)
        {
            LoopFlight l = Play(LongStayAtB(c, inc));
            GhostPlaybackLogic.LoopUnit then = RanBefore(l).Unit.At(0.0);
            List<LaunchTable.Launch> old = LaunchTable.First(then, 3);
            double updated = old[2].UT + 0.4 * LongStay, back = old[1].UT + 0.3 * LongStay;
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(then, back, out _, out double endUT));
            Vector3d was = PlaceAt(l, back);
            l = UpdatedAt(l, updated);

            RestampAt(l.Mission, back);
            Assert.Equal(back, l.Mission.LoopRules107FromUT);
            l = l.Reload(back);
            Assert.True((PlaceAt(l, back) - was).magnitude < 1.0);
            Assert.Equal(old[1].UT, GhostPlaybackLogic.LastLoopLaunchUT(l.Unit, back), 3);
            double next = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, back);
            Assert.Equal(FreshLaunches(l, endUT, 1)[0], next, 3);

            // On from there, and back to a time after the date: the same launches.
            RestampAt(l.Mission, next + 500.0);
            Assert.Equal(back, l.Mission.LoopRules107FromUT);
            l = l.Reload(next + 500.0);
            Assert.Equal(next, GhostPlaybackLogic.LastLoopLaunchUT(l.Unit, next + 500.0), 3);
        }

        // catches: launches that move when a scene builds the loop again in the same game, because the launches of before the
        // update and those after it are taken for one another.
        [Theory]
        [InlineData(700, double.NaN)]
        [InlineData(double.NaN, 2.0)]
        public void BuiltAgainInTheSameGame_TheLaunchesStay(double c, double inc)
        {
            LoopFlight l = Play(LongStayAtB(c, inc));
            GhostPlaybackLogic.LoopUnit then = RanBefore(l).Unit.At(0.0);
            LaunchTable.Launch third = LaunchTable.First(then, 3)[2];
            double now = third.UT + 0.4 * LongStay;
            world.ClockUT = now;
            l = UpdatedAt(l, now);
            List<double> launches = LaunchTable.First(l.Unit, 5).Select(x => x.UT).ToList();
            foreach (double at in new[] { now + 100.0, launches[0] - 100.0, launches[0] + 100.0, launches[2] + 100.0 })
            {
                world.ClockUT = at;
                l.BuildAgain(at);
                // Between the last run of before and the first one after it none is under way.
                if (at < l.Unit.EarlierRun.UntilUT || at > launches[0])
                    Assert.Equal(at < launches[0] ? third.UT : launches.Last(x => x < at), GhostPlaybackLogic.LastLoopLaunchUT(l.Unit, at), 3);
                Assert.Equal(launches.First(x => x > at), GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, at), 3);
            }
        }

        // catches: a station pushed while the ship still finishes the run from before the update, and that ship moved with it or
        // its run cut short.
        [Theory]
        [InlineData(700, double.NaN)]
        [InlineData(double.NaN, 2.0)]
        public void AStationPushedInThatRun_DoesNotMoveTheShip(double c, double inc)
        {
            LoopFlight l = Play(LongStayAtB(c, inc));
            GhostPlaybackLogic.LoopUnit then = RanBefore(l).Unit.At(0.0);
            LaunchTable.Launch third = LaunchTable.First(then, 3)[2];
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(then, third.UT + 100.0, out _, out double endUT));
            double now = third.UT + 0.4 * LongStay;
            world.ClockUT = now;
            l = UpdatedAt(l, now);
            double[] at = { now, now + 0.2 * LongStay, now + 0.5 * LongStay };
            Vector3d[] was = at.Select(t => PlaceAt(l, t)).ToArray();
            world.PushStationsAlong(60.0, PidOf(l, 0));
            l.BuildAgain(now);
            for (int i = 0; i < at.Length; i++)
                Assert.True((PlaceAt(l, at[i]) - was[i]).magnitude < 5.0, "moved at " + F(at[i] - now));
            double next = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, now);
            Assert.Equal(FreshLaunches(l, endUT, 1)[0], next, 1);
        }

        // catches: the player's own interval cut short at the update, and copies side by side that a loop with a short one flies
        // moved by it: nothing is left out of those, so they have no other timing to go over to.
        [Theory]
        [InlineData(300000.0, false)]
        [InlineData(100000.0, true)]
        public void ThePlayersOwnInterval_HoldsAcrossTheUpdate(double interval, bool overlap)
        {
            LoopFlight l = Play(LongStayAtB());
            l.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            l.Mission.LoopIntervalSeconds = interval;
            GhostPlaybackLogic.LoopUnit then = RanBefore(l).Unit.At(0.0);
            Assert.Equal(overlap, GhostPlaybackLogic.OverlapsItself(then));
            List<LaunchTable.Launch> old = LaunchTable.First(then, 6);
            double now = old[2].UT + 0.4 * LongStay;
            l = UpdatedAt(l, now);
            if (overlap)
            {
                Assert.Null(l.Unit.EarlierRun);
                Assert.Equal(old.Select(x => x.UT), LaunchTable.First(l.Unit, 6).Select(x => x.UT));
                return;
            }
            double next = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, now);
            Assert.InRange(next, old[2].UT + interval, old[2].UT + interval + Beat(PidOf(l, 0), PidOf(l, 1)) + 1.0);
        }

        // catches: a loop from before 1.0.6 whose ship is taken off its way at the later date: the run in the air there is the
        // one of its time, also when that is still the one 1.0.6 finished.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WithTwoUpdates_TheRunInTheAirAtTheLastOneIsFinished(bool inOneRun)
        {
            LoopFlight l = Play(LongStayAtB());
            // Asked for more often than that, 1.0.5 flew copies side by side, which have no one run to finish.
            l.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            l.Mission.LoopIntervalSeconds = Math.Ceiling(l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            GhostPlaybackLogic.LoopUnit first;
            using (ParsekLog.SuppressScope())
                Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                    l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, l.Mode, false, out first));
            double flown = GhostPlaybackLogic.NextLoopLaunchUT(first, l.Mission.LoopAnchorUT + LongStay), before = flown + 0.1 * LongStay;
            l.Mission.LoopTrueWindowsFromUT = before;
            // At(0) is the first run of the chain, that of 1.0.5.
            GhostPlaybackLogic.LoopUnit then = RanBefore(l).Unit.EarlierRun.Unit;
            Assert.NotNull(then.EarlierRun);
            // By the clock of 1.0.6: the older run until it is over, then its own.
            double launch = flown;
            if (!inOneRun)
            {
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(first, before, out _, out double overUT));
                launch = GhostPlaybackLogic.NextLoopLaunchUT(then, overUT + 1.0);
            }
            double now = launch + 0.4 * LongStay;
            GhostPlaybackLogic.LoopUnit flying = inOneRun ? first : then;
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(flying, now, out double launchUT, out double endUT));
            Assert.Equal(launch, launchUT, 3);
            l.SetUnit(flying);
            double[] at = { now, now + 0.2 * LongStay, endUT - 1.0 };
            Vector3d[] was = at.Select(t => PlaceAt(l, t)).ToArray();

            l = UpdatedAt(l, now);
            for (int i = 0; i < at.Length; i++)
                Assert.True((PlaceAt(l, at[i]) - was[i]).magnitude < 1.0, "moved at " + F(at[i] - now));
            Assert.Equal(launch, GhostPlaybackLogic.LastLoopLaunchUT(l.Unit, now), 3);
            Assert.Equal(FreshLaunches(l, Math.Max(endUT, launch + l.Mission.LoopIntervalSeconds), 1)[0], GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, now), 3);
        }

        private static void RestampAt(Mission mission, double clockUT)
        {
            MissionStore.ResetForTesting();
            try
            {
                mission.LoopPlayback = true;
                MissionTrueWindowsTests.Store(mission);
                MissionStore.RestampLoopsAheadOfClock(clockUT, false, "test");
            }
            finally { MissionStore.ResetForTesting(); }
        }

        // catches: a loop that waits for days after a station was pushed while its ship was up, as long as the recorded run lasts,
        // though the ship is back after hours; and that ship moved on its way.
        [Fact]
        public void AfterAStationIsPushed_TheNextShipLeavesWhenThisOneIsBack()
        {
            LoopFlight l = Play(LongStayAtB());
            LaunchTable.Launch third = LaunchTable.First(l.Unit, 3)[2];
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, third.UT + 100.0, out _, out double endUT));
            double now = third.UT + 0.3 * (endUT - third.UT);
            Vector3d was = PlaceAt(l, now);
            world.PushStationsAlong(60.0, PidOf(l, 0));
            world.ClockUT = now;
            l.BuildAgain(now);
            Assert.NotNull(GridOf(l));
            Assert.True((PlaceAt(l, now) - was).magnitude < 5.0);
            double next = LaunchTable.First(l.Unit, 1, now + 1.0)[0].UT;
            Assert.InRange(next, endUT - 1.0, endUT + 2.0 * Beat(PidOf(l, 0), PidOf(l, 1)));
        }

        // The flight of LongStayAtB with a second ship let go on the way to B: it stays on that orbit, or burns there some
        // hours into the docked stay.
        private LoopFlight PlayWithAMate(bool burns, out double burnUT)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, LongStayAtB());
            List<BranchPoint> points = f.Tree.BranchPoints.Where(b => b.Type == BranchPointType.Dock || b.Type == BranchPointType.Undock).OrderBy(b => b.UT).ToList();
            BranchPoint dock = points.First(b => b.Type == BranchPointType.Dock && b.UT > points[0].UT + 10.0), undock = points.First(b => b.UT > dock.UT);
            double letGoUT = 0.5 * (points[0].UT + dock.UT);
            List<Recording> mate = LandingCompanionTests.LetGo(f, letGoUT);
            LandingCompanionTests.StayInOrbit(f, mate, letGoUT + 1.0);
            // By a decoupler: undocked, it would be a port the flight never docked at.
            f.Tree.BranchPoints.Single(b => b.Id == "bp-mate").Type = BranchPointType.JointBreak;
            burnUT = dock.UT + 0.1 * (undock.UT - dock.UT);
            if (burns)
            {
                Recording last = mate.Last(m => f.Committed.Contains(m));
                OrbitSegment on = last.OrbitSegments[last.OrbitSegments.Count - 1], after = on;
                on.endUT = after.startUT = burnUT;
                after.semiMajorAxis += 50e3;
                last.OrbitSegments[last.OrbitSegments.Count - 1] = on;
                last.OrbitSegments.Add(after);
                TrackSection track = last.TrackSections[last.TrackSections.Count - 1];
                track.checkpoints[track.checkpoints.Count - 1] = on;
                track.checkpoints.Add(after);
            }
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.True(GridOf(l) != null, string.Join("\n", log.Where(x => x.Contains("MissionLoopUnit"))));
            return l;
        }

        // catches: a ship the first one left in orbit before the long stay that jumps along its orbit when docked time is left out.
        [Fact]
        public void AShipLeftInOrbit_FliesOnWhileDockedTimeIsLeftOut()
        {
            LoopFlight l = PlayWithAMate(false, out _);
            LaunchTable.Launch third = LaunchTable.First(l.Unit, 3)[2];
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, third.UT + 100.0, out _, out double endUT));
            Assert.True(endUT - third.UT < 0.5 * LongStay, F(endUT - third.UT));
            const double step = 20.0;
            // Nothing up there flies faster than this.
            double most = 2500.0 * step;
            Vector3d Centre(double ut) => world.SurfacePos("Kerbin", 90.0, 0.0, -600e3, ut);
            List<Vector3d> At(double ut) => PlacesAt(l, ut).Select(p => p - Centre(ut)).ToList();
            List<Vector3d> before = At(third.UT + 1.0);
            int two = 0;
            for (double t = third.UT + 1.0 + step; t < endUT - 1.0; t += step)
            {
                List<Vector3d> now = At(t);
                two += now.Count > 1 ? 1 : 0;
                foreach (Vector3d place in now)
                    Assert.True(before.Min(x => (x - place).magnitude) < most, "a ship jumps at " + F(t - third.UT) + " of " + F(endUT - third.UT));
                before = now;
            }
            Assert.True(two > 100, two + " steps with both");
        }

        // catches: docked time left out while another ship of the mission burns, which nobody then sees.
        [Fact]
        public void WhileAnotherShipBurns_NoDockedTimeIsLeftOut()
        {
            LoopFlight l = PlayWithAMate(true, out double burnUT);
            int cut = 0;
            for (int k = 1; k <= 20; k++)
            {
                Assert.True(GridOf(l).TryReadLaunch(k, out LowOrbitMeeting.Launch launch));
                foreach (PathChange c in launch.Changes)
                {
                    cut += c.Seconds < 0.0 ? 1 : 0;
                    Assert.False(c.Seconds < 0.0 && c.AtUT < burnUT, F(c.AtUT) + " " + F(c.Seconds));
                }
            }
            Assert.True(cut > 0, "nothing is left out at all");
        }

        // catches: a launch that comes back from the save without its docked wait, or with one the recording has no place for.
        [Fact]
        public void ALaunch_IsReadBackAsItWasSaved()
        {
            TurnedStationsLaunch grid = GridOf(Play(Stations(150, 400, 900)));
            LowOrbitMeeting.Launch launch = null;
            for (int k = 1; launch?.ToWaits() == null; k++)
                Assert.True(k < 20 && grid.TryReadLaunch(k, out launch));
            LadderWait[] waits = launch.ToWaits();
            LowOrbitMeeting.Launch again = grid.Restore(launch.LeavesAfterSeconds, null, waits, out string problem);
            Assert.Null(problem);
            Assert.Equal(launch.LeavesAfterSeconds, again.LeavesAfterSeconds);
            Assert.Equal(launch.ExtraSeconds, again.ExtraSeconds, 6);
            Assert.Equal(grid.StepOf(launch.LeavesAfterSeconds, launch.ArrivesAfterSeconds), grid.StepOf(again.LeavesAfterSeconds, again.ArrivesAfterSeconds));

            // The place hangs on the station's lap as it was read then: any instant of that stay is the one it waited at.
            double at = waits[0].AtUT;
            waits[0].AtUT = at + 1.0;
            again = grid.Restore(launch.LeavesAfterSeconds, null, waits, out problem);
            Assert.Null(problem);
            Assert.Equal(at + 1.0, again.Changes[0].AtUT);
            foreach (double off in new[] { -5000.0, 5000.0 })
            {
                waits[0].AtUT = at + off;
                Assert.Null(grid.Restore(launch.LeavesAfterSeconds, null, waits, out problem));
                Assert.Contains(StationLadder.WaitPlaceGone, problem);
            }
            waits[0].AtUT = at;
            waits[0].Kind = WaitKind.CoastLaps;
            Assert.Null(grid.Restore(launch.LeavesAfterSeconds, null, waits, out problem));
        }

        // catches: a turned path taken where it fits its stations more rarely than the recorded one, so that a loop between
        // tilted or stretched stations would launch less often than before.
        [Theory]
        [InlineData(10.0, 0.0)]
        [InlineData(double.NaN, 0.05)]
        public void WhereATurnFitsMoreRarely_TheLoopKeepsItsTiming(double inc, double e)
        {
            LoopFlight l = Play(Stop.Station("A", "Kerbin", 150e3, inc, e), Stop.Station("B", "Kerbin", 400e3, inc));
            Assert.Null(GridOf(l));
            Assert.Contains(log, x => x.Contains("waits for its stations at their recorded places: a turned path fits its stations more rarely"));
        }

        // catches: a loop that stops, or changes its launches, when the player moves or loses one of its stations.
        [Theory]
        [InlineData(0, true)]
        [InlineData(1, true)]
        [InlineData(0, false)]
        [InlineData(1, false)]
        [InlineData(2, false)]
        public void WithAStationMovedOrGone_TheLaunchesStay(int which, bool moved)
        {
            LoopFlight l = Play(Stations(150, 400, 900));
            uint pid = PidOf(l, which);
            List<double> was = LaunchTable.First(l.Unit, 6).Select(x => x.UT).ToList();
            double now = was[1] + 100.0;
            OrbitSegment higher = world.StationOrbit(pid);
            world.RemoveStation(pid);
            if (moved)
            {
                higher.semiMajorAxis += 5e4;
                world.AddStation(pid, null, "moved", higher);
            }
            world.ClockUT = now;
            l.BuildAgain(now);
            Assert.True(l.Refusal == null, l.Refusal);
            List<double> then = LaunchTable.First(l.Unit, 4, now).Select(x => x.UT).ToList();
            Assert.True(then.Zip(was.Skip(2), (a, b) => Math.Abs(a - b)).Max() < 0.1,
                string.Join(" ", was.Select(F)) + "\n" + string.Join(" ", then.Select(F)));
        }

        // ---- made-up orbits ----

        private static StationLiveOrbit Orbit(double altitude, double inclination = 0.0, double e = 0.0)
            => new StationLiveOrbit
            {
                Found = true, LaunchGuid = "g", Packed = true, BodyGravParameter = StationMeetingPointTests.KerbinMu,
                BodyRadius = StationMeetingPointTests.KerbinRadius,
                Elements = new OrbitSegment
                {
                    bodyName = "Kerbin", semiMajorAxis = StationMeetingPointTests.KerbinRadius + altitude, eccentricity = e,
                    inclination = inclination, longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 25.0, meanAnomalyAtEpoch = 0.7, epoch = 100.0,
                },
            };

        private static StationTurn Turn(StationLiveOrbit o)
        {
            StationTurn t = StationTurn.TryBuild(o, default(StationMeetingPoint), 0.0, 5000.0, out string reason);
            Assert.True(t != null, reason);
            return t;
        }

        // catches: a turn the wrong way for a station that goes round westward, one that forgets whole laps, and one read
        // off the ground's own turn.
        [Theory]
        [InlineData(0.0, 1.0)]
        [InlineData(180.0, -1.0)]
        public void ALevelRoundStation_TakesTheShipAlong_AnywhereOnItsOrbit(double inclination, double way)
        {
            StationTurn t = Turn(Orbit(150e3, inclination));
            foreach (double laps in new[] { 0.0, 0.3, 0.5, 1.0, 7.8, 400.25 })
            {
                double offset = laps * t.PeriodSeconds;
                Assert.Equal(way * laps * Tau, t.Radians(offset), 5);
                Assert.True(t.TakesTheShipAlong(offset));
                Assert.Equal(way * KerbinDay / t.PeriodSeconds, t.ShareOfTheGround(offset, KerbinDay), 5);
            }
        }

        // catches: a path that jumps by a whole turn from one launch to the next where the station is half a lap off its recorded place.
        [Theory]
        [InlineData(0.5)]
        [InlineData(-0.5)]
        [InlineData(1.5)]
        public void AStationHalfALapAhead_TurnsThePathWithoutAJump(double lapsAhead)
        {
            StationLiveOrbit o = Orbit(150e3, 0.0, 0.02);
            double lap = Turn(o).PeriodSeconds;
            StationTurn t = StationTurn.TryBuild(o, default(StationMeetingPoint), lapsAhead * lap, 5000.0, out string reason);
            Assert.True(t != null, reason);
            for (int k = 0; k < 400; k++)
                Assert.InRange(t.Radians((k + 1) * 0.01 * lap) - t.Radians(k * 0.01 * lap), 0.0, 0.03 * Tau);
        }

        // catches: a ship that leaves a tilted or stretched station from where the station is not.
        [Theory]
        [InlineData(10.0, 0.0)]
        [InlineData(0.0, 0.05)]
        public void ATiltedOrStretchedStation_TakesTheShipAlong_AtItsRecordedPlaceAlone(double inclination, double e)
        {
            StationTurn t = Turn(Orbit(150e3, inclination, e));
            Assert.True(t.TakesTheShipAlong(3.0 * t.PeriodSeconds));
            Assert.False(t.TakesTheShipAlong(3.25 * t.PeriodSeconds));
        }

        [Fact]
        public void AStationWithNoOrbitRoundTheAxis_HasNoTurn()
        {
            StationLiveOrbit gone = Orbit(150e3), landed = Orbit(150e3), leaves = Orbit(150e3);
            gone.Found = false;
            landed.OnSurface = true;
            leaves.Elements.eccentricity = 1.2;
            foreach (StationLiveOrbit o in new[] { gone, landed, leaves })
            {
                Assert.Null(StationTurn.TryBuild(o, default(StationMeetingPoint), 0.0, 5000.0, out string reason));
                Assert.Contains("no orbit to read", reason);
            }
            Assert.Null(StationTurn.TryBuild(Orbit(150e3), default(StationMeetingPoint), double.NaN, 5000.0, out _));
        }

        // catches: the two laps taken for unrelated, where 2 to 3 line up every other lap or never.
        [Theory]
        [InlineData(2000.0, 3000.0, 10.0, 6000.0)]
        [InlineData(2000.0, 4000.0, 10.0, 4000.0)]
        [InlineData(3000.0, 3000.0, 10.0, 3000.0)]
        [InlineData(2000.0, 3000.0, 6000.0, 2000.0)]
        public void TheLineUpsOfTwoStations_AreCounted(double first, double next, double window, double every)
            => Assert.InRange(TurnedStationsLaunch.UnturnedMeanGapSeconds(first, next, window), every, every * 1.001);

        // catches: launches counted that find the ship still on its way.
        [Theory]
        [InlineData(5000.0, 6000.0)]
        [InlineData(6500.0, 12000.0)]
        public void ALineUpWithTheShipStillAway_IsNotCounted(double spacing, double every)
            => Assert.InRange(TurnedStationsLaunch.UnturnedMeanGapSeconds(2000.0, 3000.0, 10.0, spacing), 0.999 * every, 1.001 * every);

        [Fact]
        public void TwoUnrelatedLaps_LineUpAsOftenAsTheWindowIsWide()
            => Assert.InRange(TurnedStationsLaunch.UnturnedMeanGapSeconds(2000.0, 2000.0 * Math.PI, 100.0), 0.98 * 125663.7, 1.02 * 125663.7);
    }
}
