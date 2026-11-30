using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER: a load back in time to before a committed
    /// rescue leaves the rescued kerbal Unowned; when the clock reaches the KerbalRescue row the
    /// reached-rescue pass makes him crew (the counterpart of the reached-hire promotion), and a
    /// rescue no recording owns reaches the ledger directly like a hire or a dismissal.
    /// </summary>
    [Collection("Sequential")]
    public class RescuedKerbalRosterTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RescuedKerbalRosterTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateRecorder.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
        }

        public void Dispose()
        {
            CommittedFutureIndexCache.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            MilestoneStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GameAction Row(GameActionType type, double ut, string name, long cseq,
            string recordingId = null)
        {
            return new GameAction
            {
                UT = ut, Type = type, KerbalName = name, KerbalRole = "Pilot",
                CaptureSequence = cseq, RecordingId = recordingId,
                ActionId = type + "-" + name + "-" + ut
            };
        }

        private static GameAction Rescue(double ut, string name, long cseq = 0, string recordingId = null)
        {
            return Row(GameActionType.KerbalRescue, ut, name, cseq, recordingId);
        }

        // ---------------- which rescues the clock reached ----------------

        [Fact]
        public void Resolve_NamesAKerbalWhoseLatestReachedRosterRowIsARescue()
        {
            var actions = new List<GameAction>
            {
                Rescue(100, "Bill Kerman", 1, "rec-rescue"),
                Rescue(500, "Val Kerman", 2),
                Row(GameActionType.KerbalHire, 10, "Jeb Kerman", 3)
            };

            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, 99));
            // A row AT now is reached.
            Assert.Equal(new[] { "Bill Kerman" },
                LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, 100).ToArray());
            // Ordered by name; a hire is never a rescue.
            Assert.Equal(new[] { "Bill Kerman", "Val Kerman" },
                LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, 600).ToArray());
        }

        [Fact]
        public void Resolve_ALaterDismissalOrReuseOfTheNameHidesTheRescue()
        {
            // A dismissed applicant can expire off the roster and stock can give his name to a
            // new Unowned contract kerbal: past a later dismissal the rescue names nobody.
            foreach (GameActionType later in new[]
                { GameActionType.KerbalDismissal, GameActionType.KerbalHire, GameActionType.KerbalStandIn })
            {
                var actions = new List<GameAction>
                {
                    Rescue(100, "Bill Kerman", 1),
                    Row(later, 300, "Bill Kerman", 2)
                };
                Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, 400));
                // Between the two rows the rescue still decides.
                Assert.Equal(new[] { "Bill Kerman" },
                    LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, 250).ToArray());
            }

            // The dismissal pass reads the same rows: past the dismissal it names him instead.
            var dismissed = new List<GameAction>
            {
                Rescue(100, "Bill Kerman", 1),
                Row(GameActionType.KerbalDismissal, 300, "Bill Kerman", 2)
            };
            Assert.Equal(new[] { "Bill Kerman" },
                LedgerOrchestrator.ResolveCommittedDismissalsToMake(dismissed, _ => true, 400).ToArray());
        }

        [Fact]
        public void Resolve_IgnoresARescueOfAnUncommittedRecording()
        {
            var actions = new List<GameAction> { Rescue(10, "Bill Kerman", 1, recordingId: "rec-pending") };
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, id => id == "rec-other", 50));
            Assert.Single(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, id => id == "rec-pending", 50));
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, null, 50));
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(null, _ => true, 50));
        }

        [Fact]
        public void Plan_SkipsWhileARewindIsPending_OrTheClockIsNotReady_AndRaisesTheClockToTheHeldUT()
        {
            var actions = new List<GameAction> { Rescue(80, "Bill Kerman") };
            string reason;

            Assert.Null(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, 100, double.NaN, true, out reason));
            Assert.Equal(LedgerOrchestrator.DismissalSkipRewindPending, reason);

            Assert.Null(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, double.NaN, double.NaN, false, out reason));
            Assert.Equal(LedgerOrchestrator.DismissalSkipClockNotReady, reason);

            Assert.Null(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, 0.0, double.NaN, false, out reason));
            Assert.Equal(LedgerOrchestrator.DismissalSkipClockNotReady, reason);

            // A Rewind-to-Launch lead window: the clock sits behind rows the loaded world holds.
            Assert.Empty(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, 50, double.NaN, false, out reason));
            Assert.Null(reason);
            Assert.Equal(new[] { "Bill Kerman" }, LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, 50, 100, false, out reason).ToArray());
        }

        // ---------------- what the pass does with one kerbal ----------------

        [Theory]
        [InlineData(null, ProtoCrewMember.RosterStatus.Available, false, "Missing")]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Assigned, false, "NotUnowned")]
        [InlineData(ProtoCrewMember.KerbalType.Applicant, ProtoCrewMember.RosterStatus.Available, false, "NotUnowned")]
        [InlineData(ProtoCrewMember.KerbalType.Tourist, ProtoCrewMember.RosterStatus.Assigned, false, "NotUnowned")]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Dead, false, "NotAlive")]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Missing, false, "NotAlive")]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Assigned, true, "PromoteAboard")]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Assigned, false, "PromoteFree")]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Available, false, "PromoteKeepStatus")]
        public void Decide_TruthTable(ProtoCrewMember.KerbalType? type, ProtoCrewMember.RosterStatus status,
            bool aboard, string expected)
        {
            Assert.Equal(expected, KerbalsModule.DecideRescuePromotion(type, status, () => aboard).ToString());
        }

        [Fact]
        public void Decide_ReadsTheVesselsOnlyForAnAssignedUnownedKerbal_AndNoReaderMeansAboard()
        {
            int reads = 0;
            Func<bool> reader = () => { reads++; return false; };
            KerbalsModule.DecideRescuePromotion(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.RosterStatus.Assigned, reader);
            KerbalsModule.DecideRescuePromotion(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Available, reader);
            KerbalsModule.DecideRescuePromotion(null, null, reader);
            Assert.Equal(0, reads);
            KerbalsModule.DecideRescuePromotion(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Assigned, reader);
            Assert.Equal(1, reads);

            // Never free a kerbal a vessel may still carry.
            Assert.Equal(KerbalsModule.RescuePromotion.PromoteAboard, KerbalsModule.DecideRescuePromotion(
                ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.RosterStatus.Assigned, null));
        }

        [Fact]
        public void Promote_MakesEachReachedUnownedKerbalCrewOnce_AndFreesOnlyOneAboardNoVessel()
        {
            var types = new Dictionary<string, ProtoCrewMember.KerbalType>
            {
                { "Aboard Kerman", ProtoCrewMember.KerbalType.Unowned },   // stranded pod still holds him
                { "Free Kerman", ProtoCrewMember.KerbalType.Unowned },     // Assigned, on no vessel
                { "Idle Kerman", ProtoCrewMember.KerbalType.Unowned },     // Available
                { "Crew Kerman", ProtoCrewMember.KerbalType.Crew },        // stock already rescued him
                { "Dead Kerman", ProtoCrewMember.KerbalType.Unowned }
            };
            var statuses = new Dictionary<string, ProtoCrewMember.RosterStatus>
            {
                { "Aboard Kerman", ProtoCrewMember.RosterStatus.Assigned },
                { "Free Kerman", ProtoCrewMember.RosterStatus.Assigned },
                { "Idle Kerman", ProtoCrewMember.RosterStatus.Available },
                { "Crew Kerman", ProtoCrewMember.RosterStatus.Available },
                { "Dead Kerman", ProtoCrewMember.RosterStatus.Dead }
            };
            var aboard = new HashSet<string> { "Aboard Kerman" };
            var promoted = new List<string>();
            Func<string, ProtoCrewMember.KerbalType?> readType =
                n => types.TryGetValue(n, out var t) ? t : (ProtoCrewMember.KerbalType?)null;
            Func<string, ProtoCrewMember.RosterStatus?> readStatus =
                n => statuses.TryGetValue(n, out var s) ? s : (ProtoCrewMember.RosterStatus?)null;
            Func<string, bool, bool> promote = (n, makeAvailable) =>
            {
                promoted.Add(n + (makeAvailable ? "+free" : ""));
                types[n] = ProtoCrewMember.KerbalType.Crew;
                if (makeAvailable) statuses[n] = ProtoCrewMember.RosterStatus.Available;
                return true;
            };
            var names = new List<string>
            {
                "Aboard Kerman", "Crew Kerman", "Dead Kerman", "Free Kerman", "Idle Kerman", "Missing Kerman"
            };

            int count = KerbalsModule.PromoteReachedCommittedRescues(
                names, readType, readStatus, aboard.Contains, promote);

            Assert.Equal(3, count);
            Assert.Equal(new[] { "Aboard Kerman", "Free Kerman+free", "Idle Kerman" }, promoted.ToArray());
            Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, statuses["Aboard Kerman"]);
            Assert.Equal(ProtoCrewMember.KerbalType.Unowned, types["Dead Kerman"]);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Committed rescue applied: 'Aboard Kerman' Unowned -> Crew")
                && l.Contains("aboard a vessel: stays Assigned there"));
            Assert.Contains(logLines, l => l.Contains("Committed rescue applied: 'Free Kerman' Unowned -> Crew")
                && l.Contains("Assigned -> Available"));
            Assert.Contains(logLines, l => l.Contains("'Dead Kerman' is Unowned and Dead"));
            Assert.Contains(logLines, l => l.Contains("'Missing Kerman' is not on the roster"));
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains(
                "PromoteReachedCommittedRescues: rows=6 promoted=3 freed=1 notUnowned=1 notAlive=1 missing=1 failed=0"));

            // The next pass names them again and changes nothing: each rescue is made once.
            logLines.Clear();
            Assert.Equal(0, KerbalsModule.PromoteReachedCommittedRescues(
                names, readType, readStatus, aboard.Contains, promote));
            Assert.Equal(3, promoted.Count);
            Assert.DoesNotContain(logLines, l => l.Contains("Committed rescue applied"));
            Assert.Contains(logLines, l => l.Contains("'Aboard Kerman' already type=Crew; nothing to do"));
        }

        [Fact]
        public void Promote_AFailedWrite_WarnsAndIsCounted()
        {
            int count = KerbalsModule.PromoteReachedCommittedRescues(
                new List<string> { "Bill Kerman" },
                _ => ProtoCrewMember.KerbalType.Unowned,
                _ => ProtoCrewMember.RosterStatus.Available,
                _ => false,
                (_, __) => false);

            Assert.Equal(0, count);
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Committed rescue reached but promoting 'Bill Kerman' failed"));
            Assert.Contains(logLines, l => l.Contains("promoted=0") && l.Contains("failed=1"));
        }

        // ---------------- a rescue no recording owns ----------------

        [Fact]
        public void OwnerlessRescue_IsWrittenToTheLedgerAtOnce_AsAnUntaggedRescueRow()
        {
            LedgerOrchestrator.Initialize();
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;

            bool forwarded = GameStateRecorder.RecordKerbalRescued("Bill Kerman", "Engineer", 1234.5);

            Assert.True(forwarded);
            GameStateEvent evt = Assert.Single(GameStateStore.Events,
                e => e.eventType == GameStateEventType.KerbalRescued);
            Assert.Equal("Bill Kerman", evt.key);
            Assert.Equal("trait=Engineer", evt.detail);
            GameAction row = Assert.Single(Ledger.Actions, a => a.Type == GameActionType.KerbalRescue);
            Assert.Equal("Bill Kerman", row.KerbalName);
            Assert.Equal("Engineer", row.KerbalRole);
            Assert.True(string.IsNullOrEmpty(row.RecordingId));
            Assert.Contains(logLines, l => l.Contains("[GameStateRecorder]")
                && l.Contains("Game state: KerbalRescued 'Bill Kerman'") && l.Contains("directToLedger=True"));
        }

        [Fact]
        public void RescueOnALiveRecording_IsStagedOnIt_NotWrittenToTheLedger()
        {
            LedgerOrchestrator.Initialize();
            GameStateRecorder.TagResolverForTesting = () => "rec-rescue";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;

            bool forwarded = GameStateRecorder.RecordKerbalRescued("Bill Kerman", "Pilot", 1234.5);

            Assert.False(forwarded);
            GameStateEvent evt = Assert.Single(GameStateStore.Events,
                e => e.eventType == GameStateEventType.KerbalRescued);
            Assert.Equal("rec-rescue", evt.recordingId);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.KerbalRescue);
            Assert.Contains(logLines, l => l.Contains("directToLedger=False"));
        }
    }
}
