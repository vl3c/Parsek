using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Display;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The recorded flights between a planet and its own moon, looped: every launch goes where the moon
    /// is, and every ground they touched stays where it was, in metres (<see cref="MoonTurn"/>,
    /// <see cref="MissionLoopUnitBuilder"/> TryTimeMoonTurn).
    /// </summary>
    [Collection("Sequential")]
    public class MoonTurnLoopTests : IDisposable
    {
        private const double Tau = 2.0 * Math.PI;
        private readonly MoonSystemBodies bodies = new MoonSystemBodies();
        private readonly List<string> lines = new List<string>();

        public MoonTurnLoopTests() => Reset();

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            OptimizerRepeatPassSweepTests.Reset();
            StationLaunchCommitment.ResetForTesting();
            StationLockMemo.ResetForTesting();
            StationLoopCancel.ResetForTesting();
            VesselNameStore.ResetForTesting();
            TrajectoryMath.FrameTransform.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
        }

        private sealed class Loop
        {
            public Mission Mission;
            public RecordingTree Tree;
            public List<Recording> Committed;
            public GhostPlaybackLogic.LoopUnit Unit;
            public GhostPlaybackLogic.LoopUnitSet Units;
            public MissionRelaunchSchedule Schedule => Unit.RelaunchSchedule;
            public MoonTurn Moon => Schedule?.LadderGrid as MoonTurn;
        }

        private Loop Load(string fixture, string treePrefix = null, Action<Mission> change = null)
        {
            Assert.True(OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture)) > 0);
            List<RecordingTree> trees = RecordingStore.CommittedTrees.ToList();
            var loop = new Loop
            {
                Tree = treePrefix == null ? trees[0] : trees.Single(t => t.Id.StartsWith(treePrefix, StringComparison.Ordinal)),
                Committed = RecordingStore.CommittedRecordings.ToList(),
            };
            loop.Mission = new Mission("m", loop.Tree.Id, fixture)
            {
                LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto,
            };
            change?.Invoke(loop.Mission);
            Rebuild(loop);
            return loop;
        }

        private void Rebuild(Loop loop)
        {
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            ParsekLog.VerboseOverrideForTesting = true;
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                loop.Mission, RecordingStore.CommittedTrees.ToList(), loop.Committed, 30.0, bodies,
                TransitedBodyRotationMode.Loose, false, out loop.Unit));
            GhostPlaybackLogic.LoopUnit unit = loop.Unit;
            loop.Units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [unit.OwnerIndex] = unit },
                unit.MemberIndices.ToDictionary(i => i, i => unit.OwnerIndex));
        }

        private static void OneAtATime(Mission mission)
        {
            mission.LoopTimeUnit = LoopTimeUnit.Sec;
            mission.LoopIntervalSeconds = 5.0e6;
        }

        private string Why() => string.Join("\n", lines.Where(l => l.Contains("MissionLoopUnit")));

        private static List<double> Launches(Loop loop, int count)
        {
            var launches = new List<double>();
            for (long cycle = 0; cycle < count; cycle++)
            {
                Assert.True(loop.Schedule.TryGetLadderLaunch(cycle, out LadderLaunch launch));
                launches.Add(launch.LaunchUT);
            }
            return launches;
        }

        // catches: a loop to the Mun still waiting for Kerbin and the Mun to stand as recorded in the
        // sky. It leaves on the first step there is time for, one flight after another.
        [Theory]
        [InlineData("mun-orbit-recorded", null)]
        [InlineData("mun-landing-recorded", null)]
        [InlineData("mun-landing-recorded-v4", null)]
        [InlineData("cs-career-mun1", "e0e9ddec")]
        public void ALoopToTheMun_LeavesOnEveryStepItHasTimeFor(string fixture, string tree)
        {
            Loop loop = Load(fixture, tree);
            Assert.True(loop.Moon != null, Why());
            Assert.False(loop.Schedule.IsStationLocked);
            Assert.Null(loop.Unit.StationApproach);
            double step = loop.Moon.PeriodSeconds, span = loop.Unit.SpanEndUT - loop.Unit.SpanStartUT;
            List<double> launches = Launches(loop, 200);
            Assert.InRange(launches[0], loop.Unit.SpanEndUT, loop.Unit.SpanEndUT + step + 1.0);
            Assert.Equal(launches[0], loop.Unit.PhaseAnchorUT);
            for (int i = 0; i < launches.Count; i++)
            {
                double steps = (launches[i] - loop.Unit.SpanStartUT) / step;
                Assert.Equal(Math.Round(steps), steps, 5);
                if (i > 0)
                    Assert.InRange(launches[i] - launches[i - 1], span, span + step + 1.0);
            }
            Assert.Contains(lines, l => l.Contains(" turns to Mun round Kerbin: ") && l.Contains("firstLaunch="));
        }

        private static Vector3d At(OrbitSegment seg, double mu, double ut)
        {
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(
                seg, mu, out BallisticExtrapolator.TwoBodyOrbit orbit));
            return orbit.GetPositionAtUT(ut);
        }

        private static Vector3d Turned(Vector3d v, double angle)
            => new Vector3d(v.x * Math.Cos(angle) - v.y * Math.Sin(angle), v.x * Math.Sin(angle) + v.y * Math.Cos(angle), v.z);

        // The whole drawn flight, launch by launch: every orbit of every ship is the recorded one turned
        // by the launch's one angle, every body-fixed sample turns with it, every ground that was touched
        // stays under the flight, and where a ship passes from one body to the other the moon is there.
        [Theory]
        [InlineData("mun-orbit-recorded", null, true)]
        [InlineData("mun-landing-recorded", null, true)]
        [InlineData("mun-landing-recorded-v4", null, true)]
        [InlineData("interbody-route-recorded", "400394de", true)]
        [InlineData("cs-career-mun2", "25f3f598", true)]
        [InlineData("laythe-orbit-recorded", null, false)]
        [InlineData("tylo-orbit-recorded", null, false)]
        [InlineData("jool-return-recorded", null, false)]
        public void EveryLaunch_IsTheRecordedFlightTurned_AndKeepsItsGround(string fixture, string tree, bool fromTheGround)
        {
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => bodies.RotationPeriod(b.bodyName);
            // Those that start in orbit fly several at once at Auto, and keep their windows then.
            Loop loop = Load(fixture, tree, fromTheGround ? (Action<Mission>)null : OneAtATime);
            MoonTurn moon = loop.Moon;
            Assert.True(moon != null, Why());
            Assert.True(MoonTrip.TryRead(
                loop.Unit.MemberIndices.ToDictionary(i => i, i => new GhostPlaybackLogic.LoopUnit.MemberWindow(
                    loop.Unit.MemberStartUT(i, loop.Unit.SpanStartUT), loop.Unit.MemberEndUT(i, loop.Unit.SpanEndUT))),
                loop.Committed, null, bodies, out MoonTrip trip, out string why), why);
            Assert.Equal(fromTheGround, trip.TouchesPlanet);
            StationLiveOrbit moonOrbit = bodies.ReadBodyOrbit(trip.MoonName);
            var cache = new LoopTurnBackBodiesCache();
            int orbits = 0, samples = 0, ground = 0, crossings = 0;
            foreach (double launch in Launches(loop, 12))
            {
                double offset = launch - loop.Unit.SpanStartUT, angle = moon.TurnRadians(offset);
                Assert.True(moon.TryReadPass(offset, out _, out double miss));
                Assert.InRange(miss, 0.0, moon.MissLimitMeters);
                foreach (int m in loop.Unit.MemberIndices)
                {
                    Recording rec = loop.Committed[m];
                    var drawn = new List<OrbitSegment>();
                    foreach (OrbitSegment seg in rec.OrbitSegments ?? new List<OrbitSegment>())
                    {
                        var body = (CelestialBody)System.Runtime.Serialization.FormatterServices
                            .GetUninitializedObject(typeof(CelestialBody));
                        body.bodyName = seg.bodyName;
                        LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            m, seg.startUT + offset, seg.startUT, loop.Committed, loop.Units, cache);
                        Assert.True(back.TurnsWithGround);
                        OrbitSegment turned = GhostPlaybackLogic.TurnMapTailSegment(rec, seg, offset, body, "test", back);
                        drawn.Add(turned);
                        double mu = bodies.GravParameter(seg.bodyName);
                        Vector3d recorded = At(seg, mu, seg.startUT), now = At(turned, mu, seg.startUT);
                        Assert.InRange((now - Turned(recorded, angle)).magnitude, 0.0, 1.0);
                        orbits++;
                        // The same place over the ground, metres on its surface.
                        if (seg.bodyName == trip.PlanetName ? trip.TouchesPlanet : trip.TouchesMoon)
                        {
                            double spin = Tau / bodies.RotationPeriod(seg.bodyName);
                            double shrink = bodies.Radius(seg.bodyName) / recorded.magnitude;
                            Vector3d then = Turned(recorded, -spin * seg.startUT), later = Turned(now, -spin * (seg.startUT + offset));
                            Assert.InRange((later - then).magnitude * shrink, 0.0, 1.0);
                            ground++;
                        }
                    }
                    for (int s = 1; s < drawn.Count; s++)
                    {
                        if (drawn[s].bodyName == drawn[s - 1].bodyName)
                            continue;
                        // From one body to the other: as close to each other as in the recording, but for
                        // what the moon is off its place.
                        double Gap(OrbitSegment from, OrbitSegment to, double later)
                        {
                            Vector3d a = At(from, bodies.GravParameter(from.bodyName), from.endUT);
                            Vector3d b = At(to, bodies.GravParameter(to.bodyName), from.endUT);
                            Vector3d moonAt = At(moonOrbit.Elements, moonOrbit.BodyGravParameter, from.endUT + later);
                            return (from.bodyName == trip.MoonName ? a + moonAt - b : b + moonAt - a).magnitude;
                        }
                        double was = Gap(rec.OrbitSegments[s - 1], rec.OrbitSegments[s], 0.0);
                        Assert.InRange(Gap(drawn[s - 1], drawn[s], offset) - was, -miss - 100.0, miss + 100.0);
                        crossings++;
                    }
                    foreach (TrajectoryPoint p in rec.Points)
                    {
                        BodyFixedTurn shift = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            m, p.ut + offset, p.ut, loop.Committed, loop.Units, cache).BodyFixedShiftFor(p.bodyName);
                        bool touched = p.bodyName == trip.PlanetName ? trip.TouchesPlanet : trip.TouchesMoon;
                        if (touched)
                            Assert.True(shift.IsNone, p.bodyName + " " + shift.Seconds);
                        double spin = Tau / bodies.RotationPeriod(p.bodyName);
                        double slip = Math.IEEERemainder(spin * (offset - shift.Seconds) - angle, Tau);
                        Assert.InRange(Math.Abs(slip) * (bodies.Radius(p.bodyName) + p.altitude), 0.0, 1.0);
                        samples++;
                    }
                }
            }
            Assert.True(orbits > 0 && samples > 0 && crossings > 0 && (ground > 0) == (trip.TouchesPlanet || trip.TouchesMoon), orbits + " " + samples + " " + ground + " " + crossings);
        }

        // catches: a flight that meets a station, a tilted moon, a trip to another planet or a hop between
        // two moons taken for one. They keep the windows they had.
        [Theory]
        [InlineData("interbody-route-recorded", "cannot be timed", "02382fcd")]
        [InlineData("minmus-orbit-recorded", "too tilted or stretched")]
        [InlineData("gilly-orbit-recorded", "only a whole lap")]
        [InlineData("bop-orbit-recorded", "only a whole lap")]
        [InlineData("pol-orbit-recorded", "only a whole lap")]
        [InlineData("ike-orbit-recorded", "only a whole lap")]
        [InlineData("mun-minmus-recorded", "not between two bodies")]
        [InlineData("duna-ike-recorded", "")]
        public void EveryOtherFlight_KeepsItsWindows(string fixture, string why, string tree = null)
        {
            Loop loop = Load(fixture, tree, OneAtATime);
            Assert.Null(loop.Moon);
            Assert.Contains(lines, l => l.Contains(" is not turned to a moon: ") && l.Contains(why));
        }

        // catches: a loop that flew several ships at once cut down to one at a time. A flight from orbit to
        // a moon has a window every lap of the moon, and at Auto one ship leaves in each.
        [Theory]
        [InlineData("laythe-orbit-recorded")]
        [InlineData("tylo-orbit-recorded")]
        public void ALoopThatFliesSeveralAtOnce_KeepsDoingSo(string fixture)
        {
            Loop loop = Load(fixture);
            Assert.Null(loop.Moon);
            Assert.True(GhostPlaybackLogic.OverlapsItself(loop.Unit));
            Assert.Contains(lines, l => l.Contains("several of its flights are under way at once"));
        }

        // The loop was running when its flights began to turn: whenever the save is first loaded, the run
        // under way is drawn to its end on the clock it was started with, then the next step is flown.
        [Theory]
        [InlineData("mun-orbit-recorded", null)]
        [InlineData("mun-landing-recorded", null)]
        [InlineData("cs-career-mun1", "e0e9ddec")]
        public void ARunUnderWay_IsFinishedAsStarted_ThenEveryStepIsFlown(string fixture, string tree)
        {
            Loop loop = Load(fixture, tree, m => m.LoopAnchorUT = 1.0);
            Assert.True(MissionLoopUnitBuilder.TryBuildEarlierLoopUnitForTesting(
                loop.Mission, RecordingStore.CommittedTrees.ToList(), loop.Committed, 30.0, bodies,
                TransitedBodyRotationMode.Loose, false, out GhostPlaybackLogic.LoopUnit old));
            Assert.Null(old.RelaunchSchedule?.LadderGrid);
            double span = old.SpanEndUT - old.SpanStartUT, step = loop.Moon.PeriodSeconds;
            double first = GhostPlaybackLogic.NextLoopLaunchUT(old, old.SpanEndUT);
            double second = GhostPlaybackLogic.NextLoopLaunchUT(old, first + 1.0);
            Assert.True(first > old.SpanEndUT + 1.0 && second > first + span, first + " " + second);
            foreach (double load in new[]
            {
                0.5 * (old.SpanEndUT + first), first - 10.0, first + 10.0, first + 0.5 * span, first + span - 10.0,
                first + span + 10.0, 0.5 * (first + span + second), second + 0.3 * span,
            })
            {
                loop.Mission.LoopTrueWindowsFromUT = load;
                Rebuild(loop);
                Assert.NotNull(loop.Unit.EarlierRun);
                Assert.True(loop.Moon != null, Why());
                bool underWay = GhostPlaybackLogic.TryGetRunUnderWay(old, load, out _, out double end);
                double until = loop.Unit.EarlierRun.UntilUT;
                // Between two runs an announced launch still flies when it stands well before the next step.
                double announced = GhostPlaybackLogic.NextLoopLaunchUT(old, load);
                bool fliesAnnounced = !underWay && until > load;
                if (fliesAnnounced)
                {
                    Assert.InRange(announced, load, load + step);
                    Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(old, announced + 1.0, out _, out end));
                }
                Assert.Equal(underWay || fliesAnnounced ? end : load, until, 2);
                for (int i = 0; underWay && i < 10; i++)
                {
                    double ut = load + (until - load - 0.01) * i / 10.0;
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(old, ut, out double was, out _));
                    Assert.True(loop.Units.LiveAt(ut).TryGetUnitForMember(old.OwnerIndex, out GhostPlaybackLogic.LoopUnit live));
                    Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(live, ut, out double now, out _));
                    Assert.Equal(was, now);
                    Assert.Null(live.RelaunchSchedule?.PathTurn);
                }
                double next = GhostPlaybackLogic.NextLoopLaunchUT(loop.Unit, until);
                double steps = (next - old.SpanStartUT) / step;
                Assert.Equal(Math.Round(steps), steps, 5);
                Assert.InRange(next, until, Math.Max(until, loop.Unit.EarlierRun.LaunchesFromUT) + step + 1.0);
                Assert.Equal(fliesAnnounced ? announced : next, GhostPlaybackLogic.NextLoopLaunchUT(loop.Unit, load), 3);
            }
        }

        // Without a source of the moons' orbits everything stays as it was.
        [Fact]
        public void WithoutTheMoonsOrbits_ItKeepsItsWindows()
        {
            bodies.KnowsMoonOrbits = false;
            Loop loop = Load("mun-orbit-recorded");
            Assert.Null(loop.Moon);
            Assert.False(loop.Schedule != null && loop.Schedule.IsStationLadder);
        }

        // A player's own interval thins the launches out, and a loop started later counts from there.
        [Fact]
        public void TheAskedIntervalAndTheAnchor_AreKept()
        {
            Loop loop = Load("mun-orbit-recorded", null, m =>
            {
                m.LoopTimeUnit = LoopTimeUnit.Sec;
                m.LoopIntervalSeconds = 400000.0;
                m.LoopAnchorUT = 5.0e6;
            });
            List<double> launches = Launches(loop, 40);
            Assert.InRange(launches[0], 5.0e6, 5.0e6 + loop.Moon.PeriodSeconds + 1.0);
            for (int i = 1; i < launches.Count; i++)
                Assert.InRange(launches[i] - launches[i - 1], 400000.0, 400000.0 + loop.Moon.PeriodSeconds + 1.0);
            // The same after a load: a fresh build at any time names the same launches.
            Rebuild(loop);
            Assert.Equal(launches, Launches(loop, 40));
        }

        // ---- supply routes: the same launches, counted from the route's own chain ----

        // A route that carries cargo from the pad to a base on the Mun, over the recorded landing.
        private Route MunBaseRoute(Loop loop)
        {
            double landedUT = loop.Committed.Where(r => r.TreeId == loop.Tree.Id && !r.IsDebris).Max(r => r.EndUT) - 1.0;
            return new Route
            {
                Id = "11112222-3333-4444-5555-666677778888", Name = "Mun base", IsKscOrigin = true,
                BackingMissionTreeId = loop.Tree.Id, RecordedDockUT = landedUT,
                DispatchInterval = 1.0, TransitDuration = loop.Unit.SpanEndUT - loop.Unit.SpanStartUT,
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { IsSurface = true, BodyName = "Mun", VesselPersistentId = 77u },
                        RecordedDockUT = landedUT,
                    },
                },
            };
        }

        private void BuildRoute(Loop loop, Route route, double nowUT)
        {
            loop.Mission = RouteBackingMission.BuildMission(route, nowUT);
            Rebuild(loop);
        }

        private static LadderLaunch LaunchOf(Loop loop, long cycle)
        {
            Assert.True(loop.Schedule.TryGetLadderLaunch(cycle, out LadderLaunch launch));
            return launch;
        }

        // catches: a route told apart from a loop. The same flight, asked for as often, leaves at the
        // same times, and its cargo is dated by the launch it flies on.
        [Fact]
        public void ARouteToABaseOnTheMun_LeavesWhenTheLoopDoes()
        {
            Loop loop = Load("mun-landing-recorded");
            List<double> asLoop = Launches(loop, 60);
            Route route = MunBaseRoute(loop);
            BuildRoute(loop, route, loop.Unit.SpanEndUT);
            Assert.True(loop.Moon != null, Why());
            Assert.Equal(asLoop, Launches(loop, 60));
            Assert.True(RouteLoopClock.TryComputeLadderDockInstant(loop.Unit, route.RecordedDockUT, 7, out double dock));
            Assert.Equal(asLoop[7] + route.RecordedDockUT - loop.Unit.SpanStartUT, dock, 3);
        }

        // catches: runs counted again or skipped when the unit is built anew. The route keeps the launch
        // of the run under way and counts on from it, a save and a load in between.
        [Fact]
        public void ARoute_KeepsItsRunAndItsCount_OverARebuild()
        {
            Loop loop = Load("mun-landing-recorded");
            Route route = MunBaseRoute(loop);
            BuildRoute(loop, route, loop.Unit.SpanEndUT);
            LadderLaunch third = LaunchOf(loop, 3), fourth = LaunchOf(loop, 4);
            double now = third.LaunchUT + 5000.0;
            route.LastObservedLoopCycleIndex = 2;
            route.Stops[0].LastFiredCycleIndex = 2;
            RouteOrchestrator.ReconcileCursorClock(route, loop.Unit, now);
            Assert.True(route.HasLadderBase);
            Assert.Equal(3, route.LadderBaseCycle);
            StationLaunchCommitment.ResetForTesting();
            BuildRoute(loop, route, now);
            Assert.Equal(3, loop.Schedule.LadderFirstCycle);
            Assert.Equal(third.LaunchUT, LaunchOf(loop, 3).LaunchUT);
            Assert.Equal(fourth.LaunchUT, LaunchOf(loop, 4).LaunchUT);
        }

        // Docked time on the ground is left out before the flight and after its last meeting with the
        // moon; the launches stay on their steps and the flight on its ground.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void DockedTimeLeftOut_MovesNothingTheFlightHasToMeet(bool before)
        {
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => bodies.RotationPeriod(b.bodyName);
            const double left = 1.0;
            Loop loop = Load("mun-landing-recorded");
            double start = loop.Unit.SpanStartUT, end = loop.Unit.SpanEndUT, step = loop.Moon.PeriodSeconds;
            var cut = new GhostPlaybackLogic.LoopCut { StartUT = before ? start + 0.5 : end - 3.0, LengthSeconds = left };
            loop.Mission.Id = "cut-backing";
            loop.Mission.IsRouteOwned = true;
            loop.Mission.DockedStayCuts = new[] { cut };
            loop.Mission.DockedStayLeadCuts = before ? 1 : 0;
            Rebuild(loop);
            Assert.True(loop.Moon != null, Why());
            Assert.True(loop.Schedule.CarriesStayCuts);
            Assert.False(loop.Schedule.RefusesStayCuts);
            for (long cycle = 0; cycle < 20; cycle++)
            {
                LadderLaunch launch = LaunchOf(loop, cycle);
                double steps = (launch.LaunchUT - start - (before ? left : 0.0)) / step;
                Assert.Equal(Math.Round(steps), steps, 5);
                double live = launch.LaunchUT + 9000.0;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(loop.Unit, live, out double loopUT, out long at));
                Assert.Equal(cycle, at);
                Assert.Equal(start + 9000.0 + (before ? left : 0.0), loopUT, 4);
                Assert.Equal(Math.Round(steps) * step, live - loopUT, 3);
                Assert.Equal(0.0, GhostPlaybackLogic.ComputeUnitMemberBodyFixedShiftSeconds(
                    loop.Unit.OwnerIndex, live, loopUT, loop.Units));
                double endOfRun = launch.LaunchUT + end - start - left - 0.5;
                Assert.True(GhostPlaybackLogic.TryComputeUnitLoopUT(loop.Unit, endOfRun, out loopUT, out _));
                Assert.Equal(end - 0.5, loopUT, 4);
            }
        }

        // A loop left running for centuries still flies, and is still found quickly.
        [Fact]
        public void ALoopOfManyYears_StillLeaves()
        {
            Loop loop = Load("mun-landing-recorded");
            double late = loop.Unit.SpanEndUT + 100000 * loop.Moon.PeriodSeconds;
            Assert.True(loop.Schedule.TryResolveActiveLaunch(late, out double launchUT, out long cycle));
            Assert.InRange(launchUT, late - 2.0 * loop.Moon.PeriodSeconds, late);
            Assert.True(cycle > StationLadder.MaxLaunchesFromBase);
        }

        // catches: the turned stay ellipse sampled anew every frame, because its turn comes from the live clock
        // and moves in its last bits.
        [Fact]
        public void TheTurnedStayEllipse_KeepsItsKeyFromFrameToFrame()
        {
            var body = (CelestialBody)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(CelestialBody));
            body.bodyName = "Kerbin";
            var orbit = new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 700000.0, inclination = 1.0, longitudeOfAscendingNode = 100.0 };
            var back = new LoopTurnBackBodies(new HashSet<string> { "Kerbin", "Mun" }, null, null) { PathTurn = LoopPathTurn.WithGround };
            // A flight that begins below 2^17 s and passes it, two launches later: its time and the clock's round unlike.
            const double start = 120000.137, launch = start + 2.0 * 25503.76;
            var unit = new GhostPlaybackLogic.LoopUnit(0, new[] { 0 }, start, start + 23223.0, 25503.76, launch);
            var units = new GhostPlaybackLogic.LoopUnitSet(
                new Dictionary<int, GhostPlaybackLogic.LoopUnit> { [0] = unit }, new Dictionary<int, int> { [0] = 0 });
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => bodies.RotationPeriod(b.bodyName);
            var keys = new HashSet<long>();
            var nodes = new HashSet<double>();
            for (int frame = 0; frame < 500; frame++)
            {
                double now = launch + 12000.0 + 0.02 * frame;
                double head = GhostPlaybackLogic.ResolveTrackingStationSampleFrame(
                    0, start, start + 23223.0, now, units, out bool hidden, out _, out _, out _);
                Assert.False(hidden);
                OrbitSegment drawn = GhostPlaybackLogic.TurnMapTailSegment(
                    new Recording { RecordingId = "r" }, orbit, now - head, body, "stay-ellipse", new LoopTurnBack(now - head, back));
                nodes.Add(drawn.longitudeOfAscendingNode);
                keys.Add(GhostTrajectoryPolylineRenderer.StayElementsHash(drawn));
            }
            Assert.True(nodes.Count > 1, "the clock's last bits do not move: the test shows nothing");
            Assert.DoesNotContain(orbit.longitudeOfAscendingNode, nodes);
            Assert.Single(keys);
            orbit.longitudeOfAscendingNode += 1.0;
            Assert.DoesNotContain(GhostTrajectoryPolylineRenderer.StayElementsHash(orbit), keys);
        }

        // catches: the ellipse the map draws for a stay flown on recorded samples left where it was recorded,
        // beside the ghost of a flight that is turned.
        [Theory]
        [InlineData("mun-landing-recorded", null)]
        [InlineData("mun-landing-recorded-v4", null)]
        [InlineData("mun-orbit-recorded", null)]
        [InlineData("cs-career-mun1", "e0e9ddec")]
        [InlineData("cs-career-mun2", "25f3f598")]
        [InlineData("interbody-route-recorded", "400394de")]
        public void TheMapsStayEllipse_PassesThroughTheGhost(string fixture, string tree)
        {
            TrajectoryMath.FrameTransform.RotationPeriodForTesting = b => bodies.RotationPeriod(b.bodyName);
            Loop loop = Load(fixture, tree);
            Assert.True(loop.Moon != null, Why());
            RecordingSectionMap map = RecordingSections.BuildForTree(
                new MissionProfileRequest { Tree = loop.Tree, BodyFacts = RecordingOptimizer.StockBodyFacts });
            Func<string, double> init = b => b == "Kerbin" ? 90.0 : 230.0;
            var cache = new LoopTurnBackBodiesCache();
            double offset = Launches(loop, 1)[0] - loop.Unit.SpanStartUT;
            var hidden = new GhostTrajectoryPolylineRenderer.StayStockRead
            {
                Pid = 77u, StockLineShows = false,
                StaySma = double.NaN, StayEcc = double.NaN, LiveSma = double.NaN, LiveEcc = double.NaN,
            };
            int stays = 0;
            foreach (int m in loop.Unit.MemberIndices)
            {
                Recording rec = loop.Committed[m];
                RecordingSectionLine line = map.ForRecording(rec.RecordingId)?.Line;
                MapLineGroup[] groups = line == null ? null : MapLineGroups.Build(line, RecordingOptimizer.StockBodyFacts, out _);
                foreach (MapLineGroup g in groups ?? new MapLineGroup[0])
                {
                    double recorded = 0.0, inTheLoop = 0.0;
                    foreach (TrajectoryPoint p in rec.Points)
                    {
                        if (p.ut < g.StartUT || p.ut >= g.EndUT || p.bodyName != g.Body
                            || rec.OrbitSegments.Any(s => p.ut >= s.startUT && p.ut < s.endUT))
                            continue;
                        GhostTrajectoryPolylineRenderer.StayEllipsePlan plan = GhostTrajectoryPolylineRenderer.DecideStayEllipse(
                            g, rec.OrbitSegments, p.ut, hidden, RecordingOptimizer.StockBodyFacts, init);
                        if (!plan.Draw)
                            continue;
                        var body = (CelestialBody)System.Runtime.Serialization.FormatterServices
                            .GetUninitializedObject(typeof(CelestialBody));
                        body.bodyName = p.bodyName;
                        LoopTurnBack back = GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                            m, p.ut + offset, p.ut, loop.Committed, loop.Units, cache);
                        double period = bodies.RotationPeriod(p.bodyName), mu = bodies.GravParameter(p.bodyName);
                        Vector3d Ghost(double ut) => TrajectoryMath.BoundaryFrame.BodyFixedCartesian(
                            p.latitude, p.longitude + init(p.bodyName) + 360.0 * ut / period, p.altitude, bodies.Radius(p.bodyName));
                        recorded = Math.Max(recorded, Miss(plan.StayOrbit, mu, Ghost(p.ut)));
                        inTheLoop = Math.Max(inTheLoop, Miss(
                            GhostPlaybackLogic.TurnMapTailSegment(rec, plan.StayOrbit, offset, body, "test", back), mu,
                            Ghost(p.ut + offset - back.BodyFixedShiftFor(p.bodyName).Seconds)));
                        stays++;
                    }
                    Assert.True(inTheLoop <= recorded + 500.0,
                        $"{rec.VesselName} at {g.Body}: {inTheLoop} m beside its ellipse, {recorded} m as recorded");
                }
            }
            Assert.True(stays > 0);
            // The drawing takes the ellipse through the same turn.
            string source = SourceTextCache.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.cs"));
            Assert.Contains("TurnStayOrbit(scene, stayRead.MemberId ?? rec.RecordingId, stayPlan)", source);
            Assert.Contains("body, \"stay-ellipse\", turnBack)", source);
        }

        private static double Miss(OrbitSegment seg, double mu, Vector3d at)
        {
            double period = Tau * Math.Sqrt(seg.semiMajorAxis * seg.semiMajorAxis * seg.semiMajorAxis / mu), best = double.MaxValue;
            for (int i = 0; i < 1440; i++)
                best = Math.Min(best, (At(seg, mu, seg.epoch + period * i / 1440) - at).magnitude);
            return best;
        }
    }
}
