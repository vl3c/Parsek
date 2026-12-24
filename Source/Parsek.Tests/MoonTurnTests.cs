using System;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The launches of a flight between a planet and one of its own moons (<see cref="MoonTurn"/>,
    /// docs/dev/plans/plan-route-catch-up-hop.md section 10), on the stock moons and on made-up ones:
    /// what qualifies is decided by numbers alone.
    /// </summary>
    public class MoonTurnTests
    {
        private const double Tau = 2.0 * Math.PI;

        private static MoonTrip Trip(MoonSystemBodies bodies, string moon, bool planetGround, bool moonGround,
            params double[] crossingUTs)
            => new MoonTrip
            {
                PlanetName = bodies.ReferenceBodyName(moon), MoonName = moon,
                TouchesPlanet = planetGround, TouchesMoon = moonGround,
                CrossingUTs = crossingUTs.Length > 0 ? crossingUTs : new[] { 16400.0 },
            };

        private static MoonTurn Read(MoonSystemBodies bodies, MoonTrip trip, out string reason)
            => MoonTurn.TryBuild(trip, bodies.ReadBodyOrbit(trip.MoonName), bodies.BodyRotationOf(trip.PlanetName).Value,
                bodies.RotationPeriod(trip.MoonName), bodies.SoiRadius(trip.MoonName), out reason);

        private static MoonTurn Build(MoonSystemBodies bodies, MoonTrip trip)
        {
            MoonTurn turn = Read(bodies, trip, out string reason);
            Assert.True(turn != null, reason);
            Assert.Null(reason);
            return turn;
        }

        private static string Declines(MoonSystemBodies bodies, MoonTrip trip)
        {
            Assert.Null(Read(bodies, trip, out string reason));
            return reason;
        }

        // How far the ground of a body has turned away from the path after the offset, in metres on it.
        private static double GroundSlip(MoonSystemBodies bodies, MoonTurn turn, string body, double offset)
        {
            double angle = turn.TurnRadians(offset) * turn.PathTurn.ShareAt(body, offset) - Tau * offset / bodies.RotationPeriod(body);
            return Math.Abs(Math.IEEERemainder(angle, Tau)) * bodies.Radius(body);
        }

        private static void AssertEveryStepFits(MoonSystemBodies bodies, MoonTurn turn, MoonTrip trip, double withinMeters)
        {
            for (int k = 1; k <= 500; k++)
            {
                double offset = k * turn.PeriodSeconds;
                Assert.True(turn.TryReadPass(offset, out double leftover, out double miss));
                Assert.InRange(miss, 0.0, withinMeters);
                Assert.InRange(leftover, 0.0, turn.ToleranceSeconds);
                if (trip.TouchesPlanet)
                    Assert.InRange(GroundSlip(bodies, turn, trip.PlanetName, offset), 0.0, 1.0);
                if (trip.TouchesMoon)
                    Assert.InRange(GroundSlip(bodies, turn, trip.MoonName, offset), 0.0, 1.0);
            }
        }

        // The number the plan works out by hand: every 25,504 s, 66 degrees further on each time.
        [Fact]
        public void FromKerbinToTheMun_LaunchSiteAndMunLineUpEvery25504Seconds()
        {
            var bodies = new MoonSystemBodies();
            MoonTrip trip = Trip(bodies, "Mun", true, true);
            MoonTurn turn = Build(bodies, trip);
            Assert.InRange(turn.PeriodSeconds, 25503.0, 25505.0);
            Assert.InRange(turn.TurnRadians(turn.PeriodSeconds) % Tau * 180.0 / Math.PI, 66.0, 66.2);
            Assert.Equal(1.0, turn.UsableShare);
            Assert.False(turn.AnyTime);
            Assert.Same(LoopPathTurn.WithGround, turn.PathTurn);
            AssertEveryStepFits(bodies, turn, trip, 5.0);
        }

        // Between two steps the Mun is not where the turned flight goes.
        [Fact]
        public void BetweenTwoSteps_TheMoonIsOutOfPlace()
        {
            var bodies = new MoonSystemBodies();
            MoonTurn turn = Build(bodies, Trip(bodies, "Mun", true, true));
            Assert.True(double.IsNaN(turn.LeftoverOrNaN(10.5 * turn.PeriodSeconds)));
            Assert.False(turn.TryReadPass(double.NaN, out _, out _));
            Assert.True(double.IsNaN(turn.LeftoverOrNaN(double.PositiveInfinity)));
        }

        // A round trip passes the edge of the moon's space twice: both times the moon has to be there.
        [Fact]
        public void TheWayBack_IsReadToo()
        {
            var bodies = new MoonSystemBodies();
            MoonSystemBodies.Body mun = bodies["Mun"];
            mun.Ecc = 0.03;
            double lap = bodies.OrbitPeriod("Mun");
            MoonTurn there = Build(bodies, Trip(bodies, "Mun", true, true, 16400.0));
            MoonTurn both = Build(bodies, Trip(bodies, "Mun", true, true, 16400.0, 16400.0 + 0.4 * lap));
            bool worse = false;
            for (int k = 1; k < 60; k++)
            {
                Assert.True(there.TryReadPass(k * there.PeriodSeconds, out _, out double one));
                Assert.True(both.TryReadPass(k * both.PeriodSeconds, out _, out double two));
                Assert.True(two >= one);
                worse |= two > one + 1000.0;
            }
            Assert.True(worse);
        }

        // Every stock moon, by its numbers.
        [Theory]
        [InlineData("Mun", true)]
        [InlineData("Mun", false)]
        [InlineData("Laythe", true)]
        [InlineData("Laythe", false)]
        [InlineData("Vall", false)]
        [InlineData("Tylo", false)]
        public void AMoonOverTheEquator_Qualifies(string moon, bool planetGround)
        {
            var bodies = new MoonSystemBodies();
            MoonTrip trip = Trip(bodies, moon, planetGround, true);
            MoonTurn turn = Build(bodies, trip);
            Assert.Equal(1.0, turn.UsableShare);
            AssertEveryStepFits(bodies, turn, trip, 0.01 * bodies.SoiRadius(moon));
        }

        [Theory]
        [InlineData("Minmus")]
        [InlineData("Gilly")]
        [InlineData("Bop")]
        [InlineData("Pol")]
        public void ATiltedMoon_KeepsItsWindows(string moon)
        {
            var bodies = new MoonSystemBodies();
            Assert.Contains("only a whole lap", Declines(bodies, Trip(bodies, moon, false, false)));
            Assert.Contains("too tilted or stretched", Declines(bodies, Trip(bodies, moon, true, false)));
        }

        // Nothing of the planet has to stay in place, so nothing has to be waited for: the path turns
        // with the moon, and the planet's ground by less than its own turning.
        [Fact]
        public void FromAnOrbitRoundThePlanet_AnyTimeFits()
        {
            var bodies = new MoonSystemBodies();
            MoonTrip trip = Trip(bodies, "Laythe", false, true);
            MoonTurn turn = Build(bodies, trip);
            Assert.True(turn.AnyTime);
            Assert.Equal(bodies.OrbitPeriod("Laythe") / 360.0, turn.PeriodSeconds, 6);
            Assert.Equal(1.0, turn.PathTurn.ShareAt("Laythe", 1.0e6));
            Assert.Equal(bodies.RotationPeriod("Jool") / bodies.OrbitPeriod("Laythe"), turn.PathTurn.ShareAt("Jool", 1.0e6), 12);
            Assert.True(turn.TryReadPass(12345.678, out _, out double miss));
            Assert.InRange(miss, 0.0, 5.0);
        }

        // Every moon of Outer Planets Mod, by its numbers: moons of the ringed planet, two that share an
        // orbit, a moon of a moon, one that goes round backwards and one that hangs over its planet.
        // Those over the equator qualify whatever they go round.
        [Theory]
        [InlineData("Slate", true, true)]
        [InlineData("Polta", true, true)]
        [InlineData("Wal", true, true)]
        [InlineData("Tal", true, true)]
        [InlineData("Karen", true, false, "hangs almost still")]
        [InlineData("Karen", false, true)]
        [InlineData("Hale", true, false, "too tilted")]
        [InlineData("Hale", false, false, "only a whole lap")]
        [InlineData("Slate", false, false, "only a whole lap")]
        [InlineData("Ike", true, false, "only a whole lap")]
        [InlineData("Polta", false, false, "only a whole lap")]
        [InlineData("Eeloo", true, false, "too tilted")]
        [InlineData("Ovok", true, false, "too tilted")]
        [InlineData("Tekto", true, false, "too tilted")]
        [InlineData("Priax", true, false, "too tilted")]
        [InlineData("Thatmo", true, false, "same side")]
        [InlineData("Nissee", true, false, "same side")]
        public void EveryOuterMoon_IsReadByItsNumbers(string moon, bool planetGround, bool qualifies, string why = null)
        {
            MoonSystemBodies bodies = MoonSystemBodies.WithOuterPlanets();
            MoonTrip trip = Trip(bodies, moon, planetGround, true);
            MoonTurn turn = Read(bodies, trip, out string reason);
            Assert.True((turn != null) == qualifies, turn?.ToString() ?? reason);
            if (!qualifies)
            {
                Assert.Contains(why, reason);
                return;
            }
            int good = 0;
            for (int k = 1; k <= 500; k++)
            {
                double offset = k * turn.PeriodSeconds;
                if (double.IsNaN(turn.LeftoverOrNaN(offset)))
                    continue;
                good++;
                Assert.InRange(GroundSlip(bodies, turn, moon, offset), 0.0, 1.0);
                if (planetGround)
                    Assert.InRange(GroundSlip(bodies, turn, trip.PlanetName, offset), 0.0, 1.0);
            }
            Assert.InRange(good, turn.AnyTime ? 500 : 100, 500);
        }

        // catches: a pair that drifts round once in decades taken for one with a step of decades. It keeps
        // its windows, which use the years the moon is in place.
        [Fact]
        public void AMoonThatDriftsRoundOnceInDecades_KeepsItsWindows()
        {
            MoonSystemBodies bodies = Outer("Partner", 4.0e7, 0.0, 0.0, 3.0e6, true);
            bodies["Outer"].RotationPeriod = bodies.OrbitPeriod("Partner") * (1.0 + 2.0e-4);
            Assert.Contains("hangs almost still", Declines(bodies, Trip(bodies, "Partner", true, true)));
            // From orbit round the planet there is no ground for it to hang over.
            Assert.True(Build(bodies, Trip(bodies, "Partner", false, true)).AnyTime);
            // Nearer still it stays in place for years, then for centuries it does not.
            bodies["Outer"].RotationPeriod = bodies.OrbitPeriod("Partner") * (1.0 + 9.0e-6);
            Assert.Contains("hangs almost still", Declines(bodies, Trip(bodies, "Partner", true, true)));
        }

        // catches: steps that almost close on the moon's lap judged by the first years alone, which find the
        // moon in place on every one; later they stand where it is not, for lifetimes.
        [Theory]
        [InlineData(5.0, 0.0)]
        [InlineData(0.0, 0.1)]
        public void AStepThatNearlyClosesOnTheMoonsLap_IsReadAHundredYearsAhead(double inclination, double eccentricity)
        {
            MoonSystemBodies bodies = Outer("Partner", 4.0e7, inclination, eccentricity, 3.0e6, true);
            bodies["Outer"].RotationPeriod = 0.5 * bodies.OrbitPeriod("Partner") * (1.0 + 1.0e-4);
            Assert.Contains("too tilted or stretched", Declines(bodies, Trip(bodies, "Partner", true, true)));
        }

        // ---- made-up systems, in the shapes the planet packs have ----

        private static MoonSystemBodies Outer(string moon, double sma, double inc, double ecc, double soi, bool locked,
            double moonSpin = 0.0, double planetSpin = 40000.0)
            => new MoonSystemBodies()
                .With(new MoonSystemBodies.Body
                {
                    Name = "Outer", Parent = "Sun", GravParameter = 1.2e13, Radius = 3.0e6, SoiRadius = 2.0e9,
                    RotationPeriod = planetSpin, Sma = 2.0e11,
                })
                .With(new MoonSystemBodies.Body
                {
                    Name = moon, Parent = "Outer", GravParameter = 2.0e10, Radius = 2.0e5, SoiRadius = soi,
                    RotationPeriod = moonSpin, Locked = locked, Sma = sma, Inc = inc, Ecc = ecc, Lan = 33.0, ArgPe = 12.0,
                    MeanAnomaly = 0.4,
                });

        // catches: the moon's direction dropped. A moon going round the other way meets the launch
        // site more often than the planet turns.
        [Fact]
        public void AMoonGoingRoundTheOtherWay_LinesUpMoreOften()
        {
            MoonSystemBodies bodies = Outer("Backwards", 4.0e7, 180.0, 0.0, 3.0e6, false);
            double lap = bodies.OrbitPeriod("Backwards");
            bodies["Backwards"].RotationPeriod = -lap;
            MoonTrip trip = Trip(bodies, "Backwards", true, true);
            MoonTurn turn = Build(bodies, trip);
            Assert.Equal(1.0 / (1.0 / 40000.0 + 1.0 / lap), turn.PeriodSeconds, 3);
            AssertEveryStepFits(bodies, turn, trip, 5.0);
        }

        [Fact]
        public void APlanetTurningTheOtherWay_LinesUpMoreOften()
        {
            MoonSystemBodies bodies = Outer("Moon", 4.0e7, 0.0, 0.0, 3.0e6, true, planetSpin: -40000.0);
            MoonTrip trip = Trip(bodies, "Moon", true, true);
            MoonTurn turn = Build(bodies, trip);
            Assert.Equal(1.0 / (1.0 / 40000.0 + 1.0 / bodies.OrbitPeriod("Moon")), turn.PeriodSeconds, 3);
            AssertEveryStepFits(bodies, turn, trip, 5.0);
        }

        // Two bodies that always show each other the same side: the moon hangs over one place, so it
        // is as recorded at any time.
        [Fact]
        public void AMoonStandingOverThePlanetsGround_FitsAtAnyTime()
        {
            MoonSystemBodies bodies = Outer("Partner", 4.0e7, 0.0, 0.0, 3.0e6, true);
            bodies["Outer"].RotationPeriod = bodies.OrbitPeriod("Partner");
            MoonTrip trip = Trip(bodies, "Partner", true, true);
            MoonTurn turn = Build(bodies, trip);
            Assert.True(turn.AnyTime);
            Assert.Same(LoopPathTurn.WithGround, turn.PathTurn);
            AssertEveryStepFits(bodies, turn, trip, 5.0);
        }

        // The tilt alone does not decide: it is the reach of the moon's gravity against how far the
        // tilt carries the moon off the path.
        [Fact]
        public void ASlightlyTiltedMoon_QualifiesByItsReach()
        {
            MoonTurn far = Build(Outer("Wide", 4.0e7, 2.0, 0.0, 1.0e7, true), Trip(Outer("Wide", 4.0e7, 2.0, 0.0, 1.0e7, true), "Wide", true, true));
            Assert.InRange(far.UsableShare, 0.25, 1.0);
            MoonSystemBodies near = Outer("Narrow", 4.0e7, 2.0, 0.0, 1.0e6, true);
            Assert.Contains("too tilted", Declines(near, Trip(near, "Narrow", true, true)));
            // Tilted and going backwards.
            MoonSystemBodies back = Outer("Tilted", 4.0e7, 157.0, 0.0, 3.0e6, true);
            back["Tilted"].Locked = false;
            back["Tilted"].RotationPeriod = -back.OrbitPeriod("Tilted");
            Assert.Contains("too tilted", Declines(back, Trip(back, "Tilted", true, true)));
        }

        // A moon with a day of its own: its ground would turn away under a turned landing. A flight that
        // only goes round it has no ground to keep.
        [Fact]
        public void AMoonWithItsOwnDay_IsFlownToOnlyWithoutLanding()
        {
            MoonSystemBodies bodies = Outer("Spinner", 4.0e7, 0.0, 0.0, 3.0e6, false, 9000.0);
            Assert.Contains("same side", Declines(bodies, Trip(bodies, "Spinner", true, true)));
            MoonTrip orbitOnly = Trip(bodies, "Spinner", true, false);
            MoonTurn turn = Build(bodies, orbitOnly);
            AssertEveryStepFits(bodies, turn, orbitOnly, 5.0);
            // Its share: the path's rate over its own.
            Assert.Equal(9000.0 / 40000.0, turn.PathTurn.ShareAt("Spinner", 1.0e6), 12);
            Assert.Equal(1.0, turn.PathTurn.ShareAt("Outer", 1.0e6));
        }

        [Fact]
        public void WhatIsNotKnown_Declines()
        {
            var bodies = new MoonSystemBodies();
            MoonTrip trip = Trip(bodies, "Mun", true, true);
            Assert.Null(MoonTurn.TryBuild(trip, default, bodies.BodyRotationOf("Kerbin").Value, 138984.0, 2.4e6, out string reason));
            Assert.Contains("orbit is not known", reason);
            // The orbit of a moon of another planet.
            Assert.Null(MoonTurn.TryBuild(trip, bodies.ReadBodyOrbit("Ike"), bodies.BodyRotationOf("Kerbin").Value, 138984.0, 2.4e6, out reason));
            Assert.Contains("orbit is not known", reason);
            TrajectoryMath.BoundaryFrame.BodyRotation still = bodies.BodyRotationOf("Kerbin").Value;
            still.Rotates = false;
            Assert.Null(MoonTurn.TryBuild(trip, bodies.ReadBodyOrbit("Mun"), still, 138984.0, 2.4e6, out reason));
            Assert.Contains("does not turn", reason);
            Assert.Null(MoonTurn.TryBuild(trip, bodies.ReadBodyOrbit("Mun"), bodies.BodyRotationOf("Kerbin").Value,
                bodies.RotationPeriod("Mun"), double.NaN, out reason));
            Assert.Contains("way to the moon", reason);
            Assert.Contains("way to the moon", Declines(bodies, Trip(bodies, "Mun", true, true, 100.0, double.NaN)));
            trip.CrossingUTs = null;
            Assert.Contains("way to the moon", Declines(bodies, trip));
            Assert.Null(MoonTurn.TryBuild(Trip(bodies, "Mun", true, false), bodies.ReadBodyOrbit("Mun"),
                bodies.BodyRotationOf("Kerbin").Value, double.NaN, 2.4e6, out reason));
            Assert.Contains("same side", reason);
        }
    }
}
