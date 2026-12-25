using System;
using System.Collections.Generic;
using Parsek.Tests.LoopRules;
using Xunit;
using Window = Parsek.GhostPlaybackLogic.LoopUnit.MemberWindow;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight timed by whole periods: what its launches are pinned to
    /// (<see cref="MissionPeriodicity.SelectLaunchAnchorIndex"/>) and from when on it lies over the ground it lands on
    /// (<see cref="MissionLoopUnitBuilder.ReadWaysInToTheGround"/>). The flights themselves are rows of the
    /// matrices in LoopRules.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchAnchorAndWayInTests : IDisposable
    {
        private const double KerbinDay = 21549.425, MunMonth = 138984.38, MinmusDay = 40400.0, MinmusMonth = 1077310.52, Station = 3000.0;
        private const TransitedBodyRotationMode Loose = TransitedBodyRotationMode.Loose;

        public LaunchAnchorAndWayInTests()
        {
            LoopFlight.ResetProduct();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private sealed class Bodies : IBodyInfo
        {
            public double RotationPeriod(string b) => double.NaN;
            public double OrbitPeriod(string b) => double.NaN;
            public string ReferenceBodyName(string b) => null;
            public double SoiRadius(string b) => b == "Mun" ? 2429559.0 : b == "Minmus" ? 2247428.0 : double.NaN;
            public double OrbitalVelocity(string b) => b == "Mun" ? 543.0 : b == "Minmus" ? 274.0 : double.NaN;
            public double GravParameter(string b) => double.NaN;
            public double Radius(string b) => 2.0e5;
            public bool TryGetVesselOrbit(uint pid, string recordedVesselGuid, out double periodSeconds, out string orbitBodyName)
            { periodSeconds = double.NaN; orbitBodyName = null; return false; }
        }

        private static PhaseConstraint Rotation(string body, double period, double at = 0.0)
            => new PhaseConstraint { Kind = ConstraintKind.Rotation, BodyName = body, PeriodSeconds = period, PhaseOffsetSeconds = at };

        private static PhaseConstraint Orbital(string body, double period, double at = 0.0)
            => new PhaseConstraint { Kind = ConstraintKind.Orbital, BodyName = body, PeriodSeconds = period, PhaseOffsetSeconds = at };

        private static PhaseConstraint Orbiting(string body, double period, double at = 0.0, StationRole role = default)
            => new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = body, PeriodSeconds = period, PhaseOffsetSeconds = at,
                AnchorVesselPid = 4242, Role = role,
            };

        private static int Anchor(string launchBody, params PhaseConstraint[] constraints)
            => MissionPeriodicity.SelectLaunchAnchorIndex(constraints, new Bodies(), launchBody, Loose);

        // From a station of Minmus to a base on the Mun.
        private static readonly PhaseConstraint[] StationToBase =
        {
            Orbiting("Minmus", Station), Orbital("Minmus", MinmusMonth), Orbital("Mun", MunMonth, 211000.0),
            Rotation("Mun", MunMonth, 221000.0),
        };

        [Fact]
        public void AStation_IsPinnedBeforeAMoon()
        {
            Assert.Equal(0, Anchor("Minmus", StationToBase));
            // The launches of before: Minmus's place, two hours of a month of 50 days, is the smallest share.
            Assert.Equal(1, MissionPeriodicity.SelectAnchorConstraintIndex(StationToBase, new Bodies(), "Minmus", Loose));
        }

        // catches: a start that steps off the ground because a slow moon's day leaves its ground more seconds than a
        // station, and a locked station that leaves too few launches to meet the moon too.
        [Fact]
        public void OfTheGroundItStartsFromAndAStation_TheSmallerShareIsPinned()
        {
            PhaseConstraint ground = Rotation("Minmus", MinmusDay), moon = Orbital("Mun", MunMonth), station = Orbiting("Mun", Station);
            Assert.Equal(1, Anchor("Minmus", station, ground, moon));
            station.StationLocked = true;
            station.StationToleranceSeconds = 1.6;
            Assert.Equal(0, Anchor("Minmus", station, ground, moon));
        }

        [Fact]
        public void WithNeither_TheSmallestToleranceInSecondsIsPinned()
            => Assert.Equal(1, Anchor("Minmus", Rotation("Mun", MunMonth), Rotation("Minmus2", MinmusDay), Orbital("Minmus", MinmusMonth)));

        [Fact]
        public void TheStationARouteStartsAt_ComesFirst()
            => Assert.Equal(2, Anchor("Minmus", Rotation("Minmus", MinmusDay), Orbiting("Mun", 1500.0), Orbiting("Minmus", 9000.0, role: StationRole.Origin)));

        [Fact]
        public void WithoutAPeriod_NothingIsPinned()
            => Assert.Equal(1, Anchor("Minmus", Rotation("Minmus", double.NaN), Orbiting("Mun", Station), Orbiting("Mun", 0.0)));

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheRulesOfBefore_KeepTheirPin(bool followsEarlierRules)
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                StationToBase, Support.Supported, 1000.0, 300000.0, new Bodies(), out MissionRelaunchSchedule schedule, 250000.0,
                "Minmus", Loose, followsEarlierRules: followsEarlierRules));
            Assert.Equal(!followsEarlierRules, schedule.PinsAnotherThanBefore);
            double period = followsEarlierRules ? MinmusMonth : Station, turns = (schedule.FirstLaunchUT - 1000.0) / period;
            Assert.InRange(Math.Abs(turns - Math.Round(turns)), 0.0, 1e-6);
        }

        [Fact]
        public void AFlightThatStartsOnTheGround_IsPinnedAsBefore()
        {
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                new[] { Rotation("Kerbin", KerbinDay), Orbital("Mun", MunMonth, 30000.0) }, Support.Supported, 1000.0, 300000.0,
                new Bodies(), out MissionRelaunchSchedule schedule, 250000.0, "Kerbin", Loose));
            Assert.False(schedule.PinsAnotherThanBefore);
        }

        // A loop of 1.0.5 from a station of Minmus to a base on the Mun left when Minmus stood right, whatever the
        // station did. The ship under way is flown to its end; the launches after it are pinned to the station.
        [Fact]
        public void ALoopItsStationPinsNow_FinishesTheRunUnderWay_OnTheLaunchesItHad()
        {
            using (LoopWorld world = LoopWorld.Stock())
            {
                LoopFlight l = ForgedFlights.Play(world, ForgedFlights.Make(world, "minmus-station-mun-base"), false);
                Assert.True(l.Unit.RelaunchSchedule.PinsAnotherThanBefore);
                l.Mission.LoopAnchorUT = 1.0;
                Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                    l.Mission, l.Trees, l.Committed, 30.0, world.Bodies, Loose, false, out GhostPlaybackLogic.LoopUnit earlier));
                Assert.False(earlier.RelaunchSchedule?.PinsAnotherThanBefore ?? false);
                Assert.Null(earlier.RelaunchSchedule?.Landing);
                double span = earlier.SpanEndUT - earlier.SpanStartUT, was = GhostPlaybackLogic.NextLoopLaunchUT(earlier, earlier.SpanEndUT);
                double midway = was + 0.5 * span;
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(earlier, midway, out double left, out double ends));
                l.Mission.LoopTrueWindowsFromUT = midway;
                l.BuildAgain(l.Mission.LoopTrueWindowsFromUT);
                Assert.NotNull(l.Unit.EarlierRun);
                Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit.At(midway), midway, out double leftNow, out double endsNow));
                Assert.Equal(left, leftNow, 1);
                Assert.Equal(ends, endsNow, 1);
                Assert.True(l.Unit.EarlierRun.LaunchesFromUT >= ends - 1.0);
            }
        }

        private static Recording Flown(params (double UT, string Body)[] at)
        {
            var rec = new Recording();
            foreach ((double ut, string body) in at)
                rec.Points.Add(new TrajectoryPoint { ut = ut, bodyName = body });
            return rec;
        }

        private static Dictionary<int, double> WaysIn(PhaseConstraint[] constraints, params (Recording Rec, double From, double To)[] members)
        {
            var windows = new Dictionary<int, Window>();
            var committed = new List<Recording>();
            foreach ((Recording rec, double from, double to) in members)
            {
                windows[committed.Count] = new Window(from, to);
                committed.Add(rec);
            }
            return MissionLoopUnitBuilder.ReadWaysInToTheGround(
                new ConstraintExtraction { Constraints = new List<PhaseConstraint>(constraints), LaunchBodyName = "Minmus", UT0 = 0.0 },
                windows, committed, b => b == "Mun" || b == "Minmus" ? "Kerbin" : b == "Kerbin" ? "Sun" : b == "Sun" ? "Sun" : null);
        }

        private static readonly Recording Lander = Flown((0, "Minmus"), (100, "Kerbin"), (200, "Mun"), (300, "Mun"));

        [Fact]
        public void TheWayIn_BeginsWhereTheShipEntersTheSpaceOfTheBodyItLandsOn()
        {
            Dictionary<int, double> ways = WaysIn(StationToBase,
                (Lander, 0, 300), (Flown((250, "Mun"), (320, "Mun")), 260, 320), (Flown((50, "Minmus"), (400, "Minmus")), 50, 400));
            Assert.Equal(2, ways.Count);
            Assert.Equal(200.0, ways[0]);
            Assert.Equal(250.0, ways[1]);
        }

        // catches: a ship drawn beside the station it meets, or stepping where it leaves for its next body.
        [Fact]
        public void NoWayIn_WhereTheShipFliesOn_OrMeetsAStationInOrbit_OrLandsNowhere()
        {
            Assert.Null(WaysIn(StationToBase, (Flown((0, "Minmus"), (200, "Mun"), (300, "Kerbin")), 0, 300)));
            Assert.Null(WaysIn(StationToBase, (Lander, 0, 300), (Flown((310, "Kerbin"), (400, "Kerbin")), 310, 400)));
            Assert.Null(WaysIn(new[] { Orbital("Mun", MunMonth, 200.0) }, (Lander, 0, 300)));
            Assert.Null(WaysIn(new[] { Rotation("Mun", MunMonth, 300.0), Orbiting("Mun", Station, 250.0) }, (Lander, 0, 300)));
            Assert.Null(WaysIn(new[] { Rotation("Minmus", MinmusDay) }, (Flown((0, "Minmus"), (300, "Minmus")), 0, 300)));
            // What is trimmed off the flight's end counts for nothing.
            Assert.NotNull(WaysIn(StationToBase, (Flown((0, "Minmus"), (200, "Mun"), (300, "Kerbin")), 0, 290)));
        }

        // catches: a step of up to two spheres where the ship leaves Minmus, all the way out from Kerbin's turned ground.
        [Fact]
        public void NoWayIn_DownToThePlanetOfTheMoonItStartsFrom()
            => Assert.Null(WaysIn(new[] { Rotation("Kerbin", KerbinDay, 300.0) }, (Flown((0, "Minmus"), (200, "Kerbin"), (300, "Kerbin")), 0, 300)));

        [Fact]
        public void TheWayIn_ReplacesTheStayAtThatBody_FromThereOn()
        {
            var landing = new LandingAfterLaps();
            landing.Add(0, new GroundStretch { FromUT = 200.0, ToUT = double.PositiveInfinity });
            landing.AddWayIn(0, 200.0);
            landing.AddWayIn(1, 260.0);
            Assert.Equal(200.0, landing.ConicsTurnFromUT(0));
            Assert.Equal(260.0, landing.ConicsTurnFromUT(1));
            Assert.True(landing.TryFindStretch(0, 250.0, out GroundStretch at));
            Assert.True(at.TurnsConics);
            Assert.False(landing.TryFindStretch(0, 150.0, out _));
        }
    }
}
