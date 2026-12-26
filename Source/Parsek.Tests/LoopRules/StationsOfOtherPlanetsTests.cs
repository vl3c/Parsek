using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Loops and supply routes to another planet that start at a real station, end at one, or both: the ship leaves the
    /// one and docks with the other where they are on that day, and passes every edge without a jump. And what
    /// happens when the player moves or loses such a station.
    /// </summary>
    [Collection("Sequential")]
    public partial class StationsOfOtherPlanetsTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public StationsOfOtherPlanetsTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            Listen();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private void Listen()
        {
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        private LoopFlight Fly(bool route, params Stop[] stops)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            made.Name = "stations";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private AuditResult Audit(LoopFlight f, int launches = 4)
        {
            AuditResult audit = RuleAudit.Run(f, launches);
            foreach (string said in log.Where(l => l.Contains("station") && l.Contains("MissionLoopUnit") || l.Contains("moon turn")).Distinct().Take(12))
                output.WriteLine(said);
            output.WriteLine(audit.Table());
            return audit;
        }

        private static Stop Station(string name, string body, double altitude, double tilt, double stretch)
            => Stop.Station(name, body, altitude, tilt, stretch);

        // Where the stations stand: tilted or not, a little stretched or not, round the planet or a moon of it, and against its turn.
        [Theory]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, 0.0, 0.0)]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, 25.0, 0.0)]
        [InlineData("Kerbin", 200e3, 35.0, 0.0, 0.0, 0.0)]
        [InlineData("Kerbin", 200e3, 20.0, 0.0, 60.0, 0.0)]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, 0.0, 0.02)]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, 30.0, 0.02)]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, 170.0, 0.0)]
        [InlineData("Mun", 50e3, 0.0, 0.0, 0.0, 0.0)]
        [InlineData("Minmus", 30e3, 0.0, 0.0, 25.0, 0.02)]
        public void FromAStationToAStation_LeavesTheOneAndDocksWithTheOther(
            string from, double altitude, double tilt, double stretch, double targetTilt, double targetStretch)
        {
            foreach (bool route in new[] { false, true })
            {
                RecordingStore.ResetForTesting();
                foreach (uint pid in world.StationPids.ToList())
                    world.RemoveStation(pid);
                LoopFlight.ResetStores();
                LoopFlight f = Fly(route, Station("K", from, altitude, tilt, stretch), Station("D", "Duna", 100e3, targetTilt, targetStretch));
                AuditResult audit = Audit(f);
                string way = route ? "route " : "loop ";
                Assert.True(f.Unit.IsReaim, way + "is not aimed");
                Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
                Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
                Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, way + "jumps at an edge: " + audit.WorstEdgeFraction.ToString("F4", IC) + " spheres");
                // A stretched station stands higher or lower than the way in is turned to, and goes round at another pace
                // while the ship is docked. A loop stays drawn beside it for a moment after the undock and then crosses to
                // its own way (todo LOOP-LEAVES-A-STRETCHED-STATION-ACROSS): never more than twice what the turn may miss it by.
                double crosses = route || targetStretch == 0.0 ? Situations.JumpMeters : 2.0 * StationLap.MaxMissShare * 420e3;
                Assert.True(audit.WorstJump < crosses, way + "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
            }
        }

        // Stations a player has: a little off a circle, or steep.
        // catches: a flight that leaves on whole laps alone and jumps across the planet's whole space at the edge on more than
        // half of its launches; and an arrival thrown off its turn where the path that comes later is refused.
        [Theory]
        [InlineData("Kerbin", 200e3, 0.0, 0.006, "Duna", 100e3, 0.0)]
        [InlineData("Kerbin", 200e3, 0.0, 0.012, "Duna", 100e3, 0.0)]
        [InlineData("Kerbin", 200e3, 10.0, 0.02, "Duna", 100e3, 0.0)]
        [InlineData("Kerbin", 200e3, 45.0, 0.0, "Duna", 100e3, 0.0)]
        [InlineData("Kerbin", 200e3, 60.0, 0.0, "Duna", 100e3, 0.0)]
        [InlineData("Kerbin", 200e3, 150.0, 0.01, "Duna", 100e3, 30.0)]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, "Jool", 3000e3, 0.0)]
        [InlineData("Kerbin", 200e3, 170.0, 0.0, "Duna", 100e3, 0.0)]
        [InlineData("Kerbin", 200e3, 180.0, 0.0, "Duna", 100e3, 0.0)]
        [InlineData("Duna", 100e3, 30.0, 0.0, "Kerbin", 200e3, 40.0)]
        [InlineData("Kerbin", 200e3, 0.0, 0.0, "Duna", 100e3, 60.0)]
        public void NoLaunch_JumpsAtAnEdge(string from, double alt, double tilt, double stretch, string to, double toAlt, double toTilt)
        {
            LoopFlight f = Fly(false, Station("K", from, alt, tilt, stretch), Station("D", to, toAlt, toTilt, 0.0));
            AuditResult audit = Audit(f, 8);
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, string.Join(" ", audit.Of(LoopEventKind.Edge).Select(r =>
                r.Launch + ":" + r.Event.Name + "=" + (r.MissMeters / 1000.0).ToString("F0", IC) + "km/" + r.CornerDeg.ToString("F0", IC) + "deg")));
        }

        // catches: a ship whose later path to the station is refused, turned to it on the path that cannot reach the turned way in,
        // with a jump at the planet's edge: also on a flight aimed from its burn round the Sun.
        [Fact]
        public void AfterABurnRoundTheSun_ARefusedLaterPathWaitsAtTheEdge_WithoutAJump()
        {
            LoopFlight f = Fly(false, Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.Orbit("Sun", 10e9, 0.0), Station("D", "Moho", 1500e3, 0.0, 0.0));
            AuditResult audit = Audit(f, 13);
            Assert.NotNull(f.Unit.ReaimPlan.Value.KeptLeg);
            Assert.NotEqual(0u, f.Unit.ReaimPlan.Value.ArrivalStationPid);
            Assert.Contains(log, l => l.Contains("way=edge-wait"));
            Assert.DoesNotContain(log, l => l.Contains("edge-jump"));
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
        }

        // The ground turns about the pole alone, so a flight that comes down past a tilted or stretched station cannot have both
        // at one turn: it is turned to the station and waits docked there for the ground.
        // catches: a ship that brakes in the air first then turned to neither, with a jump across the planet's space at every
        // launch; and one that meets the ground and docks up to 840 km beside the station.
        [Theory]
        [InlineData(20.0)]
        [InlineData(45.0)]
        public void ThroughTheAirToATiltedStation_ThenDown_TheShipMeetsBoth_WithoutAJump(double tilt)
        {
            AuditResult audit = AuditThroughTheAirAndDown(tilt, 0.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge: " + audit.WorstEdgeFraction.ToString("F4", IC) + " spheres");
        }

        // A stretched station stands at another height after a turn, so only the recorded way in leads to it. Most transfers
        // arrive from another side and jump at the edge (todo LOOP-TILTED-STATION-THEN-GROUND, left as it is).
        // catches: the dock or the landing given up for the edge; a jump at the launches whose transfer fits; and a jump
        // that is no longer there, when this row is to be joined with the one above.
        [Theory]
        [InlineData(0.03)]
        [InlineData(0.1)]
        public void ThroughTheAirToAStretchedStation_ThenDown_TheShipMeetsBoth_AndSomeLaunchesJumpAtTheEdge(double stretch)
        {
            AuditResult audit = AuditThroughTheAirAndDown(0.0, stretch);
            int jumps = audit.Of(LoopEventKind.Edge).Where(r => !(r.SphereFraction < Situations.EdgeStepSpheres)).Select(r => r.Launch).Distinct().Count();
            Assert.InRange(jumps, 1, 8);
        }

        private AuditResult AuditThroughTheAirAndDown(double tilt, double stretch)
        {
            LoopFlight f = Fly(false, Station("K", "Kerbin", 200e3, 0.0, 0.0), Stop.AirBrake("Duna", 15e3, 2000e3),
                Station("D", "Duna", 100e3, tilt, stretch), Stop.Ground("Duna"));
            AuditResult audit = Audit(f, 12);
            Assert.NotEqual(0u, f.Unit.ReaimPlan.Value.ArrivalStationPid);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Landing), 0.0, 5.0);
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
            return audit;
        }

        // The ship brakes in the planet's air first, or goes on down to its ground after the dock.
        // catches: the pass or the way down read as a landing the station cannot have a say in, so that the ship waits at the
        // edge and jumps across the whole planet's space; and a landing beside its place.
        [Theory]
        [InlineData("Kerbin", "Duna", 15e3, 100e3, double.NaN, false)]
        [InlineData("Kerbin", "Duna", 15e3, 100e3, 40.0, false)]
        [InlineData("Duna", "Kerbin", 40e3, 200e3, double.NaN, false)]
        [InlineData("Kerbin", "Duna", 0.0, 100e3, 0.0, true)]
        [InlineData("Kerbin", "Duna", 0.0, 100e3, 180.0, true)]
        [InlineData("Kerbin", "Duna", 0.0, 600e3, 0.0, true)]
        [InlineData("Kerbin", "Duna", 15e3, 100e3, 0.0, true)]
        [InlineData("Kerbin", "Eve", 0.0, 150e3, 0.0, true)]
        [InlineData("Duna", "Kerbin", 0.0, 200e3, 0.0, true)]
        public void ThroughTheAirToAStation_OrDownFromIt_MeetsTheStationAndTheGround(
            string from, string to, double brakesAt, double altitude, double tilt, bool lands)
        {
            var stops = new List<Stop> { from == "Kerbin" ? Stop.Ground(from, -0.0972, -74.5577) : Stop.Ground(from) };
            if (brakesAt > 0.0)
                stops.Add(Stop.AirBrake(to, brakesAt, 2000e3));
            stops.Add(Station("D", to, altitude, tilt, 0.0));
            if (lands)
                stops.Add(Stop.Ground(to));
            LoopFlight f = Fly(false, stops.ToArray());
            AuditResult audit = Audit(f);
            Assert.NotEqual(0u, f.Unit.ReaimPlan.Value.ArrivalStationPid);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            if (lands)
                Assert.InRange(audit.Worst(LoopEventKind.Landing), 0.0, 5.0);
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge: " + audit.WorstEdgeFraction.ToString("F4", IC) + " spheres");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
        }

        // The same in the landing mode the game builds every loop in; the flights above are read in the builder's default.
        // catches: the wait the station and the ground share taken for a landing the station has no say in, so that the ship
        // waited for days at the edge in the game alone; and the warning about a landing beside its place left standing.
        [Theory]
        [InlineData("Kerbin", "Duna", 0.0, 100e3, 0.0)]
        [InlineData("Kerbin", "Duna", 0.0, 600e3, 0.0)]
        [InlineData("Kerbin", "Duna", 15e3, 100e3, 0.0)]
        [InlineData("Kerbin", "Eve", 0.0, 150e3, 0.0)]
        [InlineData("Duna", "Kerbin", 0.0, 200e3, 0.0)]
        public void DownFromAStation_InTheGamesLandingMode_MeetsTheStationAndTheGround(
            string from, string to, double brakesAt, double altitude, double tilt)
        {
            var stops = new List<Stop> { from == "Kerbin" ? Stop.Ground(from, -0.0972, -74.5577) : Stop.Ground(from) };
            if (brakesAt > 0.0)
                stops.Add(Stop.AirBrake(to, brakesAt, 2000e3));
            stops.Add(Station("D", to, altitude, tilt, 0.0));
            stops.Add(Stop.Ground(to));
            Fly(false, stops.ToArray());
            LoopFlight game = LoopFlight.FromStore(world, "game");
            game.Mode = ParsekSettings.LandingBodyAlignmentMode;
            AuditResult audit = Audit(game.Loop());
            Assert.NotEqual(0u, game.Unit.ReaimPlan.Value.ArrivalStationPid);
            Assert.Null(game.Unit.ArrivalAmberReason);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Landing), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge: " + audit.WorstEdgeFraction.ToString("F4", IC) + " spheres");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
        }

        // As the player loops it, with nothing unticked: the mission then begins with the ship docked at the first station.
        // catches: from a station round a moon the docked stay read as a flight of its own that starts first, and the
        // whole loop was flown as recorded, out of place everywhere.
        [Theory]
        [InlineData("Kerbin", 200e3)]
        [InlineData("Mun", 50e3)]
        [InlineData("Minmus", 30e3)]
        public void WithTheDockedStayBeforeItLeftIn_TheLoopIsTimedTheSame(string from, double altitude)
        {
            LoopFlight without = Fly(false, Station("K", from, altitude, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            double[] docks = Audit(without, 3).Of(LoopEventKind.Dock).Where(r => r.Event.StationPid == LastStation()).Select(r => r.LiveUT).ToArray();
            LoopFlight whole = LoopFlight.FromStore(world, "whole").Loop();
            AuditResult audit = Audit(whole, 3);
            Assert.True(whole.Unit.IsReaim, "is not aimed");
            Assert.True(whole.Unit.SpanStartUT < without.Unit.SpanStartUT, "the docked stay is not in the loop");
            AuditRow[] at = audit.Of(LoopEventKind.Dock).Where(r => r.Event.StationPid == LastStation()).ToArray();
            Assert.Equal(3, at.Length);
            for (int i = 0; i < 3; i++)
                Assert.True(Math.Abs(at[i].LiveUT - docks[i]) < 1.0 && at[i].MissMeters < 5.0,
                    "dock " + i + " at " + at[i].LiveUT.ToString("F1", IC) + " and not " + docks[i].ToString("F1", IC) + ", " + at[i].MissMeters.ToString("F1", IC) + " m off");
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
        }

        private uint LastStation() => world.StationPids.Max();

        // catches: a loop that waits for a station the player moved or lost, launches at other times because of it, is
        // timed to the place it is at now, or is drawn beside it there.
        [Theory]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public void AStationThatWasMovedOrLost_ALoopFliesOnWithAGhostOfIt(bool start, bool moved)
        {
            LoopFlight f = Fly(false, Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 20.0, 0.0));
            uint pid = world.StationPids.Single(p => world.StationBody(p) == (start ? "Kerbin" : "Duna"));
            string there = Launches(f);
            Change(pid, moved);

            LoopFlight again = Again(f);

            Assert.Equal(there, Launches(again));
            Assert.Equal(start, again.Unit.MoonLaunch.Station.AsRecorded);
            Assert.Equal(!start, again.Unit.ReaimPlan.Value.ArrivalStationAsRecorded);
            for (LoopStationApproachPlan plan = again.Unit.StationApproach; plan != null; plan = plan.Next)
                Assert.True(plan.AsRecorded == (plan.StationPid == pid), "drawn beside the wrong one: " + plan.Describe());
            Assert.Contains(again.Unit.MemberIndices, i => again.Committed[i].VesselPersistentId == pid);
            Assert.DoesNotContain(again.Unit.MemberIndices, i => again.Committed[i].VesselPersistentId == pid && again.Unit.StationApproach.IsHiddenAfterDock(i));
            AuditResult audit = Audit(again, 3);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.True(audit.WorstJump < Situations.JumpMeters, "jumps " + audit.WorstJump.ToString("F0", IC) + " m");
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
            Assert.InRange(audit.Rows.Where(r => r.Event.StationPid != 0u && r.Event.StationPid != pid).Max(r => r.MissMeters), 0.0, 5.0);
        }

        // catches: a supply route sent off to a station that is not there.
        [Fact]
        public void ARoute_IsNotTimedToAStationThatWasMoved()
        {
            LoopFlight f = Fly(true, Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            Assert.NotEqual(0u, f.Unit.ReaimPlan.Value.ArrivalStationPid);
            Change(world.StationPids.Single(p => world.StationBody(p) == "Duna"), true);
            Assert.Equal(0u, Again(f).Unit.ReaimPlan?.ArrivalStationPid ?? 0u);
        }

        // Two stations round the same planet: the flight is locked to neither, and timed to the first.
        // catches: a route whose launches stay timed to where that station was, or go on when it was moved.
        [Fact]
        public void ARoute_WithTwoStopsRoundThePlanet_IsRebuiltByTheFirst_AndHoldsForIt()
        {
            LoopFlight f = Fly(true, Stop.Ground("Kerbin", -0.0972, -74.5577), Station("D", "Duna", 100e3, 0.0, 0.0), Station("E", "Duna", 300e3, 0.0, 0.0));
            uint pid = f.Unit.ReaimPlan.Value.ArrivalStationPid;
            Assert.NotEqual(0u, pid);
            string before = Signature(f);
            Assert.Equal(before, Signature(f));
            Assert.False(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _));
            OrbitSegment there = world.StationOrbit(pid), later = there;
            later.meanAnomalyAtEpoch -= 0.7;
            world.AddStation(pid, null, "later", later);
            Assert.NotEqual(before, Signature(f));
            Assert.False(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _));
            world.AddStation(pid, null, "back", there);
            Change(pid, true);
            Assert.NotEqual(before, Signature(f));
            Again(f);
            Assert.True(Parsek.Logistics.RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out int stop, out _));
            Assert.Equal(0, stop);
        }

        // A station near the player is read from its physics, which never gives the same numbers twice.
        // catches: the launch the player waits for lost, and the next one years away, because its orbit was read a hair differently.
        [Theory]
        [InlineData(true, 3600.0)]
        [InlineData(true, 40000.0)]
        [InlineData(false, 1000.0)]
        public void AStationReadAHairDifferently_ShortlyBeforeALaunch_TheLaunchStillGoes(bool fromTheGround, double before)
        {
            LoopFlight f = Fly(false, fromTheGround ? Stop.Ground("Kerbin", -0.0972, -74.5577) : Station("K", "Kerbin", 200e3, 0.0, 0.0),
                Station("D", "Duna", 200e3, 0.0, 0.001));
            double next = LaunchTable.First(f.Unit, 3)[1].UT, now = next - before;
            double mid = next + 0.5 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            int member = f.Unit.MemberIndices.First(i => Drawn(f, i, mid).Shown);
            Again(f, now);
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Duna");
            OrbitSegment noisy = world.StationOrbit(pid);
            noisy.eccentricity += 1e-6;
            noisy.semiMajorAxis *= 1.0 + 1e-7;
            noisy.argumentOfPeriapsis += 0.01;
            noisy.meanAnomalyAtEpoch -= 0.01 * Math.PI / 180.0;
            world.AddStation(pid, null, "noisy", noisy);

            LoopFlight after = Again(f, now);

            var (shown, at, _) = Drawn(after, member, mid);
            Assert.True(shown, "the launch is lost, the next one goes " + ((LaunchTable.First(after.Unit, 1).Single().UT - now) / 21600.0).ToString("F0", IC) + " days later");
            Assert.InRange(at, Drawn(f, member, mid).UT - 60.0, Drawn(f, member, mid).UT + 60.0);
        }

        // catches: a unit kept as it was built although one of the two stations is no longer where it was then.
        [Theory]
        [InlineData(false, true)]
        [InlineData(false, false)]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public void AChangeOfEitherStation_IsSeen_AndTheUnitBuiltAgain(bool route, bool start)
        {
            LoopFlight f = Fly(route, Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            uint pid = world.StationPids.Single(p => world.StationBody(p) == (start ? "Kerbin" : "Duna"));
            OrbitSegment there = world.StationOrbit(pid);
            string before = Signature(f);
            Assert.Equal(before, Signature(f));
            Change(pid, true);
            Assert.NotEqual(before, Signature(f));
            OrbitSegment later = there;
            later.meanAnomalyAtEpoch -= 0.7;
            world.AddStation(pid, null, "later", later);
            Assert.NotEqual(before, Signature(f));
            world.AddStation(pid, null, "back", there);
            Assert.Equal(before, Signature(f));
        }

        private string Signature(LoopFlight f) => MissionLoopUnitBuilder.BuildSignature(
            new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);

        // catches: the ship on its way put somewhere else because the player moved the station it was going to.
        [Theory]
        [InlineData(0.4)]
        [InlineData(0.995)]
        public void AStationMovedInMidRun_LeavesTheRunAndTheLaunchesAlone(double share)
        {
            LoopFlight f = Fly(false, Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            (double now, int member) = InTheSecondRun(f, share);
            var before = Drawn(f, member, now);
            string there = Launches(f);
            Change(world.StationPids.Single(p => world.StationBody(p) == "Duna"), true);

            LoopFlight after = Again(f, now);

            Assert.Null(after.Unit.EarlierRun);
            Assert.Equal(before, Drawn(after, member, now));
            Assert.Equal(there, Launches(after));
        }

        // The station went on round its own orbit (a push the player took back): it is in its place, at another time.
        // catches: the ship on its way put at another place of its flight; and launches that miss the station from then on.
        [Theory]
        [InlineData(false, 0.4)]
        [InlineData(true, 0.4)]
        [InlineData(false, 0.995)]
        public void AStationThatIsLaterOnItsOrbit_TheRunUnderWayIsFinished_ThenTheNextOnesMeetIt(bool start, double share)
        {
            LoopFlight f = Fly(false, Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("D", "Duna", 100e3, 0.0, 0.0));
            (double now, int member) = InTheSecondRun(f, share);
            var before = Drawn(f, member, now);
            uint pid = world.StationPids.Single(p => world.StationBody(p) == (start ? "Kerbin" : "Duna"));
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.meanAnomalyAtEpoch -= 0.7;
            world.AddStation(pid, null, "later", orbit);

            LoopFlight after = Again(f, now);

            Assert.NotNull(after.Unit.EarlierRun);
            Assert.Equal(before, Drawn(after, member, now));
            double until = after.Unit.EarlierRun.UntilUT;
            Assert.InRange(until, now, now + 1.3 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT));
            Assert.InRange(LaunchTable.First(after.Unit, 1).Single().UT, until - 0.01, double.MaxValue);
            AuditResult audit = Audit(after, 3);
            Assert.InRange(audit.Worst(LoopEventKind.Undock), 0.0, 5.0);
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            // Nothing changed since: the next build keeps that.
            Assert.Equal(until, Again(after, now + 100.0).Unit.EarlierRun.UntilUT, 2);
        }

        // A flight longer than its windows has several ships on their way, and every docking at the station shifts it a
        // little on its orbit.
        // catches: the further ships gone from the sky until the recorded one has arrived, or put at another place of
        // their flight; two of them on one window after it, or a window none leaves at.
        [Theory]
        [InlineData(0.02, 0.35)]
        [InlineData(0.7, 0.35)]
        [InlineData(0.7, 0.9)]
        public void AStationThatIsLaterOnItsOrbit_EveryShipOnItsWayFinishesItsRun(double shift, double share)
        {
            LoopFlight f = Fly(false, Station("K", "Kerbin", 200e3, 0.0, 0.0), Station("J", "Jool", 2e7, 0.0, 0.0));
            Assert.InRange(f.Ships, 2, 20);
            GhostPlaybackLogic.FlightShips ships = f.EveryShip;
            double window = f.Unit.ReaimSchedule.Value.SynodicPeriodSeconds;
            double now = LaunchTable.First(f.Unit, 2)[1].UT + share * window;
            Again(f, now);
            var before = Enumerable.Range(0, ships.Count).Select(s => OfShip(ships[s], now)).ToList();
            List<bool> underWay = Enumerable.Range(0, ships.Count)
                .Select(s => GhostPlaybackLogic.TryGetRunUnderWay(ships[s].At(now), now, out _, out _)).ToList();
            Assert.True(underWay.Count(u => u) > 1, "one ship under way");
            uint pid = world.StationPids.Single(p => world.StationBody(p) == "Jool");
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.meanAnomalyAtEpoch -= shift;
            world.AddStation(pid, null, "later", orbit);

            LoopFlight after = Again(f, now);

            GhostPlaybackLogic.FlightShips then = after.EveryShip;
            Assert.Equal(ships.Count, then?.Count);
            for (int s = 0; s < then.Count; s++)
            {
                output.WriteLine(FormattableString.Invariant(
                    $"ship {s} before {before[s]} after {OfShip(then[s], now)} until {then[s].EarlierRun?.UntilUT:F0} first {then[s].Launches.LaunchUT(0):F0} number {then.LaunchOf(s, 0)}"));
                Assert.Equal(before[s], OfShip(then[s], now));
                Assert.Equal(underWay[s], then[s].EarlierRun != null);
            }
            // From then on one ship a window again, counted in the order they leave.
            var next = Enumerable.Range(0, then.Count)
                .SelectMany(s => Enumerable.Range(0, 6).Select(c => (UT: then[s].Launches.LaunchUT(c), Number: then.LaunchOf(s, c))))
                .Where(l => l.UT > now).OrderBy(l => l.UT).Take(2 * then.Count).ToList();
            Assert.InRange(next[0].UT - now, 0.0, 1.4 * window);
            long first = next[0].Number;
            for (int i = 0; i < next.Count; i++)
            {
                Assert.Equal(first + i, next[i].Number);
                Assert.InRange((next[i].UT - next[0].UT) / window, i - 0.4, i + 0.4);
            }
            // Nothing changed since: the next build keeps every run and launch.
            GhostPlaybackLogic.FlightShips kept = Again(after, now + 100.0).EveryShip;
            for (int s = 0; s < then.Count; s++)
            {
                Assert.Equal(then[s].EarlierRun?.UntilUT, kept[s].EarlierRun?.UntilUT);
                Assert.Equal(then[s].Launches.LaunchUT(0), kept[s].Launches.LaunchUT(0), 2);
                Assert.Equal(then.LaunchOf(s, 0), kept.LaunchOf(s, 0));
            }

            // A flight is merged, which moves the rows of the further ships.
            // catches: a run kept by its row, so that the ships jump to the new times in the middle of their flights.
            f.Committed.Add(new Recording { RecordingId = "other", VesselName = "other" });
            kept = Again(after, now + 200.0).EveryShip;
            for (int s = 0; s < then.Count; s++)
            {
                Assert.Equal(then[s].OwnerIndex + (s > 0 ? 1 : 0), kept[s].OwnerIndex);
                Assert.Equal(OfShip(then[s], now + 200.0), OfShip(kept[s], now + 200.0));
                Assert.Equal(then[s].EarlierRun?.UntilUT, kept[s].EarlierRun?.UntilUT);
                Assert.Equal(kept[s].MemberIndices, kept[s].EarlierRun?.Unit.MemberIndices ?? kept[s].MemberIndices);
                Assert.Equal(then[s].Launches.LaunchUT(0), kept[s].Launches.LaunchUT(0), 2);
                Assert.Equal(then.LaunchOf(s, 0), kept.LaunchOf(s, 0));
            }
        }

        private static (bool Shown, double UT) OfShip(GhostPlaybackLogic.LoopUnit unit, double ut)
            => GhostPlaybackLogic.TryComputeUnitLoopUT(unit.At(ut), ut, out double at, out _) ? (true, Math.Round(at, 2)) : (false, 0.0);

        private static string Launches(LoopFlight f)
            => string.Join(" ", LaunchTable.First(f.Unit, 5).Select(l => l.UT.ToString("F1", IC)));

        private static (double Now, int Member) InTheSecondRun(LoopFlight f, double share)
        {
            double now = LaunchTable.First(f.Unit, 2)[1].UT + share * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            return (now, f.Unit.MemberIndices.First(i => Drawn(f, i, now).Shown));
        }

        private static (bool Shown, double UT, long Cycle) Drawn(LoopFlight f, int member, double ut)
        {
            if (!f.Units.LiveAt(ut).TryGetUnitForMember(member, out GhostPlaybackLogic.LoopUnit unit))
                return (false, 0.0, 0);
            bool shown = GhostPlaybackLogic.TryComputeUnitLoopUT(unit, ut, out double at, out long cycle);
            return (shown, shown ? Math.Round(at, 3) : 0.0, shown ? cycle : 0);
        }

        private void Change(uint pid, bool moved)
        {
            if (!moved)
            {
                world.RemoveStation(pid);
                return;
            }
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.semiMajorAxis *= 1.5;
            world.AddStation(pid, null, "moved", orbit);
        }

        // The same loop, built again in the same session.
        private LoopFlight Again(LoopFlight f, double now = double.NaN)
        {
            if (!double.IsNaN(now))
                world.ClockUT = now;
            return new LoopFlight
            {
                World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission,
                NowUT = double.IsNaN(now) ? f.NowUT : now,
            }.Build();
        }
    }
}
