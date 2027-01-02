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
            DamagedShips.ResetForTesting();
            RewindVesselHold.ResetForTesting();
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
            RewindVesselHold.ResetForTesting();
            VesselNameStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
            PutBackShips.ResetForTesting();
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
        private static void BaseDestroyed(bool putBack, double ut = LossUT, RecordedShipLosses losses = null)
            => ParsekScenario.NoteDepartureCore(
                putBack ? SpawnPid : CraftPid, putBack ? SpawnGuid : LaunchGuid, BaseName, "Base",
                UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: ut,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false, losses: losses);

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

        // ---------- the ship under another pid ----------

        // Parsek gives a ship it puts back a new pid and launch id, so a save can hold the first
        // ship when a copy was lost, or a copy when the first was. The row finds both, also when
        // a rewind has cleared the spawn pid and only the link row still names the copy.
        [Theory]
        [InlineData(true, false, false)]
        [InlineData(false, true, false)]
        [InlineData(false, true, true)]
        public void ALossHoldsTheShipInEverySave_WhicheverCopyWasLost(
            bool copyLost, bool saveHoldsCopy, bool spawnClaimCleared)
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: copyLost);
            CommitLander();
            if (spawnClaimCleared)
                ClearSpawnClaim(rec);

            ReFlyHoldEntry hold = Assert.Single(HoldsAfterRewindTo(
                2300, saveHoldsCopy ? SpawnPid : CraftPid, saveHoldsCopy ? SpawnGuid : LaunchGuid));

            Assert.Equal(LossUT, hold.FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceTerminated, hold.Evidence);
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Destroyed ship found by its recording: rec=" + BaseRec));
        }

        /// <summary>What a rewind leaves of a put-back copy: no spawn claim, only its link row.</summary>
        private static void ClearSpawnClaim(Recording rec)
        {
            VesselNameStore.AddLink(SpawnGuid, LaunchGuid, VesselIdentityLinkKind.Spawn, "test");
            rec.VesselSpawned = false;
            rec.SpawnedVesselPersistentId = 0;
        }

        // Another launch of the same craft carries the same pid and is another ship.
        [Fact]
        public void ALoss_NeverHoldsAnotherLaunchOfTheCraft()
        {
            CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: true);
            CommitLander();

            Assert.Empty(HoldsAfterRewindTo(2300, CraftPid, LanderGuid));
        }

        // The mirror in time: the save is from after the loss (another mission flown later, at an
        // earlier date, destroyed the base) and still holds the copy. It leaves the world.
        [Theory]
        [InlineData(2550.0, (int)RewindSpawnScope.StaleWorldVerdict.Left)]
        [InlineData(2300.0, (int)RewindSpawnScope.StaleWorldVerdict.LeftToHolds)]
        public void AStalePutBackCopy_LeavesTheRestoredWorldAfterTheLoss(double landingUT, int verdict)
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            BaseDestroyed(putBack: false);
            CommitLander();
            ClearSpawnClaim(rec);
            List<Recording> all = RecordingStore.CollectAllCommittedRecordings();
            List<RecordingTree> trees = VesselNameStore.GatherTrees();
            var legsOf = RewindSpawnScope.BuildIdentityLegLookup(
                VesselNameStore.ResolveUniverse(trees, VesselNameStore.GatherLoose(trees)), all);
            var inventory = new RewindSpawnScope.RewindSaveInventory();
            inventory.KnownRecordingIds.Add(BaseRec);

            RewindSpawnScope.StaleWorldDecision d = RewindSpawnScope.ClassifyStaleWorldVessel(
                SpawnPid, SpawnGuid, legsOf(SpawnPid, SpawnGuid), all, landingUT, inventory,
                null, null, Ledger.Actions, null);

            Assert.Equal((RewindSpawnScope.StaleWorldVerdict)verdict, d.Verdict);
        }

        // After a rewind the copy standing in the world has no spawn claim: its loss is still one.
        [Fact]
        public void ACopyWithNoSpawnClaimLeft_IsStillTheRecordedShip()
        {
            Recording rec = CommitBase(putBack: true);
            ClearSpawnClaim(rec);
            FlyLander();
            BaseDestroyed(putBack: true);
            CommitLander();

            Assert.Equal(BaseRec, Assert.Single(LossRows()).LostRecordingId);
        }

        // ---------- whose loss it is ----------

        private const string CraneRec = "rec-crane";
        private const string CraneDebrisRec = "rec-crane-debris";
        private const uint CranePid = 7171u;

        /// <summary>The player drives the rover (the live tag); the sky crane of the same flight
        /// is recorded in the background and sheds a piece of debris. Its tree is the uncommitted
        /// one Parsek asks for a tag's flight.</summary>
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

        private static RecordedShipLosses Losses(params (string recordingId, double metres)[] near)
            => new RecordedShipLosses { ShipsNear = pid => near.ToList(), AnyPartStands = parts => false };

        // The crane comes down on the base while the player drives the rover 40 m away. Flying the
        // crane again takes the loss back; flying the rover again does not.
        [Theory]
        [InlineData(CraneRec, false)]
        [InlineData(LanderRec, true)]
        public void TheLossBelongsToTheShipThatHit_NotToTheOneThePlayerControls(string flownAgain, bool lost)
        {
            Recording rec = CommitBase(putBack: false);
            RecordingTree tree = FlyRoverAndCrane();
            BaseDestroyed(putBack: false, losses: Losses((LanderRec, 40.0), (CraneRec, 1.5)));
            CommitFlight(tree);
            Assert.Equal(CraneRec, Assert.Single(LossRows()).RecordingId);

            ParsekScenario scenario = ReFly(flownAgain, tree.Id, 2450);
            Assert.Equal(lost, EffectiveState.IsTerminatedByLedgerRowLive(rec));
            SupersedeCommit.CommitTombstones(scenario.ActiveReFlySessionMarker,
                new List<string> { flownAgain }, "rec-fork", 2450, "2026-12-23T00:00:00Z", scenario);
            scenario.ActiveReFlySessionMarker = null;
            EffectiveState.ResetCachesForTesting();

            Assert.Equal(lost, EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.Equal(lost ? 1 : 0, HoldsAfterRewindTo(2300, CraftPid, LaunchGuid).Count);
        }

        // The crane broke up first, 2 m from the base; the rover stands 40 m away.
        [Theory]
        [InlineData(3.0, CraneRec)]
        [InlineData(11.0, LanderRec)]
        public void AShipThatBrokeUpSecondsAgo_CountsWithItsLastDistance(double secondsAgo, string tag)
        {
            CommitBase(putBack: false);
            RecordingTree tree = FlyRoverAndCrane();
            RecordedShipLosses losses = Losses((LanderRec, 40.0));
            losses.NoteOwnShipEnded(CraneRec, LossUT - secondsAgo,
                new Dictionary<uint, double> { { CraftPid, 2.0 }, { 999u, 0.1 } });
            BaseDestroyed(putBack: false, losses: losses);
            CommitFlight(tree);

            Assert.Equal(tag, Assert.Single(LossRows()).RecordingId);
        }

        [Fact]
        public void PickCause_IsTheNearestInRange()
        {
            Assert.Equal("b", RecordedShipLosses.PickCause(new[] { ("a", 12.0), ("b", 3.0), ("c", 299.0) }).recordingId);
            Assert.Equal("a", RecordedShipLosses.PickCause(new[] { ("a", 300.0) }).recordingId);
            Assert.Null(RecordedShipLosses.PickCause(new[] { ("a", 300.1), ((string)null, 1.0), ("b", double.NaN) }).recordingId);
            Assert.Null(RecordedShipLosses.PickCause(null).recordingId);
        }

        // Debris is the ship's it broke off: a Re-Fly of that ship decides again what it hits.
        [Fact]
        public void DebrisCountsAsTheShipItBrokeOff()
        {
            RecordingTree tree = FlyRoverAndCrane();

            Assert.Equal(CraneRec, RecordedShipLosses.ShipRecordingOf(tree, CraneDebrisRec));
            Assert.Equal(CraneRec, RecordedShipLosses.ShipRecordingOf(tree, CraneRec));
            Assert.Equal(LanderRec, RecordedShipLosses.ShipRecordingOf(tree, LanderRec));
        }

        [Fact]
        public void NoShipNear_OrAShipOfACommittedFlight_LeavesTheLossToThePlayersOwn()
        {
            CommitBase(putBack: false);
            RecordingTree tree = FlyRoverAndCrane();
            BaseDestroyed(putBack: false, losses: Losses((CraneRec, 900.0), (BaseRec, 1.0)));
            CommitFlight(tree);

            Assert.Equal(LanderRec, Assert.Single(LossRows()).RecordingId);
        }

        // The optimizer's cut and join move the tag like any other row's, also for a loss after
        // the end of the ship that caused it.
        [Fact]
        public void OptimizerCutAndJoin_MoveTheFlightThatDidIt()
        {
            CommitBase(putBack: false);
            RecordingTree tree = FlyRoverAndCrane();
            BaseDestroyed(putBack: false, losses: Losses((CraneRec, 1.5)));
            CommitFlight(tree);

            Ledger.RetagActionsForSplitSecondHalf(CraneRec, "rec-crane-2", 2450, out _);
            Assert.Equal("rec-crane-2", LossRows()[0].RecordingId);
            Ledger.RetagActionsForRecordingRewrite("rec-crane-2", CraneRec);
            Assert.Equal(CraneRec, LossRows()[0].RecordingId);
        }

        // The flown ship is gone and its tree awaits the merge; what is left of it fells the base.
        [Theory]
        [InlineData(null, true)]
        [InlineData(null, false)]
        [InlineData(CraneRec, true)]
        public void ALossWhileTheFlightAwaitsItsMerge_FollowsThatFlight(string nearest, bool commit)
        {
            Recording rec = CommitBase(putBack: false);
            RecordingTree tree = FlyRoverAndCrane();
            FlyUnrecorded();
            BaseDestroyed(putBack: false, losses: nearest == null ? null : Losses((nearest, 5.0)));

            Assert.Empty(LossRows());
            if (!commit)
            {
                TreeDiscardService.DiscardPendingTree();
                Assert.Empty(LossRows());
                Assert.DoesNotContain(GameStateStore.Events, e => e.eventType == GameStateEventType.VesselDestroyed);
                Assert.False(EffectiveState.IsTerminatedByLedgerRowLive(rec));
                return;
            }
            CommitFlight(tree);
            Assert.Equal(nearest ?? LanderRec, Assert.Single(LossRows()).RecordingId);
        }

        // ---------- damaged, not lost ----------

        private const uint HabitatPart = 31u;
        private const uint HabitatPid = 880u;

        /// <summary>The base's root part dies: stock has split its children off first, the crewed
        /// habitat among them.</summary>
        private static RecordedShipLosses HabitatSplitOff(HashSet<uint> standing)
        {
            var losses = new RecordedShipLosses
            {
                ShipsNear = pid => new List<(string recordingId, double metres)>
                    { (LanderRec, 3.0), (CraneRec, pid == HabitatPid ? 1.0 : 50.0) },
                AnyPartStands = parts => parts.Any(standing.Contains),
            };
            losses.NotePieceSplit(SpawnPid, 881u, new uint[0]);
            losses.NotePieceSplit(SpawnPid, HabitatPid, new[] { HabitatPart });
            return losses;
        }

        [Fact]
        public void AShipWhoseCrewedPieceStands_IsDamagedNotLost_AndLostWithItsLastPiece()
        {
            Recording rec = CommitBase(putBack: true);
            RecordingTree tree = FlyRoverAndCrane();
            var standing = new HashSet<uint> { HabitatPart };
            RecordedShipLosses losses = HabitatSplitOff(standing);
            BaseDestroyed(putBack: true, losses: losses);

            losses.SettleDamagedShips(2510, ParsekScenario.NoteDamagedShipLost);
            Assert.DoesNotContain(GameStateStore.Events, e => e.eventType == GameStateEventType.VesselDestroyed);
            Assert.Contains(logLines, l => l.Contains("Recorded ship destroyed: pid=" + SpawnPid)
                && l.Contains("not noted: damaged only, a piece with crew or a command part stands"));

            // A piece of the piece breaks away first, then the habitat goes, the crane beside it.
            losses.NotePieceSplit(HabitatPid, 882u, new[] { HabitatPart });
            losses.NotePieceEnding(HabitatPid, 2520);
            standing.Clear();
            losses.SettleDamagedShips(2520, ParsekScenario.NoteDamagedShipLost);
            losses.SettleDamagedShips(2521, ParsekScenario.NoteDamagedShipLost);
            CommitFlight(tree);

            GameAction row = Assert.Single(LossRows());
            Assert.Equal(2520, row.UT);
            Assert.Equal(BaseRec, row.LostRecordingId);
            Assert.Equal(SpawnPid, row.RecoveredVesselPid);
            Assert.Equal(CraneRec, row.RecordingId);
            Assert.True(EffectiveState.IsTerminatedByLedgerRowLive(rec));
        }

        [Fact]
        public void APutBackShipWhosePieceStands_IsNotPutBackBesideIt()
        {
            Recording rec = CommitBase(putBack: true);
            FlyLander();
            ParsekPlaybackPolicy policy = NewPolicy();
            var standing = new HashSet<uint> { HabitatPart };
            policy.ShipLosses.AnyPartStands = parts => parts.Any(standing.Contains);
            policy.ShipLosses.ShipsNear = pid => new List<(string recordingId, double metres)>();
            policy.ShipLosses.NotePieceSplit(SpawnPid, HabitatPid, new[] { HabitatPart });
            BaseDestroyed(putBack: true, losses: policy.ShipLosses);

            policy.RunSpawnDeathChecks();

            Assert.True(rec.VesselSpawned);
            Assert.Equal(0, rec.SpawnDeathCount);
            Assert.Contains(logLines, l => l.Contains("[Policy]") && l.Contains("Spawned vessel damaged:")
                && l.Contains("spawn claim kept, no respawn"));
        }

        /// <summary>The base's root part died in an earlier flight, its habitat stands, and the
        /// game has been saved and loaded since: a new flight scene, or none.</summary>
        private static void DamagedInAnEarlierFlight()
        {
            FlyUnrecorded();
            BaseDestroyed(putBack: true, losses: HabitatSplitOff(new HashSet<uint> { HabitatPart }));
            var saved = new ConfigNode("SCENARIO");
            Assert.Equal(1, DamagedShips.SaveInto(saved));
            DamagedShips.ResetForTesting();
            DamagedShips.Replace(DamagedShips.LoadFrom(saved), "test");
            Assert.Empty(LossRows());
        }

        // Red before the fix: the damage was forgotten with the flight scene and no loss was written.
        [Fact]
        public void TheLastPieceDestroyedInALaterFlight_IsTheLossOfTheShip()
        {
            Recording rec = CommitBase(putBack: true);
            DamagedInAnEarlierFlight();
            RecordingTree tree = FlyRoverAndCrane();
            var standing = new HashSet<uint> { HabitatPart };
            var losses = new RecordedShipLosses
            {
                ShipsNear = pid => new List<(string recordingId, double metres)> { (LanderRec, 40.0), (CraneRec, 2.0) },
                AnyPartStands = parts => parts.Any(standing.Contains),
            };

            losses.SettleDamagedShips(2505, ParsekScenario.NoteDamagedShipLost);
            Assert.DoesNotContain(GameStateStore.Events, e => e.eventType == GameStateEventType.VesselDestroyed);

            losses.JoinByParts(HabitatPid, new[] { 5u, HabitatPart });
            losses.NotePieceEnding(HabitatPid, 2510);
            standing.Clear();
            losses.SettleDamagedShips(2510, ParsekScenario.NoteDamagedShipLost);
            losses.SettleDamagedShips(2511, ParsekScenario.NoteDamagedShipLost);
            CommitFlight(tree);

            GameAction row = Assert.Single(LossRows());
            Assert.Equal(2510, row.UT);
            Assert.Equal(BaseRec, row.LostRecordingId);
            Assert.Equal(CraneRec, row.RecordingId);
            Assert.True(EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.False(DamagedShips.Any);
        }

        // Nobody is left on it and nothing commands it, whichever way the last piece went.
        [Theory]
        [InlineData(UnrecordedDepartures.KindDestroyed)]
        [InlineData(UnrecordedDepartures.KindTerminated)]
        [InlineData(UnrecordedDepartures.KindRecovered)]
        public void TheLastPieceLeavingOutsideFlight_IsTheLossOfTheShip(string kind)
        {
            Recording rec = CommitBase(putBack: true);
            DamagedInAnEarlierFlight();

            PieceLeavesOutsideFlight(999u, kind, 2600, (parts, leaving) => true);
            Assert.Empty(LossRows());

            // The leaving vessel is still in the world's list when stock tells of it.
            PieceLeavesOutsideFlight(HabitatPid, kind, 2700, (parts, leaving) => leaving != HabitatPid);

            Assert.Equal(2700, Assert.Single(LossRows()).UT);
            Assert.True(EffectiveState.IsTerminatedByLedgerRowLive(rec));
        }

        // Every launch of one craft file carries the pid of the file. Red before the fix: the second
        // base was "damaged only" while the first one's piece stood, and came back after a rewind.
        [Fact]
        public void AnotherLaunchOfTheSameCraft_IsLost_ThoughAPieceOfTheFirstStands()
        {
            const string secondGuid = "99999999999999999999999999999999";
            DamagedShips.Add(new DamagedShip
            {
                Pid = CraftPid, Guid = LaunchGuid, Name = BaseName, PiecesOf = CraftPid, Parts = { HabitatPart },
            });
            RecordingStore.AddRecordingWithTreeForTesting(
                Landed("rec-base-2", "Mun Base 2", CraftPid, secondGuid, 2100, 2200));
            FlyLander();
            RecordedShipLosses losses = Losses();
            losses.AnyPartStands = parts => parts.Contains(HabitatPart);

            ParsekScenario.NoteDepartureCore(CraftPid, secondGuid, "Mun Base 2", "Base",
                UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: LossUT,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false, losses: losses);
            CommitLander();

            Assert.Equal("rec-base-2", Assert.Single(LossRows()).LostRecordingId);
            Assert.True(losses.PieceStands(CraftPid, LaunchGuid));
            DamagedShips.Add(new DamagedShip { Pid = CraftPid, Guid = secondGuid, Parts = { 1u } });
            Assert.Equal(2, DamagedShips.Rows.Count);
        }

        // Clearing the launch pad from the VAB: no vessel is in the world there, only the saved ones.
        [Fact]
        public void InTheEditor_ThePieceIsLookedForInTheSavedShips()
        {
            ProtoVessel Saved(uint pid, uint part)
            {
                var pv = (ProtoVessel)FormatterServices.GetUninitializedObject(typeof(ProtoVessel));
                var pps = (ProtoPartSnapshot)FormatterServices.GetUninitializedObject(typeof(ProtoPartSnapshot));
                pps.flightID = part;
                pv.persistentId = pid;
                pv.protoPartSnapshots = new List<ProtoPartSnapshot> { pps };
                return pv;
            }
            var world = new List<ProtoVessel> { Saved(1u, 5u), Saved(HabitatPid, HabitatPart) };

            Assert.True(DamagedShips.AnyPartStandsIn(world, new[] { HabitatPart }, 1u));
            Assert.False(DamagedShips.AnyPartStandsIn(world, new[] { HabitatPart }, HabitatPid));
            Assert.True(DamagedShips.AnyPartStandsIn(null, new[] { HabitatPart }, 1u));
        }

        // ---------- a rewind to between the damage and the loss ----------

        private const string HabitatGuid = "55555555555555555555555555555555";

        /// <summary>The base, damaged at 2500 with its habitat standing on, is lost with it at 2700.</summary>
        private static void HabitatDestroyedToo()
        {
            CommitBase(putBack: true);
            DamagedInAnEarlierFlight();
            PieceLeavesOutsideFlight(HabitatPid, UnrecordedDepartures.KindDestroyed, 2700, (parts, leaving) => false);
            Assert.Equal(2700, Assert.Single(LossRows()).UT);
            // The landed save's own row: the habitat stands in it.
            DamagedShips.Add(new DamagedShip
            {
                Pid = SpawnPid, Guid = SpawnGuid, Name = BaseName, PiecesOf = SpawnPid, Parts = { HabitatPart },
            });
        }

        private static ConfigNode Habitat(params (uint uid, bool command)[] others)
        {
            var vessel = new ConfigNode("VESSEL");
            vessel.AddValue("pid", HabitatGuid);
            vessel.AddValue("persistentId", HabitatPid.ToString());
            foreach ((uint uid, bool command) in new[] { (HabitatPart, true) }.Concat(others))
            {
                ConfigNode part = vessel.AddNode("PART");
                part.AddValue("uid", uid.ToString());
                if (command)
                    part.AddNode("MODULE").AddValue("name", "ModuleCommand");
            }
            return vessel;
        }

        private static List<ReFlyHoldEntry> HabitatHolds(double landingUT, ConfigNode habitat)
        {
            var hold = new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry { Pid = HabitatPid, LaunchGuid = HabitatGuid }, Snapshot = habitat,
            };
            var world = RewindVesselHold.BuildCarriedWorld(new[] { hold }, out _,
                out Dictionary<uint, ReFlyInvokeHold.RootPartWitness> rootParts);
            return ParsekScenario.ScanCommittedFutureUses(
                world, null, rootParts, RecordingStore.CommittedTrees, null,
                EffectiveState.ComputeERS(), EffectiveState.ComputeELS(), null, landingUT,
                null, null, out _).FutureEntries;
        }

        // Red before the fix: nothing said that the habitat is the lost ship's, so a hulk of it that outlived
        // the loss kept the whole habitat standing for good.
        [Theory]
        [InlineData(2600.0, 1)]
        [InlineData(2800.0, 0)]
        public void ThePieceOfAShipLostLater_IsHeldUntilTheLoss(double landingUT, int held)
        {
            HabitatDestroyedToo();

            List<ReFlyHoldEntry> holds = HabitatHolds(landingUT, Habitat((99u, false)));

            Assert.Equal(held, holds.Count);
            if (held == 0)
                return;
            Assert.Equal(2700, holds[0].FirstClaimUT);
            Assert.Equal(ReFlyInvokeHold.EvidenceTerminated, holds[0].Evidence);
            Assert.Contains(logLines, l => l.Contains("[RewindHold]")
                && l.Contains("Piece of a ship that is lost later: piece pid=" + HabitatPid));
        }

        // A tug docked to the piece stands on without it, so the two are not taken out of the world together.
        [Fact]
        public void APieceWithAnotherShipDockedToIt_IsNotHeld()
        {
            HabitatDestroyedToo();
            Assert.Empty(HabitatHolds(2600, Habitat((99u, true))));
        }

        // Red before the fix: with the habitat held as a ghost no part of it stands, which read as the loss of the
        // base at the landing, and once more when the hold ended.
        [Fact]
        public void WhileThePieceIsHeld_TheShipIsNotLostAgain()
        {
            HabitatDestroyedToo();
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
            {
                new RewindVesselHold.Hold { Entry = HabitatHolds(2600, Habitat())[0], Snapshot = Habitat(), HeldAtUT = 2600 },
            }, "test");
            double now = 2601;
            var losses = new RecordedShipLosses
            {
                ShipsNear = pid => new List<(string recordingId, double metres)>(),
                AnyPartStands = parts => RewindVesselHold.AnyPartWaits(parts, now),
            };

            losses.SettleDamagedShips(now, ParsekScenario.NoteDamagedShipLost);
            Assert.True(DamagedShips.Any);
            now = 2700.1;
            losses.SettleDamagedShips(now, ParsekScenario.NoteDamagedShipLost);

            Assert.False(DamagedShips.Any);
            Assert.Equal(2700, Assert.Single(LossRows()).UT);
            Assert.Contains(logLines, l => l.Contains("its last piece") && l.Contains("not noted: its loss is saved already"));
        }

        // A rescue out of the piece holds it too, and no loss is saved ahead: the held piece itself says it stands.
        [Fact]
        public void APieceHeldForAnotherReason_StandsToo()
        {
            CommitBase(putBack: true);
            DamagedInAnEarlierFlight();
            ReFlyHoldEntry entry = new ReFlyHoldEntry { Pid = HabitatPid, LaunchGuid = HabitatGuid, FirstClaimUT = 2650 };
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
                { new RewindVesselHold.Hold { Entry = entry, Snapshot = Habitat(), HeldAtUT = 2600 } }, "test");

            Assert.True(RewindVesselHold.AnyPartWaits(new[] { HabitatPart }, 2649));
            Assert.False(RewindVesselHold.AnyPartWaits(new[] { HabitatPart }, 2650));
            Assert.False(RewindVesselHold.AnyPartWaits(new[] { HabitatPart + 1 }, 2649));
        }

        // Red before the fix: a saved flight takes the piece over before the loss, so nothing holds it any more.
        [Fact]
        public void APieceASavedFlightFliesBeforeTheLoss_TheShipIsNotLostTwice()
        {
            HabitatDestroyedToo();
            RecordingStore.AddRecordingWithTreeForTesting(Landed("rec-hab", "Hab", HabitatPid, HabitatGuid, 2620, 2640));
            EffectiveState.ResetCachesForTesting();
            Assert.Equal(2620, HabitatHolds(2600, Habitat())[0].FirstClaimUT);

            DamagedShips.Settle(2621, parts => false, ParsekScenario.NoteDamagedShipLost);
            Assert.True(DamagedShips.Any);
            DamagedShips.Settle(2700.1, parts => false, ParsekScenario.NoteDamagedShipLost);

            Assert.False(DamagedShips.Any);
            Assert.Equal(2700, Assert.Single(LossRows()).UT);
        }

        // Red before the fix: a piece recovered at 2650 was held until the whole ship's loss at 2700.
        [Fact]
        public void APieceThatLeftBeforeTheLoss_KeepsItsOwnDate()
        {
            HabitatDestroyedToo();
            UnrecordedDepartures.Record(new UnrecordedDepartures.Entry
            {
                Pid = HabitatPid, Guid = HabitatGuid, Name = "Hab", UT = 2650, Kind = UnrecordedDepartures.KindRecovered,
            });

            Assert.Empty(HabitatHolds(2600, Habitat()));
            UnrecordedWorldVessels.DepartureDecision own = Assert.Single(UnrecordedWorldVessels.ResolveDeparturePlan(
                new List<(uint, string)> { (HabitatPid, HabitatGuid) }, null, 2600,
                UnrecordedDepartures.Entries, ParsekScenario.BuildLiveRecordedPredicate(), "test"));
            Assert.Equal(2650, own.Departure.UT);
            Assert.Equal(UnrecordedWorldVessels.DepartureVerdict.HoldUntilDeparture, own.Verdict);
        }

        [Fact]
        public void TheNextUseOfAHeldPiece_IsTheLossOfItsShip()
        {
            HabitatDestroyedToo();
            var hold = new RewindVesselHold.Hold
            {
                Entry = new ReFlyHoldEntry
                {
                    Pid = HabitatPid, LaunchGuid = HabitatGuid, FirstClaimUT = 2620, Evidence = ReFlyInvokeHold.EvidenceRescue,
                },
                Snapshot = Habitat(),
            };
            Assert.Equal(2700, ParsekScenario.NextUseOfHeldShip(hold, 2620).FirstClaimUT);
        }

        /// <summary>The copy pass over the piece as it stood at the rewind: without its command part.</summary>
        private static UnrecordedWorldVessels.CopyPlan PlanCopyOfTheWreck(IReadOnlyList<(uint, string)> held)
        {
            ConfigNode wreck = Habitat();
            wreck.RemoveNodes("PART");
            wreck.AddNode("PART").AddValue("uid", "99");
            wreck.AddValue("name", "Hab");
            wreck.AddValue("type", "Probe");
            wreck.AddValue("sit", "LANDED");
            wreck.AddValue("lct", "2500");
            return UnrecordedWorldVessels.ResolveCopyPlan(
                new[] { CapturedWorldVessel.FromVesselNode(wreck, isGhost: false) }, new (uint, string)[0], 2600,
                ParsekScenario.BuildLiveRecordedPredicate(), null, n => UnrecordedWorldVessels.CrewFact.Free,
                n => false, "test", held: held);
        }

        // Red before the fix: the wreck that stood when the player rewound is the held piece under the same
        // number, and no recording is of it, so it was copied back as a real ship beside the held one.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheWreckOfAHeldPiece_IsNotCopiedBack(bool heldByReFly)
        {
            HabitatDestroyedToo();
            ReFlyHoldEntry entry = Assert.Single(HabitatHolds(2600, Habitat((99u, false))));
            if (heldByReFly)
                ParsekScenario.SetInstanceForTesting(new ParsekScenario
                {
                    ActiveReFlySessionMarker = new ReFlySessionMarker { InvokeHolds = new List<ReFlyHoldEntry> { entry } },
                });
            else
                RewindVesselHold.Replace(new List<RewindVesselHold.Hold>
                    { new RewindVesselHold.Hold { Entry = entry, Snapshot = Habitat(), HeldAtUT = 2600 } }, "test");
            UnrecordedWorldVessels.CopyVerdict Verdict(IReadOnlyList<(uint, string)> held)
                => Assert.Single(PlanCopyOfTheWreck(held).Decisions).Verdict;

            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.Held, Verdict(ParsekScenario.CollectHeldShips()));
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack, Verdict(null));
            // Another launch of the same craft is another ship.
            Assert.Equal(UnrecordedWorldVessels.CopyVerdict.BringBack,
                Verdict(new[] { (HabitatPid, "66666666666666666666666666666666") }));
        }

        // Lane CI-22 before its flight: its patterns against the lines the shipped code writes.
        [Fact]
        public void Lane_ThePatternsOfTheHeldPieceReadTheseLines()
        {
            HabitatDestroyedToo();
            ReFlyHoldEntry entry = HabitatHolds(2600, Habitat())[0];
            var hold = new RewindVesselHold.Hold { Entry = entry, VesselName = "Ore Depot", Snapshot = Habitat() };
            RewindVesselHold.Replace(new List<RewindVesselHold.Hold> { hold }, "test");
            string rewound = string.Join("\n", logLines) + "\n" + RewindVesselHold.FormatHeldLine(hold)
                + "\n" + ParsekScenario.FormatCopySummary(PlanCopyOfTheWreck(ParsekScenario.CollectHeldShips()), 0, 0, 2600,
                    RewindSpawnScope.RestoredWorldContextPlainRewind);
            logLines.Clear();
            ParsekScenario.NoteDamagedShipLost(DamagedShips.Rows.Single(), 2700.1);
            string log = "MISSIONMARK label=ci22-damaged-" + HabitatPid + " \nMISSIONMARK label=ci22-rewind \n" + rewound
                + "\nMISSIONMARK label=ci22-rewound \n"
                + ClaimedVesselHoldGhost.BuildShownMessage(HabitatPid, "Ore Depot", 0, true, "Kerbin", 24, 2700, 2601)
                + "\nMISSIONMARK label=ci22-waits \n" + string.Join("\n", logLines) + "\n"
                + ClaimedVesselHoldGhost.BuildReleasedMessage(HabitatPid, "Ore Depot", "claimed", 2601, 2700)
                + "\nMISSIONMARK label=ci22-end \n";
            // The lane's ship and clock.
            log = log.Replace(BaseRec, "0123456789abcdef0123456789abcdef").Replace("pid=" + SpawnPid, "pid=110406740")
                .Replace("2700.", "148.");
            string[] gates = DepartureTurnLaneSyncTests.Patterns(
                    DepartureTurnLaneSyncTests.ReadSpec("CI-22-held-piece-of-a-base-lost-later.toml"), "required")
                .Where(p => p.Contains("ci22-rewind ") || p.Contains("ci22-rewound ") || p.Contains("ci22-waits "))
                .Where(p => !p.Contains("ci22-last-piece")).ToArray();
            Assert.Equal(6, gates.Length);
            Assert.All(gates, p => Assert.Matches(new System.Text.RegularExpressions.Regex(p), log));
        }

        private static void PieceLeavesOutsideFlight(
            uint pid, string kind, double ut, Func<ICollection<uint>, uint, bool> anyPartStands)
            => ParsekScenario.NoteDepartureCore(pid, "55555555555555555555555555555555", BaseName, "Ship", kind, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: ut,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false, anyPartStands: anyPartStands);

        // Red before the fix: the next flight read the base as dead of its spawn and put it back
        // beside its own habitat; so did a rewind to after the damage, which clears the claim.
        [Fact]
        public void AShipDamagedInAnEarlierFlight_IsNotPutBackBesideItsPiece()
        {
            Recording rec = CommitBase(putBack: true);
            DamagedInAnEarlierFlight();
            ParsekPlaybackPolicy policy = NewPolicy();
            policy.ShipLosses.AnyPartStands = parts => parts.Contains(HabitatPart);

            policy.RunSpawnDeathChecks();

            Assert.True(rec.VesselSpawned);
            Assert.Equal(0, rec.SpawnDeathCount);

            ClearSpawnClaim(rec);
            rec.SpawnedVesselPersistentId = 0;
            (bool needsSpawn, string reason) = GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, 2700, null);
            Assert.False(needsSpawn);
            Assert.Equal(GhostPlaybackLogic.DamagedShipSpawnReason, reason);
            DamagedShips.ResetForTesting();
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtKscEnd(rec, 2700, null).needsSpawn);
        }

        [Fact]
        public void TheDamagedShips_BelongToTheSaveThatHoldsTheirPieces()
        {
            foreach (LoadKind kind in Enum.GetValues(typeof(LoadKind)))
                Assert.Equal(LoadReconcileAction.Save,
                    LoadReconcilePolicy.Decide(kind, LoadStateCategory.DamagedShips).Action);

            CommitBase(putBack: true);
            DamagedInAnEarlierFlight();
            ConfigNode Node(bool damaged)
            {
                var n = new ConfigNode("SCENARIO");
                n.AddValue("name", nameof(ParsekScenario));
                if (damaged) DamagedShips.SaveInto(n);
                return n;
            }
            ConfigNode landed = Node(damaged: true);
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(landed, Node(damaged: false)));
            Assert.Equal(new[] { HabitatPart }, DamagedShips.LoadFrom(landed).Single().Parts);
            ConfigNode whole = Node(damaged: false);
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(whole, Node(damaged: true)));
            Assert.Empty(DamagedShips.LoadFrom(whole));
        }

        [Fact]
        public void AnUnreadableDamagedShip_IsSkipped()
        {
            var n = new ConfigNode("SCENARIO");
            ConfigNode root = n.AddNode(DamagedShips.NodeName);
            root.AddNode(DamagedShips.RowName).AddValue("pid", "x");
            Assert.Empty(DamagedShips.LoadFrom(n));
            Assert.Contains(logLines, l => l.Contains("[RestoredWorld]") && l.Contains("Damaged ships: skipped 1"));
        }

        // Outside flight: no flight watched the ship stand, so the moment it was put back decides.
        // Red before the fix: every such loss read as a spawn death.
        [Theory]
        [InlineData(4.0, 200, false)]    // within 5 s
        [InlineData(500.0, 26, false)]   // in time warp, at stock's first check
        [InlineData(500.0, 200, true)]   // later
        [InlineData(-100.0, 200, true)]  // the clock was turned back by a load meanwhile
        public void OutsideFlight_APutBackShipLostLater_IsLostForGood(double seconds, int frames, bool lost)
        {
            Recording rec = CommitBase(putBack: true);
            int frame = 1000;
            PutBackShips.FrameForTesting = () => frame;
            PutBackShips.Note(SpawnPid, LossUT - seconds);
            frame += frames;

            BaseDestroyedOutsideFlight();

            Assert.Equal(lost ? 1 : 0, LossRows().Count());
            Assert.Equal(lost, EffectiveState.IsTerminatedByLedgerRowLive(rec));
            Assert.Contains(logLines, l => l.Contains("Recorded ship destroyed:")
                && l.Contains(lost ? "row, nothing recording" : "not noted: spawn death"));
        }

        // Put back before the last game start or in an earlier flight: it has stood since.
        [Fact]
        public void OutsideFlight_AShipPutBackLongAgo_IsLostForGood()
        {
            CommitBase(putBack: true);
            PutBackShips.FrameForTesting = () => 1000;

            BaseDestroyedOutsideFlight();

            Assert.Equal(BaseRec, Assert.Single(LossRows()).LostRecordingId);
        }

        [Fact]
        public void PutBackShips_ForgetsAShipThatStands()
        {
            int frame = 1000;
            PutBackShips.FrameForTesting = () => frame;
            PutBackShips.Note(1u, 100);
            frame += PutBackShips.FirstKillCheckFrames + 1;
            PutBackShips.Note(2u, 200);

            Assert.False(PutBackShips.IsFresh(1u, 101)); // dropped, though 1 s after its put-back
            Assert.True(PutBackShips.IsFresh(2u, 201));
        }

        private static void BaseDestroyedOutsideFlight()
            => ParsekScenario.NoteDepartureCore(SpawnPid, SpawnGuid, BaseName, "Base",
                UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: LossUT,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false,
                isFreshSpawn: PutBackShips.IsFresh);

        // Stock's order in one crash: pieces with nobody and no command part, or a crewed one that
        // is gone again before the root part dies.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AShipThatBreaksUpIntoDeadPieces_IsLostAtOnce(bool shortLivedCrewedPiece)
        {
            CommitBase(putBack: false);
            FlyLander();
            RecordedShipLosses losses = Losses();
            losses.NotePieceSplit(CraftPid, 881u, new uint[0]);
            if (shortLivedCrewedPiece)
                losses.NotePieceSplit(CraftPid, HabitatPid, new[] { HabitatPart });
            BaseDestroyed(putBack: false, losses: losses);
            CommitLander();

            Assert.Equal(LossUT, Assert.Single(LossRows()).UT);
        }

        // The live half no unit test can reach: the flight tells the losses of every piece that
        // comes off and of every ship that ends, the latter before its own loss is judged.
        [Fact]
        public void TheFlightFeedsTheLosses()
        {
            string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek");
            string flight = SourceScanText.StripCSharpComments(ParsekFlightSourceFiles.ReadAll(dir));
            int split = flight.IndexOf("void OnDecoupleNewVesselForPostSwitchWatch(", StringComparison.Ordinal);
            Assert.True(split >= 0 && flight.IndexOf(
                "policy?.ShipLosses.NotePieceSplit(originalVessel, newVessel);", split, StringComparison.Ordinal) > split);
            int handler = flight.IndexOf("void OnVesselWillDestroy(Vessel v)", StringComparison.Ordinal);
            int ending = flight.IndexOf("policy?.ShipLosses.NoteVesselEnding(v);", handler, StringComparison.Ordinal);
            int loss = flight.IndexOf("ParsekScenario.NoteUnrecordedVesselDestroyed(v,", handler, StringComparison.Ordinal);
            Assert.True(handler >= 0 && ending > handler && loss > ending);
            string scenario = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(
                System.IO.Path.Combine(dir, "Controllers", "ParsekScenario.UnrecordedWorldVessels.cs")));
            Assert.Contains("ParsekFlight.Instance?.policy?.ShipLosses, crewLost: crewLost);", scenario);
            Assert.Contains("crewLost: CrewAboard(v, null)", scenario);
        }

        // ---------- the crew of the lost base ----------

        private const string Jeb = "Jebediah Kerman", Bill = "Bill Kerman", Val = "Valentina Kerman";

        private static void SetCrewRespawn(bool respawns, double seconds)
            => KerbalsModule.CrewRespawnPolicyProviderForTesting = (out bool r, out double s) =>
            {
                r = respawns;
                s = seconds;
                return true;
            };

        /// <summary>The base with Jeb, Bill and Val in it. At the loss Jeb is still aboard, Bill died in
        /// a module that went first and Val has left it alive.</summary>
        private static void CrewedBaseIsDestroyed()
        {
            Recording rec = CommitBase(putBack: false);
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
            FlyLander();
            ParsekScenario.NoteDepartureCore(CraftPid, LaunchGuid, BaseName, "Base",
                UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: LossUT,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false, crewLost: new[] { Jeb });
            CommitLander();
        }

        private static KerbalsModule.KerbalReservation HoldAt(double ut, string name)
        {
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(ut, "test");
            return LedgerOrchestrator.Kerbals.Reservations[name];
        }

        // Red before the fix: the three were held for good, whatever became of them.
        [Fact]
        public void TheCrewOfALostBase_IsHeldUntilItsRespawn_AndOneWhoLeftOnlyUntilTheLoss()
        {
            SetCrewRespawn(true, 7200);
            CrewedBaseIsDestroyed();
            SetCrewRespawn(false, 10); // changed afterwards: the setting of the loss stands

            GameAction row = Assert.Single(LossRows());
            Assert.True(row.LosesKerbal(Jeb) && row.LosesKerbal(Bill));
            Assert.False(row.LosesKerbal(Val));
            Assert.Equal(LossUT + 7200, HoldAt(2200, Jeb).ReservedUntilUT, 3);
            Assert.True(LedgerOrchestrator.Kerbals.IsReservedNow(Val));
            Assert.Equal(LossUT + 7200, HoldAt(2700, Bill).ReservedUntilUT, 3);
            Assert.True(KerbalsModule.IsLossHold(LedgerOrchestrator.Kerbals.Reservations[Jeb]));
            Assert.True(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));
            Assert.False(LedgerOrchestrator.Kerbals.IsReservedNow(Val));
            HoldAt(LossUT + 7201, Jeb);
            Assert.False(LedgerOrchestrator.Kerbals.IsReservedNow(Jeb));
            Assert.Contains(logLines, l => l.Contains("Recorded ship destroyed:")
                && l.Contains("lostCrew=[" + Jeb + "|" + Bill + "]"));
        }

        [Fact]
        public void TheCrewOfALostBase_WithRespawnOff_IsLostForGood()
        {
            SetCrewRespawn(false, 7200);
            CrewedBaseIsDestroyed();

            Assert.True(HoldAt(1.0e7, Jeb).IsPermanent);
            Assert.False(HoldAt(1.0e7, Val).IsPermanent);
            Assert.False(LedgerOrchestrator.Kerbals.IsReservedNow(Val));
        }

        // Red before the fix: the row named nobody, and after a rewind the stand-in was free at once.
        [Fact]
        public void AStandInWhoDiedInAPartThatWentFirst_IsNamedInTheLoss()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART").AddValue("crew", Jeb);
            snapshot.AddNode("PARSEK_SEATED_STANDINS").AddValue("seat", Jeb + "|" + Bill);
            var rec = new Recording
            {
                RecordingId = BaseRec, GhostVisualSnapshot = snapshot, VesselSnapshot = snapshot,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { Jeb, KerbalEndState.Aboard } },
            };
            Assert.Equal(new[] { Bill }, KerbalsModule.WhoSatInSeatOf(rec, Jeb));

            Assert.Equal(Bill, KerbalsModule.LostCrewNames(rec, null, name => name == Bill));
        }

        // A row from before the stamp does not say who died, so nobody comes back by it.
        [Fact]
        public void ALossRowWithoutTheCrewStamp_EndsNoHold()
        {
            KerbalsModule.CrewRespawnPolicyProviderForTesting = (out bool r, out double s) =>
            {
                r = false;
                s = double.NaN;
                return false;
            };
            CrewedBaseIsDestroyed();

            Assert.Null(Assert.Single(LossRows()).CrewRespawns);
            Assert.True(double.IsPositiveInfinity(HoldAt(1.0e7, Jeb).ReservedUntilUT));
            Assert.False(LedgerOrchestrator.Kerbals.Reservations[Jeb].IsPermanent);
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

        // Two missions recorded the base, the second put it back. A break-up at the spawn is a spawn
        // death for both: no row, no damaged ship whose last piece writes one, and it is put back again.
        [Theory]
        [InlineData(false, false)]
        [InlineData(false, true)]
        [InlineData(true, false)]
        [InlineData(true, true)]
        public void SpawnDeath_OfABaseSeveralFlightsRecorded_IsRetried_NotLost(
            bool twoFlights, bool crewedPieceOutlivesTheRoot)
        {
            Recording last = CommitBase(putBack: !twoFlights);
            if (twoFlights)
            {
                Recording first = last;
                last = Landed("rec-visit", BaseName, CraftPid, LaunchGuid, 2100, 2200);
                RecordingStore.AddRecordingWithTreeForTesting(last);
                first.TerminalSpawnSupersededByRecordingId = last.RecordingId;
                last.VesselSpawned = true;
                last.SpawnedVesselPersistentId = SpawnPid;
            }
            VesselNameStore.AddLink(SpawnGuid, LaunchGuid, VesselIdentityLinkKind.Spawn, "test");
            ParsekPlaybackPolicy policy = NewPolicy();
            policy.NoteStandingSpawn(SpawnPid, true, LossUT - 1);
            FlyLander();
            var standing = new HashSet<uint>();
            policy.ShipLosses.AnyPartStands = parts => parts.Any(standing.Contains);
            policy.ShipLosses.ShipsNear = pid => new List<(string recordingId, double metres)>();
            if (crewedPieceOutlivesTheRoot)
            {
                standing.Add(HabitatPart);
                policy.ShipLosses.NotePieceSplit(SpawnPid, HabitatPid, new[] { HabitatPart });
            }

            ParsekScenario.NoteDepartureCore(
                SpawnPid, SpawnGuid, BaseName, "Base", UnrecordedDepartures.KindDestroyed, "test",
                ghost: false, rewinding: false, parsekRemoving: false, ut: LossUT,
                departingPartUIds: null, isOwnVesselInWorld: (p, g) => false,
                isFreshSpawn: policy.IsFreshSpawn, losses: policy.ShipLosses);
            policy.RunSpawnDeathChecks();
            standing.Clear();
            policy.ShipLosses.SettleDamagedShips(LossUT + 0.1, ParsekScenario.NoteDamagedShipLost);
            CommitLander();
            policy.RunSpawnDeathChecks();

            Assert.Empty(LossRows());
            Assert.Equal(1, last.SpawnDeathCount);
            Assert.True(GhostPlaybackLogic.ShouldSpawnAtKscEnd(last, 2700, null).needsSpawn);
        }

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
