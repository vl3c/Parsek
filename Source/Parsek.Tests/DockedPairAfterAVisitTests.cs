using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A tanker left docked at a station, a crew ship of another mission that docks to the two and
    /// leaves again, and the tanker undocked afterwards: the tanker's flight home goes on in the
    /// tanker's mission, and a rewind replays the station once at any time, although two missions
    /// recorded it.
    /// </summary>
    [Collection("Sequential")]
    public class DockedPairAfterAVisitTests : IDisposable
    {
        private const uint Station = 500u, Tanker = 77u, Crew = 88u;
        private const uint StationPart = 5001u, TankerPart = 7701u, CrewPart = 8801u;
        private static readonly Dictionary<uint, string> Launch = new Dictionary<uint, string>
        {
            [Station] = "55555555555555555555555555555555",
            [Tanker] = "77777777777777777777777777777777",
            [Crew] = "88888888888888888888888888888888",
        };

        private readonly List<string> log = new List<string>();

        public DockedPairAfterAVisitTests()
        {
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekScenario.SetInstanceForTesting(null);
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekScenario.SetInstanceForTesting(null);
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        private static ConfigNode Parts(params uint[] pids)
        {
            var vessel = new ConfigNode("VESSEL");
            foreach (uint pid in pids)
                vessel.AddNode("PART").AddValue("persistentId", pid.ToString(CultureInfo.InvariantCulture));
            return vessel;
        }

        private sealed class Mission
        {
            internal readonly RecordingTree Tree;

            internal Mission(string id) { Tree = new RecordingTree { Id = id, TreeName = id }; }

            internal Recording Fly(string id, uint pid, double start, double end, params uint[] parts)
            {
                var rec = new Recording
                {
                    RecordingId = id, TreeId = Tree.Id, VesselName = "v" + pid, VesselPersistentId = pid,
                    RecordedVesselGuid = Launch[pid], TerminalStateValue = TerminalState.Orbiting,
                    ExplicitStartUT = start, ExplicitEndUT = end, TreeOrder = Tree.Recordings.Count,
                    VesselSnapshot = Parts(parts), GhostVisualSnapshot = Parts(parts),
                };
                rec.Points.Add(new TrajectoryPoint { ut = start, bodyName = "Kerbin" });
                rec.Points.Add(new TrajectoryPoint { ut = end, bodyName = "Kerbin" });
                Tree.AddOrReplaceRecording(rec);
                Tree.RootRecordingId = Tree.RootRecordingId ?? id;
                Tree.ActiveRecordingId = id;
                return rec;
            }

            internal void Join(BranchPointType type, double ut, uint target, string[] from, params string[] to)
            {
                string bp = Tree.Id + "-" + ut.ToString("R", CultureInfo.InvariantCulture);
                Tree.BranchPoints.Add(new BranchPoint
                {
                    Id = bp, Type = type, UT = ut, TargetVesselPersistentId = target,
                    ParentRecordingIds = from.ToList(), ChildRecordingIds = to.ToList(),
                });
                foreach (string id in from) Tree.Recordings[id].ChildBranchPointId = bp;
                foreach (string id in to) Tree.Recordings[id].ParentBranchPointId = bp;
            }

            internal Mission Saved()
            {
                foreach (Recording rec in Tree.Recordings.Values)
                    if (RecordingStore.CommittedRecordings.All(r => r.RecordingId != rec.RecordingId))
                        RecordingStore.AddRecordingWithTreeForTesting(rec);
                if (!RecordingStore.CommittedTrees.Contains(Tree))
                    RecordingStore.AddCommittedTreeForTesting(Tree);
                TreeCommitService.MarkSupersededTerminalSpawnsForContinuedSources(Tree);
                RecordingStore.BumpStateVersion();
                return this;
            }
        }

        private static RouteConnectionWindow Dock(double ut, double undockUT, uint[] ship, uint[] target) => new RouteConnectionWindow
        {
            WindowId = "w" + ut.ToString("R", CultureInfo.InvariantCulture), DockUT = ut, UndockUT = undockUT,
            TransportPartPersistentIds = ship.ToList(), EndpointPartPersistentIds = target.ToList(),
        };

        // Docks at 3000 and is left there at 3100.
        private static Mission TankerMission()
        {
            var m = new Mission("tanker");
            m.Fly("tanker-up", Tanker, 2000, 3000, TankerPart);
            m.Fly("docked", Station, 3000, 3100, StationPart, TankerPart).RouteConnectionWindows =
                new List<RouteConnectionWindow> { Dock(3000, double.NaN, new[] { TankerPart }, new[] { StationPart }) };
            m.Join(BranchPointType.Dock, 3000, Station, new[] { "tanker-up" }, "docked");
            return m;
        }

        // Docks to the two at 4000, leaves at 4100 and sees them until 4200.
        private static Mission CrewMission(bool left = true)
        {
            var m = new Mission("crew");
            m.Fly("crew-up", Crew, 3400, 4000, CrewPart);
            m.Fly("visit", Station, 4000, 4100, StationPart, TankerPart, CrewPart).RouteConnectionWindows =
                new List<RouteConnectionWindow>
                    { Dock(4000, left ? 4100 : double.NaN, new[] { CrewPart }, new[] { StationPart, TankerPart }) };
            m.Join(BranchPointType.Dock, 4000, Station, new[] { "crew-up" }, "visit");
            if (left)
            {
                m.Fly("crew-home", Crew, 4100, 4600, CrewPart);
                Recording pair = m.Fly("pair", Station, 4100, 4200, StationPart, TankerPart);
                pair.VesselSpawned = true; // the commit takes the real vessel for the one it left
                pair.SpawnedVesselPersistentId = Station;
                m.Join(BranchPointType.Undock, 4100, 0u, new[] { "visit" }, "crew-home", "pair");
            }
            return m;
        }

        private static Mission StationMission()
        {
            var m = new Mission("station");
            m.Fly("station-up", Station, 100, 900, StationPart);
            return m;
        }

        // The player comes back at 5000 and undocks the tanker at 5100.
        private static void TankerGoesHome(Mission m, string from = "docked")
        {
            m.Fly("back", Station, 5000, 5100, StationPart, TankerPart);
            m.Join(BranchPointType.VesselSwitchContinuation, 5000, 0u, new[] { from }, "back");
            m.Fly("tanker-home", Tanker, 5100, 5600, TankerPart);
            m.Fly("station-left", Station, 5100, 5600, StationPart);
            m.Join(BranchPointType.Undock, 5100, 0u, new[] { "back" }, "tanker-home", "station-left");
        }

        private static (string tree, string rec) Goes()
        {
            ParsekFlight.TryFindCommittedTreeForSpawnedVessel(RecordingStore.CommittedTrees, Station,
                out RecordingTree tree, out string rec, Launch[Station], 1e6);
            ParsekFlight.TryFindCommittedTreeMatchingVessel(Station, Launch[Station], () => 1e6, out RecordingTree matched);
            Assert.Equal(tree?.Id, matched?.Id);
            return (tree?.Id, rec);
        }

        // catches: the tanker's undock and flight home recorded in the crew ship's mission.
        [Theory]
        [InlineData("station,tanker,crew")]
        [InlineData("crew,tanker,station")]
        [InlineData("crew,station,tanker")]
        public void AfterAVisit_TheTankersMissionGoesOn(string savedOrder)
        {
            foreach (string id in savedOrder.Split(','))
                (id == "tanker" ? TankerMission() : id == "crew" ? CrewMission() : StationMission()).Saved();
            Assert.Equal(("tanker", "docked"), Goes());
            Assert.Contains(log, l => l.Contains("3 saved missions recorded pid=500") && l.Contains("tree=tanker rec=docked"));
        }

        // A second look at the docked ships changes nothing: the dock is found over the later visit too.
        [Fact]
        public void AfterAVisit_TheDockIsFoundOverALaterLeg()
        {
            Mission m = TankerMission();
            m.Fly("look", Station, 3200, 3300, StationPart, TankerPart);
            m.Join(BranchPointType.VesselSwitchContinuation, 3200, 0u, new[] { "docked" }, "look");
            m.Saved();
            CrewMission().Saved();
            Assert.Equal(("tanker", "look"), Goes());
        }

        // Mirrors: the crew ship is still docked there; the tanker left in the other mission already;
        // the tanker undocked in its own; nobody knows the parts;
        // no mark tells the commit which real ship was passed on. The mission that saw it last goes on.
        [Theory]
        [InlineData("still-docked", "crew", "visit")]
        [InlineData("tanker-gone", "crew", "pair")]
        [InlineData("own-undock", "crew", "pair")]
        [InlineData("no-parts", "crew", "pair")]
        [InlineData("no-mark", "crew", "pair")]
        public void WhereTheDockIsNotOpen_TheLastMissionGoesOn(string how, string tree, string rec)
        {
            Mission tanker = TankerMission(), crew = CrewMission(left: how != "still-docked");
            if (how == "tanker-gone")
                crew.Tree.Recordings["pair"].VesselSnapshot = Parts(StationPart);
            if (how == "own-undock")
                tanker.Tree.Recordings["docked"].RouteConnectionWindows[0].UndockUT = 3050;
            if (how == "no-parts")
                crew.Tree.Recordings["pair"].VesselSnapshot = crew.Tree.Recordings["pair"].GhostVisualSnapshot = null;
            if (how == "no-mark")
            {
                crew.Tree.Recordings["pair"].VesselSpawned = false;
                crew.Tree.Recordings["pair"].SpawnedVesselPersistentId = 0u;
            }
            tanker.Saved();
            crew.Saved();
            Assert.Equal((tree, rec), Goes());
        }

        // catches: the station shown twice, or put back twice, after a rewind over the time both missions
        // recorded it. Its rows follow each other: up, docked, the visit, the two alone, back, left.
        [Fact]
        public void AfterARewind_TheStationIsThereOnce_AtAnyTime()
        {
            Mission station = StationMission().Saved(), tanker = TankerMission().Saved(), crew = CrewMission().Saved();
            TankerGoesHome(tanker);
            tanker.Saved();
            // The rewind takes the marks of the real ships with it; who carries each ship on stays.
            foreach (Recording r in RecordingStore.CommittedRecordings)
            {
                r.VesselSpawned = false;
                r.SpawnedVesselPersistentId = 0u;
            }

            List<Recording> all = RecordingStore.CommittedRecordings.ToList();
            Dictionary<uint, GhostChain> chains = GhostChainWalker.ComputeAllGhostChains(
                new List<RecordingTree> { station.Tree, tanker.Tree, crew.Tree }, 50.0, null);
            string[] line = { "station-up", "docked", "visit", "pair", "back", "station-left" };
            for (int i = 0; i + 1 < line.Length; i++)
            {
                Recording rec = all.Single(r => r.RecordingId == line[i]), next = all.Single(r => r.RecordingId == line[i + 1]);
                Assert.True(rec.EndUT <= next.StartUT);
                ContinuationTakeover takeover = GhostCommNetMath.ResolveContinuationTakeover(
                    rec, all, GhostChainWalker.FindIntermediateLinkChain(chains, rec), null, out Recording carrier);
                if (rec.EndUT < next.StartUT)
                {
                    Assert.Equal(ContinuationTakeoverKind.HoldUntil, takeover.Kind);
                    Assert.Equal(next.StartUT, takeover.TakeoverUT, 3);
                    Assert.Equal(next.RecordingId, carrier.RecordingId);
                }
            }
            string[] comesBack = line.Where(id =>
            {
                Recording rec = all.Single(r => r.RecordingId == id);
                return rec.ChildBranchPointId == null && string.IsNullOrEmpty(rec.TerminalSpawnSupersededByRecordingId)
                    && !GhostChainWalker.IsIntermediateChainLink(chains, rec);
            }).ToArray();
            Assert.Equal(new[] { "station-left" }, comesBack);
        }
    }
}
