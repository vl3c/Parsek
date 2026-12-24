using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    /// <summary>
    /// The two angles of an arrival at a moon on a stretched or tilted orbit (<see cref="MoonArrivalAim"/>): the
    /// path's turn and the clock's. <c>LoopRules/FarMoonArrivalTests.cs</c> replays whole flights with them.
    /// </summary>
    [Collection("Sequential")]
    public class MoonArrivalAimTests : IDisposable
    {
        private const double PlanetGM = 1e13, MoonGM = 1e9, Reach = 1e6, Crossing = 500000.0, Degree = Math.PI / 180.0;

        public MoonArrivalAimTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static OrbitSegment MoonOrbit(double ecc, double inclination) => new OrbitSegment
        {
            bodyName = "Planet", semiMajorAxis = 4e7, eccentricity = ecc, inclination = inclination,
            longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 75.0, meanAnomalyAtEpoch = 0.9, epoch = 1000.0,
        };

        private static TwoBodyOrbit Orbit(OrbitSegment s, double gm)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(s, gm, out TwoBodyOrbit orbit));
            return orbit;
        }

        // A ship that comes from the planet and passes the moon's edge ahead of it.
        private static Recording Ship(OrbitSegment moonOrbit)
        {
            Orbit(moonOrbit, PlanetGM).GetStateAtUT(Crossing, out Vector3d at, out Vector3d moves);
            Vector3d edge = at - Reach * at.normalized, v = 0.8 * moves + 250.0 * at.normalized;
            Assert.True(TwoBodyOrbit.TryCreate(edge, v, PlanetGM, Crossing, out TwoBodyOrbit coast));
            Assert.True(TwoBodyOrbit.TryCreate(edge - at, v - moves, MoonGM, Crossing, out TwoBodyOrbit pass));
            return new Recording
            {
                RecordingId = "ship", VesselPersistentId = 7,
                OrbitSegments = new List<OrbitSegment>
                {
                    BallisticExtrapolator.CreateSegmentStoredFrame(coast, "Planet", Crossing - 15000.0, Crossing),
                    BallisticExtrapolator.CreateSegmentStoredFrame(pass, "Moon", Crossing, Crossing + 2000.0),
                },
            };
        }

        private static MoonArrivalAim Aim(double ecc, double inclination, bool touchesMoon = false)
            => Aim(ecc, inclination, touchesMoon, out _, out _);

        private static MoonArrivalAim Aim(double ecc, double inclination, bool touchesMoon, out Recording ship, out string reason)
        {
            OrbitSegment moon = MoonOrbit(ecc, inclination);
            return Aim(moon, ship = Ship(moon), touchesMoon, out reason);
        }

        private static MoonArrivalAim Aim(OrbitSegment moon, Recording ship, bool touchesMoon, out string reason)
            => Aim(moon, ship, touchesMoon ? MoonArrivalAim.MoonPart.TurnsWithGround : MoonArrivalAim.MoonPart.TurnsWithPath, out reason);

        private static MoonArrivalAim Aim(OrbitSegment moon, Recording ship, MoonArrivalAim.MoonPart part, out string reason)
        {
            var pieces = new List<MoonTrip.Piece>
                { new MoonTrip.Piece { Recording = ship, FromUT = 0.0, ToUT = double.PositiveInfinity } };
            return MoonArrivalAim.TryRead(MoonTrip.ReadNear(pieces, "Planet", "Moon"), pieces,
                new StationLiveOrbit { Found = true, Elements = moon, BodyGravParameter = PlanetGM },
                new TrajectoryMath.BoundaryFrame.BodyRotation
                    { BodyName = "Planet", Radius = 6e5, GravParameter = PlanetGM, RotationPeriod = 80000.0, Rotates = true },
                MoonGM, Reach, part, out reason);
        }

        public static IEnumerable<object[]> Orbits() => new[]
        {
            new object[] { 0.0, 0.0 }, new object[] { 0.55, 12.0 }, new object[] { 0.17, 4.25 }, new object[] { 0.235, 15.0 },
            new object[] { 0.9, 50.0 }, new object[] { 0.3, 165.0 }, new object[] { 0.0, 180.0 },
        };

        // catches: a moon that is somewhere else than over the turned path, and a clock that does not come to a stand
        // (LandingTurnHold.HoldSnapSeconds) because the two angles do not lead back to each other.
        [Theory]
        [MemberData(nameof(Orbits))]
        public void TheMoonStandsOverTheTurnedPath_AndTheAnglesLeadBack(double ecc, double inclination)
        {
            MoonArrivalAim aim = Aim(ecc, inclination);
            TwoBodyOrbit moon = Orbit(MoonOrbit(ecc, inclination), PlanetGM);
            double Longitude(double ut)
            {
                moon.GetStateAtUT(ut, out Vector3d p, out _);
                return Math.Atan2(p.y, p.x) / Degree;
            }
            for (double clock = -179.0; clock < 180.0; clock += 7.0)
            {
                double path = aim.PathDegrees(clock);
                Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(aim.ClockDegrees(path) - clock)) / 360.0 * moon.Period, 0.0, 1e-5);
                Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(
                    Longitude(Crossing + clock / 360.0 * moon.Period) - Longitude(Crossing) - path)), 0.0, 1e-6);
            }
            Assert.Equal(0.0, aim.ClockDegrees(0.0));
            Assert.Equal(0.0, aim.PathDegrees(0.0));
        }

        [Fact]
        public void TheTurnThatLeavesNoWait_LeavesNone()
        {
            MoonArrivalAim aim = Aim(0.55, 12.0);
            double lap = Orbit(MoonOrbit(0.55, 12.0), PlanetGM).Period;
            var hold = new LandingTurnHold.Terms
            {
                FirstHoldSeconds = 0.3 * lap, CadenceSeconds = 41.37 * lap, TargetDaySeconds = lap,
                ClockDegreesOf = aim.ClockDegrees, PathDegreesOf = aim.PathDegrees,
            };
            for (long window = 0; window < 12; window++)
            {
                Assert.True(hold.HoldSeconds(window) > 1.0);
                Assert.Equal(0.0, hold.HoldSeconds(window, hold.GroundTurn(window)));
            }
        }

        // catches: a small moon flown into and down to under power, with no orbit recorded there, that is never met.
        [Fact]
        public void AShipFlownThroughTheEdgeUnderPower_IsAimedLikeOneOnAnOrbit()
        {
            OrbitSegment moon = MoonOrbit(0.55, 12.0);
            Recording onOrbit = Ship(moon), powered = Ship(moon);
            powered.OrbitSegments.RemoveAt(1);
            powered.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, startUT = Crossing, endUT = Crossing + 2000.0,
                frames = new List<TrajectoryPoint>
                    { new TrajectoryPoint { ut = Crossing, bodyName = "Moon" }, new TrajectoryPoint { ut = Crossing + 2000.0, bodyName = "Moon" } },
            });
            MoonArrivalAim a = Aim(moon, onOrbit, false, out _), b = Aim(moon, powered, false, out string reason);
            Assert.True(b != null, reason);
            double[] turns = Enumerable.Range(-60, 120).Select(i => 3.0 * i).ToArray();
            Assert.All(turns, psi => Assert.Equal(a.Meets(psi), b.Meets(psi)));
            Assert.Contains(turns, psi => psi != 0.0 && b.Meets(psi));

            // The last orbit before the edge says where the ship is there only while it coasts.
            OrbitSegment coast = powered.OrbitSegments[0];
            coast.endUT = Crossing - 200.0;
            powered.OrbitSegments[0] = coast;
            Assert.NotNull(Aim(moon, powered, false, out _));
            powered.TrackSections.Insert(0, new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.ExoPropulsive,
                startUT = Crossing - 200.0, endUT = Crossing,
                frames = new List<TrajectoryPoint>
                    { new TrajectoryPoint { ut = Crossing - 200.0, bodyName = "Planet" }, new TrajectoryPoint { ut = Crossing - 1.0, bodyName = "Planet" } },
            });
            Assert.Null(Aim(moon, powered, false, out reason));
            Assert.Contains("burns", reason);

            powered.OrbitSegments.Clear();
            Assert.Null(Aim(moon, powered, false, out _));
        }

        // catches: a launch that jumps at the planet's edge where a larger burn would have met the moon, and one
        // that makes it where it need not.
        [Fact]
        public void ATurnBeyondTheBurnLimit_StillReachesTheMoon()
        {
            MoonArrivalAim aim = Aim(0.55, 12.0);
            double[] turns = Enumerable.Range(-60, 120).Select(i => 3.0 * i).ToArray();
            Assert.All(turns.Where(aim.Meets), psi => Assert.True(aim.Reaches(psi)));
            Assert.Contains(turns, psi => aim.Reaches(psi) && !aim.Meets(psi));
        }

        // catches: a landing on such a moon beside its recorded spot: its ground turns with the clock, not with the path.
        [Fact]
        public void OnlyAFlightOnTheMoonsGround_TurnsThereWithTheClock()
        {
            Assert.Equal(0.0, Aim(0.55, 12.0).MoonExtraDegrees(60.0));
            MoonArrivalAim lands = Aim(0.55, 12.0, touchesMoon: true);
            double extra = lands.MoonExtraDegrees(60.0);
            Assert.InRange(Math.Abs(extra), 5.0, 180.0);
            Assert.Equal(0.0, lands.MoonExtraDegrees(0.0));

            var turned = new TurnedBodies("Planet", "Moon", extra);
            Assert.Equal(60.0, turned.DegreesOn("Planet", 60.0));
            Assert.Equal(60.0 + extra, turned.DegreesOn("Moon", 60.0));
            Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(turned.DegreesOn("Moon", 60.0) - lands.ClockDegrees(60.0))), 0.0, 1e-9);
            Assert.Equal(60.0, new TurnedBodies("Planet", "Moon").DegreesOn("Moon", 60.0));
        }

        // catches: a station's orbit turned with the path, a corner at the moon's edge that doubles back, and a window
        // solved for a flight without the station taken for one with it.
        [Fact]
        public void AtAStation_ThePartThereIsNotTurned_AndThePathMayTurnAgainstItSoFar()
        {
            OrbitSegment moon = MoonOrbit(0.0, 0.0);
            MoonArrivalAim station = Aim(moon, Ship(moon), MoonArrivalAim.MoonPart.StaysWithStation, out string reason);
            Assert.True(station != null, reason);
            MoonArrivalAim path = Aim(moon, Ship(moon), MoonArrivalAim.MoonPart.TurnsWithPath, out _);
            foreach (double psi in new[] { -170.0, -60.0, 0.0, 25.0, 140.0 })
                Assert.Equal(0.0, new TurnedBodies("Planet", "Moon", station.MoonExtraDegrees(psi)).DegreesOn("Moon", psi), 9);
            Assert.Equal(0.0, station.MoonExtraDegrees(double.NaN));

            int[] turns = Enumerable.Range(-179, 359).ToArray();
            Assert.All(turns, psi => Assert.True(path.Meets(psi)));
            int right = turns.Count(psi => station.Meets(psi)), wide = turns.Count(psi => station.Reaches(psi));
            Assert.True(station.Meets(0.0));
            Assert.All(turns.Where(psi => station.Meets(psi)), psi => Assert.True(station.Reaches(psi)));
            Assert.InRange(right, 120, 180);
            Assert.InRange(wide, right + 30, 240);
            Assert.False(station.TellsApart.SequenceEqual(path.TellsApart));
            Assert.Contains("partThere=StaysWithStation", station.Describe(25.0));
        }

        [Fact]
        public void TheAimedCoast_EndsAtTheMoonsEdge_AsTheRecordedOneDid()
        {
            MoonArrivalAim aim = Aim(0.17, 4.25, false, out Recording ship, out string reason);
            Assert.True(aim != null, reason);
            TwoBodyOrbit moon = Orbit(MoonOrbit(0.17, 4.25), PlanetGM);
            Vector3d Edge(OrbitSegment coast, double clockDeg)
            {
                Orbit(coast, PlanetGM).GetStateAtUT(Crossing, out Vector3d p, out _);
                moon.GetStateAtUT(Crossing + clockDeg / 360.0 * moon.Period, out Vector3d m, out _);
                return p - m;
            }
            Vector3d recorded = Edge(ship.OrbitSegments[0], 0.0);
            int met = 0;
            for (double psi = -170.0; psi <= 180.0; psi += 10.0)
            {
                if (psi == 0.0 || !aim.Meets(psi))
                    continue;
                List<OrbitSegment> turned = ship.OrbitSegments.ConvertAll(s => ReaimSegmentAssembler.RotateLanForParkRephase(s, psi));
                List<OrbitSegment> aimed = aim.PutInto(turned, "ship", psi);
                OrbitSegment last = aimed.Last(s => s.bodyName == "Planet");
                Assert.Equal(Crossing, last.endUT);
                double c = Math.Cos(psi * Degree), n = Math.Sin(psi * Degree);
                var want = new Vector3d(c * recorded.x - n * recorded.y, n * recorded.x + c * recorded.y, recorded.z);
                Assert.InRange((Edge(last, aim.ClockDegrees(psi)) - want).magnitude, 0.0, 1.0);
                Assert.Same(turned, aim.PutInto(turned, "somebody else", psi));
                met++;
            }
            Assert.InRange(met, 5, 36);
            Assert.False(aim.Meets(double.NaN));
            Assert.Same(ship, aim.TrajectoryOf(ship, 0.0));
        }

        [Fact]
        public void AMoonThatCannotBeRead_IsDeclined_AndSaysWhy()
        {
            Assert.Null(Aim(0.1, 88.0, false, out _, out string reason));
            Assert.Equal("the moon goes round over the planet's poles", reason);
            var none = new List<MoonTrip.Piece>();
            Assert.Null(MoonArrivalAim.TryRead(MoonTrip.ReadNear(none, "Planet", "Moon"), none, default(StationLiveOrbit),
                default(TrajectoryMath.BoundaryFrame.BodyRotation), MoonGM, Reach,
                MoonArrivalAim.MoonPart.TurnsWithPath, out reason));
            Assert.Equal("the flight's way to the moon is not known", reason);
        }

        // Only what the flight does between the two counts: a pass of another moon on the way is no crossing, and
        // neither is what lies before the arrival.
        [Fact]
        public void TheWayToTheMoon_IsReadFromTheArrivalOn()
        {
            var rec = new Recording
            {
                RecordingId = "ship", VesselPersistentId = 7,
                OrbitSegments = new List<OrbitSegment>
                {
                    At("Sun", 0.0, 100.0), At("Planet", 100.0, 200.0), At("Other", 200.0, 220.0), At("Planet", 220.0, 300.0),
                    At("Moon", 300.0, 400.0), At("Planet", 400.0, 500.0),
                },
            };
            MoonTrip Read(double from) => MoonTrip.ReadNear(
                new List<MoonTrip.Piece> { new MoonTrip.Piece { Recording = rec, FromUT = from, ToUT = double.PositiveInfinity } },
                "Planet", "Moon");
            Assert.Equal(new[] { 300.0, 400.0 }, Read(100.0).CrossingUTs);
            Assert.Equal(new[] { 400.0 }, Read(350.0).CrossingUTs);
            Assert.Equal(7u, Read(100.0).ShipCrossings[0].Ship);

            OrbitSegment At(string body, double a, double b) => new OrbitSegment { bodyName = body, startUT = a, endUT = b };
        }
    }
}
