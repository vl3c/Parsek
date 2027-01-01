using System;
using System.Collections.Generic;
using Parsek.Reaim;
using Xunit;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek.Tests
{
    /// <summary>
    /// What turns with a real station and what does not (<see cref="LaunchStation"/> for a start,
    /// <see cref="StationLap"/> for an arrival): each answer is held against where the station itself goes.
    /// </summary>
    public class StationTurnTests
    {
        private const double Mu = 3.5316e12, PassUT = 5000.0;

        private static BodyRotation Planet => new BodyRotation
        {
            BodyName = "Kerbin", Radius = 6e5, GravParameter = Mu, RotationPeriod = 21549.425, InitialRotationDeg = 90.0, Rotates = true,
        };

        private static OrbitSegment Orbit(double tilt, double stretch) => new OrbitSegment
        {
            bodyName = "Kerbin", semiMajorAxis = 8e5, eccentricity = stretch, inclination = tilt,
            longitudeOfAscendingNode = 40.0, argumentOfPeriapsis = 70.0, meanAnomalyAtEpoch = 1.1, epoch = 123.0,
            startUT = 0.0, endUT = 1e9,
        };

        private static double Lap => 2.0 * Math.PI * Math.Sqrt(8e5 * 8e5 * 8e5 / Mu);

        private static Vector3d At(in OrbitSegment orbit, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, Mu, out var path));
            return path.GetPositionAtUT(ut);
        }

        // The arrival's place at the dock, turned about the axis the reading names.
        private static Vector3d Turned(LaunchTurnAxis axis, in OrbitSegment orbit, Vector3d at, double degrees)
            => TrajectoryMath.AxisTurn.About(axis == null ? new Vector3d(0.0, 0.0, 1.0)
                : TrajectoryMath.AxisTurn.OrbitNormal(orbit.inclination, orbit.longitudeOfAscendingNode), degrees).Rotate(at);

        // ------------------------------------------------------------------ an arrival

        // catches: a station that is faster where it is lower met on an even clock; one flown against the planet's turn
        // met on the other side; a tilted one turned about the pole.
        [Theory]
        [InlineData(0.0, 0.0, false)]
        [InlineData(180.0, 0.0, false)]
        [InlineData(0.0, 0.02, true)]
        [InlineData(180.0, 0.02, true)]
        [InlineData(30.0, 0.0, true)]
        [InlineData(30.0, 0.02, true)]
        [InlineData(120.0, 0.02, true)]
        public void TheClockOfATurnedArrival_IsWhenTheStationIsThere(double tilt, double stretch, bool aboutItsOwnOrbit)
        {
            OrbitSegment orbit = Orbit(tilt, stretch);
            StationLap lap = StationLap.TryRead(orbit, Planet, PassUT);
            Assert.Equal(aboutItsOwnOrbit, lap.Axis != null);
            Assert.InRange(lap.MissShare, 0.0, StationLap.MaxMissShare);
            Vector3d at = At(orbit, PassUT);
            for (double turn = -170.0; turn < 180.0; turn += 35.0)
            {
                Vector3d ship = Turned(lap.Axis, orbit, at, turn), station = At(orbit, PassUT + lap.ClockDegrees(turn) / 360.0 * Lap);
                // Over the same place: what is left is the height the stretched orbit has there.
                Assert.InRange(Vector3d.Angle(ship, station), 0.0, 1e-5);
                Assert.InRange((ship - station).magnitude / at.magnitude, 0.0, lap.MissShare * 1.05 + 1e-9);
                Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(lap.PathDegrees(lap.ClockDegrees(turn)) - turn), 6);
            }
            Assert.Equal(0.0, lap.ClockDegrees(0.0));
            Assert.Equal(0.0, lap.PathDegrees(double.NaN));
        }

        [Fact]
        public void AStationOnAStretchedOrbit_StraysTooFarFromTheTurn()
        {
            StationLap little = StationLap.TryRead(Orbit(0.0, 0.06), Planet, PassUT), far = StationLap.TryRead(Orbit(0.0, 0.6), Planet, PassUT);
            Assert.True(little.IsFollowed(asOf106: false));
            Assert.False(little.IsFollowed(asOf106: true));
            Assert.False(far.IsFollowed(asOf106: false));
            Assert.Null(StationLap.TryRead(Orbit(0.0, 1.2), Planet, PassUT));
            Assert.Null(StationLap.TryRead(Orbit(0.0, 0.0), Planet, double.NaN));
        }

        // catches: a run under way restarted because the live orbit was read a little off, or going on to a station
        // that was moved round its own orbit.
        [Fact]
        public void TheSameOrbit_IsKnownAgain_ThroughTheNoiseOfAReading()
        {
            StationLap Read(OrbitSegment o, double ut = PassUT) => StationLap.TryRead(o, Planet, ut);
            OrbitSegment orbit = Orbit(30.0, 0.02), noisy = orbit, moved = orbit;
            noisy.eccentricity += 1e-8;
            noisy.meanAnomalyAtEpoch += 1e-7;
            moved.meanAnomalyAtEpoch += 0.1;
            Assert.True(StationLap.Same(Read(orbit), Read(noisy)));
            Assert.True(StationLap.Same(null, null));
            Assert.False(StationLap.Same(Read(orbit), null));
            Assert.False(StationLap.Same(null, Read(orbit)));
            Assert.False(StationLap.Same(Read(orbit), Read(moved)));
            Assert.False(StationLap.Same(Read(orbit), Read(Orbit(30.0, 0.01))));
            Assert.False(StationLap.Same(Read(Orbit(0.0, 0.0)), Read(Orbit(180.0, 0.0))));
        }

        // ------------------------------------------------------------------ an arrival that lands after its dock

        // catches: a ship that docks and then comes down beside its landing place, or lands on it and has docked with
        // nothing; and one sent a whole day late for a turn its path could have had sooner.
        [Theory]
        [InlineData(0.0, 0.0, 21549.425)]
        [InlineData(180.0, 0.0, 21549.425)]
        [InlineData(0.0, 0.01, 21549.425)]
        [InlineData(0.0, 0.0, -80500.0)]
        [InlineData(0.0, 0.0, 1400.0)]
        [InlineData(0.0, 0.0, 1210000.0)]
        public void EveryTurnOfferedForStationAndGround_HasBothInPlace(double tilt, double stretch, double day)
        {
            OrbitSegment orbit = Orbit(tilt, stretch);
            StationLap lap = StationLap.TryRead(orbit, Planet, PassUT, true);
            const double firstShift = 1234567.0;
            double firstHold = Lap - firstShift % Lap;
            StationAndGround both = StationAndGround.TryMake(lap, Lap, day, firstShift, firstHold, 1e9);
            Assert.InRange(both.PeriodSeconds, Lap, Math.Max(86400.0, StationAndGround.MostLapsToTheFirst * Lap));
            var clock = new LandingTurnHold.Terms
            {
                FirstHoldSeconds = firstHold, CadenceSeconds = 9e6, TargetDaySeconds = both.PeriodSeconds, IsMoonOrbit = true,
                GroundDaySeconds = day, FirstArrivalShiftSeconds = firstShift,
                ClockDegreesOf = both.ClockDegrees, PathDegreesOf = both.PathDegrees,
            };
            Vector3d at = At(orbit, PassUT);
            for (long window = 0; window < 6; window++)
            {
                List<double> turns = clock.TurnsOntoItsGround(window);
                Assert.True(turns.Count >= 1, "window " + window + " has no turn");
                foreach (double turn in turns)
                {
                    double shift = clock.ArrivalShiftSeconds(window) + clock.HoldSeconds(window, turn);
                    Assert.InRange(clock.HoldSeconds(window, turn), 0.0, both.PeriodSeconds);
                    Assert.InRange(Vector3d.Angle(Turned(null, orbit, at, turn), At(orbit, PassUT + shift)), 0.0, 1e-3);
                    Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(360.0 * (shift % day) / day - turn)), 0.0, 1e-3);
                }
            }
        }

        [Fact]
        public void AStationThatKeepsStepWithTheGround_OrIsTilted_IsNotTimedToBoth()
        {
            Assert.Equal(1, StationAndGround.LapsToTheFirst(2000.0, 21549.0, -1));
            Assert.Equal(2, StationAndGround.LapsToTheFirst(2000.0, 21549.0, 1));
            Assert.Equal(1, StationAndGround.LapsToTheFirst(2000.0, -21549.0, 1));
            Assert.Equal(4, StationAndGround.LapsToTheFirst(750.0, 1000.0, 1));
            Assert.Equal(0, StationAndGround.LapsToTheFirst(990.0, 1000.0, 1));
            Assert.Equal(0, StationAndGround.LapsToTheFirst(1000.0, 1000.0, 1));
            Assert.Equal(0, StationAndGround.LapsToTheFirst(double.NaN, 1000.0, 1));
            Assert.Null(StationAndGround.TryMake(StationLap.TryRead(Orbit(30.0, 0.0), Planet, PassUT), Lap, 21549.0, 0.0, 10.0, 1e9));
            Assert.Null(StationAndGround.TryMake(null, Lap, 21549.0, 0.0, 10.0, 1e9));
            // Little room: only the laps the first turn needs.
            Assert.Equal(2, StationAndGround.TryMake(StationLap.TryRead(Orbit(0.0, 0.0), Planet, PassUT), Lap, 21549.0, 0.0, 10.0, 100.0).Laps);
        }

        // ------------------------------------------------------------------ a start

        [Theory]
        [InlineData(0.0, 0.0, false, false)]
        [InlineData(30.0, 0.0, false, true)]
        [InlineData(0.0, 0.02, false, true)]
        [InlineData(0.0, 0.06, false, true)]
        [InlineData(0.0, 0.6, true, false)]
        [InlineData(150.0, 0.0, false, true)]
        [InlineData(180.0, 0.0, false, false)]
        public void AStart_TurnsWithANearlyRoundOrbit_AndLeavesOnWholeLapsOfAnyOther(
            double tilt, double stretch, bool wholeLaps, bool aboutItsOwnOrbit)
        {
            LaunchStation station = LaunchStation.TryRead(7u, "g", "Depot", Orbit(tilt, stretch), Planet, Lap, PassUT - 12.0, PassUT);
            Assert.Equal(wholeLaps, station.WholeLapsOnly);
            Assert.Equal(aboutItsOwnOrbit, station.Axis != null);
            Assert.Equal(tilt == 0.0 && stretch == 0.0, station.GoesRoundEvenly);
            Assert.Equal(12.0, station.LateSeconds, 9);
            Assert.Equal(wholeLaps && stretch > 0.0, station.Lap.MissShare > StationLap.MaxMissShare);
            // A loop from before the update finishes as 1.0.6 timed it.
            Assert.Equal(stretch > 0.05, LaunchStation.TryRead(7u, "g", "Depot", Orbit(tilt, stretch), Planet, Lap, PassUT - 12.0, PassUT, asOf106: true).WholeLapsOnly);
        }

        [Fact]
        public void AStart_WithNoOrbitToRead_IsNone()
        {
            Assert.Null(LaunchStation.TryRead(7u, "g", "Depot", Orbit(0.0, 1.2), Planet, Lap, PassUT, PassUT));
            Assert.Null(LaunchStation.TryRead(7u, "g", "Depot", Orbit(0.0, 0.0), Planet, 0.0, PassUT, PassUT));
            Assert.Null(LaunchStation.TryRead(7u, "g", "Depot", Orbit(0.0, 0.0), Planet, Lap, PassUT, double.NaN));
        }

        // catches: a ship leaving a station round a moon when the station is back but the moon has gone on, or the
        // other way round.
        [Theory]
        [InlineData(3000.0, 138984.4, 0.0)]
        [InlineData(3000.0, 138984.4, 700.0)]
        [InlineData(9000.0, 1077310.5, -40.0)]
        public void AStartAtAStationRoundAMoon_GoesWhenBothHaveTurnedByTheSameAngle(double lap, double moonLap, double late)
        {
            LaunchStation station = LaunchStation.TryRead(
                7u, "g", "Depot", Orbit(0.0, 0.0), Planet, lap, PassUT - late, PassUT);
            MoonGroundSteps steps = station.StepsWithItsMoon(moonLap, w => 0.0, ut => default(MoonTurnAnswer));
            Assert.Equal(station.TurnStepSeconds(moonLap), steps.StepSeconds);
            for (int n = 0; n < 5; n++)
            {
                double shift = steps.LateSeconds + n * steps.StepSeconds;
                Assert.Equal(0.0, Math.IEEERemainder((shift - late) / lap - shift / moonLap, 1.0), 9);
            }
        }

        // catches: a whole lap counted from the recorded undock of a station that stands late.
        [Fact]
        public void TheWholeLapsOfALateStation_AreCountedFromWhereItIs()
        {
            var orbits = new MoonOrbits(1000.0, 0.0, 300.0);
            Assert.Equal(2300.0, orbits.Nearest(2000.0));
            Assert.Equal(1300.0, orbits.Nearest(1790.0));
            Assert.Equal(2000.0, new MoonOrbits(1000.0).Nearest(2000.0));
        }

        // catches: a window given up when a steeply tilted station's exit answers every try with nearly the opposite one.
        [Theory]
        [InlineData(-0.97)]
        [InlineData(-0.5)]
        [InlineData(0.3)]
        public void ALaunchTurn_SettlesWhereTheAnswerMeetsTheQuestion(double slope)
        {
            const double lap = 3000.0;
            MoonTurnAnswer Solve(double ut) => new MoonTurnAnswer { PsiDeg = 40.0 + slope * 360.0 * (ut - 1e6) / lap };
            MoonWindowTurn turn = MoonLaunchTurns.Settle(1e6, 0.0, lap, Solve);
            Assert.Null(turn.Decline);
            Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(turn.ShiftSeconds / lap * 360.0 - Solve(1e6 + turn.ShiftSeconds).PsiDeg)), 0.0, 0.01);
        }

        // catches: a window off a steep station given up where the rounds run off or begin where nothing solves, and a ship that
        // no turn brings round then launched on a whole lap, whatever is left to turn there.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALaunchTurn_IsLookedForAllTheWayRound_ElseTheLeastBendIsTaken(bool noneMeets)
        {
            const double lap = 3000.0, best = 400.0;
            StationLap round = StationLap.TryRead(Orbit(0.0, 0.0), Planet, PassUT);
            // What is left to turn at a share of a lap: from -20 to 100 degrees and back, or never under 10.
            double Left(double share) => 40.0 + (noneMeets ? 30.0 : 60.0) * Math.Cos(2.0 * Math.PI * share);
            MoonTurnAnswer Solve(double ut)
            {
                double share = (ut - 1e6) / lap;
                return Math.Abs(OrbitArrivalTurn.Wrap180(360.0 * share)) < 10.0
                    ? new MoonTurnAnswer { Decline = "not-outbound" } : new MoonTurnAnswer { PsiDeg = 360.0 * share + Left(share) };
            }
            MoonWindowTurn turn = MoonLaunchTurns.SettleAnywhere(1e6, best, lap, Solve, round, ut => default(MoonTurnAnswer));
            Assert.Null(turn.Decline);
            Assert.Equal(noneMeets, turn.ExitFixed);
            Assert.InRange(Math.Abs(turn.ShiftSeconds + best), 0.0, 0.5 * lap + 1.0);
            Assert.InRange(Math.Abs(OrbitArrivalTurn.Wrap180(turn.TurnDegrees - 360.0 * turn.ShiftSeconds / lap)), 0.0, 0.01);
            Assert.InRange(Math.Abs(Left(turn.ShiftSeconds / lap)), 0.0, noneMeets ? 11.0 : 0.01);
            Assert.Equal(MoonWindowTurn.ReasonNotSettled, MoonLaunchTurns.SettleAnywhere(
                1e6, best, lap, ut => new MoonTurnAnswer { Decline = "not-outbound" }, round, ut => default(MoonTurnAnswer)).Decline);
        }

        // catches: a launch taken where the path the turn leads to gives way to another: the turn jumps over the station's
        // place there, and the ship would leave turned to a place the station is not at.
        [Fact]
        public void ALaunchTurn_ThatJumpsOverTheStation_IsNoLaunch()
        {
            const double lap = 3000.0;
            StationLap round = StationLap.TryRead(Orbit(0.0, 0.0), Planet, PassUT);
            MoonTurnAnswer Solve(double ut)
                => new MoonTurnAnswer { PsiDeg = 360.0 * (ut - 1e6) / lap + (ut - 1e6 < 130.0 ? 8.0 : -8.0) };
            MoonWindowTurn turn = MoonLaunchTurns.SettleAnywhere(1e6, 0.0, lap, Solve, round, ut => default(MoonTurnAnswer));
            Assert.Null(turn.Decline);
            Assert.True(turn.ExitFixed);
            Assert.Equal(0.0, OrbitArrivalTurn.Wrap180(turn.TurnDegrees - 360.0 * turn.ShiftSeconds / lap), 6);
        }

        // catches: a window off a station with no launch at all, or one off its laps, where no turn follows the station.
        [Theory]
        [InlineData(true, true)]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void AStart_LeavesOnAWholeLap_WhereNoTurnDoes(bool lapsOnly, bool neverSettles)
        {
            const double lap = 3000.0, late = 250.0, best = 1000.0;
            int asked = 0;
            MoonTurnAnswer Solve(double ut) => neverSettles
                ? new MoonTurnAnswer { PsiDeg = asked++ % 2 == 0 ? 170.0 : 10.0 } : new MoonTurnAnswer { PsiDeg = 36.0 };
            var laps = new MoonGroundSteps(lap, w => w * lap, ut => default(MoonTurnAnswer), late);
            MoonLaunchTurns turns = MoonLaunchTurns.FromStation(w => 1e6 + w * lap, w => best, lap, (w, ut) => Solve(ut), laps, lapsOnly);
            MoonWindowTurn turn = turns.For(4);
            Assert.Null(turn.Decline);
            Assert.Equal(lapsOnly || neverSettles, turn.ExitFixed);
            if (turn.ExitFixed)
            {
                Assert.Equal(0.0, turn.TurnDegrees);
                Assert.Equal(0.0, Math.IEEERemainder(4 * lap + turn.ShiftSeconds - late, lap), 6);
                Assert.InRange(Math.Abs(turn.ShiftSeconds + best), 0.0, 0.5 * lap);
            }
            else
                Assert.Equal(36.0, turn.TurnDegrees);
        }

        // ------------------------------------------------------------------ the turn as it is drawn

        // catches: the ship's samples beside the station turned twice, or its approach shifted by the wait of the arrival.
        [Fact]
        public void TheTurnOfAnArrivalAtAStation_LeavesTheSamplesAsRecorded_AndShiftsNothingByItself()
        {
            LaunchSideTurn turn = LaunchSideTurn.AtStation(30.0, 500.0, "Duna", 65517.859, null);
            Assert.True(turn.IsArrival);

            var clock = new LaunchCutClock(new[] { 100.0 }, new[] { 40.0 }, 400.0);
            Assert.Null(clock.TurnsAlone);
            LaunchCutClock turned = LaunchCutClock.WithArrivalTurn(clock, turn), alone = turned.TurnsAlone;
            Assert.Same(turn, alone.TurnAt(600.0));
            Assert.True(alone.ShiftsNothing);
            Assert.False(turned.ShiftsNothing);
            Assert.NotEqual(0.0, turned.ShiftAt(200.0));
            Assert.Equal(0.0, alone.ShiftAt(200.0));
            Assert.Same(alone, turned.TurnsAlone);
        }

        // ------------------------------------------------------------------ the axis of the solve

        // catches: the way in to a tilted station aimed at a turn about the pole.
        [Fact]
        public void ATurnAboutAnAxis_ReadsBackAsTheBearingAboutIt()
        {
            Vector3d axis = TrajectoryMath.AxisTurn.OrbitNormal(30.0, 40.0).xzy, v = new Vector3d(3.0, 1.0, -2.0);
            Assert.True(OrbitArrivalTurn.TryBearing(axis, v, out double before, out double tilt));
            Vector3d turned = OrbitArrivalTurn.RotateAbout(axis, v, 25.0);
            Assert.True(OrbitArrivalTurn.TryBearing(axis, turned, out double after, out double same));
            Assert.Equal(25.0, OrbitArrivalTurn.Wrap180(after - before), 9);
            Assert.Equal(tilt, same, 9);
            Assert.Equal(v.magnitude, turned.magnitude, 9);
            Assert.InRange((OrbitArrivalTurn.RotateAboutPole(v, 25.0) - OrbitArrivalTurn.RotateAbout(Vector3d.zero, v, 25.0)).magnitude, 0.0, 1e-12);
            Assert.False(OrbitArrivalTurn.TryBearing(axis, axis * 2.0, out _, out _));
        }
    }
}
