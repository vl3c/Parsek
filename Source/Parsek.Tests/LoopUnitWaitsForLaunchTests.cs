using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Parsek.MapRender;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    // A mission whose ship did not leave (Mission.WaitsForLaunch) keeps its loop unit built and is left
    // out of the set every scene publishes, exactly as a mission the selector drops (a paused route, one
    // whose station moved) is.
    [Collection("Sequential")]
    public class LoopUnitWaitsForLaunchTests : IDisposable
    {
        // Past the end of both trees' recorded runs: the units' first instances have started.
        private const double Now = 2000.0;

        private readonly List<string> logLines = new List<string>();
        private readonly RecordingTree routeTree = Tree("tr", 100.0);
        private readonly RecordingTree otherTree = Tree("tp", 600.0);
        private readonly List<Recording> committed = new List<Recording>();
        private readonly Mission waits = Looped("route-A-backing", "tr");
        private readonly Mission flies = Looped("player", "tp");

        public LoopUnitWaitsForLaunchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteStore.ResetForTesting();
            RouteLaunchGate.ShowsNoShipForTesting = null;
            RecordingStore.ResetForTesting();
            MissionStore.ResetForTesting();
            RenderCompositionRecorder.Reset();
            committed.AddRange(routeTree.Recordings.Values);
            committed.AddRange(otherTree.Recordings.Values);
        }

        public void Dispose()
        {
            RenderCompositionRecorder.ForceEnabledForTesting = false;
            RenderCompositionRecorder.Reset();
            MissionStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteLaunchGate.ShowsNoShipForTesting = null;
            GhostMapPresence.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static RecordingTree Tree(string id, double startUT)
        {
            var tree = new RecordingTree { Id = id, RootRecordingId = id + "-a" };
            for (int i = 0; i < 2; i++)
            {
                string recId = id + (i == 0 ? "-a" : "-b");
                tree.Recordings[recId] = new Recording
                {
                    RecordingId = recId,
                    TreeId = id,
                    VesselName = "Ship " + id,
                    ChainId = "C" + id,
                    ChainIndex = i,
                    ExplicitStartUT = startUT + 100.0 * i,
                    ExplicitEndUT = startUT + 100.0 * (i + 1),
                };
            }
            return tree;
        }

        private static Mission Looped(string id, string treeId)
            => new Mission(id, treeId, id) { LoopPlayback = true, LoopTimeUnit = LoopTimeUnit.Auto };

        private GhostPlaybackLogic.LoopUnitSet Build(params Mission[] missions)
            => MissionLoopUnitBuilder.Build(missions, new[] { routeTree, otherTree }, committed, 30.0);

        private static GhostPlaybackLogic.LoopUnitSet Publish(
            GhostPlaybackLogic.LoopUnitSet built, GhostPlaybackLogic.LoopUnitSet previous, params Mission[] missions)
            => MissionLoopUnitBuilder.ResolveLiveUnits("Flight", built, previous, Now, null, missions);

        [Fact]
        public void NoMissionWaits_PublishesTheBuildItself()
        {
            var built = Build(flies, waits);
            Assert.Equal(2, built.Count);
            Assert.Null(MissionLoopUnitBuilder.WaitingOwners(built, new[] { flies, waits }, 0.0));
            Assert.Same(built, Publish(built, null, flies, waits));
            Assert.Same(built, built.LiveAt(Now, null));
            Assert.Same(built, built.LeavingOut(new List<int>()));
            Assert.Same(built, built.LeavingOut(new[] { 99 }));
            Assert.DoesNotContain(logLines, l => l.Contains("[MissionLoopFirstRun]"));
        }

        // Every scene reads the published set only, so the same members and units as a build without
        // the mission means the same behaviour as a paused route in all of them (watch exit, map
        // vessels, spawn at the recording's end, falling pieces).
        [Fact]
        public void WaitingMission_PublishesWhatABuildWithoutItWould()
        {
            var built = Build(flies, waits);
            waits.WaitsForLaunch = true;
            var live = Publish(built, null, flies, waits);
            var paused = Publish(Build(flies), null, flies);

            Assert.Equal(paused.UnitsByOwner.Keys.OrderBy(k => k), live.UnitsByOwner.Keys.OrderBy(k => k));
            Assert.Equal(paused.OwnerByIndex.OrderBy(k => k.Key), live.OwnerByIndex.OrderBy(k => k.Key));
            Assert.False(live.IsMember(0));
            Assert.False(live.IsMember(1));
            Assert.True(live.TryGetUnitForMember(2, out var player));
            Assert.Equal(built.UnitsByOwner[2].PhaseAnchorUT, player.PhaseAnchorUT);
            Assert.True(built.IsMember(0)); // the build is untouched

            var engine = new GhostPlaybackEngine(positioner: null);
            engine.SetLoopUnits(built);
            Assert.True(engine.IsLoopUnitMember(0));
            engine.SetLoopUnits(live);
            Assert.False(engine.IsLoopUnitMember(0));
            Assert.True(engine.IsLoopUnitMember(2));
        }

        // catches: the units not told which launches of a route never left, or told for good.
        [Fact]
        public void LaunchesAtHome_AreToldToTheUnitsOfTheirMissionOnly()
        {
            var built = Build(flies, waits);
            LaunchTimings route = built.UnitsByOwner[0].Launches, player = built.UnitsByOwner[2].Launches;
            waits.LaunchesAtHome = new List<double> { route.WindowUT(3) };
            Publish(built, null, flies, waits);
            Assert.Equal(new[] { false, true, false }, new[] { 2L, 3L, 4L }.Select(route.StayedHome));
            Assert.False(player.StayedHome(3));
            waits.LaunchesAtHome = null;
            Publish(built, null, flies, waits);
            Assert.False(route.StayedHome(3));
        }

        [Fact]
        public void OnlyUnitWaits_PublishesAnEmptySet()
        {
            var built = Build(waits);
            waits.WaitsForLaunch = true;
            var live = Publish(built, null, waits);
            Assert.Equal(0, live.Count);
            Assert.Empty(live.OwnerByIndex);
        }

        [Fact]
        public void ChangedWaitingSet_IsSeenAtOnce_AnUnchangedOneIsTheSameInstance()
        {
            var built = Build(flies, waits);
            waits.WaitsForLaunch = true;
            var a = Publish(built, built, flies, waits);
            int lines = logLines.Count;
            Assert.Same(a, Publish(built, a, flies, waits));
            Assert.Equal(lines, logLines.Count); // one line per change, none per frame

            waits.WaitsForLaunch = false;
            flies.WaitsForLaunch = true;         // same count, another unit
            var b = Publish(built, a, flies, waits);
            Assert.NotSame(a, b);
            Assert.True(b.IsMember(0));
            Assert.False(b.IsMember(2));

            flies.WaitsForLaunch = false;        // the ship left
            Assert.Same(built, Publish(built, b, flies, waits));
        }

        [Fact]
        public void Log_NamesTheWaitingUnitApartFromAFirstRun()
        {
            var built = Build(flies, waits);
            waits.WaitsForLaunch = true;
            var live = Publish(built, built, flies, waits);
            Assert.Contains(logLines, l => l.Contains("[MissionLoopFirstRun]")
                && l.Contains("live=1 beforeFirstInstance=0 waitingForLaunch=1 [owner=#0]"));

            waits.WaitsForLaunch = false;
            Publish(built, live, flies, waits);
            Assert.EndsWith("live=2 beforeFirstInstance=0", logLines.Last(l => l.Contains("[MissionLoopFirstRun]")));
        }

        [Fact]
        public void DerivedSets_KeepTheMissionsOwners()
        {
            waits.WaitsForLaunch = true;
            var built = Build(flies, waits).WithFallCopies().WithStandaloneLoopSource(committed);
            var live = MissionLoopUnitBuilder.ResolveLiveUnits(
                "TrackingStation", built, null, Now, committed, new[] { flies, waits });
            Assert.False(live.IsMember(0));
            Assert.True(live.IsMember(2));
            Assert.True(live.DrawsFallCopies);
            Assert.Same(committed, live.StandaloneLoopSource);
        }

        // One loop per tree: the player's mission comes first and owns the unit, the route's was not
        // built. The route's ship not leaving takes nothing away from the player's own loop.
        [Fact]
        public void PlayerLoopOnTheSameTree_StillDraws()
        {
            Mission player = Looped("player-same-tree", "tr");
            waits.WaitsForLaunch = true;
            var built = Build(player, waits);
            Assert.Equal(1, built.Count);
            Assert.Same(built, Publish(built, null, player, waits));
        }

        // The same, with a route that starts later in the tree and so owns a unit of its own: the
        // shared members stay the player's.
        [Fact]
        public void PlayerLoopSharingMembers_StillDraws()
        {
            Mission player = Looped("player-same-tree", "tr");
            waits.SpanStartFloorUT = 200.0;
            waits.WaitsForLaunch = true;
            var built = Build(player, waits);
            Assert.Equal(2, built.Count);
            var live = Publish(built, null, player, waits);
            Assert.Equal(1, live.Count);
            Assert.True(live.TryGetUnitForMember(0, out _));
            Assert.True(live.TryGetUnitForMember(1, out var unit));
            Assert.Equal(0, unit.OwnerIndex);
        }

        [Fact]
        public void Flag_IsNoBuildInput_NeitherInTheSignatureNorInAnyUnit()
        {
            var missions = new[] { flies, waits };
            var trees = new[] { routeTree, otherTree };
            string before = MissionLoopUnitBuilder.BuildSignature(missions, trees, committed, 30.0);
            string units = Describe(Build(flies, waits));
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                waits, trees, committed, 30.0, null, default, false, out var clock));

            waits.WaitsForLaunch = true;
            Assert.Equal(before, MissionLoopUnitBuilder.BuildSignature(missions, trees, committed, 30.0));
            Assert.Equal(units, Describe(Build(flies, waits)));
            // The delivery clock's own unit: it must go on reading its docks.
            Assert.True(MissionLoopUnitBuilder.TryBuildLoopUnitForSelection(
                waits, trees, committed, 30.0, null, default, false, out var clockWaiting));
            Assert.Equal(clock.PhaseAnchorUT, clockWaiting.PhaseAnchorUT);
            Assert.Equal(clock.CadenceSeconds, clockWaiting.CadenceSeconds);
            Assert.Equal(clock.MemberIndices, clockWaiting.MemberIndices);
        }

        private static string Describe(GhostPlaybackLogic.LoopUnitSet set)
            => string.Join(";", set.UnitsByOwner.OrderBy(k => k.Key).Select(k => FormattableString.Invariant(
                $"{k.Key}:{string.Join(",", k.Value.MemberIndices)}:{k.Value.SpanStartUT}:{k.Value.SpanEndUT}:{k.Value.CadenceSeconds}:{k.Value.PhaseAnchorUT}")));

        [Fact]
        public void Flag_IsNeverSaved()
        {
            var node = new ConfigNode("MISSION");
            waits.WaitsForLaunch = true;
            waits.Save(node);
            Assert.DoesNotContain(node.values.Cast<ConfigNode.Value>(),
                v => v.name.IndexOf("wait", StringComparison.OrdinalIgnoreCase) >= 0);
            Assert.False(Mission.Load(node).WaitsForLaunch);
        }

        [Fact]
        public void RenderManifest_HoldsNoPlanOfAWaitingUnit_UntilItLeaves()
        {
            RenderCompositionRecorder.ForceEnabledForTesting = true;
            var built = Build(flies, waits);
            var missions = new[] { flies, waits };
            waits.WaitsForLaunch = true;
            RenderCompositionRecorder.NotePlan("Flight", "sig", built, committed, missions, Now);
            RenderCompositionRecorder.NotePlan("Flight", "sig", built, committed, missions, Now + 1.0);
            Assert.Equal(1, RenderCompositionRecorder.ManifestForTesting.PlanUnitCount);
            Assert.Contains(logLines, l => l.Contains("plan captured: host=Flight units=1"));

            waits.WaitsForLaunch = false;
            RenderCompositionRecorder.NotePlan("Flight", "sig", built, committed, missions, Now + 2.0);
            Assert.Contains(logLines, l => l.Contains("plan captured: host=Flight units=2"));
        }

        // The Tracking Station's one-shot create runs before its first per-frame pass and must leave the
        // same unit out, or the ship shows for one tick at every entry.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TrackingStationStartup_LeavesTheWaitingRouteOut(bool waiting)
        {
            foreach (Recording rec in committed)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(routeTree);
            RouteStore.AddRoute(new RouteFixtureBuilder().WithId("route-A").WithName("A")
                .WithStatus(RouteStatus.Active)
                .WithSchedule(transitDurationSeconds: 100.0, dispatchIntervalSeconds: 600.0)
                .WithBackingMissionTreeId("tr").WithLoopAnchorUT(1000.0).WithRecordingId("tr-a")
                .WithSourceRef(new RouteSourceRef { RecordingId = "tr-a", TreeId = "tr" }).Build());
            RouteLaunchGate.ShowsNoShipForTesting = (route, ut) => waiting;
            GhostMapPresence.CurrentUTNow = () => Now;

            var set = GhostMapPresence.BuildStartupTrackingStationLoopUnits(
                RecordingStore.CommittedRecordings, out List<int> owners);
            Assert.True(set.IsMember(0));
            Assert.Equal(!waiting, set.LiveAt(Now, owners).IsMember(0));

            GhostMapPresence.CreateGhostVesselsFromCommittedRecordings();
            Assert.Equal(waiting, logLines.Any(l => l.Contains("TS startup loop units: waitingForLaunch=1 left out")));
        }
    }
}
