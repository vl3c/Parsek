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
    }
}
