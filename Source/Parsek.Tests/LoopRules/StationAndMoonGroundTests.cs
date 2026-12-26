using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights that meet a station round a moon and the moon's own ground, which turns under it (Minmus, Gilly): the ship
    /// goes round the moon until that ground fits (<see cref="LowOrbitWait.TryFindOverGround"/>). On made-up flights, played
    /// through the product.
    /// </summary>
    [Collection("Sequential")]
    public class StationAndMoonGroundTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public StationAndMoonGroundTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static Stop[] Shape(string shape)
        {
            Stop k = Stop.Station("K", "Kerbin", 200e3), n = Stop.Station("N", "Minmus", 20e3), pad = Stop.Ground("Kerbin", -0.1, -74.6, 60.0),
                there = Stop.AtBase("B", "Minmus"), starts = Stop.Base("Minmus", 0.0, 10.0);
            switch (shape)
            {
                case "down": return new[] { pad, n, there };
                case "down-level": return new[] { pad, Stop.Station("N", "Minmus", 20e3, 0.0), there };
                case "down-steep": return new[] { pad, Stop.Station("N", "Minmus", 20e3, 60.0), there };
                case "down-stretched": return new[] { pad, Stop.Station("N", "Minmus", 60e3, ecc: 0.4), there };
                case "down-from-station": return new[] { k, n, there };
                case "down-two-stations": return new[] { pad, k, n, there };
                case "down-gilly": return new[] { Stop.Orbit("Eve", 150e3, 3), Stop.Station("G", "Gilly", 15e3), Stop.Ground("Gilly") };
                case "up": return new[] { starts, n, k };
                case "up-and-home": return new[] { Stop.Ground("Minmus", 2.0, 10.0), n, Stop.Orbit("Kerbin", 100e3, 2.3), Stop.Ground("Kerbin", 0.0, 60.0, 3600.0) };
                case "visit-and-home": return new[] { pad, n, there, Stop.Again("N"), Stop.Ground("Kerbin") };
                case "visit-between-stations": return new[] { k, n, Stop.Ground("Minmus"), Stop.Station("H", "Kerbin", 300e3) };
                case "visit-and-on": return new[] { pad, Stop.Station("N", "Minmus", 20e3, 3.0), there, Stop.Again("N"), k };
                case "visit-from-its-station": return new[] { Stop.Station("N", "Minmus", 20e3, 5.0), there, Stop.Again("N"), k };
                case "visit-the-ground-from-its-station": return new[] { Stop.Station("N", "Minmus", 50e3), Stop.Ground("Minmus"), Stop.Again("N"), k };
                case "visit-from-an-orbit": return new[] { Stop.Orbit("Kerbin", 100e3, 3), Stop.Station("N", "Minmus", 50e3), Stop.Ground("Minmus"), k };
                default: throw new ArgumentException(shape);
            }
        }

        private LoopFlight Fly(ForgedFlight made, string shape, bool route)
        {
            made.Name = shape;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting, "not timed to its station: " + f.Unit.RelaunchSchedule?.LadderGrid);
            return f;
        }

        private ForgedFlight Forge(string shape) => FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape));

        // catches: a launch that misses the station or the ground, one that jumps at the edge of the moon's space, and a flight
        // that leaves once in many months because station and ground have to stand as recorded by themselves. The step where a
        // wait in a tilted or stretched orbit ends is the limit of LandingWait: 2% of the distance to the moon's middle.
        [Theory]
        [InlineData("down", false, 0.02 * 80e3, 60.0)]
        [InlineData("down", true, 0.02 * 80e3, 60.0)]
        [InlineData("down-level", false, 5.0, 10.0)]
        [InlineData("down-level", true, 5.0, 10.0)]
        [InlineData("down-steep", false, 0.02 * 80e3, 260.0)]
        [InlineData("down-steep", true, 0.02 * 80e3, 260.0)]
        [InlineData("down-stretched", false, 0.02 * 168e3, 60.0)]
        [InlineData("down-from-station", false, 0.02 * 80e3, 60.0)]
        [InlineData("down-from-station", true, 0.02 * 80e3, 60.0)]
        [InlineData("down-two-stations", false, 0.02 * 80e3, 60.0)]
        [InlineData("down-two-stations", true, 0.02 * 80e3, 60.0)]
        [InlineData("down-gilly", false, 0.02 * 28e3, 30.0)]
        [InlineData("up", false, 0.02 * 80e3, 60.0)]
        [InlineData("up", true, 0.02 * 80e3, 60.0)]
        [InlineData("up-and-home", false, 0.02 * 80e3, 60.0)]
        [InlineData("visit-and-home", false, 0.02 * 80e3, 60.0)]
        [InlineData("visit-and-home", true, 0.02 * 80e3, 60.0)]
        [InlineData("visit-between-stations", false, 0.02 * 80e3, 110.0)]
        [InlineData("visit-between-stations", true, 0.02 * 80e3, 110.0)]
        [InlineData("visit-and-on", false, 0.02 * 80e3, 60.0)]
        [InlineData("visit-and-on", true, 0.02 * 80e3, 60.0)]
        [InlineData("visit-from-its-station", false, 5.0, 60.0)]
        [InlineData("visit-from-its-station", true, 5.0, 60.0)]
        [InlineData("visit-the-ground-from-its-station", false, 5.0, 60.0)]
        [InlineData("visit-the-ground-from-its-station", true, 5.0, 60.0)]
        [InlineData("visit-from-an-orbit", false, 0.02 * 110e3, 60.0)]
        [InlineData("visit-from-an-orbit", true, 0.02 * 110e3, 60.0)]
        public void ItMeetsItsStationAndTheGround_OnEveryLaunch(string shape, bool route, double mostStepMeters, double longestDays)
        {
            LoopFlight f = Fly(Forge(shape), shape, route);
            AuditResult audit = RuleAudit.Run(f, 6);
            output.WriteLine(string.Format(IC, "{0} route={1} jump {2:F1} m, longest gap {3:F1} days", shape, route, audit.WorstJump, audit.LongestSpacing / 21600.0));
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Dock, LoopEventKind.Landing, LoopEventKind.Liftoff })
                Assert.True(audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump <= mostStepMeters, audit.Table());
            Assert.True(audit.WorstEdgeFraction < 1e-3, audit.Table());
            Assert.True(audit.LongestSpacing < longestDays * 21600.0, audit.Table());
        }

        // catches: a dock back at the station of the moon taken for in place on a second visit with the planet's ground in
        // between (a landing 1,164 km off), and a landing on a later visit taken for one on the visit to the station, with the way
        // to the planet and back turned with the moon's ground (the edge of Minmus missed by 1,187 km, that of Gilly by 3,713 km).
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlightWithAWholeWayInBetween_IsLeftToOtherTimings(bool docksBack)
        {
            Stop[] stops = docksBack
                ? new[] { Stop.Station("M", "Mun", 50e3), Stop.AtBase("B", "Mun"), Stop.Again("M"), Stop.Ground("Kerbin"), Stop.Again("M") }
                : new[] { Stop.Ground("Kerbin", -0.1, -74.6, 60.0), Stop.Station("N", "Minmus", 50e3), Stop.Ground("Minmus"), Stop.Orbit("Kerbin", 120e3, 3),
                    Stop.Ground("Minmus"), Stop.Ground("Kerbin") };
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), route: false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.False(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting, "timed to its station: " + f.Unit.RelaunchSchedule?.LadderGrid);
        }

        // catches: a ship that waits round Minmus and is put somewhere else because its station was pushed meanwhile.
        [Theory]
        [InlineData("down", 0.5)]
        [InlineData("down", 0.95)]
        [InlineData("up", 0.3)]
        [InlineData("visit-and-home", 0.8)]
        [InlineData("visit-and-home", 0.97)]
        [InlineData("visit-and-on", 0.6)]
        public void AShipOnItsWay_FliesOnAsItLeft_WhenItsStationIsPushed(string shape, double share)
        {
            LoopFlight f = Fly(Forge(shape), shape, false);
            LaunchTable.Launch flight = LaunchTable.First(f.Unit, 1).Single();
            double now = flight.UT + share * (flight.EndUT - flight.UT);
            Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(0, out LadderLaunch was));
            world.PushStationsAlong(900.0, world.StationPids.First(p => world.StationBody(p) == "Minmus"));
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(0, out LadderLaunch kept));
            Assert.Equal(was.LaunchUT, kept.LaunchUT, 6);
            Assert.Equal(was.Circling?.Seconds ?? 0.0, kept.Circling?.Seconds ?? 0.0, 6);
            Assert.Equal((was.Later ?? new LadderWait[0]).Select(w => w.Steps * w.StepSeconds), (kept.Later ?? new LadderWait[0]).Select(w => w.Steps * w.StepSeconds));
        }

        // The ship flies home and comes back before it lands: the wait is at its second stay at Minmus, or there is none.
        // catches: a wait right after the first undock, with the whole way to Kerbin and back turned with Minmus' ground.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AFlightThatLeavesTheMoonAndComesBack_IsNotTurnedWithTheGroundOnTheWay(bool stationFirst)
        {
            Stop n = Stop.Station("N", "Minmus", 20e3), low = Stop.Orbit("Kerbin", 100e3, 2.3);
            ForgedFlight made = stationFirst ? FlightForge.Forge(world, ForgedFlights.FromUT, n, low, Stop.Ground("Minmus"))
                : FlightForge.Forge(world, ForgedFlights.FromUT, Stop.Ground("Minmus", 0.0, 10.0), low, Stop.Orbit("Minmus", 40e3, 2), n);
            made.Name = "back";
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            AuditResult audit = RuleAudit.Run(f, 2);
            Assert.True(audit.WorstEdgeFraction < 0.25, audit.Table());
        }

        // Near the height at which a level station stands over one place of Minmus (358 km) the ground takes years to fit.
        // catches: a ship that circles for months or years before it lands.
        [Theory]
        [InlineData(357e3)]
        [InlineData(357.94e3)]
        [InlineData(360e3)]
        public void FromAStationOverOnePlace_NoShipCirclesForMonths(double altitude)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Ground("Kerbin", -0.1, -74.6, 60.0), Stop.Station("N", "Minmus", altitude, 0.0), Stop.AtBase("B", "Minmus"));
            made.Name = "sync";
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Equal(3, LaunchTable.First(f.Unit, 3).Count());
            for (long c = 0; c < 3 && f.Unit.RelaunchSchedule != null && f.Unit.RelaunchSchedule.TryGetLadderLaunch(c, out LadderLaunch at); c++)
                foreach (LadderWait wait in at.Later ?? new LadderWait[0])
                    Assert.True(wait.Steps * wait.StepSeconds <= 4.0 * 40400.0, wait.ToString());
            Assert.True(RuleAudit.Run(f, 3).Worst(LoopEventKind.Landing) < 5.0);
        }

        // A stage that falls on the moon before the wait would come down beside its place, over ground that has turned.
        // catches: such a stage drawn into other ground than it hit, also on a flight that changes nothing on its way out.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AStageThatFallsOnTheMoonBeforeTheWait_IsLeftOut(bool fromTheGround)
        {
            ForgedFlight made = fromTheGround ? Forge("down") : FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Orbit("Kerbin", 100e3, 2.3), Stop.Station("N", "Minmus", 20e3), Stop.AtBase("B", "Minmus"));
            double undock = made.Itinerary.First(e => e.Kind == ForgedEventKind.Undock).UT, drop = undock + 1.0;
            Recording ship = made.Committed.First(r => r.VesselPersistentId != made.Stations[0].Pid && r.StartUT <= drop && r.EndUT > drop && !r.IsDebris);
            var stage = new Recording
            {
                RecordingId = "stage", TreeId = ship.TreeId, VesselName = "Stage", VesselPersistentId = 991u, RecordedVesselGuid = "stage-launch",
                IsDebris = true, ParentAnchorRecordingId = ship.RecordingId, ExplicitStartUT = drop, ExplicitEndUT = drop + 25.0,
                TerminalStateValue = TerminalState.Destroyed, EndpointBodyName = "Minmus",
            };
            for (int i = 0; i <= 5; i++)
                stage.Points.Add(new TrajectoryPoint
                {
                    ut = drop + 5.0 * i, bodyName = "Minmus", longitude = 0.5 * i, altitude = 20e3 - 3.9e3 * i, rotation = UnityEngine.Quaternion.identity,
                });
            made.Tree.AddOrReplaceRecording(stage);
            made.Committed.Add(stage);
            LoopFlight f = Fly(made, "stage", false);
            int index = f.Committed.IndexOf(stage);
            Assert.True(index >= 0);
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
                Assert.True(f.Unit.RelaunchSchedule.LeavesOutDroppedStage(index, launch.Cycle), launch.Cycle.ToString(IC));
        }

        // catches: a wait that ends beside the turned place, or in another direction, and one from an orbit that hits the ground.
        [Theory]
        [InlineData(0.0, 7.0)]
        [InlineData(0.2, 7.0)]
        [InlineData(0.0, 40.0)]
        public void FromATiltedOrStretchedOrbit_TheShipLeavesAtItsOwnPlace(double eccentricity, double tilt)
        {
            const double mu = 1.7658e9, day = 40400.0, rate = 2.0 * Math.PI / day;
            var orbit = new OrbitSegment
            {
                bodyName = "Minmus", semiMajorAxis = 90e3, eccentricity = eccentricity, inclination = tilt, argumentOfPeriapsis = 30.0, startUT = 0.0, endUT = 500.0,
            };
            var rec = new Recording { RecordingId = "r", VesselPersistentId = 7u };
            rec.OrbitSegments.Add(orbit);
            var pieces = new[] { new MoonTrip.Piece { Recording = rec, FromUT = 0.0, ToUT = 1000.0 } };
            var moon = new TrajectoryMath.BoundaryFrame.BodyRotation { BodyName = "Minmus", Rotates = true, RotationPeriod = day, GravParameter = mu };
            Assert.Null(LowOrbitWait.TryFindOverGround(pieces, 7u, moon, 0.0, 1000.0, o => false, out _));
            LowOrbitWait low = LowOrbitWait.TryFindOverGround(pieces, 7u, moon, 0.0, 1000.0, o => true, out string reason);
            Assert.True(low != null, reason);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, mu, out TwoBodyOrbit flown));
            flown.GetStateAtUT(500.0, out Vector3d place, out Vector3d course);
            int waited = 0;
            for (double asked = 5.0; asked < 360.0; asked += 5.0)
            {
                double behind = asked * Math.PI / 180.0;
                if (!low.TryWaitForGround(behind, rate, 1e-3, out LadderCircling wait) || wait == null)
                    continue;
                waited++;
                Assert.InRange(wait.Seconds, 1e-3, low.LongestOverGround(rate) + 1.0);
                flown.GetStateAtUT(500.0 + wait.Seconds, out Vector3d at, out Vector3d going);
                double turn = behind + rate * wait.Seconds, c = Math.Cos(turn), s = Math.Sin(turn);
                Vector3d there = new Vector3d(c * place.x - s * place.y, s * place.x + c * place.y, place.z),
                    that = new Vector3d(c * course.x - s * course.y, s * course.x + c * course.y, course.z);
                Assert.True((at - there).magnitude <= LandingWait.MaxGapShare * place.magnitude + 0.1, asked.ToString(IC));
                Assert.True(Vector3d.Dot(that.normalized, going.normalized) >= Math.Cos((LandingWait.MaxTurnDegrees + 0.01) * Math.PI / 180.0), asked.ToString(IC));
                // Read again from a save it is the same wait.
                Assert.True(low.TryMake(wait.Seconds, 0.0, out LadderCircling again) && LadderCircling.Same(wait, again));
                Assert.Equal(wait.Orbit.endUT, again.Orbit.endUT);
            }
            output.WriteLine(waited.ToString(IC));
            Assert.True(waited > 10, waited.ToString(IC));
        }
    }
}
