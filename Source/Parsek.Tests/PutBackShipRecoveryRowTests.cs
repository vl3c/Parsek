using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship Parsek put back has a fresh vessel pid and launch guid. Its recording names it by
    /// the spawn pid alone, and a rewind clears that pid while the ship stands on (a save that
    /// already held it is loaded, its recording does not replay). What stays is the link row the
    /// spawn wrote. The recovery, termination and crew rows, the payout's owner and the hold of
    /// the next rewind read it, so one ship is recovered and paid once.
    /// </summary>
    [Collection("Sequential")]
    public class PutBackShipRecoveryRowTests : IDisposable
    {
        private const string Name = "Mun Lander";
        private const string Jeb = "Jebediah Kerman";
        private const string TipId = "rec-tip";
        private const uint CraftPid = 1344998135u;
        private const uint CopyPid = 2718281828u;
        private const string LaunchGuid = "5d1f0b6a2c7e4e0f9a3b8c1d2e4f6a7b";
        private const string CopyGuid = "abcdefabcdefabcdefabcdefabcdefab";
        private const string OtherLaunchGuid = "0f0e0d0c0b0a09080706050403020100";
        private const string Subject = "crewReport@MunSrfLandedMidlands";
        private const double EndUT = 300.0;
        private const double RecoveryUT = 400.0;

        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        public PutBackShipRecoveryRowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            GameStateRecorder.ResetForTesting();
            priorSuppressCrewEvents = GameStateRecorder.SuppressCrewEvents;
            GameStateRecorder.SuppressCrewEvents = false;
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            ResetStores();
        }

        public void Dispose()
        {
            GameStateRecorder.SuppressCrewEvents = priorSuppressCrewEvents;
            GameStateRecorder.ResetForTesting();
            ResetStores();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetStores()
        {
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            CrewReservationManager.ResetReplacementsForTesting();
        }

        private static Recording Landed(string id, string guid, double startUT = 100.0, double endUT = EndUT,
            string treeId = null, uint pid = CraftPid)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART").AddValue("crew", Jeb);
            var rec = new Recording
            {
                RecordingId = id,
                TreeId = treeId,
                VesselName = Name,
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                PreLaunchFunds = 50000.0,
                VesselSnapshot = snapshot,
                GhostVisualSnapshot = snapshot,
                CrewEndStatesResolved = true,
                TerminalStateValue = TerminalState.Landed,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, funds = 40000.0, bodyName = "Mun" });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, funds = 40000.0, bodyName = "Mun" });
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        /// <summary>The ship's flight after a rewind cleared its spawn pid, with the spawn's link row.</summary>
        private static Recording PutBackAndForgotten(VesselIdentityLinkKind kind = VesselIdentityLinkKind.Spawn)
        {
            Recording tip = Landed(TipId, LaunchGuid);
            Assert.Equal(0u, tip.SpawnedVesselPersistentId);
            Assert.True(VesselNameStore.AddLink(CopyGuid, LaunchGuid, kind, "test"));
            return tip;
        }

        private static List<GameAction> Rows(GameActionType type)
            => Ledger.Actions.Where(a => a.Type == type).ToList();

        private static RecoveredVesselIdentity Copy(string name = Name)
            => RecoveredVesselIdentity.FromRawName(name, CopyGuid, CopyPid);

        private static void PayRecovery(double ut, double amount)
        {
            var evt = new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.FundsChanged,
                key = LedgerOrchestrator.VesselRecoveryReasonKey,
                valueBefore = 40000.0,
                valueAfter = 40000.0 + amount
            };
            GameStateStore.AddEvent(ref evt);
            LedgerOrchestrator.OnVesselRecoveryFunds(ut, Copy(), quick: true);
        }

        // ---- The rows of the ship itself ----

        [Fact]
        public void Recovered_WritesTheRowOfItsFlight()
        {
            PutBackAndForgotten();

            Assert.Equal(1, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CopyPid, CopyGuid, Name));

            GameAction row = Assert.Single(Rows(GameActionType.VesselRecovered));
            Assert.Equal(TipId, row.RecordingId);
            Assert.True(RecoveredRecordingEvidence.IsRecoveredByLedgerRow(
                RecordingStore.CommittedRecordings[0], Ledger.Actions.ToList()));
        }

        [Fact]
        public void Terminated_WritesTheRowOfItsFlight()
        {
            PutBackAndForgotten();

            Assert.Equal(1, LedgerOrchestrator.OnRealVesselTerminated(RecoveryUT, CopyPid, CopyGuid, Name));

            Assert.Equal(TipId, Assert.Single(Rows(GameActionType.VesselTerminated)).RecordingId);
        }

        [Fact]
        public void Recovered_EndsTheHoldOfTheKerbalAboard()
        {
            PutBackAndForgotten();
            Ledger.AddAction(new GameAction
            {
                UT = 100.0,
                Type = GameActionType.KerbalAssignment,
                RecordingId = TipId,
                KerbalName = Jeb,
                KerbalRole = "Pilot",
                StartUT = 100f,
                EndUT = (float)EndUT,
                KerbalEndStateField = KerbalEndState.Aboard,
                Sequence = 1
            });

            Assert.Equal(1, LedgerOrchestrator.OnRealVesselCrewRecovered(
                RecoveryUT, CopyPid, CopyGuid, Name, new List<string> { Jeb }));

            GameAction row = Assert.Single(Rows(GameActionType.KerbalRecovered));
            Assert.Equal(TipId, row.RecordingId);
            Assert.Equal(Jeb, row.KerbalName);
        }

        // A ship put back, then flown on in the same recording: the recording takes the ship's pid,
        // keeps its first launch guid and loses the spawn pid.
        [Fact]
        public void RecoveredAfterItWasFlownOn_WritesTheRow()
        {
            Recording tip = PutBackAndForgotten(VesselIdentityLinkKind.Resume);
            tip.VesselPersistentId = CopyPid;

            Assert.Equal(1, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CopyPid, CopyGuid, Name));

            Assert.Equal(TipId, Assert.Single(Rows(GameActionType.VesselRecovered)).RecordingId);
        }

        // The flight that flew the put-back ship on ended last: it owns the recovery, once.
        [Fact]
        public void FlownOnInANewRecordingOfTheTree_OnlyTheLastFlightOwnsIt()
        {
            Recording tip = PutBackAndForgotten();
            Landed("rec-on", CopyGuid, 320.0, 380.0, tip.TreeId, CopyPid);

            Assert.Equal(1, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CopyPid, CopyGuid, Name));

            Assert.Equal("rec-on", Assert.Single(Rows(GameActionType.VesselRecovered)).RecordingId);
        }

        // The load cuts a flight in pieces, and every piece carries its launch guid: the ship stands
        // where the last one ends, so the row, the money and the hold are that piece's, in any order.
        [Theory]
        [InlineData(0, 1, 2)]
        [InlineData(2, 1, 0)]
        [InlineData(1, 2, 0)]
        public void FlightCutInPieces_TheLastPieceOwnsTheRecovery(int first, int second, int third)
        {
            string tree = null;
            foreach (int i in new[] { first, second, third })
                tree = Landed("piece-" + i, LaunchGuid, 100.0 + 60 * i, 160.0 + 60 * i, tree).TreeId;
            Assert.True(VesselNameStore.AddLink(CopyGuid, LaunchGuid, VesselIdentityLinkKind.Spawn, "test"));

            PayRecovery(RecoveryUT, 982.0);
            Assert.Equal(1, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CopyPid, CopyGuid, Name));

            Assert.Equal("piece-2", Assert.Single(Rows(GameActionType.VesselRecovered)).RecordingId);
            Assert.Equal("piece-2", Assert.Single(Rows(GameActionType.FundsEarning),
                a => a.FundsSource == FundsEarningSource.Recovery).RecordingId);
            ReFlyHoldEntry hold = Assert.Single(ReFlyInvokeHold.Classify(
                new List<(uint pid, string guid)> { (CopyPid, CopyGuid) }, null,
                RecordingStore.CommittedRecordings, Ledger.Actions, 350.0, out _));
            Assert.Equal("piece-2", hold.RecordingId);
        }

        // ---- Who the money, the science and the experience belong to ----

        [Fact]
        public void PayoutScienceAndExperience_NameItsFlight()
        {
            PutBackAndForgotten();
            Landed("rec-other-launch", OtherLaunchGuid, 310.0, 390.0);

            PayRecovery(RecoveryUT, 4000.0);
            GameAction funds = Assert.Single(Rows(GameActionType.FundsEarning),
                a => a.FundsSource == FundsEarningSource.Recovery);
            Assert.Equal(TipId, funds.RecordingId);

            Assert.True(LedgerOrchestrator.TryRecordKscScienceSubject(
                new PendingScienceSubject
                {
                    subjectId = Subject,
                    science = 1.5f,
                    subjectMaxValue = 5f,
                    captureUT = RecoveryUT,
                    reasonKey = LedgerOrchestrator.VesselRecoveryReasonKey,
                    recordingId = ""
                }, Name, CopyGuid, CopyPid));
            Assert.Equal(TipId, Assert.Single(Rows(GameActionType.ScienceEarning)).RecordingId);

            var entries = new List<KerbalCareerLogEntry> { new KerbalCareerLogEntry(1, "Land", "Mun") };
            Assert.Equal(1, LedgerOrchestrator.TryRecordRecoveryKerbalExperience(
                new List<GameStateEvent>
                {
                    new GameStateEvent
                    {
                        ut = RecoveryUT,
                        eventType = GameStateEventType.ExperienceGained,
                        key = Jeb,
                        detail = $"flight=1;entries={KerbalCareerLogEntry.FormatSet(entries)};trait=Pilot"
                    }
                }, Copy(), RecoveryUT));
            Assert.Equal(TipId, Assert.Single(Rows(GameActionType.KerbalExperience)).RecordingId);

            Assert.Contains(logLines, l => l.Contains("PickRecoveryRecordingId path:") && l.Contains("path=spawn-link"));
        }

        // ---- The next rewind: the ship is held until its recovery, so it is not recovered twice ----

        [Theory]
        [InlineData(GameActionType.VesselRecovered, ReFlyInvokeHold.EvidenceRecovery, false)]
        [InlineData(GameActionType.VesselRecovered, ReFlyInvokeHold.EvidenceRecovery, true)]
        [InlineData(GameActionType.VesselTerminated, ReFlyInvokeHold.EvidenceTerminated, false)]
        public void RewindToBeforeTheRecovery_TheShipIsHeldUntilThen(
            GameActionType type, string evidence, bool spawnPidKnown)
        {
            Recording tip = PutBackAndForgotten();
            if (spawnPidKnown)
                tip.SpawnedVesselPersistentId = CopyPid;
            if (type == GameActionType.VesselRecovered)
                LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CopyPid, CopyGuid, Name);
            else
                LedgerOrchestrator.OnRealVesselTerminated(RecoveryUT, CopyPid, CopyGuid, Name);

            var holds = ReFlyInvokeHold.Classify(
                new List<(uint pid, string guid)> { (CopyPid, CopyGuid) }, null,
                RecordingStore.CommittedRecordings, Ledger.Actions, 350.0, out _);

            ReFlyHoldEntry hold = Assert.Single(holds);
            Assert.Equal(CopyPid, hold.Pid);
            Assert.Equal(CopyGuid, hold.LaunchGuid);
            Assert.Equal(TipId, hold.RecordingId);
            Assert.Equal(RecoveryUT, hold.FirstClaimUT);
            Assert.Equal(evidence, hold.Evidence);
            Assert.Empty(hold.FlyingRecordingIds);
            Assert.Equal(new List<string> { TipId }, ReFlyInvokeHold.CollectFutureClaimantRecordingIds(
                CopyPid, CopyGuid, RecordingStore.CommittedRecordings, Ledger.Actions, null, 350.0, null));

            // At the recovery the hold is over.
            Assert.Empty(ReFlyInvokeHold.Classify(
                new List<(uint pid, string guid)> { (CopyPid, CopyGuid) }, null,
                RecordingStore.CommittedRecordings, Ledger.Actions, RecoveryUT, out _));
        }

        // A Re-Fly start reads what still counts: a recovery an earlier Re-Fly undid, or a flight it
        // replaced, must not take the ship out of the world. Put back or never put back alike.
        [Theory]
        [InlineData(true, false, false, 1)]
        [InlineData(true, true, false, 0)]
        [InlineData(true, false, true, 0)]
        [InlineData(false, false, false, 1)]
        [InlineData(false, true, false, 0)]
        [InlineData(false, false, true, 0)]
        public void ReFlyStart_HoldsAShipOnlyForARecoveryThatStillCounts(
            bool putBack, bool rowRetired, bool flightReplaced, int holds)
        {
            PutBackAndForgotten();
            uint pid = putBack ? CopyPid : CraftPid;
            string guid = putBack ? CopyGuid : LaunchGuid;
            LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, pid, guid, Name);
            GameAction row = Assert.Single(Rows(GameActionType.VesselRecovered));
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
            };
            if (flightReplaced)
                scenario.RecordingSupersedes.Add(new RecordingSupersedeRelation
                {
                    RelationId = "rsr-1", OldRecordingId = TipId, NewRecordingId = "rec-replacement"
                });
            if (rowRetired)
                scenario.LedgerTombstones.Add(new LedgerTombstone
                {
                    TombstoneId = "tomb-1", ActionId = row.ActionId, RetiringRecordingId = "rec-replacement"
                });
            ParsekScenario.SetInstanceForTesting(scenario);
            EffectiveState.ResetCachesForTesting();

            Assert.Equal(holds, RewindInvoker.ClassifyInvokeSurvivors(
                new List<(uint pid, string guid)> { (pid, guid) }, null, null, 350.0, out _).Count);
        }

        // A flight of the ship still ahead is the strip's and the replay's, not this hold's.
        [Fact]
        public void PutBackCopyOfAFlightStillAhead_IsNotHeldForIt()
        {
            PutBackAndForgotten();

            Assert.Empty(ReFlyInvokeHold.Classify(
                new List<(uint pid, string guid)> { (CopyPid, CopyGuid) }, null,
                RecordingStore.CommittedRecordings, Ledger.Actions, 150.0, out int matched));
            Assert.Equal(0, matched);
        }

        // The held copy and the flight's own ghost are one ship: one of them is drawn, one relays.
        [Fact]
        public void HeldPutBackShip_IsTheShipOfItsFlight_ForEveryView()
        {
            Recording tip = PutBackAndForgotten();
            var rows = new List<Recording> { tip };
            var relaying = new List<KeyValuePair<uint, string>> { new KeyValuePair<uint, string>(CraftPid, LaunchGuid) };

            Assert.True(GhostMapPresence.IsShipDrawnByARecordingGhost(CopyPid, CopyGuid, new[] { 0 }, rows, row => false));
            Assert.True(ClaimedVesselHoldGhost.CoveredByRecording(CopyPid, CopyGuid, rows, 200.0));
            Assert.False(ClaimedVesselHoldGhost.CoveredByRecording(CopyPid, CopyGuid, rows, 350.0));
            Assert.True(GhostCommNetMath.ChainVesselCoveredByRecording(CopyPid, CopyGuid, relaying));

            // Another launch of the craft, held beside it, keeps its own ghost.
            Assert.False(GhostMapPresence.IsShipDrawnByARecordingGhost(CraftPid, OtherLaunchGuid, new[] { 0 }, rows, row => false));
            Assert.False(ClaimedVesselHoldGhost.CoveredByRecording(CraftPid, OtherLaunchGuid, rows, 200.0));
            Assert.False(GhostCommNetMath.ChainVesselCoveredByRecording(CraftPid, OtherLaunchGuid, relaying));
            Assert.False(VesselLaunchIdentity.HeldShipIsRecordedShip(CraftPid, LaunchGuid, 0u, LaunchGuid));
        }

        // ---- What must stay apart ----

        [Fact]
        public void AnotherLaunchOfTheCraft_WritesNothing()
        {
            PutBackAndForgotten();

            Assert.Equal(0, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CraftPid, OtherLaunchGuid, Name));
            Assert.Equal(0, LedgerOrchestrator.OnRealVesselTerminated(RecoveryUT, CraftPid, OtherLaunchGuid, Name));
            Assert.Null(LedgerOrchestrator.PickRecoveryRecording(
                RecoveredVesselIdentity.FromRawName(Name, OtherLaunchGuid, CraftPid), RecoveryUT).RecordingId);
        }

        // A ship that came back out of a dock belongs to the flight that undocked it.
        [Fact]
        public void ShipJoinedByAnUndock_WritesNothingForTheFlightBefore()
        {
            PutBackAndForgotten(VesselIdentityLinkKind.UndockReturn);

            Assert.Equal(0, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CopyPid, CopyGuid, Name));
            Assert.Equal(0, LedgerOrchestrator.OnRealVesselTerminated(RecoveryUT, CopyPid, CopyGuid, Name));
            Assert.Null(LedgerOrchestrator.PickRecoveryRecording(Copy(), RecoveryUT).RecordingId);
        }

        // The recorded ship is not the copy: a link points from the copy to it, never back.
        [Fact]
        public void TheLinkIsReadFromTheCopyOnly()
        {
            Landed("rec-of-copy", CopyGuid, pid: CopyPid);
            VesselNameStore.AddLink(CopyGuid, LaunchGuid, VesselIdentityLinkKind.Spawn, "test");

            Assert.Equal(0, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CraftPid, LaunchGuid, Name));
        }

        [Fact]
        public void NoLaunchGuid_WritesNothing()
        {
            PutBackAndForgotten();

            Assert.Equal(0, LedgerOrchestrator.OnRealVesselRecovered(RecoveryUT, CopyPid, null, Name));
        }

        [Fact]
        public void PutBackFromGuid_ReadsSpawnAndResumeRowsOnly()
        {
            Assert.Null(VesselLaunchIdentity.PutBackFromGuid(CopyGuid));
            VesselNameStore.AddLink(CopyGuid, LaunchGuid, VesselIdentityLinkKind.Spawn, "test");
            Assert.Equal(LaunchGuid, VesselLaunchIdentity.PutBackFromGuid(CopyGuid));
            Assert.Equal(LaunchGuid, VesselLaunchIdentity.PutBackFromGuid(new Guid(CopyGuid).ToString("D")));
            Assert.Null(VesselLaunchIdentity.PutBackFromGuid(LaunchGuid));
            VesselNameStore.AddLink(OtherLaunchGuid, LaunchGuid, VesselIdentityLinkKind.UndockReturn, "test");
            Assert.Null(VesselLaunchIdentity.PutBackFromGuid(OtherLaunchGuid));
            Assert.Null(VesselLaunchIdentity.PutBackFromGuid(null));
        }
    }
}
