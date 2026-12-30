using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using LoopCut = Parsek.GhostPlaybackLogic.LoopCut;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A landing on another planet after laps in a level orbit: the ship comes down within one lap
    /// (docs/dev/route-and-loop-rules.md, "Arrives in orbit, then lands"; todo LOOP-LANDING-FROM-A-LEVEL-ORBIT-KEEPS-LAPS).
    /// </summary>
    [Collection("Sequential")]
    public class LevelOrbitLandingTests : IDisposable
    {
        private const string Laps = "kerbin-duna-laps-landing", PastIke = "kerbin-past-ike-duna-laps-landing",
            PastIkeBase = "kerbin-past-ike-duna-laps-base", PastTheMun = "duna-past-mun-kerbin-laps-landing";

        private readonly LoopWorld world;

        public LevelOrbitLandingTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Forged(params Stop[] stops)
        {
            ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, stops);
            f.PutInStore();
            return LoopFlight.FromStore(world, f.Name).Loop();
        }

        // Longer than one lap of its orbit there.
        private static IEnumerable<AuditWait> LapsKept(AuditResult audit, string body)
            => audit.Launches.SelectMany(l => l.Waits).Where(w => w.Body == body && w.Where != WaitWhere.Landed && w.Where != WaitWhere.Ground);

        private static void ComesDownWithinALap(LoopFlight f, string target, bool overTheGround)
        {
            Assert.True(f.Refusal == null, f.Refusal);
            ReaimMissionPlan plan = f.Unit.ReaimPlan.Value;
            Assert.True(plan.LandingTurnEligible, plan.LandingTurnDecline);
            Assert.Equal(overTheGround, plan.CutOverTheGround.HasValue);
            AuditResult audit = RuleAudit.Run(f, 4);
            Assert.Equal(4, audit.Launches.Count);
            Assert.True(!LapsKept(audit, target).Any(), audit.Table());
            Assert.All(audit.Rows.Where(r => r.Event.Kind == LoopEventKind.Landing || r.Event.Kind == LoopEventKind.Dock || r.Event.Kind == LoopEventKind.Edge),
                r => Assert.True(r.MissMeters < 10.0, audit.Table()));
            Assert.True(audit.WorstJump < Situations.JumpMeters, audit.Table());
            foreach (string moon in plan.PassedMoons ?? new string[0])
                Assert.All(audit.Of(LoopEventKind.Edge).Where(r => r.Event.Body == moon), r => Assert.True(r.CornerDeg < 10.0, audit.Table()));
        }

        // catches: laps kept for a shorter wait at the edge (8 of 30), a cut that leaves Ike or the Mun behind, and what is flown
        // after it off its place.
        [Theory]
        [InlineData(Laps, "Duna", false, false)]
        [InlineData(PastIke, "Duna", false, true)]
        [InlineData(PastIkeBase, "Duna", true, true)]
        [InlineData(PastTheMun, "Kerbin", false, true)]
        public void TheShipLands_WithinOneLap(string name, string target, bool route, bool overTheGround)
            => ComesDownWithinALap(ForgedFlights.Play(world, name, route), target, overTheGround);

        // Leaving out whole laps turned the way back from Ike by up to 137 degrees from the high orbit (todo
        // LOOP-LEAVES-IKE-WITH-A-CORNER-FROM-A-HIGH-ORBIT).
        [Theory]
        [InlineData(60e3)]
        [InlineData(200e3)]
        public void SoItDoes_FromEveryHeightPastIke(double height)
            => ComesDownWithinALap(Forged(Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Ike", 20e3), Stop.Orbit("Duna", height, 30), Stop.Ground("Duna")), "Duna", true);

        // catches: the two ends of the cut some hundred metres to kilometres apart where the orbit is both stretched and tilted,
        // or tilted with no room for the cut where they meet.
        [Theory]
        [InlineData(30, double.NaN, 0.005)]
        [InlineData(30, double.NaN, 0.019)]
        [InlineData(30, 0.5, 0.005)]
        [InlineData(30, 1.0, 0.01)]
        [InlineData(21, 1.0, 0.01)]
        [InlineData(12, 1.0, 0.005)]
        [InlineData(3, 0.5, 0.01)]
        [InlineData(30, 1.9, 0.0)]
        [InlineData(30, 178.5, 0.003)]
        public void ACoastTakesUpTheStep_WhereTheOrbitIsNotQuiteRoundAndLevel(int laps, double tilt, double stretch)
            => ComesDownWithinALap(Forged(Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Ike", 20e3),
                Stop.Orbit("Duna", 100e3, laps, tilt, stretch), Stop.Ground("Duna")), "Duna", true);

        // The Mun has a lap of its own, and whole laps left out would leave it behind.
        [Fact]
        public void AStretchedOrbitPastTheMun_KeepsItsLaps()
        {
            LoopFlight f = Forged(Stop.Ground("Duna"), Stop.FlyBy("Mun", 50e3), Stop.Orbit("Kerbin", 150e3, 30, double.NaN, 0.1), Stop.Ground("Kerbin"));
            Assert.Null(f.Unit.ReaimPlan.Value.CutOverTheGround);
            Assert.NotEmpty(LapsKept(RuleAudit.Run(f, 2), "Kerbin"));
        }

        // Its landing place turns out from under a tilted orbit, so laps stay there.
        [Fact]
        public void ATiltedOrbit_KeepsItsLaps()
        {
            LoopFlight f = Forged(Stop.Ground("Kerbin", -0.0972, -74.5577), Stop.FlyBy("Ike", 20e3), Stop.Orbit("Duna", 100e3, 30, 20.0), Stop.Ground("Duna"));
            Assert.Null(f.Unit.ReaimPlan.Value.CutOverTheGround);
            Assert.NotEmpty(LapsKept(RuleAudit.Run(f, 2), "Duna"));
        }

        // catches: the capture burn into such an orbit off its path by what the ground turned in the laps left out (1,148 km),
        // where the way in passes a moon that does not go round with the ground.
        [Fact]
        public void IntoATiltedOrbitPastMinmus_TheCaptureStaysOnItsPath()
        {
            LoopFlight f = Forged(Stop.Ground("Duna"), Stop.FlyBy("Minmus", 20e3), Stop.Orbit("Kerbin", 150e3, 30, 6.0), Stop.Ground("Kerbin"));
            Assert.True(f.Unit.ReaimPlan.Value.LandingTurnEligible, f.Unit.ReaimPlan.Value.LandingTurnDecline);
            Assert.Contains(f.Unit.LoiterCuts, c => c.StartUT > f.Unit.ReaimPlan.Value.RecordedArrivalUT);
            AuditResult audit = RuleAudit.Run(f, 3);
            Assert.True(audit.WorstJump < Situations.JumpMeters, audit.Table());
            Assert.All(audit.Of(LoopEventKind.Landing), r => Assert.True(r.MissMeters < 10.0, audit.Table()));
        }

        // The run a loop or route of 1.0.6 left on is finished as it was started.
        [Fact]
        public void OnTheRulesBefore_TheLapsStay()
        {
            LoopFlight f = ForgedFlights.Play(world, PastIkeBase, true);
            f.Mission.LoopRules107FromUT = double.NaN;
            f.Build();
            Assert.Null(f.Unit.ReaimPlan?.CutOverTheGround);
        }

        private static OrbitSegment Orbit(double inclination, double eccentricity = 0.0) => new OrbitSegment
        {
            bodyName = "Duna", startUT = 0.0, endUT = 1e5, epoch = 0.0, semiMajorAxis = 420e3, eccentricity = eccentricity, inclination = inclination,
        };

        private const double DunaDay = 65517.859375, DunaGm = 3.0136321e11;

        private static LevelOrbitLaps.Found? Cut(OrbitSegment[] orbits, double fromUT, double untilUT, double daySeconds, double gm,
            double airRadius = 0.0, double mostMetersPerSecond = 100.0)
            => LevelOrbitLaps.CutOverTheGround(orbits, fromUT, untilUT, daySeconds, gm, airRadius, mostMetersPerSecond);

        // Where the ship is over the ground, in the frame that turns with it.
        private static Vector3d OverTheGround(in OrbitSegment orbit, double ut)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, DunaGm, out TwoBodyOrbit flown));
            Vector3d at = flown.GetPositionAtUT(ut);
            double turned = 2.0 * Math.PI * ut / DunaDay;
            return new Vector3d(at.x * Math.Cos(turned) + at.y * Math.Sin(turned), at.y * Math.Cos(turned) - at.x * Math.Sin(turned), at.z);
        }

        // catches: a cut in laps of the stars, one lap too few or too many, and one that begins where the two heights differ.
        [Theory]
        [InlineData(0.0, 0.0, 0.001)]
        [InlineData(1.0, 0.0, 200.0)]
        [InlineData(179.0, 0.0, 200.0)]
        [InlineData(0.0, 0.001, 200.0)]
        public void TheCut_EndsOverThePlaceItBeganAt(double inclination, double eccentricity, double withinMeters)
        {
            OrbitSegment orbit = Orbit(inclination, eccentricity);
            LoopCut cut = Cut(new[] { orbit }, 0.0, 1e5, DunaDay, DunaGm).Value.Cut;
            double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(420e3, 3) / DunaGm);
            double overGround = 1.0 / (1.0 / lap - (inclination > 90.0 ? -1.0 : 1.0) / DunaDay);
            Assert.InRange(cut.StartUT, 0.0, overGround);
            Assert.InRange(1e5 - cut.LengthSeconds, 0.0, overGround);
            Assert.InRange(cut.LengthSeconds / overGround, Math.Floor(1e5 / overGround) - 0.01, Math.Floor(1e5 / overGround) + 0.01);
            Assert.InRange((OverTheGround(orbit, cut.EndUT) - OverTheGround(orbit, cut.StartUT)).magnitude, 0.0, withinMeters);
        }

        private static Vector3d PlaceOn(in OrbitSegment orbit, double ut)
        {
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(orbit, DunaGm, out TwoBodyOrbit flown));
            return flown.GetPositionAtUT(ut);
        }

        // catches: a coast turned the wrong way, one that ends beside the recorded orbit, and one through the air.
        [Theory]
        [InlineData(1.0, 0.01)]
        [InlineData(0.5, 0.005)]
        [InlineData(179.0, 0.01)]
        public void TheCoastAfterIt_LeadsFromTheShipToItsOrbit(double inclination, double eccentricity)
        {
            OrbitSegment orbit = Orbit(inclination, eccentricity);
            LevelOrbitLaps.Found found = Cut(new[] { orbit }, 0.0, 1e5, DunaDay, DunaGm, 370e3).Value;
            OrbitSegment coast = found.Coast.Value;
            Assert.Equal(found.Cut.EndUT, coast.startUT);
            Assert.InRange((OverTheGround(coast, found.Cut.EndUT) - OverTheGround(orbit, found.Cut.StartUT)).magnitude, 0.0, 0.1);
            Assert.InRange((PlaceOn(coast, coast.endUT) - PlaceOn(orbit, coast.endUT)).magnitude, 0.0, 0.1);
            Assert.True((OverTheGround(orbit, found.Cut.EndUT) - OverTheGround(orbit, found.Cut.StartUT)).magnitude > 1.0);
            Assert.Null(Cut(new[] { orbit }, 0.0, 1e5, DunaDay, DunaGm, 430e3)?.Coast);
            // Dearer than a ship may aim for (rule G9).
            Assert.Null(Cut(new[] { orbit }, 0.0, 1e5, DunaDay, DunaGm, 370e3, 1.0)?.Coast);
        }

        [Fact]
        public void ThereIsNoCut_WithoutAWholeLapOrADay()
        {
            Assert.Null(Cut(new[] { Orbit(0.0) }, 0.0, 3000.0, DunaDay, DunaGm));
            Assert.Null(Cut(new[] { Orbit(0.0) }, 0.0, 1e5, 0.0, DunaGm));
            Assert.Null(Cut(new OrbitSegment[0], 0.0, 1e5, DunaDay, DunaGm));
        }

        [Theory]
        [InlineData(100.0, 1000.0, -36.0)]
        [InlineData(2900.0, 1000.0, 36.0)]
        [InlineData(3000.0, 1000.0, 0.0)]
        public void WhatFollows_IsTurnedBackByWhatTheGroundTurns(double cutSeconds, double daySeconds, double degrees)
            => Assert.Equal(degrees, LevelOrbitLaps.TurnedFurtherDegrees(new LoopCut { StartUT = 5.0, LengthSeconds = cutSeconds }, daySeconds), 9);
    }
}
