using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// S2-G1: the parts a ship a committed recording left in the world loses to another flight are a
    /// <see cref="GameActionType.VesselDamaged"/> row of that flight. It lives and goes with the
    /// flight like a <see cref="GameActionType.VesselDestroyed"/> row, and never says the ship is gone.
    /// </summary>
    [Collection("Sequential")]
    public class VesselDamagedRowTests : IDisposable
    {
        private const string BaseName = "Mun Base";
        private const string BaseRec = "rec-base";
        private const string LanderRec = "rec-lander";
        private const string CraneRec = "rec-crane";
        private const string CraneDebrisRec = "rec-crane-debris";
        private const uint CraftPid = 5151u;
        private const uint SpawnPid = 4242u;
        private const uint LanderPid = 77u;
        private const uint CranePid = 7171u;
        private const string LaunchGuid = "5d1f0b6a2c7e4e0f9a3b8c1d2e4f6a7b";
        private const string SpawnGuid = "abcdefabcdefabcdefabcdefabcdefab";
        private const string LanderGuid = "11111111111111111111111111111111";
        private const double BaseEndUT = 2000.0;
        private const double LanderStartUT = 2400.0;
        private const double HitUT = 2500.0;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        public VesselDamagedRowTests()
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
            DamagedShips.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
            PutBackShips.ResetForTesting();
        }

        public void Dispose()
        {
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            KerbalsModule.RosterLossProbeForTesting = null;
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
            DamagedShips.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
            PutBackShips.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------- the world ----------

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

        private static Recording CommitBase(bool putBack = false)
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

        /// <summary>What a rewind leaves of a put-back copy: no spawn claim, only its link row.</summary>
        private static void ClearSpawnClaim(Recording rec)
        {
            VesselNameStore.AddLink(SpawnGuid, LaunchGuid, VesselIdentityLinkKind.Spawn, "test");
            rec.VesselSpawned = false;
            rec.SpawnedVesselPersistentId = 0;
        }

        /// <summary>Lander B's flight is live: its tag files every event, as in flight.</summary>
        private static void FlyLander()
        {
            GameStateRecorder.TagResolverForTesting = () => LanderRec;
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
        }

        private static void CommitLander()
        {
            bool science = false;
            RecordingStore.AddRecordingWithTreeForTesting(
                Landed(LanderRec, "Lander B", LanderPid, LanderGuid, LanderStartUT, 2600));
            LedgerOrchestrator.OnRecordingCommitted(LanderRec, LanderStartUT, 2600, null, ref science);
            GameStateRecorder.TagResolverForTesting = null;
            GameStateRecorder.HasLiveRecorderProviderForTesting = null;
        }

        private static void FlyUnrecorded()
        {
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
        }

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

        private static RecordingTree FlyRoverAndCrane()
        {
            var tree = new RecordingTree
            {
                Id = "tree-lander", TreeName = "Lander B", RootRecordingId = LanderRec, ActiveRecordingId = LanderRec,
            };
            Recording crane = Landed(CraneRec, "Sky crane", CranePid, "33333333333333333333333333333333", LanderStartUT, 2490);
            crane.TerminalStateValue = TerminalState.Destroyed;
            Recording debris = Landed(CraneDebrisRec, "Sky crane Debris", 7272u, "44444444444444444444444444444444", 2480, 2495);
            debris.IsDebris = true;
            debris.ParentAnchorRecordingId = CraneRec;
            foreach (Recording r in new[]
                { Landed(LanderRec, "Rover", LanderPid, LanderGuid, LanderStartUT, 2600), crane, debris })
            {
                r.TreeId = tree.Id;
                tree.AddOrReplaceRecording(r);
            }
            PendingTreeSlot.StashPendingTree(tree);
            FlyLander();
            return tree;
        }

        private static void CommitFlight(RecordingTree tree)
        {
            Assert.True(TreeCommitService.CommitPendingTree());
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            GameStateRecorder.TagResolverForTesting = null;
            GameStateRecorder.HasLiveRecorderProviderForTesting = null;
        }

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

        private static RecordedShipLosses Losses(params (string recordingId, double metres)[] near)
            => new RecordedShipLosses { ShipsNear = pid => near.ToList(), AnyPartStands = parts => false };

        private static LostParts Lost(params uint[] uids)
        {
            var lost = new LostParts();
            lost.Uids.AddRange(uids);
            return lost;
        }

        /// <summary>The base loses <paramref name="uids"/>, the first with the rest hanging on it.</summary>
        private static void BaseHit(double ut, RecordedShipLosses losses, bool putBack, LostParts lost)
        {
            losses.NoteLostPart(
                new ShipHitFacts { Pid = putBack ? SpawnPid : CraftPid, TypeName = "Base" },
                putBack ? SpawnGuid : LaunchGuid, BaseName, lost.Uids[0], ut, () => lost, (pid, at) => false);
            losses.FlushDamage("test");
        }

        private static void BaseHit(double ut = HitUT, bool putBack = false)
            => BaseHit(ut, Losses(), putBack, Lost(31u, 32u));

        private static GameAction[] DamageRows()
            => Ledger.Actions.Where(a => a.Type == GameActionType.VesselDamaged).ToArray();

        private static bool AnyDamageEvent()
            => GameStateStore.Events.Any(e => e.eventType == GameStateEventType.VesselDamaged);

        private static uint[] LostUids(Recording rec, double afterUT, double untilUT)
            => EffectiveState.LostPartUidsLive(rec, afterUT, untilUT).OrderBy(u => u).ToArray();

        // ---------- the row and its index ----------

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AHit_IsARowOfTheFlightThatDidIt(bool putBack)
        {
            Recording rec = CommitBase(putBack);
            FlyLander();
            BaseHit(putBack: putBack);
            Assert.Empty(DamageRows());
            CommitLander();

            GameAction row = Assert.Single(DamageRows());
            Assert.Equal(HitUT, row.UT);
            Assert.Equal(LanderRec, row.RecordingId);
            Assert.Equal(BaseRec, row.LostRecordingId);
            Assert.Equal(putBack ? SpawnPid : CraftPid, row.RecoveredVesselPid);
            Assert.Equal(putBack ? SpawnGuid : LaunchGuid, row.LostVesselGuid);
            Assert.Equal(BaseName, row.RecoveredVesselName);
            Assert.Equal(new[] { 31u, 32u }, row.LostPartUids);
            Assert.Equal(HitUT, EffectiveState.LastDamageUTLive(rec));
        }

        // After the ship's end, up to and including now.
        [Fact]
        public void TheIndex_AnswersTheHitsOfAStretch()
        {
            Recording rec = CommitBase();
            Assert.True(double.IsNaN(EffectiveState.LastDamageUTLive(rec)));
            Assert.Empty(LostUids(rec, BaseEndUT, 9000));
            FlyLander();
            BaseHit(2500, Losses(), false, Lost(31u));
            BaseHit(2550, Losses(), false, Lost(41u));
            CommitLander();

            Assert.Equal(2550, EffectiveState.LastDamageUTLive(rec));
            Assert.Equal(new[] { 31u, 41u }, LostUids(rec, BaseEndUT, double.PositiveInfinity));
            Assert.Equal(new[] { 31u }, LostUids(rec, BaseEndUT, 2500));
            Assert.Equal(new[] { 41u }, LostUids(rec, 2500, 2550));
            Assert.Empty(LostUids(rec, BaseEndUT, 2499));
            Assert.Empty(LostUids(null, 0, 9000));
        }

        // One crash hits two ships, or one ship twice, in one instant; a second commit pass adds none.
        [Fact]
        public void HitsInOneInstant_AreRowsOfTheirOwn_AndNeverDoubled()
        {
            CommitBase();
            FlyLander();
            BaseHit(HitUT, Losses(), false, Lost(31u));
            BaseHit(HitUT, Losses(), false, Lost(41u));
            CommitLander();
            bool science = false;
            LedgerOrchestrator.OnRecordingCommitted(LanderRec, LanderStartUT, 2600, null, ref science);

            Assert.Equal(new[] { 31u, 41u }, DamageRows().Select(r => r.LostPartUids.Single()).OrderBy(u => u));
        }

        // ---------- no evidence that the ship is gone ----------

        [Fact]
        public void ADamagedShip_IsNotGone()
        {
            Recording rec = CommitBase();
            FlyLander();
            BaseHit();
            CommitLander();

            GameAction row = Assert.Single(DamageRows());
            Assert.True(RecoveredRecordingEvidence.IsVesselDamagedRow(row, BaseRec));
            Assert.False(RecoveredRecordingEvidence.IsVesselDestroyedRow(row, BaseRec));
            Assert.False(RecoveredRecordingEvidence.IsTerminatedByLedgerRow(rec, Ledger.Actions));
            Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.True(double.IsNaN(EffectiveState.EarliestVesselRemovalRowUTLive(rec)));
        }

        // The mirror of VesselDestroyedRowTests.AStalePutBackCopy_LeavesTheRestoredWorldAfterTheLoss.
        [Fact]
        public void ADamagedCopy_DoesNotLeaveTheRestoredWorld()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseHit();
            CommitLander();
            Assert.Single(DamageRows());
            ClearSpawnClaim(rec);
            List<Recording> all = RecordingStore.CollectAllCommittedRecordings();
            List<RecordingTree> trees = VesselNameStore.GatherTrees();
            var legsOf = RewindSpawnScope.BuildIdentityLegLookup(
                VesselNameStore.ResolveUniverse(trees, VesselNameStore.GatherLoose(trees)), all);
            var inventory = new RewindSpawnScope.RewindSaveInventory();
            inventory.KnownRecordingIds.Add(BaseRec);

            foreach (double landingUT in new[] { 2300.0, 2550.0 })
                Assert.Equal(
                    RewindSpawnScope.ClassifyStaleWorldVessel(SpawnPid, SpawnGuid, legsOf(SpawnPid, SpawnGuid), all,
                        landingUT, inventory, null, null, new List<GameAction>(), null).Verdict,
                    RewindSpawnScope.ClassifyStaleWorldVessel(SpawnPid, SpawnGuid, legsOf(SpawnPid, SpawnGuid), all,
                        landingUT, inventory, null, null, Ledger.Actions, null).Verdict);
        }

        [Fact]
        public void TheRow_MovesNoPool_AndIsNoTimelineEntryOfItsOwn()
        {
            Assert.True(TimelineBuilder.IsSpawnEvidenceOnlyActionType(GameActionType.VesselDamaged));
            Assert.False(LedgerOrchestrator.IsPoolOrWorldFirstRow(GameActionType.VesselDamaged));
            Assert.True(SupersedeCommit.IsLossRow(new GameAction { Type = GameActionType.VesselDamaged }));
        }

        // ---------- save and load ----------

        private static GameAction FullRow() => new GameAction
        {
            UT = 2500.125, Type = GameActionType.VesselDamaged, RecordingId = LanderRec, LostRecordingId = BaseRec,
            LostVesselGuid = LaunchGuid, RecoveredVesselPid = CraftPid, RecoveredVesselName = BaseName,
            CrewRespawns = true, CrewRespawnSeconds = 7200, LostCrew = Bill + "|" + Jeb,
            LostPartUids = new List<uint> { 31u, uint.MaxValue },
        };

        [Fact]
        public void TheRow_RoundTrips()
        {
            var parent = new ConfigNode("LEDGER");
            FullRow().SerializeInto(parent);
            ConfigNode node = parent.GetNode("GAME_ACTION");
            Assert.Equal("48", node.GetValue("type"));
            Assert.Equal(new[] { "31", "4294967295" }, node.GetValues("lostPart"));

            GameAction read = GameAction.DeserializeFrom(node);

            Assert.Equal(GameActionType.VesselDamaged, read.Type);
            Assert.Equal(new[] { 31u, uint.MaxValue }, read.LostPartUids);
            Assert.Equal(BaseRec, read.LostRecordingId);
            Assert.Equal(LaunchGuid, read.LostVesselGuid);
            Assert.Equal(CraftPid, read.RecoveredVesselPid);
            Assert.Equal(BaseName, read.RecoveredVesselName);
            Assert.True(read.CrewRespawns);
            Assert.Equal(7200, read.CrewRespawnSeconds);
            Assert.True(read.LosesKerbal(Jeb) && read.LosesKerbal(Bill));
        }

        // The event waits in the save for its flight's commit.
        [Fact]
        public void TheEvent_RoundTripsIntoTheRow()
        {
            GameStateEvent evt = GameStateEventConverter.BuildVesselDamagedEvent(HitUT, BaseRec, CraftPid,
                LaunchGuid, BaseName, new[] { 31u, 32u }, true, 7200, Bill);
            evt.recordingId = LanderRec;
            var node = new ConfigNode("GAME_STATE_EVENT");
            evt.SerializeInto(node);

            GameAction row = GameStateEventConverter.ConvertEvent(GameStateEvent.DeserializeFrom(node), LanderRec);

            Assert.Equal(GameActionType.VesselDamaged, row.Type);
            Assert.Equal(HitUT, row.UT);
            Assert.Equal(LanderRec, row.RecordingId);
            Assert.Equal(BaseRec, row.LostRecordingId);
            Assert.Equal(new[] { 31u, 32u }, row.LostPartUids);
            Assert.True(row.CrewRespawns);
            Assert.Equal(7200, row.CrewRespawnSeconds);
            Assert.True(row.LosesKerbal(Bill));
        }

        [Fact]
        public void AnEventThatNamesNoPart_IsNoRow()
        {
            GameStateEvent evt = GameStateEventConverter.BuildVesselDamagedEvent(
                HitUT, BaseRec, CraftPid, LaunchGuid, BaseName, new uint[0]);

            Assert.Null(GameStateEventConverter.ConvertEvent(evt, LanderRec));
            Assert.Contains(logLines, l => l.Contains("VesselDamaged event") && l.Contains("no lost part"));
        }

        // What a build that does not know the type does with the row, shown with a type this one does
        // not know: held as it stands, not recalculated, written back.
        [Fact]
        public void ABuildThatDoesNotKnowTheType_KeepsTheRowVerbatim()
        {
            var parent = new ConfigNode("LEDGER");
            FullRow().SerializeInto(parent);
            ConfigNode node = parent.GetNode("GAME_ACTION");
            node.SetValue("type", "9999");
            ConfigNode ledger = Ledger.BuildSaveNode();
            ledger.AddNode(node);

            Assert.True(Ledger.LoadFromNode(ledger));

            Assert.Empty(Ledger.Actions);
            ConfigNode saved = Assert.Single(Ledger.BuildSaveNode().GetNodes("GAME_ACTION"));
            Assert.Equal(
                node.values.Cast<ConfigNode.Value>().Select(v => v.name + "=" + v.value),
                saved.values.Cast<ConfigNode.Value>().Select(v => v.name + "=" + v.value));
        }

        // ---------- the flight that did it is not committed ----------

        [Fact]
        public void Revert_TakesTheDamageBack()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseHit(putBack: true);
            LanderAwaitsItsMerge();

            PendingTreeSlot.UnstashPendingTreeOnRevert();

            Assert.Empty(DamageRows());
            Assert.True(double.IsNaN(EffectiveState.LastDamageUTLive(rec)));
        }

        [Fact]
        public void Discard_TakesTheDamageBack()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseHit(putBack: true);
            LanderAwaitsItsMerge();
            Assert.True(AnyDamageEvent());

            TreeDiscardService.DiscardPendingTree();

            Assert.False(AnyDamageEvent());
            Assert.Empty(DamageRows());
            Assert.True(double.IsNaN(EffectiveState.LastDamageUTLive(rec)));
        }

        // ---------- nothing recording ----------

        [Fact]
        public void NothingRecording_WritesTheRowAtOnce_AndTheRevertPruneTakesItBack()
        {
            Recording rec = CommitBase();
            ParsekScenario.SetFlightEntryLedgerActionIdsForTesting(
                ParsekScenario.CollectLedgerActionIds(Ledger.Actions));
            FlyUnrecorded();
            BaseHit();

            GameAction row = Assert.Single(DamageRows());
            Assert.True(string.IsNullOrEmpty(row.RecordingId));
            Assert.Equal(HitUT, EffectiveState.LastDamageUTLive(rec));
            Assert.Contains(logLines, l => l.Contains("Recorded ship damaged:") && l.Contains("row, nothing recording"));

            ParsekScenario.PruneRevertedFlightLedgerRows(LanderStartUT, true, RevertKind.Launch);

            Assert.Empty(DamageRows());
            Assert.True(double.IsNaN(EffectiveState.LastDamageUTLive(rec)));
        }

        [Fact]
        public void NothingRecordingInAReFlySession_WritesNoRow()
        {
            CommitBase();
            ReFly("rec-other", "tree-other", 2450);
            FlyUnrecorded();
            BaseHit();

            Assert.Empty(DamageRows());
            Assert.Contains(logLines, l => l.Contains("Recorded ship damaged:") && l.Contains("no row: Re-Fly session"));
        }

        // ---------- Re-Fly ----------

        // While the lander is flown again its hit has not happened; one before the rewind point stands.
        [Theory]
        [InlineData(2450.0, false)]
        [InlineData(2550.0, true)]
        public void WhileTheFlightIsFlownAgain_OnlyAHitBeforeTheRewindPointCounts(double rewindUT, bool counts)
        {
            Recording rec = CommitBase();
            FlyLander();
            BaseHit();
            CommitLander();
            ReFly(LanderRec, RecordingStore.FindRecordingById(LanderRec).TreeId, rewindUT);

            Assert.Equal(counts ? HitUT : double.NaN, EffectiveState.LastDamageUTLive(rec));
            Assert.Equal(counts ? new[] { 31u, 32u } : new uint[0], LostUids(rec, BaseEndUT, 9000));
        }

        [Fact]
        public void AReFlyThatMisses_TakesTheDamageBack()
        {
            Recording rec = CommitBase();
            FlyLander();
            BaseHit();
            CommitLander();
            GameAction row = Assert.Single(DamageRows());
            ParsekScenario scenario = ReFly(LanderRec, RecordingStore.FindRecordingById(LanderRec).TreeId, 2450);

            SupersedeCommit.CommitTombstones(scenario.ActiveReFlySessionMarker,
                new List<string> { LanderRec }, "rec-fork", 2450, "2026-12-30T00:00:00Z", scenario);
            scenario.ActiveReFlySessionMarker = null;
            EffectiveState.ResetCachesForTesting();

            Assert.Contains(scenario.LedgerTombstones, t => t.ActionId == row.ActionId);
            Assert.True(double.IsNaN(EffectiveState.LastDamageUTLive(rec)));
            Assert.Empty(LostUids(rec, BaseEndUT, 9000));
        }

        // The damage is the crane's, which came down on the base while the player drove the rover.
        [Theory]
        [InlineData(CraneRec, false)]
        [InlineData(LanderRec, true)]
        public void TheDamageBelongsToTheShipThatHit(string flownAgain, bool damaged)
        {
            Recording rec = CommitBase();
            RecordingTree tree = FlyRoverAndCrane();
            BaseHit(HitUT, Losses((LanderRec, 40.0), (CraneRec, 1.5)), false, Lost(31u));
            CommitFlight(tree);
            Assert.Equal(CraneRec, Assert.Single(DamageRows()).RecordingId);

            ReFly(flownAgain, tree.Id, 2450);

            Assert.Equal(damaged, !double.IsNaN(EffectiveState.LastDamageUTLive(rec)));
        }

        [Fact]
        public void WhileTheFlightAwaitsItsMerge_TheDamageFollowsThatFlight()
        {
            CommitBase();
            RecordingTree tree = FlyRoverAndCrane();
            FlyUnrecorded();
            BaseHit();
            Assert.Empty(DamageRows());

            CommitFlight(tree);

            Assert.Equal(LanderRec, Assert.Single(DamageRows()).RecordingId);
        }

        // ---------- merge and cut ----------

        [Fact]
        public void OptimizerCutAndJoin_MoveTheDamageWithTheEnding()
        {
            CommitBase();
            FlyLander();
            BaseHit();
            CommitLander();

            Ledger.RetagActionsForSplitSecondHalf(BaseRec, "rec-second", 1500, out _);
            Assert.Equal("rec-second", DamageRows()[0].LostRecordingId);
            Ledger.RetagActionsForRecordingRewrite("rec-second", BaseRec);
            Assert.Equal(BaseRec, DamageRows()[0].LostRecordingId);
            Ledger.RetagActionsForSplitSecondHalf(LanderRec, "rec-lander-2", 2450, out _);
            Assert.Equal("rec-lander-2", DamageRows()[0].RecordingId);
        }

        // ---------- the crew ----------

        private const string Jeb = "Jebediah Kerman", Bill = "Bill Kerman", Val = "Valentina Kerman";

        private static void SetCrewRespawn(bool respawns, double seconds)
            => KerbalsModule.CrewRespawnPolicyProviderForTesting = (out bool r, out double s) =>
            {
                r = respawns;
                s = seconds;
                return true;
            };

        private static KerbalsModule.KerbalReservation HoldAt(double ut, string name)
        {
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(ut, "test");
            return LedgerOrchestrator.Kerbals.Reservations[name];
        }

        /// <summary>Jeb, Bill and Val in the base; Bill and Val are in the module that goes, and only
        /// Bill dies in it.</summary>
        private static void CrewedBaseIsHit()
        {
            Recording rec = CommitBase();
            rec.CrewEndStates = new Dictionary<string, KerbalEndState>
            {
                { Jeb, KerbalEndState.Aboard }, { Bill, KerbalEndState.Aboard }, { Val, KerbalEndState.Aboard },
            };
            int sequence = 0;
            foreach (string name in rec.CrewEndStates.Keys)
                Ledger.AddAction(new GameAction
                {
                    UT = 1000, Type = GameActionType.KerbalAssignment, RecordingId = BaseRec, KerbalName = name,
                    KerbalRole = "Pilot", StartUT = 1000, EndUT = (float)BaseEndUT,
                    KerbalEndStateField = KerbalEndState.Aboard, Sequence = ++sequence,
                });
            KerbalsModule.RosterLossProbeForTesting = name => name == Bill;
            LostParts module = Lost(31u);
            module.Vital.Add(31u);
            module.Crew.AddRange(new[] { Bill, Val });
            FlyLander();
            BaseHit(HitUT, Losses(), false, module);
            CommitLander();
        }

        [Fact]
        public void OnlyTheKerbalsTheRowNames_AreLost()
        {
            SetCrewRespawn(true, 7200);
            CrewedBaseIsHit();

            GameAction row = Assert.Single(DamageRows());
            Assert.True(row.LosesKerbal(Bill));
            Assert.False(row.LosesKerbal(Jeb) || row.LosesKerbal(Val));
            Assert.Equal(HitUT + 7200, HoldAt(2700, Bill).ReservedUntilUT, 3);
            Assert.True(KerbalsModule.IsLossHold(LedgerOrchestrator.Kerbals.Reservations[Bill]));
            foreach (string alive in new[] { Jeb, Val })
            {
                Assert.True(double.IsPositiveInfinity(LedgerOrchestrator.Kerbals.Reservations[alive].ReservedUntilUT));
                Assert.False(LedgerOrchestrator.Kerbals.Reservations[alive].IsPermanent);
            }
            HoldAt(HitUT + 7201, Bill);
            Assert.False(LedgerOrchestrator.Kerbals.IsReservedNow(Bill));
            Assert.True(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));
        }

        [Fact]
        public void WithRespawnOff_TheNamedKerbalIsLostForGood_AndNobodyElse()
        {
            SetCrewRespawn(false, 7200);
            CrewedBaseIsHit();

            Assert.True(HoldAt(1.0e7, Bill).IsPermanent);
            Assert.False(LedgerOrchestrator.Kerbals.Reservations[Jeb].IsPermanent);
        }

        // The base is lost later: that ends the holds of the others.
        [Fact]
        public void ALaterLossOfTheShip_ClosesTheOthers()
        {
            SetCrewRespawn(true, 7200);
            CrewedBaseIsHit();
            Ledger.AddAction(new GameAction
            {
                UT = 3000, Type = GameActionType.VesselDestroyed, LostRecordingId = BaseRec, LostVesselGuid = LaunchGuid,
                RecoveredVesselPid = CraftPid, RecoveredVesselName = BaseName, Sequence = 99,
                CrewRespawns = true, CrewRespawnSeconds = 100, LostCrew = Jeb,
            });

            Assert.Equal(3100, HoldAt(3050, Jeb).ReservedUntilUT, 3);
            Assert.Equal(HitUT + 7200, LedgerOrchestrator.Kerbals.Reservations[Bill].ReservedUntilUT, 3);
            Assert.False(LedgerOrchestrator.Kerbals.IsReservedNow(Val));
        }
    }
}
