using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using D = Parsek.Tests.StationLadderDirectCoastTests;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Tests
{
    // What the wait before a landing has to leave alone: the course of the ship, the ships and stages beside
    // it, a dock after the landing, and the deliveries of a route that already runs.
    public partial class LandingAfterLapsTests
    {
        private static double Degrees(Vector3d a, Vector3d b)
            => Math.Acos(Math.Max(-1.0, Math.Min(1.0, Vector3d.Dot(a, b) / (a.magnitude * b.magnitude)))) * 180.0 / Math.PI;

        private static Vector3d Turned(Vector3d v, double seconds)
        {
            double a = 2.0 * Math.PI * seconds / Day;
            return new Vector3d(Math.Cos(a) * v.x - Math.Sin(a) * v.y, Math.Sin(a) * v.x + Math.Cos(a) * v.y, v.z);
        }

        private static long LaunchesIn(MissionRelaunchSchedule s, double days)
            => s.TryResolveActiveLaunch(days * Day, out _, out long last) ? last + 1 : 0;

        // ------------------------------------------------------------------ the course

        // catches: the wait of a tilted orbit ending over the right place with the ship flying the other way
        // (53 degrees at once at an inclination of 28).
        [Theory]
        [InlineData(28.0, 700000.0)]
        [InlineData(28.0, 712000.0)]
        [InlineData(28.0, 745000.0)]
        [InlineData(50.0, 712000.0)]
        [InlineData(90.0, 712000.0)]
        [InlineData(152.0, 745000.0)]
        public void TiltedOrbit_TheShipKeepsItsCourseWhenTheWaitEnds(double inclination, double sma)
        {
            var committed = new List<Recording> { Ship(inclination) };
            committed[0].OrbitSegments[1] = Orbit(UndockUT + 50.0, LastEnd, sma, inclination);
            ConstraintExtraction x = Extraction();
            MissionRelaunchSchedule before = Schedule(x, Run()), s = Schedule(x, Keep(committed, Run(), x));
            GhostPlaybackLogic.LoopUnitSet units = Set(s, 1, s.FirstLaunchUT);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(committed[0].OrbitSegments[1], Mu, out TwoBodyOrbit orbit));
            double hold = s.Landing.Wait.HoldUT, worst = 0.0;
            orbit.GetStateAtUT(hold, out Vector3d place, out Vector3d course);
            int waited = 0;
            for (long k = 0; k < 20; k++)
            {
                double live = LiveAtEnd(s, k, hold);
                Drawn d = Read(units, committed, 0, live - 0.05);
                orbit.GetStateAtUT(d.LoopUT + d.Lead, out Vector3d ship, out Vector3d flies);
                worst = Math.Max(worst, Degrees(flies, Turned(course, live - hold)));
                waited += d.Lead > 1.0 ? 1 : 0;
                Assert.True((ship - Turned(place, live - hold)).magnitude < 0.021 * sma);
            }
            output.WriteLine(string.Format(CultureInfo.InvariantCulture,
                "inclination {0} at {1:F0} km: worst turn {2:F1} degrees, launches in 1000 days {3}, before {4}",
                inclination, (sma - Radius) / 1000.0, worst, LaunchesIn(s, 1000.0), LaunchesIn(before, 1000.0)));
            Assert.True(waited > 0);
            Assert.True(worst <= LandingWait.MaxTurnDegrees + 0.1);
        }

        // catches: a knob kept although no launch can use it, or a pass taken in the wrong direction rather than none.
        [Fact]
        public void NoPassInTheRecordedDirection_EveryLaunchFliesItsRecordedLaps()
        {
            var committed = new List<Recording> { Ship(90.0) };
            committed[0].OrbitSegments[1] = Orbit(UndockUT + 50.0, LastEnd, 800000.0, 90.0);
            Assert.Null(Keep(committed, Run(), Extraction()));
            Assert.Contains(logLines, l => l.Contains("no changed number of laps brings its place back within 4 turns of the body")
                && l.Contains("every launch flies its recorded laps"));
        }

        // ------------------------------------------------------------------ a dock after the landing

        // catches: a second dock with the station after the landing, which the wait would put up to 141 km off.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ADockInOrbitAfterTheLanding_RefusesTheWait(bool inOrbit)
        {
            const double secondDock = 24000.0, end = 25000.0;
            Recording ship = Ship();
            if (inOrbit)
                ship.OrbitSegments.Add(Orbit(20000.0, 23900.0, StationSma));
            else
                ship.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, End, end));
            ship.ExplicitEndUT = end;
            var tree = new RecordingTree { Id = "t" };
            foreach (double ut in new[] { DockUT, secondDock })
                tree.BranchPoints.Add(new BranchPoint
                {
                    Id = "d" + ut, Type = BranchPointType.Dock, UT = ut,
                    ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string>(),
                });
            PhasingKnobInput run = Run();
            run.SpanSeconds = end;
            PhasingKnobInput kept = Keep(new List<Recording> { ship }, run, Extraction(), null, tree);
            if (!inOrbit)
            {
                // A base on the ground is where the ground is.
                Assert.NotNull(kept?.Landing?.Wait);
                return;
            }
            Assert.Null(kept);
            Assert.Contains(logLines, l => l.Contains("it docks or undocks in orbit after the landing"));
        }

        // ------------------------------------------------------------------ what flies on beside it

        private static Recording Left(string id, bool debris, params OrbitSegment[] orbits)
        {
            var rec = new Recording
            {
                RecordingId = id, VesselName = id, VesselPersistentId = 9u, IsDebris = debris,
                LoopSyncParentIdx = debris ? 0 : -1, TerminalStateValue = TerminalState.Orbiting,
                ExplicitStartUT = orbits[0].startUT, ExplicitEndUT = orbits[orbits.Length - 1].endUT,
            };
            rec.OrbitSegments.AddRange(orbits);
            return rec;
        }

        // catches: a stage left in orbit in one row of several orbits turned with the ship's way down, a wait's
        // turn of the planet (up to half an orbit) off its own path from its next orbit on.
        [Fact]
        public void AStageLeftOnSeveralOrbits_IsNotTurnedWithTheShipsWayDown()
        {
            var committed = new List<Recording>
            {
                Ship(),
                Left("left", true, Orbit(UndockUT, LastEnd + 200.0, 705000.0), Orbit(LastEnd + 200.0, End, 705000.0)),
            };
            ConstraintExtraction x = Extraction();
            var windows = new Dictionary<int, GhostPlaybackLogic.LoopUnit.MemberWindow>
                { [0] = new GhostPlaybackLogic.LoopUnit.MemberWindow(committed[0].StartUT, committed[0].EndUT) };
            MissionRelaunchSchedule s = Schedule(x, Keep(committed, Run(), x, windows));
            GhostPlaybackLogic.LoopUnitSet units = Set(s, 1, s.FirstLaunchUT);
            Assert.True(s.Landing.PlaysOn("left"));
            List<IPlaybackTrajectory> all = committed.Cast<IPlaybackTrajectory>().ToList();
            Assert.Null(GhostPlaybackLogic.UnitConicsTurnFromUT(1, all, units));
            LoopTurnBackBodies bodies = GhostPlaybackLogic.ResolveLoopTurnBackBodies(new LoopTurnBackBodiesCache(), 1, all, units);
            Assert.Null(new LoopTurnBack(1.0, bodies).ConicTurn(committed[1].OrbitSegments[1]));
            // The ship's own way down still turns.
            Assert.NotNull(GhostPlaybackLogic.UnitConicsTurnFromUT(0, all, units));
        }

        // catches: a frame between the end of the wait and the end of the orbit, which draws the ship where the
        // recording had it, over 1,000 km from where it waited.
        [Fact]
        public void WhenTheWaitEnds_NothingIsLeftOfTheLastOrbit()
        {
            var committed = new List<Recording> { Ship() };
            ConstraintExtraction x = Extraction();
            MissionRelaunchSchedule s = Schedule(x, Keep(committed, Run(), x));
            GhostPlaybackLogic.LoopUnitSet units = Set(s, 1, s.FirstLaunchUT);
            double hold = s.Landing.Wait.HoldUT;
            for (long k = 0; k < 4; k++)
                foreach (double after in new[] { -0.5, -0.0005, 0.00005, 0.0002, 0.0006, 0.0009, 0.5 })
                {
                    double at = Read(units, committed, 0, LiveAtEnd(s, k, hold) + after).LoopUT;
                    Assert.True(after < 0.0 ? at <= hold : at >= LastEnd, "launch " + k + " " + after + " reads " + (at - hold));
                }
        }

        // catches: a hold so close to the orbit's end that the clock's rounding reads past it, which would draw
        // the ship on its way down for the whole wait.
        [Theory]
        [InlineData(1e6)]
        [InlineData(1e8)]
        [InlineData(1e9)]
        [InlineData(3e9)]
        public void TheWaitStandsOnTheLastOrbit_AlsoLateInAGame(double startUT)
        {
            int read = 0;
            for (int i = 0; i < 400; i++)
            {
                double spanStart = startUT + 0.1234567 * i, end = spanStart + 5000.0 + 7.7654321 * i;
                double hold = end - LandingWait.HoldBeforeEndSeconds;
                var timing = new LaunchTimingEntry
                {
                    Cuts = new List<GhostPlaybackLogic.LoopCut>
                        { new GhostPlaybackLogic.LoopCut { StartUT = spanStart + 1000.1, LengthSeconds = 1234.567 } },
                    Inserts = new List<LoopInsert>
                    {
                        new LoopInsert { AtUT = spanStart + 900.3, Seconds = 777.77, LapSeconds = 777.77 },
                        new LoopInsert { AtUT = hold, Seconds = 1800.9, LapSeconds = 1958.0, Holds = true },
                    },
                    EffectiveSpanSeconds = 9000.0 + 7.7654321 * i - 1234.567 + 777.77 + 1800.9,
                };
                double begins = hold - spanStart - 1234.567 + 777.77;
                foreach (double into in new[] { 0.01, 1.7, 901.3, 1800.8 })
                {
                    GhostPlaybackLogic.SpanLoopFrame f = GhostPlaybackLogic.ComputeLaunchTimingFrame(
                        timing, begins + into, spanStart, 9000.0 + 7.7654321 * i, 0);
                    Assert.InRange(f.CoastLeadSeconds, into - 1e-4, into + 1e-4);
                    // The way down is read from a quarter of the margin after the hold on.
                    Assert.True(f.LoopUT < hold + 0.25 * LandingWait.HoldBeforeEndSeconds, "off by " + (f.LoopUT - hold));
                    read++;
                }
            }
            Assert.Equal(1600, read);
        }

        // Where a member or a rider of member 0 is drawn on the first of its orbits.
        private static Vector3d PlaceOf(GhostPlaybackLogic.LoopUnitSet units, List<Recording> committed, int i, double live)
        {
            Assert.True(units.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out _));
            double lead = GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds(i, live, loopUT, units, committed[i]);
            Assert.True(TwoBodyOrbit.TryCreateFromSegmentStoredFrame(committed[i].OrbitSegments[0], Mu, out TwoBodyOrbit orbit));
            orbit.GetStateAtUT(loopUT + lead, out Vector3d at, out _);
            return at;
        }

        // catches: a stage or a depot left in orbit jumping back by the wait when the ship goes down (up to
        // 1,400 km), in one recorded piece or in two.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WhatIsLeftInOrbit_GoesOnWhereItIsWhenTheWaitEnds(bool debris)
        {
            var committed = new List<Recording>
            {
                Ship(),
                Left("left", debris, Orbit(UndockUT, LastEnd + 200.0, 705000.0)),
                Left("on", debris, Orbit(LastEnd + 200.0, End, 705000.0)),
            };
            foreach (Recording r in committed.Skip(1))
                r.ChainId = "chain";
            ConstraintExtraction x = Extraction();
            var windows = Enumerable.Range(0, debris ? 1 : 3).ToDictionary(
                i => i, i => new GhostPlaybackLogic.LoopUnit.MemberWindow(committed[i].StartUT, committed[i].EndUT));
            PhasingKnobInput kept = Keep(committed, Run(), x, windows);
            Assert.NotNull(kept?.Landing?.Wait);
            MissionRelaunchSchedule s = Schedule(x, kept);
            GhostPlaybackLogic.LoopUnitSet units = Set(s, debris ? 1 : 3, s.FirstLaunchUT);
            Assert.True(units.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            double lap = D.LapOf(705000.0), hold = s.Landing.Wait.HoldUT;
            int waited = 0;
            for (long k = 0; k < 8; k++)
            {
                s.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                waited += s.Landing.WaitSeconds(t.KeptRevs - 4) > 1.0 ? 1 : 0;
                Assert.False(unit.Launches.LeavesOutDroppedStage(1, k));
                // Before, in and after the wait, and into the second piece.
                double from = LiveAtEnd(s, k, hold);
                double start = from - s.Landing.WaitSeconds(t.KeptRevs - 4) - 100.0;
                Vector3d last = PlaceOf(units, committed, 1, start);
                for (double live = start; live < from + 600.0; live += 7.0)
                {
                    int piece = live < from + 201.0 ? 1 : 2;
                    Vector3d now = PlaceOf(units, committed, piece, live);
                    if (live > start)
                        Assert.InRange((now - last).magnitude, 0.0, 1.01 * 7.0 * 2.0 * Math.PI * 705000.0 / lap);
                    last = now;
                }
            }
            Assert.True(waited > 0);
        }

        // catches: the wait taken beside a ship that cannot play on, or a stage that cannot drawn all the same.
        [Theory]
        [InlineData("burns")]
        [InlineData("near")]
        [InlineData("met")]
        [InlineData("moonOrbit")]
        public void WhatCannotGoOnByItself_IsRefusedAsAShip_AndLeftOutAsAStage(string shape)
        {
            foreach (bool debris in new[] { false, true })
            {
                Recording left = Left("left", debris, Orbit(UndockUT, LastEnd + 200.0, 705000.0),
                    Orbit(LastEnd + 200.0, End, shape == "burns" ? 760000.0 : 705000.0));
                var tree = new RecordingTree { Id = "t" };
                if (shape == "near")
                    left.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, LastEnd - 50.0, LastEnd + 50.0));
                else if (shape == "met")
                    tree.BranchPoints.Add(new BranchPoint
                    {
                        Id = "met", Type = BranchPointType.Dock, UT = LastEnd + 300.0,
                        ParentRecordingIds = new List<string> { "left" }, ChildRecordingIds = new List<string>(),
                    });
                else if (shape == "moonOrbit")
                {
                    OrbitSegment mun = left.OrbitSegments[1];
                    mun.bodyName = "Mun";
                    left.OrbitSegments[1] = mun;
                }
                var committed = new List<Recording> { Ship(), left };
                var windows = Enumerable.Range(0, debris ? 1 : 2).ToDictionary(
                    i => i, i => new GhostPlaybackLogic.LoopUnit.MemberWindow(committed[i].StartUT, committed[i].EndUT));
                ConstraintExtraction x = Extraction();
                PhasingKnobInput kept = Keep(committed, Run(), x, windows, tree);
                if (!debris)
                {
                    Assert.Null(kept);
                    continue;
                }
                MissionRelaunchSchedule s = Schedule(x, kept);
                for (long k = 0; k < 6; k++)
                {
                    s.TryGetLaunchTiming(k, out LaunchTimingEntry t);
                    Assert.Equal(s.Landing.WaitSeconds(t.KeptRevs - 4) > 0.0, s.LeavesOutDroppedStage(1, k));
                }
            }
        }

        // catches: a mother ship whose recorded pieces differ by a few metres (8 m round Duna) forbidding every wait on
        // a slow body, because they were compared over the longest wait looked for and not the longest one needed; and
        // a wait from a tilted orbit longer than the mother ship goes on beside it.
        [Theory]
        [InlineData(0.0, 8.0, 1.0)]
        [InlineData(60.0, 1.0, 1.0)]
        [InlineData(60.0, 8.0, 0.5)]
        public void OnASlowBody_AMotherShipOnAlmostOneOrbit_LeavesTheWait(double tilt, double metres, double ofTheWait)
        {
            const double slowDay = 1210000.0;
            Recording left = Left("left", false, Orbit(UndockUT, LastEnd + 200.0, 705000.0),
                Orbit(LastEnd + 200.0, End, 705000.0 + metres));
            var committed = new List<Recording> { Ship(tilt), left };
            ConstraintExtraction x = Extraction();
            LandingWait alone = Keep(new List<Recording> { Ship(tilt) }, Run(), x, day: slowDay)?.Landing?.Wait;
            LandingWait beside = Keep(committed, Run(), x, day: slowDay)?.Landing?.Wait;
            Assert.NotNull(alone);
            Assert.NotNull(beside);
            double needed = alone.LongestNeeded();
            output.WriteLine(FormattableString.Invariant(
                $"needed {needed:F0} s of {alone.LongestSeconds:F0}, beside {beside.LongestSeconds:F0} s"));
            Assert.True(needed < 0.5 * alone.LongestSeconds);
            Assert.InRange(beside.LongestSeconds / needed, ofTheWait == 1.0 ? 0.999 : 0.0, ofTheWait * 1.001);
        }

        // catches: a base on the ground read as a ship the wait would leave behind, or drawn turned round the
        // planet by the laps and the wait while the ship comes down on its place.
        [Fact]
        public void ABaseOnTheGround_DoesNotForbidTheWait_AndStandsWhereItStood()
        {
            var basis = new Recording
            {
                RecordingId = "base", VesselName = "base", VesselPersistentId = 9u, ExplicitStartUT = 0.0,
                ExplicitEndUT = End, TerminalStateValue = TerminalState.Landed,
            };
            basis.TrackSections.Add(Section(SegmentEnvironment.SurfaceStationary, 0.0, End));
            ConstraintExtraction x = Extraction();
            PhasingKnobInput kept = Keep(new List<Recording> { Ship(), basis }, Run(), x);
            Assert.NotNull(kept?.Landing?.Wait);
            MissionRelaunchSchedule s = Schedule(x, kept);
            GhostPlaybackLogic.LoopUnitSet units = Set(s, 2, s.FirstLaunchUT);
            Assert.True(units.TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit));
            double worstShip = 0.0;
            for (long k = 0; k < 8; k++)
                for (double back = 0.0; back < 6000.0; back += 200.0)
                {
                    double live = LiveAtEnd(s, k, s.Landing.Wait.HoldUT) - back;
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(unit, live, out double loopUT, out _));
                    Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(1, live, loopUT, units));
                    worstShip = Math.Max(worstShip, Math.Abs(
                        GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(0, live, loopUT, units)));
                }
            Assert.True(worstShip > 100.0);
        }

        // catches: the map line of a ship that plays on ending early by the wait.
        [Fact]
        public void MapWindow_OfAShipThatPlaysOn_EndsLaterByTheWait()
        {
            var timing = new LaunchTimingEntry
            {
                Inserts = new List<LoopInsert> { new LoopInsert { AtUT = 100.0, Seconds = 30.0, LapSeconds = 50.0, Holds = true } },
            };
            foreach (double loopUT in new[] { 90.0, 100.0, 110.0 })
            {
                double start = 80.0, end = 120.0;
                Assert.True(GhostPlaybackLogic.WidenBoundsByPlayOn(timing, 100.0, 80.0, 120.0, loopUT, ref start, ref end));
                Assert.Equal(80.0, start);
                Assert.Equal(150.0, end);
            }
            double s = 120.0, e = 160.0;
            Assert.True(GhostPlaybackLogic.WidenBoundsByPlayOn(timing, 100.0, 120.0, 160.0, 130.0, ref s, ref e));
            Assert.Equal(150.0, s);
            Assert.Equal(190.0, e);
            s = 40.0;
            e = 90.0;
            Assert.False(GhostPlaybackLogic.WidenBoundsByPlayOn(timing, 100.0, 40.0, 90.0, 60.0, ref s, ref e));
            Assert.Equal(90.0, e);
        }

        // ------------------------------------------------------------------ a route that already runs

        // catches: a route whose cursor counted a list with more launches standing still until the new list
        // gets there (2332 days), one that delivers a launch twice, and one that owes launches that never flew.
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        public void ARunningRoute_DeliversOnTheNextLaunchOfASparserList(int stops)
        {
            Recording straightDown = Ship();
            straightDown.OrbitSegments.RemoveAt(1);
            ConstraintExtraction x = Extraction();
            MissionRelaunchSchedule many = Schedule(x, Run()),
                few = Schedule(x, Keep(new List<Recording> { straightDown }, Run(), x));
            Set(many, 1, many.FirstLaunchUT).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit old);
            Set(few, 1, few.FirstLaunchUT).TryGetUnitForMember(0, out GhostPlaybackLogic.LoopUnit unit);
            double now = 200.0 * Day + 9000.0;
            Assert.True(RouteLoopClock.TryGetRouteLoopState(old, now, out _, out long was, out _));
            var route = new Route
            {
                Id = "r", BackingMissionTreeId = "t", RecordedDockUT = DockUT, LastObservedLoopCycleIndex = was,
                Status = RouteStatus.Active,
            };
            for (int i = 0; i < stops; i++)
                route.Stops.Add(new RouteStop { RecordedDockUT = DockUT + 100.0 * i, LastFiredCycleIndex = was });

            RouteOrchestrator.ReconcileCursorClock(route, unit, now);
            long at = route.LastObservedLoopCycleIndex;
            Assert.Equal(RouteLoopClock.DockCycleIndexAt(unit, DockUT, now), at);
            Assert.All(route.Stops, stop => Assert.Equal(at, stop.LastFiredCycleIndex));
            Assert.False(RouteOrchestrator.NextOwedWindow(route, unit, now, out _));
            Assert.Contains(logLines, l => l.Contains("[Route") && l.Contains("cursors were ahead of its launches")
                && l.Contains("lastObserved " + was + "->" + at));

            Assert.True(few.TryGetLaunchUT(at + 1, out double next));
            double docked = next + DockUT + 200.0;
            RouteOrchestrator.ReconcileCursorClock(route, unit, docked);
            Assert.True(RouteOrchestrator.NextOwedWindow(route, unit, docked, out OwedWindow window));
            Assert.Equal(at + 1, window.Cycle);
            // On the launch that is up the cursor stays, also before that launch docks.
            route.LastObservedLoopCycleIndex = at + 1;
            RouteOrchestrator.ReconcileCursorClock(route, unit, next + 10.0);
            Assert.Equal(at + 1, route.LastObservedLoopCycleIndex);
        }
    }
}
