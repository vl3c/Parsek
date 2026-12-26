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

        private static OrbitSegment MoonOrbit(double ecc, double inclination, double size = 4e7) => new OrbitSegment
        {
            bodyName = "Planet", semiMajorAxis = size, eccentricity = ecc, inclination = inclination,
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

        private static MoonArrivalAim Aim(
            double ecc, double inclination, bool touchesMoon, out Recording ship, out string reason, double size = 4e7)
        {
            OrbitSegment moon = MoonOrbit(ecc, inclination, size);
            return Aim(moon, ship = Ship(moon), touchesMoon, out reason);
        }

        private static MoonArrivalAim Aim(OrbitSegment moon, Recording ship, bool touchesMoon, out string reason)
            => Aim(moon, ship, touchesMoon ? MoonArrivalAim.MoonPart.TurnsWithGround : MoonArrivalAim.MoonPart.TurnsWithPath, out reason);

        private static MoonArrivalAim Aim(OrbitSegment moon, Recording ship, MoonArrivalAim.MoonPart part, out string reason)
            => Aim(moon, new List<MoonTrip.Piece>
                { new MoonTrip.Piece { Recording = ship, FromUT = 0.0, ToUT = double.PositiveInfinity } }, part, out reason);

        private static MoonArrivalAim Aim(OrbitSegment moon, List<MoonTrip.Piece> pieces, MoonArrivalAim.MoonPart part, out string reason)
        {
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
                ClockDegreesOf = (shift, psi) => aim.ClockDegrees(psi), PathDegreesOf = aim.PathDegrees,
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
            Assert.All(turns, psi => Assert.Equal(a.InWindow(0.0).Meets(psi), b.InWindow(0.0).Meets(psi)));
            Assert.Contains(turns, psi => psi != 0.0 && b.InWindow(0.0).Meets(psi));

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
            Assert.All(turns.Where(psi => aim.InWindow(0.0).Meets(psi)), psi => Assert.True(aim.InWindow(0.0).Reaches(psi)));
            Assert.Contains(turns, psi => aim.InWindow(0.0).Reaches(psi) && !aim.InWindow(0.0).Meets(psi));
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
            Assert.All(turns, psi => Assert.True(path.InWindow(0.0).Meets(psi)));
            int right = turns.Count(psi => station.InWindow(0.0).Meets(psi)), wide = turns.Count(psi => station.InWindow(0.0).Reaches(psi));
            Assert.True(station.InWindow(0.0).Meets(0.0));
            Assert.All(turns.Where(psi => station.InWindow(0.0).Meets(psi)), psi => Assert.True(station.InWindow(0.0).Reaches(psi)));
            Assert.InRange(right, 120, 180);
            Assert.InRange(wide, right + 30, 240);
            Assert.False(station.TellsApart.SequenceEqual(path.TellsApart));
            Assert.Contains("partThere=StaysWithStation", station.InWindow(0.0).Describe(25.0));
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
                if (psi == 0.0 || !aim.InWindow(0.0).Meets(psi))
                    continue;
                List<OrbitSegment> turned = ship.OrbitSegments.ConvertAll(s => ReaimSegmentAssembler.RotateLanForParkRephase(s, psi));
                List<OrbitSegment> aimed = aim.InWindow(0.0).PutInto(turned, "ship", psi);
                OrbitSegment last = aimed.Last(s => s.bodyName == "Planet");
                Assert.Equal(Crossing, last.endUT);
                double c = Math.Cos(psi * Degree), n = Math.Sin(psi * Degree);
                var want = new Vector3d(c * recorded.x - n * recorded.y, n * recorded.x + c * recorded.y, recorded.z);
                Assert.InRange((Edge(last, aim.ClockDegrees(psi)) - want).magnitude, 0.0, 1.0);
                Assert.Same(turned, aim.InWindow(0.0).PutInto(turned, "somebody else", psi));
                met++;
            }
            Assert.InRange(met, 5, 36);
            Assert.False(aim.InWindow(0.0).Meets(double.NaN));
            Assert.Same(ship, aim.InWindow(0.0).TrajectoryOf(ship, 0.0));
        }

        // The same ship past the moon: out of its space again and on round the planet to the end of its record.
        private static Recording ShipPast(OrbitSegment moonOrbit, out double leavesUT)
        {
            Recording ship = Ship(moonOrbit);
            TwoBodyOrbit pass = Orbit(ship.OrbitSegments[1], MoonGM);
            leavesUT = Crossing + 60.0;
            Vector3d p, v;
            do
                pass.GetStateAtUT(leavesUT += 1.0, out p, out v);
            while (p.magnitude < Reach);
            OrbitSegment over = ship.OrbitSegments[1];
            over.endUT = leavesUT;
            ship.OrbitSegments[1] = over;
            Orbit(moonOrbit, PlanetGM).GetStateAtUT(leavesUT, out Vector3d at, out Vector3d moves);
            Assert.True(TwoBodyOrbit.TryCreate(at + p, moves + v, PlanetGM, leavesUT, out TwoBodyOrbit on));
            ship.OrbitSegments.Add(BallisticExtrapolator.CreateSegmentStoredFrame(on, "Planet", leavesUT, leavesUT + 30000.0));
            return ship;
        }

        // catches: a launch passed over, or a burn drawn, only for a probe to come back to a path nothing waits for it on.
        [Theory]
        [InlineData("coasts", true)]
        [InlineData("burns later", false)]
        [InlineData("comes down", false)]
        [InlineData("falls to the ground", false)]
        [InlineData("meets another ship", false)]
        [InlineData("goes round for laps", false)]
        public void AfterItsLastMoon_AShipThatOnlyCoasts_GoesWhereverItLeftTheMoonTo(string after, bool free)
        {
            OrbitSegment moon = MoonOrbit(0.17, 4.25);
            Recording ship = ShipPast(moon, out double leavesUT);
            OrbitSegment on = ship.OrbitSegments[2];
            var pieces = new List<MoonTrip.Piece> { new MoonTrip.Piece { Recording = ship, FromUT = 0.0, ToUT = double.PositiveInfinity } };
            if (after == "burns later")
            {
                on.endUT = leavesUT + 20000.0;
                ship.OrbitSegments[2] = on;
                on.startUT = on.endUT;
                on.endUT += 10000.0;
                on.semiMajorAxis *= 1.05;
                ship.OrbitSegments.Add(on);
            }
            else if (after == "comes down")
                ship.TrackSections.Add(new TrackSection
                {
                    referenceFrame = ReferenceFrame.Absolute, environment = SegmentEnvironment.Atmospheric,
                    startUT = leavesUT + 29900.0, endUT = leavesUT + 30000.0, frames = new List<TrajectoryPoint>(),
                });
            else if (after == "falls to the ground")
            {
                // Its predicted fall is one more orbit, the same one, to where it hits; no part of it is a flight in the air.
                ship.TerminalStateValue = TerminalState.Destroyed;
                on.endUT = leavesUT + 20000.0;
                ship.OrbitSegments[2] = on;
                on.startUT = on.endUT;
                on.endUT += 10000.0;
                on.isPredicted = true;
                ship.OrbitSegments.Add(on);
            }
            else if (after == "goes round for laps")
            {
                on.endUT = leavesUT + 3.0 * Orbit(on, PlanetGM).Period;
                ship.OrbitSegments[2] = on;
            }
            else if (after == "meets another ship")
            {
                var other = new Recording { RecordingId = "other", VesselPersistentId = 8 };
                on.startUT = leavesUT + 25000.0;
                other.OrbitSegments.Add(on);
                pieces.Add(new MoonTrip.Piece { Recording = other, FromUT = 0.0, ToUT = double.PositiveInfinity });
            }
            MoonArrivalAim aim = Aim(moon, pieces, MoonArrivalAim.MoonPart.TurnsWithPath, out string reason);
            Assert.True(aim != null, reason);
            Assert.Equal(free, aim.ToString().Contains("freeFrom"));
            if (!free)
                return;
            TwoBodyOrbit rounds = Orbit(moon, PlanetGM), pass = Orbit(ship.OrbitSegments[1], MoonGM);
            pass.GetStateAtUT(leavesUT, out Vector3d edge, out Vector3d speed);
            for (double psi = -170.0; psi <= 180.0; psi += 10.0)
            {
                if (psi == 0.0)
                    continue;
                Assert.Contains("from burn=0.0m/s edgeStep=0.00", aim.InWindow(0.0).Describe(psi));
                OrbitSegment last = aim.InWindow(0.0).PutInto(
                    ship.OrbitSegments.ConvertAll(s => ReaimSegmentAssembler.RotateLanForParkRephase(s, psi)), "ship", psi).Last();
                Assert.Equal(leavesUT, last.startUT);
                Assert.Equal(leavesUT + 30000.0, last.endUT);
                Orbit(last, PlanetGM).GetStateAtUT(leavesUT, out Vector3d p, out Vector3d v);
                rounds.GetStateAtUT(leavesUT + aim.ClockDegrees(psi) / 360.0 * rounds.Period, out Vector3d at, out Vector3d moves);
                Assert.InRange((p - at - MoonBend.Turn(edge, psi * Degree)).magnitude, 0.0, 1.0);
                Assert.InRange((v - moves - MoonBend.Turn(speed, psi * Degree)).magnitude, 0.0, 0.01);
            }
        }

        // The ship falls towards the planet's middle past its moon and its record ends half way down; the recorded orbit goes on into
        // the ground, which nobody saw.
        // catches: a launch whose faster fall leads through the planet, let pass because the recorded orbit would have come lower still.
        [Theory]
        [InlineData(0.0, 0.0, true)]
        [InlineData(-300.0, 0.0, true)]
        [InlineData(-900.0, 0.0, false)]
        [InlineData(-900.0, 400.0, true)]
        public void AfterItsLastMoon_NoShipGoesThroughThePlanet(double faster, double sideways, bool flies)
        {
            var edge = new Vector3d(4e7, 0.0, 0.0);
            var falls = new Vector3d(-600.0, 50.0, 0.0);
            Assert.True(TwoBodyOrbit.TryCreate(edge, falls, PlanetGM, 0.0, out TwoBodyOrbit recorded));
            recorded.GetStateAtUT(28000.0, out Vector3d end, out Vector3d endVelocity);
            Assert.True(recorded.PeriapsisRadius < 6e5 && end.magnitude > 1e7);
            foreach (double ground in new[] { 6e5, double.PositiveInfinity })
            {
                var coast = new MoonBend(1, false, 0.0, 28000.0, PlanetGM, end, endVelocity, edge, falls) { GoesFree = true, GroundRadius = ground };
                // With the ground unknown no lower than the ship was, or a little.
                Assert.Equal(flies && (faster == 0.0 || ground == 6e5),
                    coast.TryAim(0.0, 0.0, Vector3d.zero, new Vector3d(faster, sideways, 0.0), out _));
            }
        }

        // A moon and its own moon, whose round is 1 / 18.36 of the outer one's (Tal's is about 1 / 20 of Wal's).
        private static MoonOfAMoonArrivalAim Nested(out MoonArrivalAim outer, out MoonArrivalAim inner)
        {
            outer = Aim(0.0, 1.9, false, out _, out string why, 4e7 * Math.Pow(18.36, 2.0 / 3.0));
            Assert.True(outer != null, why);
            inner = Aim(0.0, 2.8, true, out _, out why);
            Assert.True(inner != null, why);
            return new MoonOfAMoonArrivalAim(outer, inner);
        }

        // catches: ships that reach the inner moon beside its place, a wait longer than one round of the outer moon, and
        // an outer moon further from its place than the rounds of the inner one leave it.
        [Fact]
        public void AMoonOfAMoon_IsMetInItsPlace_AndTheOuterOneAsNearAsItsRoundsAllow()
        {
            MoonOfAMoonArrivalAim both = Nested(out MoonArrivalAim outer, out MoonArrivalAim inner);
            double lap = outer.LapSeconds, step = inner.LapSeconds;
            Assert.InRange(lap / step, 18.3, 18.4);
            for (double shift = 0.0; shift < 3.0 * lap; shift += 0.0713 * lap)
                for (double psi = -175.0; psi <= 180.0; psi += 5.0)
                {
                    double later = both.MetLaterBySeconds(shift, psi);
                    Assert.InRange(later, shift - 1e-3, shift + lap);
                    Assert.InRange(Math.Abs(Off(later, inner, psi)), 0.0, 1e-3);
                    double off = Math.Abs(Off(later, outer, psi));
                    for (double other = later - Math.Floor((later - shift) / step) * step; other < shift + lap - 1e-3; other += step)
                        Assert.True(off <= Math.Abs(Off(other, outer, psi)) + 1e-3, $"shift={shift} psi={psi}: {other - later} s later is nearer");
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(both.ClockDegrees(shift, psi) - later / lap * 360.0)), 0.0, 1e-6);
                    TurnedBodies turned = both.InWindow(shift).BodiesAt("Planet", psi);
                    Assert.Equal((inner.MoonName, inner.MoonExtraDegrees(psi)), (turned.Moon, turned.MoonExtraDegrees));
                    Assert.Equal((outer.MoonName, 0.0), (turned.OuterMoon, turned.OuterExtraDegrees));
                }

            double Off(double later, MoonArrivalAim moon, double psi)
                => Math.IEEERemainder(later - moon.ClockDegrees(psi) / 360.0 * moon.LapSeconds, moon.LapSeconds);
        }

        // catches: a clock that lets the ships arrive at the wrong round of the inner moon, which a window of its own shift
        // would show only as a step at the edge.
        [Fact]
        public void WhereTheClockLeavesNoWait_TheInnerMoonIsInItsPlace()
        {
            MoonOfAMoonArrivalAim both = Nested(out MoonArrivalAim outer, out MoonArrivalAim inner);
            double lap = outer.LapSeconds;
            var hold = new LandingTurnHold.Terms
            {
                FirstArrivalShiftSeconds = 40.7 * lap, FirstHoldSeconds = 0.3 * lap, CadenceSeconds = 41.37 * lap, TargetDaySeconds = lap,
                ClockDegreesOf = both.ClockDegrees, PathDegreesOf = both.PathDegrees,
            };
            hold = hold.ArrivingLater(1234.5);
            for (long window = 0; window < 12; window++)
            {
                Assert.Equal((40.7 + 41.37 * window) * lap + 1234.5, hold.ArrivalShiftSeconds(window), 3);
                for (double psi = -160.0; psi <= 180.0; psi += 20.0)
                {
                    double arrives = hold.ArrivalShiftSeconds(window) + hold.HoldSeconds(window, psi);
                    Assert.Equal(both.MetLaterBySeconds(hold.ArrivalShiftSeconds(window), psi), arrives, 1);
                }
            }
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
        }

        // catches: a ship let go round the inner moon that flies out to the outer one after every other ship has left it,
        // taken for one that comes in from the planet's space there: nothing recorded leads it in, so nothing was aimed.
        [Fact]
        public void AShipAtTheInnerMoon_IsAtTheOuterOne()
        {
            var pieces = new List<MoonTrip.Piece>();
            Fly(7, At("Planet", 0.0, 100.0), At("Moon", 100.0, 200.0), At("Inner", 200.0, 300.0), At("Moon", 300.0, 400.0), At("Planet", 400.0, 500.0));
            Fly(8, At("Inner", 250.0, 600.0), At("Moon", 600.0, 700.0));
            Assert.Equal(new[] { 100.0, 400.0 }, MoonTrip.ReadNear(pieces, "Planet", "Moon", moonOfTheMoon: "Inner").CrossingUTs);
            Assert.Equal(new[] { 200.0, 300.0, 600.0 }, MoonTrip.ReadNear(pieces, "Moon", "Inner").CrossingUTs);
            // Without the inner moon's name: ship 8 seems to come from outside.
            Assert.Equal(new[] { 100.0, 400.0, 600.0 }, MoonTrip.ReadNear(pieces, "Planet", "Moon").CrossingUTs);

            void Fly(uint ship, params OrbitSegment[] orbits) => pieces.Add(new MoonTrip.Piece
            {
                Recording = new Recording { RecordingId = "r" + ship, VesselPersistentId = ship, OrbitSegments = orbits.ToList() },
                FromUT = 0.0, ToUT = double.PositiveInfinity,
            });
        }

        private static OrbitSegment At(string body, double a, double b) => new OrbitSegment { bodyName = body, startUT = a, endUT = b };
    }
}
