using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Patches;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// AWARD-RIGHT-AFTER-AN-EVA-FILED-UNDER-NO-FLIGHT (lane WF-1, run 2027-01-01_0646): a kerbal
    /// who has just stepped out, or a ship of the same flight just switched to, waits for its
    /// first change before the recorder follows it (flight recorder design 5.4, row 3). The flight
    /// records it in the background meanwhile, so what it earns then belongs to that recording.
    /// </summary>
    [Collection("Sequential")]
    public class WaitingShipAwardTagTests : IDisposable
    {
        private const string TreeId = "tree_wait";
        private const string ShipId = "rec_ship";
        private const string KerbalId = "rec_kerbal";
        private const uint ShipPid = 1001u;
        private const uint KerbalPid = 1002u;
        private const uint StrangerPid = 2002u;
        private const string FlagMilestone = "Kerbin/FlagPlant";
        private const double EvaUT = 58.0;
        private const double FlagUT = 61.3;
        private const double EndUT = 90.0;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorStoreSuppress;
        private readonly RecordingTree tree;
        private uint flownPid = KerbalPid;

        public WaitingShipAwardTagTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            ResetAll();
            KspStatePatcher.SuppressUnityCallsForTesting = true;

            tree = MakeTree();
            ReFlyAwardTagging.InFlightProviderForTesting = () => true;
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
            GameStateRecorder.HasActiveUncommittedTreeProviderForTesting = () => true;
            GameStateRecorder.LiveFlightVesselProviderForTesting = pid => tree.BackgroundMap.ContainsKey(pid);
            GameStateRecorder.WaitingFlownRecordingProviderForTesting =
                () => ParsekFlight.ResolveWaitingFlownRecordingId(tree, flownPid);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = priorStoreSuppress;
            ResetAll();
            KspStatePatcher.ResetForTesting();
        }

        private static void ResetAll()
        {
            ResourceScannerScopePatch.ResetForTesting();
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            SessionSuppressionState.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
        }

        private static Recording Rec(string id, uint pid, double startUT)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = TreeId, VesselName = id, VesselPersistentId = pid,
            };
            foreach (double ut in new[] { startUT, EndUT })
                rec.Points.Add(new TrajectoryPoint
                {
                    ut = ut, altitude = 70.0, bodyName = "Kerbin",
                    rotation = Quaternion.identity, velocity = Vector3.zero,
                });
            return rec;
        }

        // The flight right after an EVA: the ship and the kerbal both in the background, nothing active.
        private static RecordingTree MakeTree()
        {
            var t = new RecordingTree { Id = TreeId, TreeName = "Wait", RootRecordingId = ShipId };
            t.AddOrReplaceRecording(Rec(ShipId, ShipPid, 50.0));
            t.AddOrReplaceRecording(Rec(KerbalId, KerbalPid, EvaUT));
            t.BackgroundMap[ShipPid] = ShipId;
            t.BackgroundMap[KerbalPid] = KerbalId;
            return t;
        }

        private static GameStateEvent MilestoneEvent()
            => GameStateStore.Events.Single(e => e.eventType == GameStateEventType.MilestoneAchieved);

        private static List<GameAction> MilestoneRows()
            => Ledger.Actions.Where(a => a.Type == GameActionType.MilestoneAchievement).ToList();

        // ================================================================
        // Which recording waits
        // ================================================================

        [Theory]
        [InlineData(KerbalPid, null, KerbalId)]
        [InlineData(ShipPid, null, ShipId)]
        [InlineData(KerbalPid, "", KerbalId)]
        [InlineData(KerbalPid, ShipId, "")]
        [InlineData(StrangerPid, null, "")]
        [InlineData(0u, null, "")]
        public void ResolveWaitingFlownRecordingId_Table(uint pid, string activeRecordingId, string expected)
        {
            tree.ActiveRecordingId = activeRecordingId;
            Assert.Equal(expected, ParsekFlight.ResolveWaitingFlownRecordingId(tree, pid));
        }

        [Fact]
        public void ResolveWaitingFlownRecordingId_NoTree_IsEmpty()
        {
            Assert.Equal("", ParsekFlight.ResolveWaitingFlownRecordingId(null, KerbalPid));
        }

        // ================================================================
        // The award goes with the flight
        // ================================================================

        // catches: the WF-1 finding, the world-first of a flag planted 3 s after the kerbal
        // stepped out written to the ledger at once under no recording.
        [Fact]
        public void MilestoneDuringTheWait_IsTheKerbalsRecordings_AndFiledAtTheCommit()
        {
            GameStateRecorder.RegisterPendingMilestoneEvent(FlagMilestone, FlagUT);

            Assert.Equal(KerbalId, MilestoneEvent().recordingId);
            Assert.Empty(MilestoneRows());
            Assert.Contains(logLines, l => l.Contains("[GameStateRecorder]")
                && l.Contains("Emit: MilestoneAchieved key='" + FlagMilestone + "' tag='" + KerbalId + "'"));

            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddRecordingWithTreeForTesting(rec);
            RecordingStore.AddCommittedTreeForTesting(tree);
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);

            GameAction row = Assert.Single(MilestoneRows());
            Assert.Equal(KerbalId, row.RecordingId);
            Assert.Equal(FlagUT, row.UT);
        }

        [Fact]
        public void ScienceDuringTheWait_IsTheKerbalsRecordings()
        {
            new GameStateRecorder().CaptureScienceSubject(5f, "evaReport@KerbinSrfLandedLaunchPad", 5f, 8f, 1f,
                FlagUT, vesselName: KerbalId, launchGuid: null);

            PendingScienceSubject subject = Assert.Single(GameStateRecorder.PendingScienceSubjects);
            Assert.Equal(KerbalId, subject.recordingId);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.ScienceEarning);
        }

        [Fact]
        public void ContractCompletedDuringTheWait_IsTheKerbalsRecordings()
        {
            string id = new Guid("5c0e7a11-0000-4000-8000-000000000002").ToString();
            new GameStateRecorder().CaptureContractCompleted(id, "Plant a flag on Kerbin", 1000f, 1f, 0f, FlagUT);

            Assert.Equal(KerbalId, GameStateStore.Events.Single(
                e => e.eventType == GameStateEventType.ContractCompleted).recordingId);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.ContractComplete);
        }

        // ================================================================
        // What the wait does not claim
        // ================================================================

        // catches: an award of a ship the flight does not record lent to one it does.
        [Fact]
        public void MilestoneOfAShipTheFlightDoesNotRecord_StaysUntaggedAndInTheLedgerAtOnce()
        {
            flownPid = StrangerPid;
            GameStateRecorder.RegisterPendingMilestoneEvent(FlagMilestone, FlagUT);

            Assert.Equal("", MilestoneEvent().recordingId ?? "");
            Assert.True(string.IsNullOrEmpty(Assert.Single(MilestoneRows()).RecordingId));
        }

        // catches: a Space Center event tagged to the flight while its scene is going away.
        [Fact]
        public void OutsideTheFlightScene_StaysUntagged()
        {
            ReFlyAwardTagging.InFlightProviderForTesting = () => false;
            GameStateRecorder.RegisterPendingMilestoneEvent(FlagMilestone, FlagUT);

            Assert.Equal("", MilestoneEvent().recordingId ?? "");
            Assert.False(GameStateRecorder.LiveFlightClaimsEvents());
        }

        // catches: the wait taking an award of a Re-Fly attempt from the attempt (owner ruling
        // 2026-10-15: it is the provisional's).
        [Fact]
        public void DuringAReFly_TheAttemptStillGetsTheAward()
        {
            var scenario = new ParsekScenario
            {
                RewindPoints = new List<RewindPoint>(),
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                ActiveReFlySessionMarker = new ReFlySessionMarker
                {
                    SessionId = "sess-wait", TreeId = TreeId, ActiveReFlyRecordingId = "rec_attempt",
                    OriginChildRecordingId = ShipId, RewindPointId = "rp-wait",
                },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            RecordingStore.AddRecordingWithTreeForTesting(Rec("rec_attempt", 3003u, EvaUT));

            GameStateRecorder.RegisterPendingMilestoneEvent(FlagMilestone, FlagUT);

            Assert.Equal("rec_attempt", MilestoneEvent().recordingId);
        }

        // catches (the mirror of the fix): with the waiting recording lending its tag, an
        // unloaded ship's own milestone filed under the flight because no recorder runs.
        [Fact]
        public void AnUnloadedShipsMilestoneDuringTheWait_IsFiledUnderNoFlight()
        {
            Assert.False(ProgressVesselScope.TryEnter(ShipPid, "Ship", false, "CelestialBodyEscape"));
            Assert.False(ProgressVesselScope.TryEnter(StrangerPid, "Fly-By", true, "CelestialBodyEscape"));
            Assert.True(ProgressVesselScope.TryEnter(StrangerPid, "Fly-By", false, "CelestialBodyEscape"));
            GameStateRecorder.RegisterPendingMilestoneEvent("Eeloo/Escape", FlagUT);
            ProgressVesselScope.Exit(true);

            Assert.Equal("", MilestoneEvent().recordingId ?? "");
            Assert.True(string.IsNullOrEmpty(Assert.Single(MilestoneRows()).RecordingId));
        }

        [Fact]
        public void AModsScanDuringTheWait_IsFiledUnderNoFlight()
        {
            ResourceScannerScopePatch.CaptureUnlock(FlagUT, "Minmus", null);

            Assert.Equal("", GameStateStore.Events.Single(
                e => e.eventType == GameStateEventType.ResourceScanCompleted).recordingId ?? "");
            Assert.Contains(Ledger.Actions, a => a.Type == GameActionType.ResourceScanUnlocked
                && string.IsNullOrEmpty(a.RecordingId));
        }
    }
}
