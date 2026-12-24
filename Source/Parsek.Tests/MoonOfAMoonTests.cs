using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo OPM-MOON-OF-A-MOON-NOT-TIMED: a body two levels below a planet belongs to that planet's system, and an
    /// arrival at one waits for both of the moons on its way. Tal goes round Wal, Wal round Urlum.
    /// </summary>
    [Collection("Sequential")]
    public class MoonOfAMoonTests
    {
        private static IBodyInfo Bodies(LoopWorld w) => w.Bodies;

        [Theory]
        [InlineData("Tal", "Urlum", true)]
        [InlineData("Tal", "Wal", true)]
        [InlineData("Wal", "Urlum", true)]
        [InlineData("Urlum", "Urlum", true)]
        [InlineData("Wal", "Tal", false)]
        [InlineData("Polta", "Wal", false)]
        [InlineData("Tal", "Sarnus", false)]
        [InlineData("Sun", "Urlum", false)]
        [InlineData(null, "Urlum", false)]
        public void InDestinationSystem_ReachesEveryDepth(string body, string target, bool expected)
        {
            using (LoopWorld w = OuterPlanetsTable.World())
                Assert.Equal(expected, OrbitArrivalTurn.InDestinationSystem(body, target, Bodies(w).ReferenceBodyName));
        }

        [Fact]
        public void InDestinationSystem_EndsOnAStarThatNamesItselfAndOnALoop()
        {
            Assert.False(OrbitArrivalTurn.InDestinationSystem("Sun", "Urlum", b => "Sun"));
            Assert.False(OrbitArrivalTurn.InDestinationSystem("A", "Urlum", b => b == "A" ? "B" : "A"));
        }

        [Theory]
        [InlineData("Tal", "Wal", "Wal")]
        [InlineData("Tal", "Wal,Urlum", "Urlum")]
        [InlineData("Tal", "Wal,Urlum,Polta", "Urlum")]
        [InlineData("Wal", "Urlum,Polta", "Urlum")]
        [InlineData("Wal", "Tal", null)] // never leaves Wal: where Wal stands does not matter
        [InlineData("Wal", "Tal,Urlum", "Urlum")]
        [InlineData("Tal", "Wal,Urlum,Sun", null)]
        [InlineData("Tal", "Kerbin", null)]
        [InlineData("Tal", "", null)]
        [InlineData("Urlum", "Wal,Tal", null)]
        public void MoonRootedFrame_IsTheNearestBodyAboveThatHoldsTheTrip(string launch, string others, string expected)
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                var bodies = new List<KeyValuePair<string, double>> { new KeyValuePair<string, double>(launch, 0.0) };
                bodies.AddRange(others.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select((b, i) => new KeyValuePair<string, double>(b, i + 1.0)));
                Assert.Equal(expected, MissionPeriodicity.ResolveMoonRootedFrameParent(launch, bodies, Bodies(w)));
            }
        }

        private static PhaseConstraint Moon(string body, IBodyInfo b, ConstraintKind kind = ConstraintKind.Orbital) =>
            new PhaseConstraint { Kind = kind, BodyName = body, PeriodSeconds = b.OrbitPeriod(body), RelativeToParent = kind == ConstraintKind.Orbital };

        private const double Arrival = 1.0e6, Anchor = 350.0, Cadence = 1.3e8;

        private static ArrivalHoldPlanner.ArrivalHoldResult Hold(IBodyInfo b, double slack, params PhaseConstraint[] constraints) =>
            ArrivalHoldPlanner.ComputeArrivalHold(constraints, "Urlum", Arrival, TransitedBodyRotationMode.Tight, Anchor, 0.0,
                null, b, windowSpacingSeconds: Cadence, launchBodyName: "Kerbin", loopSlackSeconds: slack);

        [Fact]
        public void ALandingOnTal_WaitsForTalExactlyAndForWalWithinItsSphere_OnEveryLaunch()
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                IBodyInfo b = Bodies(w);
                ArrivalHoldPlanner.ArrivalHoldResult r =
                    Hold(b, 5e6, Moon("Wal", b), Moon("Tal", b), Moon("Tal", b, ConstraintKind.Rotation));
                Assert.True(r.Applied, r.AmberReason);
                Assert.True(r.IsJointHold);
                Assert.False(r.IsStationHold);
                Assert.False(r.IsConfigHold);
                Assert.Null(r.AmberReason);
                double tal = b.OrbitPeriod("Tal"), wal = b.OrbitPeriod("Wal");
                Assert.Equal(tal, r.AlignPeriodSeconds, 6);
                Assert.Equal(wal, r.JointSecondaryPeriodSeconds, 6);
                Assert.True(0.5 * tal < b.SoiRadius("Wal") / b.OrbitalVelocity("Wal"), "half a round of Tal lies within Wal's sphere");
                Assert.Equal(0.5 * tal, r.JointSecondaryToleranceSeconds, 6);
                for (long n = 0; n < 200; n++)
                {
                    double wait = GhostPlaybackLogic.ComputePerLoopJointArrivalHoldSeconds(
                        r.HoldSeconds, n, Cadence, r.AlignPeriodSeconds, r.JointSecondaryPeriodSeconds,
                        r.JointSecondaryToleranceSeconds, Anchor, r.JointMaxWholeHoldPeriods);
                    double shift = Anchor + n * Cadence + wait;
                    Assert.InRange(wait, 0.0, wal + tal);
                    Assert.True(MissionPeriodicity.CircularPhaseError(shift, tal) < 1e-3, "Tal, launch " + n);
                    Assert.True(MissionPeriodicity.CircularPhaseError(shift, wal) <= r.JointSecondaryToleranceSeconds, "Wal, launch " + n);
                }
            }
        }

        [Fact]
        public void AStationRoundTal_IsLeftOutAndBothMoonsAreStillWaitedFor()
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                IBodyInfo b = Bodies(w);
                var station = new PhaseConstraint
                {
                    Kind = ConstraintKind.VesselOrbital, BodyName = "Tal", PeriodSeconds = 2400.0, AnchorVesselPid = 4242,
                };
                ArrivalHoldPlanner.ArrivalHoldResult r = Hold(b, 5e6, Moon("Wal", b), Moon("Tal", b), station);
                Assert.True(r.Applied, r.AmberReason);
                Assert.Equal(b.OrbitPeriod("Tal"), r.AlignPeriodSeconds, 6);
            }
        }

        [Fact]
        public void TooLittleRoomBetweenTwoLaunches_KeepsTheRefusal()
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                IBodyInfo b = Bodies(w);
                ArrivalHoldPlanner.ArrivalHoldResult r = Hold(b, 10 * b.OrbitPeriod("Tal"), Moon("Wal", b), Moon("Tal", b));
                Assert.False(r.Applied);
                Assert.Contains("2 constrained moons of 'Urlum'", r.AmberReason);
            }
        }

        [Fact]
        public void AThirdMoonThatNeverLinesUp_KeepsTheRefusal()
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                IBodyInfo b = Bodies(w);
                ArrivalHoldPlanner.ArrivalHoldResult r = Hold(b, 5e7, Moon("Wal", b), Moon("Tal", b), Moon("Polta", b));
                Assert.False(r.Applied);
                Assert.NotNull(r.AmberReason);
            }
        }

        private static List<OrbitSegment> Line(params string[] bodies) => bodies.Select((b, k) => new OrbitSegment
        {
            bodyName = b, startUT = 1000.0 * k, endUT = 1000.0 * (k + 1), eccentricity = 0.1,
            semiMajorAxis = b == "Sun" ? 2.0e10 : 1.0e6,
        }).ToList();

        [Fact]
        public void AFlightFromTal_IsReadFromUrlumOn_AndNamesBothMoons()
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                MoonLaunchShape shape = ReaimClassifier.ClassifyMoonLaunch(Line("Tal", "Wal", "Urlum", "Sun", "Kerbin"), Bodies(w));
                Assert.True(shape.Found, shape.Reason);
                Assert.Equal(("Tal", "Wal", "Urlum"), (shape.LaunchMoon, shape.OuterMoon, shape.Planet));
                Assert.Equal(("Urlum", "Kerbin"), (shape.Plan.LaunchBody, shape.Plan.TargetBody));
                Assert.Equal(2000.0, shape.MoonExitUT); // out of Wal: both moons are behind it

                shape = ReaimClassifier.ClassifyMoonLaunch(Line("Wal", "Urlum", "Sun", "Kerbin"), Bodies(w));
                Assert.True(shape.Found, shape.Reason);
                Assert.Equal(("Wal", null, "Urlum"), (shape.LaunchMoon, shape.OuterMoon, shape.Planet));
            }
        }

        [Theory]
        [InlineData("comes back to the launch moon", "Tal", "Wal", "Urlum", "Wal", "Urlum", "Sun", "Kerbin")]
        [InlineData("passes Polta before leaving the planet", "Tal", "Wal", "Urlum", "Polta", "Urlum", "Sun", "Kerbin")]
        [InlineData("never leaves the moon for its planet", "Tal", "Wal", "Tal")]
        public void AFlightFromTalThatMeetsAMoonAgain_IsRefused(string reason, params string[] bodies)
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                MoonLaunchShape shape = ReaimClassifier.ClassifyMoonLaunch(Line(bodies), Bodies(w));
                Assert.False(shape.Found);
                Assert.Equal(reason, shape.Reason);
            }
        }

        // catches: a launch that has the outer moon in place and leaves the inner one anywhere on its way round.
        [Fact]
        public void TheLaunchesFromTal_HaveTalInPlaceExactly_AndWalWithinHalfARoundOfTal()
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            {
                IBodyInfo b = Bodies(w);
                double tal = b.OrbitPeriod("Tal"), wal = b.OrbitPeriod("Wal");
                const double departure = 5.0e6;
                ReaimWindowPlanner.ReaimWindowSchedule s = MoonLaunchPlanner.Plan(
                    "Tal", new MoonOrbits(tal, wal), b.OrbitPeriod("Urlum"), b.OrbitPeriod("Kerbin"),
                    departure, 1.2e8, 0.0, 0.0, 4.0e6, 1.3e8, 1.4e8);
                Assert.True(s.Valid, s.Reason);
                for (long k = 0; k < 100; k++)
                {
                    double shift = s.FirstDepartureUT + k * s.CadenceSeconds + s.MoonLaunch.LaunchOffsetSeconds(k) - departure;
                    Assert.True(MissionPeriodicity.CircularPhaseError(shift, tal) < 0.01, "Tal, launch " + k);
                    Assert.True(MissionPeriodicity.CircularPhaseError(shift, wal) <= 0.5 * tal + 0.01, "Wal, launch " + k);
                    Assert.InRange(Math.Abs(s.MoonLaunch.OffBestSeconds(k)), 0.0, 0.5 * s.MoonLaunch.SpreadSeconds);
                    if (k > 0)
                        Assert.True(s.CadenceSeconds + s.MoonLaunch.LaunchOffsetSeconds(k) - s.MoonLaunch.LaunchOffsetSeconds(k - 1)
                            >= 1.26e8, "a launch before the one ahead of it has ended, launch " + k);
                }
            }
        }

        // catches: laps round Wal left out between the two exits, which moved the ship 27 spheres off Tal as it left.
        // Laps round Tal come before both exits, so they are still left out.
        [Theory]
        [InlineData(2.0, 1.0)]
        [InlineData(2.0, 4.3)]
        [InlineData(6.3, 4.3)]
        public void AShipParkedAtTalThatThenCirclesWal_LeavesTalWithoutAStep(double lapsAtTal, double lapsAtWal)
        {
            using (LoopWorld w = OuterPlanetsTable.World())
            try
            {
                ForgedFlight f = FlightForge.Forge(w, 0.0,
                    Stop.Orbit("Tal", 15e3, lapsAtTal), Stop.Orbit("Wal", 80e3, lapsAtWal), Stop.Orbit("Kerbin", 120e3, 2));
                f.PutInStore();
                AuditResult audit = RuleAudit.Run(LoopFlight.FromStore(w, "from-tal").Loop());
                double Worst(string edge) => audit.Rows.Where(r => r.Event.Name == edge).Max(r => r.SphereFraction);
                Assert.True(Worst("out of Tal") < 1e-4, "Tal " + Worst("out of Tal"));
                Assert.True(Worst("out of Wal") < 0.6, "Wal " + Worst("out of Wal"));
                Assert.True(Worst("into Kerbin") < 0.01, "Kerbin " + Worst("into Kerbin"));
            }
            finally { LoopFlight.ResetStores(); }
        }

        [Fact]
        public void FromTheGroundOfAMoonOfAMoonThatTurnsUnderItsPad_IsRefused()
        {
            var turns = new[] { new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = "Tal", PeriodSeconds = 500.0 } };
            string Decide(double day, string outer) => MoonLaunchPlanner.DecideDecline(0.0, 0.0, "Tal", "Urlum", "Kerbin",
                1000.0, day, turns, x => null, out _, out _, outer);
            Assert.Equal(MoonLaunchPlanner.DeclineTurningInnerMoon, Decide(500.0, "Wal"));
            Assert.Null(Decide(1000.0, "Wal"));
            Assert.Null(Decide(500.0, null));
        }
    }
}
