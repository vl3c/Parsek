using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// DISCARD-DELETES-OLDER-BUNDLED-EVENTS (owner's playtest 2027-01-01, 18:19:11): a flight is
    /// cut into pieces after a save already bundled its events, so a bundled event keeps the id
    /// of a piece that ends before it. Dropping a committed-tree restore attempt purged by that
    /// piece's end alone and deleted the older event. The stores' content at arm time is history,
    /// whatever its UT; only what the attempt captured goes.
    /// </summary>
    [Collection("Sequential")]
    public class RestoreAttemptKeepsStoredEventsTests : IDisposable
    {
        private const string TreeId = "tree-lab";
        private const string HeadId = "rec-head";
        private const string TipId = "rec-tip";
        private const double HeadEndUT = 200.0;
        private const double AwardUT = 400.0;
        private const double TipEndUT = 500.0;
        private const double ResumeUT = 1000.0;

        private readonly List<string> logLines = new List<string>();

        public RestoreAttemptKeepsStoredEventsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        public void Dispose()
        {
            GameStateRecorder.TagResolverForTesting = null;
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Piece(string id, double startUT, double endUT)
        {
            return new Recording
            {
                RecordingId = id, TreeId = TreeId, VesselName = "Lab",
                ExplicitStartUT = startUT, ExplicitEndUT = endUT,
            };
        }

        private static void Arm(double resumeUT = ResumeUT)
        {
            var tree = new RecordingTree { Id = TreeId, TreeName = "Lab" };
            tree.AddOrReplaceRecording(Piece(HeadId, 100.0, HeadEndUT));
            tree.AddOrReplaceRecording(Piece(TipId, HeadEndUT, TipEndUT));
            CommittedTreeRestoreAttempt.ArmCommittedTreeRestoreAttempt(tree, "test-arm", TipId, resumeUT);
        }

        private static GameStateEvent Event(string key, double ut, string recordingId, long cseq = 0,
            GameStateEventType type = GameStateEventType.ContractCompleted)
        {
            return new GameStateEvent
            {
                ut = ut, eventType = type, key = key, detail = "", recordingId = recordingId,
                captureSequence = cseq,
            };
        }

        private static void AddLive(string key, double ut, string recordingId)
        {
            GameStateEvent e = Event(key, ut, recordingId);
            GameStateStore.AddEvent(ref e);
        }

        private static Milestone Bundle(string id, int lastReplayed, params GameStateEvent[] events)
        {
            var m = new Milestone
            {
                MilestoneId = id, StartUT = 0.0, EndUT = 450.0, Committed = true,
                LastReplayedEventIndex = lastReplayed, Events = events.ToList(),
            };
            MilestoneStore.AddMilestoneForTesting(m);
            return m;
        }

        // catches: the discard of a visit in which nothing happened deleting an older flight's
        // bundled events, and the bundle with them (the playtest: 2 events, 1 milestone).
        [Theory]
        [InlineData(0)]     // an event an older build captured without a number
        [InlineData(3894)]
        public void Discard_KeepsABundledEventOfAPieceThatEndsBeforeIt(long cseq)
        {
            Milestone bundle = Bundle("m-old", 1,
                Event("station", AwardUT, HeadId, cseq),
                Event("docking", AwardUT, HeadId, cseq == 0 ? 0 : cseq + 1));
            Arm();

            CommittedTreeRestoreAttempt.DiscardCommittedTreeRestoreAttempt(
                "test-discard", LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard);

            Assert.Contains(bundle, MilestoneStore.Milestones);
            Assert.Equal(new[] { "station", "docking" }, bundle.Events.Select(e => e.key));
            Assert.Equal(1, bundle.LastReplayedEventIndex);
            Assert.DoesNotContain(logLines, l => l.Contains("same-id game-state event tail(s)"));
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]")
                && l.Contains("history past its recording's cutoff") && l.Contains("storedEvents=2"));
        }

        // The mirror: what the attempt captured under a committed id still goes, from the live
        // list and from a bundle filed while the attempt was armed, and the replay index follows.
        [Fact]
        public void Discard_StillPurgesWhatTheAttemptCaptured_LiveAndBundled()
        {
            Milestone old = Bundle("m-old", 0, Event("station", AwardUT, HeadId, 7));
            Arm();
            AddLive("attempt-tip", 1010.0, TipId);
            AddLive("attempt-head", 1010.0, HeadId);
            Milestone mixed = Bundle("m-new", 2,
                Event("untagged", 1005.0, ""),
                Event("attempt-bundled", 1011.0, HeadId, 900),
                Event("other-flight", 1012.0, "rec-other", 901));

            CommittedTreeRestoreAttempt.DiscardCommittedTreeRestoreAttempt("test-discard", null);

            Assert.Empty(GameStateStore.Events);
            Assert.Equal(new[] { "untagged", "other-flight" }, mixed.Events.Select(e => e.key));
            Assert.Equal(1, mixed.LastReplayedEventIndex);
            Assert.Single(old.Events);
            Assert.Equal(0, old.LastReplayedEventIndex);
            Assert.Contains(logLines, l => l.Contains("purged 3 same-id game-state event tail(s)"));
        }

        // catches: the same mistake in the live list. Such an event was also held off the file
        // while the attempt was armed, so a save then lost it on the next load.
        [Theory]
        [InlineData(AwardUT)]
        [InlineData(1500.0)]   // ahead of the clock, after a rewind
        public void StoredLiveEvent_IsSavedAndKept_AndNotFiledAgain(double ut)
        {
            LedgerOrchestrator.Initialize();
            AddLive("older", ut, HeadId);
            Arm();
            AddLive("attempt", 1600.0, HeadId);

            var build = GameStateStore.BuildEventsNode(TreeId, "test-arm");
            Assert.Equal(1, build.SavedEvents);
            Assert.Equal(1, build.SkippedAttemptEvents);

            CommittedTreeRestoreAttempt.DiscardCommittedTreeRestoreAttempt(
                "test-discard", LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard);

            Assert.Equal("older", Assert.Single(GameStateStore.Events).key);
            // Only the attempt's own contract becomes a direct ledger row.
            Assert.Equal("attempt", Assert.Single(Ledger.Actions.Where(
                a => a.Type == GameActionType.ContractComplete)).ContractId);
        }

        // catches: the snapshot taking an award of the load frame, captured just before the arm
        // at the same clock, for history (the resume-instant rule stays).
        [Fact]
        public void LiveEventAtTheResumeInstant_IsTheAttempts_ABundledOneIsNot()
        {
            AddLive("load-frame", ResumeUT, HeadId);
            Milestone bundle = Bundle("m-f5", 0, Event("bundled", ResumeUT, HeadId, 50));
            Arm();

            CommittedTreeRestoreAttempt.DiscardCommittedTreeRestoreAttempt("test-discard", null);

            Assert.Empty(GameStateStore.Events);
            Assert.Single(bundle.Events);
        }

        // catches: a re-arm over a stale attempt adopting that attempt's events as history.
        [Fact]
        public void ReArmOverALiveAttempt_DoesNotAdoptItsEvents()
        {
            AddLive("older", AwardUT, HeadId);
            Arm();
            AddLive("attempt", 1010.0, HeadId);
            Arm(1020.0);

            CommittedTreeRestoreAttempt.DiscardCommittedTreeRestoreAttempt("test-discard", null);

            Assert.Equal("older", Assert.Single(GameStateStore.Events).key);
        }

        // catches: the kept history leaking into the next attempt, or answering with none armed.
        [Fact]
        public void ClearForgetsTheStoredEvents()
        {
            GameStateEvent e = Event("older", AwardUT, HeadId, 12);
            Bundle("m", 0, e);
            Arm();
            Assert.True(CommittedTreeRestoreAttempt.IsStoredBeforeAttempt(e));
            Assert.False(CommittedTreeRestoreAttempt.IsStoredBeforeAttempt(Event("older", AwardUT, HeadId, 13)));
            CommittedTreeRestoreAttempt.ClearCommittedTreeRestoreAttempt("test");
            Assert.False(CommittedTreeRestoreAttempt.IsStoredBeforeAttempt(e));
        }

        // catches: an award of the attempt folded into a kept older event. The discard re-home
        // reads the attempt's own events only, so the award would be lost with it.
        [Fact]
        public void AnAwardOfTheAttempt_IsNotFoldedIntoAnOlderEventPastTheCutoff()
        {
            LedgerOrchestrator.Initialize();
            GameStateEvent older = Event("RecordsAltitude", AwardUT, HeadId, 0, GameStateEventType.MilestoneAchieved);
            older.detail = GameStateRecorder.BuildMilestoneDetail(100.0, 0f, 0.0);
            GameStateStore.AddEvent(ref older);
            Arm();
            GameStateRecorder.TagResolverForTesting = () => HeadId;

            GameStateRecorder.EmitStandaloneProgressReward(
                new KSPAchievements.RecordsAltitude(), 200.0, 0f, 0.0, ut: 1010.0);

            Assert.Equal(older.detail, GameStateStore.Events.Single(e => e.ut == AwardUT).detail);
            Assert.Single(GameStateStore.Events.Where(
                e => e.key == "RecordsAltitude" && e.ut == 1010.0));
        }

        // Same rule for an unpaid world record reach.
        [Fact]
        public void ARecordReachOfTheAttempt_StartsItsOwnEvent()
        {
            GameStateEvent older = GameStateRecorder.BuildRecordReachEvent(AwardUT, "RecordsAltitude", 5000.0);
            older.recordingId = HeadId;
            GameStateStore.AddEvent(ref older);
            Arm();
            GameStateRecorder.TagResolverForTesting = () => HeadId;

            GameStateRecorder.RegisterRecordReach("RecordsAltitude", 6000.0, 1010.0);

            Assert.Equal(new[] { AwardUT, 1010.0 }, GameStateStore.Events
                .Where(e => e.eventType == GameStateEventType.MilestoneRecordReached).Select(e => e.ut));
        }
    }
}
