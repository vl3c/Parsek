using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which flights that end at a moon of their target turn at every window, and why the others do not
    /// (<c>OrbitArrivalTurn.DecideMoonArrival</c>); <c>LoopRules/FarMoon*Tests.cs</c> replay the ones that do.</summary>
    [Collection("Sequential")]
    public class MoonArrivalRuleTests : IDisposable
    {
        private const double Arr = 1000.0, Month = 52980.879;

        public MoonArrivalRuleTests() => ParsekLog.SuppressLogging = true;

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private static string RefOf(string body)
        {
            switch (body)
            {
                case "Jool": case "Kerbin": return "Sun";
                case "Laythe": case "Vall": return "Jool";
                case "Speck": return "Laythe"; // a moon of a moon
                default: return null;
            }
        }

        private static OrbitSegment On(string body, double start, double end, bool predicted = false)
            => new OrbitSegment { bodyName = body, semiMajorAxis = 1e6, eccentricity = 0.1, epoch = start, startUT = start, endUT = end, isPredicted = predicted };

        private static Recording Row(string id, params OrbitSegment[] segments)
            => new Recording { RecordingId = id, RecordedVesselGuid = id, OrbitSegments = segments.ToList(), TerminalStateValue = TerminalState.Orbiting };

        // The ship: round Jool, then round Laythe.
        private static Recording Ship() => Row("ship", On("Sun", 0.0, Arr), On("Jool", Arr, 1500.0), On("Laythe", 1500.0, 2500.0));

        private static OrbitArrivalTurn.MoonArrivalInputs Inputs(params Recording[] others)
        {
            Recording ship = Ship();
            return new OrbitArrivalTurn.MoonArrivalInputs
            {
                Unit = new OrbitArrivalTurn.LandingEligibilityInputs
                {
                    TargetBody = "Jool", CommonAncestor = "Sun", RecordedArrivalUT = Arr,
                    HoldApplied = true, HoldSeconds = 1234.5, HoldAlignPeriodSeconds = Month, HoldAtUT = Arr,
                    TargetRotationPeriodSeconds = 36000.0, CompressedSpanSeconds = 1e6, CadenceSeconds = 2e7,
                    LaunchHoldPeriodSeconds = double.NaN, TransferMember = ship,
                    Members = new[] { ship }.Concat(others.Where(r => !r.IsDebris)).ToList(),
                    LoopRiders = others.Where(r => r.IsDebris).ToList(), MemberIndices = new[] { 0 },
                    ReferenceBodyOf = RefOf, TurnsCompanions = true,
                },
                HoldIsForOneMoon = true,
                OrbitPeriodOf = b => b == "Laythe" ? Month : 105962.09,
                RotationPeriodOf = b => b == "Laythe" ? Month : 105962.09,
                OffTheTurnOf = b => 0.0,
                Touched = new HashSet<string> { "Kerbin" },
            };
        }

        private static string Decide(in OrbitArrivalTurn.MoonArrivalInputs m, OrbitArrivalTurn.LandingRiderOutcome outcome = null)
            => OrbitArrivalTurn.DecideMoonArrival(m, outcome ?? new OrbitArrivalTurn.LandingRiderOutcome(), out _, out _);

        private static Recording Stage(params OrbitSegment[] segments)
        {
            Recording r = Row("stage", segments);
            r.IsDebris = true;
            r.LoopSyncParentIdx = 0;
            return r;
        }

        [Fact]
        public void AFlightToOneMoon_IsTaken_AndTheMoonNamed()
        {
            Assert.Null(OrbitArrivalTurn.DecideMoonArrival(Inputs(), new OrbitArrivalTurn.LandingRiderOutcome(), out string moon, out string outerMoon));
            Assert.Equal("Laythe", moon);
            Assert.Null(outerMoon);
        }

        [Fact]
        public void TheClock_HasToWaitForThatMoonAlone()
        {
            var m = Inputs();
            m.HoldIsForOneMoon = false;
            Assert.Equal(OrbitArrivalTurn.ReasonNoMoonHold, Decide(m));

            m = Inputs();
            m.Unit.HoldAlignPeriodSeconds = 105962.09; // the hold is for another moon than the one flown to
            Assert.Equal(OrbitArrivalTurn.ReasonNoMoonHold, Decide(m));

            m = Inputs();
            m.Unit.TransferMember.OrbitSegments.RemoveAt(2);
            Assert.Equal(OrbitArrivalTurn.ReasonNoMoonHold, Decide(m));

            m = Inputs();
            m.Unit.CadenceSeconds = 1e6 + 0.5 * Month; // no room to wait a whole lap of the moon
            Assert.Equal(OrbitArrivalTurn.ReasonNoRoom, Decide(m));

            m = Inputs();
            m.Unit.LoiterCutEndUTs = new[] { 1400.0 };
            Assert.Equal(OrbitArrivalTurn.ReasonCutAtTarget, Decide(m));
        }

        [Fact]
        public void TwoMoons_AreNotCarriedByOneAngle_WhoeverFlewThere()
        {
            var m = Inputs();
            m.Unit.TransferMember.OrbitSegments.Add(On("Vall", 2500.0, 2600.0));
            Assert.Equal(OrbitArrivalTurn.ReasonSeveralMoons, Decide(m));
            Assert.Equal(OrbitArrivalTurn.ReasonSeveralMoons, Decide(Inputs(Row("probe", On("Jool", 1200.0, 1300.0), On("Vall", 1300.0, 2000.0)))));
            Assert.Equal(OrbitArrivalTurn.ReasonSeveralMoons, Decide(Inputs(Stage(On("Vall", 1300.0, 2000.0)))));
        }

        // The ship goes on from Laythe to a moon of Laythe's, held for Laythe's round.
        private static OrbitArrivalTurn.MoonArrivalInputs ToAMoonOfTheMoon(params Recording[] others)
        {
            var m = Inputs(others);
            m.Unit.TransferMember.OrbitSegments.Add(On("Speck", 2500.0, 2600.0));
            m.OrbitPeriodOf = m.RotationPeriodOf = b => b == "Laythe" ? Month : 2000.0;
            m.AimAt = (moon, outer) => null;
            return m;
        }

        // catches: a moon of a moon turned as if the outer moon alone counted, or without both being aimed at.
        [Fact]
        public void AMoonOfTheMoon_IsAimedAt_WithTheMoonItGoesRound()
        {
            var m = ToAMoonOfTheMoon(Row("probe", On("Laythe", 1600.0, 1700.0), On("Speck", 1700.0, 2000.0)));
            string asked = null;
            m.AimAt = (b, outer) => { asked = b + " round " + outer; return null; };
            Assert.Null(OrbitArrivalTurn.DecideMoonArrival(m, new OrbitArrivalTurn.LandingRiderOutcome(), out string moon, out string outerMoon));
            Assert.Equal("Speck round Laythe", asked);
            Assert.Equal("Speck", moon);
            Assert.Equal("Laythe", outerMoon);

            m.AimAt = null;
            Assert.Equal(OrbitArrivalTurn.ReasonMoonOffTheTurn, Decide(m));
            m = ToAMoonOfTheMoon();
            m.Unit.HoldAlignPeriodSeconds = 2000.0; // held for the inner moon's round, not the outer one's
            Assert.Equal(OrbitArrivalTurn.ReasonNoMoonHold, Decide(m));
        }

        [Fact]
        public void AMoonOfTheMoon_GroundAndThirdMoons()
        {
            var m = ToAMoonOfTheMoon();
            m.Touched = new HashSet<string> { "Kerbin", "Speck" };
            Assert.Null(Decide(m));
            m.RotationPeriodOf = b => b == "Laythe" ? Month : 1900.0;
            Assert.Equal(OrbitArrivalTurn.ReasonMoonSpins, Decide(m));
            m = ToAMoonOfTheMoon();
            m.Touched = new HashSet<string> { "Kerbin", "Laythe" };
            Assert.Equal(OrbitArrivalTurn.ReasonTouchesOuterMoon, Decide(m));
            m = ToAMoonOfTheMoon();
            m.RotationPeriodOf = b => b == "Laythe" ? 0.0 : 2000.0;
            Assert.Equal(OrbitArrivalTurn.ReasonBodyStandsStill, Decide(m));
            Assert.Equal(OrbitArrivalTurn.ReasonSeveralMoons, Decide(ToAMoonOfTheMoon(Row("probe", On("Jool", 1200.0, 1300.0), On("Vall", 1300.0, 2000.0)))));
        }

        // catches: a moon on a stretched or tilted orbit taken for one a turn leads to, and one refused that the ships can
        // be aimed at.
        [Fact]
        public void AMoonOffTheTurn_IsAimedAt_OrSaysWhyNot()
        {
            var m = Inputs();
            m.OffTheTurnOf = b => 1.01 * OrbitArrivalTurn.MoonOffTheTurnSoiFraction;
            string asked = null;
            m.AimAt = (b, outer) => { asked = b; return null; };
            Assert.Null(Decide(m));
            Assert.Equal("Laythe", asked);
            m.AimAt = (b, outer) => "no orbit on both sides";
            Assert.Equal(OrbitArrivalTurn.ReasonMoonOffTheTurn + ":no orbit on both sides", Decide(m));

            m = Inputs();
            m.AimAt = (b, outer) => throw new InvalidOperationException("a level round moon needs no aim");
            Assert.Null(Decide(m));
        }

        // catches: a station that would be there only where the turned orbit has it, or together with ground that is not.
        [Fact]
        public void AStationRoundTheMoon_HasTheShipsAimed_AndNoGroundBeside()
        {
            var m = Inputs();
            m.StationLapSeconds = 5000.0;
            string asked = null;
            m.AimAt = (b, outer) => { asked = b; return null; };
            Assert.Null(Decide(m)); // also at a level, round moon: the part there is not turned
            Assert.Equal("Laythe", asked);
            m.AimAt = (b, outer) => "no orbit on both sides";
            Assert.Equal(OrbitArrivalTurn.ReasonMoonOffTheTurn + ":no orbit on both sides", Decide(m));

            m.AimAt = (b, outer) => null;
            TrackSection Beside(string body) => new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, startUT = 2400.0, endUT = 2500.0,
                frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 2400.0, bodyName = body } },
            };
            m.Unit.TransferMember.TrackSections.Add(Beside("Laythe")); // the last way to the station
            Assert.Null(Decide(m));
            m.StationLapSeconds = 0.0;
            Assert.Equal(OrbitArrivalTurn.ReasonRelativeSection, Decide(m));
            m.StationLapSeconds = 5000.0;
            m.Unit.TransferMember.TrackSections.Add(Beside("Jool")); // beside another ship on a path that is turned
            Assert.Equal(OrbitArrivalTurn.ReasonRelativeSection, Decide(m));
            m.Unit.TransferMember.TrackSections.Clear();

            m.StationLapSeconds = 0.8 * Month;
            Assert.Equal(OrbitArrivalTurn.ReasonStationTooSlow, Decide(m));

            m.StationLapSeconds = 5000.0;
            m.Touched.Add("Laythe");
            Assert.Equal(OrbitArrivalTurn.ReasonStationAndGround, Decide(m));
            m.StationLapSeconds = 0.0;
            Assert.Null(Decide(m));
        }

        [Fact]
        public void ABodyThatStandsStill_IsNotDividedBy()
        {
            foreach (double period in new[] { 0.0, double.NaN, double.PositiveInfinity })
            {
                var m = Inputs();
                m.RotationPeriodOf = b => period;
                Assert.Equal(OrbitArrivalTurn.ReasonBodyStandsStill, Decide(m));
            }
        }

        [Fact]
        public void TheMoon_HasToGoRoundEvenly_AndItsGroundHasToComeRound()
        {
            var m = Inputs();
            m.OffTheTurnOf = b => 1.01 * OrbitArrivalTurn.MoonOffTheTurnSoiFraction;
            Assert.Equal(OrbitArrivalTurn.ReasonMoonOffTheTurn, Decide(m));
            m.OffTheTurnOf = b => double.NaN;
            Assert.Equal(OrbitArrivalTurn.ReasonMoonOffTheTurn, Decide(m));

            m = Inputs();
            m.RotationPeriodOf = b => 0.6 * Month;
            Assert.Null(Decide(m)); // an orbit does not mind how the ground turns
            m.Touched = new HashSet<string> { "Kerbin", "Laythe" };
            Assert.Equal(OrbitArrivalTurn.ReasonMoonSpins, Decide(m));
            m.RotationPeriodOf = b => 1.5 * Month;
            Assert.Equal(OrbitArrivalTurn.ReasonMoonSpins, Decide(m));
            m.RotationPeriodOf = b => Month;
            Assert.Null(Decide(m));
            foreach (double turnsPerLap in new[] { 2.0, 3.72, 26.7, -2.0, -30.0 })
            {
                m.RotationPeriodOf = b => Month / turnsPerLap;
                Assert.Null(Decide(m)); // some turn of the path has the moon and its ground in place
            }
        }

        [Fact]
        public void TheAirOrGroundOfThePlanet_KeepsItsOwnDay()
        {
            var m = Inputs();
            m.Touched = new HashSet<string> { "Kerbin", "Jool" };
            Assert.Equal(OrbitArrivalTurn.ReasonTouchesTarget, Decide(m));
            m.Touched = null;
            Assert.Equal(OrbitArrivalTurn.ReasonTouchesTarget, Decide(m));
        }

        [Fact]
        public void TheShipLeavesAgain_OrWasDockedToAStation_IsLeftAsItIs()
        {
            var m = Inputs();
            m.Unit.TransferMember.OrbitSegments.Add(On("Sun", 2500.0, 2600.0));
            Assert.Equal(OrbitArrivalTurn.ReasonLeavesTarget, Decide(m));

            m = Inputs();
            m.Unit.HasStation = true;
            Assert.Equal(OrbitArrivalTurn.ReasonStation, Decide(m));

            m = Inputs();
            m.Unit.TransferMember.TrackSections.Add(new TrackSection { referenceFrame = ReferenceFrame.Relative, startUT = 1600.0, endUT = 1700.0 });
            Assert.Equal(OrbitArrivalTurn.ReasonRelativeSection, Decide(m));
        }

        [Fact]
        public void OtherShipsAndDroppedStages_TurnAlong_OrStopTheTurn()
        {
            Recording probe = Row("probe", On("Jool", 1200.0, 3000.0)), stage = Stage(On("Laythe", 1600.0, 3000.0));
            var outcome = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Null(Decide(Inputs(probe, stage), outcome));
            Assert.Equal(new[] { probe, stage }, outcome.TurnedCompanions);

            // Let go before the arrival, it came to Jool by itself.
            Assert.StartsWith(OrbitArrivalTurn.ReasonMemberAtTarget, Decide(Inputs(Row("probe", On("Jool", Arr - 50.0, 3000.0)))));
            outcome = new OrbitArrivalTurn.LandingRiderOutcome();
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisAtTarget + ":" + OrbitArrivalTurn.CompanionReleasedBeforeArrival,
                Decide(Inputs(Stage(On("Jool", Arr - 50.0, 3000.0))), outcome));
            Assert.Equal("stage", outcome.DeclinedRiderId);

            // On no clock of the loop.
            stage = Stage(On("Jool", 1200.0, 3000.0));
            stage.LoopSyncParentIdx = -1;
            Assert.Equal(OrbitArrivalTurn.ReasonDebrisUnlinked, Decide(Inputs(stage)));

            // One that stayed behind at the launch planet has no part in it.
            Assert.Null(Decide(Inputs(Stage(On("Kerbin", 10.0, 3000.0)))));
        }

        [Fact]
        public void TurnedBodies_CoverThePlanetAndItsMoon_AndNothingElse()
        {
            var both = new TurnedBodies("Jool", "Laythe");
            Assert.True(both.Covers("Jool") && both.Covers("Laythe"));
            Assert.False(both.Covers("Vall") || both.Covers(null) || both.Covers(""));
            TurnedBodies one = "Jool";
            Assert.True(one.Covers("Jool") && !one.Covers("Laythe") && !one.Covers(null) && !one.IsNone);
            Assert.True(default(TurnedBodies).IsNone && !default(TurnedBodies).Covers(null) && !default(TurnedBodies).Covers(""));
        }

        [Fact]
        public void AWindowSolvedForThePlanetAlone_IsNotTheOneForItsMoon()
        {
            var plan = new ReaimMissionPlan { Supported = true, LaunchBody = "Kerbin", TargetBody = "Jool", CommonAncestor = "Sun", LandingTurnEligible = true, RecordedArrivalUT = Arr };
            var schedule = new ReaimWindowPlanner.ReaimWindowSchedule { Valid = true };
            ReaimMissionPlan moon = plan;
            moon.ArrivalMoon = "Laythe";
            var member = new List<OrbitSegment> { On("Sun", 0.0, Arr) };
            Assert.NotEqual(ReaimMemberKey.Compute("ship", member, plan, schedule).Digest,
                ReaimMemberKey.Compute("ship", member, moon, schedule).Digest);
            Assert.True(moon.ArrivalBodiesAt(0, 9.0).Covers("Laythe") && !plan.ArrivalBodiesAt(0, 9.0).Covers("Laythe"));
        }
    }
}
