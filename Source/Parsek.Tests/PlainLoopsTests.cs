using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Which loops are the flown flight again, moved in time and nothing else (multiplayer R7-12): over the committed
    /// flights, through the real builder, and each reason for which one is not.
    /// </summary>
    [Collection("Sequential")]
    public class PlainLoopsTests : IDisposable
    {
        private readonly LoopWorld world;

        public PlainLoopsTests()
        {
            Reset();
            RecordingStore.SuppressLogging = MissionLoopUnitBuilder.SuppressLogging = MissionPeriodicity.SuppressLogging = true;
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            Reset();
            RecordingStore.SuppressLogging = MissionLoopUnitBuilder.SuppressLogging = MissionPeriodicity.SuppressLogging = false;
        }

        private static void Reset()
        {
            OptimizerRepeatPassSweepTests.Reset();
            MissionStore.ResetForTesting();
            PlannedLoops.Clear();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ the committed flights

        private RecordingTree tree;
        private List<Recording> rows;

        private Mission Fly(string fixture, string name, double everyHours = 0)
        {
            Reset();
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture));
            rows = RecordingStore.CommittedRecordings.ToList();
            CommittedListOptimizer.PopulateLoopSyncParentIndices(rows);
            tree = RecordingStore.CommittedTrees.First(t => t.TreeName == name);
            return new Mission("m", tree.Id, name)
            {
                LoopPlayback = true, LoopTimeUnit = everyHours > 0 ? LoopTimeUnit.Hour : LoopTimeUnit.Auto, LoopIntervalSeconds = everyHours * 3600,
            };
        }

        private GhostPlaybackLogic.LoopUnitSet Plan(Mission mission)
        {
            return MissionLoopUnitBuilder.Build(new[] { mission }, RecordingStore.CommittedTrees.ToList(), rows, 10.0, world.Bodies);
        }

        private string Read(Mission mission, out PlainLoop loop, IBodyInfo bodies = null)
        {
            string why;
            Assert.True(PlainLoops.TryRead(mission, tree, Plan(mission).UnitsByOwner.Values.Single(), rows, bodies ?? world.Bodies,
                rows.Max(r => r.EndUT) + 1, DrawnOn, out loop, out why) == (why == null));
            return why;
        }

        private static Recording DrawnOn(Recording rec, double untilUT, Recording next)
        {
            return LoopTails.Of(rec, untilUT, next, out _);
        }

        [Theory]
        [InlineData("cs-career-orbit", "CS Orbiter", 0, 6, 1)] // round Kerbin and home
        [InlineData("kerbin-splashdown-recorded", "Kerbal X", 0, 7, 1)]
        [InlineData("refly-a-recorded", "Kerbal X With Probe", 0, 10, 1)]
        [InlineData("air-circuit-recorded", "Mallard", 2, 2, 0)] // never in orbit: any step longer than the flight
        public void ALoopRoundOnePlanet_IsTheFlightAgain(string fixture, string name, double everyHours, int ships, int turns)
        {
            PlainLoop loop;
            Assert.Null(Read(Fly(fixture, name, everyHours), out loop));
            Assert.Equal(ships, loop.Ships.Count);
            double day = world.Bodies.RotationPeriod("Kerbin");
            Assert.Equal(turns > 0 ? turns * day : everyHours * 3600, loop.EverySeconds, 6);
            if (turns > 0)
                Assert.Equal(0, Math.IEEERemainder(loop.FirstUT - loop.StartUT, day), 6);
            Assert.All(loop.Ships, s => Assert.True(s.StartUT >= loop.StartUT && s.EndUT > s.StartUT && s.DrawnUntilUT >= s.EndUT
                && s.DrawnUntilUT <= loop.StartUT + loop.EverySeconds && tree.Recordings.ContainsKey(s.RecordingId)));
        }

        [Fact]
        public void AShipLeftInOrbit_IsDrawnOn_UntilTheLoopTakesItAway()
        {
            PlainLoop loop;
            Read(Fly("refly-a-recorded", "Kerbal X With Probe"), out loop);
            PlainLoopShip left = loop.Ships.Single(s => tree.Recordings[s.RecordingId].TerminalStateValue == TerminalState.Orbiting);
            Assert.True(left.DrawnUntilUT > left.EndUT + 300);
            Assert.Equal(tree.Recordings[left.RecordingId].EndUT, left.EndUT);
            Assert.All(loop.Ships.Where(s => s.RecordingId != left.RecordingId), s => Assert.Equal(s.EndUT, s.DrawnUntilUT));

            // Its last orbit is not the one it is drawn on: nobody else could tell where it is.
            tree.Recordings[left.RecordingId].TerminalOrbitSemiMajorAxis += 5000;
            var mission = new Mission("m", tree.Id, "x") { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto };
            Assert.Equal(PlainLoops.TailPrefix + left.RecordingId, Read(mission, out loop));
        }

        [Fact]
        public void TheDroppedStages_FlyWithEachLaunch()
        {
            PlainLoop loop;
            Read(Fly("cs-career-orbit", "CS Orbiter"), out loop);
            string[] stages = tree.Recordings.Values.Where(r => r.IsDebris).Select(r => r.RecordingId).OrderBy(id => id, StringComparer.Ordinal).ToArray();
            Assert.Equal(3, stages.Length);
            Assert.Equal(stages, loop.Ships.Select(s => s.RecordingId).Where(id => tree.Recordings[id].IsDebris).ToArray());
        }

        /// <summary>
        /// Two games draw the loop, each by its own code: the owner's by the unit's clock, a friend's by the row alone.
        /// The same ships are there at every date, and at the same moment of their flight to a tenth of a millisecond,
        /// over the ground of the same whole turns: under a metre apart on the fastest orbit round Kerbin.
        /// </summary>
        [Theory]
        [InlineData("cs-career-orbit", "CS Orbiter", 0)]
        [InlineData("kerbin-splashdown-recorded", "Kerbal X", 0)]
        [InlineData("refly-a-recorded", "Kerbal X With Probe", 0)]
        [InlineData("air-circuit-recorded", "Mallard", 2)]
        public void AFriendsGame_DrawsEachShip_WhereTheOwnGameDoes(string fixture, string name, double everyHours)
        {
            Mission mission = Fly(fixture, name, everyHours);
            GhostPlaybackLogic.LoopUnit unit = Plan(mission).UnitsByOwner.Values.Single();
            PlainLoop loop;
            Assert.Null(Read(mission, out loop));
            var row = new StandingLoop { TreeId = loop.TreeId, FirstUT = loop.FirstUT, EverySeconds = loop.EverySeconds, StartUT = loop.StartUT, FromUT = loop.FirstUT };
            var drawn = new Dictionary<string, RivalLoopShip>();
            foreach (PlainLoopShip ship in loop.Ships)
            {
                Recording rec = tree.Recordings[ship.RecordingId];
                var friend = new RivalLoopShip(new RivalFlight(new RivalFlightHeader { PlayerId = "p", RecordingId = rec.RecordingId, StartUT = rec.StartUT, EndUT = rec.EndUT, Playable = true }));
                friend.Add(row, new StandingLoopShip { RecordingId = rec.RecordingId, StartUT = ship.StartUT, EndUT = ship.EndUT, DrawnUntilUT = ship.DrawnUntilUT }, ship.DrawnUntilUT);
                drawn[ship.RecordingId] = friend;
            }
            double day = world.Bodies.RotationPeriod("Kerbin");
            int there = 0;
            foreach (int launch in new[] { 0, 1, 2, 1000 })
                for (double into = 0.5; into < loop.EverySeconds; into += loop.EverySeconds / 2003)
                {
                    double ut = loop.FirstUT + launch * loop.EverySeconds + into;
                    foreach (int index in unit.MemberIndices)
                    {
                        double at;
                        long cycle;
                        double from = unit.MemberStartUT(index, rows[index].StartUT), until = unit.MemberEndUT(index, rows[index].EndUT);
                        GhostPlaybackLogic.UnitMemberRenderDecision decision = GhostPlaybackLogic.DecideUnitMemberRenderAt(unit, ut, from, until, out at, out cycle, out _);
                        GhostPlaybackLogic.TryExtendRenderIntoFall(unit, index, ut, from, until, cycle, ref decision, ref at);
                        bool own = decision == GhostPlaybackLogic.UnitMemberRenderDecision.Render;
                        RivalLaunch flight = drawn[rows[index].RecordingId].At(ut);
                        Assert.Equal(own, flight.StartUT <= ut && ut <= flight.EndUT);
                        if (!own)
                            continue;
                        there++;
                        Assert.Equal(at, ut - flight.Move.Seconds, 4);
                        if (everyHours == 0)
                            Assert.Equal(0, Math.IEEERemainder(flight.Move.Seconds, day) / day * 2 * Math.PI * 600000, 1);
                    }
                }
            Assert.True(there > 100, "drawn " + there + " times");
        }

        [Theory]
        [InlineData("bdock-relative-recorded", "station", 1)]
        [InlineData("mun-orbit-recorded", "launches-not-even", 0)]
        [InlineData("duna-one-recorded", "launches-not-even", 0)]
        [InlineData("depot-route-recorded", "end-unclear:ed43b6fbd97b438895d9cfbaf3bf1c9b", 0)]
        public void EveryOtherLoop_IsLeftOut_WithItsReason(string fixture, string reason, int treeAt)
        {
            Mission mission = Fly(fixture, NameAt(fixture, treeAt));
            tree = RecordingStore.CommittedTrees[treeAt];
            PlainLoop loop;
            Assert.Equal(reason, Read(new Mission("m", tree.Id, "x") { LoopPlayback = true, LoopTimeUnit = mission.LoopTimeUnit }, out loop));
            Assert.Null(loop);
        }

        /// <summary>A loop near one planet sends its next ship when the last is home, unless the player set a shorter interval.</summary>
        [Fact]
        public void ALoopWithAShorterIntervalThanItsFlight_IsLeftOut()
        {
            PlainLoop loop;
            Assert.Null(Read(Fly("air-circuit-recorded", "Mallard"), out loop));
            double lasts = loop.Ships.Max(s => s.DrawnUntilUT) - loop.StartUT;
            Assert.True(loop.EverySeconds >= lasts, loop.EverySeconds + " s for a flight of " + lasts + " s");
            Assert.Equal(PlainLoops.Overlaps, Read(Fly("air-circuit-recorded", "Mallard", 0.5 * lasts / 3600), out loop));
            Assert.Null(loop);
        }

        /// <summary>The ships of the flight itself are drawn as recorded, and are no station the loop flies to.</summary>
        [Fact]
        public void AVesselDrawnAsRecorded_IsAStation_UnlessItCameWithTheFlight()
        {
            Mission mission = Fly("cs-career-orbit", "CS Orbiter");
            GhostPlaybackLogic.LoopUnit unit = Plan(mission).UnitsByOwner.Values.Single();
            Assert.NotEmpty(unit.StationsAsRecorded);
            Assert.All(unit.StationsAsRecorded, pid => Assert.Contains(pid, unit.OwnShips.Pids()));
            PlainLoop loop;
            string why;
            Assert.True(PlainLoops.TryRead(mission, tree, unit, rows, world.Bodies, 1e6, DrawnOn, out loop, out why), why);
            GhostPlaybackLogic.LoopUnit toAStation = unit.WithVesselsAsRecorded(unit.StationsAsRecorded.Concat(new[] { 4242u }).ToArray(), unit.OwnShips);
            Assert.False(PlainLoops.TryRead(mission, tree, toAStation, rows, world.Bodies, 1e6, DrawnOn, out loop, out why));
            Assert.Equal(PlainLoops.FliesToAStation, why);
        }

        private static string NameAt(string fixture, int treeAt)
        {
            return FixtureCorpus.ScenarioNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture)).GetNodes("RECORDING_TREE")[treeAt].GetValue("treeName");
        }

        [Fact]
        public void WhatOneRecordingSays_LeavesTheLoopOut()
        {
            PlainLoop loop;
            Mission mission = Fly("cs-career-orbit", "CS Orbiter");
            mission.WaitsForLaunch = true;
            Assert.Equal(PlainLoops.Waits, Read(mission, out loop));

            mission = Fly("cs-career-orbit", "CS Orbiter");
            LoopWorldBody[] other = LoopWorld.StockTable();
            other.Single(b => b.Name == "Kerbin").RotationPeriod = 20000;
            using (LoopWorld turned = LoopWorld.From(other))
                Assert.Equal(PlainLoops.NotWholeTurns, Read(mission, out loop, turned.Bodies));

            Recording last = rows.Single(r => r.TreeId == tree.Id && r.TerminalStateValue == TerminalState.Recovered);
            TrajectoryPoint point = last.Points[last.Points.Count - 1];
            string home = point.bodyName;
            point.bodyName = "Mun";
            last.Points[last.Points.Count - 1] = point;
            GhostPlaybackLogic.LoopUnit unit = Plan(Fly("cs-career-orbit", "CS Orbiter")).UnitsByOwner.Values.Single();
            last = rows.Single(r => r.RecordingId == last.RecordingId);
            last.Points[last.Points.Count - 1] = point;
            string why;
            Assert.False(PlainLoops.TryRead(mission, tree, unit, rows, world.Bodies, 1e6, DrawnOn, out loop, out why));
            Assert.Equal(PlainLoops.OtherBody, why);
            point.bodyName = home;
            last.Points[last.Points.Count - 1] = point;
            Assert.True(PlainLoops.TryRead(mission, tree, unit, rows, world.Bodies, 1e6, DrawnOn, out loop, out why), why);
            last.TerminalStateValue = TerminalState.Docked;
            Assert.False(PlainLoops.TryRead(mission, tree, unit, rows, world.Bodies, 1e6, DrawnOn, out loop, out why));
            Assert.Equal(PlainLoops.Docks, why);
        }

        // ------------------------------------------------------------------ the running scene, and what is shared of it

        [Fact]
        public void TheScenesPlan_IsReadOnce_AndEachLoopIsLogged()
        {
            Fly("cs-career-mun1", "CS Orbiter");
            RecordingTree flyby = RecordingStore.CommittedTrees.First(t => t.TreeName == "CS Mun Flyby");
            MissionStore.EnsureDefaultsForTrees(RecordingStore.CommittedTrees);
            Mission mission = MissionStore.Missions.First(m => m.TreeId == tree.Id), toMun = MissionStore.Missions.First(m => m.TreeId == flyby.Id);
            mission.LoopPlayback = toMun.LoopPlayback = true;
            mission.LoopTimeUnit = toMun.LoopTimeUnit = LoopTimeUnit.Auto;
            PlaybackRows.Clear();
            var log = new List<string>();
            ParsekLog.TestSinkForTesting = log.Add;
            var source = new RaceExportSource(new OwnMirrorIndex(), PublicPayloadFixtures.GravParameterOf, ParsekRaceBoot.FlownTree, () => false) { DrawnOn = DrawnOn };

            // The editor plans nothing: nothing is known, which is not that nothing flies.
            Assert.Null(source.LoopsToken(null));

            var set = MissionLoopUnitBuilder.Build(new[] { mission, toMun }, RecordingStore.CommittedTrees.ToList(), rows, 10.0, world.Bodies);
            // Else it is told launch by launch (LaunchListTests).
            toMun.IncludedForeignDockLinkIds.Add("another");
            PlannedLoops.Note(set, world.Bodies, 50000);
            string token = source.LoopsToken(null);
            Assert.Contains(tree.Id, token);
            Assert.DoesNotContain(flyby.Id, token);
            for (int launch = 0; launch < 1000; launch++)
            {
                PlannedLoops.Note(set, world.Bodies, 50000 + launch * 21549.4);
                Assert.Equal(token, source.LoopsToken(null));
            }
            Assert.Single(log, l => l.Contains("[INFO][RaceExport] loop shared: tree=" + tree.Id));
            Assert.Single(log, l => l.Contains("[INFO][RaceExport] loop not shared: tree=" + flyby.Id + " reason=ship-of-another-mission"));
            // A rewind ends rows though the plan is the same.
            PlannedLoops.Note(set, world.Bodies, 60000);
            Assert.NotEqual(token, source.LoopsToken(null));

            mission.LoopPlayback = false;
            PlannedLoops.Note(MissionLoopUnitBuilder.Build(new[] { toMun }, RecordingStore.CommittedTrees.ToList(), rows, 10.0, world.Bodies), world.Bodies, 60001);
            Assert.DoesNotContain(tree.Id, source.LoopsToken(null));
            PlannedLoops.Clear();
            Assert.Null(source.LoopsToken(null));
        }
    }
}
