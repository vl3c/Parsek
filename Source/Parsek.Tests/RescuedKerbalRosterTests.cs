using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo REWOUND-RESCUE-KERBAL-NEVER-JOINS-ROSTER: a load back in time to before a committed
    /// rescue leaves the rescued kerbal Unowned (or off the roster). His fate is sealed on the
    /// committed timeline (owner ruling 2026-11-30): he is held with no stand-in until the flight
    /// that rescued him ends, then the reached-rescue pass makes him crew where it left him (or
    /// creates him); a rescue no recording owns reaches the ledger directly like a hire.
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

        private static string[] Names(List<KerbalsModule.RescueToMake> rescues)
        {
            return rescues.Select(r => r.Name).ToArray();
        }

        private static GameAction Assignment(string recordingId, string name, double ut, long cseq)
        {
            return new GameAction
            {
                UT = ut, Type = GameActionType.KerbalAssignment, KerbalName = name, KerbalRole = "Pilot",
                CaptureSequence = cseq, RecordingId = recordingId, KerbalEndStateField = KerbalEndState.Recovered,
                ActionId = "assign-" + recordingId + "-" + name
            };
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

            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, null, 99));
            // A row AT now is reached (no recording info: the flight ends at its row).
            Assert.Equal(new[] { "Bill Kerman" },
                Names(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, null, 100)));
            // Ordered by name; a hire is never a rescue; the recorded trait rides along.
            var both = LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, null, 600);
            Assert.Equal(new[] { "Bill Kerman", "Val Kerman" }, Names(both));
            Assert.Equal("Pilot", both[0].Trait);
        }

        [Fact]
        public void Resolve_WaitsForTheRescueFlightToEnd_NotTheBoardingRow()
        {
            // Bill boards the rescue ship at 100 (the stock flip, the row's UT); the rescue
            // tree carries him on to a recovery at 900 on its last leg. Another mission's later
            // flight with him does not extend the rescue flight.
            var info = new Dictionary<string, LedgerOrchestrator.RescueFlightRecordingInfo>
            {
                { "rec-ship", new LedgerOrchestrator.RescueFlightRecordingInfo("tree-rescue", 400) },
                { "rec-capsule", new LedgerOrchestrator.RescueFlightRecordingInfo("tree-rescue", 900) },
                { "rec-later", new LedgerOrchestrator.RescueFlightRecordingInfo("tree-later", 5000) }
            };
            Func<string, LedgerOrchestrator.RescueFlightRecordingInfo?> lookup =
                id => id != null && info.TryGetValue(id, out var v) ? v : (LedgerOrchestrator.RescueFlightRecordingInfo?)null;
            var actions = new List<GameAction>
            {
                Assignment("rec-ship", "Bill Kerman", 50, 1),
                Rescue(100, "Bill Kerman", 2, "rec-ship"),
                Assignment("rec-capsule", "Bill Kerman", 400, 3),
                Assignment("rec-later", "Bill Kerman", 2000, 4)
            };

            Assert.Equal(900.0, LedgerOrchestrator.ResolveRescueFlightEndUT(
                actions, actions[1], _ => true, lookup));
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, lookup, 100));
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, lookup, 899));
            Assert.Contains(logLines, l => l.Contains("Committed rescue of 'Bill Kerman'")
                && l.Contains("waits for the flight that rescued him to end at ut=900"));
            Assert.Equal(new[] { "Bill Kerman" },
                Names(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, lookup, 900)));

            // An uncommitted leg does not count; an ownerless or unknown rescue ends at its row.
            Assert.Equal(400.0, LedgerOrchestrator.ResolveRescueFlightEndUT(
                actions, actions[1], id => id != "rec-capsule", lookup));
            Assert.Equal(100.0, LedgerOrchestrator.ResolveRescueFlightEndUT(
                actions, Rescue(100, "Bill Kerman"), _ => true, lookup));
            Assert.Equal(100.0, LedgerOrchestrator.ResolveRescueFlightEndUT(
                actions, Rescue(100, "Bill Kerman", 0, "rec-gone"), _ => true, lookup));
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
                Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, null, 400));
                // Between the two rows the rescue still decides.
                Assert.Equal(new[] { "Bill Kerman" },
                    Names(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, _ => true, null, 250)));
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
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, id => id == "rec-other", null, 50));
            Assert.Single(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, id => id == "rec-pending", null, 50));
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(actions, null, null, 50));
            Assert.Empty(LedgerOrchestrator.ResolveCommittedRescuesToMake(null, _ => true, null, 50));
        }

        [Fact]
        public void Plan_SkipsWhileARewindIsPending_OrTheClockIsNotReady_AndRaisesTheClockToTheHeldUT()
        {
            var actions = new List<GameAction> { Rescue(80, "Bill Kerman") };
            string reason;

            Assert.Null(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, null, 100, double.NaN, true, out reason));
            Assert.Equal(LedgerOrchestrator.DismissalSkipRewindPending, reason);

            Assert.Null(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, null, double.NaN, double.NaN, false, out reason));
            Assert.Equal(LedgerOrchestrator.DismissalSkipClockNotReady, reason);

            Assert.Null(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, null, 0.0, double.NaN, false, out reason));
            Assert.Equal(LedgerOrchestrator.DismissalSkipClockNotReady, reason);

            // A Rewind-to-Launch lead window: the clock sits behind rows the loaded world holds.
            Assert.Empty(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, null, 50, double.NaN, false, out reason));
            Assert.Null(reason);
            Assert.Equal(new[] { "Bill Kerman" }, Names(LedgerOrchestrator.PlanReachedCommittedRescues(
                actions, _ => true, null, 50, 100, false, out reason)));
        }

        // ---------------- no stand-in while the rescue flight holds him ----------------

        private static void WalkRows(KerbalsModule module, params GameAction[] rows)
        {
            WalkRowsAt(module, null, rows);
        }

        private static void WalkRowsAt(KerbalsModule module, double? clockUT, params GameAction[] rows)
        {
            var list = new List<GameAction>(rows);
            module.PrePass(list, clockUT);
            foreach (var a in list) module.ProcessAction(a);
            module.PostWalk();
        }

        private static Recording CrewRecording(string id, string treeId, string name, double startUT, double endUT)
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddNode("PART").AddValue("crew", name);
            var rec = new Recording
            {
                RecordingId = id, TreeId = treeId, VesselName = id, VesselSnapshot = snapshot,
                TerminalStateValue = TerminalState.Recovered, ExplicitStartUT = startUT, ExplicitEndUT = endUT,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { name, KerbalEndState.Recovered } }
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        [Fact]
        public void Walk_TheRescueFlightsHoldDemandsNoStandIn_ALaterMissionsHoldDoes()
        {
            // No readable clock: the hold is the rescue flight's only when every row is its.
            CrewRecording("rec-ship", "tree-rescue", "Bill Kerman", 0, 900);
            var rescueRow = Rescue(100, "Bill Kerman", 2, "rec-ship");
            var shipRow = Assignment("rec-ship", "Bill Kerman", 0, 1);

            var module = new KerbalsModule();
            WalkRows(module, shipRow, rescueRow);

            Assert.True(module.Reservations.ContainsKey("Bill Kerman"));
            Assert.Empty(module.Slots);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Rescued kerbal hold: 'Bill Kerman'") && l.Contains("no slot or stand-in"));
            Assert.Contains(logLines, l => l.Contains("PostWalk summary:") && l.Contains("rescueHolds=1"));

            // A later mission flying him (another tree) is an ordinary hold: at home between the
            // two, he gets a stand-in (design 9.4.1).
            CrewRecording("rec-later", "tree-later", "Bill Kerman", 2000, 3000);
            logLines.Clear();
            var later = new KerbalsModule();
            WalkRowsAt(later, 1000, shipRow, rescueRow, Assignment("rec-later", "Bill Kerman", 2000, 3));
            Assert.True(later.Slots.ContainsKey("Bill Kerman"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rescued kerbal hold"));

            // Before that flight's launch, a kerbal nobody rescues is at home and booked and gets
            // a slot; the same rows with the rescue give none.
            CrewRecording("rec-early", "tree-early", "Bill Kerman", 500, 900);
            var earlyRow = Assignment("rec-early", "Bill Kerman", 500, 1);
            var plain = new KerbalsModule();
            WalkRowsAt(plain, 100, earlyRow);
            Assert.True(plain.Slots.ContainsKey("Bill Kerman"));
            var rescued = new KerbalsModule();
            WalkRowsAt(rescued, 100, earlyRow, Rescue(600, "Bill Kerman", 2, "rec-early"));
            Assert.True(rescued.IsReservedNow("Bill Kerman"));
            Assert.Empty(rescued.Slots);
        }

        [Fact]
        public void Walk_BeforeTheRescueFlightEnds_NoStandIn_EvenWhenALaterMissionAlsoHoldsHim()
        {
            // Review case: rescued by tree R (ends 900), he flies mission M at 2000. After a
            // rewind to 100 his hold mixes R and M rows; he is still the stranded kerbal.
            CrewRecording("rec-ship", "tree-rescue", "Bill Kerman", 0, 900);
            CrewRecording("rec-later", "tree-later", "Bill Kerman", 2000, 3000);
            var rescueRow = Rescue(100, "Bill Kerman", 2, "rec-ship");
            var shipRow = Assignment("rec-ship", "Bill Kerman", 0, 1);
            var laterRow = Assignment("rec-later", "Bill Kerman", 2000, 3);

            var stranded = new KerbalsModule();
            WalkRowsAt(stranded, 100, shipRow, rescueRow, laterRow);
            Assert.True(stranded.Reservations.ContainsKey("Bill Kerman"));
            Assert.Empty(stranded.Slots);
            Assert.Contains(logLines, l => l.Contains("Rescued kerbal hold: 'Bill Kerman'")
                && l.Contains("endUT=900") && l.Contains("walkClockUT=100") && l.Contains("no slot or stand-in"));
            // The flip at the rescue flight's end is a transition the clock must trigger
            // (review nit: the stand-in waited for the next walk at the Space Center).
            Assert.Equal(900.0, stranded.NextReservationReleaseUT);

            // From the rescue flight's end on, ordinary rules: M's hold gets its slot.
            logLines.Clear();
            var rescued = new KerbalsModule();
            WalkRowsAt(rescued, 1000, shipRow, rescueRow, laterRow);
            Assert.True(rescued.Slots.ContainsKey("Bill Kerman"));
            Assert.DoesNotContain(logLines, l => l.Contains("Rescued kerbal hold"));
        }

        // catches: the stranded -> held-with-stand-in flip at the rescue flight's end not
        // being driven by the clock (no recalculation until the next walk).
        [Fact]
        public void ComputeNextReleaseUT_IncludesTheRescueFlightEndInsideAnExtendedHold()
        {
            var mixed = new KerbalsModule.KerbalReservation
            {
                KerbalName = "Bill Kerman", ReservedUntilUT = 3000.0, RescueFlightEndUT = 900.0
            };
            Assert.Equal(900.0, KerbalsModule.ComputeNextReleaseUT(new[] { mixed }, 100.0));
            Assert.Equal(3000.0, KerbalsModule.ComputeNextReleaseUT(new[] { mixed }, 900.0));
            // Unknown clock: the end may already be behind the live clock (the respawn rule).
            Assert.Equal(3000.0, KerbalsModule.ComputeNextReleaseUT(new[] { mixed }, double.NaN));
        }

        [Theory]
        [InlineData(100.0, 900.0, new[] { "R", "M" }, true)]
        [InlineData(899.0, 900.0, new[] { "R" }, true)]
        [InlineData(900.0, 900.0, new[] { "R" }, false)]
        [InlineData(1000.0, 900.0, new[] { "R", "M" }, false)]
        [InlineData(double.NaN, 900.0, new[] { "R" }, true)]
        [InlineData(double.NaN, 900.0, new[] { "R", "M" }, false)]
        [InlineData(100.0, double.NaN, new[] { "R" }, true)]
        [InlineData(100.0, double.PositiveInfinity, new[] { "R", "M" }, false)]
        public void IsStrandedByRescueFlight_IsTimeBased_FallsBackToTheTreeRule(
            double clockUT, double rescueEndUT, string[] rowTrees, bool expected)
        {
            Assert.Equal(expected, KerbalsModule.IsStrandedByRescueFlight(
                clockUT, rescueEndUT, "R", new HashSet<string>(rowTrees)));
            Assert.False(KerbalsModule.IsStrandedByRescueFlight(clockUT, rescueEndUT, null,
                new HashSet<string>(rowTrees)));
        }

        [Theory]
        [InlineData("t1", new[] { "t1" }, true)]
        [InlineData("t1", new[] { "t1", "t2" }, false)]
        [InlineData("t1", new string[0], false)]
        [InlineData(null, new[] { "t1" }, false)]
        public void IsRescueFlightHold_OnlyEveryRowFromTheRescueTree(string rescueTree, string[] rowTrees, bool expected)
        {
            Assert.Equal(expected, KerbalsModule.IsRescueFlightHold(rescueTree, new HashSet<string>(rowTrees)));
        }

        // ---------------- what the pass does with one kerbal ----------------

        [Theory]
        [InlineData(null, ProtoCrewMember.RosterStatus.Available, false, "CreateMissing")]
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

        private static List<KerbalsModule.RescueToMake> Rescues(params string[] names)
        {
            return names.Select(n => new KerbalsModule.RescueToMake(n, "Engineer")).ToList();
        }

        [Fact]
        public void Promote_MakesEachRescuedKerbalCrewOnce_FreesOnlyOneAboardNoVessel_CreatesAMissingOne()
        {
            var types = new Dictionary<string, ProtoCrewMember.KerbalType>
            {
                { "Aboard Kerman", ProtoCrewMember.KerbalType.Unowned },   // aboard the end-spawned vessel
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
            var created = new List<string>();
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
            Func<string, string, bool> create = (n, trait) =>
            {
                created.Add(n + ":" + trait);
                types[n] = ProtoCrewMember.KerbalType.Crew;
                statuses[n] = ProtoCrewMember.RosterStatus.Available;
                return true;
            };
            var rescues = Rescues(
                "Aboard Kerman", "Crew Kerman", "Dead Kerman", "Free Kerman", "Idle Kerman", "Missing Kerman");

            int count = KerbalsModule.PromoteReachedCommittedRescues(
                rescues, readType, readStatus, aboard.Contains, promote, create);

            Assert.Equal(4, count);
            Assert.Equal(new[] { "Aboard Kerman", "Free Kerman+free", "Idle Kerman" }, promoted.ToArray());
            Assert.Equal(new[] { "Missing Kerman:Engineer" }, created.ToArray());
            Assert.Equal(ProtoCrewMember.RosterStatus.Assigned, statuses["Aboard Kerman"]);
            Assert.Equal(ProtoCrewMember.KerbalType.Unowned, types["Dead Kerman"]);
            Assert.Contains(logLines, l => l.Contains("[KerbalsModule]")
                && l.Contains("Committed rescue applied: 'Aboard Kerman' Unowned -> Crew")
                && l.Contains("end of the flight that rescued him")
                && l.Contains("aboard a vessel: stays Assigned there"));
            Assert.Contains(logLines, l => l.Contains("Committed rescue applied: 'Free Kerman' Unowned -> Crew")
                && l.Contains("Assigned -> Available"));
            Assert.Contains(logLines, l => l.Contains("Committed rescue applied: 'Missing Kerman' created as Crew")
                && l.Contains("trait=Engineer"));
            Assert.Contains(logLines, l => l.Contains("'Dead Kerman' is Unowned and Dead"));
            Assert.Contains(logLines, l => l.Contains("[INFO]") && l.Contains(
                "PromoteReachedCommittedRescues: rows=6 promoted=3 freed=1 created=1 notUnowned=1 notAlive=1 failed=0"));

            // The next pass names them again and changes nothing: each rescue is made once.
            logLines.Clear();
            Assert.Equal(0, KerbalsModule.PromoteReachedCommittedRescues(
                rescues, readType, readStatus, aboard.Contains, promote, create));
            Assert.Equal(3, promoted.Count);
            Assert.Single(created);
            Assert.DoesNotContain(logLines, l => l.Contains("Committed rescue applied"));
            Assert.Contains(logLines, l => l.Contains("'Aboard Kerman' already type=Crew; nothing to do"));
            Assert.Contains(logLines, l => l.Contains("'Missing Kerman' already type=Crew; nothing to do"));
        }

        [Fact]
        public void Promote_AFailedWriteOrCreate_WarnsAndIsCounted()
        {
            int count = KerbalsModule.PromoteReachedCommittedRescues(
                Rescues("Bill Kerman", "Gone Kerman"),
                n => n == "Bill Kerman" ? ProtoCrewMember.KerbalType.Unowned : (ProtoCrewMember.KerbalType?)null,
                _ => ProtoCrewMember.RosterStatus.Available,
                _ => false,
                (_, __) => false,
                (_, __) => false);

            Assert.Equal(0, count);
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("Committed rescue reached but promoting 'Bill Kerman' failed"));
            Assert.Contains(logLines, l => l.Contains("[WARN]")
                && l.Contains("'Gone Kerman' is not on the roster and creating him failed"));
            Assert.Contains(logLines, l => l.Contains("promoted=0") && l.Contains("created=0") && l.Contains("failed=2"));
        }

        // ---------------- which type changes are a rescue ----------------

        [Theory]
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.KerbalType.Crew,
            ProtoCrewMember.RosterStatus.Assigned, true)]   // stock: aboard the rescue ship
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.KerbalType.Crew,
            ProtoCrewMember.RosterStatus.Available, true)]  // stock: recovered with his pod
        [InlineData(ProtoCrewMember.KerbalType.Unowned, ProtoCrewMember.KerbalType.Crew,
            ProtoCrewMember.RosterStatus.Dead, false)]      // DeepFreeze: thawed, or lost in the freezer
        [InlineData(ProtoCrewMember.KerbalType.Tourist, ProtoCrewMember.KerbalType.Crew,
            ProtoCrewMember.RosterStatus.Assigned, false)]
        [InlineData(ProtoCrewMember.KerbalType.Crew, ProtoCrewMember.KerbalType.Unowned,
            ProtoCrewMember.RosterStatus.Assigned, false)]
        public void IsRescuePickup_IsALivingUnownedKerbalMadeCrew(ProtoCrewMember.KerbalType from,
            ProtoCrewMember.KerbalType to, ProtoCrewMember.RosterStatus status, bool expected)
        {
            Assert.Equal(expected, GameStateRecorder.IsRescuePickup("Bill Kerman", from, to, status));

            bool frozen = status == ProtoCrewMember.RosterStatus.Dead;
            Assert.Equal(frozen, logLines.Any(l => l.Contains("[GameStateRecorder]")
                && l.Contains("'Bill Kerman' is no rescue") && l.Contains("roster status is Dead")));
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

        // The usual rescue: the player switched to the stranded pod (the tree's craft went to
        // the background, no recorder is live), the kerbal stepped out and boarded the craft.
        [Fact]
        public void RescueAboardABackgroundTreeMember_IsFiledUnderItsRecording_NotTheLedger()
        {
            LedgerOrchestrator.Initialize();
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;

            bool forwarded = GameStateRecorder.RecordKerbalRescued("Bill Kerman", "Pilot", 1234.5,
                carrierRecordingId: "rec-craft");

            Assert.False(forwarded);
            GameStateEvent evt = Assert.Single(GameStateStore.Events,
                e => e.eventType == GameStateEventType.KerbalRescued);
            Assert.Equal("rec-craft", evt.recordingId);
            Assert.DoesNotContain(Ledger.Actions, a => a.Type == GameActionType.KerbalRescue);
            Assert.Contains(logLines, l => l.Contains("Game state: KerbalRescued 'Bill Kerman'")
                && l.Contains("recordingId='rec-craft'") && l.Contains("directToLedger=False")
                && l.Contains("owner=boarded-background-member"));
        }

        // A plain discard of the background craft's recording (merge dialog Discard, a scoped
        // or no-op switch-segment discard) reloads no quicksave, so the kerbal stays crew
        // aboard: the rescue must survive as an untagged ledger row, as before the carrier tag.
        [Fact]
        public void RescueFiledUnderABackgroundCraft_SurvivesADiscardOfThatRecording()
        {
            LedgerOrchestrator.Initialize();
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
            GameStateRecorder.RecordKerbalRescued("Bill Kerman", "Pilot", 1234.5,
                carrierRecordingId: "rec-craft");
            var ids = new HashSet<string> { "rec-craft" };

            LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard(ids, "test");
            GameStateStore.PurgeEventsForRecordings(ids, "test");

            GameAction a = Assert.Single(Ledger.Actions, x => x.Type == GameActionType.KerbalRescue);
            Assert.Null(a.RecordingId);
            Assert.Equal(1234.5, a.UT);
        }

        [Fact]
        public void RescueOnALiveRecording_KeepsTheLiveTag_OverACarrier()
        {
            LedgerOrchestrator.Initialize();
            GameStateRecorder.TagResolverForTesting = () => "rec-live";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;

            GameStateRecorder.RecordKerbalRescued("Bill Kerman", "Pilot", 1234.5, carrierRecordingId: "rec-craft");

            GameStateEvent evt = Assert.Single(GameStateStore.Events,
                e => e.eventType == GameStateEventType.KerbalRescued);
            Assert.Equal("rec-live", evt.recordingId);
            Assert.DoesNotContain(logLines, l => l.Contains("owner=boarded-background-member"));
        }

        [Theory]
        [InlineData("", "rec-craft", "rec-craft")]
        [InlineData(null, "rec-craft", "rec-craft")]
        [InlineData("rec-live", "rec-craft", null)]
        [InlineData("", null, null)]
        [InlineData("", "", null)]
        public void SelectRescueCarrierTag_OnlyWithoutALiveTag(string liveTag, string carrier, string expected)
        {
            Assert.Equal(expected, GameStateRecorder.SelectRescueCarrierTag(liveTag, carrier));
        }
    }
}
