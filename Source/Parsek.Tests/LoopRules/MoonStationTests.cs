using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights to a station round the planet's own moon (<see cref="MoonMeeting"/>): what the two matrices do not
    /// say of them, which hold the docks, the ground and the edges to the metre. When they launch and how long
    /// they wait, that the map shows them where the flight scene does, and what becomes of a ship or a stage left
    /// in the low orbit they wait in.
    /// </summary>
    [Collection("Sequential")]
    public class MoonStationTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public MoonStationTests(ITestOutputHelper output)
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

        private LoopFlight Play(string name, bool route)
        {
            LoopFlight l = name.EndsWith("-recorded", StringComparison.Ordinal)
                ? LoopFlight.Fixture(world, name, name.StartsWith("interbody", StringComparison.Ordinal) ? "02382fcd" : null) : null;
            l = l == null ? ForgedFlights.Play(world, name, route) : route ? l.AsRoute() : l.Loop();
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static MoonMeeting Meeting(LoopFlight l)
        {
            var meeting = l.Unit.RelaunchSchedule?.LadderGrid as MoonMeeting;
            Assert.True(meeting != null, "not timed to the station: " + l.Unit.RelaunchSchedule?.LadderGrid);
            return meeting;
        }

        private static LadderLaunch LaunchOf(LoopFlight l, long cycle)
        {
            Assert.True(l.Unit.RelaunchSchedule.TryGetLadderLaunch(cycle, out LadderLaunch launch));
            return launch;
        }

        // ------------------------------------------------------------------ when

        /// <summary>Each launch is timed to the station to a fraction of a second, one ship at a time, and what is left
        /// over waits less than one lap in the low orbit. Never is a launch more than a few of the moon's months after the last.</summary>
        [Theory]
        [InlineData("interbody-route-recorded", 13.0)]
        [InlineData("minmus-station-recorded", 50.0)]
        [InlineData("kerbin-ground-mun-station", 7.0)]
        [InlineData("kerbin-ground-minmus-station", 50.0)]
        [InlineData("kerbin-station-mun-station", 7.0)]
        [InlineData("kerbin-station-minmus-station", 70.0)]
        [InlineData("kerbin-station-mun-base", 3.0)]
        [InlineData("kerbin-station-minmus-base", 15.0)]
        public void EveryLaunch_WaitsLessThanALap_AndIsOnTime(string name, double longestDays)
        {
            foreach (bool route in new[] { false, true })
            {
                LoopFlight l = Play(name, route);
                MoonMeeting meeting = Meeting(l);
                double span = l.Unit.SpanEndUT - l.Unit.SpanStartUT, last = double.NaN, lastExtra = 0.0, longest = 0.0;
                for (long c = 0; c < 12; c++)
                {
                    LadderLaunch at = LaunchOf(l, c);
                    Assert.InRange(at.DestinationErrorSeconds, -1e-3, 1e-3);
                    double wait = at.Circling?.Seconds ?? 0.0;
                    // Against the ground, which goes on turning under the orbit, a lap takes a little longer.
                    Assert.InRange(wait, 0.0, 1.2 * 2.0 * Math.PI / Math.Abs(meeting.OutWay.LowOrbit.Rate));
                    Assert.Equal(0.0, at.Circling?.DeltaV ?? 0.0);
                    if (c > 0)
                        Assert.True(at.LaunchUT - last >= span + lastExtra - 1.0, string.Format(IC, "two at once: launch {0} after {1:F1} s, the run before took {2:F1} s", c, at.LaunchUT - last, span + lastExtra));
                    longest = c > 0 ? Math.Max(longest, at.LaunchUT - last) : longest;
                    last = at.LaunchUT;
                    lastExtra = at.Meeting.ExtraSeconds;
                }
                output.WriteLine(string.Format(IC, "{0} route={1} longest gap {2:F1} days", name, route, longest / 21600.0));
                Assert.InRange(longest / 21600.0, 0.0, longestDays);
                LoopFlight.ResetProduct();
            }
        }

        // ------------------------------------------------------------------ the map

        /// <summary>The marker of the ship on the map stands where the ship is drawn in flight: before the wait, in it
        /// and after it.</summary>
        [Theory]
        [InlineData("minmus-station-recorded", false)]
        [InlineData("interbody-route-recorded", true)]
        [InlineData("kerbin-ground-mun-station", false)]
        [InlineData("kerbin-ground-minmus-station", true)]
        public void TheMap_ShowsTheShipWhereItFlies(string name, bool route)
        {
            LoopFlight l = Play(name, route);
            MoonMeeting meeting = Meeting(l);
            var probe = new ReplayProbe(l);
            double leave = meeting.OutWay.LowOrbit.LeaveUT, start = l.Unit.SpanStartUT;
            int inWait = 0, before = 0, after = 0;
            for (long c = 0; c < 2; c++)
            {
                LadderLaunch at = LaunchOf(l, c);
                double begins = at.LaunchUT + leave - start, wait = at.Circling.Seconds, ends = at.LaunchUT + l.Unit.SpanEndUT - start + wait;
                // Up to the station's own neighbourhood, where the flight scene draws the ship on the live station.
                double until = begins + wait + 0.9 * (ends - begins - wait);
                IEnumerable<double> times = Enumerable.Range(1, 40).Select(k => at.LaunchUT + (begins - at.LaunchUT) * k / 41.0)
                    .Concat(Enumerable.Range(0, 41).Select(k => begins + 0.5 + (wait - 1.0) * k / 40.0))
                    .Concat(Enumerable.Range(1, 60).Select(k => begins + wait + (until - begins - wait) * k / 60.0));
                foreach (double live in times)
                {
                    List<ProbeGhost> flown = probe.Flight(live).Where(g => g.Placed && g.Cycle == c
                        && l.Committed[g.Member].VesselPersistentId == meeting.OutWay.LowOrbit.Ship).ToList();
                    Assert.True(flown.Count > 0, "no ship at " + (live - at.LaunchUT).ToString("R", IC));
                    foreach (ProbeGhost g in flown)
                    {
                        if (!probe.Map(g.Member, live, out ProbeGhost m) || !m.Placed || m.Body != g.Body)
                            continue;
                        double off = (m.Pos - g.Pos).magnitude;
                        Assert.True(off < 10.0, string.Format(IC, "{0:F1} m off, {1:F1} s after the launch, {2:F1} s after the wait began, at {3}",
                            off, live - at.LaunchUT, live - begins, g.Body));
                        if (live < begins) before++;
                        else if (live < begins + wait) inWait++;
                        else after++;
                    }
                }
            }
            output.WriteLine(before + " " + inWait + " " + after);
            Assert.True(before > 20 && inWait > 70 && after > 40, before + " " + inWait + " " + after);
        }

        /// <summary>A line on the map stays put through a launch: what was flown before the wait keeps its turn while the ship is
        /// past it, and what comes after it is drawn at its own while the ship is still on its way there.</summary>
        [Theory]
        [InlineData("minmus-station-recorded")]
        [InlineData("kerbin-ground-mun-station")]
        public void EveryLine_KeepsItsPlaceWhileTheShipFliesOn(string name)
        {
            LoopFlight l = Play(name, false);
            MoonMeeting meeting = Meeting(l);
            LadderLaunch at = LaunchOf(l, 0);
            double leave = meeting.OutWay.LowOrbit.LeaveUT, start = l.Unit.SpanStartUT, wait = at.Circling.Seconds;
            double begins = at.LaunchUT + leave - start;
            var cache = new LoopTurnBackBodiesCache();
            int early = 0, late = 0;
            foreach (int m in l.Unit.MemberIndices.Where(i => l.Committed[i].VesselPersistentId == meeting.OutWay.LowOrbit.Ship))
                foreach (OrbitSegment seg in l.Committed[m].OrbitSegments)
                {
                    var turns = new List<double>();
                    // The head well before the wait, twice in it, just after it and near the end.
                    foreach ((double live, double head) in new[]
                    {
                        (begins - 60.0, leave - 60.0), (begins + 0.3 * wait, leave), (begins + 0.9 * wait, leave),
                        (begins + wait + 60.0, leave + 60.0), (begins + wait + 5000.0, leave + 5000.0),
                    })
                    {
                        LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(m, live, head, l.Committed, l.Units, cache);
                        turns.Add(GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(l.Committed[m], seg, live - head, back));
                        BodyFixedTurn leg = back.For(seg.startUT).BodyFixedShiftFor(seg.bodyName);
                        // The samples beside an orbit turn with it: seconds of the body's ground.
                        double later = back.For(seg.startUT).ReplayOffsetSeconds;
                        Assert.InRange(leg.Seconds - later - turns.Last(), -1e-3, 1e-3);
                    }
                    double expected = seg.startUT <= leave ? at.LaunchUT - start : at.LaunchUT - start + wait;
                    double share = seg.startUT <= leave ? 1.0 : meeting.PathTurn.ShareAt(seg.bodyName, expected);
                    Assert.All(turns, t => Assert.InRange(t + expected * share, -1e-3, 1e-3));
                    if (seg.startUT <= leave) early++;
                    else late++;
                }
            Assert.True(early > 0 && late > 0, early + " " + late);
        }

        // Where the flight scene and the map draw the ship all through its first launches; those that come within a
        // station's neighbourhood are drawn on the live one and left out.
        private void SameOnTheMap(LoopFlight l, int least)
        {
            var probe = new ReplayProbe(l);
            int both = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(l.Unit, 3))
                for (int k = 1; k < 300; k++)
                {
                    double live = launch.UT + Math.Min(launch.EndUT - launch.UT, 1.1 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT)) * k / 300.0;
                    foreach (ProbeGhost g in probe.Flight(live).Where(g => g.Placed && g.Beside == 0u && g.Approach == StationApproachStretch.None))
                    {
                        if (!probe.Map(g.Member, live, out ProbeGhost m) || !m.Placed || m.Body != g.Body)
                            continue;
                        double off = (m.Pos - g.Pos).magnitude;
                        Assert.True(off < 20.0, string.Format(IC, "'{0}' {1:F1} m off at {2}, recorded at {3:F1}, launch at {4:F1}",
                            l.Committed[g.Member].VesselName, off, g.Body, g.ReplayUT, launch.UT));
                        both++;
                    }
                }
            output.WriteLine(both + " places");
            Assert.True(both > least, both + " places");
        }

        // catches: the second piece of a coast flown longer turned like the first, 100 km off before the dock.
        [Theory]
        [InlineData("kerbin-station-mun-station")]
        [InlineData("kerbin-station-minmus-station")]
        [InlineData("mun-station-kerbin-station")]
        [InlineData("minmus-base-kerbin-station")]
        [InlineData("mun-station-minmus-station")]
        [InlineData("minmus-station-mun-station")]
        [InlineData("laythe-base-vall-station")]
        public void TheMap_ShowsAShipOnACoastFlownLonger(string name)
        {
            LoopFlight l = Play(name, true);
            Meeting(l);
            SameOnTheMap(l, 500);
        }

        /// <summary>The orbits a launch flies are drawn where they are flown, wherever on its way the ship is.</summary>
        [Theory]
        [InlineData("kerbin-station-mun-station")]
        [InlineData("mun-station-kerbin-station")]
        [InlineData("minmus-base-kerbin-station")]
        [InlineData("mun-station-minmus-station")]
        [InlineData("minmus-station-mun-station")]
        [InlineData("laythe-base-vall-station")]
        public void EveryLineOfACoastFlownLonger_StaysInItsPlace(string name)
        {
            LoopFlight l = Play(name, true);
            Meeting(l);
            LaunchTable.Launch launch = LaunchTable.First(l.Unit, 2).Last();
            var cache = new LoopTurnBackBodiesCache();
            int lines = 0;
            foreach (int m in l.Unit.MemberIndices)
            {
                var turns = new Dictionary<double, List<double>>();
                for (int k = 1; k < 40; k++)
                {
                    double live = launch.UT + Math.Min(launch.EndUT - launch.UT, 1.1 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT)) * k / 40.0;
                    if (!GhostPlaybackLogic.TryComputeUnitLoopUT(l.Unit, live, out double head, out _))
                        continue;
                    LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(m, live, head, l.Committed, l.Units, cache);
                    foreach (OrbitSegment seg in GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                        m, l.Committed[m].RecordingId, l.Committed[m].OrbitSegments, live, l.Units))
                    {
                        if (!turns.TryGetValue(seg.startUT, out List<double> at))
                            turns[seg.startUT] = at = new List<double>();
                        at.Add(GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(l.Committed[m], seg, live - head, back));
                    }
                }
                foreach (KeyValuePair<double, List<double>> t in turns)
                    Assert.True(t.Value.Max() - t.Value.Min() < 1e-2, string.Format(IC, "'{0}' at {1:F1}: turned by {2:F2} to {3:F2} s",
                        l.Committed[m].VesselName, t.Key, t.Value.Min(), t.Value.Max()));
                lines += turns.Count;
            }
            Assert.True(lines > 2, lines + " lines");
        }

        // So steep that the ship waits for the Mun to be back where it was, and flies the rest of the recorded coast after its burn.
        private const string SteepStation = "Mun station to a Kerbin station at 60 degrees";

        /// <summary>The map's own check compares the drawn orbit with the recorded leg turned like the piece the launch
        /// flies. FFL-64's first flight: the rest of a coast that is flown longer was measured against the whole coast,
        /// which begins on the moon's part of the path, and read as 231 to 397 km off all the way.</summary>
        [Theory]
        [InlineData("kerbin-station-mun-station", 0)]
        [InlineData("mun-station-kerbin-station", 0)]
        [InlineData("mun-station-minmus-station", 0)]
        [InlineData("minmus-station-mun-station", 0)]
        [InlineData("laythe-base-vall-station", 0)]
        [InlineData(SteepStation, 100)]
        public void TheMapsCheck_TurnsTheRecordedLegLikeTheLineItMeasures(string name, int leastOnARest)
        {
            LoopFlight l = name != SteepStation ? Play(name, true) : ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Station("M", "Mun", 20e3), Stop.Station("K", "Kerbin", 150e3, 60.0)), true);
            Meeting(l);
            GhostMapPresence.NoteMapLoopUnits(l.Units);
            int checkedAt = 0, onARest = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(l.Unit, 3))
                foreach (int m in l.Unit.MemberIndices)
                    for (int k = 1; k < 300; k++)
                    {
                        double live = launch.UT + Math.Min(launch.EndUT - launch.UT, 1.1 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT)) * k / 300.0;
                        Recording rec = l.Committed[m];
                        double ut = GhostPlaybackLogic.ResolveTrackingStationSampleUT(m, rec.StartUT, rec.EndUT, live, l.Units, out bool hidden);
                        OrbitSegment? covering = hidden ? null : TrajectoryMath.FindOrbitSegment(MapRenderProbe.DrawnLegs(rec), ut);
                        OrbitSegment? drawn = hidden ? null : TrajectoryMath.FindOrbitSegment(TrajectoryMath.CoalesceSameOrbitFragments(
                            GhostMapPresence.ResolveEffectiveMapOrbitSegments(m, rec.RecordingId, rec.OrbitSegments, live, l.Units)), ut);
                        // Another orbit than the recorded one is not this check's to measure.
                        if (!covering.HasValue || !drawn.HasValue || !MapRenderProbe.AreSameConicElements(drawn.Value, covering.Value))
                            continue;
                        world.StandAt(live, covering.Value.bodyName);
                        CelestialBody body = world[covering.Value.bodyName];
                        OrbitSegment line = GhostPlaybackLogic.TurnMapTailSegment(rec, drawn.Value, live - ut, body, "test",
                            GhostMapPresence.ResolveMapConicTurnBack(m, drawn.Value, live - ut));
                        OrbitSegment reference = MapRenderProbe.CoveringAsDrawn(rec, m, covering.Value, ut, live - ut, body);
                        double off = Math.Abs(line.longitudeOfAscendingNode - reference.longitudeOfAscendingNode) % 360.0;
                        Assert.True(Math.Min(off, 360.0 - off) < 1e-4, string.Format(IC, "'{0}' at {1:F1}: the line stands at {2:F4}, the check at {3:F4}",
                            rec.VesselName, ut, line.longitudeOfAscendingNode, reference.longitudeOfAscendingNode));
                        checkedAt++;
                        if (drawn.Value.startUT > covering.Value.startUT + 1.0)
                            onARest++;
                    }
            output.WriteLine(checkedAt + " places, " + onARest + " on the rest of a coast");
            Assert.True(checkedAt > 30 && onARest >= leastOnARest, checkedAt + " places, " + onARest + " on the rest of a coast");
        }

        /// <summary>A coast that is flown longer or shorter is one orbit read on two clocks, and the map joins equal orbits
        /// before it draws them: joined, the ship is drawn where it would be without the change. FFL-66's first flight:
        /// 186 km behind at the Mun's edge.</summary>
        [Theory]
        [InlineData("kerbin-ground-station-mun-station")]
        [InlineData("mun-station-kerbin-station")]
        [InlineData("kerbin-station-mun-station")]
        [InlineData("minmus-base-kerbin-station-and-back")]
        [InlineData("mun-station-minmus-station")]
        [InlineData("minmus-station-mun-station")]
        [InlineData("laythe-base-vall-station")]
        public void ACoastFlownLongerOrShorter_IsDrawnOnTheMapWhereTheShipIs(string name)
        {
            LoopFlight l = Play(name, false);
            MoonTurn moon = ((LowOrbitMeeting)l.Unit.RelaunchSchedule.LadderGrid).Moon;
            int stretched = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(l.Unit, 8))
            {
                Assert.True(l.Unit.Launches.TryGetAimedLaunch(launch.Cycle, out _, out MoonLaunch flown));
                foreach (int m in l.Unit.MemberIndices)
                {
                    Recording rec = l.Committed[m];
                    if (!moon.TryGetAimedSegments(rec.RecordingId, rec.OrbitSegments, flown, out List<OrbitSegment> aimed, out _))
                        continue;
                    List<OrbitSegment> joined = TrajectoryMath.CoalesceSameOrbitFragments(aimed);
                    foreach (OrbitSegment piece in aimed.Where(p => p.isAimedCoast))
                    {
                        double ut = 0.5 * (piece.startUT + piece.endUT);
                        double off = (Place(piece, ut) - Place(TrajectoryMath.FindOrbitSegment(joined, ut).Value, ut)).magnitude;
                        Assert.True(off < 1.0, string.Format(IC, "launch {0} '{1}' at {2:F1}: drawn {3:F0} m off", launch.Cycle, rec.VesselName, ut, off));
                    }
                    // One orbit on two clocks. The two orbits are computed apart and may differ in the last digit.
                    for (int i = 1; i < aimed.Count; i++)
                        if (aimed[i - 1].isAimedCoast && aimed[i].isAimedCoast && aimed[i - 1].bodyName == aimed[i].bodyName
                            && aimed[i - 1].aimedClockSeconds != aimed[i].aimedClockSeconds
                            && Math.Abs(aimed[i - 1].semiMajorAxis - aimed[i].semiMajorAxis) < 1.0)
                            stretched++;
                }
            }
            output.WriteLine(stretched + " coasts in two pieces");
            Assert.True(stretched >= 4, stretched + " coasts in two pieces");
        }

        private Vector3d Place(OrbitSegment s, double ut)
            => new Orbit(s.inclination, s.eccentricity, s.semiMajorAxis, s.longitudeOfAscendingNode, s.argumentOfPeriapsis,
                s.meanAnomalyAtEpoch, s.epoch, world[s.bodyName]).getRelativePositionAtUT(ut);

        // ------------------------------------------------------------------ what is left behind

        // A second ship let go in the low orbit, which stays on it.
        private LoopFlight WithAMate(Action<ForgedFlight, List<Recording>> change = null)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-ground-mun-station");
            FlightForge.Piece park = f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Kerbin");
            List<Recording> mate = LandingCompanionTests.LetGo(f, park.StartUT + 0.5 * (park.EndUT - park.StartUT));
            LandingCompanionTests.StayInOrbit(f, mate, park.EndUT - 60.0);
            change?.Invoke(f, mate);
            return ForgedFlights.Play(world, f, false);
        }

        /// <summary>A ship left in the low orbit goes on round it, at its own speed and in the plane it was left in, before
        /// the wait, through it and after it.</summary>
        [Fact]
        public void AShipLeftInTheLowOrbit_GoesOnRoundIt()
        {
            LoopFlight l = WithAMate();
            MoonMeeting meeting = Meeting(l);
            Assert.True(l.Unit.MemberIndices.Any(i => l.Committed[i].VesselName == "Mate"));
            var probe = new ReplayProbe(l);
            int mate = l.Unit.MemberIndices.Last(i => l.Committed[i].VesselName == "Mate");
            OrbitSegment orbit = l.Committed[mate].OrbitSegments.Last();
            double leave = meeting.OutWay.LowOrbit.LeaveUT, start = l.Unit.SpanStartUT;
            for (long c = 0; c < 3; c++)
            {
                LadderLaunch at = LaunchOf(l, c);
                double later = at.LaunchUT - start, begins = leave + later, wait = at.Circling.Seconds;
                Assert.True(wait > 100.0);
                double turn = 2.0 * Math.PI / world.Bodies.RotationPeriod("Kerbin") * later;
                foreach (double live in new[] { begins - 20.0, begins + 1.0, begins + 0.5 * wait, begins + wait - 1.0, begins + wait + 1.0, begins + wait + 4000.0 })
                {
                    var shown = new List<ProbeGhost>();
                    probe.Member(mate, live, shown);
                    ProbeGhost g = Assert.Single(shown);
                    Assert.True(g.Placed, g.Reason);
                    world.StandAt(live, "Kerbin");
                    Vector3d p = world.OrbitPos(orbit, live - later);
                    var there = new Vector3d(p.x * Math.Cos(turn) - p.y * Math.Sin(turn), p.x * Math.Sin(turn) + p.y * Math.Cos(turn), p.z);
                    double off = (g.Pos - world.BodyPos("Kerbin", live) - there).magnitude;
                    Assert.True(off < 1.0, string.Format(IC, "launch {0}: {1:F1} m off {2:F1} s after the wait began", c, off, live - begins));
                    Assert.True(probe.Map(mate, live, out ProbeGhost m), "not on the map");
                    off = (m.Pos - g.Pos).magnitude;
                    Assert.True(off < 1.0, string.Format(IC, "launch {0}: {1:F1} m off on the map {2:F1} s after the wait began", c, off, live - begins));
                }
            }
        }

        /// <summary>A ship let go on a coast that is flown longer goes on along it, and is on the map where it flies.</summary>
        [Fact]
        public void AShipLeftOnTheCoast_GoesOnAlongIt()
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-oval-orbit-minmus-station");
            FlightForge.Piece coast = f.Pieces.Where(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Kerbin")
                .OrderByDescending(p => p.EndUT - p.StartUT).First();
            List<Recording> mate = LandingCompanionTests.LetGo(f, coast.StartUT + 0.02 * (coast.EndUT - coast.StartUT));
            LandingCompanionTests.StayInOrbit(f, mate, coast.EndUT - 60.0);
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Meeting(l);
            Assert.True(l.Unit.MemberIndices.Any(i => l.Committed[i].VesselName == "Mate"), "the ship let go is not flown");
            SameOnTheMap(l, 1000);
            // What a loop hides once its ship has docked is the flight's own gap (matrix row).
            string[] afterTheDock = { "Parts", "Seen" };
            Assert.All(Situations.Judge(l, RuleAudit.Run(l, 5)), b => Assert.True(Array.IndexOf(afterTheDock, b.Rule.ToString()) >= 0, b.ToString()));
        }

        /// <summary>One that changes its orbit later has nowhere to be while the clock stands: the flight then keeps the launches it
        /// had before.</summary>
        [Fact]
        public void AShipThatDoesMoreThere_KeepsTheFlightFromWaiting()
        {
            LoopFlight l = WithAMate(GoesHigherLater);
            Assert.False(l.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting);
        }

        private static void GoesHigherLater(ForgedFlight f, List<Recording> mate)
        {
            Recording last = mate.Last(r => f.Tree.Recordings.ContainsKey(r.RecordingId));
            OrbitSegment on = last.OrbitSegments.Last(), higher = on;
            double burn = 0.5 * (on.startUT + on.endUT);
            on.endUT = higher.startUT = burn;
            higher.semiMajorAxis *= 1.2;
            last.OrbitSegments[last.OrbitSegments.Count - 1] = on;
            last.OrbitSegments.Add(higher);
            last.TrackSections.Last().checkpoints.Clear();
            last.TrackSections.Last().checkpoints.AddRange(new[] { on, higher });
        }

        /// <summary>A stage dropped on the way up that comes down after the ship left the low orbit would come down beside its place: a
        /// launch that waits leaves it out. One that is down before that is drawn, on its place.</summary>
        [Theory]
        [InlineData(300.0, true)]
        [InlineData(-300.0, false)]
        public void AStageThatComesDownAfterTheWait_IsLeftOut(double afterTheWait, bool leftOut)
        {
            ForgedFlight f = ForgedFlights.Make(world, "kerbin-ground-mun-station");
            Recording ship = LandingCompanionTests.ShipRows(f)[0];
            FlightForge.Piece park = f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast && p.Body == "Kerbin");
            double drop = ship.StartUT + 120.0, down = park.EndUT + afterTheWait;
            var stage = new Recording
            {
                RecordingId = "stage", TreeId = ship.TreeId, VesselName = "Stage", VesselPersistentId = 991u, RecordedVesselGuid = "stage-launch",
                IsDebris = true, ParentAnchorRecordingId = ship.RecordingId, ExplicitStartUT = drop, ExplicitEndUT = down, TerminalStateValue = TerminalState.Destroyed,
                EndpointBodyName = "Kerbin",
            };
            for (double ut = drop; ut <= down; ut += (down - drop) / 20.0)
                stage.Points.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", latitude = 0.0, longitude = 10.0 * (ut - drop) / (down - drop), altitude = 1000.0, rotation = UnityEngine.Quaternion.identity });
            f.Tree.AddOrReplaceRecording(stage);
            f.Committed.Add(stage);
            LoopFlight l = ForgedFlights.Play(world, f, false);
            Meeting(l);
            int index = l.Committed.FindIndex(r => r.RecordingId == "stage");
            Assert.True(l.Unit.MemberIndices.Contains(l.Committed[index].LoopSyncParentIdx), "the stage rides no member");
            Assert.True(LaunchOf(l, 0).Circling != null);
            Assert.Equal(leftOut, l.Unit.Launches.LeavesOutDroppedStage(index, 0));
        }

        // ------------------------------------------------------------------ what it is not for

        private sealed class ChangedWorld : LaunchPlannerTests.ChangedStations, IMoonOrbitSource
        {
            private readonly IMoonOrbitSource moons;
            public ChangedWorld(IBodyInfo of) : base(of) { moons = (IMoonOrbitSource)of; }
            public StationLiveOrbit ReadBodyOrbit(string body) => moons.ReadBodyOrbit(body);
        }

        // catches: a loop that goes on to a base on the moon waiting years for its station, since the docked time at the
        // base can be left out of a run that is timed otherwise. It is played in full here, and the launch stays timed.
        [Fact]
        public void DockedTimeAtABaseAfterTheStation_IsPlayedInFull_AndTheLaunchStaysTimed()
        {
            LoopFlight l = ForgedFlights.Play(world, "kerbin-ground-mun-station-base", false);
            Assert.NotEmpty(l.Mission.StayCutPlan.Cuts);
            Assert.True(l.Unit.LeavesOutBases);
            Assert.True(l.Unit.LoiterCuts == null || l.Unit.LoiterCuts.Count == 0);
            Assert.IsType<MoonMeeting>(l.Unit.RelaunchSchedule.LadderGrid);
            Assert.True(l.Unit.CadenceSeconds < 2.0 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT));
        }

        /// <summary>One change to a flight it takes, and the word it leaves in the log for each.</summary>
        [Fact]
        public void WhatItIsNotFor_IsLeftToTheNextMethod()
        {
            LaunchMethod method = MissionLoopUnitBuilder.LaunchMethods.Single(m => m.Name == "moon-station");
            LaunchPlanRequest Of(Action build) => LaunchPlannerTests.RequestOf(build);
            LaunchPlanRequest taken = Of(() => ForgedFlights.Play(world, "kerbin-ground-mun-station", false));
            void Refuses(string token, LaunchPlannerTests.Change change) => LaunchPlannerTests.Refuses(method, taken, token, change);
            LaunchPlan plan = LaunchPlan.AsRecorded(1.0, 2.0, 3.0);
            Assert.Null(method.Apply(taken, plan));
            Assert.True(plan.PhaseLocked && plan.RelaunchSchedule.LadderGrid is MoonMeeting && plan.CadenceSeconds >= taken.Span);
            Refuses("timed-as-before", (ref LaunchPlanRequest r) => r.Settings = LaunchSettings.For(r.Mission, UnitTiming.Earlier()));
            Refuses("no-destination-station", (ref LaunchPlanRequest r) => r.Extraction.Constraints = new List<PhaseConstraint>());
            Refuses("station-not-locked", (ref LaunchPlanRequest r) => r.StationLock.State = StationLockState.NotMatched);
            Refuses("not-a-planet-and-its-moon", (ref LaunchPlanRequest r) => r.StationLock.Meeting.BodyName = "Kerbin");
            Refuses("station-out-of-reach", (ref LaunchPlanRequest r) =>
                r.Bodies = new ChangedWorld(r.Bodies) { Orbit = o => { o.Elements.inclination = 60.0; return o; } });
            Refuses("no-schedule", (ref LaunchPlanRequest r) => r.ReferenceUT = double.NaN);
            taken.Mission.RouteCarriesLaunchChain = true;
            taken.Mission.RouteLadderBaseDeferred = true;
            Refuses("base-deferred", (ref LaunchPlanRequest r) => r.Settings = LaunchSettings.For(r.Mission));
            LoopFlight.ResetProduct();
            taken = Of(() => WithAMate(GoesHigherLater));
            Refuses("flies-on-beside", (ref LaunchPlanRequest r) => { });
            LoopFlight.ResetProduct();
            taken = Of(() => ForgedFlights.Play(world, "kerbin-station-mun-station", true));
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            Refuses("starts-at-a-station", (ref LaunchPlanRequest r) => r.OriginLock.Match.Class = StationOrbitClass.Moved);
            LoopFlight.ResetProduct();
            taken = Of(() => ForgedFlights.Play(world, "kerbin-ground-station-mun-station", true));
            Assert.Null(method.Apply(taken, LaunchPlan.AsRecorded(1.0, 2.0, 3.0)));
            // From the ground to three stations round the planet, one after the other, and on to the moon.
            LoopFlight.ResetProduct();
            taken = Of(() => ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Kerbin", -0.1, -74.6, 60.0),
                Stop.Station("K", "Kerbin", 200e3), Stop.Station("L", "Kerbin", 300e3), Stop.Station("N", "Kerbin", 500e3), Stop.Station("M", "Mun", 50e3)), true));
            Refuses("not-a-planet-and-its-moon", (ref LaunchPlanRequest r) => { });
        }

        // ------------------------------------------------------------------ what a route pays

        /// <summary>A route that lands on the moon before its station there counts its launches on from the ones it has
        /// flown, as one whose first stop is the station: when a push moves the station a little, no run is paid that never
        /// flew, and none twice.</summary>
        [Theory]
        [InlineData(0.0)]
        [InlineData(30.0)]
        [InlineData(-30.0)]
        [InlineData(100.0)]
        public void ARouteThatLandsBeforeItsStation_PaysEachRunOnce_WhenTheStationIsPushed(double higherMeters)
        {
            const uint StationPid = 2710513000u;
            RouteEventLog.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            try
            {
                ForgedFlight flight = FlightForge.Forge(world, ForgedFlights.FromUT,
                    Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.AtBase("B", "Mun"), Stop.Station("M", "Mun", 50e3));
                flight.Name = "mun-base-station";
                LoopFlight l = ForgedFlights.Play(world, flight, true);
                Assert.True(l.Refusal == null, l.Refusal);
                Meeting(l);
                Assert.Equal(2, l.Route.Stops.Count);
                RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
                RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, env, owed) => new RouteOrchestrator.OriginDebitOutcome
                    { ActualDebited = new Dictionary<string, double>(owed.Resources), OriginVesselPid = 0 };
                RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, env, cycle, stop, completes) => RouteEventLog.Add(
                    new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycle, RouteStopIndex = stop });
                double span = l.Unit.SpanEndUT - l.Unit.SpanStartUT, pushed = l.NowUT + 42.0 * span, until = pushed + 6.0 * span;
                bool told = false;
                for (double ut = l.NowUT; ut < until; ut += 1500.0)
                {
                    if (!told && ut >= pushed)
                    {
                        told = true;
                        world.TellStationsAnewAt(ut);
                        OrbitSegment orbit = world.StationOrbit(StationPid);
                        orbit.semiMajorAxis += higherMeters;
                        world.AddStation(StationPid, "5a7a00010010004e0102030405060708", "M", orbit);
                    }
                    RouteOrchestrator.Tick(ut, new OpenRoute());
                }
                foreach (IGrouping<int, RouteEvent> stop in RouteEventLog.Events
                    .Where(e => e.Type == RouteEventType.RouteCargoDelivered).GroupBy(e => e.RouteStopIndex))
                {
                    List<double> runs = stop.Select(e => e.HistoryUT).OrderBy(x => x).ToList();
                    Assert.True(runs.Count >= 40, "stop " + stop.Key + ": " + runs.Count + " runs");
                    for (int i = 1; i < runs.Count; i++)
                        Assert.True(runs[i] - runs[i - 1] > 0.98 * span, string.Format(
                            IC, "stop {0}: a run at {1:F0} and one {2:F0} s later, of {3:F0} s each", stop.Key, runs[i - 1], runs[i] - runs[i - 1], span));
                }
            }
            finally
            {
                RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
                RouteOrchestrator.DeliveryRowEmitterForTesting = null;
                RouteOrchestrator.OriginDebitApplierForTesting = null;
                RouteEventLog.ResetForTesting();
                Ledger.ResetForTesting();
            }
        }

        // LP-13's first flight (2026-12-24_1308): the ship the player flew nearly on the station's orbit had the station loaded,
        // and every jump in time moved both along it.
        /// <summary>A station moved along its orbit moves no ship that has left: its launch, its wait and its place stay as they
        /// were, before the wait, in it and after it. The launches still to come meet the station where it is now, and none
        /// of them starts in the past.</summary>
        [Theory]
        [InlineData("minmus-station-recorded", 0.5, 1700.0)]
        [InlineData("minmus-station-recorded", 1.5, -1700.0)]
        [InlineData("minmus-station-recorded", 3.0, 400.0)]
        [InlineData("kerbin-ground-mun-station", 0.5, -900.0)]
        [InlineData("kerbin-ground-mun-station", 1.5, 900.0)]
        [InlineData("kerbin-ground-mun-station", 3.0, 30.0)]
        [InlineData("kerbin-station-mun-station", 1.5, 900.0)]
        [InlineData("kerbin-station-mun-station", 3.0, -900.0)]
        [InlineData("kerbin-station-mun-ground-and-back", 0.5, 900.0)]
        [InlineData("kerbin-station-mun-ground-and-back", 1.5, -900.0)]
        [InlineData("kerbin-station-mun-ground-and-back", 3.0, 900.0)]
        public void AShipOnItsWay_FliesOnAsItLeft_WhenItsStationIsMoved(string name, double when, double aheadSeconds)
        {
            LoopFlight l = Play(name, false);
            MoonMeeting meeting = Meeting(l);
            LadderLaunch before0 = LaunchOf(l, 0), before1 = LaunchOf(l, 1);
            double wait = before1.Circling.Seconds, leave = before1.LaunchUT + meeting.OutWay.LowOrbit.LeaveUT - l.Unit.SpanStartUT;
            double rest = l.Unit.SpanEndUT - meeting.OutWay.LowOrbit.LeaveUT;
            // 0.5: on its way up; 1.5: in the middle of the wait; 3: on its way to the moon.
            double now = when < 1.0 ? before1.LaunchUT + when * (leave - before1.LaunchUT)
                : when < 2.0 ? leave + (when - 1.0) * wait : leave + wait + 0.4 * rest;
            Vector3d Place(LoopFlight f, double ut)
            {
                ProbeGhost g = new ReplayProbe(f).Flight(ut).First(x => x.Placed && x.Cycle == 1
                    && f.Committed[x.Member].VesselPersistentId == meeting.OutWay.LowOrbit.Ship);
                return g.Pos;
            }
            var times = new[] { now + 1.0, leave + wait - 1.0, leave + wait + 0.6 * rest }.Where(t => t > now).ToArray();
            Vector3d[] was = times.Select(t => Place(l, t)).ToArray();

            for (int again = 0; again < 3; again++)
            {
                world.PushStationsAlong(aheadSeconds);
                l.BuildAgain(now + again);
                Assert.True(l.Refusal == null, l.Refusal);
                Meeting(l);
                foreach (LadderLaunch old in new[] { before0, before1 })
                {
                    LadderLaunch kept = LaunchOf(l, old.Cycle);
                    Assert.Equal(old.LaunchUT, kept.LaunchUT);
                    Assert.Equal(old.Circling.Seconds, kept.Circling.Seconds);
                }
                for (int i = 0; i < times.Length; i++)
                    Assert.InRange((Place(l, times[i]) - was[i]).magnitude, 0.0, 0.01);
                // It does not slide across to a station it no longer meets.
                if (Math.Abs(aheadSeconds) >= 400.0)
                    Assert.False(l.Unit.RelaunchSchedule.TryGetStationLeftoverSeconds(1, out _));
                for (long c = 2; c < 6; c++)
                {
                    LadderLaunch next = LaunchOf(l, c);
                    Assert.InRange(next.DestinationErrorSeconds, -1e-3, 1e-3);
                    Assert.True(next.LaunchUT >= now + again && next.LaunchUT >= LaunchOf(l, c - 1).LaunchUT + l.Unit.SpanEndUT - l.Unit.SpanStartUT);
                }
            }
        }

        /// <summary>The same for a station round the planet that the ship is on its way home to: moved while the ship is at the
        /// moon, it draws no ship across to it, and the launches to come dock with it where it is now.</summary>
        [Theory]
        [InlineData("mun-station-kerbin-station", 900.0)]
        [InlineData("mun-station-kerbin-station", -400.0)]
        [InlineData("kerbin-station-mun-ground-and-back", 900.0)]
        [InlineData("kerbin-station-minmus-ground-and-back", -900.0)]
        public void AShipOnItsWayHome_FliesOnAsItLeft_WhenItsStationIsMoved(string name, double aheadSeconds)
        {
            LoopFlight l = Play(name, false);
            Meeting(l);
            LadderLaunch before = LaunchOf(l, 1);
            LaunchTable.Launch flight = LaunchTable.First(l.Unit, 2).Last();
            double now = flight.UT + 0.4 * (flight.EndUT - flight.UT);
            uint ship = l.Committed[l.Unit.StationApproach.CarrierIndex].VesselPersistentId, station = l.Unit.StationApproach.StationPid;
            // Up to its dock: only a launch that meets the station is drawn docked on it after.
            Vector3d[] Way(LoopFlight f) => Enumerable.Range(1, 60).Select(k => now + (flight.EndUT - now) * k / 61.0)
                .Select(t => new ReplayProbe(f).Flight(t).Where(x => x.Placed && x.Cycle == 1 && f.Committed[x.Member].VesselPersistentId == ship
                        && x.ReplayUT < f.Unit.StationApproach.DockUT)
                    .Select(x => x.Pos).FirstOrDefault()).ToArray();
            Vector3d[] was = Way(l);
            Assert.True(l.Unit.RelaunchSchedule.TryGetStationLeftoverSeconds(1, out double late) && Math.Abs(late) < 2e-3);

            world.PushStationsAlong(aheadSeconds, station);
            l.BuildAgain(now);
            Assert.True(l.Refusal == null, l.Refusal);
            Meeting(l);
            Assert.Equal(before.LaunchUT, LaunchOf(l, 1).LaunchUT);
            Vector3d[] isNow = Way(l);
            for (int i = 0; i < was.Length; i++)
                Assert.True((isNow[i] - was[i]).magnitude < 5.0, string.Format(IC, "moved by {0:F0} m at {1} of 60", (isNow[i] - was[i]).magnitude, i + 1));
            Assert.False(l.Unit.RelaunchSchedule.TryGetStationLeftoverSeconds(1, out _));
            for (long c = 2; c < 5; c++)
                Assert.InRange(LaunchOf(l, c).DestinationErrorSeconds, -1e-3, 1e-3);
        }

        /// <summary>The same for a loop of an older save that still finished a run of its earlier clock when it was first
        /// loaded: that run's end moves with the station, and the launches after it are counted from there.</summary>
        [Theory]
        [InlineData("minmus-station-recorded", 1700.0)]
        [InlineData("kerbin-ground-mun-station", 900.0)]
        [InlineData("interbody-route-recorded", 900.0)]
        [InlineData("minmus-station-recorded", -1700.0)]
        public void AShipOnItsWay_FliesOnAsItLeft_InALoopTakenOverFromTheEarlierClock(string name, double aheadSeconds)
        {
            LoopFlight l = Play(name, false);
            double span = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            l.Mission.LoopAnchorUT = 1.0;
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit earlier));
            l.Mission.LoopTrueWindowsFromUT = GhostPlaybackLogic.NextLoopLaunchUT(earlier, earlier.SpanEndUT) + 0.5 * span;
            l.BuildAgain(l.Mission.LoopTrueWindowsFromUT);
            Assert.NotNull(l.Unit.EarlierRun);
            Meeting(l);
            LadderLaunch was = LaunchOf(l, 1);
            double now = was.LaunchUT + 0.5 * span;
            l.BuildAgain(now - 10.0);
            for (int again = 0; again < 3; again++)
            {
                world.PushStationsAlong(aheadSeconds);
                l.BuildAgain(now + again);
                Meeting(l);
                LadderLaunch kept = LaunchOf(l, 1);
                Assert.Equal(was.LaunchUT, kept.LaunchUT);
                Assert.Equal(was.Circling?.Seconds, kept.Circling?.Seconds);
                Assert.True(LaunchOf(l, 2).LaunchUT >= Math.Max(now + again, was.LaunchUT + span));
            }
        }

        /// <summary>The clock such a flight had before it was timed at all, as version 1.0.5 ran it: one ship after the
        /// other at the interval. A save hands that one over, so the ship on its way home then is flown to its end.</summary>
        [Theory]
        [InlineData("Mun", "Kerbin", 200e3, 137344.0, 37121.1)]
        [InlineData("Ike", "Duna", 100e3, 123977.6, 21826.5)]
        public void ALoopFromAMoonsGroundHome_TakesOverTheClockItHad(
            string moonName, string planetName, double altitude, double firstUT, double everySeconds)
        {
            ForgedFlight flight = FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Ground(moonName, waitSeconds: 60), Stop.Station("K", planetName, altitude));
            flight.Name = "moon-ground-planet-station";
            LoopFlight l = ForgedFlights.Play(world, flight, false);
            Assert.True(l.Refusal == null, l.Refusal);
            double span = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            l.Mission.LoopIntervalSeconds = span + 600.0;
            l.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            l.Mission.LoopAnchorUT = 1.0;
            double now = firstUT + 3.5 * everySeconds;
            l.Mission.LoopTrueWindowsFromUT = now;
            l.BuildAgain(now);
            Meeting(l);
            Assert.NotNull(l.Unit.EarlierRun);
            Assert.InRange(l.Unit.EarlierRun.Unit.PhaseAnchorUT, firstUT - 1.0, firstUT + 1.0);
            Assert.InRange(l.Unit.EarlierRun.Unit.CadenceSeconds, everySeconds - 1.0, everySeconds + 1.0);
            Assert.InRange(l.Unit.EarlierRun.UntilUT - (firstUT + 3.0 * everySeconds), span - 1.0, span + 1.0);
        }

        /// <summary>A route from a station to a base and back to it, of a save of version 1.0.5: the clock it had then is one
        /// ship after the other, so the ship under way in that save is flown to its end, and the launches after it are new.</summary>
        [Theory]
        [InlineData("kerbin-station-mun-base-and-back", 170701.2, 67683.1)]
        [InlineData("kerbin-station-minmus-base-and-back", 485835.7, 383884.5)]
        [InlineData("mun-station-mun-base-and-back", 113217.4, 11807.4)]
        [InlineData("kerbin-station-kerbin-base-and-back", 113885.9, 12475.9)]
        public void ARouteToABaseAndBack_TakesOverTheClockItHad(string name, double firstUT, double everySeconds)
        {
            LoopFlight l = Play(name, true);
            double span = l.Unit.SpanEndUT - l.Unit.SpanStartUT, now = firstUT + 3.0 * everySeconds + 0.5 * span;
            l.Route.TrueWindowsFromUT = now;
            l.Route.BackingCadenceSeconds = l.Route.BackingPhaseAnchorUT = double.NaN;
            l.Mission = RouteBackingMission.BuildMission(l.Route, now);
            l.BuildAgain(now);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.NotNull(l.Unit.EarlierRun);
            Assert.InRange(l.Unit.EarlierRun.Unit.PhaseAnchorUT, firstUT - 1.0, firstUT + 1.0);
            Assert.InRange(l.Unit.EarlierRun.Unit.CadenceSeconds, everySeconds - 1.0, everySeconds + 1.0);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit.At(now), now, out double left, out double ends));
            Assert.InRange(left, now - 0.5 * span - 1.0, now - 0.5 * span + 1.0);
            Assert.InRange(ends - left, span - 1.0, span + 1.0);
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, now) >= ends - 1.0);
        }

        private sealed class OpenRoute : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }
    }
}
