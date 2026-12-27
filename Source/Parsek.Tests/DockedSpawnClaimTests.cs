using System;
using System.Collections.Generic;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// DOCKED-SHIP-READS-AS-DEAD: a ship with a committed orbiting recording docks into a station,
    /// which takes its pid; <see cref="ParsekPlaybackPolicy.RunSpawnDeathChecks"/> read that as the
    /// death of the ship. The pids and guids are those of the owner's flight of 2026-12-27.
    /// </summary>
    [Collection("Sequential")]
    public class DockedSpawnClaimTests : IDisposable
    {
        private const uint ShipPid = 49603552u;
        private const string ShipGuid = "d1bee57aab38467380869a13cb396518";
        private const uint StationPid = 1844457969u;
        private const string StationGuid = "cec7678c64a04ad5862ce98405f858d4";
        private const string OtherLaunchGuid = "1f1e2d3c4b5a69788796a5b4c3d2e1f0";
        private const uint ShipRootUId = 2560489216u;
        private const uint UndockedPid = 3856108322u;
        private const double DockUT = 5715.46;

        private readonly List<string> logLines = new List<string>();
        private readonly Dictionary<uint, uint> partHolders = new Dictionary<uint, uint>();
        private float realTime = 100f;
        private int holderLookups;

        public DockedSpawnClaimTests()
        {
            Reset();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GameStateStore.SuppressLogging = true;
        }

        public void Dispose()
        {
            Reset();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            PlaybackScopeTracker.ResetForTesting();
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
        }

        private static Recording Row(string id, uint pid, string guid, double start, double end, TerminalState? terminal)
            => new Recording
            {
                RecordingId = id, TreeId = "supplies", VesselPersistentId = pid, RecordedVesselGuid = guid,
                VesselName = pid == StationPid ? "Test Station" : "Supply Ship",
                ExplicitStartUT = start, ExplicitEndUT = end, TerminalStateValue = terminal,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity },
                    new TrajectoryPoint { ut = end, bodyName = "Kerbin", rotation = UnityEngine.Quaternion.identity },
                },
            };

        // The committed row of the ship before its last flight: adopted, still in the world.
        private static Recording CommitOrbitingRow(TerminalState terminal = TerminalState.Orbiting, uint spawnPid = ShipPid)
        {
            var tree = new RecordingTree { Id = "supplies", TreeName = "Supply Ship", RootRecordingId = "before" };
            Recording row = Row("before", ShipPid, ShipGuid, 3443.49, 5311.99, terminal);
            row.TerminalOrbitBody = "Kerbin";
            row.TerminalOrbitSemiMajorAxis = 750000;
            row.VesselSpawned = true;
            row.SpawnedVesselPersistentId = spawnPid;
            tree.AddOrReplaceRecording(row);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(row);
            return row;
        }

        // The running flight of the same ship: a new row that docks at DockUT.
        private static RecordingTree DockingFlight(
            Recording before, uint childPid = StationPid, string legGuid = ShipGuid, double dockUT = DockUT,
            BranchPointType type = BranchPointType.Dock, uint legPid = ShipPid)
        {
            var tree = new RecordingTree { Id = "supplies", TreeName = "Supply Ship", RootRecordingId = "before" };
            tree.AddOrReplaceRecording(before);
            Recording leg = Row("leg", legPid, legGuid, 5329.19, dockUT, TerminalState.Docked);
            leg.ChildBranchPointId = "bp-dock";
            Recording docked = Row("docked", childPid, childPid == StationPid ? StationGuid : legGuid, dockUT, dockUT + 200, null);
            docked.ParentBranchPointId = "bp-dock";
            tree.AddOrReplaceRecording(leg);
            tree.AddOrReplaceRecording(docked);
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-dock", UT = dockUT, Type = type, MergeCause = "DOCK",
                ParentRecordingIds = { "leg" }, ChildRecordingIds = { "docked" },
            });
            tree.ActiveRecordingId = "docked";
            return tree;
        }

        private static void NoteAbsorption(string guid = ShipGuid, uint pid = ShipPid)
            => UnrecordedDepartures.RecordAbsorption(new UnrecordedDepartures.Absorption
            {
                Pid = pid, Guid = guid, Name = "Supply Ship", TypeName = "Ship", RootPartUId = ShipRootUId,
            }, StationPid);

        private ParsekPlaybackPolicy NewPolicy(RecordingTree activeTree)
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            host.activeTree = activeTree;
            return new ParsekPlaybackPolicy(new GhostPlaybackEngine(null), host)
            {
                CurrentRealTimeOverrideForTesting = () => realTime,
                VesselHoldingPartOverrideForTesting = uid =>
                {
                    holderLookups++;
                    return partHolders.TryGetValue(uid, out uint pid) ? pid : 0u;
                },
            };
        }

        private static void AssertClaimHeld(Recording row, uint pid = ShipPid)
        {
            Assert.True(row.VesselSpawned);
            Assert.Equal(pid, row.SpawnedVesselPersistentId);
            Assert.Equal(0, row.SpawnDeathCount);
            Assert.False(row.SpawnAbandoned);
            Assert.False(row.TerminalSpawnCannotSpawnSafely);
        }

        private static void AssertDeathCounted(Recording row)
        {
            Assert.False(row.VesselSpawned);
            Assert.Equal(0u, row.SpawnedVesselPersistentId);
            Assert.Equal(1, row.SpawnDeathCount);
        }

        // ---- the owner's flight ----

        [Fact]
        public void DockedByTheRunningFlight_KeepsTheClaim_AndTheCommitHandsTheShipOn()
        {
            Recording row = CommitOrbitingRow();
            RecordingTree flight = DockingFlight(row);
            ParsekPlaybackPolicy policy = NewPolicy(flight);

            policy.RunSpawnDeathChecks();
            policy.RunSpawnDeathChecks();

            AssertClaimHeld(row);
            Assert.DoesNotContain(logLines, l => l.Contains("Spawn-death"));
            Assert.Single(logLines, l => l.Contains("[Policy]") && l.Contains("Spawned vessel docked into another ship")
                && l.Contains("pid=" + ShipPid) && l.Contains("rec=leg"));

            foreach (Recording rec in flight.Recordings.Values)
                if (!ReferenceEquals(rec, row))
                    RecordingStore.AddRecordingWithTreeForTesting(rec);
            TreeCommitService.MarkSupersededTerminalSpawnsForContinuedSources(flight, "CommitTree");
            Assert.Equal("leg", row.TerminalSpawnSupersededByRecordingId);

            // Committed: the gone pid is a ship handed on, never one to put back.
            NewPolicy(null).RunSpawnDeathChecks();
            Assert.False(row.VesselSpawned);
            Assert.Equal(0, row.SpawnDeathCount);
            Assert.True(GhostPlaybackLogic.TryRejectSpawnForRecordingState(row, false, out string reason));
            Assert.Contains("terminal spawn superseded by recording leg", reason);
        }

        [Fact]
        public void DockInTheFlightAwaitingItsMerge_KeepsTheClaim()
        {
            Recording row = CommitOrbitingRow();
            PendingTreeSlot.StashPendingTree(DockingFlight(row));

            NewPolicy(null).RunSpawnDeathChecks();

            AssertClaimHeld(row);
        }

        [Fact]
        public void KerbalWhoBoards_KeepsTheClaim()
        {
            Recording row = CommitOrbitingRow(TerminalState.Landed);

            NewPolicy(DockingFlight(row, type: BranchPointType.Board)).RunSpawnDeathChecks();

            AssertClaimHeld(row);
        }

        [Fact]
        public void PutBackShipUnderItsOwnSpawnPid_KeepsTheClaimWhenItDocks()
        {
            Recording row = CommitOrbitingRow(spawnPid: 777u);

            // The flown ship carries the spawn's pid and a fresh guid.
            NewPolicy(DockingFlight(row, legPid: 777u, legGuid: OtherLaunchGuid)).RunSpawnDeathChecks();

            AssertClaimHeld(row, 777u);
        }

        // ---- no recording of the dock: the ship's root part ----

        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Landed)]
        public void RootPartInALiveShip_KeepsTheClaim_WhileDockedAndAfterTheUndock(TerminalState ending)
        {
            Recording row = CommitOrbitingRow(ending);
            NoteAbsorption();
            ParsekPlaybackPolicy policy = NewPolicy(null);

            partHolders[ShipRootUId] = StationPid;
            policy.RunSpawnDeathChecks();
            AssertClaimHeld(row);
            Assert.Contains(logLines, l => l.Contains("Spawned vessel docked into another ship")
                && l.Contains("root part " + ShipRootUId) && l.Contains("vessel pid=" + StationPid));

            // Undocked: the ship is a vessel of its own again, under a new pid.
            partHolders[ShipRootUId] = UndockedPid;
            realTime += 2f;
            policy.RunSpawnDeathChecks();
            AssertClaimHeld(row);
            Assert.Contains(logLines, l => l.Contains("vessel pid=" + UndockedPid));
            Assert.DoesNotContain(logLines, l => l.Contains("Spawn-death"));

            // Then it is really lost.
            partHolders.Clear();
            realTime += 2f;
            policy.RunSpawnDeathChecks();
            AssertDeathCounted(row);
        }

        [Fact]
        public void HolderIsLookedUpOnceASecond_NotEveryFrame()
        {
            CommitOrbitingRow();
            NoteAbsorption();
            partHolders[ShipRootUId] = StationPid;
            ParsekPlaybackPolicy policy = NewPolicy(null);

            for (int frame = 0; frame < 50; frame++)
            {
                policy.RunSpawnDeathChecks();
                realTime += 0.02f;
            }
            Assert.Equal(1, holderLookups);
            realTime += 0.1f;
            policy.RunSpawnDeathChecks();
            Assert.Equal(2, holderLookups);
        }

        // ---- the mirror: a ship that is really lost ----

        [Fact]
        public void LostShip_WithNoDock_IsStillADeath()
        {
            Recording row = CommitOrbitingRow();
            partHolders[ShipRootUId] = StationPid;

            NewPolicy(null).RunSpawnDeathChecks();

            AssertDeathCounted(row);
            Assert.True(row.TerminalSpawnCannotSpawnSafely);
            Assert.Contains(logLines, l => l.Contains("Spawn-death detected for terminal orbit"));
        }

        [Fact]
        public void DockThatLeftTheShipItsPid_DoesNotHideALaterLoss()
        {
            Recording row = CommitOrbitingRow();

            NewPolicy(DockingFlight(row, childPid: ShipPid)).RunSpawnDeathChecks();

            AssertDeathCounted(row);
        }

        [Fact]
        public void DockBeforeTheRecording_DoesNotHideALoss()
        {
            Recording row = CommitOrbitingRow();

            NewPolicy(DockingFlight(row, dockUT: 3000)).RunSpawnDeathChecks();

            AssertDeathCounted(row);
        }

        [Fact]
        public void DockOfAnotherLaunchOfTheCraft_DoesNotHideALoss()
        {
            Recording row = CommitOrbitingRow();
            NoteAbsorption(OtherLaunchGuid);
            partHolders[ShipRootUId] = StationPid;

            NewPolicy(DockingFlight(row, legGuid: OtherLaunchGuid)).RunSpawnDeathChecks();

            AssertDeathCounted(row);
        }

        // ---- a recording that already ends Destroyed ----

        [Fact]
        public void LostShipWhoseRecordingEndsDestroyed_ClearsTheClaimWithoutADeath()
        {
            Recording row = CommitOrbitingRow(TerminalState.Destroyed);

            NewPolicy(null).RunSpawnDeathChecks();

            Assert.False(row.VesselSpawned);
            Assert.Equal(0u, row.SpawnedVesselPersistentId);
            Assert.Equal(0, row.SpawnDeathCount);
            Assert.Contains(logLines, l => l.Contains("Spawned vessel gone, its recording ends Destroyed"));
            Assert.DoesNotContain(logLines, l => l.Contains("Spawn-death"));
        }

        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.SubOrbital)]
        [InlineData(TerminalState.Landed)]
        public void OtherEndings_AreNotClearedAsDestroyed(TerminalState ending)
        {
            Recording row = CommitOrbitingRow(ending);

            Assert.False(ParsekPlaybackPolicy.TryClearDestroyedEndingSpawnClaim(row, out uint pid));

            Assert.Equal(ShipPid, pid);
            AssertClaimHeld(row);
        }
    }
}
