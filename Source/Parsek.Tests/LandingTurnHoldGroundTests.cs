using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A landing on a moon that turns by itself (<see cref="LandingTurnHold.Terms.TurnsOntoItsGround"/>), on plain
    /// numbers. <c>LoopRules/FarMoonArrivalTests.cs</c> replays whole flights with them.
    /// </summary>
    public class LandingTurnHoldGroundTests
    {
        private const double GillyLap = 388587.0, GillyDay = 28255.0;

        private static LandingTurnHold.Terms Terms(double lap, double day, double first = 100000.0)
            => new LandingTurnHold.Terms
            {
                FirstHoldSeconds = first, CadenceSeconds = 14687035.0, TargetDaySeconds = lap, IsMoonOrbit = true,
                GroundDaySeconds = day, FirstLaterSeconds = 31234567.8,
            };

        // The ground's own turn since the recorded landing, against the turn of the path.
        private static double GroundMiss(in LandingTurnHold.Terms t, long window, double offset, double psi)
        {
            double later = t.FirstLaterSeconds + window * t.CadenceSeconds + offset + t.HoldSeconds(window, psi);
            return Math.Abs(Math.IEEERemainder(360.0 * later / t.GroundDaySeconds - psi, 360.0));
        }

        // catches: a landing beside its recorded spot, a launch that finds no turn, and turns listed out of order.
        [Theory]
        [InlineData(GillyLap, GillyDay)]
        [InlineData(1077311.0, 40400.0)] // Minmus
        [InlineData(100000.0, 50000.0)]
        [InlineData(100000.0, -50000.0)]
        [InlineData(100000.0, -900.0)]
        [InlineData(100000.0, 300.0)]
        public void EveryWindow_FindsTurns_WithTheLandingPlaceUnderThem(double lap, double day)
        {
            LandingTurnHold.Terms t = Terms(lap, day, 0.4 * lap);
            Assert.True(LandingTurnHold.GroundComesRound(lap, day));
            // Once per lap the path itself goes round; the ground passes it as often as it turns more than that.
            double passes = Math.Abs(lap / day - 1.0);
            for (long window = 0; window < 40; window++)
            {
                List<double> turns = t.TurnsOntoItsGround(window);
                Assert.InRange(turns.Count, (int)Math.Floor(passes - 1e-6), (int)Math.Ceiling(passes + 1e-6) + 1);
                Assert.NotEmpty(turns);
                double before = -1.0;
                foreach (double psi in turns)
                {
                    Assert.InRange(psi, -180.0, 180.0);
                    // A turn that leaves no wait may round to either side of a whole lap.
                    Assert.InRange(GroundMiss(t, window, 0.0, psi), 0.0, 1e-3);
                    double wait = ((t.HoldSeconds(window, psi) - 0.0) % lap + lap) % lap;
                    Assert.True(wait > before || wait == 0.0, $"window {window}: {wait} after {before}");
                    before = wait;
                }
            }
        }

        // catches: a launch of uneven steps (a start at a moon) or an oval moon orbit left out of the sum.
        [Fact]
        public void UnevenSteps_AndTwoAngles_AreCounted()
        {
            LandingTurnHold.Terms t = Terms(GillyLap, GillyDay);
            t.WindowOffsetSeconds = w => 1234.5 * w;
            t.ClockDegreesOf = psi => psi + 20.0 * Math.Sin(psi * Math.PI / 180.0);
            t.PathDegreesOf = clock =>
            {
                double psi = clock = Math.IEEERemainder(clock, 360.0);
                for (int i = 0; i < 100; i++)
                    psi = clock - 20.0 * Math.Sin(psi * Math.PI / 180.0);
                return psi;
            };
            for (long window = 0; window < 20; window++)
                Assert.All(t.TurnsOntoItsGround(window), psi => Assert.InRange(GroundMiss(t, window, 1234.5 * window, psi), 0.0, 1e-3));
        }

        [Fact]
        public void AFlightThatArrivesLater_FindsTheTurnsOfThatArrival()
        {
            LandingTurnHold.Terms t = Terms(GillyLap, GillyDay), later = t.ArrivingLater(5000.0);
            Assert.Equal(t.FirstLaterSeconds + 5000.0, later.FirstLaterSeconds);
            Assert.All(later.TurnsOntoItsGround(3), psi => Assert.InRange(GroundMiss(later, 3, 0.0, psi), 0.0, 1e-3));
            // The moon stands where it stood, so the later ship waits that much less for the same turn.
            double same = later.TurnsOntoItsGround(3).First(psi => t.HoldSeconds(3, psi) > 5000.0);
            Assert.Equal(t.HoldSeconds(3, same) - 5000.0, later.HoldSeconds(3, same), 3);
        }

        [Theory]
        [InlineData(GillyLap, GillyDay, true)]
        [InlineData(100.0, 50.0, true)]
        [InlineData(100.0, 50.1, false)]
        [InlineData(100.0, -50.0, true)]
        [InlineData(100.0, -80.0, false)]
        [InlineData(100.0, 1000.0, false)]
        [InlineData(100.0, 0.0, false)]
        [InlineData(100.0, double.NaN, false)]
        [InlineData(100.0, double.PositiveInfinity, false)]
        [InlineData(double.PositiveInfinity, 50.0, false)]
        [InlineData(double.NaN, 50.0, false)]
        public void AMoonThatHardlyTurns_IsNotFoundInEveryWindow(double lap, double day, bool comesRound)
            => Assert.Equal(comesRound, LandingTurnHold.GroundComesRound(lap, day));

        [Fact]
        public void AMoonThatKeepsItsSide_HasNoTurnsToLookFor()
        {
            LandingTurnHold.Terms t = Terms(GillyLap, 0.0);
            Assert.False(t.GroundTurnsByItself);
            Assert.Empty(t.TurnsOntoItsGround(0));
        }

        // catches: a clock that answers "no turn" for a launch whose path was never built, and waits for the moon only.
        [Fact]
        public void ALaunchWithoutAPath_StillTurnsOntoItsGround()
        {
            LandingTurnHold.Terms t = Terms(GillyLap, GillyDay);
            Assert.True(t.TurnsWithoutAPath);
            for (long window = 0; window < 10; window++)
                Assert.Equal(t.TurnsOntoItsGround(window)[0], t.TurnWithoutAPath(window));
            Assert.False(Terms(GillyLap, 0.0).TurnsWithoutAPath);
            var slow = new LandingTurnHold.Terms { FirstHoldSeconds = 5.0, CadenceSeconds = 1e7, TargetDaySeconds = 1210000.0 };
            Assert.True(slow.TurnsWithoutAPath);
            Assert.Equal(slow.GroundTurn(3), slow.TurnWithoutAPath(3));
        }

        // catches: a station taken for ground, which turns with the path: its place on its lap has to come round by itself.
        [Theory]
        [InlineData(65517.9, 3400.0)]
        [InlineData(GillyLap, 9000.0)]
        [InlineData(100000.0, 40000.0)]
        public void EveryWindow_FindsTurns_WithTheStationAtTheDock(double lap, double stationLap)
        {
            LandingTurnHold.Terms t = Terms(lap, stationLap, 0.4 * lap);
            t.GroundKeepsItsDirection = true;
            Assert.True(t.GroundTurnsByItself);
            for (long window = 0; window < 40; window++)
            {
                List<double> turns = t.TurnsOntoItsGround(window);
                Assert.InRange(turns.Count, (int)Math.Floor(lap / stationLap - 1e-6), (int)Math.Ceiling(lap / stationLap + 1e-6) + 1);
                Assert.NotEmpty(turns);
                foreach (double psi in turns)
                {
                    double later = t.FirstLaterSeconds + window * t.CadenceSeconds + t.HoldSeconds(window, psi);
                    Assert.InRange(Math.Abs(Math.IEEERemainder(later, stationLap)), 0.0, 1e-2);
                }
            }
        }

        [Fact]
        public void TheWindowsDigest_TellsAStationFromGround()
        {
            ulong Digest(bool station)
            {
                LandingTurnHold.Terms t = Terms(GillyLap, GillyDay);
                t.GroundKeepsItsDirection = station;
                return ReaimWindowDigest.Compute(null, new ReaimMissionPlan { LandingTurnEligible = true, LandingHold = t },
                    new ReaimWindowPlanner.ReaimWindowSchedule());
            }
            Assert.NotEqual(Digest(false), Digest(true));
        }

        // catches: a running loop that keeps the angles of another moon day after its ships changed.
        [Fact]
        public void TheWindowsDigest_ReadsTheGroundsTerms_OnlyWhereItTurnsByItself()
        {
            ulong Digest(double day, double later)
            {
                LandingTurnHold.Terms t = Terms(GillyLap, day);
                t.FirstLaterSeconds = later;
                return ReaimWindowDigest.Compute(null,
                    new ReaimMissionPlan { LandingTurnEligible = true, LandingHold = t },
                    new ReaimWindowPlanner.ReaimWindowSchedule());
            }
            Assert.NotEqual(Digest(GillyDay, 1.0), Digest(GillyDay, 2.0));
            Assert.NotEqual(Digest(GillyDay, 1.0), Digest(2.0 * GillyDay, 1.0));
            Assert.Equal(Digest(0.0, 1.0), Digest(0.0, 2.0));
        }

        // catches: a hold for the moon and its ground together, laps long, left on a launch that needs the moon only.
        [Fact]
        public void TheHoldForTheMoonAlone_IsTheSameArrival_ShorterThanALap()
        {
            var both = ArrivalHoldPlanner.ArrivalHoldResult.None;
            both.Applied = both.IsConfigHold = true;
            both.ConfigMoonCount = 1;
            both.HoldAtUT = 5000.0;
            both.FirstLaterSeconds = 3.25 * GillyLap;
            both.AlignPeriodSeconds = 7.0 * GillyLap;
            both.HoldSeconds = 4.0 * GillyLap;
            ArrivalHoldPlanner.ArrivalHoldResult alone = ArrivalHoldPlanner.ForOneMoon(both, GillyLap);
            Assert.True(alone.Applied && alone.IsConfigHold);
            Assert.Equal(1, alone.ConfigMoonCount);
            Assert.Equal(5000.0, alone.HoldAtUT);
            Assert.Equal(GillyLap, alone.AlignPeriodSeconds);
            Assert.Equal(both.FirstLaterSeconds, alone.FirstLaterSeconds);
            Assert.Equal(0.75 * GillyLap, alone.HoldSeconds, 3);
        }
    }
}
