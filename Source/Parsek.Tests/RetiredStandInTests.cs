using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using Parsek.Patches;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Owner ruling 2026-12-22 (todo STAND-IN-WHO-FLEW-IS-DELETED; design 9.4): once the original
    /// kerbal is back, a stand-in who flew a committed mission stays in the Astronaut Complex as
    /// retired, costs no crew place and can be dismissed, and a dismissed or already deleted one
    /// never comes back. The career here is the recorder's shape: the seat keeps the owner's name
    /// and the seat record beside it names the stand-in who flew.
    /// </summary>
    [Collection("Sequential")]
    public class RetiredStandInTests : IDisposable
    {
        private const string Jeb = "Jebediah Kerman";
        private const string Debwig = "Debwig Kerman";
        private const string Zed = "Zed Kerman";

        private readonly List<string> logLines = new List<string>();
        private readonly KerbalsModule module = new KerbalsModule();
        private readonly HighLogic priorHighLogic = HighLogic.fetch;

        public RetiredStandInTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            CrewReservationManager.ResetReplacementsForTesting();
            LedgerOrchestrator.ResetForTesting();
            CommittedFutureIndexCache.ResetForTesting();
            PlaybackScopeTracker.ResetForTesting();
            LedgerOrchestrator.SetKerbalsForTesting(module);
        }

        public void Dispose()
        {
            CommittedFutureIndexCache.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KspStatePatcher.ResetForTesting();
            HighLogic.fetch = priorHighLogic;
            PlaybackScopeTracker.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---------------- the career ----------------

        private void Slot(string owner, params string[] chain) => LoadSlot(module, owner, chain);

        private static void LoadSlot(KerbalsModule into, string owner, params string[] chain)
        {
            var parent = new ConfigNode("TEST");
            ConfigNode slot = parent.AddNode("KERBAL_SLOTS").AddNode("SLOT");
            slot.AddValue("owner", owner);
            slot.AddValue("trait", "Pilot");
            foreach (string name in chain)
                slot.AddNode("CHAIN_ENTRY").AddValue("name", name);
            into.LoadSlots(parent);
        }

        /// <summary>A committed flight of <paramref name="seatName"/>'s seat, flown by
        /// <paramref name="flownBy"/> when that is somebody else.</summary>
        private static Recording Flight(string id, double startUT, double endUT, string seatName,
            string flownBy = null, KerbalEndState end = KerbalEndState.Recovered, bool recordInEndSnapshotOnly = false)
        {
            ConfigNode Snapshot(bool withRecord)
            {
                var vessel = new ConfigNode("VESSEL");
                vessel.AddNode("PART").AddValue("crew", seatName);
                if (withRecord && flownBy != null)
                    vessel.AddNode(KerbalsModule.SeatedStandInNodeName).AddValue("seat", seatName + "|" + flownBy);
                return vessel;
            }
            var rec = new Recording
            {
                RecordingId = id,
                VesselName = id,
                GhostVisualSnapshot = Snapshot(!recordInEndSnapshotOnly),
                VesselSnapshot = Snapshot(true),
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
                CrewEndStates = new Dictionary<string, KerbalEndState> { { seatName, end } }
            };
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            return rec;
        }

        private static GameAction Row(GameActionType type, double ut, string name)
        {
            return new GameAction
            {
                UT = ut, Type = type, KerbalName = name, KerbalRole = "Pilot", ActionId = type + "-" + name + "-" + ut
            };
        }

        /// <summary>One recalculation at <paramref name="nowUT"/> over every committed flight and
        /// the given roster rows.</summary>
        private void Walk(double nowUT, params GameAction[] rosterRows)
        {
            var actions = new List<GameAction>(rosterRows);
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                actions.AddRange(LedgerOrchestrator.CreateKerbalAssignmentActions(
                    rec.RecordingId, rec.StartUT, rec.EndUT));
            module.Reset();
            module.PrePass(actions, nowUT);
            foreach (GameAction a in actions)
                module.ProcessAction(a);
            module.PostWalk();
        }

        /// <summary>Jeb flew A to UT 480; back before it, Debwig stood in for him and flew B to 425.</summary>
        private void JebHeldTo480_DebwigFlewTo425()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig);
        }

        // ---------------- kept, greyed out ----------------

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStandInWhoFlew_IsRetiredNotDeleted_WhenTheOwnerIsBack(bool recordInEndSnapshotOnly)
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig, recordInEndSnapshotOnly: recordInEndSnapshotOnly);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.True(roster.IsCrew(Debwig));
            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.Equal(KerbalReservationKind.ReservedRetired, module.GetReservationKind(Debwig));
            Assert.True(module.ShouldFilterFromCrewDialog(Debwig));
            Assert.Equal(Jeb, module.GetActiveOccupant(Jeb));
            Assert.False(module.ShouldFilterFromCrewDialog(Jeb));
            Assert.Contains(logLines, l => l.Contains("Stand-in 'Debwig Kerman' displaced -> retired (used in recording)"));
        }

        [Fact]
        public void AStandInWhoNeverFlew_IsStillDeleted()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.False(roster.IsCrew(Debwig));
            Assert.Empty(module.RetiredKerbals);
        }

        [Fact]
        public void WhileTheOwnerIsHeld_TheStandInWhoFlewStaysTheActiveOne()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(430);
            Assert.Equal(Debwig, module.GetActiveOccupant(Jeb));
            Assert.Empty(module.RetiredKerbals);
            Assert.False(module.ShouldFilterFromCrewDialog(Debwig));
            Assert.True(module.ShouldBlockDismissal(Debwig));
        }

        [Fact]
        public void TheKerbalsWindowsRawCrew_StillShowsTheSeatsAsRecorded()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);
            Assert.DoesNotContain(Debwig, module.RawRecordingCrewByRecordingId["B"]);
        }

        [Fact]
        public void TwoStandInsOfOneOwner_WhoBothFlew_AreBothRetired()
        {
            Slot(Jeb, Debwig, Zed);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig);
            Flight("C", 412, 426, Jeb, flownBy: Zed);
            var roster = new FakeRoster(Jeb, Debwig, Zed);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.Equal(new[] { Debwig, Zed }, module.RetiredKerbals.OrderBy(n => n, StringComparer.Ordinal));
            Assert.True(roster.IsCrew(Debwig) && roster.IsCrew(Zed));
            Assert.False(module.ShouldBlockDismissal(Debwig));
            Assert.False(module.ShouldBlockDismissal(Zed));
        }

        [Fact]
        public void ADeadStandIn_IsLost_NotRetired()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            Flight("B", 411, 425, Jeb, flownBy: Debwig, end: KerbalEndState.Dead);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.Empty(module.RetiredKerbals);
            Assert.Equal(KerbalReservationKind.ReservedActive, module.GetReservationKind(Debwig));
            Assert.True(module.ShouldBlockDismissal(Debwig));
            Assert.True(roster.IsCrew(Debwig));
        }

        [Fact]
        public void OwnerDeadForGood_TheStandInWhoFlewIsRetired_AndCanBeDismissed()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb, end: KerbalEndState.Dead);
            Flight("B", 411, 425, Jeb, flownBy: Debwig);
            var roster = new FakeRoster(Debwig);

            Walk(480);
            module.ApplyToRoster(roster);

            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.True(roster.IsCrew(Debwig));
            Assert.False(module.ShouldBlockDismissal(Debwig));
        }

        // ---------------- the player dismisses him ----------------

        [Fact]
        public void ARetiredStandIn_CanBeDismissed_AndTheAstronautComplexSaysRetired()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);

            Assert.False(module.ShouldBlockDismissal(Debwig));
            Assert.Null(KerbalDismissalPatch.DescribeDismissalRefusal(module, Debwig));
            StockUiDecoration row = AstronautRow(Debwig, StockUiDecorationQuery.AstronautAvailableTab, 480);
            Assert.Equal(StockUiDecorationKind.KerbalRetiredStandIn, row.Kind);
            Assert.True(row.Marked);
            Assert.False(row.Blocked);
        }

        [Fact]
        public void ADismissedStandIn_StaysGone_ThroughEveryLaterRecalculation()
        {
            JebHeldTo480_DebwigFlewTo425();
            GameAction dismissal = Row(GameActionType.KerbalDismissal, 500, Debwig);
            var roster = new FakeRoster(Jeb);
            roster.Applicants.Add(Debwig);

            for (int i = 0; i < 3; i++)
            {
                Walk(500 + i, dismissal);
                module.ApplyToRoster(roster);
            }

            Assert.False(roster.IsCrew(Debwig));
            Assert.Empty(roster.RecreateRequests);
            Assert.Empty(module.RetiredKerbals);
            Assert.False(module.IsManaged(Debwig));
            // Stock drops an applicant for good through KerbalRoster.Remove: no Parsek dialog.
            Assert.False(module.ShouldBlockDismissal(Debwig));
            Assert.Equal(StockUiDecorationKind.None,
                AstronautRow(Debwig, StockUiDecorationQuery.AstronautApplicantsTab, 502).Kind);
        }

        [Fact]
        public void OwnerHeldAgainAfterTheDismissal_ANewStandInTakesTheSeat()
        {
            JebHeldTo480_DebwigFlewTo425();
            Flight("D", 600, 700, Jeb);
            GameAction dismissal = Row(GameActionType.KerbalDismissal, 500, Debwig);
            var roster = new FakeRoster(Jeb) { NextGenerated = Zed };
            roster.Applicants.Add(Debwig);

            Walk(600, dismissal);
            module.ApplyToRoster(roster);

            Assert.Empty(roster.RecreateRequests);
            Assert.Equal(Zed, module.GetActiveOccupant(Jeb));
            Assert.Equal(new[] { Debwig, Zed }, module.Slots[Jeb].Chain);
            Assert.Null(module.FindActiveStandInOwner(Debwig));
        }

        [Fact]
        public void RewoundToBeforeTheDismissal_HeStandsInAgain_AndLeavesOnItsDate()
        {
            JebHeldTo480_DebwigFlewTo425();
            GameAction dismissal = Row(GameActionType.KerbalDismissal, 500, Debwig);
            Ledger.AddAction(dismissal);
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 409;
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(409, dismissal);
            module.ApplyToRoster(roster);

            Assert.Equal(Debwig, module.GetActiveOccupant(Jeb));
            Assert.False(module.ShouldFilterFromCrewDialog(Debwig));
            Assert.Equal(StockUiDecorationKind.KerbalStandIn,
                AstronautRow(Debwig, StockUiDecorationQuery.AstronautAvailableTab, 409).Kind);
            Assert.StartsWith("Standing in for", KerbalDismissalPatch.DescribeDismissalRefusal(module, Debwig));

            // The owner is back, the date is still ahead: retired, and refused a second firing.
            CommittedFutureIndexCache.NowUtProviderForTesting = () => 490;
            Walk(490, dismissal);
            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.StartsWith("Dismissed on", KerbalDismissalPatch.DescribeDismissalRefusal(module, Debwig));

            CommittedFutureIndexCache.NowUtProviderForTesting = () => 500;
            Walk(500, dismissal);
            Assert.False(module.IsManaged(Debwig));
        }

        [Fact]
        public void ADismissal_WaitsForTheFlightHeIsStillOn()
        {
            // Back before the dismissal, the player flew him again across its date.
            JebHeldTo480_DebwigFlewTo425();
            Flight("C", 490, 520, Jeb, flownBy: Debwig);
            GameAction dismissal = Row(GameActionType.KerbalDismissal, 500, Debwig);

            Walk(510, dismissal);
            Assert.Equal(Debwig, module.GetActiveOccupant(Jeb));
            Assert.True(module.IsManaged(Debwig));

            Walk(520, dismissal);
            Assert.False(module.IsManaged(Debwig));
            Assert.Empty(module.RetiredKerbals);
        }

        [Fact]
        public void TheDismissalPass_PassesByAStandInWhoStillFlies_OrIsAboardAShip()
        {
            JebHeldTo480_DebwigFlewTo425();
            Flight("C", 490, 520, Jeb, flownBy: Debwig);
            GameAction dismissal = Row(GameActionType.KerbalDismissal, 500, Debwig);
            var demoted = new List<string>();
            Func<HashSet<string>, int> pass = aboard => KerbalsModule.ApplyReachedCommittedDismissals(
                new[] { Debwig },
                _ => ProtoCrewMember.KerbalType.Crew,
                // A rewind frees everybody: the status says Available either way.
                _ => ProtoCrewMember.RosterStatus.Available,
                name => { demoted.Add(name); return true; },
                name => module.MustDismissalWait(name, aboard.Contains));

            Walk(510, dismissal);
            Assert.Equal(0, pass(new HashSet<string>()));
            Walk(520, dismissal);
            Assert.Equal(0, pass(new HashSet<string> { Debwig }));
            Assert.Empty(demoted);
            Assert.Contains(logLines, l => l.Contains(
                "Committed dismissal reached but 'Debwig Kerman' still stands in or is aboard a ship"));

            Assert.Equal(1, pass(new HashSet<string>()));
            Assert.Equal(new[] { Debwig }, demoted);

            // A kerbal who never stood in keeps the pass's own rule.
            Assert.False(module.MustDismissalWait("Bob Kerman", _ => true));
        }

        [Theory]
        [InlineData(null, false, false, KerbalsModule.StandInExit.None)]
        [InlineData(GameActionType.KerbalStandIn, false, false, KerbalsModule.StandInExit.None)]
        [InlineData(GameActionType.KerbalDismissal, false, false, KerbalsModule.StandInExit.Dismissed)]
        [InlineData(GameActionType.KerbalDismissal, true, false, KerbalsModule.StandInExit.None)]
        [InlineData(GameActionType.KerbalDismissal, false, true, KerbalsModule.StandInExit.None)]
        [InlineData(GameActionType.KerbalHire, true, true, KerbalsModule.StandInExit.PlayersOwn)]
        [InlineData(GameActionType.KerbalRescue, false, false, KerbalsModule.StandInExit.PlayersOwn)]
        public void DecideStandInExit_Rule(
            GameActionType? row, bool reservedNow, bool flightAhead, object expected)
        {
            Assert.Equal((KerbalsModule.StandInExit)expected, KerbalsModule.DecideStandInExit(row, reservedNow, flightAhead));
        }

        [Fact]
        public void TheEffectiveLedgerRebuild_SeesTheDismissal()
        {
            // The module every reader sees after a cutoff walk is rebuilt from the effective
            // ledger, which must carry the dismissal rows too.
            JebHeldTo480_DebwigFlewTo425();
            foreach (Recording rec in RecordingStore.CommittedRecordings)
                foreach (GameAction a in LedgerOrchestrator.CreateKerbalAssignmentActions(
                             rec.RecordingId, rec.StartUT, rec.EndUT))
                    Ledger.AddAction(a);
            Ledger.AddAction(Row(GameActionType.KerbalDismissal, 500, Debwig));

            CrewReservationManager.RecomputeAfterCutoffWalk(499);
            Assert.Contains(Debwig, module.RetiredKerbals);
            CrewReservationManager.RecomputeAfterCutoffWalk(500);
            Assert.Empty(module.RetiredKerbals);
            Assert.True(module.HasLeftChain(Debwig));
        }

        [Fact]
        public void RewindLeadTime_ADismissalTheRewindSaveAlreadyHolds_StaysReached()
        {
            // The rewind winds the clock back behind the save it loaded; his dismissal is in it.
            JebHeldTo480_DebwigFlewTo425();
            LedgerHeldWindow.SetForTesting(505);
            try
            {
                Walk(495, Row(GameActionType.KerbalDismissal, 500, Debwig));
                Assert.True(module.HasLeftChain(Debwig));
            }
            finally
            {
                LedgerHeldWindow.ResetForTesting();
            }
        }

        // ---------------- already gone stays gone ----------------

        [Fact]
        public void AStandInAnOlderBuildDeleted_IsNotMadeAgain()
        {
            // The older build's save: the slot still names him, the roster no longer has him.
            JebHeldTo480_DebwigFlewTo425();
            var roster = new FakeRoster(Jeb);

            Walk(600);
            module.ApplyToRoster(roster);
            Walk(601);
            module.ApplyToRoster(roster);

            Assert.Empty(roster.RecreateRequests);
            Assert.False(roster.IsCrew(Debwig));
            Assert.DoesNotContain(logLines, l => l.Contains("Stand-in 'Debwig Kerman' displaced -> retired"));
        }

        [Fact]
        public void AStandInTheSeatNeedsNow_IsMadeAgain()
        {
            // The same save rewound to while the owner is held: the seat needs him.
            JebHeldTo480_DebwigFlewTo425();
            var roster = new FakeRoster(Jeb);

            Walk(430);
            module.ApplyToRoster(roster);

            Assert.Equal(new[] { Debwig }, roster.RecreateRequests);
        }

        [Fact]
        public void WhenTheOwnersCoverEnds_AStandInWhoFlewIsKept()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(430);
            Assert.Equal("flew a committed flight", module.DescribeWhyKept(Debwig));
            Assert.Null(module.DescribeWhyKept(Zed));

            Walk(560, Row(GameActionType.KerbalDismissal, 500, Debwig), Row(GameActionType.KerbalHire, 550, Debwig));
            Assert.Equal("hired by the player", module.DescribeWhyKept(Debwig));
        }

        // ---------------- the player's own kerbals ----------------

        [Fact]
        public void HiredAfterTheDismissal_HeIsThePlayersOwn()
        {
            JebHeldTo480_DebwigFlewTo425();
            GameAction[] rows =
            {
                Row(GameActionType.KerbalDismissal, 500, Debwig), Row(GameActionType.KerbalHire, 550, Debwig)
            };
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(560, rows);
            module.ApplyToRoster(roster);

            Assert.True(roster.IsCrew(Debwig));
            Assert.Empty(module.RetiredKerbals);
            Assert.False(module.IsManaged(Debwig));
            Assert.False(module.ShouldFilterFromCrewDialog(Debwig));

            // His own flights are filed under him, not under the owner he once stood in for.
            foreach (GameAction row in rows)
                Ledger.AddAction(row);
            var crew = new List<string> { Debwig };
            KerbalsModule.ReverseMapCrewNames(crew, new Dictionary<string, string>(), null, 560);
            Assert.Equal(new[] { Debwig }, crew);
        }

        [Fact]
        public void TheRecordersSnapshot_NamesHimHimself_OnlyOnceHeIsHiredBack()
        {
            Slot(Jeb, Debwig);
            Ledger.AddAction(Fired);
            Ledger.AddAction(HiredBack);
            foreach (double ut in new[] { 430.0, 560.0 })
            {
                var ship = new ConfigNode("VESSEL");
                ship.AddNode("PART").AddValue("crew", Debwig);
                KerbalsModule.ReverseMapCrewNamesInSnapshot(ship, new Dictionary<string, string>(), "test", ut);
                Assert.Equal(new[] { ut < 550 ? Jeb : Debwig }, CrewReservationManager.ExtractCrewFromSnapshot(ship));
                Assert.Equal(ut < 550, ship.HasNode(KerbalsModule.SeatedStandInNodeName));
            }
        }

        [Fact]
        public void AHiredKerbalNamedInAChain_WhoNeverFlew_IsNotDeleted()
        {
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb);
            var roster = new FakeRoster(Jeb, Debwig);

            Walk(560, Row(GameActionType.KerbalHire, 550, Debwig));
            module.ApplyToRoster(roster);

            Assert.True(roster.IsCrew(Debwig));
        }

        // ---------------- whose flight it is ----------------

        private static readonly GameAction Fired = Row(GameActionType.KerbalDismissal, 500, Debwig);
        private static readonly GameAction HiredBack = Row(GameActionType.KerbalHire, 550, Debwig);

        /// <summary>A flight whose snapshots name the kerbal himself, with no seat record, and
        /// whose crew end states no build has filled yet.</summary>
        private static Recording RawFlight(string id, double startUT, double endUT, string name,
            TerminalState terminal)
        {
            Recording rec = Flight(id, startUT, endUT, name);
            rec.CrewEndStates = null;
            rec.TerminalStateValue = terminal;
            return rec;
        }

        /// <summary>A KSP start: a module that has never walked gets its slots, then the ledger loads.</summary>
        private static KerbalsModule ColdLoad(double nowUT)
        {
            var rows = new List<GameAction>(Ledger.Actions);
            LedgerOrchestrator.ResetForTesting();
            LedgerOrchestrator.Initialize();
            Ledger.ResetForTesting();
            foreach (GameAction row in rows)
                Ledger.AddAction(row);
            LoadSlot(LedgerOrchestrator.Kerbals, Jeb, Debwig);
            Load(nowUT);
            return LedgerOrchestrator.Kerbals;
        }

        private static void Load(double nowUT)
        {
            KerbalsModule.LiveClockUTProviderForTesting = () => nowUT;
            LedgerOrchestrator.OnKspLoad(
                new HashSet<string>(RecordingStore.CommittedRecordings.Select(r => r.RecordingId)),
                nowUT, useCurrentUtCutoffForFutureActions: true);
        }

        private static GameAction CrewRowOf(string recordingId)
        {
            return Ledger.Actions.Single(a =>
                a.Type == GameActionType.KerbalAssignment && a.RecordingId == recordingId);
        }

        [Theory]
        [InlineData(600)]
        // Launched in the seconds a rewind wound the clock back behind the world that holds the hire.
        [InlineData(540)]
        public void AfterAKspRestart_AStandInHiredBack_KeepsHisOwnFlight(double startUT)
        {
            JebHeldTo480_DebwigFlewTo425();
            RawFlight("OWN", startUT, 650, Debwig, TerminalState.Landed);
            Ledger.AddAction(Fired);
            Ledger.AddAction(HiredBack);

            KerbalsModule loaded = ColdLoad(655);

            Assert.Equal(Debwig, CrewRowOf("OWN").KerbalName);
            Assert.Equal(KerbalEndState.Aboard, CrewRowOf("OWN").KerbalEndStateField);
            Assert.True(loaded.IsReservedNow(Debwig));
            Assert.False(loaded.IsReservedNow(Jeb));

            // Recovered: he is free again, and the owner was never held for his flight.
            Ledger.AddAction(new GameAction
            {
                UT = 660, Type = GameActionType.KerbalRecovered, KerbalName = Debwig, RecordingId = "OWN"
            });
            loaded = ColdLoad(661);
            Assert.False(loaded.IsReservedNow(Debwig));
            Assert.False(loaded.IsReservedNow(Jeb));
        }

        [Fact]
        public void ALoadAfterARewindToBeforeTheHire_StillLeavesHimHisOwnLaterFlight()
        {
            // The rewound save maps the held owner to him: he stood in then.
            JebHeldTo480_DebwigFlewTo425();
            RawFlight("OWN", 600, 650, Debwig, TerminalState.Landed);
            Ledger.AddAction(Fired);
            Ledger.AddAction(HiredBack);
            CrewReservationManager.SetReplacement(Jeb, Debwig);

            KerbalsModule loaded = ColdLoad(430);

            Assert.Equal(Debwig, CrewRowOf("OWN").KerbalName);
            Assert.True(loaded.IsReservedNow(Debwig));
            Assert.Equal(480, loaded.Reservations[Jeb].ReservedUntilUT);
        }

        [Fact]
        public void AFlightHeStoodInFor_StaysTheOwners_AfterHeIsHiredBack()
        {
            // An old recording names him in the seat itself.
            Flight("A", 410, 480, Jeb);
            RawFlight("OLD", 411, 425, Debwig, TerminalState.Recovered);
            Ledger.AddAction(Fired);
            Ledger.AddAction(HiredBack);

            ColdLoad(700);
            Assert.Equal(Jeb, CrewRowOf("OLD").KerbalName);
            // The walk has seen the hire by now.
            Load(701);
            Assert.Equal(Jeb, CrewRowOf("OLD").KerbalName);
        }

        [Fact]
        public void AShipHeStoodInOn_RecoveredAfterHeIsHiredBack_FreesTheOwner()
        {
            // Back before the dismissal, he flew across both dates; the ship is recovered after them.
            JebHeldTo480_DebwigFlewTo425();
            Recording rec = Flight("C", 490, 600, Jeb, flownBy: Debwig, end: KerbalEndState.Aboard);
            rec.VesselPersistentId = 7001;
            rec.SpawnedVesselPersistentId = 7002;
            rec.VesselSpawned = true;
            Ledger.AddAction(Fired);
            Ledger.AddAction(HiredBack);
            KerbalsModule loaded = ColdLoad(605);
            Assert.True(loaded.IsReservedNow(Jeb));

            KerbalsModule.LiveClockUTProviderForTesting = () => 610;
            Assert.Equal(1, LedgerOrchestrator.OnRealVesselCrewRecovered(
                610, 7002, null, "C", new List<string> { Debwig }));
            Assert.Equal(610, LedgerOrchestrator.Kerbals.Reservations[Jeb].ReservedUntilUT);
        }

        [Fact]
        public void TheRecorder_AsksAsOfItsOwnClock()
        {
            // The backup needs a live vessel; without the clock a rewind to before the hire
            // would record him as himself while he stands in.
            var backup = typeof(FlightRecorder).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(m => m.Name == "TryBackupSnapshot");
            Assert.True(ILCallSet.Calls(backup, typeof(KerbalsModule), "ReverseMapCrewNamesInSnapshot"));
            Assert.True(ILCallSet.Calls(backup, typeof(KerbalsModule), "ReadLiveClockUT"));
        }

        // ---------------- a ship that is still to appear ----------------

        /// <summary>Debwig, standing in, flew C across the dismissal's date and stayed aboard. The
        /// player watched it come (a replay), and the clock has passed its end.</summary>
        private Recording ShipDueWithHimAboard()
        {
            JebHeldTo480_DebwigFlewTo425();
            Recording rec = Flight("C", 490, 520, Jeb, flownBy: Debwig, end: KerbalEndState.Aboard);
            rec.TerminalStateValue = TerminalState.Landed;
            PlaybackScopeTracker.NotePlayhead("C", 480, 490);
            return rec;
        }

        [Fact]
        public void ADismissal_WaitsForTheShipThatStillHasToAppear()
        {
            // One warp step crossed the flight's end and the date; the recalculation runs first.
            Recording rec = ShipDueWithHimAboard();

            Walk(530, Fired);
            Assert.False(module.HasLeftChain(Debwig));
            Assert.True(module.MustDismissalWait(Debwig, _ => false));

            // The ship is there: he waits for it to come home, as before.
            rec.VesselSpawned = true;
            rec.SpawnedVesselPersistentId = 7002;
            Walk(531, Fired);
            Assert.True(module.MustDismissalWait(Debwig, _ => true));
            Assert.False(module.MustDismissalWait(Debwig, _ => false));
        }

        [Theory]
        [InlineData("abandoned")]
        [InlineData("out of attempts")]
        [InlineData("unsafe orbit")]
        [InlineData("carried on by a later flight")]
        [InlineData("never replayed")]
        [InlineData("recovered by row")]
        public void AShipThatWillNotAppear_HoldsNoDismissal(string why)
        {
            Recording rec = ShipDueWithHimAboard();
            switch (why)
            {
                case "abandoned": rec.VesselSpawned = true; rec.SpawnAbandoned = true; break;
                case "out of attempts": rec.SpawnAttempts = VesselSpawner.MaxSpawnAttempts; break;
                case "unsafe orbit": rec.TerminalSpawnCannotSpawnSafely = true; break;
                case "carried on by a later flight": rec.TerminalSpawnSupersededByRecordingId = "D"; break;
                case "never replayed": PlaybackScopeTracker.ResetForTesting(); break;
                case "recovered by row":
                    Ledger.AddAction(new GameAction
                    {
                        UT = 525, Type = GameActionType.VesselRecovered, RecordingId = "C", ActionId = "rec-C"
                    });
                    break;
            }

            Walk(530, Fired);
            Assert.True(module.HasLeftChain(Debwig));
            Assert.False(module.MustDismissalWait(Debwig, _ => false));
        }

        [Fact]
        public void ARetiredStandIn_CannotBeDismissed_WhileHisShipIsStillToAppear()
        {
            // The owner is lost, so the seat is closed and the stand-in who flew is retired.
            Slot(Jeb, Debwig);
            Flight("A", 410, 480, Jeb, end: KerbalEndState.Dead);
            Recording rec = Flight("C", 490, 520, Jeb, flownBy: Debwig, end: KerbalEndState.Aboard);
            rec.TerminalStateValue = TerminalState.Landed;
            PlaybackScopeTracker.NotePlayhead("C", 480, 490);

            Walk(530);
            Assert.Contains(Debwig, module.RetiredKerbals);
            Assert.True(module.ShouldBlockDismissal(Debwig));

            rec.VesselSpawned = true;
            Assert.False(module.ShouldBlockDismissal(Debwig));
        }

        // ---------------- the live connections ----------------

        private static T Blank<T>() => (T)FormatterServices.GetUninitializedObject(typeof(T));

        /// <summary>A loaded game whose stock roster holds these kerbals: crew, at the complex.</summary>
        private static KerbalRoster StockRoster(params string[] names)
        {
            const BindingFlags field = BindingFlags.Instance | BindingFlags.NonPublic;
            var roster = Blank<KerbalRoster>();
            var kerbals = new DictionaryValueList<string, ProtoCrewMember>();
            typeof(KerbalRoster).GetField("kerbals", field).SetValue(roster, kerbals);
            foreach (string name in names)
            {
                var pcm = Blank<ProtoCrewMember>();
                typeof(ProtoCrewMember).GetField("_name", field).SetValue(pcm, name);
                kerbals.Add(name, pcm);
            }
            var game = Blank<Game>();
            game.CrewRoster = roster;
            game.flightState = Blank<FlightState>();
            game.flightState.protoVessels = new List<ProtoVessel>();
            HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            HighLogic.CurrentGame = game;
            return roster;
        }

        [Fact]
        public void TheOwnersShipSpawning_KeepsTheStandInWhoFlew_AndRemovesOneWhoDidNot()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig, Zed);
            JebHeldTo480_DebwigFlewTo425();
            Walk(430);
            var ship = new ConfigNode("VESSEL");
            ship.AddNode("PART").AddValue("crew", Jeb);

            CrewReservationManager.SetReplacement(Jeb, Debwig);
            CrewReservationManager.UnreserveCrewInSnapshot(ship);
            Assert.NotNull(roster[Debwig]);

            CrewReservationManager.SetReplacement(Jeb, Zed);
            CrewReservationManager.UnreserveCrewInSnapshot(ship);
            Assert.Null(roster[Zed]);
        }

        [Fact]
        public void TheLiveDismissalPass_AsksWhetherHeMustWait()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig);
            Recording rec = ShipDueWithHimAboard();
            var pass = typeof(LedgerOrchestrator).GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
                .Single(m => m.Name == "ApplyReachedCommittedDismissals");
            Action run = () => pass.Invoke(null, new object[] { new List<GameAction> { Fired }, module });

            Walk(530, Fired);
            run();
            Assert.Equal(ProtoCrewMember.KerbalType.Crew, roster[Debwig].type);

            rec.VesselSpawned = true;
            rec.SpawnAbandoned = true;
            Walk(531, Fired);
            run();
            Assert.Equal(ProtoCrewMember.KerbalType.Applicant, roster[Debwig].type);
        }

        [Fact]
        public void TheLiveCrewCount_LeavesTheRetiredStandInOut()
        {
            KerbalRoster roster = StockRoster(Jeb, Debwig, Zed);
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);
            Assert.Equal(2, StandInSeatCount.AdjustLiveCount(roster, 3));
            Assert.Contains(logLines, l => l.Contains("Active crew count: raw=3 seatSharingPairs=0 result=2 retired=1"));
        }

        // ---------------- the Kerbals window ----------------

        [Fact]
        public void KerbalsWindow_ListsARetiredStandIn_OnlyWhileTheRosterHasHim()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(480);

            Assert.Contains(WindowRows(Jeb, Debwig), r => r.Name == Debwig && r.StatusText == "Retired");
            Assert.DoesNotContain(WindowRows(Jeb), r => r.Name == Debwig);
        }

        [Fact]
        public void KerbalsWindow_ListsAHiredFormerStandIn_AsAnOrdinaryKerbal()
        {
            JebHeldTo480_DebwigFlewTo425();
            Walk(560, Row(GameActionType.KerbalDismissal, 500, Debwig), Row(GameActionType.KerbalHire, 550, Debwig));
            Assert.Contains(WindowRows(Jeb, Debwig), r => r.Name == Debwig && r.Depth == 0 && r.SlotOwnerName == null);
            Assert.Equal(new[] { Debwig }, module.Slots[Jeb].Chain);
        }

        private List<KerbalsPresentation.RosterRow> WindowRows(params string[] roster)
        {
            var set = KerbalsPresentation.BuildRosterRows(
                roster.Select(n => new KerbalsPresentation.RosterKerbal { Name = n, Trait = "Pilot" }).ToList(),
                module.SlotsWithoutLeavers(), module.ActiveReservations, module.GetRetiredKerbals(), null,
                slot => module.GetActiveChainIndex(slot), ut => "D");
            return set.Involved.Concat(set.Plain).ToList();
        }

        private StockUiDecoration AstronautRow(string name, string tab, double nowUT)
        {
            return StockUiDecorationQuery.ForAstronautComplex(CommittedFutureIndexCache.Current, nowUT,
                new[] { new StockUiItem(name, tab) },
                StockUiOverlayController.BuildLiveAstronautContext(null), ut => "D").Single();
        }

        /// <summary>The stock roster's crew and applicants, by name.</summary>
        private sealed class FakeRoster : KerbalsModule.IKerbalRosterFacade
        {
            private readonly HashSet<string> crew;
            internal readonly HashSet<string> Applicants = new HashSet<string>(StringComparer.Ordinal);
            internal readonly List<string> RecreateRequests = new List<string>();
            internal string NextGenerated;

            internal FakeRoster(params string[] crew)
            {
                this.crew = new HashSet<string>(crew, StringComparer.Ordinal);
            }

            internal bool IsCrew(string name) => crew.Contains(name);

            public bool TryGetStatus(string name, out ProtoCrewMember.RosterStatus status)
            {
                status = ProtoCrewMember.RosterStatus.Available;
                return crew.Contains(name);
            }

            public bool TryCreateGeneratedStandIn(string trait, out string generatedName)
            {
                generatedName = NextGenerated;
                NextGenerated = null;
                return generatedName != null && crew.Add(generatedName);
            }

            public bool TryRecreateStandIn(string desiredName, string trait)
            {
                RecreateRequests.Add(desiredName);
                return !Applicants.Contains(desiredName) && crew.Add(desiredName);
            }

            public bool TryRemove(string name) => crew.Remove(name);
            public bool IsKerbalOnLiveVessel(string kerbalName) => false;
            public bool IsKerbalOnVesselWithPid(string kerbalName, ulong vesselPersistentId) => false;
            public List<KerbalCareerLogEntry> GetCareerLogEntries(string kerbalName) => null;
            public int AppendCareerLogEntries(string kerbalName, IReadOnlyList<KerbalCareerLogEntry> entries) => -1;

            public KerbalsModule.FlightCounterAdvance AdvanceFlightCounters(string kerbalName, int nextFlight,
                out int careerFlightBefore, out int flightLogFlightBefore)
            {
                careerFlightBefore = 0;
                flightLogFlightBefore = 0;
                return KerbalsModule.FlightCounterAdvance.Unchanged;
            }
        }
    }
}
