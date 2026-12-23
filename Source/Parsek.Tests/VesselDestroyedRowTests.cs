using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.Serialization;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G1: a ship a committed recording left in the world that another flight destroys stays
    /// destroyed. The loss is a <see cref="GameActionType.VesselDestroyed"/> row of the flight
    /// that did it, read as removal evidence for the lost ship's recording: never put back, and
    /// after a rewind to before the loss held as a ghost until it.
    /// </summary>
    [Collection("Sequential")]
    public class VesselDestroyedRowTests : IDisposable
    {
        private const string BaseName = "Mun Base";
        private const string BaseRec = "rec-base";
        private const string LanderRec = "rec-lander";
        private const uint CraftPid = 5151u;
        private const uint SpawnPid = 4242u;
        private const uint LanderPid = 77u;
        private const string LaunchGuid = "5d1f0b6a2c7e4e0f9a3b8c1d2e4f6a7b";
        private const string SpawnGuid = "abcdefabcdefabcdefabcdefabcdefab";
        private const string LanderGuid = "11111111111111111111111111111111";
        private const double BaseEndUT = 2000.0;
        private const double LanderStartUT = 2400.0;
        private const double LossUT = 2500.0;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        public VesselDestroyedRowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            priorSuppressCrewEvents = GameStateRecorder.SuppressCrewEvents;
            GameStateRecorder.ResetForTesting();
            GameStateRecorder.SuppressCrewEvents = false;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
        }

        public void Dispose()
        {
            GameStateRecorder.ResetForTesting();
            GameStateRecorder.SuppressCrewEvents = priorSuppressCrewEvents;
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            UnrecordedDepartures.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------- the world of both stories ----------

        private static Recording Landed(string id, string name, uint pid, string guid, double start, double end)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("name", name);
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("type", "Base");
            return new Recording
            {
                RecordingId = id,
                VesselName = name,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Landed,
                PlaybackEnabled = true,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = start, bodyName = "Mun", latitude = 1, longitude = 2, altitude = 70 },
                    new TrajectoryPoint { ut = end, bodyName = "Mun", latitude = 1, longitude = 2, altitude = 70 }
                }
            };
        }

        /// <summary>Base A's committed flight; <paramref name="putBack"/> after an earlier rewind,
        /// so the ship standing there is the one Parsek spawned at its end.</summary>
        private static Recording CommitBase(bool putBack)
        {
            Recording rec = Landed(BaseRec, BaseName, CraftPid, LaunchGuid, 1000, BaseEndUT);
            if (putBack)
            {
                rec.VesselSpawned = true;
                rec.SpawnedVesselPersistentId = SpawnPid;
            }
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        /// <summary>Lander B's flight is live: its tag files every event, as in flight.</summary>
        private static void FlyLander()
        {
            GameStateRecorder.TagResolverForTesting = () => LanderRec;
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
        }

        /// <summary>Stock destroys the base: the note ParsekFlight's onVesselWillDestroy handler makes.</summary>
        private static void BaseDestroyed(bool putBack, double ut = LossUT)
            => ParsekScenario.NoteDepartureCore(
                putBack ? SpawnPid : CraftPid, putBack ? SpawnGuid : LaunchGuid, BaseName, "Base",
                UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: ut,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false);

        private static void CommitLander()
        {
            bool science = false;
            RecordingStore.AddRecordingWithTreeForTesting(
                Landed(LanderRec, "Lander B", LanderPid, LanderGuid, LanderStartUT, 2600));
            LedgerOrchestrator.OnRecordingCommitted(LanderRec, LanderStartUT, 2600, null, ref science);
            GameStateRecorder.TagResolverForTesting = null;
            GameStateRecorder.HasLiveRecorderProviderForTesting = null;
        }

        private static ParsekPlaybackPolicy NewPolicy()
        {
            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            return new ParsekPlaybackPolicy(new GhostPlaybackEngine(null), host);
        }

        private static List<ReFlyHoldEntry> HoldsAfterRewindTo(double cutoffUT, uint pid, string guid)
        {
            var world = new List<(uint pid, string guid, IList<string> crew)> { (pid, guid, new List<string>()) };
            return ParsekScenario.ScanCommittedFutureUses(
                world, null, null, RecordingStore.CommittedTrees, null,
                EffectiveState.ComputeERS(), EffectiveState.ComputeELS(), null, cutoffUT,
                null, null, out _).FutureEntries;
        }

        // ---------- the two stories ----------

        // Story A: after an earlier rewind over the base's own flight, Parsek put the base back.
        // Lander B comes down on it. Red before the fix: "Spawn-death detected", and the Space
        // Center end spawn put the base back.
        [Fact]
        public void StoryA_APutBackBaseAnotherShipDestroys_IsNotPutBackAgain()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: true);
            CommitLander();

            NewPolicy().RunSpawnDeathChecks();

            Assert.DoesNotContain(logLines, l => l.Contains("Spawn-death detected"));
            Assert.Equal(0, rec.SpawnDeathCount);
            Assert.False(rec.VesselSpawned);
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, 2700, null).needsSpawn);
        }

        // Story B: no earlier rewind. After a rewind to before mission 2 the station is real and
        // whole for good. Red before the fix: nothing holds it.
        [Fact]
        public void StoryB_AfterARewindToBeforeTheCrash_TheStationIsHeldUntilItIsLost()
        {
            CommitBase(putBack: false);
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();

            ReFlyHoldEntry hold = Assert.Single(HoldsAfterRewindTo(2300, CraftPid, LaunchGuid));

            Assert.Equal(LossUT, hold.FirstClaimUT);
            Assert.Equal(BaseRec, hold.RecordingId);
        }

        // Story B after story A: the ship in the save has its own pid and launch guid, not the
        // recording's, so the row's are what finds it.
        [Theory]
        [InlineData(2300.0, true)]
        [InlineData(2550.0, false)] // after the loss the ship is gone from the save too
        public void StoryB_AShipParsekPutBack_IsHeldByItsOwnPidUntilItIsLost(double cutoffUT, bool held)
        {
            CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: true);
            CommitLander();

            List<ReFlyHoldEntry> holds = HoldsAfterRewindTo(cutoffUT, SpawnPid, SpawnGuid);

            Assert.Equal(held ? 1 : 0, holds.Count);
            if (held)
            {
                Assert.Equal(LossUT, holds[0].FirstClaimUT);
                Assert.Equal(ReFlyInvokeHold.EvidenceTerminated, holds[0].Evidence);
            }
        }

        // ---------- the flight that did it is not committed yet ----------

        private static void LanderAwaitsItsMerge()
        {
            Recording lander = Landed(LanderRec, "Lander B", LanderPid, LanderGuid, LanderStartUT, 2600);
            var tree = new RecordingTree { Id = "tree-lander", TreeName = "Lander B", RootRecordingId = LanderRec };
            lander.TreeId = tree.Id;
            tree.AddOrReplaceRecording(lander);
            PendingTreeSlot.StashPendingTree(tree);
            GameStateRecorder.TagResolverForTesting = null;
            GameStateRecorder.HasLiveRecorderProviderForTesting = null;
        }

        private static GameAction[] LossRows()
            => Ledger.Actions.Where(a => a.Type == GameActionType.VesselDestroyed).ToArray();

        [Fact]
        public void WhileTheFlightAwaitsItsMerge_TheClaimIsKept_AndNothingIsPutBack()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: true);
            LanderAwaitsItsMerge();

            NewPolicy().RunSpawnDeathChecks();

            Assert.True(rec.VesselSpawned);
            Assert.Equal(SpawnPid, rec.SpawnedVesselPersistentId);
            Assert.Equal(0, rec.SpawnDeathCount);
            Assert.Contains(logLines, l => l.Contains("[Policy]")
                && l.Contains("destroyed by an uncommitted flight") && l.Contains("flight=" + LanderRec));
            Assert.Empty(LossRows());
        }

        // The stock revert un-stashes the flight and never commits it: no row, no hold, and the
        // event left in the store for a later F9 is no longer an answer.
        [Fact]
        public void Revert_TakesTheLossBack()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: true);
            LanderAwaitsItsMerge();

            PendingTreeSlot.UnstashPendingTreeOnRevert();

            Assert.Null(ParsekPlaybackPolicy.FindUncommittedFlightThatDestroyed(BaseRec));
            Assert.Empty(LossRows());
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.Empty(HoldsAfterRewindTo(2300, SpawnPid, SpawnGuid));
        }

        [Fact]
        public void DroppedFlight_TakesTheLossBack_AndASpawnDeathCountsAsBefore()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: true);
            LanderAwaitsItsMerge();

            TreeDiscardService.DiscardPendingTree();

            Assert.DoesNotContain(GameStateStore.Events, e => e.eventType == GameStateEventType.VesselDestroyed);
            Assert.Empty(LossRows());
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            NewPolicy().RunSpawnDeathChecks();
            Assert.Equal(1, rec.SpawnDeathCount);
        }

        // ---------- nothing recording ----------

        private static void FlyUnrecorded()
        {
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
        }

        [Fact]
        public void NothingRecording_WritesOneRowAtOnce_AndTheRevertPruneTakesItBack()
        {
            Recording rec = CommitBase(putBack: false);
            ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(
                ParsekScenario.CollectLedgerActionIds(Ledger.Actions));
            FlyUnrecorded();
            BaseDestroyed(putBack: false);

            GameAction row = Assert.Single(LossRows());
            Assert.True(string.IsNullOrEmpty(row.RecordingId));
            Assert.Equal(BaseRec, row.LostRecordingId);
            Assert.Equal(CraftPid, row.RecoveredVesselPid);
            Assert.Equal(LaunchGuid, row.LostVesselGuid);
            Assert.Equal(BaseName, row.RecoveredVesselName);
            Assert.True(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.Equal(LossUT, EffectiveState.EarliestVesselRemovalRowUTLive(rec));

            ParsekScenario.PruneRevertedFlightLedgerRows(LanderStartUT, true, RevertKind.Launch);

            Assert.Empty(LossRows());
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
        }

        // ---------- Re-Fly ----------

        private static ParsekScenario ReFly(string originId, string treeId, double rewindUT)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess-s2g1", TreeId = treeId, ActiveReFlyRecordingId = "rec-fork",
                    OriginChildRecordingId = originId, SupersedeTargetId = originId,
                    RewindPointUT = rewindUT, InvokedUT = rewindUT,
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            EffectiveState.ResetCachesForTesting();
            return scenario;
        }

        // While the lander is flown again its crash has not happened: the base is in the world
        // and nothing refuses it. A loss from before the rewind point stands.
        [Theory]
        [InlineData(2450.0, false)]
        [InlineData(2550.0, true)]
        public void WhileTheFlightIsFlownAgain_OnlyALossBeforeTheRewindPointCounts(double rewindUT, bool lost)
        {
            Recording rec = CommitBase(putBack: false);
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();
            ReFly(LanderRec, RecordingStore.FindRecordingById(LanderRec).TreeId, rewindUT);

            Assert.Equal(lost, EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.Equal(lost, EffectiveState.HasRecoveryOrTerminationRowLive(rec));
            Assert.Equal(lost ? LossUT : double.NaN, EffectiveState.EarliestVesselRemovalRowUTLive(rec));
            Assert.Equal(!lost, GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, 2700, null).needsSpawn);
        }

        [Fact]
        public void AReFlyThatMissesTheBase_RetiresTheLoss()
        {
            Recording rec = CommitBase(putBack: false);
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();
            GameAction row = Assert.Single(LossRows());
            Assert.Equal(LanderRec, row.RecordingId);
            Assert.True(SupersedeCommit.IsLossRow(row));
            ParsekScenario scenario = ReFly(LanderRec, RecordingStore.FindRecordingById(LanderRec).TreeId, 2450);

            SupersedeCommit.CommitTombstones(scenario.ActiveReFlySessionMarker,
                new List<string> { LanderRec }, "rec-fork", 2450, "2026-12-23T00:00:00Z", scenario);
            scenario.ActiveReFlySessionMarker = null;
            EffectiveState.ResetCachesForTesting();

            Assert.Contains(scenario.LedgerTombstones, t => t.ActionId == row.ActionId);
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, 2700, null).needsSpawn);
            Assert.Empty(HoldsAfterRewindTo(2300, CraftPid, LaunchGuid));
        }

        // The hold at the Re-Fly's start: the replaced flight's loss holds nothing (the attempt
        // can hit the base or miss it), a kept flight's does, and a ship flown again is no claim.
        [Fact]
        public void LossClaims_SkipAReplacedFlightAndAReplacedShip()
        {
            CommitBase(putBack: false);
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();

            Assert.Equal(CraftPid, Assert.Single(
                ReFlyInvokeHold.CollectLossClaims(Ledger.Actions, 2300, null, out int none)).Pid);
            Assert.Equal(0, none);
            foreach (string retired in new[] { LanderRec, BaseRec })
            {
                Assert.Empty(ReFlyInvokeHold.CollectLossClaims(
                    Ledger.Actions, 2300, id => id == retired, out int skipped));
                Assert.Equal(1, skipped);
            }
        }

        // An unrecorded loss inside a Re-Fly session would outlive a discard of the attempt.
        [Fact]
        public void NothingRecordingInAReFlySession_WritesNoRow()
        {
            Recording rec = CommitBase(putBack: false);
            ReFly("rec-other", "tree-other", 2450);
            FlyUnrecorded();
            BaseDestroyed(putBack: false);

            Assert.Empty(LossRows());
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.Contains(logLines, l => l.Contains("Recorded ship destroyed:") && l.Contains("no row: Re-Fly session"));
        }

        // The base's own flight is flown again from before it landed: its old ending, with the
        // loss of the ship it left, goes with the replaced half.
        [Fact]
        public void AReFlyOfTheBaseItself_MovesTheLossToTheReplacedHalf()
        {
            Recording rec = CommitBase(putBack: false);
            rec.Points = new[] { 1000.0, 1499.0, 1500.0, BaseEndUT }.Select(ut => new TrajectoryPoint
            {
                ut = ut, bodyName = "Mun", latitude = 1, longitude = 2, altitude = 70,
            }).ToList();
            rec.TrackSections.Add(new TrackSection
            {
                environment = SegmentEnvironment.SurfaceStationary, referenceFrame = ReferenceFrame.Absolute,
                startUT = 1000, endUT = BaseEndUT, sampleRateHz = 1f,
                minAltitude = float.NaN, maxAltitude = float.NaN, frames = rec.Points.ToList(),
            });
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();
            ParsekScenario scenario = ReFly(BaseRec, rec.TreeId, 1500);

            var split = RecordingTreeSplitter.SplitOriginAtRewindUT(scenario.ActiveReFlySessionMarker, scenario);

            Assert.False(split.Skipped, split.SkipReason);
            Assert.Equal(split.TipRecordingId, Assert.Single(LossRows()).LostRecordingId);
            Assert.Equal(LanderRec, LossRows()[0].RecordingId);
        }

        [Fact]
        public void AFailedSplit_PutsTheLossBackOnItsRecording()
        {
            Recording rec = CommitBase(putBack: false);
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();
            GameAction row = LossRows()[0];
            row.LostRecordingId = "rec-tip";
            Ledger.BumpStateVersion();
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            var snapshot = new RecordingTreeSplitter.SplitSnapshot { TreeId = rec.TreeId };
            snapshot.Ledger.Add(new RecordingTreeSplitter.SplitMutationLedger.Entry
            {
                EntryKind = RecordingTreeSplitter.SplitMutationLedger.Kind.LostRecordingRetag,
                Action = row, OldId = BaseRec, NewId = "rec-tip",
            });

            RecordingTreeSplitter.RollBackInMemory(null, snapshot);

            Assert.Equal(BaseRec, row.LostRecordingId);
            Assert.True(EffectiveState.IsTerminatedByLedgerRowLive(rec));
        }

        [Fact]
        public void OptimizerCutAndJoin_MoveTheLossWithTheEnding()
        {
            CommitBase(putBack: false);
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();

            Ledger.RetagActionsForSplitSecondHalf(BaseRec, "rec-second", 1500, out _);
            Assert.Equal("rec-second", LossRows()[0].LostRecordingId);
            Ledger.RetagActionsForRecordingRewrite("rec-second", BaseRec);
            Assert.Equal(BaseRec, LossRows()[0].LostRecordingId);
            // Cut after the loss: the first half's ship is still the one that was lost.
            Ledger.RetagActionsForSplitSecondHalf(BaseRec, "rec-second", 2550, out _);
            Assert.Equal(BaseRec, LossRows()[0].LostRecordingId);
        }

        // ---------- what is no loss ----------

        // The root part survives: stock keeps the vessel (same pid) and only pieces with new pids
        // die. The wreck keeps the claim, and nothing is written.
        [Fact]
        public void ASurvivingRootPart_KeepsTheClaim_AndNothingChanges()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            ParsekScenario.NoteDepartureCore(
                990u, "22222222222222222222222222222222", BaseName + " Debris", "Debris",
                UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: LossUT,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false);

            Assert.DoesNotContain(GameStateStore.Events, e => e.eventType == GameStateEventType.VesselDestroyed);
            CommitLander();
            Assert.Empty(LossRows());
            Assert.True(rec.VesselSpawned);
            Assert.True(ParsekPlaybackPolicy.IsSpawnClaimHeldByLiveVessel(rec, SpawnPid, SpawnGuid));
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
        }

        [Fact]
        public void AShipTheRunningFlightRecords_IsNotNoted()
        {
            CommitBase(putBack: false);
            FlyLander();
            GameStateRecorder.LiveFlightVesselProviderForTesting = pid => pid == CraftPid;
            BaseDestroyed(putBack: false);

            Assert.DoesNotContain(GameStateStore.Events, e => e.eventType == GameStateEventType.VesselDestroyed);
        }

        [Theory]
        [InlineData(true, TerminalState.Landed)]
        [InlineData(false, TerminalState.Destroyed)]
        public void DebrisAndAnEndingThatLeftNoShip_AreNotNoted(bool debris, TerminalState terminal)
        {
            Recording rec = CommitBase(putBack: false);
            rec.IsDebris = debris;
            rec.TerminalStateValue = terminal;
            FlyLander();
            BaseDestroyed(putBack: false);

            Assert.DoesNotContain(GameStateStore.Events, e => e.eventType == GameStateEventType.VesselDestroyed);
        }

        // ---------- a spawn that breaks up is still retried ----------

        [Theory]
        // Under physics for 1 s with nothing near: the spawn broke up by itself.
        [InlineData(2499.0, double.PositiveInfinity, true)]
        // The same second, but a lander 1 s away at first physics: it was hit.
        [InlineData(2499.0, 1.0, false)]
        // Long past the window.
        [InlineData(2490.0, double.PositiveInfinity, false)]
        // Never seen standing.
        [InlineData(double.NaN, 0.0, true)]
        public void AFreshSpawn_IsASpawnDeath_AStandingShipIsALoss(
            double physicsUT, double arrivalSeconds, bool spawnDeath)
        {
            Recording rec = CommitBase(putBack: true);
            ParsekPlaybackPolicy policy = NewPolicy();
            if (!double.IsNaN(physicsUT))
                policy.NoteStandingSpawn(SpawnPid, true, physicsUT, arrivalSeconds);
            FlyLander();
            ParsekScenario.NoteDepartureCore(
                SpawnPid, SpawnGuid, BaseName, "Base", UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: LossUT,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false,
                isFreshSpawn: policy.IsFreshSpawn);
            CommitLander();

            policy.RunSpawnDeathChecks();

            Assert.Equal(spawnDeath ? 0 : 1, LossRows().Length);
            Assert.Equal(spawnDeath ? 1 : 0, rec.SpawnDeathCount);
            Assert.Equal(spawnDeath, GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, 2700, null).needsSpawn);
        }

        [Fact]
        public void ArrivalSeconds_IsDistanceOverClosingSpeed()
        {
            Assert.Equal(4.0, VesselSpawner.ArrivalSeconds(new Vector3d(200, 0, 0), new Vector3d(-50, 10, 0)), 6);
            Assert.True(double.IsPositiveInfinity(
                VesselSpawner.ArrivalSeconds(new Vector3d(200, 0, 0), new Vector3d(50, 0, 0))));
            Assert.True(double.IsPositiveInfinity(
                VesselSpawner.ArrivalSeconds(Vector3d.zero, new Vector3d(50, 0, 0))));
            Assert.Equal(3.0, VesselSpawner.SpawnDeathWindowSeconds(4.0), 6);
            Assert.Equal(VesselSpawner.SpawnDeathPhysicsWindowSeconds,
                VesselSpawner.SpawnDeathWindowSeconds(double.PositiveInfinity));
        }

        // One flight, one instant, two bases: two rows, and a second commit pass adds none.
        [Fact]
        public void TwoShipsLostInOneInstant_AreTwoRows()
        {
            CommitBase(putBack: false);
            RecordingStore.AddRecordingWithTreeForTesting(
                Landed("rec-base-2", "Mun Base 2", 6161u, SpawnGuid, 1000, BaseEndUT));
            FlyLander();
            BaseDestroyed(putBack: false);
            ParsekScenario.NoteDepartureCore(
                6161u, SpawnGuid, "Mun Base 2", "Base", UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: LossUT,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false);
            CommitLander();
            bool science = false;
            LedgerOrchestrator.OnRecordingCommitted(LanderRec, LanderStartUT, 2600, null, ref science);

            Assert.Equal(new[] { BaseRec, "rec-base-2" }, LossRows().Select(r => r.LostRecordingId).OrderBy(x => x));
        }
    }
}
