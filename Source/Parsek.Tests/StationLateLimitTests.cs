using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    // A station behind the recording slows the ship, which then reaches the port that long after the
    // run's clock docks it (todo ROUTE-ENDS-BEFORE-ITS-DOCK): such a launch counts only when the ship
    // is on its final approach by then. A ship that cannot take up an error at all needs none.
    [Collection("Sequential")]
    public class StationLateLimitTests : IDisposable
    {
        public StationLateLimitTests() { MissionPeriodicity.SuppressLogging = true; }
        public void Dispose() { MissionPeriodicity.SuppressLogging = false; }

        private static PhaseConstraint Station(double tolerance, double final, bool noLead = false,
            double period = 2000.0, StationRole role = StationRole.Destination, uint pid = 2u) => new PhaseConstraint
        {
            Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin", PeriodSeconds = period, PhaseOffsetSeconds = 3000.0,
            AnchorVesselPid = pid, StationLocked = true, StationToleranceSeconds = tolerance, StationFinalSeconds = final,
            StationHasNoLead = noLead, Role = role,
        };

        [Theory]
        [InlineData(60.0, 0.0, 60.0)]   // approach not read: the tolerance as before
        [InlineData(60.0, 18.0, 18.0)]  // close to the station for the last 18 s only
        [InlineData(60.0, 0.2, 1.0)]    // never under the floor every tolerance has
        [InlineData(15.0, 240.0, 15.0)] // a slow final approach: the tolerance decides
        public void TheLateLimit_IsTheFinalApproach_InsideTheTolerance(double tolerance, double final, double expected)
            => Assert.Equal(expected, MissionPeriodicity.LateLimitSecondsFor(Station(tolerance, final)), 9);

        // The destination laps in 2,010 s against 2,000 s of the start station, `bias` seconds ahead of
        // the recording at the recorded launch.
        private static List<double> Errors(double final, bool noLead, double bias)
        {
            PhaseConstraint d = Station(45.0, final, noLead, 2010.0);
            d.LivePhaseBiasSeconds = bias;
            PhaseConstraint o = Station(45.0, 0.0, false, 2000.0, StationRole.Origin, 1u);
            o.PhaseOffsetSeconds = 0.0;
            Assert.True(StationLadder.TryBuildSchedule(new[] { d, o }, 0.0, 0.0, out MissionRelaunchSchedule schedule,
                5000.0, null, default, "late"));
            var errors = new List<double>();
            for (int i = 0; i < 40; i++)
                if (schedule.TryGetLadderLaunch(i, out LadderLaunch launch))
                    errors.Add(launch.DestinationErrorSeconds);
            Assert.True(errors.Count > 10);
            return errors;
        }

        [Fact]
        public void ALadder_TakesNoLaunchLaterThanTheFinalApproach()
        {
            var any = new List<double>();
            var limited = new List<double>();
            for (double bias = -40.0; bias <= 40.0; bias += 5.0)
            {
                any.AddRange(Errors(0.0, false, bias));
                limited.AddRange(Errors(12.0, false, bias));
            }
            Assert.Contains(any, e => e < -20.0);
            Assert.DoesNotContain(limited, e => e < -12.0);
            Assert.Contains(limited, e => e < -1.0);
            Assert.Contains(limited, e => e > 20.0);
        }

        [Fact]
        public void AShipWithNoLead_LeavesOnlyOnTime()
        {
            Assert.Contains(Errors(0.0, false, 25.0), e => Math.Abs(e) > 5.0);
            Assert.All(Errors(12.0, true, 25.0), e => Assert.InRange(e, -1.0, 1.0));
        }
    }
}
