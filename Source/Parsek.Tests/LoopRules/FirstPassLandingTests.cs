using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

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
        private readonly ITestOutputHelper output;

        public FirstPassLandingTests(ITestOutputHelper output)
        {
            this.output = output;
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

            l.Mission.LoopRules107FromUT = loadUT;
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
            l.Mission.LoopTrueWindowsFromUT = l.Mission.LoopRules107FromUT = l.Mission.LoopAnchorUT;
            l.Build();
            Assert.Null(l.Unit.EarlierRun);
        }

        // Every ship of the unit the scenes draw at `ut`: its launch number and where in the recording it is, read as the
        // engine and the Space Center read them (one copy for each launch where the flight overlaps itself, else one).
        internal static SortedDictionary<long, double> ShipsAt(LoopFlight l, double ut)
        {
            var ships = new SortedDictionary<long, double>();
            GhostPlaybackLogic.LoopUnitSet live = l.Units.LiveAt(ut);
            foreach (int i in l.Unit.MemberIndices)
            {
                if (!live.TryGetUnitForMember(i, out GhostPlaybackLogic.LoopUnit unit))
                    continue;
                double from = unit.MemberStartUT(i, l.Committed[i].StartUT), to = unit.MemberEndUT(i, l.Committed[i].EndUT);
                if (!(to > from))
                    continue;
                if (!GhostPlaybackLogic.UnitMemberOverlaps(unit))
                {
                    if (GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, ut, from, to, out double at, out long cycle, out _)
                        == GhostPlaybackLogic.UnitMemberRenderDecision.Render)
                        ships[cycle] = at;
                    continue;
                }
                double schedule = GhostPlaybackLogic.ComputeMemberOverlapScheduleStartUT(unit.PhaseAnchorUT, unit.SpanStartUT, from);
                double step = GhostPlaybackLogic.ResolveOverlapCadence(unit.OverlapCadenceSeconds, to - from, false);
                if (ut < schedule)
                    continue;
                GhostPlaybackLogic.GetActiveCycles(ut, schedule, schedule + to - from, step, 20, out long first, out long last);
                for (long c = first; c <= last; c++)
                    if (ut - (schedule + c * step) <= to - from)
                        ships[c] = from + ut - (schedule + c * step);
            }
            return ships;
        }

        // catches: a loop whose flight is longer than one turn of the ground, so that several of its ships are under way, losing
        // them all at the load that brings the shorter run (1.0.6 flew every lap); one that sends another ship off on every lap
        // after it; a ship that jumps or is counted anew; and a turn of the ground without a landing.
        [Theory]
        [InlineData("Kerbin", 100.0, 12.0, 0.3, true, false)]
        [InlineData("Kerbin", 100.0, 12.0, 0.3, false, false)]
        [InlineData("Kerbin", 100.0, 12.0, 0.98, true, false)]
        [InlineData("Kerbin", 100.0, 14.0, 0.05, true, true)]
        [InlineData("Kerbin", 100.0, 30.0, 0.5, true, false)]
        [InlineData("Kerbin", 100.0, 30.0, 0.01, false, true)]
        [InlineData("Mun", 30.0, 60.0, 0.1, true, false)]
        [InlineData("Mun", 30.0, 60.0, 0.9, false, true)]
        public void ALoopWithSeveralShipsUnderWay_LosesNone_AndTheNextLandsOnTheFirstPass(
            string body, double km, double laps, double share, bool since106, bool rewound)
        {
            // The player asked for a ship every half minute: with an interval nobody set they fly one at a time.
            LoopFlight l = Loop(Forge(Stop.Orbit(body, km * 1e3, laps), Stop.Ground(body, 0.0, 40.0)), m => OneShipAtATimeTests.Every(m, 30.0));
            GhostPlaybackLogic.LoopUnit today = l.Unit;
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(l.Mission, l.Trees, l.Committed, 30.0,
                world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit old));
            Assert.True(GhostPlaybackLogic.OverlapsItself(old));
            double turn = old.OverlapCadenceSeconds, span = old.SpanEndUT - old.SpanStartUT;
            double lastLaunchUT = old.PhaseAnchorUT + 5 * turn, loadUT = lastLaunchUT + share * turn;

            l.Mission.LoopRules107FromUT = rewound ? loadUT + 9.5 * turn : loadUT;
            l.Mission.LoopTrueWindowsFromUT = since106 ? l.Mission.LoopAnchorUT : l.Mission.LoopRules107FromUT;
            if (rewound)
            {
                MissionStore.ResetForTesting();
                MissionTrueWindowsTests.Store(l.Mission);
                MissionStore.RestampLoopsAheadOfClock(loadUT, false, "test");
                Assert.Equal(loadUT, l.Mission.LoopRules107FromUT);
            }
            l = l.Reload(loadUT);

            int landed = 0;
            for (double ut = loadUT; ut < loadUT + span + 3.0 * turn; ut += 97.0)
            {
                SortedDictionary<long, double> ships = ShipsAt(l, ut);
                string at = "at load+" + (ut - loadUT) + ": " + string.Join(", ", ships.Select(s => s.Key + "@" + (s.Value - old.SpanStartUT)));
                for (long launch = 0; launch < 20; launch++)
                {
                    double plays = old.SpanStartUT + ut - (old.PhaseAnchorUT + launch * turn);
                    bool flies = plays <= old.SpanEndUT - 0.5 && plays >= (launch <= 5 ? old.SpanStartUT : today.SpanStartUT + 0.5);
                    if (flies)
                    {
                        Assert.True(ships.TryGetValue(launch, out double shown), "no ship " + launch + " " + at);
                        Assert.InRange(shown, plays - 0.01, plays + 0.01);
                        landed += plays > old.SpanEndUT - 98.0 ? 1 : 0;
                    }
                    else if (plays < old.SpanStartUT || (launch > 5 && plays < today.SpanStartUT - 0.5))
                        Assert.False(ships.ContainsKey(launch), "too early " + launch + " " + at);
                }
            }
            Assert.True(landed >= 2);

            Assert.Contains(log, x => x.Contains("timing hand-over") && x.Contains("finishes=runs-under-way"));
            // The countdown never names a launch on the old laps, nor a ship that is on its way already.
            double nextUT = GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, loadUT);
            Assert.Equal(lastLaunchUT + today.LapsLeftOutSeconds + turn, nextUT, 1);
            Assert.Equal(nextUT + turn, GhostPlaybackLogic.NextLoopLaunchUT(l.Unit, nextUT + 1.0), 1);
            // One launch for each turn of the ground, before and after.
            Assert.Equal(turn, GhostPlaybackLogic.UnitLaunchCadenceSeconds(today), 1);
        }

        // catches: a ship that is of both clocks, told to a rival twice; and a loop whose launches a rival is never told again
        // once its earlier ships are down (multiplayer, MP-RIVALS-LOOPS).
        [Theory]
        [InlineData(9.0)]
        [InlineData(11.0)]
        [InlineData(12.0)]
        [InlineData(14.0)]
        [InlineData(30.0)]
        public void ALoopWhoseShipsAreOfBothClocks_IsToldToARivalOnceTheEarlierOneIsOver(double laps)
        {
            LoopFlight l = Loop(Forge(Stop.Orbit("Kerbin", 100e3, laps), Stop.Ground("Kerbin", 0.0, 40.0)), m => OneShipAtATimeTests.Every(m, 30.0));
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(l.Mission, l.Trees, l.Committed, 30.0,
                world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit old));
            double lastLaunchUT = GhostPlaybackLogic.NextLoopLaunchUT(old, l.NowUT + 1e6), loadUT = lastLaunchUT + 0.3 * (old.SpanEndUT - old.SpanStartUT);
            l.Mission.LoopRules107FromUT = loadUT;
            l = l.Reload(loadUT);
            GhostPlaybackLogic.EarlierLoopRun run = l.Unit.EarlierRun;
            Assert.NotNull(run);
            bool handsOver = log.Exists(x => x.Contains("timing hand-over") && x.Contains("finishes=runs-under-way"));
            bool told = LaunchList.TryMake(l.Mission, l.Tree, l.Unit, l.Units, world.Bodies, loadUT, null, out _, out string why);
            output.WriteLine(laps + " laps: hands over=" + handsOver + " told=" + told + " " + why);
            Assert.Equal(!handsOver, told);
            if (!told)
                Assert.Equal(PlainLoops.FinishesEarlier, why);
            bool later = LaunchList.TryMake(l.Mission, l.Tree, l.Unit, l.Units, world.Bodies, run.UntilUT + 1.0, null, out _, out why);
            Assert.True(later || why != PlainLoops.FinishesEarlier, why);
        }

        // catches: a ship lost where so many are under way that only every second or third turn of the ground has a launch, and
        // the shorter run launches more often; where the two never meet on one launch the loop goes on as it was.
        [Theory]
        [InlineData(240.0, 30.0, true)]
        [InlineData(500.0, 32000.0, false)]
        public void ALoopWithMoreShipsThanAreDrawn_LosesNone(double laps, double everySeconds, bool handsOver)
        {
            LoopFlight l = Loop(Forge(Stop.Orbit("Kerbin", 100e3, laps), Stop.Ground("Kerbin", 0.0, 40.0)), m => OneShipAtATimeTests.Every(m, everySeconds));
            GhostPlaybackLogic.LoopUnit today = l.Unit;
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(l.Mission, l.Trees, l.Committed, 30.0,
                world.Bodies, TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit old));
            double step = old.OverlapCadenceSeconds, span = old.SpanEndUT - old.SpanStartUT;
            Assert.True(step > 1.4 * GhostPlaybackLogic.UnitLaunchCadenceSeconds(today));
            double loadUT = old.PhaseAnchorUT + 25.3 * step;
            l.Mission.LoopRules107FromUT = loadUT;
            l = l.Reload(loadUT);
            Assert.Equal(handsOver, l.Unit.LapsLeftOutSeconds > 0.0);
            Assert.Contains(log, x => x.Contains("timing hand-over") && x.Contains(handsOver ? "finishes=runs-under-way" : "finishes=never"));
            double[] atLoad = ShipsAt(l, loadUT).Values.ToArray();
            Assert.Equal(Math.Ceiling(span / step - 0.3), atLoad.Length);
            for (double ut = loadUT; ut < loadUT + span; ut += 1013.0)
            {
                double[] now = ShipsAt(l, ut).Values.ToArray();
                foreach (double was in atLoad)
                    if (was + ut - loadUT < old.SpanEndUT - 0.5)
                        Assert.True(now.Any(at => Math.Abs(at - (was + ut - loadUT)) < 0.01), "ship lost at load+" + (ut - loadUT));
            }
        }

        // catches: a ship that begins in the middle of its climb (an earlier part of the flight switched off) and starts later
        // now, its climb left out with the laps: low over the Mun a climb is recorded as an approach.
        [Fact]
        public void AFlightThatBeginsInItsClimb_KeepsIt()
        {
            ForgedFlight f = Forge(Stop.Ground("Mun", 0.0, 0.0), Stop.Orbit("Mun", 12e3, 5), Stop.Ground("Mun", 0.0, 40.0));
            FlightForge.Piece orbit = OrbitOf(f);
            double from = orbit.StartUT - 30.0;
            Assert.Contains(f.Committed, r => r.TrackSections.Exists(
                s => s.environment == SegmentEnvironment.Approach && s.startUT <= from && s.endUT > from));
            LoopFlight l = Loop(f, m => m.SpanStartFloorUT = from);
            Assert.Equal(from, l.Unit.SpanStartUT, 1);
        }
    }
}
