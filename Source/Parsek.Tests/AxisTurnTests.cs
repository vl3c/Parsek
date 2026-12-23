using System;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The turn about a tilted axis that a looped launch from Minmus makes
    /// (<see cref="TrajectoryMath.AxisTurn"/>), on plain numbers.</summary>
    public class AxisTurnTests
    {
        private const double Deg = Math.PI / 180.0;
        private static readonly Vector3d Pole = new Vector3d(0, 0, 1);

        private static Vector3d Place(double lat, double lon)
            => new Vector3d(Math.Cos(lat * Deg) * Math.Cos(lon * Deg), Math.Cos(lat * Deg) * Math.Sin(lon * Deg), Math.Sin(lat * Deg));

        private static void Same(Vector3d a, Vector3d b) => Assert.InRange((a - b).magnitude, 0.0, 1e-12);

        [Fact]
        public void AQuarterTurn_AboutEachAxis_IsRightHanded()
        {
            Same(new Vector3d(0, 1, 0), TrajectoryMath.AxisTurn.About(Pole, 90.0).Rotate(new Vector3d(1, 0, 0)));
            Same(new Vector3d(0, 0, 1), TrajectoryMath.AxisTurn.About(new Vector3d(1, 0, 0), 90.0).Rotate(new Vector3d(0, 1, 0)));
            Same(new Vector3d(1, 0, 0), TrajectoryMath.AxisTurn.About(new Vector3d(0, 1, 0), 450.0).Rotate(new Vector3d(0, 0, 1)));
        }

        // About the pole it is what the Mun's turn does: a longitude, a node.
        [Theory]
        [InlineData(37.5)]
        [InlineData(-161.0)]
        [InlineData(304.0)]
        public void AboutThePole_ItIsALongitudeAndANode(double turn)
        {
            TrajectoryMath.AxisTurn t = TrajectoryMath.AxisTurn.About(Pole, turn);
            double lat = -42.0, lon = 17.0;
            t.TurnPlace(ref lat, ref lon);
            Assert.Equal(-42.0, lat, 10);
            Same(Place(-42.0, 17.0 + turn), Place(lat, lon));
            double inc = 23.0, lan = 78.0, argPe = 200.0;
            t.TurnElements(ref inc, ref lan, ref argPe);
            Assert.Equal(23.0, inc, 9);
            Same(Place(0.0, 78.0 + turn), Place(0.0, lan));
            Assert.Equal(200.0, argPe, 9);
        }

        // An orbit's plane and periapsis are turned as directions, on both sides of the equator plane, also
        // where the turned orbit has no node, and turning back gives the recorded one.
        [Theory]
        [InlineData(6.0, 78.0, 10.0, 6.0, 78.0, 114.0)]    // in the axis's own plane: only the periapsis moves
        [InlineData(0.0, 0.0, 33.0, 6.0, 78.0, 64.0)]      // equatorial, no node to start from
        [InlineData(12.0, 258.0, 33.0, 6.0, 78.0, 184.0)]
        [InlineData(178.0, 40.0, 300.0, 6.0, 78.0, 243.0)] // the wrong way round
        [InlineData(89.0, 10.0, 90.0, 6.0, 78.0, 327.0)]
        public void AnOrbit_TurnsAsAWhole(double inc, double lan, double argPe, double axisInc, double axisLan, double turn)
        {
            Vector3d Normal(double i, double l) => TrajectoryMath.AxisTurn.OrbitNormal(i, l);
            Vector3d Periapsis(double i, double l, double a)
            {
                Vector3d n = Normal(i, l), node = Place(0.0, l);
                return node * Math.Cos(a * Deg) + Vector3d.Cross(n, node) * Math.Sin(a * Deg);
            }
            var by = TrajectoryMath.AxisTurn.About(Normal(axisInc, axisLan), turn);
            double i2 = inc, l2 = lan, a2 = argPe;
            by.TurnElements(ref i2, ref l2, ref a2);
            Same(by.Rotate(Normal(inc, lan)), Normal(i2, l2));
            Same(by.Rotate(Periapsis(inc, lan, argPe)), Periapsis(i2, l2, a2));
            Assert.InRange(l2, 0.0, 360.0);
            Assert.InRange(a2, 0.0, 360.0);
            TrajectoryMath.AxisTurn.About(Normal(axisInc, axisLan), -turn).TurnElements(ref i2, ref l2, ref a2);
            Assert.InRange((Normal(i2, l2) - Normal(inc, lan)).magnitude, 0.0, 1e-9);
            Assert.InRange((Periapsis(i2, l2, a2) - Periapsis(inc, lan, argPe)).magnitude, 0.0, 1e-7);
        }

        [Fact]
        public void TwoTurns_ComposeInTheOrderAsked_AndTheirAxisIsThePlaceThatStays()
        {
            var tilt = TrajectoryMath.AxisTurn.About(TrajectoryMath.AxisTurn.OrbitNormal(6.0, 78.0), 114.0);
            var spin = TrajectoryMath.AxisTurn.About(Pole, -200.0);
            TrajectoryMath.AxisTurn both = spin.After(tilt);
            Vector3d v = Place(20.0, 30.0);
            Same(spin.Rotate(tilt.Rotate(v)), both.Rotate(v));
            both.ToAxisPlace(out double lat, out double lon, out double angle);
            Same(Place(lat, lon), both.Rotate(Place(lat, lon)));
            Assert.InRange(angle, -180.0, 180.0);
            Same(TrajectoryMath.AxisTurn.About(Place(lat, lon), angle).Rotate(v), both.Rotate(v));
            TrajectoryMath.AxisTurn.About(Pole, 0.0).ToAxisPlace(out _, out _, out double none);
            Assert.Equal(0.0, none);
        }

        // A number of seconds is a turn that tilts nothing, and a turn about the pole hands out only that.
        [Fact]
        public void ANumberOfSeconds_TiltsNothing()
        {
            BodyFixedTurn seconds = 120.0;
            Assert.False(seconds.Tilts || seconds.IsNone || seconds.TryGetTilt(out _));
            Assert.True(default(BodyFixedTurn).IsNone && default(BodyFixedTurn) == 0.0);
            var pole = new LaunchSideTurn(90.0, 1000.0, "Kerbin", 21549.425, "Mun", 138984.0);
            Assert.False(new BodyFixedTurn(5.0, pole, 300.0, "Kerbin").Tilts);
            Assert.Equal(-21549.425 / 4.0, pole.ShiftSecondsFor("Kerbin"));

            var axis = new LaunchTurnAxis(TrajectoryMath.AxisTurn.OrbitNormal(6.0, 78.0), 90.0, 230.0);
            var tilted = new LaunchSideTurn(90.0, 1000.0, "Kerbin", 21549.425, "Minmus", 40400.0, axis);
            Assert.Equal(0.0, tilted.ShiftSecondsFor("Kerbin"));
            var turn = new BodyFixedTurn(0.0, tilted, 300.0, "Minmus");
            Assert.True(turn.Tilts && !turn.IsNone && turn != 0.0);
            Assert.True(turn != turn.At(301.0) && turn == turn.At(300.0) && turn != turn.WithSeconds(1.0));
            Assert.False(tilted.TiltOf("Duna", 300.0, out _) || tilted.TiltOf(null, 300.0, out _));
        }
    }
}
