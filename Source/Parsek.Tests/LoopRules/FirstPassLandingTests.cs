using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A loop that begins in a level orbit and lands comes down on the first pass over its landing place
    /// (docs/dev/route-and-loop-rules.md section 5, owner 2026-12-23; todo LANDING-FROM-ORBIT-WAITS-TOO-MANY-LAPS):
    /// <c>MissionLoopUnitBuilder.FirstPassLanding</c>. On made-up flights played through the product.
    /// </summary>
    [Collection("Sequential")]
    public class FirstPassLandingTests : IDisposable
    {
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public FirstPassLandingTests()
        {
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private ForgedFlight Forge(params Stop[] stops) => FlightForge.Forge(world, ForgedFlights.FromUT, stops);

        private LoopFlight Loop(ForgedFlight f, Action<Mission> change = null)
        {
            f.PutInStore();
            LoopFlight l = LoopFlight.FromStore(world, f.Name).Loop(change);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        private static FlightForge.Piece OrbitOf(ForgedFlight f) => f.Pieces.First(p => p.Kind == FlightForge.PieceKind.Coast);

        // The laps left out, a whole number of them.
        private static double LapsOut(LoopFlight l, FlightForge.Piece orbit)
        {
            double laps = l.Unit.LapsLeftOutSeconds / orbit.Conic.Period;
            Assert.Equal(Math.Round(laps), laps, 2);
            Assert.Equal(l.Mission.LoopAnchorUT, l.NowUT);
            return Math.Round(laps);
        }

        // catches: a loop that flies its recorded laps again before it comes down; one that lands beside its place because of
        // the laps it left out; and a ship that jumps where it begins.
        [Theory]
        [InlineData("Kerbin", 100.0, 2.0)]
        [InlineData("Kerbin", 100.0, 9.3)]
        [InlineData("Mun", 30.0, 2.0)]
        [InlineData("Duna", 80.0, 3.0)]
        // High up a lap takes most of a day, and the ship still lands within one of its beginning.
        [InlineData("Kerbin", 2000.0, 3.0)]
        public void ALandingFromALevelOrbit_ComesWithinOneLap_OnItsPlace(string body, double km, double laps)
        {
            ForgedFlight f = Forge(Stop.Orbit(body, km * 1e3, laps), Stop.Ground(body, 0.0, 40.0));
            FlightForge.Piece orbit = OrbitOf(f);
            LoopFlight l = Loop(f);
            double lap = orbit.Conic.Period;
            Assert.True(LapsOut(l, orbit) >= Math.Floor(laps) - 1.0, string.Join("\n", log.Where(x => x.Contains("MissionLoopUnit"))));
            Assert.InRange(orbit.EndUT - l.Unit.SpanStartUT, 0.0, lap + 1.0);
            Assert.Equal(f.StartUT + l.Unit.LapsLeftOutSeconds, l.Unit.SpanStartUT, 3);
            Assert.Contains(log, x => x.Contains("[Mission]") && x.Contains("lands on the first pass"));

            AuditResult audit = RuleAudit.Run(l, 4);
            Assert.Equal(4, audit.Launches.Count);
            Assert.True(audit.Worst(LoopEventKind.Landing) < 1.0, audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
            Assert.All(audit.Launches, x => Assert.True(x.Missing.Count == 0 && x.Unplaced.Count == 0 && !x.OutOfOrder, audit.Table()));
        }

        // catches: laps left out of a tilted orbit, which passes over the place on its recorded laps alone, or of an orbit the
        // ship leaves for another one before it lands.
        [Theory]
        [InlineData(true, "its orbit is tilted")]
        [InlineData(false, "it goes round in another orbit before it lands")]
        public void ATiltedOrbit_OrOneBeforeAnother_FliesEveryLap(bool tilted, string because)
        {
            LoopFlight l = Loop(tilted
                ? Forge(Stop.Orbit("Kerbin", 100e3, 3, 45), Stop.Ground("Kerbin", 20.0, 50.0))
                : Forge(Stop.Orbit("Kerbin", 300e3, 3), Stop.Orbit("Kerbin", 100e3, 3), Stop.Ground("Kerbin", 0.0, 50.0)));
            Assert.Equal(0.0, l.Unit.LapsLeftOutSeconds);
            Assert.Equal(l.Tree.Recordings.Values.Min(r => r.StartUT), l.Unit.SpanStartUT, 3);
            Assert.Contains(log, x => x.Contains("flies every lap again: " + because));
        }

        // catches: a stage dropped, a kerbal out or a burn in the laps that the loop no longer shows.
        [Theory]
        [InlineData(0.4, false, 0)]
        [InlineData(2.4, false, 2)]
        [InlineData(0.4, true, 0)]
        [InlineData(2.4, true, 2)]
        public void WhatHappensInTheLaps_IsStillShown(double afterLaps, bool burn, int lapsOut)
        {
            ForgedFlight f = Forge(Stop.Orbit("Kerbin", 100e3, 6), Stop.Ground("Kerbin", 0.0, 40.0));
            FlightForge.Piece orbit = OrbitOf(f);
            double ut = orbit.StartUT + afterLaps * orbit.Conic.Period;
            if (burn)
            {
                Recording ship = f.Committed[0];
                int i = ship.TrackSections.FindIndex(s => s.startUT <= ut && s.endUT > ut);
                TrackSection before = ship.TrackSections[i], after = before;
                before.endUT = after.startUT = ut;
                TrackSection burns = after;
                burns.environment = SegmentEnvironment.ExoPropulsive;
                burns.endUT = after.startUT = ut + 5.0;
                ship.TrackSections[i] = before;
                ship.TrackSections.Insert(i + 1, burns);
                ship.TrackSections.Insert(i + 2, after);
            }
            else
                f.Tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "drop", UT = ut, Type = BranchPointType.JointBreak, ParentRecordingIds = new List<string> { f.Committed[0].RecordingId },
                });
            LoopFlight l = Loop(f);
            Assert.True(l.Unit.SpanStartUT <= ut);
            Assert.InRange(LapsOut(l, orbit), Math.Max(0, lapsOut - (burn ? 1 : 0)), lapsOut);
        }

        // catches: laps left out of the orbit in which a mother ship waits for the lander that comes back to it.
        [Theory]
        [InlineData(0.02)]
        [InlineData(0.5)]
        public void ALanderThatComesBackToItsMotherShip_KeepsTheLapsOfBoth(double releaseShare)
        {
            Func<double, Stop[]> stops = stay => new[]
            {
                Stop.Orbit("Mun", 30e3, 6), Stop.Ground("Mun", waitSeconds: stay), Stop.Orbit("Mun", 30e3, 3),
            };
            double atLeast = MotherShip.StayToMeet(stops, 1, 3600.0, s => Forge(s));
            ForgedFlight f = Forge(stops(atLeast));
            FlightForge.Piece orbit = OrbitOf(f);
            MotherShip.Meeting m = MotherShip.Part(f, stops(atLeast), 1, releaseShare);
            LoopFlight l = Loop(f);
            // Only laps before the two part may go, and none of those either where the ship they fly in is met again.
            Assert.True(l.Unit.SpanStartUT <= m.ReleaseUT + 1.0, "begins at " + l.Unit.SpanStartUT + ", parts at " + m.ReleaseUT);
            if (releaseShare < 0.1)
                Assert.Equal(0.0, l.Unit.LapsLeftOutSeconds);
            Assert.True(l.Unit.LapsLeftOutSeconds < orbit.EndUT - orbit.StartUT);
        }

        // catches: a loop of an older version that breaks its run off, or lands twice in one turn of the ground, at the load
        // that brings the shorter run. `since106`: it was switched on in 1.0.6, which knew every other rule of today.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALoopUnderWay_FinishesItsRunWithEveryLap_ThenLandsOnTheFirstPass(bool since106)
        {
            LoopFlight l = Loop(Forge(Stop.Orbit("Kerbin", 100e3, 4), Stop.Ground("Kerbin", 0.0, 40.0)));
            GhostPlaybackLogic.LoopUnit today = l.Unit;
            Assert.True(today.LapsLeftOutSeconds > 0.0);
            Assert.Null(today.EarlierRun);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(l.Mission, l.Trees, l.Committed, 30.0,
                world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit old));
            Assert.Equal(0.0, old.LapsLeftOutSeconds);
            double launchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, l.NowUT + 1e6);
            double loadUT = launchUT + 0.5 * (old.SpanEndUT - old.SpanStartUT);
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, loadUT, out _, out double endUT));

            l.Mission.LoopFirstPassFromUT = loadUT;
            l.Mission.LoopTrueWindowsFromUT = since106 ? l.Mission.LoopAnchorUT : loadUT;
            l.Build();
            Assert.NotNull(l.Unit.EarlierRun);
            Assert.Equal(endUT, l.Unit.EarlierRun.UntilUT, 2);
            Assert.Equal(old.SpanStartUT, l.Unit.At(loadUT).SpanStartUT, 3);
            Assert.Equal(launchUT, GhostPlaybackLogic.LastLoopLaunchUT(l.Unit.At(loadUT), loadUT), 1);
            Assert.True(GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, endUT) >= endUT);
            Assert.Equal(today.SpanStartUT, l.Unit.At(endUT + 1.0).SpanStartUT, 3);

            // Loaded again later it says the same, and one switched on today finishes nothing.
            LoopFlight again = l.Reload(loadUT + 60.0);
            Assert.Equal(endUT, again.Unit.EarlierRun.UntilUT, 2);
            l.Mission.LoopTrueWindowsFromUT = l.Mission.LoopFirstPassFromUT = l.Mission.LoopAnchorUT;
            l.Build();
            Assert.Null(l.Unit.EarlierRun);
        }
    }
}
