using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization;
using HarmonyLib;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// R3E-13 (multiplayer design 6.2 and 7.7, addition A2): a committed flight's vessel that stock
    /// destroys outside any recording gets one <see cref="GameActionType.VesselEnded"/> row in a race
    /// save. A false row ends a leftover in every rival's world, so most cells are refusals.
    /// </summary>
    [Collection("Sequential")]
    public class VesselEndCaptureTests : IDisposable
    {
        private const uint CraftPid = 5151u;
        private const uint SpawnPid = 4242u;
        private const string LaunchGuid = "5d1f0b6a2c7e4e0f9a3b8c1d2e4f6a7b";
        private const string OtherGuid = "abcdefabcdefabcdefabcdefabcdefab";
        private const double EndUT = 2000.0;
        private const double LossUT = 2500.0;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents = GameStateRecorder.SuppressCrewEvents;

        public VesselEndCaptureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GameStateRecorder.SuppressCrewEvents = false;
            RecordingStore.SuppressLogging = true;
            Reset();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            FactCapture.ArmForLoadedSave(true, "test");
            logLines.Clear();
        }

        public void Dispose()
        {
            FactCapture.ArmForLoadedSave(false, "test-end");
            GameStateRecorder.SuppressCrewEvents = priorSuppressCrewEvents;
            Reset();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void Reset()
        {
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            FactCapture.ResetForTesting();
            GameStateStore.ResetForTesting();
        }

        private static VesselEndFacts Facts(uint pid = CraftPid, string guid = LaunchGuid, double ut = LossUT)
        {
            return new VesselEndFacts { Pid = pid, LaunchGuid = guid, Name = "Mun Base", Type = VesselType.Base, UT = ut };
        }

        private static Recording Leg(string id = "rec-base", double startUT = 1000.0, double endUT = EndUT,
            TerminalState? terminal = TerminalState.Landed)
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "Mun Base",
                VesselPersistentId = CraftPid,
                RecordedVesselGuid = LaunchGuid,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                TerminalStateValue = terminal,
                Points = new List<TrajectoryPoint>
                {
                    new TrajectoryPoint { ut = startUT, bodyName = "Mun" },
                    new TrajectoryPoint { ut = endUT, bodyName = "Mun" },
                },
            };
        }

        private static Recording Committed(Recording rec)
        {
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        private static int End(VesselEndFacts facts, bool putBack = false)
            => VesselEndCapture.OnVesselEnded(facts, VesselEndCause.Destroyed, _ => putBack);

        private static List<GameAction> EndedRows()
            => Ledger.Actions.Where(a => a.Type == GameActionType.VesselEnded).ToList();

        // ------------------------------------------------------------------
        // One loss, one row
        // ------------------------------------------------------------------

        [Fact]
        public void ALostLeftover_GetsOneRow_NamingItsRecording()
        {
            Committed(Leg());

            Assert.Equal(1, End(Facts()));

            GameAction row = Assert.Single(EndedRows());
            Assert.Equal("rec-base", row.RecordingId);
            Assert.Equal("Mun Base", row.EndedVesselName);
            Assert.Equal(VesselEndCause.Destroyed, row.EndCause);
            Assert.Equal(LossUT, row.UT);
            Assert.Contains(logLines, l => l.Contains("[INFO][FactCapture] Vessel end recorded: vessel='Mun Base' pid=5151 "
                + "type=Base ut=2500.0 cause=Destroyed recordingId=rec-base terminal=Landed"));
        }

        [Fact]
        public void ASecondReportOfTheSameEnd_WritesNothing()
        {
            Committed(Leg());
            End(Facts());

            Assert.Equal(0, End(Facts(ut: LossUT + 100.0)));

            Assert.Single(EndedRows());
            Assert.Contains(logLines, l => l.Contains("[FactCapture] Vessel end not recorded:")
                && l.Contains("reason=" + VesselEndCaptureDecision.AlreadyEnded));
        }

        // catches: one loss filed twice, by main's own row (#3513) and by this one.
        [Theory]
        [InlineData(null)]
        [InlineData("rec-the-flight-that-hit-it")]
        public void ALossMainFiled_GetsNoSecondRow(string flight)
        {
            Committed(Leg());
            Ledger.AddAction(new GameAction
            {
                UT = LossUT, Type = GameActionType.VesselDestroyed, RecordingId = flight, LostRecordingId = "rec-base",
            }, LedgerRowWriter.StockApplied);

            Assert.Equal(0, End(Facts()));

            Assert.Empty(EndedRows());
            Assert.True(VesselEndCaptureDecision.HasEndRow(Ledger.Actions, "rec-base", LossUT));
            Assert.False(VesselEndCaptureDecision.HasEndRow(Ledger.Actions, "rec-base", LossUT - 100.0));
            Assert.False(VesselEndCaptureDecision.HasEndRow(Ledger.Actions, "rec-the-flight-that-hit-it", LossUT));
        }

        [Fact]
        public void ALossARunningFlightHolds_GetsNoSecondRow()
        {
            Committed(Leg());
            var evt = GameStateEventConverter.BuildVesselDestroyedEvent(LossUT, "rec-base", CraftPid, LaunchGuid, "Mun Base");
            evt.recordingId = "rec-the-flight-that-hit-it";
            GameStateStore.AddEvent(ref evt);

            Assert.Equal(0, End(Facts()));

            Assert.Empty(EndedRows());
            Assert.Contains(logLines, l => l.Contains("[FactCapture] Vessel end not recorded:")
                && l.Contains("reason=" + VesselEndCaptureDecision.FiledByFlight));
            Assert.False(VesselEndCaptureDecision.HasPendingLoss(GameStateStore.Events, "rec-other", LossUT));
        }

        [Fact]
        public void TheRowMovesNoPool_AndIsWrittenAsStocksOwnDoing()
        {
            Committed(Leg());
            End(Facts());

            GameAction row = Assert.Single(EndedRows());
            Assert.False(LedgerOrchestrator.IsResourceImpactingAction(row.Type));
            Assert.True(row.Sequence > 0);
            Assert.DoesNotContain(logLines, l => l.Contains("RecalculateAndPatch"));
        }

        [Fact]
        public void TheLatestLegOfATree_OwnsTheRow()
        {
            Recording first = Committed(Leg("rec-first", 100.0, 900.0));
            Recording second = Leg("rec-second", 1000.0, EndUT);
            second.TreeId = first.TreeId;
            RecordingStore.CommittedTrees[0].AddOrReplaceRecording(second);
            RecordingStore.AddRecordingWithTreeForTesting(second);

            Assert.Equal(1, End(Facts()));

            Assert.Equal("rec-second", Assert.Single(EndedRows()).RecordingId);
        }

        // ------------------------------------------------------------------
        // Single player
        // ------------------------------------------------------------------

        // catches: any trace of the capture outside a race save.
        [Fact]
        public void OutsideARaceSave_NoRowAndNoLine()
        {
            Committed(Leg());
            FactCapture.ArmForLoadedSave(false, "test");
            logLines.Clear();

            Assert.Equal(0, End(Facts()));
            Assert.Equal(0, ParsekScenario.ReconcileVesselEndsAtLoad(LoadKind.StockRevert, 0.0,
                () => throw new InvalidOperationException("nothing to ask for")));

            Assert.Empty(Ledger.Actions);
            Assert.Empty(logLines);
        }

        // ------------------------------------------------------------------
        // The vessel's own refusals
        // ------------------------------------------------------------------

        public static IEnumerable<object[]> VesselRefusals()
        {
            yield return Refusal(f => f.Pid = 0, VesselEndCaptureDecision.NoPid);
            yield return Refusal(f => f.LaunchGuid = null, VesselEndCaptureDecision.NoLaunchGuid);
            yield return Refusal(f => f.GhostOrDrone = true, VesselEndCaptureDecision.GhostOrDrone);
            yield return Refusal(f => f.Rewinding = true, VesselEndCaptureDecision.Rewinding);
            yield return Refusal(f => f.ParsekRemoval = true, VesselEndCaptureDecision.ParsekRemoval);
            yield return Refusal(f => f.ReFlySession = true, VesselEndCaptureDecision.ReFlySession);
            yield return Refusal(f => f.RecordedNow = true, VesselEndCaptureDecision.RecordedNow);
            yield return Refusal(f => f.PieceStands = true, VesselEndCaptureDecision.PieceStands);
            yield return Refusal(f => f.UT = 0.0, VesselEndCaptureDecision.ClockNotReady);
            yield return Refusal(f => f.UT = double.NaN, VesselEndCaptureDecision.ClockNotReady);
            // A boarding kerbal, a picked up flag or part, a retrieved ground part, an expired
            // asteroid: stock calls Die for each of them.
            foreach (VesselType type in new[]
            {
                VesselType.EVA, VesselType.Flag, VesselType.SpaceObject, VesselType.DroppedPart,
                VesselType.DeployedGroundPart, VesselType.DeployedSciencePart, VesselType.DeployedScienceController,
            })
            {
                VesselType t = type;
                yield return Refusal(f => f.Type = t, VesselEndCaptureDecision.NotFlyable);
            }
        }

        private static object[] Refusal(Action<VesselEndFacts> change, string reason) => new object[] { change, reason };

        [Theory]
        [MemberData(nameof(VesselRefusals))]
        public void AVesselThatIsNoLoss_WritesNothing_AndSaysWhy(object change, string reason)
        {
            Committed(Leg(endUT: -10.0, startUT: -20.0));
            VesselEndFacts facts = Facts();
            ((Action<VesselEndFacts>)change)(facts);

            Assert.Equal(0, End(facts));

            Assert.Empty(Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("[FactCapture] Vessel end not recorded:") && l.EndsWith("reason=" + reason));
        }

        [Theory]
        [InlineData(VesselType.Ship)]
        [InlineData(VesselType.Lander)]
        [InlineData(VesselType.Rover)]
        [InlineData(VesselType.Station)]
        [InlineData(VesselType.Base)]
        [InlineData(VesselType.Probe)]
        [InlineData(VesselType.Relay)]
        [InlineData(VesselType.Plane)]
        [InlineData(VesselType.Debris)]
        [InlineData(VesselType.Unknown)]
        public void EveryTypeAFlightLeavesBehind_IsLookedAt(VesselType type)
        {
            Assert.True(VesselEndCaptureDecision.IsFlyableType(type));
        }

        [Fact]
        public void AVesselNoCommittedFlightLeft_WritesNothing()
        {
            Committed(Leg());

            // The craft's own part id on another launch of it is not this flight's vessel.
            Assert.Equal(0, End(Facts(guid: OtherGuid)));

            Assert.Empty(Ledger.Actions);
            Assert.Contains(logLines, l => l.Contains("[FactCapture]") && l.EndsWith("reason=no-committed-recording"));
        }

        // ------------------------------------------------------------------
        // The owner's refusals
        // ------------------------------------------------------------------

        private void AssertOwnerRefused(string reason, int rowsBefore = 0)
        {
            Assert.Empty(EndedRows());
            Assert.Equal(rowsBefore, Ledger.Actions.Count);
            Assert.Contains(logLines, l => l.Contains("[INFO][FactCapture] Vessel end not recorded:")
                && l.EndsWith("reason=" + reason));
        }

        [Fact]
        public void Debris_WritesNothing()
        {
            Recording rec = Leg();
            rec.IsDebris = true;
            Committed(rec);
            Assert.Equal(0, End(Facts()));
            AssertOwnerRefused(VesselEndCaptureDecision.OwnerDebris);
        }

        [Theory]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Recovered)]
        [InlineData(TerminalState.Docked)]
        [InlineData(TerminalState.Boarded)]
        [InlineData(TerminalState.Disassembled)]
        public void AFlightThatLeftNoVessel_WritesNothing(TerminalState terminal)
        {
            Committed(Leg(terminal: terminal));
            Assert.Equal(0, End(Facts()));
            AssertOwnerRefused(VesselEndCaptureDecision.OwnerLeftNoVessel);
        }

        // A mod that recovers a vessel inside its destruction (StageRecovery), and the Tracking
        // Station's delete: the row that says so is the only one.
        [Theory]
        [InlineData(GameActionType.VesselRecovered, LossUT)]
        [InlineData(GameActionType.VesselTerminated, LossUT)]
        [InlineData(GameActionType.VesselRecovered, LossUT + 0.5)]
        [InlineData(GameActionType.VesselTerminated, EndUT + 1.0)]
        public void AVesselRecoveredOrDeletedAlready_GetsNoSecondRow(GameActionType type, double ut)
        {
            Committed(Leg());
            Ledger.AddAction(new GameAction { Type = type, UT = ut, RecordingId = "rec-base" }, LedgerRowWriter.StockApplied);
            Assert.Equal(0, End(Facts()));
            AssertOwnerRefused(VesselEndCaptureDecision.AlreadyEnded, rowsBefore: 1);
        }

        // After a rewind the committed recovery still lies ahead; a loss before it ends the vessel.
        [Fact]
        public void ARecoveryStillAhead_DoesNotHideTheLoss()
        {
            Committed(Leg());
            Ledger.AddAction(new GameAction
                { Type = GameActionType.VesselRecovered, UT = LossUT + 1000.0, RecordingId = "rec-base" }, LedgerRowWriter.StockApplied);
            Ledger.AddAction(new GameAction
                { Type = GameActionType.VesselRecovered, UT = EndUT, RecordingId = "rec-other" }, LedgerRowWriter.StockApplied);
            Assert.Equal(1, End(Facts()));
        }

        [Fact]
        public void AVesselTheTimelineFliesOnLater_WritesNothing()
        {
            Committed(Leg());
            Committed(Leg("rec-later", LossUT + 500.0, LossUT + 900.0));
            Assert.Equal(0, End(Facts()));
            AssertOwnerRefused(VesselEndCaptureDecision.FlownOn);
        }

        // The later flight can know the vessel under another id (a spawn takes a new one): the mark
        // on the earlier flight names it.
        [Fact]
        public void AVesselALaterFlightTakesOver_WritesNothing()
        {
            Recording rec = Leg();
            rec.TerminalSpawnSupersededByRecordingId = "rec-docker";
            Committed(rec);
            Recording docker = Leg("rec-docker", LossUT + 500.0, LossUT + 900.0);
            docker.VesselPersistentId = 777u;
            docker.RecordedVesselGuid = OtherGuid;
            Committed(docker);
            Assert.Equal(0, End(Facts()));
            AssertOwnerRefused(VesselEndCaptureDecision.FlownOn);
        }

        [Fact]
        public void AnotherVesselStandsForTheFlight_WritesNothing()
        {
            Recording rec = Leg();
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = SpawnPid;
            Committed(rec);
            Assert.Equal(0, End(Facts()));
            AssertOwnerRefused(VesselEndCaptureDecision.AnotherStands);
        }

        [Fact]
        public void AVesselParsekPutsBack_WritesNothing()
        {
            Recording rec = Leg();
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = SpawnPid;
            Committed(rec);
            Assert.Equal(0, End(Facts(SpawnPid, OtherGuid), putBack: true));
            AssertOwnerRefused(VesselEndCaptureDecision.PutBack);

            // The loss Parsek does not make good is the end.
            Assert.Equal(1, End(Facts(SpawnPid, OtherGuid), putBack: false));
        }

        // ------------------------------------------------------------------
        // Which losses Parsek makes good
        // ------------------------------------------------------------------

        public static IEnumerable<object[]> SpawnClaims()
        {
            yield return Claim("landed", r => { }, true);
            yield return Claim("second death", r => r.SpawnDeathCount = 1, true);
            yield return Claim("last death", r => r.SpawnDeathCount = VesselSpawner.MaxSpawnDeathCycles - 1, false);
            yield return Claim("abandoned", r => r.SpawnAbandoned = true, false);
            yield return Claim("taken over", r => r.TerminalSpawnSupersededByRecordingId = "rec-next", false);
            yield return Claim("orbiting", r =>
            {
                r.TerminalStateValue = TerminalState.Orbiting;
                r.TerminalOrbitBody = "Mun";
                r.TerminalOrbitSemiMajorAxis = 300000.0;
            }, false);
        }

        private static object[] Claim(string name, Action<Recording> change, bool putBack) => new object[] { name, change, putBack };

        // catches: this rule drifting from the death check it reads ahead of. The check really runs
        // on the recording, with no vessel in the world, and the end-spawn gate is asked after it.
        [Theory]
        [MemberData(nameof(SpawnClaims))]
        public void PutBack_IsWhatTheSpawnDeathCheckThenDoes(string name, object change, bool putBack)
        {
            Assert.NotNull(name);
            Recording rec = Leg();
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = SpawnPid;
            rec.PlaybackEnabled = true;
            rec.VesselSnapshot = new ConfigNode("VESSEL");
            rec.VesselSnapshot.AddValue("name", "Mun Base");
            rec.VesselSnapshot.AddValue("sit", "LANDED");
            rec.VesselSnapshot.AddValue("type", "Base");
            ((Action<Recording>)change)(rec);
            Committed(rec);

            Assert.Equal(putBack, VesselEndCapture.IsPutBackAfterLoss(rec, SpawnPid, historical: false));

            var host = (ParsekFlight)FormatterServices.GetUninitializedObject(typeof(ParsekFlight));
            new ParsekPlaybackPolicy(new GhostPlaybackEngine(null), host).RunSpawnDeathChecks();
            bool spawnsAgain = !rec.SpawnAbandoned && !rec.TerminalSpawnCannotSpawnSafely
                && GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, isActiveChainMember: false,
                    treeContext: null, liveSameLaunchVesselPresent: false).needsSpawn;
            Assert.Equal(putBack, spawnsAgain);
        }

        // catches: a loss in plain forward play taken for one Parsek makes good. The spawn gate
        // holds a recording the player never rewound to before.
        [Fact]
        public void PutBack_OnlyInReplayScope_AndOnlyTheClaimedVessel()
        {
            Recording rec = Leg();
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = SpawnPid;
            Assert.True(VesselEndCapture.IsPutBackAfterLoss(rec, SpawnPid, historical: false));
            Assert.False(VesselEndCapture.IsPutBackAfterLoss(rec, SpawnPid, historical: true));
            Assert.False(VesselEndCapture.IsPutBackAfterLoss(rec, CraftPid, historical: false));
        }

        // ------------------------------------------------------------------
        // Recorded now
        // ------------------------------------------------------------------

        [Fact]
        public void RecordedNow_TheRecorderTheParkedOneAndTheLiveTree()
        {
            var tree = new RecordingTree { Id = "t", ActiveRecordingId = "rec-active" };
            Recording active = Leg("rec-active");
            active.VesselPersistentId = 10u;
            Recording earlier = Leg("rec-earlier");
            earlier.VesselPersistentId = 11u;
            tree.AddOrReplaceRecording(active);
            tree.AddOrReplaceRecording(earlier);
            tree.BackgroundMap = new Dictionary<uint, string> { [12u] = "rec-background" };

            Assert.True(VesselEndCapture.IsRecordedNow(1u, 1u, 0u, null));
            Assert.True(VesselEndCapture.IsRecordedNow(2u, 1u, 2u, null));
            Assert.True(VesselEndCapture.IsRecordedNow(10u, 0u, 0u, tree));
            Assert.True(VesselEndCapture.IsRecordedNow(12u, 0u, 0u, tree));
            // A vessel of the tree nobody records any more ends outside a recording.
            Assert.False(VesselEndCapture.IsRecordedNow(11u, 0u, 0u, tree));
            Assert.False(VesselEndCapture.IsRecordedNow(3u, 1u, 2u, tree));
            // No recorder is pid 0, and so is a vessel without an id.
            Assert.False(VesselEndCapture.IsRecordedNow(0u, 0u, 0u, null));
        }

        // ------------------------------------------------------------------
        // Loads
        // ------------------------------------------------------------------

        // catches: a revert or a backwards load that brings the vessel back and leaves its end in
        // the ledger; and one that drops an end the loaded state already held.
        [Theory]
        [InlineData("StockRevert")]
        [InlineData("QuickloadFlight")]
        public void ALoadThatUndoesTheLoss_TakesTheRowBack(string kindName)
        {
            var kind = (LoadKind)Enum.Parse(typeof(LoadKind), kindName);
            Committed(Leg());
            Committed(new Recording
            {
                RecordingId = "rec-old", VesselPersistentId = 9u, RecordedVesselGuid = OtherGuid,
                ExplicitStartUT = 1.0, ExplicitEndUT = 2.0, TerminalStateValue = TerminalState.Landed,
            });
            End(Facts(9u, OtherGuid, 100.0));
            string heldId = Assert.Single(EndedRows()).ActionId;
            Assert.False(string.IsNullOrEmpty(heldId));
            End(Facts());
            // Another kind of row of the same flight stays with its own rules.
            Ledger.AddAction(new GameAction
                { Type = GameActionType.VesselRecovered, UT = LossUT, RecordingId = "rec-x" }, LedgerRowWriter.StockApplied);

            Assert.Equal(1, ParsekScenario.ReconcileVesselEndsAtLoad(kind, 50.0, () => id => id == heldId));

            Assert.Equal("rec-old", Assert.Single(EndedRows()).RecordingId);
            Assert.Equal(2, Ledger.Actions.Count);
            Assert.Contains(logLines, l => l.Contains("[INFO][FactCapture] Vessel end taken back: vessel='Mun Base' "
                + "recordingId=rec-base ut=2500.0 load=" + kind + " loadedUT=50.0"));
        }

        [Fact]
        public void WithTheHeldRowsUnknown_TheDateDecides()
        {
            Committed(Leg());
            End(Facts());
            Assert.Equal(0, ParsekScenario.ReconcileVesselEndsAtLoad(LoadKind.StockRevert, LossUT + 1.0, () => null));
            Assert.Equal(1, ParsekScenario.ReconcileVesselEndsAtLoad(LoadKind.StockRevert, LossUT - 1.0, () => null));
        }

        // catches: the pass and the policy table saying different things.
        [Fact]
        public void EveryOtherLoad_KeepsTheRow_AsThePolicyTableSays()
        {
            Committed(Leg());
            End(Facts());
            GameAction row = Assert.Single(EndedRows());
            foreach (LoadKind kind in Enum.GetValues(typeof(LoadKind)))
            {
                LoadReconcileDecision cell = LoadReconcilePolicy.Decide(kind, LoadStateCategory.VesselEndedRows);
                bool undone = ParsekScenario.IsVesselEndUndoneByLoad(row, kind, 0.0, _ => false);
                Assert.Equal(cell.Action == LoadReconcileAction.Prune, undone);
                Assert.Equal(undone, cell.Reason.Contains("ReconcileVesselEndsAtLoad"));
                Assert.Null(cell.KnownGapTodoId);
                if (!undone)
                    Assert.Equal(0, ParsekScenario.ReconcileVesselEndsAtLoad(kind, 0.0, () => _ => false));
            }
            Assert.Equal(LoadReconcileAction.Prune,
                LoadReconcilePolicy.Decide(LoadKind.StockRevert, LoadStateCategory.VesselEndedRows).Action);
            Assert.False(LoadReconcilePolicy.IsConsumedEarly(LoadStateCategory.VesselEndedRows));
            Assert.Single(EndedRows());
        }

        // catches: the pass not wired into the load, or run before the load is classified.
        [Fact]
        public void TheInSessionLoad_RunsTheDropOnceItsKindIsKnown()
        {
            string text = Source("Controllers", "ParsekScenario.cs");
            int kind = text.IndexOf("LoadKind refinedLoadKind = LoadReconcilePolicy.ClassifyRefined(", StringComparison.Ordinal);
            int drop = text.IndexOf("ReconcileVesselEndsAtLoad(refinedLoadKind, loadedWorldUT,", StringComparison.Ordinal);
            Assert.True(kind > 0 && drop > kind);
        }

        // ------------------------------------------------------------------
        // The patch
        // ------------------------------------------------------------------

        // catches: a move to an event that a scene unload or a quit fires too.
        [Fact]
        public void ThePatchSitsOnVesselDie_AndDoesNothingUnarmed()
        {
            HarmonyMethod target = HarmonyMethod.Merge(HarmonyMethodExtensions.GetFromType(typeof(VesselEndCapturePatch)));
            Assert.Equal(typeof(Vessel), target.declaringType);
            Assert.Equal("Die", target.methodName);
            Assert.Single(typeof(Vessel).GetMethods().Where(m => m.Name == "Die"));

            FactCapture.ArmForLoadedSave(false, "test");
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            var args = new object[] { vessel, null };
            logLines.Clear();
            MethodInfo prefix = AccessTools.Method(typeof(VesselEndCapturePatch), "Prefix");
            prefix.Invoke(null, args);
            Assert.Null(args[1]);
            Assert.Empty(logLines);

            // Armed, it does look at the vessel: without a game the read fails, says so and lets
            // stock's Die go on.
            FactCapture.ArmForLoadedSave(true, "test");
            logLines.Clear();
            prefix.Invoke(null, args);
            Assert.Null(args[1]);
            Assert.Contains(logLines, l => l.Contains("[WARN][FactCapture] Vessel end not recorded: gather failed:"));
        }

        // catches: a guard whose live answer is no longer read, which leaves its rule green and dead.
        [Fact]
        public void TheLiveRead_AsksEveryGuard()
        {
            string body = Source("Controllers", "VesselEndCapture.cs");
            foreach (string read in new[]
            {
                "GhostOrDrone = GhostMapPresence.IsGhostOrDroneVessel(pid)",
                "Rewinding = RewindContext.IsRewinding",
                "ParsekRemoval = RemovedReplayFlags.ParsekRemovalInProgress",
                "|| GameStateRecorder.SuppressCrewEvents",
                "|| ParsekRemovalContractGuard.IsParsekRemoval(vessel, vessel.id)",
                "ReFlySession = RewindInvokeContext.Pending",
                "scenario.ActiveReFlySessionMarker != null",
                "RecordedNow = IsRecordedNow(ParsekFlight.Instance, pid)",
                "return ParsekFlight.restoringActiveTree",
                "facts.PieceStands = ParsekFlight.Instance?.policy?.ShipLosses?.PieceStands(facts.Pid, facts.LaunchGuid) == true",
            })
                Assert.Contains(read, body);
        }

        private static string Source(params string[] path) => SourceScanText.StripCommentsAndMaskLiterals(
            SourceTextCache.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..",
                "Source", "Parsek", Path.Combine(path))));

        // catches: Harmony compiling Unity reads into stock's method (CLAUDE.md, OnLoad rule).
        [Fact]
        public void TheLiveReads_AreNeverInlined()
        {
            foreach (string name in new[] { "Gather", "Report" })
                Assert.True((AccessTools.Method(typeof(VesselEndCapture), name).GetMethodImplementationFlags()
                    & MethodImplAttributes.NoInlining) != 0, name);
        }

        // catches: a row for a vessel another mod kept alive by skipping stock's Die.
        [Fact]
        public void AVesselStillAliveAfterDie_IsNotReported()
        {
            Committed(Leg());
            var vessel = (Vessel)FormatterServices.GetUninitializedObject(typeof(Vessel));
            vessel.state = Vessel.State.ACTIVE;
            VesselEndCapture.Report(vessel, Facts());
            Assert.Empty(Ledger.Actions);
            vessel.state = Vessel.State.DEAD;
            VesselEndCapture.Report(vessel, Facts());
            Assert.Single(EndedRows());
            Assert.Null(VesselEndCapture.Gather(vessel));
        }
    }
}
